using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// あかだるの必殺技「熱血乱舞」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// SpecialHeroCutInRouter（ゆるべさんの SpecialCutIn の差し替え口）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・ゲームは止まる（Nakahira.TimeStop）。止まっている間もこの演出は進む（unscaledTime）
//  ・試合中のあかだる（頭・ハンマー）をそのまま複製して、専用の舞台で動かす
//  ・技名は画面の下に、効果音と一緒に1文字ずつ叩きつけるように出て、最後まで出しっぱなし
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.55 構え　　：下からあおる。黒赤の背景。あかだるが跳ねて構える
//    B 0.55〜1.75 炎の解放：まわりを回るカメラ。ハンマーを横に伸ばして体ごと回転、どんどん速く。炎が渦を巻く
//    C 1.75〜2.70 紅蓮の陣：少し上から。炎のハンマーが1本ずつ現れて5本で体の周りを回る。背後に巨大な炎のあかだる
//    D 2.70〜3.50 乱舞　　：正面。ハンマーの輪が広がりながら高速回転し、横なぎの閃光が3連発。最後は白く飛んで試合へ
// 背景の画像・効果音の作り方は、お手本の DaruKingHeroCutIn のものを使う。
public class AkadaruHeroCutIn : MonoBehaviour
{
    const int Layer = 30;
    const float Total = 3.5f;
    const float ShortTotal = 1.25f;
    const float ShortShotDAt = 0.30f;
    const float ShotB = 0.55f, ShotC = 1.75f, ShotD = 2.7f;
    const float LetterStart = 0.62f;
    const float ShortLetterStart = 0.12f;
    const float ShortLetterInterval = 0.055f;
    const int HammerCount = 5;                    // 熱血乱舞の本数（AkadaruHammerStorm と同じ）
    static readonly float[] HitTimes = { 2.84f, 2.98f, 3.12f };   // 乱舞の3連撃
    static readonly float[] HitAngles = { -12f, 14f, -3f };       // 横なぎの閃光の傾き

    // 確認用：0 以上ならこの時刻で止めて見せる（エディタでの撮影用）
    public static float DebugFreezeAt = -1f;

