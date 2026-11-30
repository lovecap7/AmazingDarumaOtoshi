using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// あおだるの必殺技「疾風連撃」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// SpecialHeroCutInRouter（SpecialCutIn の差し替え口）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・ゲームは止まる（Nakahira.TimeStop）。止まっている間もこの演出は進む（unscaledTime）
//  ・試合中のあおだる（頭・ハンマー）をそのまま複製して、専用の舞台で動かす
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.55 疾風　：横から残像を引いて飛び込み、ぴたっと構える。紺の背景
//    B 0.55〜1.75 溜め　：顔のまわりを回るカメラ。ハンマーを後ろに引いて沈み、風が渦を巻く
//    C 1.75〜2.70 連撃　：左右に高速で薙ぎ払い、そのたびに三日月の風の刃が手前へ飛ぶ。背後に六本の腕（ハンマー）を持つ巨大なあおだる
//    D 2.70〜3.50 決め　：渾身の一振り。巨大な風の刃が画面を覆い、白く飛んで試合へ
// 部品（複製・板・縁取り文字）は AkadaruHeroCutIn、背景の画像・効果音は DaruKingHeroCutIn のものを使う。
public class AodaruHeroCutIn : MonoBehaviour
{
    const int Layer = 30;
    const float Total = 3.5f;
    const float ShotB = 0.55f, ShotC = 1.75f, ShotD = 2.7f, FinishAt = 2.98f;
    const float LetterStart = 0.62f;
    const int SixArms = 6;

    // 確認用：0 以上ならこの時刻で止めて見せる（エディタでの撮影用）
    public static float DebugFreezeAt = -1f;

    static AodaruHeroCutIn s_instance;
    static Texture2D s_crescent;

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
    // 飛んでいく風の刃1枚
    class Blade
    {
        public Transform quad;
        public Material mat;
        public float born, roll, size;
        public bool big;
    }

    bool m_active;
    string m_name = "";
    int m_lettersShown, m_slashCount, m_slashesDone;
    bool m_nameSe, m_chargeSe, m_cutB, m_cutC, m_cutD, m_finishDone;
    float m_shake, m_age, m_windCarry;

    GameObject m_stage;
    Camera m_camera;
    RenderTexture m_rt;
    Transform m_hero, m_heroPivot, m_giant, m_aura, m_bgBase, m_bgRays;
    Material m_bgBaseMat, m_bgRaysMat, m_ghostMat, m_armMat;
    readonly Transform[] m_sixArms = new Transform[SixArms];   // 巨大なあおだるの六本のハンマー
    readonly Transform[] m_eyes = new Transform[2];             // 巨大なあおだるの光る目
    readonly Transform[] m_afterImages = new Transform[3];      // 飛び込みの残像
    readonly List<Blade> m_blades = new List<Blade>();
    ParticleSystem m_wind, m_motes, m_sparks;
    AudioSource m_audio;
    readonly List<Object> m_owned = new List<Object>();

    static AudioClip s_letterSe, s_nameSe, s_chargeSe, s_slashSe, s_whooshSe;

