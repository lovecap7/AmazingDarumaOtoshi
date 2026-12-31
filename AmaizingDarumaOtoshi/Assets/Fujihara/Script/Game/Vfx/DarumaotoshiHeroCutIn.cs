using UnityEngine;

// だるまおとしの必殺技「達磨疾走」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// SpecialHeroCutInRouter（SpecialCutIn の差し替え口）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・端から端へ何度も突っ切る技なので「全身に力をためてオーラが爆発（超サイヤ人のように）→ オーラをまとってステージをビュンビュン駆け抜ける」
//  ・オーラ・光・残像・技名の色はプレイヤーの色
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.50 登場　　：全身のアップ。跳ねて着地し、ハンマーを構える
//    B 0.50〜1.60 オーラ　：下から見上げる。両足を踏ん張って力をため、体が震え、足元から小石が浮き、稲妻が走る。
//                           1.30 でオーラが爆発（閃光・衝撃波）して、炎のようなオーラをまとう。背後に巨大なだるまおとし
//    C 1.60〜2.95 疾走　　：右へ（横から追う）→ 奥の左へ（正面）→ 奥の右へ（真上から、走った光の跡が交差して残る）と、オーラをまとって駆け抜ける
//    D 2.95〜3.50 決め　　：ずっと奥から、カメラへ一直線に突っ込んできて、白く飛んで試合へ
public class DarumaotoshiHeroCutIn : HeroCutInBase
{
    const float ShotB = 0.5f, PowerUpAt = 1.3f, ShotC = 1.6f, ShotD = 2.95f, OutAt = 3.3f;
    const float TotalTime = 3.5f;
    const int Ghosts = 4;               // 残像の数
    const int PathPoints = 64;          // 走った光の跡の点の数
    const int Bolts = 3;                // 体のまわりに走る稲妻の数

    // 疾走の通り道（時刻と場所）。点と点の間を、ためて一気に駆け抜ける
    static readonly float[] RunT = { 1.6f, 2.0f, 2.35f, 2.7f, 2.95f };
    static readonly Vector3[] RunP = { new Vector3(-5f, 0f, 0f), new Vector3(5f, 0f, 1f), new Vector3(-4.5f, 0f, 6.5f), new Vector3(4.5f, 0f, 9f), new Vector3(0f, 0f, 4f) };
    // 決め：ずっと奥からカメラへ
    static readonly Vector3 FinalFrom = new Vector3(0f, 0f, 12f), FinalTo = new Vector3(0f, 0f, -4.5f);