    static AkadaruHeroCutIn s_instance;
    // ストーリー用・対戦用(Yurube): 初回のみフル尺、2回目以降は短縮版にするための試合追跡
    static Nakahira.DarumaMatch s_lastFullMatch;
    static bool s_lastFullLab;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; s_lastFullMatch = null; s_lastFullLab = false; }

    internal static bool IsPlaying => s_instance != null && s_instance.m_active;

    // 名札に出すキャラの名前（キャラのデータの displayName。見つからなければ fallback）
    internal static string CharacterName(Nakahira.DarumaCharacter character, string fallback)
    {
        var match = Nakahira.DarumaMatch.Current;
        if (match != null)
            foreach (var p in match.Players)
                if (p != null && p.Character == character && p.CharacterData != null && !string.IsNullOrEmpty(p.CharacterData.displayName))
                    return p.CharacterData.displayName;
        return fallback;
    }

    // SpecialCutIn はほかの技でも使うので、あかだるの「熱血乱舞」のときだけ受け持つ
    internal static bool TryShow(string specialName, Nakahira.DarumaCharacter character)
    {
        if (!MatchVfxSettings.Current.akadaruHeroCutIn || character == null) return false;
        var special = character.GetComponent<Yurube.AkadaruSpecial>();
        if (special == null || !special.UsesHammerStorm) return false;
        if (s_instance == null)
        {
            var go = new GameObject("AkadaruHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<AkadaruHeroCutIn>();
        }
        return s_instance.Play(specialName, character);
    }

    // ---------------- 状態 ----------------
    bool m_active;
    bool m_short;
    string m_name = "";
    string m_charaName = "";
    int m_lettersShown, m_hitsDone, m_hammersShown;
    bool m_nameSe, m_chargeSe, m_cutB, m_cutC, m_cutD;
    float m_shake, m_age, m_fireCarry;

    GameObject m_stage;
    Camera m_camera;
    RenderTexture m_rt;
    Transform m_hero, m_heroPivot, m_giant, m_giantPivot;
    Transform m_bgBase, m_bgRays, m_aura;
    Material m_bgBaseMat, m_bgRaysMat, m_ghostMat, m_ringMat;
    readonly Transform[] m_hammers = new Transform[HammerCount];   // 炎のハンマーの輪
    readonly Transform[] m_hammerGlows = new Transform[HammerCount];
    readonly Transform[] m_eyes = new Transform[2];                // 巨大なあかだるの光る目
    readonly List<Transform> m_rings = new List<Transform>();
    readonly List<float> m_ringStart = new List<float>();
    ParticleSystem m_flames, m_embers, m_sparks;
    AudioSource m_audio, m_letterAudio;
    readonly List<Object> m_owned = new List<Object>();

    static AudioClip s_letterSe, s_nameSe, s_chargeSe, s_slashSe, s_whooshSe;

    // 炎の色（1P の赤のときの色）。ほかのプレイヤーは Tint で色相をそのプレイヤーの色へずらす
    Color BlackRed = new Color(0.12f, 0.01f, 0.02f);
    Color Crimson = new Color(0.24f, 0.01f, 0.03f);
    Color DeepNight = new Color(0.07f, 0.01f, 0.07f);
    Color Fire = new Color(1f, 0.38f, 0.06f);
    Color Flame = new Color(1f, 0.7f, 0.15f);
    Color Core = new Color(1f, 0.95f, 0.8f);

    // ---------------- プレイヤーの色 ----------------
    // 炎の色は赤〜橙（色相 0〜0.12）。プレイヤーの色相を中心に、幅を少し狭めて写す（青なら青〜紫の炎）
    const float FireBaseHue = 0.02f;
    bool m_tint;
    float m_hue, m_satScale = 1f;
    Color m_player = new Color(0.93f, 0.27f, 0.25f);

    void SetPlayerColor(Nakahira.DarumaCharacter character)
    {
        m_player = DaruKingHeroCutIn.PlayerColor(character, new Color(0.93f, 0.27f, 0.25f));
        Color.RGBToHSV(m_player, out float h, out float s, out _);
        float diff = Mathf.Abs(Mathf.DeltaAngle(h * 360f, FireBaseHue * 360f));
        m_tint = diff > 15f || s < 0.15f;   // 赤のプレイヤー（とプレイヤーがいないとき）は元の炎のまま
        m_hue = h;
        m_satScale = s < 0.15f ? 0.12f : 1f;   // 白・灰のプレイヤーは白い炎
        BlackRed = Tint(new Color(0.12f, 0.01f, 0.02f));
        Crimson = Tint(new Color(0.24f, 0.01f, 0.03f));
        DeepNight = Tint(new Color(0.07f, 0.01f, 0.07f));
        Fire = Tint(new Color(1f, 0.38f, 0.06f));
        Flame = Tint(new Color(1f, 0.7f, 0.15f));
        Core = Tint(new Color(1f, 0.95f, 0.8f));
        m_flameA = Tint(new Color(1f, 0.18f, 0.03f, 0.75f));
        m_flameB = Tint(new Color(1f, 0.45f, 0.08f, 0.75f));
    }
    Color m_flameA, m_flameB;   // 立ちのぼる炎の粒の2色

    // 赤の炎の色を、プレイヤーの色の炎にする（明るさ・透明度はそのまま）
    Color Tint(Color c)
    {
        if (!m_tint) return c;
        Color.RGBToHSV(c, out float h, out float s, out float v);
        float off = Mathf.DeltaAngle(FireBaseHue * 360f, h * 360f) / 360f;   // 炎の中での色のずれ（-0.1〜+0.12 くらい）
        float nh = Mathf.Repeat(m_hue + off * 0.6f, 1f);
        var r = Color.HSVToRGB(nh, s * m_satScale, v);
        r.a = c.a;
        return r;
    }

    // ---------------- 始める・終わる ----------------
    bool Play(string specialName, Nakahira.DarumaCharacter character)
    {
        Transform visual = character.transform.Find("Visual");
        if (visual == null) return false;

        if (m_active) Cleanup();
        else Nakahira.TimeStop.Begin(this, 0f);

        m_active = true;
        var match = Nakahira.DarumaMatch.Current;
        bool alreadyFull = match != null ? ReferenceEquals(s_lastFullMatch, match) : s_lastFullLab;
        m_short = MatchVfxSettings.Current.akadaruShortRepeat && alreadyFull;
        if (!m_short)
        {
            if (match != null) s_lastFullMatch = match;
            else s_lastFullLab = true;
        }
        m_age = 0f;
        m_name = string.IsNullOrEmpty(specialName) ? "熱血乱舞" : specialName;
        m_charaName = CharacterName(character, "あつだる");
        m_lettersShown = m_hitsDone = m_hammersShown = 0;
        m_nameSe = m_chargeSe = m_cutB = m_cutC = m_cutD = false;
        m_shake = 0.6f;
        m_fireCarry = 0f;
        SetPlayerColor(character);   // 炎・化身・技名の色はプレイヤーの色
        Build(visual);
        if (m_short)
        {
            m_cutB = true;
            m_chargeSe = true;
            m_cutC = true;
            m_hammersShown = HammerCount;
        }
        m_audio.pitch = 1f;
        PlaySe(DaruKingHeroCutIn.Clip(MatchVfxSettings.Current.cutInChargeSe, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.8f);
        return true;
    }

    void End()
    {
        if (!m_active) return;
        m_active = false;
        Cleanup();
        Nakahira.TimeStop.End(this);
    }

    void OnDisable() => End();

    void Cleanup()
    {
        if (m_camera != null) m_camera.targetTexture = null;
        if (m_stage != null) Destroy(m_stage);
        foreach (var o in m_owned) if (o != null) Destroy(o);
        m_owned.Clear();
        if (m_rt != null) { m_rt.Release(); Destroy(m_rt); }
        m_stage = null; m_camera = null; m_rt = null;
        m_hero = m_heroPivot = m_giant = m_giantPivot = null;
        m_rings.Clear(); m_ringStart.Clear();
    }

    // ---------------- 舞台を作る ----------------
    void Build(Transform visual)
    {
        m_stage = new GameObject("AkadaruCutInStage");
        m_stage.transform.position = new Vector3(20000f, 20000f, 20000f);

        m_rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
        m_rt.Create();

        var camGo = new GameObject("AkadaruCutInCamera");
        camGo.transform.SetParent(m_stage.transform, false);
        m_camera = camGo.AddComponent<Camera>();
        m_camera.clearFlags = CameraClearFlags.SolidColor;
        m_camera.backgroundColor = Color.black;
        m_camera.cullingMask = 1 << Layer;
        m_camera.nearClipPlane = 0.05f;
        m_camera.farClipPlane = 80f;
        m_camera.targetTexture = m_rt;
        var camData = m_camera.GetUniversalAdditionalCameraData();
        camData.renderPostProcessing = true;
        camData.volumeLayerMask = 1 << Layer;   // この舞台の光のにじみだけ
        camData.renderShadows = false;

        // 光のにじみ（この舞台だけの Volume）
        var volGo = new GameObject("AkadaruCutInVolume") { layer = Layer };
        volGo.transform.SetParent(m_stage.transform, false);
        var volume = volGo.AddComponent<Volume>();
        volume.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        m_owned.Add(profile);
        var bloom = profile.Add<Bloom>(true);
        bloom.intensity.Override(1.4f);
        bloom.threshold.Override(0.95f);
        bloom.scatter.Override(0.65f);
        bloom.tint.Override(Tint(new Color(1f, 0.7f, 0.5f)));
        var vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.34f);
        vignette.color.Override(Tint(new Color(0.08f, 0f, 0f)));
        volume.sharedProfile = profile;

        AddLight(new Vector3(-1.5f, 2.6f, -2.5f), Tint(new Color(1f, 0.8f, 0.65f)), 5f, 9f);
        AddLight(new Vector3(2.2f, 1.2f, 1.2f), Tint(new Color(1f, 0.35f, 0.1f)), 7f, 7f);

        // 背景（カメラの子。遠くに置いた大きな板）
        m_bgBaseMat = VfxKit.Mat(DaruKingHeroCutIn.Gradient());
        m_bgBaseMat.renderQueue = 1000;
        m_owned.Add(m_bgBaseMat);
        m_bgBase = MakeQuad("Bg", m_bgBaseMat, camGo.transform).transform;
        m_bgRaysMat = VfxKit.AddMat(DaruKingHeroCutIn.Rays(), 1.4f);
        m_bgRaysMat.renderQueue = 1001;
        m_bgRaysMat.SetFloat("_ZTest", (float)CompareFunction.Always);
        m_owned.Add(m_bgRaysMat);
        m_bgRays = MakeQuad("BgRays", m_bgRaysMat, camGo.transform).transform;

        // あかだる（試合のものを複製）
        m_hero = Clone(visual, "Hero", m_stage.transform);
        m_heroPivot = FindChild(m_hero, "HammerPivot");

        // 背後の巨大な炎のあかだる（同じ形を、光る材質で）
        m_ghostMat = VfxKit.AddMat(Texture2D.whiteTexture, 0.7f);
        m_owned.Add(m_ghostMat);
        m_giant = Clone(visual, "Giant", m_stage.transform);
        foreach (var r in m_giant.GetComponentsInChildren<Renderer>(true))
        {
            var mats = new Material[r.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = m_ghostMat;
            r.sharedMaterials = mats;
        }
        m_giantPivot = FindChild(m_giant, "HammerPivot");
        m_giant.gameObject.SetActive(false);
        for (int i = 0; i < m_eyes.Length; i++)
        {
            var eyeMat = VfxKit.AddMat(VfxKit.SoftDot, 3f);
            m_owned.Add(eyeMat);
            m_eyes[i] = MakeQuad("GiantEye" + i, eyeMat, m_stage.transform).transform;
            m_eyes[i].gameObject.SetActive(false);
        }

        // 足元から立ちのぼる炎の光
        var auraMat = VfxKit.AddMat(VfxKit.SoftDot, 2f);
        m_owned.Add(auraMat);
        m_aura = MakeQuad("Aura", auraMat, m_stage.transform).transform;

        // 炎のハンマー5本（手持ちのハンマーの複製）と、頭の部分の光
        for (int i = 0; i < HammerCount; i++)
        {
            if (m_heroPivot != null)
            {
                var h = Instantiate(m_heroPivot.gameObject, m_stage.transform, false);
                h.name = "FireHammer" + i;
                m_hammers[i] = h.transform;
                h.SetActive(false);
            }
            var glowMat = VfxKit.AddMat(VfxKit.SoftDot, 2.2f);
            m_owned.Add(glowMat);
            m_hammerGlows[i] = MakeQuad("HammerGlow" + i, glowMat, m_stage.transform).transform;
            m_hammerGlows[i].gameObject.SetActive(false);
        }

        m_ringMat = VfxKit.AddMat(VfxKit.Ring, 3f);
        m_owned.Add(m_ringMat);

        m_flames = Particles("AkaFlames", VfxKit.SoftDot, 0.2f, -0.05f, 0.12f, 2.2f);
        m_embers = Particles("AkaEmbers", VfxKit.SoftDot, 0.2f, -0.08f, 0.05f, 3.5f);
        m_sparks = Particles("AkaSparks", VfxKit.SoftDot, 0.3f, 0.5f, 0.03f, 3f);

        if (m_audio == null)
        {
            m_audio = gameObject.AddComponent<AudioSource>();
            m_audio.playOnAwake = false;
            m_audio.spatialBlend = 0f;
            m_audio.ignoreListenerPause = true;
        }
        m_letterAudio = DaruKingHeroCutIn.LetterSource(gameObject, m_letterAudio);
    }

    internal static Transform Clone(Transform source, string name, Transform parent)
    {
        // 止めた入れ物の中で複製して、動き出す前にスクリプトを外す
        var holder = new GameObject("CloneHolder");
        holder.SetActive(false);
        var go = Instantiate(source.gameObject, holder.transform, false);
        go.name = name;

        // 頭の色（MaterialPropertyBlock）を写す。点滅で消えていても出す
        var src = source.GetComponentsInChildren<Renderer>(true);
        var dst = go.GetComponentsInChildren<Renderer>(true);
        var block = new MaterialPropertyBlock();
        for (int i = 0; i < dst.Length; i++)
        {
            dst[i].enabled = true;
            dst[i].shadowCastingMode = ShadowCastingMode.Off;
            if (i >= src.Length || !src[i].HasPropertyBlock()) continue;
            src[i].GetPropertyBlock(block); dst[i].SetPropertyBlock(block);
            for (int m = 0; m < src[i].sharedMaterials.Length; m++) { src[i].GetPropertyBlock(block, m); dst[i].SetPropertyBlock(block, m); }
        }

        DaruKingHeroCutIn.StripOutlineMaterials(go);   // 試合のプレイヤーの輪郭（色一色のシルエット）は映さない
        // 積み木は複製しない（頭だけにする）
        var stack = FindChild(go.transform, "Stack");
        if (stack != null)
            for (int i = stack.childCount - 1; i >= 0; i--)
                if (stack.GetChild(i).name != "Head") DestroyImmediate(stack.GetChild(i).gameObject);

        DaruKingHeroCutIn.StripScripts(go);
        foreach (var b in go.GetComponentsInChildren<Behaviour>(true)) if (!(b is Animator)) b.enabled = false;
        foreach (var tr in go.GetComponentsInChildren<TrailRenderer>(true)) tr.enabled = false;
        go.transform.SetParent(parent, false);
        Destroy(holder);
        foreach (var c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
        foreach (var rb in go.GetComponentsInChildren<Rigidbody>(true)) { rb.isKinematic = true; rb.detectCollisions = false; }
        foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;

        // 積み木の数で頭の高さが変わるので、積み木が無いときの高さにそろえる
        var head = FindChild(go.transform, "Head");
        if (head != null) head.localPosition = new Vector3(0f, 0.45f, 0f);
        go.transform.localPosition = Vector3.zero;
        go.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);   // 顔（+Z）をカメラ（-Z 側）へ向ける
        go.transform.localScale = Vector3.one;
        return go.transform;
    }

    internal static Transform FindChild(Transform root, string name)
    {
        foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name) return t;
        return null;
    }

    void AddLight(Vector3 local, Color color, float intensity, float range)
    {
        var go = new GameObject("CutInLight");
        go.transform.SetParent(m_stage.transform, false);
        go.transform.localPosition = local;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = color;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
    }

    internal static GameObject MakeQuad(string name, Material mat, Transform parent)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        DestroyImmediate(go.GetComponent<Collider>());
        go.layer = Layer;
        go.transform.SetParent(parent, false);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    ParticleSystem Particles(string name, Texture tex, float grow, float gravity, float stretch, float intensity)
    {
        var ps = VfxKit.CreateSystem(name, m_stage.transform, true, tex, 1500, grow, gravity, true, stretch, intensity);
        ps.gameObject.layer = Layer;
        m_owned.Add(ps.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        return ps;
    }

    float Duration => m_short ? ShortTotal : Total;

    float ToTimelineAge(float age)
    {
        if (!m_short) return age;
        if (age < ShortShotDAt) return (age / ShortShotDAt) * ShotB;
        float u = Mathf.Clamp01((age - ShortShotDAt) / Mathf.Max(0.01f, ShortTotal - ShortShotDAt));
        return Mathf.Lerp(ShotD, Total, u);
    }

    // ---------------- 毎フレーム ----------------
    void Update()
    {
        if (!m_active) return;
        if (m_stage == null) { End(); return; }   // 途中でシーンが切り替わって、舞台が無くなった（時間を止めたままにしない）
        // 時間は1フレームずつ（最大 1/20 秒）進める。始めの準備で時間がかかっても、演出が飛ばないように
        float dt = DebugFreezeAt >= 0f ? 1f / 60f : Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (DebugFreezeAt < 0f) m_age += dt;
        float age = DebugFreezeAt >= 0f ? DebugFreezeAt : m_age;
        if (age >= Duration) { End(); return; }
        float sceneAge = ToTimelineAge(age);
        m_shake = Mathf.MoveTowards(m_shake, 0f, dt * 2.2f);

        Events(age, sceneAge);
        AnimateHero(sceneAge);
        AnimateCamera(sceneAge);
        AnimateBackground(sceneAge);
        AnimateHammers(sceneAge);
        AnimateEffects(sceneAge, dt);
    }

    void Events(float rawAge, float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB) { m_cutB = true; m_shake = 0.4f; SpawnRing(age); }
        if (!m_chargeSe && age >= ShotB + 0.05f)
        {
            m_chargeSe = true;
            m_audio.pitch = 0.85f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.7f);
        }

        // 技名を1文字ずつ（効果音つき）
        float letterStart = m_short ? ShortLetterStart : LetterStart;
        float interval = m_short ? ShortLetterInterval : Mathf.Max(0.03f, s.cutInLetterInterval);
        int want = Mathf.Clamp(Mathf.FloorToInt((rawAge - letterStart) / interval) + 1, 0, m_name.Length);
        while (m_lettersShown < want)
        {
            m_lettersShown++;
            if (char.IsWhiteSpace(m_name[m_lettersShown - 1])) continue;
            DaruKingHeroCutIn.PlayLetter(m_letterAudio, DaruKingHeroCutIn.Clip(s.cutInLetterSe, ref s_letterSe, DaruKingHeroCutIn.MakeLetter));
            m_shake = Mathf.Max(m_shake, 0.22f);
        }
        if (!m_nameSe && m_lettersShown >= m_name.Length && rawAge >= letterStart + interval * m_name.Length)
        {
            m_nameSe = true;
            m_audio.pitch = 1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInNameSe, ref s_nameSe, DaruKingHeroCutIn.MakeName), 0.85f);
            m_shake = Mathf.Max(m_shake, 0.35f);
        }

        if (!m_cutC && age >= ShotC) { m_cutC = true; m_shake = 0.5f; m_giant.gameObject.SetActive(true); SpawnRing(age); }
        if (!m_cutD && age >= ShotD) { m_cutD = true; m_shake = 0.4f; if (m_giant != null) m_giant.gameObject.SetActive(false); if (m_short) SpawnRing(age); }

        // 炎のハンマーが1本ずつ現れる（現れるたびに火花と音）
        int hammers = m_short ? HammerCount : Mathf.Clamp(Mathf.FloorToInt((age - ShotC - 0.08f) / 0.13f) + 1, 0, HammerCount);
        while (m_hammersShown < hammers)
        {
            int i = m_hammersShown++;
            m_audio.pitch = 1.2f + 0.08f * i;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.6f);
            m_shake = Mathf.Max(m_shake, 0.3f);
        }

        // 乱舞の3連撃
        while (m_hitsDone < HitTimes.Length && age >= HitTimes[m_hitsDone])
        {
            bool last = m_hitsDone == HitTimes.Length - 1;
            m_audio.pitch = last ? 0.9f : 1.25f - 0.1f * m_hitsDone;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), last ? 1f : 0.7f);
            m_shake = last ? 1f : 0.7f;
            SpawnRing(age);
            Vector3 at = m_stage.transform.TransformPoint(0f, 0.7f, -0.3f);
            for (int i = 0; i < (last ? 140 : 50); i++)
                VfxKit.Emit(m_sparks, at, Random.onUnitSphere * Random.Range(4f, 12f), Random.Range(0.05f, 0.13f), Random.Range(0.25f, 0.7f), Random.value < 0.6f ? Fire : Flame);
            m_hitsDone++;
        }
    }

    // あかだるの動き（跳ねて構える → 体ごと回転 → ハンマーを掲げる → 回りながら薙ぎ払う）
    void AnimateHero(float age)
    {
        if (m_hero == null) return;
        Vector3 pos = Vector3.zero;
        Vector3 scale = Vector3.one;
        float yaw = 0f, leanX = 0f;
        Pose hammer = ReadyPose;

        if (age < ShotB)
        {
            float u = age / ShotB;
            float hop = Mathf.Sin(Mathf.Clamp01((u - 0.15f) / 0.6f) * Mathf.PI);
            pos.y = 0.5f * hop;
            float squash = u < 0.15f ? Mathf.Sin(u / 0.15f * Mathf.PI) : (u > 0.75f ? Mathf.Sin((u - 0.75f) / 0.25f * Mathf.PI) * 0.7f : 0f);
            scale = new Vector3(1f + 0.14f * squash, 1f - 0.18f * squash + 0.08f * hop, 1f + 0.14f * squash);
            yaw = Mathf.Lerp(40f, 0f, Ease(u));
        }
        else if (age < ShotC)
        {
            // ハンマーを真横に伸ばして、どんどん速く回る（回数は整数なので、最後は必ず正面に戻る）
            float u = (age - ShotB) / (ShotC - ShotB);
            yaw = 360f * MatchVfxSettings.Current.akadaruChargeTurns * u * u;
            leanX = 8f * Mathf.Clamp01(u * 3f);
            pos.y = 0.12f * Mathf.Clamp01(u * 2f);
            hammer = Blend(ReadyPose, SidePose, Ease(Mathf.Clamp01(u * 5f)));
        }
        else if (age < ShotD)
        {
            // ハンマーを掲げて、力がたまって震える
            float u = Mathf.Clamp01((age - ShotC) / 0.3f);
            float tremble = Mathf.Clamp01((age - ShotC) / (ShotD - ShotC));
            pos.x = Mathf.Sin(age * 70f) * 0.015f * tremble;
            pos.y = 0.15f + 0.04f * Mathf.Sin(age * 7f);
            leanX = -8f * Ease(u);
            hammer = Blend(SidePose, RaisedPose, Ease(u));
        }
        else
        {
            // 回りながら横に薙ぎ払う。最後の一撃でぴたっと止まって決める
            float u = Mathf.Clamp01((age - ShotD) / (HitTimes[2] - ShotD));
            yaw = 360f * MatchVfxSettings.Current.akadaruSweepTurns * Ease(u);
            leanX = 10f * (1f - Mathf.Clamp01((age - HitTimes[2]) / 0.3f));
            hammer = age < HitTimes[2] ? SidePose : FinishPose;
            float after = Mathf.Clamp01((age - HitTimes[2]) / 0.25f);
            if (age >= HitTimes[2]) scale = new Vector3(1f + 0.12f * (1f - after), 1f - 0.14f * (1f - after), 1f + 0.12f * (1f - after));
        }

        m_hero.localPosition = pos;
        m_hero.localScale = scale;
        m_hero.localRotation = Quaternion.Euler(0f, 180f + yaw, 0f) * Quaternion.Euler(leanX, 0f, 0f);

        if (m_heroPivot == null) return;
        m_heroPivot.localPosition = hammer.position;
        m_heroPivot.localRotation = hammer.rotation;
    }

    // ハンマーの構え（あかだるから見た向き。+Z が前、+X が右）
    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.45f, 0.8f, 0.25f), Vector3.up));
    static readonly Pose SidePose = new Pose(new Vector3(0.55f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(1f, 0.05f, 0f), Vector3.up));
    static readonly Pose RaisedPose = new Pose(new Vector3(0.45f, 0.85f, 0f), Quaternion.LookRotation(new Vector3(0.25f, 1f, -0.05f), Vector3.back));
    static readonly Pose FinishPose = new Pose(new Vector3(0.45f, 0.5f, 0.35f), Quaternion.LookRotation(new Vector3(0.85f, -0.05f, 0.5f), Vector3.up));

    static Pose Blend(Pose a, Pose b, float t) => new Pose(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));
    static float Ease(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }

    void AnimateCamera(float age)
    {
        if (m_camera == null) return;
        Vector3 pos, look;
        float fov;
        if (age < ShotB)
        {
            float u = age / ShotB;
            float follow = m_hero != null ? m_hero.localPosition.y * 0.8f : 0f;
            // 顔のアップ：近くから少しあおって、寄りながら跳ねるのを追いかける
            pos = Vector3.Lerp(new Vector3(-0.9f, 0.2f, -2.0f), new Vector3(-0.6f, 0.28f, -1.5f), Ease(u)) + Vector3.up * follow * 0.6f;
            look = new Vector3(-0.05f, 0.55f + follow, 0f);
            fov = 46f;
        }
        else if (age < ShotC)
        {
            float u = (age - ShotB) / (ShotC - ShotB);
            float ang = Mathf.Lerp(40f, -35f, u) * Mathf.Deg2Rad;
            float r = Mathf.Lerp(4.4f, 3.6f, u);
            pos = new Vector3(Mathf.Sin(ang) * r, Mathf.Lerp(0.7f, 1.5f, u), -Mathf.Cos(ang) * r);
            look = new Vector3(0f, 0.75f, 0f);
            fov = 50f;
        }
        else if (age < ShotD)
        {
            float u = (age - ShotC) / (ShotD - ShotC);
            pos = Vector3.Lerp(new Vector3(0.5f, 2.6f, -5.6f), new Vector3(0.2f, 2.2f, -5.0f), Ease(u));
            look = new Vector3(0f, 1.15f, 0f);
            fov = 58f;
        }
        else
        {
            float u = Mathf.Clamp01((age - ShotD) / (Total - ShotD));
            // 広がるハンマーの輪の上から見る（手前のハンマーで顔が隠れないように）
            pos = Vector3.Lerp(new Vector3(0f, 1.8f, -5.6f), new Vector3(0f, 1.45f, -4.7f), Ease(u));
            look = new Vector3(0f, 0.6f, 0f);
            fov = 50f;
        }
        var t = m_camera.transform;
        t.localPosition = pos;
        t.LookAt(m_stage.transform.TransformPoint(look));
        // 回転中と乱舞は画面を少し傾けて勢いを出す
        if (age >= ShotB && age < ShotC) t.Rotate(0f, 0f, 7f, Space.Self);
        else if (age >= ShotD) t.Rotate(0f, 0f, -5f, Space.Self);
        m_camera.fieldOfView = fov;

        // 背景の板をカメラの視界いっぱいに
        float d = 40f;
        float h = 2f * d * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.4f;
        if (m_bgBase != null) { m_bgBase.localPosition = new Vector3(0f, 0f, d); m_bgBase.localRotation = Quaternion.identity; m_bgBase.localScale = new Vector3(h * 16f / 9f, h, 1f); }
        if (m_bgRays != null) { m_bgRays.localPosition = new Vector3(0f, 0f, d - 1f); m_bgRays.localScale = new Vector3(h * 1.9f, h * 1.9f, 1f); }
    }

    void AnimateBackground(float age)
    {
        Color baseCol, raysCol;
        float spin;
        if (age < ShotB) { baseCol = BlackRed; raysCol = Tint(new Color(1f, 0.2f, 0.1f, 0.25f)); spin = 25f; }
        else if (age < ShotC)
        {
            // 回転に合わせて、背景の光線もどんどん速く回る
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            baseCol = Color.Lerp(BlackRed, Crimson, u);
            raysCol = new Color(Fire.r, Fire.g, Fire.b, Mathf.Lerp(0.2f, 0.42f, u));
            spin = 40f + 80f * u;
        }
        else if (age < ShotD) { baseCol = DeepNight; raysCol = Tint(new Color(1f, 0.15f, 0.2f, 0.22f)); spin = 18f; }
        else
        {
            float flash = 0f;
            foreach (var hit in HitTimes) flash = Mathf.Max(flash, Mathf.Clamp01(1f - Mathf.Abs(age - hit) / 0.1f));
            baseCol = Color.Lerp(Tint(new Color(0.22f, 0.02f, 0.02f)), Fire, flash);
            raysCol = Tint(new Color(1f, 0.6f, 0.2f, 0.45f + 0.45f * flash));
            spin = 150f;
        }
        if (m_bgBaseMat != null) m_bgBaseMat.color = baseCol;
        if (m_bgRaysMat != null) m_bgRaysMat.color = raysCol;
        if (m_bgRays != null) m_bgRays.localRotation = Quaternion.Euler(0f, 0f, age * spin);
    }

    // 炎のハンマー5本の輪（C で1本ずつ現れて回り、D で広がりながら高速回転）
    void AnimateHammers(float age)
    {
        var camRot = m_camera.transform.rotation;
        float spread = Mathf.Clamp01((age - ShotD) / 0.4f);
        // C はゆっくり、D から一気に速く回る
        float orbit = ((age - ShotC) * 200f + Mathf.Max(0f, age - ShotD) * 700f) * MatchVfxSettings.Current.akadaruHammerSpin;
        float radius = 1.05f + 0.35f * Ease(spread);
        for (int i = 0; i < HammerCount; i++)
        {
            bool on = age >= ShotC && i < m_hammersShown;
            if (m_hammers[i] != null) m_hammers[i].gameObject.SetActive(on);
            m_hammerGlows[i].gameObject.SetActive(on);
            if (!on || m_hammers[i] == null) continue;

            float born = ShotC + 0.08f + 0.13f * i;
            float appear = Mathf.Clamp01((age - born) / 0.15f);
            float yaw = 360f * i / HammerCount + orbit;
            float rad = yaw * Mathf.Deg2Rad;
            var h = m_hammers[i];
            h.localPosition = new Vector3(Mathf.Sin(rad) * radius, 0.68f, Mathf.Cos(rad) * radius);
            // 本番の熱血乱舞と同じ向き（外へ伸ばして、柄を軸に頭をひねる）
            h.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(10f, 0f, 0f) * Quaternion.Euler(0f, 0f, 90f);
            h.localScale = Vector3.one * Mathf.Lerp(2.4f, 1.25f, Ease(appear));

            Vector3 head = h.TransformPoint(0f, 0f, 1.2f);
            float flare = 1f - appear;   // 現れた瞬間は大きく光る
            SetBillboard(m_hammerGlows[i], head, camRot, 0.9f + 2.5f * flare, new Color(Fire.r, Fire.g, Fire.b, 0.55f + 0.4f * flare));
        }
    }

    // 炎・火の粉・足元の光・衝撃波
    void AnimateEffects(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 root = m_stage.transform.position;
        float charge = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
        float pulse = 1f + 0.1f * Mathf.Sin(age * 35f);

        // 足元の炎の光
        SetBillboard(m_aura, root + new Vector3(0f, 0.35f, 0.4f), camRot, (1.2f + 1.8f * charge) * pulse,
            new Color(Fire.r, Fire.g, Fire.b, age < ShotB ? 0.2f : 0.3f));

        if (dt > 0f)
        {
            // 体のまわりに渦を巻いて立ちのぼる炎（B 以降）
            float rate = age < ShotB ? 25f : age < ShotC ? Mathf.Lerp(80f, 220f, charge) : 90f;
            m_fireCarry += rate * dt;
            while (m_fireCarry >= 1f)
            {
                m_fireCarry -= 1f;
                float a = Random.Range(0f, Mathf.PI * 2f);
                float r = Random.Range(0.55f, 1.15f);
                var radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var tangent = Vector3.Cross(Vector3.up, radial);
                Vector3 from = root + radial * r + Vector3.up * Random.Range(-0.1f, 0.4f);
                VfxKit.Emit(m_flames, from, tangent * Random.Range(1.5f, 4f) * (0.4f + charge) + Vector3.up * Random.Range(1.2f, 3.2f),
                    Random.Range(0.28f, 0.62f), Random.Range(0.3f, 0.6f), Random.value < 0.75f ? m_flameA : m_flameB);
                VfxKit.Emit(m_embers, from + Random.insideUnitSphere, Vector3.up * Random.Range(1f, 4f) + Random.insideUnitSphere,
                    Random.Range(0.025f, 0.06f), Random.Range(0.4f, 0.9f), Random.value < 0.5f ? Flame : Core);
            }
        }

        // 巨大な炎のあかだる（C の間、背後でせり上がる。ハンマーを掲げた姿）
        if (m_giant != null && m_giant.gameObject.activeSelf)
        {
            float u = Ease(Mathf.Clamp01((age - ShotC) / 0.5f));
            m_giant.localPosition = new Vector3(-0.6f, Mathf.Lerp(-6f, -0.6f, u), 9f);
            m_giant.localScale = Vector3.one * 5f;
            m_giant.localRotation = Quaternion.Euler(0f, 180f, 0f) * Quaternion.Euler(-6f, 0f, 0f);
            if (m_giantPivot != null) { m_giantPivot.localPosition = RaisedPose.position; m_giantPivot.localRotation = RaisedPose.rotation; }
            m_ghostMat.color = Tint(new Color(1f, 0.16f, 0.05f, 0.42f * u * (0.9f + 0.1f * Mathf.Sin(age * 20f))));
        }

        // 巨大なあかだるの目を光らせる
        var giantHead = m_giant != null && m_giant.gameObject.activeSelf ? FindChild(m_giant, "Head") : null;
        for (int i = 0; i < m_eyes.Length; i++)
        {
            m_eyes[i].gameObject.SetActive(giantHead != null);
            if (giantHead == null) continue;
            Vector3 eye = m_giant.TransformPoint(new Vector3(i == 0 ? -0.15f : 0.15f, 0.5f, 0.65f));
            SetBillboard(m_eyes[i], eye, camRot, 0.95f * pulse, Tint(new Color(1f, 0.92f, 0.5f, Mathf.Clamp01((age - ShotC - 0.35f) / 0.15f))));
        }

        // 衝撃波の輪
        for (int i = 0; i < m_rings.Count; i++)
        {
            float e = age - m_ringStart[i];
            var ring = m_rings[i];
            if (ring == null) continue;
            if (e < 0f) { ring.gameObject.SetActive(false); continue; }
            float u = Mathf.Clamp01(e / 0.4f);
            ring.gameObject.SetActive(u < 1f);
            SetBillboard(ring, root + Vector3.up * 0.6f, camRot, Mathf.Lerp(0.5f, 8f, Ease(u)), new Color(Flame.r, Flame.g, Flame.b, 1f - u));
        }
    }

    void SpawnRing(float at)
    {
        var ringMat = new Material(m_ringMat);
        m_owned.Add(ringMat);
        var ring = MakeQuad("AkaRing", ringMat, m_stage.transform).transform;
        ring.gameObject.SetActive(false);
        m_rings.Add(ring);
        m_ringStart.Add(at);
    }

    internal static void SetBillboard(Transform t, Vector3 at, Quaternion camRot, float size, Color color)
    {
        if (t == null) return;
        t.position = at;
        t.rotation = camRot;
        t.localScale = Vector3.one * Mathf.Max(0.001f, size);
        t.GetComponent<MeshRenderer>().sharedMaterial.color = color;   // 板ごとに別のマテリアル
    }

    // ---------------- 画面（2D）：カメラの絵・集中線・技名・閃光 ----------------
    GUIStyle m_letterStyle, m_plateStyle;
    Font m_font;

    void OnGUI()
    {
        if (!m_active || Event.current.type != EventType.Repaint) return;
        float rawAge = DebugFreezeAt >= 0f ? DebugFreezeAt : m_age;
        if (rawAge >= Duration) return;
        float age = ToTimelineAge(rawAge);
        EnsureStyles();
        DaruKingHeroCutIn.RequestGlyphs(m_letterStyle, m_name, m_plateStyle, m_charaName);   // 文字が白く飛ばないように

        GUI.depth = -2000;
        var oldMatrix = GUI.matrix;
        var oldColor = GUI.color;
        float scale = Mathf.Max(0.4f, Screen.height / 1080f);
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
        float w = Screen.width / scale, h = Screen.height / scale;

        // カメラの絵（揺れ）
        float sh = m_shake * m_shake * 28f;
        var shake = new Vector2(Mathf.Sin(age * 97f) * sh, Mathf.Cos(age * 131f) * sh);
        if (m_rt != null)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(-30f + shake.x, -20f + shake.y, w + 60f, h + 40f), m_rt, ScaleMode.ScaleAndCrop);
        }

        // 集中線（ずっと。カット C は控えめ）
        float lines = age < ShotC ? 0.55f : age < ShotD ? 0.28f : 0.7f;
        GUI.color = new Color(1f, 0.93f, 0.85f, lines);
        var jitter = Mathf.Floor(age * 24f);
        float ls = 1.45f + 0.05f * Mathf.Sin(jitter * 2.3f);
        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(jitter * 37f % 360f, new Vector2(w * 0.5f, h * 0.45f) * scale);
        GUI.DrawTexture(new Rect(w * 0.5f - w * ls * 0.5f, h * 0.45f - w * ls * 0.5f, w * ls, w * ls), VfxKit.SpeedLines);
        GUI.matrix = m0;

        // 上下の黒い帯
        float bar = Ease(Mathf.Clamp01(age / 0.18f)) * h * 0.085f;
        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(0f, 0f, w, bar), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, h - bar, w, bar), Texture2D.whiteTexture);

        // 左上の名札
        float plateIn = Ease(Mathf.Clamp01((age - 0.08f) / 0.25f));
        if (plateIn > 0f)
        {
            float px = Mathf.Lerp(-420f, 40f, plateIn);
            GUI.color = Tint(new Color(0.16f, 0.02f, 0.02f, 0.85f));
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 380f, 64f), Texture2D.whiteTexture);
            GUI.color = Fire;
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 10f, 64f), Texture2D.whiteTexture);
            DrawOutlined(new Rect(px + 6f, bar + 18f, 360f, 64f), m_charaName, m_plateStyle, Color.white, Tint(new Color(0.15f, 0f, 0f)), 3f, 1f);
        }

        // 乱舞の閃光：横なぎの光の線（ハンマーを横に振るので、ほぼ水平）
        for (int i = 0; i < HitTimes.Length; i++) DrawSweep(age, HitTimes[i], HitAngles[i], h * (0.38f + 0.07f * i), w, h, scale, i == HitTimes.Length - 1);

        // 技名（閃光より手前。最後まで読めるように）
        DrawName(rawAge, age, w, h);

        // カットの切り替わりと、当たった瞬間の光
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.1f), Mathf.Max(Spike(age, ShotC, 0.14f), Spike(age, ShotD, 0.08f))));
        flash = Mathf.Max(flash, 0.65f * Spike(age, HitTimes[2], 0.2f));
        // 最後は白く飛んで、試合の画面へ戻る
        float outro = Mathf.Clamp01((age - (Total - 0.24f)) / 0.16f) * (1f - Mathf.Clamp01((age - (Total - 0.08f)) / 0.08f));
        flash = Mathf.Max(flash, outro);
        if (flash > 0.001f)
        {
            GUI.color = new Color(1f, 0.93f, 0.82f, flash);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        }

        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
    }

    // 左右に走る光の線を1本。向きは1本ごとに交互
    void DrawSweep(float age, float at, float angle, float y, float w, float h, float scale, bool big)
    {
        if (age < at - 0.03f || age > at + 0.32f) return;
        float u = Mathf.Clamp01((age - (at - 0.03f)) / 0.09f);
        float fade = 1f - Mathf.Clamp01((age - at - 0.08f) / 0.24f);
        bool fromRight = angle > 0f;
        Matrix4x4 m = GUI.matrix;
        GUIUtility.RotateAroundPivot(angle, new Vector2(w * 0.5f, y) * scale);
        float len = w * 1.5f * u;
        float x = fromRight ? w * 1.25f - len : -w * 0.25f;
        float thick = Mathf.Lerp(6f, big ? 115f : 64f, u) * fade;
        GUI.color = new Color(Fire.r, Fire.g, Fire.b, 0.95f * fade);
        GUI.DrawTexture(new Rect(x, y - thick, len, thick * 2f), VfxKit.Beam);
        GUI.color = Tint(new Color(1f, 0.95f, 0.75f, fade));
        GUI.DrawTexture(new Rect(x, y - thick * 0.18f, len, thick * 0.36f), Texture2D.whiteTexture);
        GUI.matrix = m;
    }

    static float Spike(float age, float at, float len) => age >= at && age < at + len ? 1f - (age - at) / len : 0f;

    void DrawName(float rawAge, float age, float w, float h)
    {
        float letterStart = m_short ? ShortLetterStart : LetterStart;
        if (m_name.Length == 0 || rawAge < letterStart) return;
        float interval = m_short ? ShortLetterInterval : Mathf.Max(0.03f, MatchVfxSettings.Current.cutInLetterInterval);
        float scale = GUI.matrix.m00;

        float total = 0f;
        var widths = new float[m_name.Length];
        for (int i = 0; i < m_name.Length; i++)
        {
            widths[i] = m_letterStyle.CalcSize(new GUIContent(m_name[i].ToString())).x * 0.92f;
            total += widths[i];
        }
        // 画面右下・下端の黒帯で見切れないよう横幅収容と高さを調整
        float maxTotal = w * 0.84f;
        float fit = total > maxTotal ? maxTotal / Mathf.Max(1f, total) : 1f;
        for (int i = 0; i < widths.Length; i++) widths[i] *= fit;
        total *= fit;

        float x = w * 0.5f - total * 0.5f;
        float baseY = h * 0.605f;
        float letterH = m_letterStyle.fontSize * 1.35f;

        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(-6f, new Vector2(w * 0.5f, baseY + letterH * 0.5f) * scale);
        bool flashWhite = age >= HitTimes[2] && age < HitTimes[2] + 0.12f;
        for (int i = 0; i < m_name.Length; i++)
        {
            float e = rawAge - (letterStart + i * interval - DaruKingHeroCutIn.LetterLand);   // 音より少し早く出はじめ、音の瞬間に着地する
            if (e < 0f) break;
            // 叩きつける：大きく出て、行きすぎて戻る
            float pop = DaruKingHeroCutIn.LetterPop(e, 2.6f) * fit;
            float alpha = Mathf.Clamp01(e / 0.025f);
            float jy = Mathf.Sin(i * 2.7f) * 10f;
            float rot = Mathf.Sin(i * 1.9f + 0.5f) * 5f;
            var center = new Vector2(x + widths[i] * 0.5f, baseY + letterH * 0.5f + jy);
            Matrix4x4 m1 = GUI.matrix;
            GUIUtility.ScaleAroundPivot(new Vector2(pop, pop), center * scale);
            GUIUtility.RotateAroundPivot(rot, center * scale);
            // BeginGroup による右・下の縁取り見切れを防ぐため十分な余白を持たせる
            float boxW = widths[i] * 2.2f + 80f;
            float boxH = letterH + 64f;
            var rect = new Rect(center.x - boxW * 0.5f, center.y - boxH * 0.5f, boxW, boxH);
            // プレイヤーの色：下は濃く、上は明るいグラデーション
            DaruKingHeroCutIn.LetterColors(m_player, out Color fill, out Color top, out Color outer);
            if (flashWhite) fill = top = Color.white;
            DrawOutlined(rect, m_name[i].ToString(), m_letterStyle, fill, outer, 16f, alpha, Color.white, 8f, top);
            GUI.matrix = m1;
            x += widths[i];
        }
        GUI.matrix = m0;
    }

    // 縁取りした文字。outer の縁、（あれば）inner の縁、文字（topColor があれば上半分をその色に）
    internal static void DrawOutlined(Rect r, string text, GUIStyle style, Color fill, Color outer, float outerWidth, float alpha,
        Color? inner = null, float innerWidth = 0f, Color? topColor = null)
    {
        var oldColor = style.normal.textColor;
        GUI.color = Color.white;
        const int n = 16;
        style.normal.textColor = new Color(outer.r, outer.g, outer.b, alpha);
        for (int k = 0; k < n; k++)
        {
            float a = k * Mathf.PI * 2f / n;
            GUI.Label(new Rect(r.x + Mathf.Cos(a) * outerWidth, r.y + Mathf.Sin(a) * outerWidth + 3f, r.width, r.height), text, style);
        }
        if (inner.HasValue)
        {
            var c = inner.Value;
            style.normal.textColor = new Color(c.r, c.g, c.b, alpha);
            for (int k = 0; k < n; k++)
            {
                float a = k * Mathf.PI * 2f / n;
                GUI.Label(new Rect(r.x + Mathf.Cos(a) * innerWidth, r.y + Mathf.Sin(a) * innerWidth, r.width, r.height), text, style);
            }
        }
        style.normal.textColor = new Color(fill.r, fill.g, fill.b, alpha);
        GUI.Label(r, text, style);
        if (topColor.HasValue)
        {
            var c = topColor.Value;
            // 「ー」のような平たい字は、切る位置を字の細い所に合わせる（全部明るい色になって白く飛ばないように）
            bool flat = DaruKingHeroCutIn.IsFlatGlyph(text);
            var midC = Color.Lerp(c, fill, 0.5f);
            style.normal.textColor = new Color(midC.r, midC.g, midC.b, alpha);
            GUI.BeginGroup(new Rect(r.x, r.y, r.width, r.height * (flat ? 0.515f : 0.58f)));
            GUI.Label(new Rect(0f, 0f, r.width, r.height), text, style);
            GUI.EndGroup();
            style.normal.textColor = new Color(c.r, c.g, c.b, alpha);
            GUI.BeginGroup(new Rect(r.x, r.y, r.width, r.height * (flat ? 0.485f : 0.49f)));
            GUI.Label(new Rect(0f, 0f, r.width, r.height), text, style);
            GUI.EndGroup();
        }
        style.normal.textColor = oldColor;
    }

    void EnsureStyles()
    {
        var font = MatchVfxSettings.Current.cutInFont;
        if (m_letterStyle != null && m_font == font) return;
        m_font = font;
        m_letterStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 158, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false };
        m_plateStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontSize = 40, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false };
        if (font != null) { m_letterStyle.font = font; m_plateStyle.font = font; }
    }

    void PlaySe(AudioClip clip, float volume)
    {
        if (clip == null || m_audio == null) return;
        m_audio.PlayOneShot(clip, volume * GameSettings.SeVolume);
    }
}
