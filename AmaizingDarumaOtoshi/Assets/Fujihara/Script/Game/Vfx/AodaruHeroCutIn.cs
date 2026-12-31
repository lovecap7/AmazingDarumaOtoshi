using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// あおだるの必殺技「疾風連撃」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// SpecialHeroCutInRouter（SpecialCutIn の差し替え口）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・ゲームは止まる（Nakahira.TimeStop）。止まっている間もこの演出は進む
//  ・試合中のあおだる（頭・鉢巻・ハンマー）をそのまま複製して、専用の舞台で動かす
//  ・稲妻の色はプレイヤーの色（試合中の斬撃の稲妻 AodaruPlasmaVfx と同じ）
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.65 登場　：全身が映るくらいのアップ。跳ねて着地し、ハンマーを構える
//    B 0.65〜1.75 落雷　：下から見上げる。ハンマーを天に掲げると、空から雷が落ちてハンマーが雷をまとう
//    C 1.75〜2.95 剣戟　：正面から。雷のハンマーをチャンバラのように、右上→左下・左上→右下…と自分の正面で振りまくり、
//                         稲妻の太刀筋がバツ字にクロスして残る
//    D 2.95〜3.50 決め　：右から左へ渾身の横なぎ。刃から稲妻の斬撃（試合中の疾風連撃の斬撃と同じ見た目）がカメラへ飛んできて、
//                         当たった瞬間に白く飛んで試合へ
// 部品（複製・板・縁取り文字）は AkadaruHeroCutIn、背景の画像・効果音は DaruKingHeroCutIn のものを使う。
public class AodaruHeroCutIn : MonoBehaviour
{
    const int Layer = 30;
    const float Total = 3.5f;
    const float ShotB = 0.65f, RaiseEnd = 0.95f, LightningAt = 1.0f, ShotC = 1.75f, ShotD = 2.95f, FinishAt = 3.08f, HitAt = 3.4f;
    // 決めの横なぎから飛ぶ、稲妻の斬撃（試合中の疾風連撃の斬撃 AodaruPlasmaVfx と同じ見た目）
    LineRenderer m_slashGlow, m_slashCore;
    LineRenderer[] m_slashBolts, m_slashDark;
    const float LetterStart = 0.62f;
    const int BoltPoints = 18, AuraBolts = 5, TrailSamples = 12;

    // 確認用：0 以上ならこの時刻で止めて見せる（エディタでの撮影用）
    public static float DebugFreezeAt = -1f;

