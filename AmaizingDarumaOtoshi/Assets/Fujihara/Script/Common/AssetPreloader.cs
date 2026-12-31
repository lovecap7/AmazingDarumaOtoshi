using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using Nakahira;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// モデル・エフェクト・効果音・シェーダーを、画面が隠れている間（起動直後の黒・シーン遷移）に全部用意しておく係。
// セレクトや試合の途中で「初めて使うもの」を用意して画面が止まるのを防ぐ。シーンに置く必要はない（自動で動く）。
//  ・起動直後　　　：設定とモデルを読み込んだままにする、計算で作る画像・音・形を作る、モデルを1回ずつ描く
//  ・シーンが替わる：そのシーンにある音を読み込む、マテリアルを1回ずつ描く（シェーダーの準備は、描いてみないと終わらない）
//  ・試合のシーン　：参加しているキャラをカットインと同じカメラで描く、技名の文字を用意する
// オン・オフは MatchSettings の「読み込み」。画面の隠れ方は Fader.AddHiddenWork。
// 新しいエフェクトで「初回だけ重い画像」を作ったら、下の Generated に足す。
public static class AssetPreloader
{
    const int Layer = 30;                                       // カットインの舞台と同じレイヤー（ふだんのカメラには映らない場所に置く）
    static readonly Vector3 Origin = new Vector3(0f, -6000f, 0f);
    const int Columns = 16, PerFrame = 96;

    static bool s_booted;
    static readonly HashSet<int> s_drawn = new HashSet<int>();         // 1回描いたマテリアル
    static readonly HashSet<string> s_drawnKinds = new HashSet<string>();   // シーンごとの、描いたシェーダーの種類
    static readonly List<Object> s_keep = new List<Object>();          // シーンが替わっても捨てられないように持っておく

