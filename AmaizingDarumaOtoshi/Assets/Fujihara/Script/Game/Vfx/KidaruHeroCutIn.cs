using UnityEngine;

// だるげんきの必殺技「烈震跳撃」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// SpecialHeroCutInRouter（SpecialCutIn の差し替え口）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・跳んで着地の衝撃波で揺らす技なので「力をためる → 空高く跳ぶ → ハンマーから落ちて大地を割る」
//  ・光・ひび・衝撃波の色はプレイヤーの色
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.65 登場　：全身のアップ。跳ねて着地し、ハンマーを構える
//    B 0.65〜1.70 力溜め：地面すれすれから。深くしゃがんで震え、足元の地面にひびが走り、小石が浮き上がる
//    C 1.70〜2.50 跳躍　：真下から見上げる。空高く跳び上がり、てっぺんで一回転してハンマーを振りかぶる。背後の空に巨大なだるげんき
//    D 2.50〜3.50 激震　：地面から引きで。ハンマーから真っ逆さまに落ちて叩きつけ、衝撃波の輪が3重に広がり、
//                         大地に大きなひびが走って岩が飛び散り、白く飛んで試合へ
public class KidaruHeroCutIn : HeroCutInBase
{
    const float ShotB = 0.65f, ShotC = 1.7f, LeapAt = 1.74f, ApexAt = 2.2f, ShotD = 2.5f, ImpactAt = 2.78f, OutAt = 3.32f;
    const float TotalTime = 3.5f;
    const float LeapHeight = 9f;
    const int CrackCount = 12, CrackPoints = 10, RingCount = 3;
    static readonly float[] RingAt = { ImpactAt, ImpactAt + 0.12f, ImpactAt + 0.24f };