    public static float DebugFreezeAt = -1f;
    static DarumaotoshiHeroCutIn s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; }

    internal static bool IsPlaying => s_instance != null && s_instance.m_active;

    // だるまおとしの「達磨疾走」のときだけ受け持つ
    internal static bool TryShow(string specialName, Nakahira.DarumaCharacter character)
    {
        if (!MatchVfxSettings.Current.darumaotoshiHeroCutIn || character == null) return false;
        if (character.GetComponent<Yurube.DarumaotoshiSpecial>() == null) return false;
        if (s_instance == null)
        {
            var go = new GameObject("DarumaotoshiHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<DarumaotoshiHeroCutIn>();
        }
        return s_instance.Begin(specialName, character, "達磨疾走", "だるまおとし", new Color(0.97f, 0.82f, 0.24f));
    }

    protected override float Total => TotalTime;
    protected override float FreezeAt => DebugFreezeAt;
    // 短縮版：構え → オーラが爆発 → カメラへ突っ込む
    protected override float[] ShortParts => new[] { 0f, ShotB, 0.25f, PowerUpAt - 0.05f, ShotC, 0.4f, ShotD, TotalTime, 0.6f };
    protected override Vector3 StageOrigin => new Vector3(20000f, 20000f, 22000f);

    // ---------------- 舞台の中身 ----------------
    Transform[] m_ghosts;
    Material[] m_ghostMats;
    Transform m_aura;                   // 体を包むオーラ（本人の形を大きくした光）
    Material m_auraMat;
    Transform m_giant, m_ground, m_footGlow, m_burstRing, m_burstFlash;
    Material m_giantMat, m_groundMat;
    LineRenderer[] m_bolts;
    LineRenderer m_pathGlow, m_pathCore, m_trailGlow, m_trailCore;
    ParticleSystem m_flames, m_sparks, m_rocks, m_dust;
    bool m_cutB, m_powerDone, m_finalSe;
    int m_runSe;
    float m_flicker;

    protected override void BuildScene(Transform visual)
    {
        m_cutB = m_powerDone = m_finalSe = false;
        m_runSe = 0;

        AddLight(new Vector3(-1.5f, 2.6f, -2.5f), new Color(1f, 0.97f, 0.9f), 4.5f, 14f);
        AddLight(new Vector3(0f, 1f, -1.2f), m_color, 6f, 9f);

        // 地面（暗い板）
        m_groundMat = VfxKit.Mat(Texture2D.whiteTexture);
        m_groundMat.renderQueue = 1500;   // 背景のすぐあと（光の跡・オーラより先に描いて、上から覆わないように）
        m_owned.Add(m_groundMat);
        m_ground = Quad("Ground", m_groundMat, m_stage.transform);
        m_ground.localPosition = new Vector3(0f, -0.005f, 4f);
        m_ground.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m_ground.localScale = Vector3.one * 90f;
        m_footGlow = GlowQuad("FootGlow", VfxKit.SoftDot, 2.4f);
        m_burstRing = GlowQuad("PowerRing", VfxKit.Ring, 3f);
        m_burstFlash = GlowQuad("PowerFlash", VfxKit.SoftDot, 3f);

        // オーラ（本人の形の光を少し大きく）・残像・背後の巨大なだるまおとし
        m_aura = Ghost(visual, "Aura", out m_auraMat, 1.6f);
        m_aura.gameObject.SetActive(false);
        m_ghosts = new Transform[Ghosts];
        m_ghostMats = new Material[Ghosts];
        for (int i = 0; i < Ghosts; i++)
        {
            m_ghosts[i] = Ghost(visual, "AfterImage" + i, out m_ghostMats[i], 1.2f);
            m_ghosts[i].gameObject.SetActive(false);
        }
        m_giant = Ghost(visual, "Giant", out m_giantMat, 0.7f);
        m_giant.gameObject.SetActive(false);

        // 稲妻・走った光の跡
        var glowMat = OwnedAdd(VfxKit.Beam, 2f);
        var coreMat = OwnedAdd(VfxKit.Beam, 3.6f);
        m_bolts = new LineRenderer[Bolts];
        for (int i = 0; i < Bolts; i++) m_bolts[i] = Line("AuraBolt", i == 0 ? coreMat : glowMat, 7);
        m_pathGlow = Line("PathGlow", glowMat, PathPoints);
        m_pathCore = Line("PathCore", coreMat, PathPoints);
        m_trailGlow = Line("DashTrail", glowMat, 14);
        m_trailCore = Line("DashTrailCore", coreMat, 14);
        var taper = new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(1f, 1f));
        m_trailGlow.widthCurve = taper;
        m_trailCore.widthCurve = taper;

        m_flames = Particles("DoFlames", true, 0.5f, -0.2f, 0.06f, 2.6f);   // 立ちのぼるオーラの炎（上へ伸びる光）
        m_sparks = Particles("DoSparks", true, 0.3f, 0.4f, 0.04f, 3f);
        m_rocks = Particles("DoRocks", false, 1f, -0.25f, 0f, 1f);         // 浮き上がる小石
        m_dust = Particles("DoDust", false, 2.6f, -0.03f, 0f, 1f);
    }

    // ---------------- きっかけ（効果音・揺れ） ----------------
    protected override void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB)
        {
            m_cutB = true;
            m_shake = Mathf.Max(m_shake, 0.25f);
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.7f, 0.8f);
        }
        // オーラが爆発：「ドォン！」と低く、まわりを吹き飛ばす
        if (!m_powerDone && age >= PowerUpAt)
        {
            m_powerDone = true;
            m_shake = 1.1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.55f);
            var at = World(Vector3.up * 0.5f);
            for (int i = 0; i < 120; i++)
                VfxKit.Emit(m_sparks, at, Random.onUnitSphere * Random.Range(4f, 12f), Random.Range(0.05f, 0.12f), Random.Range(0.2f, 0.5f), Random.value < 0.5f ? m_color : m_core);
            Dust(World(Vector3.zero), 60, 7f);
        }
        // 駆け出すたびに「ビュン」（だんだん高く）
        while (m_runSe < RunT.Length - 1 && age >= RunT[m_runSe])
        {
            int i = m_runSe++;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 1.05f + 0.15f * i);
            m_shake = Mathf.Max(m_shake, 0.45f);
            Dust(World(RunP[i]), 25, 4f);
        }
        // 決め：カメラへ突っ込む「ズドン！」
        if (!m_finalSe && age >= ShotD + 0.05f)
        {
            m_finalSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 0.8f);
        }
    }

    void Dust(Vector3 at, int count, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_dust, at + dir * 0.3f + Vector3.up * 0.15f, dir * Random.Range(speed * 0.3f, speed) + Vector3.up * Random.Range(0.2f, 1.2f),
                Random.Range(0.5f, 1f), Random.Range(0.4f, 0.8f), new Color(0.5f, 0.44f, 0.36f, 0.5f));
        }
    }

    // ---------------- 動き ----------------
    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.6f, 0.65f, 0.2f), Vector3.up));
    static readonly Pose PowerPose = new Pose(new Vector3(0.55f, 0.45f, 0.05f), Quaternion.LookRotation(new Vector3(0.35f, -0.85f, 0.25f), Vector3.up));  // 両足を踏ん張り、ハンマーを下へ構えて力む
    static readonly Pose RunPose = new Pose(new Vector3(0.45f, 0.45f, -0.2f), Quaternion.LookRotation(new Vector3(0.3f, 0.35f, -1f), Vector3.up));     // 走りながら後ろへ流す

    // 疾走の何区間目か
    static int RunIndex(float age)
    {
        for (int i = 0; i < RunT.Length - 1; i++) if (age < RunT[i + 1]) return i;
        return RunT.Length - 2;
    }

    // 時刻ごとの本人の場所・向き（残像・光の跡も同じ式で、前の時刻を出す）
    static void BodyAt(float age, out Vector3 pos, out float yaw, out float leanX, out Pose hammer, out Vector3 scale)
    {
        pos = Vector3.zero;
        yaw = 0f; leanX = 0f;
        hammer = ReadyPose;
        scale = Vector3.one;
        if (age < ShotB)
        {
            float u = age / ShotB;
            float hop = Mathf.Sin(Mathf.Clamp01((u - 0.12f) / 0.55f) * Mathf.PI);
            pos.y = 0.45f * hop;
            float sq = u < 0.12f ? Mathf.Sin(u / 0.12f * Mathf.PI) : (u > 0.67f ? Mathf.Sin((u - 0.67f) / 0.33f * Mathf.PI) * 0.8f : 0f);
            scale = new Vector3(1f + 0.14f * sq, 1f - 0.17f * sq + 0.08f * hop, 1f + 0.14f * sq);
            yaw = Mathf.Lerp(-30f, 0f, Ease(u));
        }
        else if (age < ShotC)
        {
            // オーラ：踏ん張って力をため、だんだん激しく震える。爆発の瞬間に伸び上がる
            float u = Mathf.Clamp01((age - ShotB) / (PowerUpAt - ShotB));
            float crouch = Ease(u * 2f);
            float tremble = age < PowerUpAt ? 0.01f + 0.04f * u : 0.015f;
            pos.x = Mathf.Sin(age * 95f) * tremble;
            pos.z = Mathf.Cos(age * 83f) * tremble * 0.5f;
            hammer = Blend(ReadyPose, PowerPose, crouch);
            leanX = -6f * crouch;
            if (age < PowerUpAt) scale = new Vector3(1f + 0.12f * crouch, 1f - 0.16f * crouch, 1f + 0.12f * crouch);
            else
            {
                float pop = Mathf.Clamp01((age - PowerUpAt) / 0.2f);
                float s = Mathf.Sin(pop * Mathf.PI);
                scale = new Vector3(1f - 0.06f * s, 1f + 0.14f * s, 1f - 0.06f * s);
                leanX = Mathf.Lerp(-6f, -12f, pop);
            }
        }
        else if (age < ShotD)
        {
            // 疾走：点から点へ、ためて一気に駆け抜ける（向きは進む向き）
            int i = RunIndex(age);
            float u = Mathf.Clamp01((age - RunT[i]) / (RunT[i + 1] - RunT[i]));
            float s = u * u * (3f - 2f * u);
            Vector3 a = RunP[i], b = RunP[i + 1];
            pos = Vector3.Lerp(a, b, s);
            pos.y = 0.05f * Mathf.Abs(Mathf.Sin(age * 40f));
            Vector3 d = b - a;
            yaw = Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg - 180f;   // BodyRot は 180° 回してあるので、進む向きに顔を向ける
            leanX = 30f;
            hammer = RunPose;
            scale = new Vector3(0.92f, 1.05f, 1.1f);
        }
        else
        {
            // 決め：ずっと奥から、カメラへ一直線に突っ込んでくる
            float u = Mathf.Clamp01((age - ShotD) / (OutAt - ShotD));
            pos = Vector3.Lerp(FinalFrom, FinalTo, u * (0.6f + 0.4f * u));
            pos.y = 0.05f * Mathf.Abs(Mathf.Sin(age * 40f));
            yaw = 0f;     // カメラ（-Z）の方を向く
            leanX = 32f;
            hammer = RunPose;
            scale = new Vector3(0.92f, 1.05f, 1.1f);
        }
    }

    protected override void Animate(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        BodyAt(age, out var pos, out var yaw, out var leanX, out var hammer, out var scale);
        m_hero.localPosition = pos;
        m_hero.localRotation = BodyRot(yaw, leanX, 0f);
        m_hero.localScale = scale;
        if (m_heroPivot != null) { m_heroPivot.localPosition = hammer.position; m_heroPivot.localRotation = hammer.rotation; }

        m_groundMat.color = Color.Lerp(new Color(0.07f, 0.06f, 0.07f), Color.Lerp(m_color, Color.black, 0.85f), 0.5f);

        AnimateAura(age, dt, pos, yaw, leanX, hammer, scale, camRot);
        AnimateBurst(age, camRot);
        AnimateGhosts(age);
        AnimatePath(age);
        AnimateTrail(age);
        AnimateGiant(age);

        // 足元の光
        bool footOn = age >= ShotB;
        m_footGlow.gameObject.SetActive(footOn);
        if (footOn)
        {
            float charge = Mathf.Clamp01((age - ShotB) / (PowerUpAt - ShotB));
            float size = age < PowerUpAt ? 1f + 1.6f * charge : 2.6f;
            AkadaruHeroCutIn.SetBillboard(m_footGlow, World(pos + Vector3.up * 0.1f), camRot, size * (0.95f + 0.05f * Mathf.Sin(age * 40f)),
                new Color(m_color.r, m_color.g, m_color.b, age < PowerUpAt ? 0.2f + 0.5f * charge : 0.6f));
        }

        if (dt <= 0f) return;
        // 力をためる間：小石が浮き上がり、光の粒が足元へ吸い寄せられる
        if (age >= ShotB && age < PowerUpAt)
        {
            float charge = Mathf.Clamp01((age - ShotB) / (PowerUpAt - ShotB));
            int n = Mathf.RoundToInt(dt * (30f + 90f * charge));
            for (int i = 0; i < n; i++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
                VfxKit.Emit(m_rocks, World(pos + dir * Random.Range(0.5f, 2.2f)), Vector3.up * Random.Range(1.5f, 3.5f), Random.Range(0.05f, 0.13f), Random.Range(0.6f, 1f),
                    new Color(0.3f, 0.24f, 0.18f));
                Vector3 from = World(pos + Vector3.up * 0.5f + Random.onUnitSphere * Random.Range(1.5f, 2.5f));
                float life = Random.Range(0.2f, 0.35f);
                VfxKit.Emit(m_sparks, from, (World(pos + Vector3.up * 0.5f) - from) / life, Random.Range(0.03f, 0.07f), life, Random.value < 0.5f ? m_color : m_core);
            }
        }
        // 走っている間：足元から火花と土煙
        if (age >= ShotC && age < OutAt)
        {
            int n = Mathf.RoundToInt(dt * 120f);
            for (int i = 0; i < n; i++)
                VfxKit.Emit(m_sparks, World(pos + new Vector3(Random.Range(-0.3f, 0.3f), 0.05f, Random.Range(-0.3f, 0.3f))),
                    Random.insideUnitSphere * 2f + Vector3.up * Random.Range(1f, 3f), Random.Range(0.03f, 0.06f), Random.Range(0.15f, 0.3f), Random.value < 0.5f ? m_color : m_core);
            if (Random.value < dt * 40f) Dust(World(pos), 2, 1.5f);
        }
    }

    // オーラ：体を包む光（ゆらゆら大きさが変わる）・立ちのぼる炎・体のまわりの稲妻
    void AnimateAura(float age, float dt, Vector3 pos, float yaw, float leanX, Pose hammer, Vector3 scale, Quaternion camRot)
    {
        float charge = Mathf.Clamp01((age - ShotB) / (PowerUpAt - ShotB));
        bool powered = age >= PowerUpAt;
        bool charging = age >= ShotB && !powered;

        // 体を包む光（爆発のあとから。ためている間はうっすら）
        bool shellOn = age >= ShotB + 0.3f && age < OutAt;
        if (m_aura.gameObject.activeSelf != shellOn) m_aura.gameObject.SetActive(shellOn);
        if (shellOn)
        {
            float wobble = 1f + 0.05f * Mathf.Sin(age * 31f) + 0.03f * Mathf.Sin(age * 53f);
            float grow = powered ? 1.22f : Mathf.Lerp(1.05f, 1.12f, charge);
            m_aura.localPosition = pos + Vector3.down * 0.05f;
            m_aura.localRotation = BodyRot(yaw, leanX, 0f);
            m_aura.localScale = Vector3.Scale(scale, new Vector3(grow * wobble, grow * 1.08f * wobble, grow * wobble));
            var pivot = AkadaruHeroCutIn.FindChild(m_aura, "HammerPivot");
            if (pivot != null) { pivot.localPosition = hammer.position; pivot.localRotation = hammer.rotation; }
            m_auraMat.color = new Color(m_color.r, m_color.g, m_color.b, (powered ? 0.42f : 0.15f * charge) * (0.85f + 0.15f * Mathf.Sin(age * 47f)));
        }

        // 体のまわりの稲妻（ためている後半から、ビリビリ形を変える）
        bool boltOn = age >= ShotB + 0.4f && age < OutAt;
        m_flicker -= dt > 0f ? dt : 1f / 60f;
        bool reshape = m_flicker <= 0f;
        if (reshape) m_flicker = 0.045f;
        for (int i = 0; i < Bolts; i++)
        {
            var lr = m_bolts[i];
            lr.enabled = boltOn && (powered || Random.value < 0.6f);
            if (!lr.enabled) continue;
            if (reshape)
            {
                float a0 = Random.Range(0f, Mathf.PI * 2f);
                float h0 = Random.Range(0.1f, 1f);
                for (int k = 0; k < lr.positionCount; k++)
                {
                    float t = (float)k / (lr.positionCount - 1);
                    float ang = a0 + t * Random.Range(0.6f, 1.2f);
                    float r = Random.Range(0.45f, 0.75f);
                    var p = pos + new Vector3(Mathf.Cos(ang) * r, h0 + t * Random.Range(-0.4f, 0.7f), Mathf.Sin(ang) * r);
                    lr.SetPosition(k, World(p));
                }
            }
            lr.widthMultiplier = (i == 0 ? 0.05f : 0.035f) * Random.Range(0.8f, 1.3f);
            SetColor(lr, i == 0 ? m_core : m_color, 1f);
        }

        if (dt <= 0f) return;
        // 立ちのぼるオーラの炎（爆発のあとは強く、走っている間は後ろへなびく）
        if (charging || (powered && age < OutAt))
        {
            float rate = charging ? 40f + 80f * charge : (age < ShotC ? 260f : 150f);
            int n = Mathf.RoundToInt(dt * rate);
            Vector3 back = Vector3.zero;
            if (age >= ShotC)
            {
                float rad = (yaw + 180f) * Mathf.Deg2Rad;
                back = -new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad)) * 6f;
            }
            for (int i = 0; i < n; i++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
                var at = World(pos + dir * Random.Range(0.25f, 0.6f) + Vector3.up * Random.Range(0f, 0.9f));
                VfxKit.Emit(m_flames, at, Vector3.up * Random.Range(3f, 7f) + back + dir * 0.4f, Random.Range(0.08f, 0.16f), Random.Range(0.2f, 0.38f),
                    Random.value < 0.6f ? m_color : m_core);
            }
        }
    }

    // オーラが爆発した瞬間の閃光と、地面に広がる衝撃波
    void AnimateBurst(float age, Quaternion camRot)
    {
        float e = age - PowerUpAt;
        bool on = e >= 0f && e < 0.5f;
        m_burstRing.gameObject.SetActive(on);
        m_burstFlash.gameObject.SetActive(on && e < 0.25f);
        if (!on) return;
        float u = e / 0.5f;
        m_burstRing.position = World(new Vector3(0f, 0.06f, 0f));
        m_burstRing.rotation = m_stage.transform.rotation * Quaternion.Euler(90f, 0f, 0f);
        m_burstRing.localScale = Vector3.one * Mathf.Lerp(1f, 14f, Ease(u));
        m_burstRing.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(m_core.r, m_core.g, m_core.b, 0.95f * (1f - u));
        if (e < 0.25f)
        {
            float f = 1f - e / 0.25f;
            AkadaruHeroCutIn.SetBillboard(m_burstFlash, World(Vector3.up * 0.6f), camRot, Mathf.Lerp(6f, 2f, f), new Color(m_core.r, m_core.g, m_core.b, 0.9f * f));
        }
    }

    // 残像：少し前の時刻の本人の形を、だんだん薄くして並べる
    void AnimateGhosts(float age)
    {
        bool on = age >= ShotC && age < OutAt;
        for (int i = 0; i < Ghosts; i++)
        {
            var g = m_ghosts[i];
            float back = 0.03f * (i + 1);
            float t = age - back;
            bool show = on && (t >= ShotC) && ((t >= ShotD) == (age >= ShotD));   // 決めの瞬間移動をまたがない
            if (g.gameObject.activeSelf != show) g.gameObject.SetActive(show);
            if (!show) continue;
            BodyAt(t, out var pos, out var yaw, out var leanX, out var hammer, out var scale);
            g.localPosition = pos;
            g.localRotation = BodyRot(yaw, leanX, 0f);
            g.localScale = scale;
            var gp = AkadaruHeroCutIn.FindChild(g, "HammerPivot");
            if (gp != null) { gp.localPosition = hammer.position; gp.localRotation = hammer.rotation; }
            m_ghostMats[i].color = new Color(m_color.r, m_color.g, m_color.b, 0.35f * (1f - (float)i / Ghosts));
        }
    }

    // 走った光の跡（地面すれすれ）。走るたびにのびて残り、交差して「ビュンビュン」走った跡に見える
    void AnimatePath(float age)
    {
        bool on = age >= ShotC + 0.02f && age < ShotD + 0.15f;
        m_pathGlow.enabled = m_pathCore.enabled = on;
        if (!on) return;
        float upTo = Mathf.Min(age, ShotD);
        for (int i = 0; i < PathPoints; i++)
        {
            float t = Mathf.Lerp(ShotC, upTo, (float)i / (PathPoints - 1));
            BodyAt(t, out var pos, out _, out _, out _, out _);
            var p = World(new Vector3(pos.x, 0.06f, pos.z));
            m_pathGlow.SetPosition(i, p);
            m_pathCore.SetPosition(i, p);
        }
        float fade = age < ShotD ? 1f : 1f - (age - ShotD) / 0.15f;
        m_pathGlow.widthMultiplier = 0.55f;
        m_pathCore.widthMultiplier = 0.14f;
        SetColor(m_pathGlow, m_color, 0.75f * fade);
        SetColor(m_pathCore, m_core, fade);
    }

    // 体のすぐ後ろの光の帯（腰の高さ）
    void AnimateTrail(float age)
    {
        bool on = age >= ShotC && age < OutAt;
        m_trailGlow.enabled = m_trailCore.enabled = on;
        if (!on) return;
        float from = age >= ShotD ? Mathf.Max(ShotD, age - 0.2f) : Mathf.Max(ShotC, age - 0.2f);
        for (int i = 0; i < m_trailGlow.positionCount; i++)
        {
            float t = Mathf.Lerp(from, age, (float)i / (m_trailGlow.positionCount - 1));
            BodyAt(t, out var pos, out _, out _, out _, out _);
            var p = World(pos + Vector3.up * 0.45f);
            m_trailGlow.SetPosition(i, p);
            m_trailCore.SetPosition(i, p);
        }
        m_trailGlow.widthMultiplier = 1f;
        m_trailCore.widthMultiplier = 0.25f;
        var c = m_color; c.a = 0f; var c2 = m_color; c2.a = 0.8f;
        m_trailGlow.startColor = c; m_trailGlow.endColor = c2;
        var w = m_core; w.a = 0f; var w2 = m_core; w2.a = 1f;
        m_trailCore.startColor = w; m_trailCore.endColor = w2;
    }

    // 背後の巨大なだるまおとし（オーラが爆発したところから、決めまで）
    void AnimateGiant(float age)
    {
        bool on = age >= PowerUpAt && age < ShotC + 0.4f;
        if (m_giant.gameObject.activeSelf != on) m_giant.gameObject.SetActive(on);
        if (!on) return;
        float u = Ease(Mathf.Clamp01((age - PowerUpAt) / 0.25f));
        float fade = 1f - Mathf.Clamp01((age - ShotC) / 0.4f);
        m_giant.localPosition = new Vector3(0f, Mathf.Lerp(-6f, -1f, u), 13f);
        m_giant.localScale = Vector3.one * 7f;
        m_giant.localRotation = BodyRot(0f, -6f, 0f);
        var gp = AkadaruHeroCutIn.FindChild(m_giant, "HammerPivot");
        if (gp != null) { gp.localPosition = PowerPose.position; gp.localRotation = PowerPose.rotation; }
        m_giantMat.color = new Color(m_color.r, m_color.g, m_color.b, 0.32f * u * fade * (0.9f + 0.1f * Mathf.Sin(age * 20f)));
    }

    // ---------------- カメラ ----------------
    protected override void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll)
    {
        roll = 0f;
        BodyAt(age, out var body, out _, out _, out _, out _);
        if (age < ShotB)
        {
            float u = age / ShotB;
            float follow = body.y * 0.7f;
            pos = Vector3.Lerp(new Vector3(0.75f, 0.3f, -2.5f), new Vector3(0.5f, 0.32f, -2.1f), Ease(u)) + Vector3.up * follow * 0.5f;
            look = new Vector3(0.05f, 0.5f + follow, 0f);
            fov = 44f;
            roll = -4f;
        }
        else if (age < ShotC)
        {
            // 下から見上げる。力をためる間はゆっくり寄り、爆発で少し引く
            float u = Mathf.Clamp01((age - ShotB) / (PowerUpAt - ShotB));
            float pop = Ease(Mathf.Clamp01((age - PowerUpAt) / 0.2f));
            pos = Vector3.Lerp(new Vector3(0.5f, 0.1f, -3.0f), new Vector3(0.35f, 0.12f, -2.3f), Ease(u)) + new Vector3(0f, 0.05f, -1.1f) * pop;
            look = new Vector3(0f, Mathf.Lerp(0.55f, 0.9f, pop), 0f);
            fov = Mathf.Lerp(52f, 62f, pop);
            roll = 4f;
        }
        else
        {
            int i = age < ShotD ? RunIndex(age) : -1;
            if (i == 0)
            {
                // 横から追いかける
                pos = new Vector3(body.x - 0.6f, 0.7f, -4.8f);
                look = new Vector3(body.x + 0.9f, 0.5f, body.z);
                fov = 58f;
                roll = -3f;
            }
            else if (i == 1)
            {
                // 正面の低い所から：奥の左へ駆け抜けるのを見送る
                pos = new Vector3(3.2f, 0.4f, -2.2f);
                look = new Vector3(body.x, 0.5f, body.z);
                fov = 60f;
                roll = 4f;
            }
            else if (i >= 2)
            {
                // 真上寄りから：ステージ全体と、交差する光の跡
                float u = Mathf.Clamp01((age - RunT[2]) / (ShotD - RunT[2]));
                pos = Vector3.Lerp(new Vector3(-1.2f, 5.6f, -2.6f), new Vector3(0.8f, 6f, -2f), u);
                look = new Vector3(body.x * 0.4f, 0f, 5f);
                fov = 60f;
                roll = Mathf.Lerp(-4f, 3f, u);
            }
            else
            {
                // 決め：ずっと奥から一直線に突っ込んでくるのを、正面で受ける
                pos = new Vector3(0.15f, 0.65f, -6f);
                look = new Vector3(0f, 0.55f, 4f);
                fov = 50f;
            }
        }
    }

    protected override void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin)
    {
        var deep = Color.Lerp(m_color, Color.black, 0.85f);
        var night = new Color(0.03f, 0.03f, 0.06f);
        if (age < ShotB) { baseCol = Color.Lerp(night, deep, 0.5f); raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.22f); spin = -25f; }
        else if (age < PowerUpAt)
        {
            // 力をためる間：暗くなって、光線がだんだん速く回る
            float u = Mathf.Clamp01((age - ShotB) / (PowerUpAt - ShotB));
            baseCol = Color.Lerp(deep, night, u);
            raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.1f + 0.3f * u);
            spin = -30f - 250f * u;
        }
        else if (age < ShotC)
        {
            float flash = Mathf.Clamp01(1f - (age - PowerUpAt) / 0.25f);
            baseCol = Color.Lerp(deep, m_color, 0.4f * flash);
            raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.35f + 0.3f * flash);
            spin = -300f;
        }
        else { baseCol = deep; raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.35f); spin = -360f; }
    }

    protected override float FlashAt(float age)
    {
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Spike(age, ShotC, 0.08f)));
        for (int i = 1; i < RunT.Length - 1; i++) flash = Mathf.Max(flash, 0.5f * Spike(age, RunT[i], 0.06f));
        flash = Mathf.Max(flash, Mathf.Max(0.75f * Spike(age, PowerUpAt, 0.2f), Spike(age, ShotD, 0.08f)));
        float outro = Mathf.Clamp01((age - OutAt) / 0.06f) * (1f - Mathf.Clamp01((age - (Total - 0.06f)) / 0.06f));
        return Mathf.Max(flash, outro);
    }

    protected override float SpeedLinesAt(float age) => age < ShotB ? 0.5f : age < PowerUpAt ? 0.3f : 0.75f;
    protected override bool LettersWhiteAt(float age) => age >= PowerUpAt && age < PowerUpAt + 0.12f;
}