    static readonly Color Navy = new Color(0.02f, 0.05f, 0.18f);
    static readonly Color Ocean = new Color(0.02f, 0.2f, 0.34f);
    static readonly Color Storm = new Color(0.01f, 0.08f, 0.13f);
    static readonly Color Sky = new Color(0.3f, 0.75f, 1f);
    static readonly Color Mint = new Color(0.55f, 1f, 0.85f);
    static readonly Color Core = new Color(0.9f, 0.98f, 1f);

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
        m_lettersShown = m_slashesDone = 0;
        m_slashCount = Mathf.Clamp(MatchVfxSettings.Current.aodaruSlashCount, 3, 10);
        m_nameSe = m_chargeSe = m_cutB = m_cutC = m_cutD = m_finishDone = false;
        m_shake = 0.6f;
        m_windCarry = 0f;
        Build(visual);
        m_audio.pitch = 1.3f;
        PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.9f);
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
        m_hero = m_heroPivot = m_giant = null;
        m_blades.Clear();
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

        // 光のにじみ（この舞台だけの Volume）
        var volGo = new GameObject("AodaruCutInVolume") { layer = Layer };
        volGo.transform.SetParent(m_stage.transform, false);
        var volume = volGo.AddComponent<Volume>();
        volume.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        m_owned.Add(profile);
        var bloom = profile.Add<Bloom>(true);
        bloom.intensity.Override(1.4f);
        bloom.threshold.Override(0.95f);
        bloom.scatter.Override(0.65f);
        bloom.tint.Override(new Color(0.6f, 0.85f, 1f));
        var vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.34f);
        vignette.color.Override(new Color(0f, 0.02f, 0.08f));
        volume.sharedProfile = profile;

        AddLight(new Vector3(-1.5f, 2.6f, -2.5f), new Color(0.85f, 0.95f, 1f), 5f, 9f);
        AddLight(new Vector3(2.2f, 1.2f, 1.2f), new Color(0.2f, 0.6f, 1f), 7f, 7f);

        // 背景（カメラの子。遠くに置いた大きな板）
        m_bgBaseMat = VfxKit.Mat(DaruKingHeroCutIn.Gradient());
        m_bgBaseMat.renderQueue = 1000;
        m_owned.Add(m_bgBaseMat);
        m_bgBase = Quad("Bg", m_bgBaseMat, camGo.transform);
        m_bgRaysMat = VfxKit.AddMat(DaruKingHeroCutIn.Rays(), 1.4f);
        m_bgRaysMat.renderQueue = 1001;
        m_bgRaysMat.SetFloat("_ZTest", (float)CompareFunction.Always);
        m_owned.Add(m_bgRaysMat);
        m_bgRays = Quad("BgRays", m_bgRaysMat, camGo.transform);

        // あおだる（試合のものを複製）
        m_hero = AkadaruHeroCutIn.Clone(visual, "Hero", m_stage.transform);
        m_heroPivot = AkadaruHeroCutIn.FindChild(m_hero, "HammerPivot");

        // 飛び込みの残像（半透明に光る複製）
        for (int i = 0; i < m_afterImages.Length; i++)
        {
            var mat = VfxKit.AddMat(Texture2D.whiteTexture, 0.7f);
            mat.color = new Color(Sky.r, Sky.g, Sky.b, 0.28f - 0.07f * i);
            m_owned.Add(mat);
            m_afterImages[i] = AkadaruHeroCutIn.Clone(visual, "After" + i, m_stage.transform);
            Paint(m_afterImages[i], mat);
        }

        // 背後の巨大なあおだると、扇のように広がる六本のハンマー（阿修羅）
        m_ghostMat = VfxKit.AddMat(Texture2D.whiteTexture, 0.7f);
        m_armMat = VfxKit.AddMat(Texture2D.whiteTexture, 0.8f);
        m_owned.Add(m_ghostMat); m_owned.Add(m_armMat);
        m_giant = AkadaruHeroCutIn.Clone(visual, "Giant", m_stage.transform);
        var giantPivot = AkadaruHeroCutIn.FindChild(m_giant, "HammerPivot");
        Paint(m_giant, m_ghostMat);
        for (int i = 0; i < SixArms; i++)
        {
            if (giantPivot == null) break;
            var arm = Instantiate(giantPivot.gameObject, m_giant, false);
            arm.name = "Arm" + i;
            m_sixArms[i] = arm.transform;
            Paint(m_sixArms[i], m_armMat);
        }
        if (giantPivot != null) giantPivot.gameObject.SetActive(false);
        m_giant.gameObject.SetActive(false);

        // 巨大なあおだるの光る目
        for (int i = 0; i < m_eyes.Length; i++)
        {
            var eyeMat = VfxKit.AddMat(VfxKit.SoftDot, 3f);
            m_owned.Add(eyeMat);
            m_eyes[i] = Quad("GiantEye" + i, eyeMat, m_stage.transform);
            m_eyes[i].gameObject.SetActive(false);
        }

        // 足元の風の光
        var auraMat = VfxKit.AddMat(VfxKit.SoftDot, 2f);
        m_owned.Add(auraMat);
        m_aura = Quad("Aura", auraMat, m_stage.transform);

        m_wind = Particles("AoWind", 0.4f, 0f, 0.09f, 2.2f);
        m_motes = Particles("AoMotes", 0.2f, -0.05f, 0.04f, 3f);
        m_sparks = Particles("AoSparks", 0.3f, 0.3f, 0.04f, 3f);

        if (m_audio == null)
        {
            m_audio = gameObject.AddComponent<AudioSource>();
            m_audio.playOnAwake = false;
            m_audio.spatialBlend = 0f;
            m_audio.ignoreListenerPause = true;
        }
    }

    static void Paint(Transform root, Material mat)
    {
        foreach (var r in root.GetComponentsInChildren<Renderer>(true))
        {
            var mats = new Material[r.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
        }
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
        // 時間は1フレームずつ（最大 1/20 秒）進める。始めの準備で時間がかかっても、演出が飛ばないように
        float dt = DebugFreezeAt >= 0f ? 1f / 60f : Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (DebugFreezeAt < 0f) m_age += dt;
        float age = DebugFreezeAt >= 0f ? DebugFreezeAt : m_age;
        if (age >= Total) { End(); return; }
        m_shake = Mathf.MoveTowards(m_shake, 0f, dt * 2.2f);

        Events(age);
        AnimateHero(age);
        AnimateCamera(age);
        AnimateBackground(age);
        AnimateGiant(age);
        AnimateEffects(age, dt);
    }

    // 連撃の i 回目が出る時刻
    float SlashTime(int i) => ShotC + 0.06f + i * ((ShotD - ShotC - 0.1f) / m_slashCount);

    void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB) { m_cutB = true; m_shake = 0.3f; }
        if (!m_chargeSe && age >= ShotB + 0.05f)
        {
            m_chargeSe = true;
            m_audio.pitch = 1.15f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.7f);
        }

        // 技名を1文字ずつ（効果音つき）
        float interval = Mathf.Max(0.03f, s.cutInLetterInterval);
        int want = Mathf.Clamp(Mathf.FloorToInt((age - LetterStart) / interval) + 1, 0, m_name.Length);
        while (m_lettersShown < want)
        {
            m_lettersShown++;
            if (char.IsWhiteSpace(m_name[m_lettersShown - 1])) continue;
            m_audio.pitch = 1.08f + 0.03f * m_lettersShown;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInLetterSe, ref s_letterSe, DaruKingHeroCutIn.MakeLetter), 0.9f);
            m_shake = Mathf.Max(m_shake, 0.22f);
        }
        if (!m_nameSe && m_lettersShown >= m_name.Length && age >= LetterStart + interval * m_name.Length)
        {
            m_nameSe = true;
            m_audio.pitch = 1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInNameSe, ref s_nameSe, DaruKingHeroCutIn.MakeName), 0.85f);
            m_shake = Mathf.Max(m_shake, 0.35f);
        }

        if (!m_cutC && age >= ShotC) { m_cutC = true; m_shake = 0.4f; m_giant.gameObject.SetActive(true); }
        if (!m_cutD && age >= ShotD) { m_cutD = true; m_shake = 0.4f; m_giant.gameObject.SetActive(false); foreach (var eye in m_eyes) eye.gameObject.SetActive(false); }

        // 連撃：左右交互に風の刃を飛ばす
        while (m_slashesDone < m_slashCount && age >= SlashTime(m_slashesDone))
        {
            int i = m_slashesDone++;
            float side = i % 2 == 0 ? 1f : -1f;
            SpawnBlade(SlashTime(i), side * (14f + 6f * (i % 3)), 2.3f, false);
            m_audio.pitch = 1.5f + 0.06f * i;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.75f);
            m_shake = Mathf.Max(m_shake, 0.4f);
            Burst(22, 7f);
        }

        // 決めの一振り
        if (!m_finishDone && age >= FinishAt)
        {
            m_finishDone = true;
            SpawnBlade(FinishAt, -4f, 4.6f, true);
            m_audio.pitch = 1.1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f);
            m_shake = 1f;
            Burst(130, 12f);
        }
    }

    void Burst(int count, float speed)
    {
        Vector3 at = m_stage.transform.TransformPoint(0f, 0.6f, -0.7f);
        for (int i = 0; i < count; i++)
            VfxKit.Emit(m_sparks, at, Random.onUnitSphere * Random.Range(speed * 0.4f, speed), Random.Range(0.04f, 0.1f), Random.Range(0.2f, 0.55f), Random.value < 0.5f ? Sky : Core);
    }

    void SpawnBlade(float born, float roll, float size, bool big)
    {
        var mat = VfxKit.AddMat(Crescent(), big ? 2.2f : 1.8f);
        m_owned.Add(mat);
        var quad = Quad("WindBlade", mat, m_stage.transform);
        quad.gameObject.SetActive(false);
        m_blades.Add(new Blade { quad = quad, mat = mat, born = born, roll = roll, size = size, big = big });
    }

    // ハンマーを水平に構える姿勢。angle は正面からの角度（+ が右、- が左）
    static Pose Swing(float angle)
    {
        float rad = angle * Mathf.Deg2Rad;
        var dir = new Vector3(Mathf.Sin(rad), -0.02f, Mathf.Cos(rad));
        return new Pose(new Vector3(Mathf.Sin(rad) * 0.55f, 0.55f, Mathf.Cos(rad) * 0.4f), Quaternion.LookRotation(dir, Vector3.up));
    }

    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.6f, 0.65f, 0.2f), Vector3.up));

    static float Ease(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }

    // あおだるの動き（飛び込む → ハンマーを後ろに引いて溜める → 左右の連撃 → 渾身の一振り）
    void AnimateHero(float age)
    {
        if (m_hero == null) return;
        Vector3 pos = Vector3.zero;
        Vector3 scale = Vector3.one;
        float yaw = 0f, leanX = 0f, leanZ = 0f;
        Pose hammer = ReadyPose;

        if (age < ShotB)
        {
            // 横から一気に飛び込んで、行きすぎて戻る
            float u = Mathf.Clamp01(age / 0.28f);
            pos = DashPosition(age);
            leanZ = 22f * (1f - u);
            float land = Mathf.Clamp01((age - 0.28f) / 0.2f);
            float squash = Mathf.Sin(land * Mathf.PI);
            scale = new Vector3(1f + 0.12f * squash, 1f - 0.15f * squash, 1f + 0.12f * squash);
        }
        else if (age < ShotC)
        {
            // 体をひねってハンマーを後ろへ引き、沈んで溜める
            float u = Ease(Mathf.Clamp01((age - ShotB) / 0.4f));
            float charge = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            yaw = 42f * u;
            leanX = 10f * u;
            pos.x = Mathf.Sin(age * 75f) * 0.016f * charge;
            pos.y = -0.04f * u;
            scale = new Vector3(1f + 0.08f * charge, 1f - 0.1f * charge, 1f + 0.08f * charge);
            hammer = new Pose(Vector3.Lerp(ReadyPose.position, Swing(125f).position, u), Quaternion.Slerp(ReadyPose.rotation, Swing(125f).rotation, u));
        }
        else if (age < ShotD)
        {
            // 左右の連撃：1回ごとに振る向きが入れ替わる
            int done = 0;
            while (done < m_slashCount && age >= SlashTime(done)) done++;
            int i = Mathf.Max(0, done - 1);
            float step = (ShotD - ShotC - 0.1f) / m_slashCount;
            float u = done == 0 ? 0f : Ease(Mathf.Clamp01((age - SlashTime(i)) / (step * 0.55f)));
            float from = i % 2 == 0 ? 115f : -115f;
            float angle = Mathf.Lerp(from, -from, u);
            hammer = Swing(angle);
            yaw = angle * 0.35f;
            leanX = 8f;
            leanZ = (i % 2 == 0 ? -1f : 1f) * 10f * Mathf.Sin(u * Mathf.PI);
            pos.y = 0.18f * Mathf.Sin(u * Mathf.PI);
        }
        else
        {
            // 大きく振りかぶって一回転し、振り抜いた形で決める
            float wind = Ease(Mathf.Clamp01((age - ShotD) / 0.18f));
            float strike = Mathf.Clamp01((age - (FinishAt - 0.07f)) / 0.07f);
            hammer = Swing(Mathf.Lerp(Mathf.Lerp(0f, 130f, wind), -110f, strike));
            yaw = strike <= 0f ? 45f * wind : Mathf.Lerp(45f, -360f, strike);
            leanX = 12f * strike;
            float after = Mathf.Clamp01((age - FinishAt) / 0.25f);
            if (age >= FinishAt) scale = new Vector3(1f + 0.14f * (1f - after), 1f - 0.16f * (1f - after), 1f + 0.14f * (1f - after));
        }

        m_hero.localPosition = pos;
        m_hero.localScale = scale;
        m_hero.localRotation = Quaternion.Euler(0f, 180f + yaw, 0f) * Quaternion.Euler(leanX, 0f, leanZ);
        if (m_heroPivot != null) { m_heroPivot.localPosition = hammer.position; m_heroPivot.localRotation = hammer.rotation; }

        // 残像：少し前の時刻の位置に出す（飛び込みの間だけ）
        for (int i = 0; i < m_afterImages.Length; i++)
        {
            bool on = age < 0.34f;
            m_afterImages[i].gameObject.SetActive(on);
            if (!on) continue;
            float past = Mathf.Max(0f, age - 0.035f * (i + 1));
            m_afterImages[i].localPosition = DashPosition(past);
            m_afterImages[i].localRotation = m_hero.localRotation;
        }
    }

    static Vector3 DashPosition(float age)
    {
        float u = Mathf.Clamp01(age / 0.28f);
        float over = Mathf.Sin(Mathf.Clamp01((age - 0.28f) / 0.2f) * Mathf.PI) * 0.18f;
        return new Vector3(Mathf.Lerp(4.5f, 0f, Ease(u)) - over, 0.5f * Mathf.Sin(u * Mathf.PI), 0f);
    }

    void AnimateCamera(float age)
    {
        if (m_camera == null) return;
        Vector3 pos, look;
        float fov, roll = 0f;
        if (age < ShotB)
        {
            float u = age / ShotB;
            pos = Vector3.Lerp(new Vector3(-0.8f, 0.2f, -4.4f), new Vector3(-0.5f, 0.25f, -3.5f), Ease(u));
            look = new Vector3(0f, 0.75f, 0f);
            fov = 52f;
            roll = -6f;
        }
        else if (age < ShotC)
        {
            // 顔のまわりをゆっくり回りながら寄る
            float u = (age - ShotB) / (ShotC - ShotB);
            float ang = Mathf.Lerp(-45f, 15f, u) * Mathf.Deg2Rad;
            float r = Mathf.Lerp(3.6f, 2.6f, u);
            pos = new Vector3(Mathf.Sin(ang) * r, Mathf.Lerp(0.35f, 0.75f, u), -Mathf.Cos(ang) * r);
            look = new Vector3(0f, 0.35f, 0f);
            fov = 46f;
            roll = 8f;
        }
        else if (age < ShotD)
        {
            float u = (age - ShotC) / (ShotD - ShotC);
            pos = Vector3.Lerp(new Vector3(0f, 1.0f, -5.4f), new Vector3(0f, 1.1f, -4.8f), u);
            look = new Vector3(0f, 0.8f, 0f);
            fov = 56f;
        }
        else
        {
            float u = Mathf.Clamp01((age - ShotD) / (Total - ShotD));
            pos = Vector3.Lerp(new Vector3(0.9f, 0.9f, -4.4f), new Vector3(0.3f, 0.8f, -3.6f), Ease(u));
            look = new Vector3(0f, 0.3f, 0f);
            fov = 50f;
            roll = -7f;
        }
        var t = m_camera.transform;
        t.localPosition = pos;
        t.LookAt(m_stage.transform.TransformPoint(look));
        t.Rotate(0f, 0f, roll, Space.Self);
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
        if (age < ShotB) { baseCol = Navy; raysCol = new Color(Sky.r, Sky.g, Sky.b, 0.25f); spin = -30f; }
        else if (age < ShotC)
        {
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            baseCol = Color.Lerp(Navy, Ocean, u);
            raysCol = new Color(Mint.r, Mint.g, Mint.b, Mathf.Lerp(0.12f, 0.35f, u));
            spin = -40f - 60f * u;
        }
        else if (age < ShotD) { baseCol = Storm; raysCol = new Color(0.25f, 0.65f, 1f, 0.25f); spin = -25f; }
        else
        {
            float flash = Mathf.Clamp01(1f - Mathf.Abs(age - FinishAt) / 0.16f);
            baseCol = Color.Lerp(new Color(0.02f, 0.16f, 0.36f), Sky, flash);
            raysCol = new Color(0.7f, 0.95f, 1f, 0.35f + 0.5f * flash);
            spin = -150f;
        }
        if (m_bgBaseMat != null) m_bgBaseMat.color = baseCol;
        if (m_bgRaysMat != null) m_bgRaysMat.color = raysCol;
        if (m_bgRays != null) m_bgRays.localRotation = Quaternion.Euler(0f, 0f, age * spin);
    }

    // 背後の巨大なあおだる（C の間せり上がり、六本のハンマーが扇のように開いて振れる）
    void AnimateGiant(float age)
    {
        if (m_giant == null || !m_giant.gameObject.activeSelf) return;
        float u = Ease(Mathf.Clamp01((age - ShotC) / 0.45f));
        m_giant.localPosition = new Vector3(0f, Mathf.Lerp(-5f, -0.6f, u), 9f);
        m_giant.localScale = Vector3.one * 3.5f;
        m_giant.localRotation = Quaternion.Euler(0f, 180f, 0f);
        m_ghostMat.color = new Color(0.08f, 0.4f, 1f, 0.45f * u);
        m_armMat.color = new Color(0.4f, 0.85f, 1f, 0.42f * u * (0.85f + 0.15f * Mathf.Sin(age * 22f)));

        // せり上がったあと、目が光る
        float glow = Mathf.Clamp01((age - ShotC - 0.35f) / 0.15f);
        for (int i = 0; i < m_eyes.Length; i++)
        {
            m_eyes[i].gameObject.SetActive(true);
            Vector3 eye = m_giant.TransformPoint(new Vector3(i == 0 ? -0.15f : 0.15f, 0.5f, 0.65f));
            AkadaruHeroCutIn.SetBillboard(m_eyes[i], eye, m_camera.transform.rotation, 0.65f, new Color(0.75f, 1f, 1f, glow));
        }

        float open = Ease(Mathf.Clamp01((age - ShotC - 0.15f) / 0.4f));
        for (int i = 0; i < SixArms; i++)
        {
            if (m_sixArms[i] == null) continue;
            float side = i < 3 ? 1f : -1f;
            int row = i % 3;
            // 上・横・下の向きに開く（右3本・左3本）
            float elevation = Mathf.Lerp(80f, 62f - row * 40f, open) + Mathf.Sin(age * 9f + i) * 6f;
            float rad = elevation * Mathf.Deg2Rad;
            var dir = new Vector3(side * Mathf.Cos(rad), Mathf.Sin(rad), 0f);
            m_sixArms[i].localPosition = new Vector3(side * 0.55f, 0.6f, -0.1f);
            m_sixArms[i].localRotation = Quaternion.LookRotation(dir, Vector3.forward);
        }
    }

    // 風の渦・風の刃・足元の光
    void AnimateEffects(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 root = m_stage.transform.position;
        float charge = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
        float pulse = 1f + 0.1f * Mathf.Sin(age * 35f);

        AkadaruHeroCutIn.SetBillboard(m_aura, root + new Vector3(0f, 0.3f, 0.5f), camRot, (1.1f + 1.5f * charge) * pulse,
            new Color(Sky.r, Sky.g, Sky.b, age < ShotB ? 0.15f : 0.28f));

        if (dt > 0f)
        {
            // 体のまわりを回る風の筋
            float rate = age < ShotB ? 40f : age < ShotC ? Mathf.Lerp(50f, 160f, charge) : 70f;
            m_windCarry += rate * dt;
            while (m_windCarry >= 1f)
            {
                m_windCarry -= 1f;
                float a = Random.Range(0f, Mathf.PI * 2f);
                float r = Random.Range(0.75f, 1.7f);
                var radial = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                var tangent = Vector3.Cross(Vector3.up, radial);
                Vector3 from = root + radial * r + Vector3.up * Random.Range(-0.2f, 1.6f);
                VfxKit.Emit(m_wind, from, tangent * Random.Range(7f, 13f) + Vector3.up * Random.Range(0.3f, 2f),
                    Random.Range(0.04f, 0.09f), Random.Range(0.14f, 0.28f), Random.value < 0.6f ? new Color(0.35f, 0.8f, 1f, 0.8f) : new Color(0.75f, 1f, 0.92f, 0.8f));
                if (Random.value < 0.35f)
                    VfxKit.Emit(m_motes, from, Vector3.up * Random.Range(0.8f, 3f) + Random.insideUnitSphere,
                        Random.Range(0.03f, 0.07f), Random.Range(0.4f, 0.8f), Random.value < 0.5f ? Mint : Core);
            }
        }

        // 風の刃：あおだるの前から手前へ飛びながら大きくなる
        foreach (var b in m_blades)
        {
            float life = b.big ? 0.42f : 0.26f;
            float e = age - b.born;
            bool on = e >= 0f && e < life;
            b.quad.gameObject.SetActive(on);
            if (!on) continue;
            float u = e / life;
            b.quad.position = root + new Vector3(0f, b.big ? 0.4f : 0.25f, Mathf.Lerp(-0.4f, b.big ? -2.2f : -2.6f, u));
            b.quad.rotation = camRot * Quaternion.Euler(0f, 0f, b.roll);
            float size = b.size * Mathf.Lerp(0.45f, 1.25f, Ease(u));
            b.quad.localScale = new Vector3(size, size * 0.5f, 1f);
            b.mat.color = new Color(0.25f, 0.75f, 1f, 1f - u * u);
        }
    }

    // 三日月（上に反った弧）の形の画像
    static Texture2D Crescent()
    {
        if (s_crescent != null) return s_crescent;
        const int w = 512, h = 256;
        s_crescent = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "HeroCrescent" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w * 2f - 1f;       // -1〜1
                float v = (y + 0.5f) / h;                 // 0〜1
                float edge = 0.82f - 0.55f * u * u;       // 外側の弧
                float thick = 0.12f * Mathf.Clamp01(1f - u * u);   // 中央が太く、両端が細い
                float d = edge - v;                        // 外側の弧からの距離（下が正）
                float body = d >= 0f && thick > 0.001f ? Mathf.Clamp01(1f - d / thick) : Mathf.Clamp01(1f + d / 0.025f) * Mathf.Clamp01(thick * 20f);
                float tail = d > 0f ? Mathf.Clamp01(1f - d / (thick * 2.4f + 0.001f)) * 0.14f : 0f;
                px[y * w + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(body + tail) * Mathf.Clamp01((1f - Mathf.Abs(u)) * 5f));
            }
        s_crescent.SetPixels(px);
        s_crescent.Apply();
        return s_crescent;
    }

    // ---------------- 画面（2D）：カメラの絵・集中線・技名・閃光 ----------------
    GUIStyle m_letterStyle, m_plateStyle;
    Font m_font;

    void OnGUI()
    {
        if (!m_active || Event.current.type != EventType.Repaint) return;
        float age = DebugFreezeAt >= 0f ? DebugFreezeAt : m_age;
        if (age >= Total) return;
        EnsureStyles();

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

        // 集中線
        float lines = age < ShotC ? 0.55f : age < ShotD ? 0.4f : 0.7f;
        GUI.color = new Color(0.85f, 0.95f, 1f, lines);
        var jitter = Mathf.Floor(age * 24f);
        float ls = 1.45f + 0.05f * Mathf.Sin(jitter * 2.3f);
        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(jitter * 37f % 360f, new Vector2(w * 0.5f, h * 0.45f) * scale);
        GUI.DrawTexture(new Rect(w * 0.5f - w * ls * 0.5f, h * 0.45f - w * ls * 0.5f, w * ls, w * ls), VfxKit.SpeedLines);
        GUI.matrix = m0;

        // 飛び込みと連撃の間は、横に流れる風の線
        if (age < 0.4f || (age >= ShotC && age < ShotD)) DrawWindStreaks(age, w, h);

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
            GUI.color = new Color(0.02f, 0.06f, 0.16f, 0.85f);
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 380f, 64f), Texture2D.whiteTexture);
            GUI.color = Sky;
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 10f, 64f), Texture2D.whiteTexture);
            AkadaruHeroCutIn.DrawOutlined(new Rect(px + 6f, bar + 18f, 360f, 64f), "あおだる", m_plateStyle, Color.white, new Color(0f, 0.04f, 0.15f), 3f, 1f);
        }

        // 決めの一閃（横なぎなので、ほぼ水平に2本）
        DrawCut(age, FinishAt, -6f, h * 0.46f, 120f, w, h, scale);
        DrawCut(age, FinishAt + 0.05f, 5f, h * 0.55f, 50f, w, h, scale);

        DrawName(age, w, h);

        // カットの切り替わりと、決めの瞬間の光
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.1f), Mathf.Max(Spike(age, ShotC, 0.14f), Spike(age, ShotD, 0.08f))));
        flash = Mathf.Max(flash, 0.65f * Spike(age, FinishAt, 0.2f));
        float outro = Mathf.Clamp01((age - (Total - 0.24f)) / 0.16f) * (1f - Mathf.Clamp01((age - (Total - 0.08f)) / 0.08f));
        flash = Mathf.Max(flash, outro);
        if (flash > 0.001f)
        {
            GUI.color = new Color(0.9f, 0.97f, 1f, flash);
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        }

        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
    }

    static void DrawWindStreaks(float age, float w, float h)
    {
        for (int i = 0; i < 14; i++)
        {
            float y = h * Mathf.Repeat(i * 0.618f + 0.07f, 1f);
            float len = w * (0.18f + 0.2f * Mathf.Repeat(i * 0.37f, 1f));
            float x = w + len - Mathf.Repeat(age * (2.2f + Mathf.Repeat(i * 0.29f, 1f) * 2f) + i * 0.23f, 1f) * (w + len * 2f);
            float thick = 3f + 7f * Mathf.Repeat(i * 0.53f, 1f);
            GUI.color = new Color(0.75f, 0.95f, 1f, 0.45f);
            GUI.DrawTexture(new Rect(x, y, len, thick), VfxKit.Beam);
        }
    }

    // 横に走る一閃
    static void DrawCut(float age, float at, float angle, float y, float thickness, float w, float h, float scale)
    {
        if (age < at - 0.03f || age > at + 0.34f) return;
        float u = Mathf.Clamp01((age - (at - 0.03f)) / 0.08f);
        float fade = 1f - Mathf.Clamp01((age - at - 0.08f) / 0.26f);
        Matrix4x4 m = GUI.matrix;
        GUIUtility.RotateAroundPivot(angle, new Vector2(w * 0.5f, y) * scale);
        float len = w * 1.5f * u;
        float x = w * 1.25f - len;
        float thick = Mathf.Lerp(6f, thickness, u) * fade;
        GUI.color = new Color(0.2f, 0.65f, 1f, 0.95f * fade);
        GUI.DrawTexture(new Rect(x, y - thick, len, thick * 2f), VfxKit.Beam);
        GUI.color = new Color(0.92f, 1f, 1f, fade);
        GUI.DrawTexture(new Rect(x, y - thick * 0.16f, len, thick * 0.32f), Texture2D.whiteTexture);
        GUI.matrix = m;
    }

    static float Spike(float age, float at, float len) => age >= at && age < at + len ? 1f - (age - at) / len : 0f;

    void DrawName(float age, float w, float h)
    {
        if (m_name.Length == 0 || age < LetterStart) return;
        float interval = Mathf.Max(0.03f, MatchVfxSettings.Current.cutInLetterInterval);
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
        bool flashWhite = age >= FinishAt && age < FinishAt + 0.12f;
        for (int i = 0; i < m_name.Length; i++)
        {
            float e = age - (LetterStart + i * interval);
            if (e < 0f) break;
            // 横から滑り込みながら叩きつける（風の技なので）
            float u = Mathf.Clamp01(e / 0.12f);
            float pop = u < 1f ? Mathf.Lerp(2.4f, 0.92f, Ease(u)) : Mathf.Lerp(0.92f, 1f, Mathf.Clamp01((e - 0.12f) / 0.06f));
            float slide = (1f - Ease(u)) * 260f;
            float alpha = Mathf.Clamp01(e / 0.04f);
            float jy = Mathf.Sin(i * 2.7f) * 12f;
            float rot = Mathf.Sin(i * 1.9f + 0.5f) * 6f;
            var center = new Vector2(x + widths[i] * 0.5f + slide, baseY + letterH * 0.5f + jy);
            Matrix4x4 m1 = GUI.matrix;
            GUIUtility.ScaleAroundPivot(new Vector2(pop, pop), center * scale);
            GUIUtility.RotateAroundPivot(rot, center * scale);
            var rect = new Rect(center.x - widths[i], center.y - letterH * 0.5f, widths[i] * 2f, letterH);
            // 風の色：下は青、上は水色のグラデーション
            Color fill = flashWhite ? Color.white : new Color(0.03f, 0.36f, 0.92f);
            Color top = flashWhite ? Color.white : new Color(0.45f, 0.95f, 1f);
            AkadaruHeroCutIn.DrawOutlined(rect, m_name[i].ToString(), m_letterStyle, fill, new Color(0f, 0.04f, 0.18f), 16f, alpha, Color.white, 8f, top);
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
        if (clip == null || m_audio == null) return;
        m_audio.PlayOneShot(clip, volume * GameSettings.SeVolume);
    }
}