    static bool Enabled => MatchSettings.Instance == null || MatchSettings.Instance.preloadAssets;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        s_booted = false;
        s_drawn.Clear();
        s_drawnKinds.Clear();
        s_keep.Clear();
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        // 画面が見えているとき（Fader を通さない読み込み）は、かえって止まるので何もしない
        if (!Enabled || !Fader.Covered) return;
        if (!s_booted)
        {
            s_booted = true;
            Fader.AddHiddenWork(Boot());
        }
        Fader.AddHiddenWork(WarmScene(scene.name));
    }

    // ================= 起動直後 =================
    static IEnumerator Boot()
    {
        yield return null;
        // 設定。ここからつながっているもの（全キャラのモデル・色違い・顔写真・ハンマー・プレハブ、ステージのプレビュー）も一緒に読み込まれる
        Keep(GameModelSettings.Current);
        Keep(MatchVfxSettings.Current);
        Keep(MatchSounds.Instance);
        Keep(MenuSounds.Instance);
        Keep(MatchSettings.Instance);
        foreach (var name in new[] { "LevelParams", "DashParams", "AchievementSettings", "AchievementBodyFont", "TronScorch",
                                     "NakagawaOutline", "NakagawaOutlineMask", "SwampGroundClip", "IwaBrokenGround" })
            Keep(Resources.Load(name));
        yield return null;

        LoadSounds();
        yield return null;

        // 計算で作る画像・音・形。1つずつ作って、そのたびに1フレーム進める（ウィンドウが「応答なし」にならないように）
        foreach (var make in Generated())
        {
            Try(make);
            yield return null;
        }

        // 必殺技・カットイン・エフェクト・リザルトのプログラムを、動かせる形にしておく（初めて呼ぶときに変換が走って止まるので）
        float sliceEnd = Time.realtimeSinceStartup + 0.02f;
        foreach (var t in typeof(AssetPreloader).Assembly.GetTypes())
        {
            if (!IsEffectCode(t)) continue;
            foreach (var m in t.GetMethods(BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                if (m.IsAbstract || m.ContainsGenericParameters) continue;
                try { m.MethodHandle.GetFunctionPointer(); }
                catch (Exception) { }   // 変換できないものは、使うときに変換される
            }
            if (Time.realtimeSinceStartup < sliceEnd) continue;
            yield return null;
            sliceEnd = Time.realtimeSinceStartup + 0.02f;
        }

        // モデルを1回ずつ描く（形と画像をグラフィックボードへ送っておく）
        var stage = new WarmStage();
        var models = Models();
        for (int i = 0; i < models.Count; i += 24)
        {
            for (int k = i; k < Mathf.Min(i + 24, models.Count); k++) stage.AddModel(models[k], k - i);
            stage.Shoot();
            yield return null;
            stage.Clear();
        }
        stage.Dispose();
    }

    static bool IsEffectCode(Type t)
    {
        if (t.ContainsGenericParameters) return false;
        string n = t.FullName;
        if (n.Contains("Story") || n.Contains("Lab")) return false;
        return n.StartsWith("Yurube.") || n.Contains("CutIn") || n.Contains("Vfx") || n.Contains("Special") || n.Contains("ResultTower") || n.Contains("ResultStage");
    }

    static void Keep(Object o) { if (o != null) s_keep.Add(o); }

    // 1つ失敗しても、ほかの準備は続ける（失敗したものは、今までどおり使うときに作られる）
    static void Try(Action a)
    {
        try { a(); }
        catch (Exception e) { Debug.LogWarning("[AssetPreloader] 先に用意できませんでした：" + (e.InnerException ?? e)); }
    }

    // 読み込まれているのに中身がまだの音を、鳴らす前に読み込んでおく（長い BGM は少しずつ読む設定なので対象外）
    static void LoadSounds()
    {
        foreach (var clip in Resources.FindObjectsOfTypeAll<AudioClip>())
            if (clip.loadType != AudioClipLoadType.Streaming && clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
    }

    // ---------------- 計算で作るもの ----------------
    static IEnumerable<Action> Generated()
    {
        // 共通のエフェクトの画像
        yield return () => { _ = VfxKit.SpeedLines; };
        yield return () =>
        {
            _ = VfxKit.SoftDot; _ = VfxKit.Curtain; _ = VfxKit.Pillar; _ = VfxKit.Beam; _ = VfxKit.Band;
            _ = VfxKit.Ring; _ = VfxKit.RingWide; _ = VfxKit.Hole; _ = VfxKit.ShockRing;
        };
        // 撃墜
        yield return () => Call(typeof(KoBurstVfx), "ImpactLines");
        yield return () => Call(typeof(KoBurstVfx), "Brush", "Splat", "TrailBrush", "Star");
        // カットイン・必殺技
        yield return DaruKingHeroCutIn.Warmup;
        yield return () => Call(typeof(MidaruHeroCutIn), "Grid");
        yield return () => Call(typeof(MidaruTriangleVfx), "Hatch", "Dash");
        yield return () => Call(typeof(DarumaotoshiDashVfx), "Chevron");
        yield return () => Call(typeof(IwadaruMeteorVfx), "Hazard", "Dashed");
        yield return IwadaruCraterVfx.Warmup;
        yield return () => { var v = Object.FindAnyObjectByType<ExcaliburVfx>(); if (v != null) v.Warmup(); };
        yield return () => Call(typeof(Yurube.HebiPoisonSwamp), "GetSwampTexture", "GetRingTexture", "GetBubbleTexture");
        yield return () => Call(typeof(Yurube.HebiPoisonDebuffVisual), "GetRingTexture", "GetBubbleTexture", "GetIconTexture");
        yield return () => Call(typeof(Yurube.IwadaruSpecial), "GetWarningTexture");
        yield return () => Call(typeof(Yurube.IwaDustEffect), "GetDustTexture");
        yield return Yurube.IwaCraterEffect.Warmup;
        // 前のカットインは、新しいカットインをオフにしているときだけ使う
        var s = MatchVfxSettings.Current;
        if (!s.heroCutIn) yield return () => Call(typeof(Yurube.DaruKingCutIn), "GetFont", "GetRoyalTexture", "GetRingTexture", "GetSparkleTexture");
        if (!s.hebidaruHeroCutIn) yield return () => Call(typeof(Yurube.HebidaruCutIn), "GetFont", "GetToxicTexture", "GetRingTexture", "GetBubbleTexture");
        if (!s.iwadaruHeroCutIn) yield return () => Call(typeof(Yurube.IwadaruCutIn), "GetFont", "GetRockTexture", "GetRingTexture", "GetDustTexture");
        if (!s.kidaruHeroCutIn) yield return () => Call(typeof(Yurube.KidaruCutIn), "GetBackdropTexture");
        if (!s.midaruHeroCutIn) yield return () => Call(typeof(Yurube.MidaruCutIn), "GetBackdropTexture");
        if (!s.aodaruHeroCutIn) yield return () => Call(typeof(Yurube.AodaruCutIn), "GetBackdropTexture");
        if (!(s.akadaruHeroCutIn && s.aodaruHeroCutIn && s.midaruHeroCutIn && s.kidaruHeroCutIn && s.darumaotoshiHeroCutIn))
            yield return () => Call(typeof(Yurube.SpecialCutIn), "GetFont", "GetSpeedTexture", "GetRingTexture");
        // 実績の表示（リザルト）
        foreach (Yurube.Achievements.AchievementRarity r in Enum.GetValues(typeof(Yurube.Achievements.AchievementRarity)))
        {
            var rarity = r;
            yield return () =>
            {
                Yurube.Achievements.AchievementRarityIcons.IconOf(rarity, false);
                Yurube.Achievements.AchievementRarityIcons.SilhouetteOf(rarity, false);
            };
        }
        yield return () => Yurube.Achievements.AchievementRarityIcons.SpecialIcon();
        yield return () => Call(typeof(Yurube.Achievements.AchievementVisuals), "CardGlow", "CardShine", "LockIcon", "Sparkle", "BarSprite");
        // 音（ファイルが無いときの仮の音）
        foreach (var p in typeof(MatchSounds).GetProperties(BindingFlags.Instance | BindingFlags.Public | BindingFlags.DeclaredOnly))
        {
            var prop = p;
            if (prop.PropertyType == typeof(AudioClip)) yield return () => prop.GetValue(MatchSounds.Instance);
        }
        foreach (var t in new[] { typeof(Nakagawa.GimmickSound), typeof(Nakagawa.BilliardFx), typeof(Nakagawa.NezumiHanabiGimmick) })
            foreach (var p in t.GetProperties(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var prop = p;
                if (prop.PropertyType == typeof(AudioClip)) yield return () => prop.GetValue(null);
            }
    }

    // 1回作ったら使い回す static な関数を、名前で呼んでおく。
    // （ほかの人のスクリプトを書き換えずに済むように名前で呼ぶ。名前が変わって見つからないときは、使うときに作られるだけ）
    static void Call(Type type, params string[] names)
    {
        foreach (var name in names)
        {
            var m = type.GetMethod(name, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, Type.EmptyTypes, null);
            if (m != null) m.Invoke(null, null);
            else Debug.LogWarning($"[AssetPreloader] {type.Name}.{name} が見つかりません（名前が変わったら Generated も直す）");
        }
    }

    // ---------------- モデル ----------------
    static List<GameObject> Models()
    {
        var list = new List<GameObject>();
        void Add(GameObject g) { if (g != null && !list.Contains(g)) list.Add(g); }
        void AddAll(GameObject[] all) { if (all != null) foreach (var g in all) Add(g); }

        var s = GameModelSettings.Current;
        if (s == null) return list;
        if (s.roster != null)
            foreach (var c in s.roster.characters)
            {
                if (c == null) continue;
                Add(c.model); AddAll(c.colorModels);
                Add(c.hammerModel); AddAll(c.hammerColorModels);
                AddAll(c.extraModels);
            }
        AddAll(s.hachimakiModels);
        Add(s.hammerModel); Add(s.cursorHammerModel); Add(s.crownModel);
        return list;
    }

    // ================= シーンが替わるたび =================
    static IEnumerator WarmScene(string scene)
    {
        LoadSounds();
        yield return null;

        var stage = new WarmStage();
        var temp = RuntimeMaterials();
        var list = new List<Material>(temp);
        foreach (var m in Resources.FindObjectsOfTypeAll<Material>())
            if (m != null && CanDraw(m)) list.Add(m);

        int n = 0;
        foreach (var m in list)
        {
            if (m == null) continue;
            // 同じ画像・同じ種類は1回だけ。種類は、光やフォグがシーンごとにちがうので、シーンごとに1回
            bool newKind = s_drawnKinds.Add(scene + "/" + m.shader.name + "/" + string.Join(" ", m.shaderKeywords));
            if (!s_drawn.Add(m.GetHashCode()) && !newKind) continue;
            stage.AddQuad(m, n++);
            if (n < PerFrame) continue;
            stage.Shoot();
            yield return null;
            stage.Clear();
            n = 0;
        }
        if (n > 0)
        {
            stage.Shoot();
            yield return null;
            stage.Clear();
        }

        var match = DarumaMatch.Current;
        if (match != null)
        {
            // 体が出てくるのを待つ（出てこなければあきらめる）
            for (int i = 0; i < 30 && !HasBodies(match); i++) yield return null;
            if (HasBodies(match))
            {
                Try(() => WarmPlayers(match, stage));
                stage.Shoot();
                yield return null;
                stage.Clear();

                // 必殺技で体が光るとき（ハンマー・マントも含めて、いつものマテリアルに発光を足したものに替わる）
                var glow = new List<Material>();
                foreach (var p in match.Players)
                {
                    if (p == null || p.Character == null) continue;
                    foreach (var r in p.Character.GetComponentsInChildren<Renderer>(true))
                        foreach (var m in r.sharedMaterials)
                        {
                            if (m == null || !m.HasProperty("_EmissionColor") || glow.Count >= Columns * 6) continue;
                            var copy = new Material(m);
                            copy.EnableKeyword("_EMISSION");
                            stage.AddQuad(copy, glow.Count);
                            glow.Add(copy);
                        }
                }
                stage.Shoot();
                yield return null;
                temp.AddRange(glow);
            }
        }
        stage.Dispose();
        foreach (var m in temp) Object.Destroy(m);
    }

    // エディタや画面（UI）用のものは描かない
    static bool CanDraw(Material m)
    {
        if (m.shader == null || !m.shader.isSupported) return false;
        string n = m.shader.name;
        return !n.StartsWith("Hidden/") && !n.StartsWith("UI/") && !n.StartsWith("GUI/") && !n.StartsWith("TextMeshPro/") && !n.StartsWith("Skybox/");
    }

    // 演出の途中で new Material(...) されるもの（まだどこにも無いので、同じ種類のマテリアルを作って描く）
    static List<Material> RuntimeMaterials()
    {
        var list = new List<Material> { VfxKit.Mat(VfxKit.SoftDot), VfxKit.AddMat(VfxKit.SoftDot, 1f), VfxKit.AlphaMat(VfxKit.SoftDot) };
        void Add(Shader shader, params string[] keywords)
        {
            if (shader == null) return;
            var m = new Material(shader);
            foreach (var k in keywords) m.EnableKeyword(k);
            list.Add(m);
        }
        var s = MatchVfxSettings.Current;
        Add(s.invertShader); Add(s.koBeamShader); Add(s.koBurstShader);
        foreach (var name in new[] { "Fujihara/SwampGroundClip", "Fujihara/IwaBrokenGround", "Yurube/IwaCrater", "Yurube/IwaCrack", "Yurube/IwaShockwaveRing", "Yurube/TronScorch",
                                     "Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit" })
            Add(Shader.Find(name));
        Add(Shader.Find("Universal Render Pipeline/Unlit"), "_SURFACE_TYPE_TRANSPARENT");
        Add(Shader.Find("Universal Render Pipeline/Particles/Unlit"), "_SURFACE_TYPE_TRANSPARENT");
        Add(Shader.Find("Universal Render Pipeline/Lit"), "_EMISSION");
        return list;
    }

    // ---------------- 試合の参加者 ----------------
    static bool HasBodies(DarumaMatch match)
    {
        if (match == null || match.Players == null || match.Players.Count == 0) return false;
        foreach (var p in match.Players) if (p == null || p.Character == null) return false;
        return true;
    }

    static void WarmPlayers(DarumaMatch match, WarmStage stage)
    {
        var names = new System.Text.StringBuilder();
        var plates = new System.Text.StringBuilder();
        int i = 0;
        foreach (var p in match.Players)
        {
            var visual = p.Character.transform.Find("Visual");
            if (visual != null) stage.Place(AkadaruHeroCutIn.Clone(visual, "Warm", stage.Root), i++);
            if (p.CharacterData != null) { plates.Append(p.CharacterData.displayName); names.Append(p.CharacterData.specialName); }
            // 技名は必殺技の部品が持っている（m_cutInName・m_specialName など）
            foreach (var special in p.Character.GetComponents<Yurube.ISpecialAbility>())
                foreach (var f in special.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                    if (f.FieldType == typeof(string) && f.Name.EndsWith("Name")) names.Append(f.GetValue(special) as string);
        }
        var font = MatchVfxSettings.Current.cutInFont;
        if (font == null || !font.dynamic) return;
        // 大きさは各カットインの文字の大きさ（大きさごとに別の画像になる）
        foreach (int size in new[] { 190, 168, 158 }) font.RequestCharactersInTexture(names.ToString(), size, FontStyle.Bold);
        font.RequestCharactersInTexture(plates.ToString(), 40, FontStyle.Bold);
    }

    // ================= 1回描くための舞台 =================
    // 遠くに並べて、カットインと同じ設定のカメラと、いまのメインカメラと同じ設定のカメラで、小さい画像に撮る
    class WarmStage
    {
        public readonly Transform Root;
        readonly Transform m_items;
        readonly Camera m_cutIn, m_main;
        readonly RenderTexture m_cutInRt, m_mainRt;
        readonly VolumeProfile m_profile;
        static Mesh s_quad;

        public WarmStage()
        {
            Root = new GameObject("AssetPreloaderStage").transform;
            Object.DontDestroyOnLoad(Root.gameObject);
            Root.position = Origin;
            m_items = new GameObject("Items").transform;
            m_items.SetParent(Root, false);

            m_cutInRt = new RenderTexture(256, 144, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            m_cutIn = MakeCamera("CutIn", m_cutInRt, null);
            m_mainRt = new RenderTexture(256, 144, 24);
            m_main = MakeCamera("Main", m_mainRt, Camera.main);

            // カットインの光のにじみ
            var vol = new GameObject("Volume") { layer = Layer }.AddComponent<Volume>();
            vol.transform.SetParent(Root, false);
            vol.isGlobal = true;
            m_profile = ScriptableObject.CreateInstance<VolumeProfile>();
            m_profile.Add<Bloom>(true).intensity.Override(1.5f);
            m_profile.Add<Vignette>(true).intensity.Override(0.38f);
            vol.sharedProfile = m_profile;
        }

        Camera MakeCamera(string name, RenderTexture rt, Camera like)
        {
            var cam = new GameObject(name).AddComponent<Camera>();
            if (like != null) cam.CopyFrom(like);
            cam.transform.SetParent(Root, false);
            cam.transform.localPosition = new Vector3(0f, 0f, -14f);
            cam.transform.localRotation = Quaternion.identity;
            cam.orthographic = false;
            cam.fieldOfView = 60f;
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 60f;
            cam.cullingMask = 1 << Layer;
            cam.targetTexture = rt;
            cam.enabled = false;
            var data = cam.GetUniversalAdditionalCameraData();
            data.renderPostProcessing = true;
            data.renderShadows = like != null;
            if (like == null) data.volumeLayerMask = 1 << Layer;
            return cam;
        }

        // 次に描かれるフレームで撮る
        public void Shoot()
        {
            m_cutIn.enabled = true;
            m_main.enabled = true;
        }

        public void AddQuad(Material mat, int index)
        {
            if (s_quad == null) s_quad = Resources.GetBuiltinResource<Mesh>("Quad.fbx");
            // 1つのマテリアルでも、MaterialPropertyBlock が付いているか（色を個別に変えているか）で描き方（シェーダーの種類）が変わるので、両方描く
            for (int i = 0; i < 2; i++)
            {
                var go = new GameObject("Quad", typeof(MeshFilter), typeof(MeshRenderer));
                go.GetComponent<MeshFilter>().sharedMesh = s_quad;
                var r = go.GetComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                if (i == 1)
                {
                    var block = new MaterialPropertyBlock();
                    block.SetFloat("_AssetPreloaderDummy", 1f);
                    r.SetPropertyBlock(block);
                }
                Place(go.transform, index);
                go.transform.localPosition += Vector3.right * (0.5f * i);
                go.transform.localScale = Vector3.one * 0.45f;
            }
        }

        public void AddModel(GameObject model, int index) => Place(Object.Instantiate(model).transform, index);

        public void Place(Transform t, int index)
        {
            t.SetParent(m_items, false);
            t.localPosition = new Vector3((index % Columns - (Columns - 1) * 0.5f) * 1.2f, 3.5f - index / Columns * 1.2f, 0f);
            foreach (var r in t.GetComponentsInChildren<Transform>(true)) r.gameObject.layer = Layer;
        }

        // 撮り終わったものを片づける
        public void Clear()
        {
            m_cutIn.enabled = false;
            m_main.enabled = false;
            foreach (Transform c in m_items) { c.gameObject.SetActive(false); Object.Destroy(c.gameObject); }
        }

        public void Dispose()
        {
            m_cutIn.targetTexture = null;
            m_main.targetTexture = null;
            Object.Destroy(Root.gameObject);
            Object.Destroy(m_profile);
            m_cutInRt.Release(); Object.Destroy(m_cutInRt);
            m_mainRt.Release(); Object.Destroy(m_mainRt);
        }
    }
}