    public static float DebugFreezeAt = -1f;
    static KidaruHeroCutIn s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; }

    internal static bool IsPlaying => s_instance != null && s_instance.m_active;

    // だるげんきの「烈震跳撃」（着地の衝撃波）のときだけ受け持つ
    internal static bool TryShow(string specialName, Nakahira.DarumaCharacter character)
    {
        if (!MatchVfxSettings.Current.kidaruHeroCutIn || character == null) return false;
        var special = character.GetComponent<Yurube.KidaruSpecial>();
        if (special == null || !special.UsesQuake) return false;
        if (s_instance == null)
        {
            var go = new GameObject("KidaruHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<KidaruHeroCutIn>();
        }
        return s_instance.Begin(specialName, character, "烈震跳撃", "だるげんき", new Color(1f, 0.75f, 0.15f));
    }

    protected override float Total => TotalTime;
    protected override float FreezeAt => DebugFreezeAt;
    // 短縮版：構え → 落ちてきて叩きつける
    protected override float[] ShortParts => new[] { 0f, ShotB, 0.3f, ShotD, TotalTime, 0.95f };
    protected override Vector3 StageOrigin => new Vector3(20000f, 20000f, 20800f);

    // ---------------- 舞台の中身 ----------------
    Transform m_ground, m_giant, m_footGlow;
    Material m_groundMat, m_giantMat;
    Transform[] m_rings;
    LineRenderer[] m_cracks, m_crackCores;
    Vector3[][] m_crackShape;   // ひびの形（中心から外へ。長さ 1 の形を、時刻で伸ばす）
    ParticleSystem m_sparks, m_rocks, m_dust;
    bool m_cutB, m_leapSe, m_cutD, m_impactDone, m_spinSe;

    protected override void BuildScene(Transform visual)
    {
        m_cutB = m_leapSe = m_cutD = m_impactDone = m_spinSe = false;

        AddLight(new Vector3(-1.5f, 2.6f, -2.5f), new Color(1f, 0.95f, 0.85f), 4.5f, 12f);
        AddLight(new Vector3(0f, 0.6f, -1.2f), m_color, 5f, 8f);

        // 地面（暗い岩の色）
        m_groundMat = VfxKit.Mat(Texture2D.whiteTexture);
        m_owned.Add(m_groundMat);
        m_ground = Quad("Ground", m_groundMat, m_stage.transform);
        m_ground.localPosition = new Vector3(0f, -0.005f, 0f);
        m_ground.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m_ground.localScale = Vector3.one * 60f;

        // ひび（光る割れ目）
        var glowMat = OwnedAdd(VfxKit.Beam, 2f);
        var coreMat = OwnedAdd(VfxKit.Beam, 3.5f);
        m_cracks = new LineRenderer[CrackCount];
        m_crackCores = new LineRenderer[CrackCount];
        m_crackShape = new Vector3[CrackCount][];
        for (int i = 0; i < CrackCount; i++)
        {
            m_cracks[i] = Line("Crack", glowMat, CrackPoints);
            m_crackCores[i] = Line("CrackCore", coreMat, CrackPoints);
            var taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f));
            m_cracks[i].widthCurve = taper;
            m_crackCores[i].widthCurve = taper;
            float ang = (i + Random.Range(-0.3f, 0.3f)) / CrackCount * Mathf.PI * 2f;
            var shape = new Vector3[CrackPoints];
            for (int k = 0; k < CrackPoints; k++)
            {
                float t = (float)k / (CrackPoints - 1);
                float a = ang + (k == 0 ? 0f : Random.Range(-0.25f, 0.25f));
                shape[k] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * t;
            }
            m_crackShape[i] = shape;
        }

        // 衝撃波の輪
        m_rings = new Transform[RingCount];
        for (int i = 0; i < RingCount; i++) m_rings[i] = GlowQuad("QuakeRing" + i, VfxKit.Ring, 2.6f);
        m_footGlow = GlowQuad("FootGlow", VfxKit.SoftDot, 2.4f);

        // 背後の空の巨大なだるげんき
        m_giant = Ghost(visual, "Giant", out m_giantMat, 0.7f);
        m_giant.gameObject.SetActive(false);

        m_sparks = Particles("KiSparks", true, 0.3f, 0.6f, 0.03f, 3f);
        m_rocks = Particles("KiRocks", false, 1f, 1.6f, 0f, 1f);    // 岩のかけら（光らない、落ちる）
        m_dust = Particles("KiDust", false, 3f, -0.05f, 0f, 1f);    // 土ぼこり（広がって消える）
    }

    // ---------------- きっかけ（効果音・揺れ） ----------------
    protected override void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB)
        {
            m_cutB = true;
            m_shake = Mathf.Max(m_shake, 0.3f);
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.6f, 0.8f);
        }
        // 跳ぶ：「ドンッ」と踏み切り、「ビュン」と上がる
        if (!m_leapSe && age >= LeapAt)
        {
            m_leapSe = true;
            m_shake = 0.7f;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.7f, 0.6f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.9f, 0.9f);
            Dust(World(Vector3.zero), 40, 3f);
        }
        // てっぺんで一回転：「シュバッ」
        if (!m_spinSe && age >= ApexAt)
        {
            m_spinSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.8f, 1.4f);
        }
        if (!m_cutD && age >= ShotD)
        {
            m_cutD = true;
            m_giant.gameObject.SetActive(false);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.9f, 0.75f);
        }
        // 叩きつける：「ズドォン！」（低く重く、2つ重ねる）
        if (!m_impactDone && age >= ImpactAt)
        {
            m_impactDone = true;
            m_shake = 1.2f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.5f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.8f, 0.8f);
            var at = World(Vector3.zero);
            for (int i = 0; i < 120; i++)
                VfxKit.Emit(m_rocks, at + Random.insideUnitSphere * 0.6f + Vector3.up * 0.1f,
                    new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized * Random.Range(2f, 9f) + Vector3.up * Random.Range(3f, 11f),
                    Random.Range(0.08f, 0.26f), Random.Range(0.8f, 1.4f), Color.Lerp(new Color(0.22f, 0.15f, 0.1f), new Color(0.4f, 0.3f, 0.22f), Random.value));
            for (int i = 0; i < 140; i++)
                VfxKit.Emit(m_sparks, at, new Vector3(Random.Range(-1f, 1f), Random.Range(0.2f, 1.2f), Random.Range(-1f, 1f)) * Random.Range(4f, 12f),
                    Random.Range(0.05f, 0.12f), Random.Range(0.2f, 0.5f), Random.value < 0.5f ? m_color : m_core);
            Dust(at, 70, 7f);
        }
    }

    void Dust(Vector3 at, int count, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_dust, at + dir * 0.4f + Vector3.up * 0.15f, dir * Random.Range(speed * 0.4f, speed) + Vector3.up * Random.Range(0.2f, 1.2f),
                Random.Range(0.5f, 1.1f), Random.Range(0.5f, 0.9f), new Color(0.45f, 0.38f, 0.3f, 0.55f));
        }
    }

    // ---------------- 動き ----------------
    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.6f, 0.65f, 0.2f), Vector3.up));
    static readonly Pose LowPose = new Pose(new Vector3(0.55f, 0.35f, -0.1f), Quaternion.LookRotation(new Vector3(0.5f, -0.2f, -0.6f), Vector3.up));   // 後ろへ引いてためる
    static readonly Pose RaisedPose = new Pose(new Vector3(0.12f, 0.95f, 0f), Quaternion.LookRotation(new Vector3(0.04f, 1f, -0.04f), Vector3.back));
    static readonly Pose BackPose = new Pose(new Vector3(0f, 0.9f, -0.2f), Quaternion.LookRotation(new Vector3(0f, 0.5f, -1f), Vector3.up));          // 頭の後ろまで振りかぶる
    static readonly Pose DownPose = new Pose(new Vector3(0f, 0.5f, 0.35f), Quaternion.LookRotation(new Vector3(0f, -0.8f, 1f), Vector3.up));   // 目の前の地面へ叩きつける

    // 時刻ごとの体の高さ（跳ぶ・落ちる）
    static float HeightAt(float age)
    {
        if (age < LeapAt) return 0f;
        if (age < ApexAt) return LeapHeight * Ease((age - LeapAt) / (ApexAt - LeapAt));
        if (age < ShotD) return LeapHeight + 0.4f * Mathf.Sin((age - ApexAt) / (ShotD - ApexAt) * Mathf.PI);
        if (age < ImpactAt) { float u = (age - ShotD) / (ImpactAt - ShotD); return LeapHeight * (1f - u * u); }
        return 0f;
    }

    protected override void Animate(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 pos = Vector3.zero;
        Vector3 scale = Vector3.one;
        float yaw = 0f, leanX = 0f, leanZ = 0f;
        Pose hammer = ReadyPose;

        if (age < ShotB)
        {
            // 縮んで跳ね、着地でつぶれて構える
            float u = age / ShotB;
            float hop = Mathf.Sin(Mathf.Clamp01((u - 0.12f) / 0.55f) * Mathf.PI);
            pos.y = 0.45f * hop;
            float sq = u < 0.12f ? Mathf.Sin(u / 0.12f * Mathf.PI) : (u > 0.67f ? Mathf.Sin((u - 0.67f) / 0.33f * Mathf.PI) * 0.8f : 0f);
            scale = new Vector3(1f + 0.14f * sq, 1f - 0.17f * sq + 0.08f * hop, 1f + 0.14f * sq);
            yaw = Mathf.Lerp(-30f, 0f, Ease(u));
        }
        else if (age < LeapAt)
        {
            // 力溜め：深くしゃがみ、だんだん激しく震える。跳ぶ直前にさらに縮む
            float u = Mathf.Clamp01((age - ShotB) / (LeapAt - ShotB));
            float crouch = Ease(u * 2.5f) * 0.7f + 0.3f * Mathf.Clamp01((u - 0.85f) / 0.15f);
            float tremble = 0.01f + 0.035f * u;
            pos.x = Mathf.Sin(age * 95f) * tremble;
            pos.y = -0.04f * crouch;
            scale = new Vector3(1f + 0.18f * crouch, 1f - 0.24f * crouch, 1f + 0.18f * crouch);
            hammer = Blend(ReadyPose, LowPose, Ease(u * 2f));
            leanX = 12f * crouch;
        }
        else if (age < ShotD)
        {
            // 跳躍：伸び上がって飛び、てっぺんで前へ一回転して、ハンマーを頭の後ろまで振りかぶる
            pos.y = HeightAt(age);
            float rise = Mathf.Clamp01((age - LeapAt) / 0.15f);
            scale = new Vector3(1f - 0.12f * (1f - rise) * rise * 4f, 1f + 0.25f * (1f - rise) * rise * 4f, 1f - 0.12f * (1f - rise) * rise * 4f);
            hammer = Blend(LowPose, RaisedPose, Ease(rise));
            float spin = Mathf.Clamp01((age - ApexAt) / (ShotD - 0.05f - ApexAt));
            leanX = -360f * Ease(spin);
            if (spin > 0f) hammer = Blend(RaisedPose, BackPose, Ease(spin));
        }
        else
        {
            // 激震：振りかぶったまま落ちてきて、着地の瞬間に目の前の地面へハンマーを叩きつけ、つぶれる
            pos.y = HeightAt(age);
            float strike = Mathf.Clamp01((age - (ImpactAt - 0.06f)) / 0.06f);
            hammer = Blend(BackPose, DownPose, strike);
            leanX = Mathf.Lerp(-10f, 18f, strike);
            if (age >= ImpactAt)
            {
                float after = Mathf.Clamp01((age - ImpactAt) / 0.3f);
                float sq = 1f - after;
                scale = new Vector3(1f + 0.3f * sq, 1f - 0.35f * sq, 1f + 0.3f * sq);
                pos.y = -0.05f * sq;
            }
            else scale = new Vector3(0.9f, 1.15f, 0.9f);   // 落ちる間は細長く
        }
        m_hero.localPosition = pos;
        m_hero.localRotation = BodyRot(yaw, leanX, leanZ);
        m_hero.localScale = scale;
        if (m_heroPivot != null) { m_heroPivot.localPosition = hammer.position; m_heroPivot.localRotation = hammer.rotation; }

        AnimateGround(age, dt, camRot);
        AnimateGiant(age);

        // 落ちる間：体のまわりに光の筋（空気を切る）
        if (dt > 0f && age >= ShotD && age < ImpactAt)
        {
            for (int k = 0; k < 8; k++)
                VfxKit.Emit(m_sparks, m_hero.position + Random.insideUnitSphere * 0.6f + Vector3.up * 0.5f, Vector3.up * Random.Range(10f, 18f),
                    Random.Range(0.03f, 0.06f), 0.12f, Random.value < 0.5f ? m_color : m_core);
        }
    }

    void AnimateGround(float age, float dt, Quaternion camRot)
    {
        m_groundMat.color = Color.Lerp(new Color(0.09f, 0.07f, 0.06f), Color.Lerp(m_color, Color.black, 0.8f), 0.35f);

        // ひび：力溜めで足元に短く走り、叩きつけで遠くまで一気に走る
        float charge = Mathf.Clamp01((age - (ShotB + 0.2f)) / (LeapAt - ShotB - 0.2f));
        float len = age < ImpactAt ? 0.9f * Ease(charge) : Mathf.Lerp(0.9f, 9f, Ease((age - ImpactAt) / 0.22f));
        bool visible = age < ShotC ? charge > 0f : age >= ImpactAt;   // 跳んでいる間は地面が映らない
        float hot = age >= ImpactAt ? Mathf.Lerp(1.8f, 1f, Mathf.Clamp01((age - ImpactAt) / 0.4f)) : 0.6f + 0.4f * charge;
        for (int i = 0; i < CrackCount; i++)
        {
            var g = m_cracks[i];
            var c = m_crackCores[i];
            bool on = visible && len > 0.01f && (age >= ImpactAt || i % 2 == 0);
            g.enabled = c.enabled = on;
            if (!on) continue;
            for (int k = 0; k < CrackPoints; k++)
            {
                var p = World(m_crackShape[i][k] * len * (age >= ImpactAt ? 1f : 0.8f + 0.2f * Mathf.Sin(i)) + Vector3.up * 0.02f);
                g.SetPosition(k, p);
                c.SetPosition(k, p);
            }
            float flick = 0.85f + 0.15f * Mathf.Sin(age * 35f + i);
            g.widthMultiplier = 0.32f * hot * flick;
            c.widthMultiplier = 0.08f * hot;
            SetColor(g, m_color, 0.9f);
            SetColor(c, m_core, 1f);
        }

        // 衝撃波の輪：叩きつけで3重に広がる
        for (int i = 0; i < RingCount; i++)
        {
            float e = age - RingAt[i];
            bool on = e >= 0f && e < 0.55f;
            m_rings[i].gameObject.SetActive(on);
            if (!on) continue;
            float u = e / 0.55f;
            m_rings[i].position = World(new Vector3(0f, 0.05f + 0.1f * i, 0f));
            m_rings[i].rotation = m_stage.transform.rotation * Quaternion.Euler(90f, 0f, 0f);
            m_rings[i].localScale = Vector3.one * Mathf.Lerp(1f, 16f - 3f * i, Ease(u));
            m_rings[i].GetComponent<MeshRenderer>().sharedMaterial.color = new Color(m_core.r, m_core.g, m_core.b, (1f - u) * 0.95f);
        }

        // 足元の光：力溜めでだんだん強く、叩きつけで大きく
        bool footOn = (age >= ShotB && age < LeapAt) || (age >= ImpactAt);
        m_footGlow.gameObject.SetActive(footOn);
        if (footOn)
        {
            float size = age < LeapAt ? 1.2f + 1.5f * charge : Mathf.Lerp(7f, 3f, Mathf.Clamp01((age - ImpactAt) / 0.4f));
            float a = age < LeapAt ? 0.25f + 0.4f * charge : Mathf.Lerp(0.9f, 0.3f, Mathf.Clamp01((age - ImpactAt) / 0.4f));
            AkadaruHeroCutIn.SetBillboard(m_footGlow, World(new Vector3(0f, 0.1f, 0f)), camRot, size * (0.95f + 0.05f * Mathf.Sin(age * 40f)), new Color(m_color.r, m_color.g, m_color.b, a));
        }

        // 力溜め：小石が浮き上がり、光の粒が足元から立ちのぼる
        if (dt > 0f && age >= ShotB && age < LeapAt)
        {
            int n = Mathf.RoundToInt(dt * (40f + 120f * charge));
            for (int k = 0; k < n; k++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
                var at = World(dir * Random.Range(0.4f, 2f));
                VfxKit.Emit(m_rocks, at, Vector3.up * Random.Range(2.5f, 5f) + dir * 0.3f, Random.Range(0.05f, 0.14f), Random.Range(0.5f, 0.8f),
                    new Color(0.3f, 0.22f, 0.15f));
                if (Random.value < 0.6f)
                    VfxKit.Emit(m_sparks, at, Vector3.up * Random.Range(2f, 5f), Random.Range(0.03f, 0.06f), Random.Range(0.3f, 0.5f), Random.value < 0.5f ? m_color : m_core);
            }
        }
    }

    // 背後の空の巨大なだるげんき（跳躍のカット）：ハンマーを振りかぶって見下ろす
    void AnimateGiant(float age)
    {
        bool on = age >= LeapAt + 0.05f && age < ShotD;
        if (m_giant.gameObject.activeSelf != on) m_giant.gameObject.SetActive(on);
        if (!on) return;
        float u = Ease(Mathf.Clamp01((age - LeapAt) / 0.4f));
        m_giant.localPosition = new Vector3(-1.5f, LeapHeight + Mathf.Lerp(-4f, 1.5f, u), 12f);
        m_giant.localScale = Vector3.one * 7f;
        m_giant.localRotation = BodyRot(-10f, 18f, 0f);
        var gp = AkadaruHeroCutIn.FindChild(m_giant, "HammerPivot");
        if (gp != null) { gp.localPosition = RaisedPose.position; gp.localRotation = RaisedPose.rotation; }
        m_giantMat.color = new Color(m_color.r, m_color.g, m_color.b, 0.38f * u * (0.9f + 0.1f * Mathf.Sin(age * 20f)));
    }

    // ---------------- カメラ ----------------
    protected override void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll)
    {
        roll = 0f;
        if (age < ShotB)
        {
            float u = age / ShotB;
            float follow = m_hero != null ? m_hero.localPosition.y * 0.7f : 0f;
            pos = Vector3.Lerp(new Vector3(0.75f, 0.3f, -2.5f), new Vector3(0.5f, 0.32f, -2.1f), Ease(u)) + Vector3.up * follow * 0.5f;
            look = new Vector3(0.05f, 0.5f + follow, 0f);
            fov = 44f;
            roll = -4f;
        }
        else if (age < ShotC)
        {
            // 地面すれすれから、少しずつ寄る（ひびと浮き上がる小石が見える）
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            pos = Vector3.Lerp(new Vector3(-1.1f, 0.12f, -3.2f), new Vector3(-0.7f, 0.14f, -2.4f), Ease(u));
            look = new Vector3(0f, 0.3f, 0f);
            fov = 55f;
            roll = 5f;
        }
        else if (age < ShotD)
        {
            // 真下から見上げて、跳んでいくのを追う
            float y = m_hero != null ? m_hero.localPosition.y : 0f;
            // 少し下からついていく（だるげんきが画面の上の方に大きく映るように）
            pos = new Vector3(0.7f, Mathf.Max(0.3f, y - 2.2f), -2.4f);
            look = new Vector3(0f, y + 0.1f, 0.4f);
            fov = 66f;
            roll = -6f;
        }
        else
        {
            // 地面から引きで：落ちてくるのと、広がる衝撃波
            float u = Mathf.Clamp01((age - ShotD) / (Total - ShotD));
            pos = Vector3.Lerp(new Vector3(0.5f, 1.0f, -5.4f), new Vector3(0.4f, 1.2f, -4.8f), Ease(u));
            float y = m_hero != null ? m_hero.localPosition.y : 0f;
            look = new Vector3(0f, Mathf.Lerp(0.2f, 2.6f, Mathf.Clamp01(y / LeapHeight)), 0.5f);
            fov = 60f;
            roll = 2f;
        }
    }

    protected override void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin)
    {
        var earth = new Color(0.12f, 0.07f, 0.04f);
        var deep = Color.Lerp(m_color, Color.black, 0.85f);
        if (age < ShotB) { baseCol = Color.Lerp(earth, deep, 0.5f); raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.22f); spin = -25f; }
        else if (age < ShotC)
        {
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            baseCol = earth;
            raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.15f + 0.25f * u);
            spin = -40f - 120f * u;
        }
        else if (age < ShotD) { baseCol = Color.Lerp(new Color(0.05f, 0.1f, 0.25f), m_color, 0.25f); raysCol = new Color(m_core.r, m_core.g, m_core.b, 0.35f); spin = -60f; }
        else
        {
            float flash = Mathf.Clamp01(1f - Mathf.Abs(age - ImpactAt) / 0.2f);
            baseCol = Color.Lerp(earth, Color.Lerp(m_color, Color.white, 0.4f), flash);
            raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.3f + 0.5f * flash);
            spin = -200f;
        }
    }

    protected override float FlashAt(float age)
    {
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Mathf.Max(Spike(age, ShotC, 0.1f), Spike(age, ShotD, 0.08f))));
        flash = Mathf.Max(flash, 0.6f * Spike(age, ImpactAt, 0.18f));
        float outro = Mathf.Clamp01((age - OutAt) / 0.08f) * (1f - Mathf.Clamp01((age - (Total - 0.06f)) / 0.06f));
        return Mathf.Max(flash, outro);
    }

    protected override float SpeedLinesAt(float age) => age < ShotB ? 0.5f : age < ShotC ? 0.35f : 0.7f;
    protected override bool LettersWhiteAt(float age) => age >= ImpactAt && age < ImpactAt + 0.12f;
}