    static AodaruHeroCutIn s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; }

    internal static bool IsPlaying => s_instance != null && s_instance.m_active;

    // あおだるの「疾風連撃」のときだけ受け持つ
    internal static bool TryShow(string specialName, Nakahira.DarumaCharacter character)
    {
        if (!MatchVfxSettings.Current.aodaruHeroCutIn || character == null) return false;
        var special = character.GetComponent<Yurube.AodaruSpecial>();
        if (special == null || !special.UsesGaleCombo) return false;
        if (s_instance == null)
        {
            var go = new GameObject("AodaruHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<AodaruHeroCutIn>();
        }
        return s_instance.Play(specialName, character);
    }

    // ---------------- 状態 ----------------
    bool m_active;
    CutInShort m_short;      // 短縮版（2回目以降）のときだけ入る。フル尺なら null
    int m_part;              // 短縮版の、今の区間
    bool m_skipping;         // 飛ばした所のきっかけを、音を出さずに済ませている間
    string m_name = "";
    string m_charaName = "";
    int m_lettersShown, m_swingCount, m_swingsDone;
    bool m_nameSe, m_chargeSe, m_struck, m_finishDone, m_cutB, m_cutD;
    float m_shake, m_age, m_flicker;
    int m_lastCut = -1;

    GameObject m_stage;
    Camera m_camera;
    RenderTexture m_rt;
    Transform m_hero, m_heroPivot, m_bgBase, m_bgRays, m_headGlow, m_groundGlow;
    Material m_bgBaseMat, m_bgRaysMat, m_boltMat, m_boltCoreMat, m_darkMat, m_trailMat, m_trailCoreMat;
    float m_hammerLen = 1.4f;
    LineRenderer[] m_skyBolt, m_skyBranch;        // 空から落ちる雷（光・芯）と枝分かれ
    LineRenderer[] m_aura;                        // ハンマーにまとわりつく稲妻（ハンマーの子）
    LineRenderer m_trail, m_trailCore;            // 振ったハンマーの稲妻の軌跡
    ParticleSystem m_sparks, m_motes;
    AudioSource m_audio, m_letterAudio;
    readonly List<Object> m_owned = new List<Object>();
    Color m_color = new Color(0.3f, 0.75f, 1f), m_core = new Color(0.85f, 0.95f, 1f);

    static AudioClip s_letterSe, s_nameSe, s_chargeSe, s_slashSe, s_whooshSe;

    static readonly Color Navy = new Color(0.02f, 0.05f, 0.18f);
    static readonly Color Storm = new Color(0.03f, 0.04f, 0.09f);
    static readonly Color Sky = new Color(0.3f, 0.75f, 1f);

    // チャンバラの太刀筋（あおだるの正面の板の上で、ハンマーの先がどこからどこへ通るか。x は右、y は上）
    // 右上→左下 と 左上→右下 を交互にして、軌跡がバツ字にクロスするように。間に横なぎ・斬り上げを混ぜる
    static readonly Vector2[] CutFrom = { new Vector2(1f, 1.3f), new Vector2(-1f, 1.3f), new Vector2(1.1f, 0.6f), new Vector2(-1f, -0.1f), new Vector2(1f, 1.3f), new Vector2(-1f, 1.3f), new Vector2(-1.1f, 0.6f), new Vector2(1f, -0.1f), new Vector2(1f, 1.3f), new Vector2(-1f, 1.3f) };
    static readonly Vector2[] CutTo = { new Vector2(-0.9f, -0.15f), new Vector2(0.9f, -0.15f), new Vector2(-1.1f, 0.6f), new Vector2(1f, 1.3f), new Vector2(-0.9f, -0.15f), new Vector2(0.9f, -0.15f), new Vector2(1.1f, 0.6f), new Vector2(-1f, 1.3f), new Vector2(-0.9f, -0.15f), new Vector2(0.9f, -0.15f) };
    const float CutReturn = 0.3f, CutStrike = 0.3f;   // 1回のうち、次の構えに戻す割合・振り抜く割合（残りは振り抜いた形で止める）
    LineRenderer[] m_cutTrails;                        // 1回ずつの太刀筋の残像（少しの間残して、バツ字が見えるように）

    // ---------------- 始める・終わる ----------------
    bool Play(string specialName, Nakahira.DarumaCharacter character)
    {
        Transform visual = character.transform.Find("Visual");
        if (visual == null) return false;

        if (m_active) Cleanup();
        else Nakahira.TimeStop.Begin(this, 0f);

        m_active = true;
        m_age = 0f;
        m_name = string.IsNullOrEmpty(specialName) ? "疾風連撃" : specialName;
        m_charaName = AkadaruHeroCutIn.CharacterName(character, "だるクール");
        m_lettersShown = m_swingsDone = 0;
        m_swingCount = Mathf.Clamp(MatchVfxSettings.Current.aodaruSlashCount, 3, CutFrom.Length);
        m_nameSe = m_chargeSe = m_struck = m_finishDone = m_cutB = m_cutD = m_hitDone = false;
        m_lastCut = -1;
        m_shake = 0.5f;

        // 稲妻の色はプレイヤーの色
        var player = MatchVfx.PlayerOf(character);
        m_color = player != null ? MatchVfx.ColorOf(player) : Sky;
        m_core = Color.Lerp(m_color, Color.white, 0.6f);

        // 2回目以降は短縮版：構え → 最後の2振り → 決めの横なぎ
        m_short = CutInShort.Next("疾風連撃") ? new CutInShort(0f, ShotB, 0.3f, SwingTime(m_swingCount - 2), Total, 0.95f) : null;
        m_part = 0;
        Build(visual);
        m_audio.pitch = 1.2f;
        PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.8f);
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
        m_hero = m_heroPivot = null;
    }

    // ---------------- 舞台を作る ----------------
    void Build(Transform visual)
    {
        m_stage = new GameObject("AodaruCutInStage");
        m_stage.transform.position = new Vector3(20000f, 20000f, 20000f);

        m_rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
        m_rt.Create();

        var camGo = new GameObject("AodaruCutInCamera");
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

        var volGo = new GameObject("AodaruCutInVolume") { layer = Layer };
        volGo.transform.SetParent(m_stage.transform, false);
        var volume = volGo.AddComponent<Volume>();
        volume.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        m_owned.Add(profile);
        var bloom = profile.Add<Bloom>(true);
        bloom.intensity.Override(1.6f);
        bloom.threshold.Override(0.9f);
        bloom.scatter.Override(0.7f);
        var vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.38f);
        vignette.color.Override(new Color(0f, 0.01f, 0.05f));
        volume.sharedProfile = profile;

        AddLight(new Vector3(-1.5f, 2.4f, -2.5f), new Color(0.85f, 0.92f, 1f), 4.5f, 9f);
        AddLight(new Vector3(2.0f, 1.2f, 1.2f), m_color, 6f, 7f);

        // 背景
        m_bgBaseMat = VfxKit.Mat(DaruKingHeroCutIn.Gradient());
        m_bgBaseMat.renderQueue = 1000;
        m_owned.Add(m_bgBaseMat);
        m_bgBase = Quad("Bg", m_bgBaseMat, camGo.transform);
        m_bgRaysMat = VfxKit.AddMat(DaruKingHeroCutIn.Rays(), 1.4f);
        m_bgRaysMat.renderQueue = 1001;
        m_bgRaysMat.SetFloat("_ZTest", (float)CompareFunction.Always);
        m_owned.Add(m_bgRaysMat);
        m_bgRays = Quad("BgRays", m_bgRaysMat, camGo.transform);

        // あおだる
        m_hero = AkadaruHeroCutIn.Clone(visual, "Hero", m_stage.transform);
        m_heroPivot = AkadaruHeroCutIn.FindChild(m_hero, "HammerPivot");
        m_hammerLen = HammerLength(m_heroPivot);

        // 稲妻のマテリアル（光る線）
        m_boltMat = VfxKit.AddMat(VfxKit.Beam, 2.4f);
        m_boltCoreMat = VfxKit.AddMat(VfxKit.Beam, 4f);
        m_darkMat = VfxKit.Mat(VfxKit.Beam);
        m_darkMat.renderQueue = 2995;
        m_trailMat = VfxKit.AddMat(VfxKit.Beam, 1.8f);
        m_trailCoreMat = VfxKit.AddMat(VfxKit.Beam, 3.5f);
        m_owned.Add(m_boltMat); m_owned.Add(m_boltCoreMat); m_owned.Add(m_darkMat); m_owned.Add(m_trailMat); m_owned.Add(m_trailCoreMat);

        // 空から落ちる雷（太い光・白い芯・黒い稲妻）と、枝分かれ
        m_skyBolt = new[] { Line("SkyBolt", m_boltMat, BoltPoints, true, null), Line("SkyBoltCore", m_boltCoreMat, BoltPoints, true, null), Line("SkyBoltDark", m_darkMat, BoltPoints, true, null) };
        m_skyBranch = new LineRenderer[4];
        for (int i = 0; i < m_skyBranch.Length; i++) m_skyBranch[i] = Line("SkyBranch", m_boltMat, 8, true, null);

        // ハンマーにまとわりつく稲妻（ハンマーの子。光4本＋黒1本）
        m_aura = new LineRenderer[AuraBolts];
        for (int i = 0; i < AuraBolts; i++)
            m_aura[i] = Line("HammerBolt", i == AuraBolts - 1 ? m_darkMat : (i == 0 ? m_boltCoreMat : m_boltMat), 14, false, m_heroPivot != null ? m_heroPivot : m_hero);

        // 振ったハンマーの軌跡
        m_trail = Line("SwingTrail", m_trailMat, TrailSamples, true, null);
        m_trailCore = Line("SwingTrailCore", m_trailCoreMat, TrailSamples, true, null);
        var taper = new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(1f, 1f));
        m_trail.widthCurve = taper;
        m_trailCore.widthCurve = taper;
        // 飛ぶ斬撃：三日月の光（にじみ・芯）に、光の稲妻と黒い稲妻がまとわりつく
        var crescent = new AnimationCurve(new Keyframe(0f, 0.08f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.08f));
        m_slashGlow = Line("SlashGlow", m_trailMat, 17, true, null);
        m_slashCore = Line("SlashCore", m_boltCoreMat, 17, true, null);
        m_slashGlow.widthCurve = crescent;
        m_slashCore.widthCurve = crescent;
        m_slashBolts = new LineRenderer[4];
        for (int i = 0; i < m_slashBolts.Length; i++) m_slashBolts[i] = Line("SlashBolt", i == 0 ? m_boltCoreMat : m_boltMat, 24, true, null);
        m_slashDark = new LineRenderer[2];
        for (int i = 0; i < m_slashDark.Length; i++) m_slashDark[i] = Line("SlashDark", m_darkMat, 24, true, null);

        m_cutTrails = new LineRenderer[CutFrom.Length * 2];
        var arc = new AnimationCurve(new Keyframe(0f, 0.1f), new Keyframe(0.5f, 1f), new Keyframe(1f, 0.25f));
        for (int i = 0; i < m_cutTrails.Length; i++)
        {
            m_cutTrails[i] = Line("CutTrail", i % 2 == 0 ? m_trailMat : m_trailCoreMat, 16, true, null);
            m_cutTrails[i].widthCurve = arc;
        }

        var glowMat = VfxKit.AddMat(VfxKit.SoftDot, 3f);
        var groundMat = VfxKit.AddMat(VfxKit.SoftDot, 2f);
        m_owned.Add(glowMat); m_owned.Add(groundMat);
        m_headGlow = Quad("HammerGlow", glowMat, m_stage.transform);
        m_groundGlow = Quad("GroundGlow", groundMat, m_stage.transform);

        m_sparks = Particles("AoSparks", 0.3f, 0.4f, 0.035f, 3f);
        m_motes = Particles("AoMotes", 0.4f, -0.05f, 0f, 2.5f);

        if (m_audio == null)
        {
            m_audio = gameObject.AddComponent<AudioSource>();
            m_audio.playOnAwake = false;
            m_audio.spatialBlend = 0f;
            m_audio.ignoreListenerPause = true;
        }
        m_letterAudio = DaruKingHeroCutIn.LetterSource(gameObject, m_letterAudio);
    }

    static float HammerLength(Transform pivot)
    {
        if (pivot == null) return 1.4f;
        float tip = 0f;
        foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var b = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                tip = Mathf.Max(tip, pivot.InverseTransformPoint(mf.transform.TransformPoint(corner)).z);
            }
        }
        return tip > 0.3f ? tip : 1.4f;
    }

    LineRenderer Line(string name, Material mat, int points, bool world, Transform parent)
    {
        var go = new GameObject(name) { layer = Layer };
        go.transform.SetParent(parent != null ? parent : m_stage.transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = world;
        lr.positionCount = points;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    Transform Quad(string name, Material mat, Transform parent) => AkadaruHeroCutIn.MakeQuad(name, mat, parent).transform;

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

    ParticleSystem Particles(string name, float grow, float gravity, float stretch, float intensity)
    {
        var ps = VfxKit.CreateSystem(name, m_stage.transform, true, VfxKit.SoftDot, 1500, grow, gravity, true, stretch, intensity);
        ps.gameObject.layer = Layer;
        m_owned.Add(ps.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        return ps;
    }

    // ---------------- 毎フレーム ----------------
    void Update()
    {
        if (!m_active) return;
        if (m_stage == null) { End(); return; }   // 途中でシーンが切り替わって、舞台が無くなった（時間を止めたままにしない）
        // 時間は1フレームずつ（最大 1/20 秒）進める。始めの準備で時間がかかっても、演出が飛ばないように
        float dt = DebugFreezeAt >= 0f ? 1f / 60f : Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (DebugFreezeAt < 0f) m_age += dt;
        float raw = DebugFreezeAt >= 0f ? DebugFreezeAt : m_age;
        if (raw >= Duration) { End(); return; }
        float age = ToScene(raw);
        m_shake = Mathf.MoveTowards(m_shake, 0f, dt * 2.4f);

        if (m_short != null && m_short.PartAt(raw) != m_part) SkipTo(m_short.PartAt(raw));
        LetterEvents(raw);
        Events(age);
        PoseAt(age, out var pos, out var rot, out var scale, out var hammer);
        m_hero.localPosition = pos;
        m_hero.localRotation = rot;
        m_hero.localScale = scale;
        if (m_heroPivot != null) { m_heroPivot.localPosition = hammer.position; m_heroPivot.localRotation = hammer.rotation; }
        AnimateCamera(age);
        AnimateBackground(age);
        AnimateLightning(age, dt);
        AnimateTrail(age);
        AnimateSlash(age, dt);
    }

    // 飛ぶ斬撃の上の点（u は -1〜1。三日月：まんなかがカメラ側へふくらみ、両端は少し下がる）
    Vector3 SlashPoint(Vector3 center, float width, float u)
    {
        var local = center + new Vector3(u * width * 0.5f, -u * u * width * 0.1f, -(1f - u * u) * width * 0.12f);
        return m_stage.transform.TransformPoint(local);
    }

    void AnimateSlash(float age, float dt)
    {
        bool on = age >= FinishAt && age < HitAt + 0.05f;
        m_slashGlow.enabled = m_slashCore.enabled = on;
        foreach (var b in m_slashBolts) b.enabled = on;
        float dark = Mathf.Clamp01(MatchVfxSettings.Current.aodaruDark);
        foreach (var b in m_slashDark) b.enabled = on && dark > 0f;
        if (!on) return;

        // ハンマーの前からカメラへ、だんだん速く飛びながら大きくなる
        float u = Mathf.Clamp01((age - FinishAt) / (HitAt - FinishAt));
        float k = u * u;
        Vector3 center = Vector3.Lerp(new Vector3(0f, 0.55f, -0.8f), new Vector3(0f, 0.55f, -3.45f), k);
        float width = Mathf.Lerp(2.4f, 6f, k);
        float hum = 0.85f + 0.15f * Mathf.Sin(age * 90f) + Random.Range(-0.08f, 0.08f);

        for (int i = 0; i < m_slashGlow.positionCount; i++)
        {
            float t = (float)i / (m_slashGlow.positionCount - 1) * 2f - 1f;
            var p = SlashPoint(center, width, t);
            m_slashGlow.SetPosition(i, p);
            m_slashCore.SetPosition(i, p);
        }
        m_slashGlow.widthMultiplier = width * 0.32f * hum;
        m_slashCore.widthMultiplier = width * 0.06f * hum;
        SetColor(m_slashGlow, m_color, 0.85f);
        SetColor(m_slashCore, m_core, 1f);

        // まとわりつく稲妻：短い間隔で形を変える
        for (int b = 0; b < m_slashBolts.Length + m_slashDark.Length; b++)
        {
            bool isDark = b >= m_slashBolts.Length;
            var lr = isDark ? m_slashDark[b - m_slashBolts.Length] : m_slashBolts[b];
            if (!lr.enabled) continue;
            {
                float spread = width * (isDark ? 0.07f : 0.05f + 0.02f * b);
                for (int i = 0; i < lr.positionCount; i++)
                {
                    float t = Mathf.Lerp(-1.05f, 1.05f, (float)i / (lr.positionCount - 1));
                    float env = Mathf.Sqrt(Mathf.Max(0f, 1f - t * t));
                    var p = SlashPoint(center, width, Mathf.Clamp(t, -1f, 1f)) + Random.insideUnitSphere * spread * env;
                    lr.SetPosition(i, p);
                }
            }
            lr.widthMultiplier = width * (isDark ? 0.03f : 0.022f) * Random.Range(0.8f, 1.3f);
            if (isDark) SetColor(lr, new Color(0.02f, 0.02f, 0.05f), 0.85f * dark);
            else SetColor(lr, b == 0 ? m_core : Color.Lerp(m_color, Color.white, 0.25f), 1f);
        }

        // 火花：斬撃から後ろと横へ散る
        if (dt > 0f)
        {
            int n = Mathf.RoundToInt(dt * 400f);
            for (int i = 0; i < n; i++)
            {
                var p = SlashPoint(center, width, Random.Range(-1f, 1f));
                VfxKit.Emit(m_sparks, p, Random.insideUnitSphere * Random.Range(2f, 7f) + m_stage.transform.forward * Random.Range(1f, 4f),
                    Random.Range(0.04f, 0.1f), Random.Range(0.15f, 0.35f), Random.value < 0.5f ? m_color : m_core);
            }
        }
    }

    float SwingStep => (ShotD - ShotC) / m_swingCount;
    float SwingTime(int i) => ShotC + i * SwingStep;
    int SwingIndex(float age) => Mathf.Clamp(Mathf.FloorToInt((age - ShotC) / SwingStep), 0, m_swingCount - 1);

    // ---------------- 短縮版（2回目以降） ----------------
    float Duration => m_short != null ? m_short.Duration : Total;
    float ToScene(float raw) => m_short != null ? m_short.ToScene(raw) : raw;      // 流れた時間 → 元の演出の時刻
    float NameStart => m_short != null ? CutInShort.LetterStart : LetterStart;
    float NameInterval => m_short != null ? CutInShort.LetterInterval : Mathf.Max(0.03f, MatchVfxSettings.Current.cutInLetterInterval);

    // 次の区間へ飛ぶ：間のきっかけは、音と火花を出さずに済ませておく
    void SkipTo(int part)
    {
        m_part = part;
        float shake = m_shake;
        m_skipping = true;
        Events(m_short.PartFrom(part) - 0.001f);
        m_skipping = false;
        CutInShort.ClearParticles(m_stage);
        m_shake = Mathf.Max(shake, 0.4f);
    }

    void LetterEvents(float age)
    {
        var s = MatchVfxSettings.Current;
        // 技名を1文字ずつ（効果音つき）
        float interval = NameInterval;
        int want = Mathf.Clamp(Mathf.FloorToInt((age - NameStart) / interval) + 1, 0, m_name.Length);
        while (m_lettersShown < want)
        {
            m_lettersShown++;
            if (char.IsWhiteSpace(m_name[m_lettersShown - 1])) continue;
            DaruKingHeroCutIn.PlayLetter(m_letterAudio, DaruKingHeroCutIn.Clip(s.cutInLetterSe, ref s_letterSe, DaruKingHeroCutIn.MakeLetter));
            m_shake = Mathf.Max(m_shake, 0.2f);
        }
        if (!m_nameSe && m_lettersShown >= m_name.Length && age >= NameStart + interval * m_name.Length)
        {
            m_nameSe = true;
            m_audio.pitch = 1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInNameSe, ref s_nameSe, DaruKingHeroCutIn.MakeName), 0.85f);
        }
    }

    void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB) { m_cutB = true; m_shake = Mathf.Max(m_shake, 0.25f); }
        if (!m_chargeSe && age >= ShotB + 0.05f)
        {
            m_chargeSe = true;
            m_audio.pitch = 1.25f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.6f);
        }


        // 落雷：雷鳴（重い衝撃を低くして「ゴロゴロ…ドーン」）
        if (!m_struck && age >= LightningAt)
        {
            m_struck = true;
            m_shake = 1f;
            m_audio.pitch = 0.55f;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f);
            Burst(HammerTip(), 90, 9f);
        }

        // 剣戟：振るたびに「シュバッ」
        while (m_swingsDone < m_swingCount && age >= SwingTime(m_swingsDone) + SwingStep * CutReturn)
        {
            int i = m_swingsDone++;
            m_audio.pitch = 1.55f + 0.05f * i;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.85f);
            m_shake = Mathf.Max(m_shake, 0.35f);
        }

        if (!m_cutD && age >= ShotD) { m_cutD = true; m_shake = Mathf.Max(m_shake, 0.3f); }
        if (!m_finishDone && age >= FinishAt)
        {
            m_finishDone = true;
            m_audio.pitch = 1.05f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f);
            m_shake = 0.6f;
            Burst(HammerTip(), 100, 10f);
        }
        // 斬撃がカメラに当たる：「ズバァン！」と大きく揺れる
        if (!m_hitDone && age >= HitAt)
        {
            m_hitDone = true;
            m_audio.pitch = 0.85f;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f);
            m_shake = 1f;
        }
    }
    bool m_hitDone;

    void Burst(Vector3 at, int count, float speed)
    {
        for (int i = 0; i < count; i++)
            VfxKit.Emit(m_sparks, at, Random.onUnitSphere * Random.Range(speed * 0.3f, speed), Random.Range(0.04f, 0.1f), Random.Range(0.2f, 0.55f),
                Random.value < 0.5f ? m_color : m_core);
    }

    // ---------------- あおだるの動き（時刻から決まる。軌跡を描くため、過去の時刻でも同じ形を出せるように） ----------------
    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.6f, 0.65f, 0.2f), Vector3.up));
    static readonly Pose RaisedPose = new Pose(new Vector3(0.12f, 0.95f, 0f), Quaternion.LookRotation(new Vector3(0.04f, 1f, -0.04f), Vector3.back));

    // ハンマーを、画面の中で angle（度。0 = 右、90 = 上）の向きに伸ばした形（決めの縦斬り用）
    static Pose SwingPose(float angle)
    {
        float rad = angle * Mathf.Deg2Rad;
        var dir = new Vector3(Mathf.Cos(rad), Mathf.Sin(rad), 0.45f).normalized;
        return new Pose(new Vector3(Mathf.Cos(rad) * 0.28f, 0.55f + Mathf.Sin(rad) * 0.25f, 0.3f), Quaternion.LookRotation(dir, Vector3.forward));
    }

    // チャンバラの形：ハンマーの先を、正面の板の上の点 p（x 右・y 上）へ向ける。手（支点）も少しその方へ寄る
    Pose CutPose(Vector2 p)
    {
        var hand = new Vector3(p.x * 0.22f, 0.5f + (p.y - 0.55f) * 0.2f, 0.32f);
        // 前（カメラの方）へは少しだけ出す。出しすぎると、振っている途中でハンマーが画面を覆ってしまう
        var target = new Vector3(p.x * m_hammerLen * 0.85f, 0.55f + (p.y - 0.55f) * m_hammerLen * 0.85f, 0.32f + m_hammerLen * 0.22f);
        var dir = (target - hand).normalized;
        return new Pose(hand, Quaternion.LookRotation(dir, Vector3.forward));
    }

    // i 回目の太刀筋の、時刻 age でのハンマーの先の点（正面の板の上）と、振り抜いた割合（0〜1）
    Vector2 CutPoint(int i, float age, out float strike)
    {
        float local = Mathf.Clamp01((age - SwingTime(i)) / SwingStep);
        Vector2 prevEnd = i == 0 ? new Vector2(0.15f, 1.5f) : CutTo[(i - 1) % CutTo.Length];   // 最初は、掲げた形から
        Vector2 from = CutFrom[i % CutFrom.Length], to = CutTo[i % CutTo.Length];
        if (local < CutReturn)
        {
            // 次の構え（振りかぶり）へ素早く戻す
            strike = 0f;
            return Vector2.Lerp(prevEnd, from, AkEase(local / CutReturn));
        }
        strike = Mathf.Clamp01((local - CutReturn) / CutStrike);
        float s = strike * strike * (3f - 2f * strike);   // 振り始めはため、真ん中で一番速く
        return Vector2.Lerp(from, to, s);
    }

    void PoseAt(float age, out Vector3 pos, out Quaternion rot, out Vector3 scale, out Pose hammer)
    {
        pos = Vector3.zero;
        scale = Vector3.one;
        float yaw = 0f, leanX = 0f, leanZ = 0f;
        hammer = ReadyPose;

        if (age < ShotB)
        {
            // 縮んで跳ね、着地でつぶれて構える
            float u = age / ShotB;
            float hop = Mathf.Sin(Mathf.Clamp01((u - 0.12f) / 0.55f) * Mathf.PI);
            pos.y = 0.45f * hop;
            float squash = u < 0.12f ? Mathf.Sin(u / 0.12f * Mathf.PI) : (u > 0.67f ? Mathf.Sin((u - 0.67f) / 0.33f * Mathf.PI) * 0.8f : 0f);
            scale = new Vector3(1f + 0.14f * squash, 1f - 0.17f * squash + 0.08f * hop, 1f + 0.14f * squash);
            yaw = Mathf.Lerp(-30f, 0f, AkEase(u));
        }
        else if (age < ShotC)
        {
            // ハンマーを天に掲げる。雷が落ちたら、しびれるように震えながら耐える
            float u = AkEase(Mathf.Clamp01((age - ShotB) / (RaiseEnd - ShotB)));
            hammer = Blend(ReadyPose, RaisedPose, u);
            leanX = -10f * u;
            if (age >= LightningAt)
            {
                float hit = Mathf.Clamp01((age - LightningAt) / 0.2f);
                float tremble = 1f - 0.6f * hit;
                pos.x = Mathf.Sin(age * 90f) * 0.025f * tremble;
                pos.y = -0.08f * Mathf.Sin(hit * Mathf.PI) + 0.03f * Mathf.Sin(age * 8f);
                scale = new Vector3(1f + 0.1f * (1f - hit), 1f - 0.12f * (1f - hit), 1f + 0.1f * (1f - hit));
            }
        }
        else if (age < ShotD)
        {
            // 剣戟：自分の正面で、右上→左下・左上→右下…と太刀筋がバツ字にクロスするように振りまくる
            int i = SwingIndex(age);
            var p = CutPoint(i, age, out float strike);
            hammer = CutPose(p);
            Vector2 d = CutTo[i % CutTo.Length] - CutFrom[i % CutFrom.Length];
            float swing = Mathf.Sin(strike * Mathf.PI);   // 振っている真ん中で一番体が動く
            // 振る向きへ体をひねり・傾け、正面へ踏み込む
            yaw = -Mathf.Sign(d.x) * 14f * (strike - 0.5f) * (strike > 0f ? 1f : 0f);
            leanZ = -Mathf.Clamp(d.x, -1f, 1f) * 10f * swing;
            leanX = 6f + 8f * swing * (d.y < 0f ? 1f : -0.5f);
            pos.y = 0.06f + 0.1f * swing;
            pos.z = -0.1f * swing;
        }
        else
        {
            // 決め：体ごとひねって大きく振りかぶり、右から左へ渾身の横なぎ（その刃から稲妻の斬撃がカメラへ飛ぶ）
            float wind = AkEase(Mathf.Clamp01((age - ShotD) / 0.1f));
            float strike = Mathf.Clamp01((age - (FinishAt - 0.05f)) / 0.05f);
            var last = CutPose(CutTo[(m_swingCount - 1) % CutTo.Length]);
            var back = CutPose(new Vector2(1.35f, 0.65f));
            var through = CutPose(new Vector2(-1.35f, 0.5f));
            hammer = strike <= 0f ? Blend(last, back, wind) : Blend(back, through, strike);
            yaw = strike <= 0f ? 30f * wind : Mathf.Lerp(30f, -35f, strike);
            leanZ = strike <= 0f ? -8f * wind : Mathf.Lerp(-8f, 10f, strike);
            leanX = 8f;
            pos.y = 0.05f;
            pos.z = -0.12f * strike;
            float after = Mathf.Clamp01((age - FinishAt) / 0.25f);
            if (age >= FinishAt) scale = new Vector3(1f + 0.14f * (1f - after), 1f - 0.16f * (1f - after), 1f + 0.14f * (1f - after));
        }
        rot = Quaternion.Euler(0f, 180f + yaw, 0f) * Quaternion.Euler(leanX, 0f, leanZ);
    }

    static Pose Blend(Pose a, Pose b, float t) => new Pose(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));
    static float AkEase(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }

    // その時刻のハンマーの先（ワールド）
    Vector3 TipAt(float age, float along)
    {
        PoseAt(age, out var pos, out var rot, out var scale, out var hammer);
        Vector3 local = hammer.position + hammer.rotation * new Vector3(0f, 0f, m_hammerLen * along);
        return m_stage.transform.TransformPoint(pos + rot * Vector3.Scale(scale, local));
    }

    Vector3 HammerTip() => m_heroPivot != null ? m_heroPivot.TransformPoint(0f, 0f, m_hammerLen * 0.9f) : m_hero.position + Vector3.up;

    // ---------------- カメラ ----------------
    void AnimateCamera(float age)
    {
        if (m_camera == null) return;
        Vector3 pos, look;
        float fov, roll = 0f;
        if (age < ShotB)
        {
            // 全身が映るくらいのアップ。跳ねるのを追う
            float u = age / ShotB;
            float follow = m_hero != null ? m_hero.localPosition.y * 0.7f : 0f;
            pos = Vector3.Lerp(new Vector3(0.75f, 0.3f, -2.5f), new Vector3(0.5f, 0.32f, -2.1f), AkEase(u)) + Vector3.up * follow * 0.5f;
            look = new Vector3(0.05f, 0.5f + follow, 0f);
            fov = 44f;
            roll = -4f;
        }
        else if (age < ShotC)
        {
            // 下から見上げる。雷が落ちたあとはゆっくり寄る
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            pos = Vector3.Lerp(new Vector3(0.45f, 0.02f, -2.7f), new Vector3(0.3f, 0.06f, -2.2f), AkEase(u));
            look = new Vector3(0f, 1.25f, 0f);
            fov = 62f;
            roll = 6f;
        }
        else if (age < ShotD)
        {
            // 正面から（太刀筋のバツ字が見えるように）。2回振るごとに、少し左・少し右へ切り替える
            int cut = SwingIndex(age) / 2 % 3;
            if (cut != m_lastCut) { m_lastCut = cut; m_shake = Mathf.Max(m_shake, 0.3f); }
            float u = Mathf.Clamp01((age - SwingTime(SwingIndex(age) / 2 * 2)) / (SwingStep * 2f));
            Vector3[] from = { new Vector3(0f, 0.6f, -4.3f), new Vector3(-1.0f, 0.35f, -4.1f), new Vector3(1.0f, 0.9f, -4.1f) };
            Vector3[] to = { new Vector3(0f, 0.6f, -3.9f), new Vector3(-0.85f, 0.38f, -3.7f), new Vector3(0.85f, 0.85f, -3.7f) };
            float[] rolls = { 0f, -6f, 6f };
            pos = Vector3.Lerp(from[cut], to[cut], u);
            look = new Vector3(0f, 0.6f, 0f);
            fov = 54f;
            roll = rolls[cut];
        }
        else
        {
            // 正面。飛んでくる斬撃を真正面から受ける
            float u = Mathf.Clamp01((age - ShotD) / (FinishAt - ShotD));
            pos = Vector3.Lerp(new Vector3(0f, 0.55f, -4.2f), new Vector3(0f, 0.55f, -3.8f), AkEase(u));
            look = new Vector3(0f, 0.6f, 0f);
            fov = 52f;
        }
        var t = m_camera.transform;
        t.localPosition = pos;
        t.LookAt(m_stage.transform.TransformPoint(look));
        t.Rotate(0f, 0f, roll, Space.Self);
        m_camera.fieldOfView = fov;

        float d = 40f;
        float h = 2f * d * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.4f;
        if (m_bgBase != null) { m_bgBase.localPosition = new Vector3(0f, 0f, d); m_bgBase.localRotation = Quaternion.identity; m_bgBase.localScale = new Vector3(h * 16f / 9f, h, 1f); }
        if (m_bgRays != null) { m_bgRays.localPosition = new Vector3(0f, 0f, d - 1f); m_bgRays.localScale = new Vector3(h * 1.9f, h * 1.9f, 1f); }
    }

    void AnimateBackground(float age)
    {
        Color baseCol, raysCol;
        float spin;
        if (age < ShotB) { baseCol = Navy; raysCol = new Color(Sky.r, Sky.g, Sky.b, 0.25f); spin = -25f; }
        else if (age < LightningAt)
        {
            // 雷が落ちる前：空が暗くなる
            float u = Mathf.Clamp01((age - ShotB) / (LightningAt - ShotB));
            baseCol = Color.Lerp(Navy, Storm, u);
            raysCol = new Color(Sky.r, Sky.g, Sky.b, Mathf.Lerp(0.2f, 0.05f, u));
            spin = -10f;
        }
        else if (age < ShotC)
        {
            // 落雷で光り、そのあとはプレイヤーの色の光が走る嵐の空
            float flash = Mathf.Clamp01(1f - (age - LightningAt) / 0.3f);
            float flick = Random.value < 0.15f ? 0.35f : 0f;
            baseCol = Color.Lerp(Storm, new Color(0.8f, 0.9f, 1f), Mathf.Max(flash, flick));
            raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.3f + 0.4f * flash);
            spin = -60f;
        }
        else if (age < ShotD) { baseCol = Storm; raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.32f); spin = -160f; }
        else
        {
            float flash = Mathf.Clamp01(1f - Mathf.Abs(age - FinishAt) / 0.16f);
            baseCol = Color.Lerp(Storm, Color.Lerp(m_color, Color.white, 0.4f), flash);
            raysCol = new Color(m_core.r, m_core.g, m_core.b, 0.35f + 0.5f * flash);
            spin = -200f;
        }
        if (m_bgBaseMat != null) m_bgBaseMat.color = baseCol;
        if (m_bgRaysMat != null) m_bgRaysMat.color = raysCol;
        if (m_bgRays != null) m_bgRays.localRotation = Quaternion.Euler(0f, 0f, age * spin);
    }

    // ---------------- 雷 ----------------
    void AnimateLightning(float age, float dt)
    {
        float dark = Mathf.Clamp01(MatchVfxSettings.Current.aodaruDark);
        Vector3 tip = HammerTip();
        var camRot = m_camera.transform.rotation;
        m_flicker -= dt;
        bool reshape = m_flicker <= 0f;
        if (reshape) m_flicker = 0.035f;

        // 空から落ちる雷（落ちた瞬間〜0.45 秒。だんだん消えながら、何度か光り直す）
        float e = age - LightningAt;
        bool skyOn = e >= 0f && e < 0.45f;
        float skyA = skyOn ? Mathf.Clamp01(1f - e / 0.45f) * (e < 0.08f || Mathf.Repeat(e, 0.1f) < 0.06f ? 1f : 0.45f) : 0f;
        for (int i = 0; i < m_skyBolt.Length; i++)
        {
            var lr = m_skyBolt[i];
            lr.enabled = skyOn && (i != 2 || dark > 0f);
            if (!lr.enabled) continue;
            // 真上の少し手前から落ちる（下から見上げるカメラに、雷の筋がはっきり入るように）
            if (reshape || i > 0) Jag(lr, tip + new Vector3(1.4f, 10f, -0.6f), tip, 1.1f, i > 0 ? m_skyBolt[0] : null);
            lr.widthMultiplier = i == 0 ? 0.7f : i == 1 ? 0.22f : 0.3f;
            if (i == 2) SetColor(lr, new Color(0.02f, 0.02f, 0.05f), 0.8f * dark * skyA);
            else SetColor(lr, i == 1 ? Color.white : m_color, skyA);
        }
        for (int i = 0; i < m_skyBranch.Length; i++)
        {
            var lr = m_skyBranch[i];
            lr.enabled = skyOn;
            if (!skyOn) continue;
            if (reshape)
            {
                int n = m_skyBolt[0].positionCount;
                var from = m_skyBolt[0].GetPosition(Random.Range(2, n - 4));
                var to = from + new Vector3(Random.Range(-3f, 3f), Random.Range(-3f, -1f), Random.Range(-1f, 1f));
                Jag(lr, from, to, 0.5f, null);
            }
            lr.widthMultiplier = 0.12f;
            SetColor(lr, m_core, skyA * 0.8f);
        }

        // ハンマーにまとわりつく稲妻（落雷のあとずっと）
        bool auraOn = age >= LightningAt;
        for (int i = 0; i < m_aura.Length; i++)
        {
            var lr = m_aura[i];
            lr.enabled = auraOn && (i != AuraBolts - 1 || dark > 0f);
            if (!lr.enabled) continue;
            if (reshape) ShapeAura(lr, i);
            lr.widthMultiplier = (i == 0 ? 0.09f : 0.06f) * Random.Range(0.8f, 1.3f);
            if (i == AuraBolts - 1) SetColor(lr, new Color(0.02f, 0.02f, 0.05f), 0.85f * dark);
            else SetColor(lr, i == 0 ? m_core : m_color, 1f);
        }

        // ハンマーの頭の光・足元の光
        float charge = age < LightningAt ? 0f : 1f;
        float pulse = 1f + 0.15f * Mathf.Sin(age * 50f) + Random.Range(-0.08f, 0.08f);
        AkadaruHeroCutIn.SetBillboard(m_headGlow, tip, camRot, (0.5f + 1.2f * charge) * pulse, new Color(m_color.r, m_color.g, m_color.b, 0.15f + 0.55f * charge));
        AkadaruHeroCutIn.SetBillboard(m_groundGlow, m_hero.position + new Vector3(0f, 0.05f, 0.3f), camRot, 2.2f * pulse,
            new Color(m_color.r, m_color.g, m_color.b, age < LightningAt ? 0.1f : 0.25f));

        // 火花・光の粒
        if (dt > 0f && auraOn)
        {
            int n = Mathf.RoundToInt(dt * (age < ShotC ? 120f : 70f));
            for (int i = 0; i < n; i++)
                VfxKit.Emit(m_sparks, tip + Random.insideUnitSphere * 0.25f, Random.insideUnitSphere * Random.Range(2f, 6f) + Vector3.up,
                    Random.Range(0.03f, 0.07f), Random.Range(0.12f, 0.3f), Random.value < 0.5f ? m_color : m_core);
        }
        if (dt > 0f && age >= ShotB && age < LightningAt)
        {
            // 雷が落ちる前：まわりから光の粒が吸い寄せられる
            int n = Mathf.RoundToInt(dt * 120f);
            for (int i = 0; i < n; i++)
            {
                Vector3 from = tip + Random.onUnitSphere * Random.Range(1.5f, 3f);
                float life = Random.Range(0.2f, 0.35f);
                VfxKit.Emit(m_motes, from, (tip - from) / life, Random.Range(0.04f, 0.08f), life, Random.value < 0.6f ? m_color : m_core);
            }
        }
    }

    // a から b へ、ギザギザの稲妻（真ん中ほど大きく揺れる）。follow があれば、その形に少しずらして重ねる
    static void Jag(LineRenderer lr, Vector3 a, Vector3 b, float amp, LineRenderer follow)
    {
        int n = lr.positionCount;
        Vector3 dir = (b - a).normalized;
        Vector3 side = Vector3.Cross(dir, Vector3.forward);
        if (side.sqrMagnitude < 0.01f) side = Vector3.right;
        side.Normalize();
        Vector3 side2 = Vector3.Cross(dir, side);
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / (n - 1);
            Vector3 p;
            if (follow != null && follow.positionCount == n) p = follow.GetPosition(i) + (side * Random.Range(-1f, 1f) + side2 * Random.Range(-1f, 1f)) * amp * 0.12f * Mathf.Sin(t * Mathf.PI);
            else
            {
                float env = Mathf.Sin(t * Mathf.PI);
                p = Vector3.Lerp(a, b, t) + (side * Random.Range(-1f, 1f) + side2 * Random.Range(-0.5f, 0.5f)) * amp * env;
            }
            if (i == n - 1) p = b;
            lr.SetPosition(i, p);
        }
    }

    // ハンマーにまとわりつく稲妻（ハンマーの子の中で。+Z がハンマーの向き）
    void ShapeAura(LineRenderer lr, int index)
    {
        int n = lr.positionCount;
        float r = 0.12f * m_hammerLen;
        bool shaft = index % 2 == 1;
        float phase = Random.Range(0f, Mathf.PI * 2f);
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / (n - 1);
            Vector3 p;
            if (shaft)
            {
                float env = Mathf.Sin(t * Mathf.PI) * 0.7f + 0.3f;
                p = new Vector3(Random.Range(-1f, 1f) * r * env, Random.Range(-1f, 1f) * r * env, Mathf.Lerp(0.1f, 1.05f, t) * m_hammerLen);
            }
            else
            {
                // 頭のまわりをギザギザに巻きつく（角度も半径も1点ごとに大きくばらつかせて、稲妻らしく折れ曲がらせる）
                float a = phase + t * Mathf.PI * 2.4f + Random.Range(-0.35f, 0.35f);
                float rad = r * Random.Range(1.6f, 4.2f);
                p = new Vector3(Mathf.Cos(a) * rad, Mathf.Sin(a) * rad, (Mathf.Lerp(0.6f, 1.12f, t) + Random.Range(-0.1f, 0.1f)) * m_hammerLen);
            }
            lr.SetPosition(i, p);
        }
    }

    static void SetColor(LineRenderer lr, Color c, float a)
    {
        c.a = Mathf.Clamp01(a);
        lr.startColor = c;
        lr.endColor = c;
    }

    // 振ったハンマーの稲妻の軌跡（直前 0.09 秒のハンマーの頭の通り道）
    void AnimateTrail(float age)
    {
        // 1回ずつの太刀筋：振り抜いた弧を少しの間残す（続けて振ると、前の太刀筋とバツ字にクロスする）
        for (int i = 0; i < m_cutTrails.Length / 2; i++)
        {
            var glow = m_cutTrails[i * 2];
            var core = m_cutTrails[i * 2 + 1];
            float ts = SwingTime(i) + SwingStep * CutReturn;
            float te = ts + SwingStep * CutStrike;
            bool cutOn = i < m_swingCount && age >= ShotC && age >= ts && age < te + 0.4f;
            glow.enabled = cutOn;
            core.enabled = cutOn;
            if (!cutOn) continue;
            float upTo = Mathf.Min(age, te);
            for (int k = 0; k < glow.positionCount; k++)
            {
                float t = Mathf.Lerp(ts, upTo, (float)k / (glow.positionCount - 1));
                var p = TipAt(t, 0.85f);
                glow.SetPosition(k, p);
                core.SetPosition(k, p);
            }
            float cutFade = 1f - Mathf.Clamp01((age - te) / 0.4f);
            glow.widthMultiplier = 0.3f * m_hammerLen * (0.6f + 0.4f * cutFade);
            core.widthMultiplier = 0.08f * m_hammerLen * (0.6f + 0.4f * cutFade);
            SetColor(glow, m_color, 0.6f * cutFade);
            SetColor(core, m_core, cutFade);
        }

        bool on = age >= ShotD && age < FinishAt + 0.12f;   // 剣戟の間は上の太刀筋、決めの一振りはこの軌跡
        m_trail.enabled = on;
        m_trailCore.enabled = on;
        if (!on) return;
        const float span = 0.09f;
        for (int i = 0; i < TrailSamples; i++)
        {
            float t = age - span + span * i / (TrailSamples - 1);
            var p = TipAt(Mathf.Max(ShotC, t), 0.85f);
            m_trail.SetPosition(i, p);
            m_trailCore.SetPosition(i, p);
        }
        float fade = age < FinishAt ? 1f : 1f - (age - FinishAt) / 0.12f;
        m_trail.widthMultiplier = (age >= ShotD ? 0.7f : 0.45f) * m_hammerLen;
        m_trailCore.widthMultiplier = (age >= ShotD ? 0.22f : 0.14f) * m_hammerLen;
        var c = m_color; c.a = 0f;
        var c2 = m_color; c2.a = 0.85f * fade;
        m_trail.startColor = c; m_trail.endColor = c2;
        var w = m_core; w.a = 0f;
        var w2 = m_core; w2.a = fade;
        m_trailCore.startColor = w; m_trailCore.endColor = w2;
    }

    // ---------------- 画面（2D）：カメラの絵・集中線・技名・閃光 ----------------
    GUIStyle m_letterStyle, m_plateStyle;
    Font m_font;

    void OnGUI()
    {
        if (!m_active || Event.current.type != EventType.Repaint) return;
        float raw = DebugFreezeAt >= 0f ? DebugFreezeAt : m_age;
        if (raw >= Duration) return;
        float age = ToScene(raw);
        EnsureStyles();
        DaruKingHeroCutIn.RequestGlyphs(m_letterStyle, m_name, m_plateStyle, m_charaName);   // 文字が白く飛ばないように

        GUI.depth = -2000;
        var oldMatrix = GUI.matrix;
        var oldColor = GUI.color;
        float scale = Mathf.Max(0.4f, Screen.height / 1080f);
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
        float w = Screen.width / scale, h = Screen.height / scale;

        // カメラの絵（揺れ）
        float sh = m_shake * m_shake * 30f;
        var shake = new Vector2(Mathf.Sin(age * 97f) * sh, Mathf.Cos(age * 131f) * sh);
        if (m_rt != null)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(-30f + shake.x, -20f + shake.y, w + 60f, h + 40f), m_rt, ScaleMode.ScaleAndCrop);
        }

        // 集中線
        float lines = age < ShotB ? 0.5f : age < ShotC ? 0.4f : 0.65f;
        GUI.color = new Color(0.85f, 0.95f, 1f, lines);
        var jitter = Mathf.Floor(age * 24f);
        float ls = 1.45f + 0.05f * Mathf.Sin(jitter * 2.3f);
        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(jitter * 37f % 360f, new Vector2(w * 0.5f, h * 0.45f) * scale);
        GUI.DrawTexture(new Rect(w * 0.5f - w * ls * 0.5f, h * 0.45f - w * ls * 0.5f, w * ls, w * ls), VfxKit.SpeedLines);
        GUI.matrix = m0;

        // 上下の黒い帯
        float bar = AkEase(Mathf.Clamp01(age / 0.18f)) * h * 0.085f;
        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(0f, 0f, w, bar), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, h - bar, w, bar), Texture2D.whiteTexture);

        // 左上の名札
        float plateIn = AkEase(Mathf.Clamp01((age - 0.08f) / 0.25f));
        if (plateIn > 0f)
        {
            float px = Mathf.Lerp(-420f, 40f, plateIn);
            GUI.color = new Color(0.02f, 0.05f, 0.14f, 0.85f);
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 380f, 64f), Texture2D.whiteTexture);
            GUI.color = m_color;
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 10f, 64f), Texture2D.whiteTexture);
            AkadaruHeroCutIn.DrawOutlined(new Rect(px + 6f, bar + 18f, 360f, 64f), m_charaName, m_plateStyle, Color.white, new Color(0f, 0.04f, 0.15f), 3f, 1f);
        }

        // 決めの一閃（真上から真下へ、縦に）

        DrawName(raw, age, w, h);

        // カットの切り替わり・落雷・決めの瞬間の光（落雷は青白く強く）
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Mathf.Max(Spike(age, ShotC, 0.1f), Spike(age, ShotD, 0.08f))));
        float bolt = Mathf.Max(Spike(age, LightningAt, 0.28f), 0.5f * Spike(age, LightningAt + 0.12f, 0.12f));
        flash = Mathf.Max(flash, 0.3f * Spike(age, FinishAt, 0.12f));
        // 斬撃がカメラに当たった瞬間、白く飛んで試合へ
        float outro = Mathf.Clamp01((age - HitAt) / 0.05f) * (1f - Mathf.Clamp01((age - (Total - 0.06f)) / 0.06f));
        flash = Mathf.Max(flash, outro);
        if (m_short != null) flash = Mathf.Max(flash, m_short.FlashAt(raw));
        if (bolt > 0.001f)
        {
            var c = Color.Lerp(m_core, Color.white, 0.5f);
            GUI.color = new Color(c.r, c.g, c.b, 0.55f * bolt);   // 強すぎると雷の筋が見えなくなる
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        }
        if (flash > 0.001f)
        {
            GUI.color = new Color(0.92f, 0.97f, 1f, flash);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        }

        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
    }

    void DrawVerticalCut(float age, float w, float h)
    {
        if (age < FinishAt - 0.03f || age > FinishAt + 0.36f) return;
        float u = Mathf.Clamp01((age - (FinishAt - 0.03f)) / 0.08f);
        float fade = 1f - Mathf.Clamp01((age - FinishAt - 0.08f) / 0.28f);
        float len = h * 1.2f * u;
        float thick = Mathf.Lerp(6f, 110f, u) * fade;
        float x = w * 0.5f;
        GUI.color = new Color(m_color.r, m_color.g, m_color.b, 0.95f * fade);
        Matrix4x4 m = GUI.matrix;
        GUIUtility.RotateAroundPivot(90f, new Vector2(x, h * 0.5f) * GUI.matrix.m00);
        GUI.DrawTexture(new Rect(x - h * 0.6f, h * 0.5f - thick, len, thick * 2f), VfxKit.Beam);
        GUI.color = new Color(1f, 1f, 1f, fade);
        GUI.DrawTexture(new Rect(x - h * 0.6f, h * 0.5f - thick * 0.16f, len, thick * 0.32f), Texture2D.whiteTexture);
        GUI.matrix = m;
    }

    static float Spike(float age, float at, float len) => age >= at && age < at + len ? 1f - (age - at) / len : 0f;

    void DrawName(float raw, float age, float w, float h)
    {
        if (m_name.Length == 0 || raw < NameStart) return;
        float interval = NameInterval;
        float scale = GUI.matrix.m00;

        float total = 0f;
        var widths = new float[m_name.Length];
        for (int i = 0; i < m_name.Length; i++)
        {
            widths[i] = m_letterStyle.CalcSize(new GUIContent(m_name[i].ToString())).x * 0.92f;
            total += widths[i];
        }
        float x = w * 0.5f - total * 0.5f;
        float baseY = h * 0.66f;
        float letterH = m_letterStyle.fontSize * 1.35f;

        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(-6f, new Vector2(w * 0.5f, baseY + letterH * 0.5f) * scale);
        bool flashWhite = (age >= FinishAt && age < FinishAt + 0.12f) || (age >= LightningAt && age < LightningAt + 0.1f);
        for (int i = 0; i < m_name.Length; i++)
        {
            float e = raw - (NameStart + i * interval - DaruKingHeroCutIn.LetterLand);   // 音より少し早く出はじめ、音の瞬間に着地する
            if (e < 0f) break;
            float pop = DaruKingHeroCutIn.LetterPop(e, 2.4f);
            float alpha = Mathf.Clamp01(e / 0.025f);
            // 雷が落ちたあとは、文字もビリビリ震える
            float buzz = age >= LightningAt ? 3f : 0f;
            float jy = Mathf.Sin(i * 2.7f) * 12f + Random.Range(-buzz, buzz);
            float rot = Mathf.Sin(i * 1.9f + 0.5f) * 6f;
            var center = new Vector2(x + widths[i] * 0.5f + Random.Range(-buzz, buzz), baseY + letterH * 0.5f + jy);
            Matrix4x4 m1 = GUI.matrix;
            GUIUtility.ScaleAroundPivot(new Vector2(pop, pop), center * scale);
            GUIUtility.RotateAroundPivot(rot, center * scale);
            var rect = new Rect(center.x - widths[i], center.y - letterH * 0.5f, widths[i] * 2f, letterH);
            // プレイヤーの色：下は濃く、上は明るいグラデーション
            DaruKingHeroCutIn.LetterColors(m_color, out Color fill, out Color top, out Color outer);
            if (flashWhite) fill = top = Color.white;
            AkadaruHeroCutIn.DrawOutlined(rect, m_name[i].ToString(), m_letterStyle, fill, outer, 16f, alpha, Color.white, 8f, top);
            GUI.matrix = m1;
            x += widths[i];
        }
        GUI.matrix = m0;
    }

    void EnsureStyles()
    {
        var font = MatchVfxSettings.Current.cutInFont;
        if (m_letterStyle != null && m_font == font) return;
        m_font = font;
        m_letterStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 190, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false };
        m_plateStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontSize = 40, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false };
        if (font != null) { m_letterStyle.font = font; m_plateStyle.font = font; }
    }

    void PlaySe(AudioClip clip, float volume)
    {
        if (clip == null || m_audio == null || m_skipping) return;
        m_audio.PlayOneShot(clip, volume * GameSettings.SeVolume);
    }
}
