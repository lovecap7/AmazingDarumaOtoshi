using UnityEngine;

// いわだるの必殺技「いわだる崩し」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// ゆるべさんの IwadaruCutIn の差し替え口（IwadaruCutIn.Override）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・技は「積み木を全部使って巨大な隕石になり、空から落ちる」ので「岩をまとう → 天へ昇る → 落ちてくる」
//  ・岩は茶色、炎・溶岩のひびは橙（土と火の技）。名札の色はプレイヤーの色
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.60 構え　：低い位置から。いわだるが足を踏み鳴らし、地面が揺れて小石が浮く
//    B 0.60〜1.70 岩鎧　：まわりを回るカメラ。まわりの岩が飛んできて体に張りつき、岩の球になる。すき間から溶岩の光
//    C 1.70〜2.60 昇天　：真下から見上げる。岩の球が炎をまとって空高く昇る。背後に巨大ないわだる
//    D 2.60〜3.50 墜落　：地面から見上げる。燃える隕石が画面へまっすぐ落ちてきて、ぶつかる瞬間に白く飛ぶ
public class IwadaruHeroCutIn : HeroCutInBase
{
    const float ShotB = 0.6f, ShotC = 1.7f, ShotD = 2.6f, ImpactAt = 3.18f, TotalTime = 3.5f;
    const int RockCount = 28;
    const float BallR = 0.95f;
    static readonly Vector3 BallCenter = new Vector3(0f, 0.5f, 0f);
    static readonly Color Fire = new Color(1f, 0.42f, 0.08f);
    static readonly Color Flame = new Color(1f, 0.78f, 0.25f);

    public static float DebugFreezeAt = -1f;
    static IwadaruHeroCutIn s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        Yurube.IwadaruCutIn.Override = TryShow;
        Yurube.IwadaruCutIn.OverridePlaying = () => s_instance != null && s_instance.m_active;
    }

    // subject は隕石。その隕石を出しているいわだるを探す
    static bool TryShow(string specialName, GameObject subject)
    {
        if (!MatchVfxSettings.Current.iwadaruHeroCutIn || subject == null) return false;
        var field = typeof(Yurube.IwadaruSpecial).GetField("m_meteor", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
        Nakahira.DarumaCharacter caster = null;
        foreach (var sp in FindObjectsByType<Yurube.IwadaruSpecial>())
            if (sp != null && field != null && (Object)field.GetValue(sp) == subject) { caster = sp.Caster; break; }
        if (caster == null) caster = subject.GetComponentInParent<Nakahira.DarumaCharacter>();
        if (caster == null) return false;
        if (s_instance == null)
        {
            var go = new GameObject("IwadaruHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<IwadaruHeroCutIn>();
        }
        return s_instance.Begin(specialName, caster, "いわだる崩し", "いわだる", new Color(0.7f, 0.55f, 0.4f));
    }

    protected override float Total => TotalTime;
    protected override float FreezeAt => DebugFreezeAt;
    protected override Vector3 StageOrigin => new Vector3(20000f, 20000f, 21200f);

    // ---------------- 舞台の中身 ----------------
    Transform m_ground, m_ball, m_giant, m_fireGlow, m_fireCore, m_dustRing;
    Material m_groundMat, m_rockMat, m_giantMat;
    Transform[] m_rocks;
    Vector3[] m_rockHome, m_rockFrom;
    float[] m_rockAt;
    LineRenderer[] m_lava;
    ParticleSystem m_embers, m_flames, m_pebbles, m_dust;
    bool m_stompSe, m_cutB, m_cutC, m_riseSe, m_cutD, m_impactDone;
    int m_rocksLanded;

    protected override void BuildScene(Transform visual)
    {
        m_stompSe = m_cutB = m_cutC = m_riseSe = m_cutD = m_impactDone = false;
        m_rocksLanded = 0;

        AddLight(new Vector3(-1.6f, 2.5f, -2.5f), new Color(1f, 0.92f, 0.82f), 4.5f, 12f);
        AddLight(new Vector3(0.8f, 0.4f, -1.2f), Fire, 4f, 6f);

        m_groundMat = VfxKit.Mat(Texture2D.whiteTexture);
        m_owned.Add(m_groundMat);
        m_ground = Quad("Ground", m_groundMat, m_stage.transform);
        m_ground.localPosition = new Vector3(0f, -0.005f, 0f);
        m_ground.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m_ground.localScale = Vector3.one * 80f;

        // 岩の球（いわだるのまわりに岩が集まって張りつく）
        m_ball = new GameObject("RockBall").transform;
        m_ball.SetParent(m_stage.transform, false);
        m_ball.gameObject.layer = Layer;
        m_rockMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m_rockMat.SetColor("_BaseColor", new Color(0.36f, 0.3f, 0.25f));
        m_rockMat.SetFloat("_Smoothness", 0.15f);
        m_owned.Add(m_rockMat);
        m_rocks = new Transform[RockCount];
        m_rockHome = new Vector3[RockCount];
        m_rockFrom = new Vector3[RockCount];
        m_rockAt = new float[RockCount];
        for (int i = 0; i < RockCount; i++)
        {
            var go = new GameObject("Rock" + i) { layer = Layer };
            go.transform.SetParent(m_ball, false);
            go.AddComponent<MeshFilter>().sharedMesh = Yurube.IwaCraterEffect.GetRockMesh(i % 6);
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m_rockMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            // 球の表面に、すき間ができるくらいに並べる（黄金角でまんべんなく）
            float k = (i + 0.5f) / RockCount;
            float phi = Mathf.Acos(1f - 2f * k), theta = Mathf.PI * (1f + Mathf.Sqrt(5f)) * i;
            var dir = new Vector3(Mathf.Sin(phi) * Mathf.Cos(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(theta));
            m_rockHome[i] = dir * BallR;
            m_rockFrom[i] = dir * Random.Range(4f, 7f) + Vector3.up * Random.Range(-0.3f, 2f);
            m_rockAt[i] = ShotB + 0.1f + 0.85f * Mathf.Pow((float)i / RockCount, 0.8f);
            go.transform.localRotation = Random.rotation;
            go.transform.localScale = Vector3.one * Random.Range(0.55f, 0.8f);
            go.SetActive(false);
            m_rocks[i] = go.transform;
        }

        // 岩のすき間からのぞく溶岩の光（球のまわりの光る筋）
        var lavaMat = OwnedAdd(VfxKit.Beam, 2.6f);
        m_lava = new LineRenderer[6];
        for (int i = 0; i < m_lava.Length; i++)
        {
            m_lava[i] = Line("Lava", lavaMat, 9, false, m_ball);
            float tilt = i * 30f;
            for (int k = 0; k < 9; k++)
            {
                float a = k / 8f * Mathf.PI * 1.2f + i;
                var p = new Vector3(Mathf.Cos(a), Mathf.Sin(a) * 0.3f, Mathf.Sin(a)) * (BallR * 1.02f);
                m_lava[i].SetPosition(k, Quaternion.Euler(tilt, i * 57f, 0f) * p.normalized * BallR * 1.02f);
            }
        }

        // 岩の球を照らす炎の光（球と一緒に動く）
        var lightGo = new GameObject("BallFireLight");
        lightGo.transform.SetParent(m_ball, false);
        lightGo.transform.localPosition = BallCenter + new Vector3(0f, -0.4f, -1.6f);
        var fireLight = lightGo.AddComponent<Light>();
        fireLight.type = LightType.Point;
        fireLight.color = Fire;
        fireLight.intensity = 6f;
        fireLight.range = 6f;
        fireLight.shadows = LightShadows.None;

        m_fireGlow = GlowQuad("FireGlow", VfxKit.SoftDot, 2.4f);
        m_fireCore = GlowQuad("FireCore", VfxKit.SoftDot, 3.5f);
        m_dustRing = GlowQuad("DustRing", VfxKit.Ring, 2f);

        m_giant = Ghost(visual, "Giant", out m_giantMat, 0.7f);
        m_giant.gameObject.SetActive(false);

        m_embers = Particles("IwaEmbers", true, 0.3f, -0.1f, 0.03f, 3f);
        m_flames = Particles("IwaFlames", true, 1.8f, -0.2f, 0f, 2.2f);
        m_pebbles = Particles("IwaPebbles", false, 1f, 1.4f, 0f, 1f);
        m_dust = Particles("IwaDust", false, 2.8f, -0.03f, 0f, 1f);
    }

    // ---------------- きっかけ ----------------
    protected override void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        // 足を踏み鳴らす：「ドン」
        if (!m_stompSe && age >= 0.32f)
        {
            m_stompSe = true;
            m_shake = 0.6f;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.7f, 0.5f);
            Dust(World(Vector3.zero), 30, 3f);
        }
        if (!m_cutB && age >= ShotB)
        {
            m_cutB = true;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.6f, 0.7f);
        }
        // 岩が張りつくたびに「ゴツッ」と揺れる
        while (m_rocksLanded < RockCount && age >= m_rockAt[m_rocksLanded] + 0.18f)
        {
            int i = m_rocksLanded++;
            m_shake = Mathf.Max(m_shake, 0.25f);
            if (i % 4 == 0) PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.35f, 0.9f + 0.02f * i);
            var at = m_ball.TransformPoint(m_rockHome[i] * 1.1f);
            for (int k = 0; k < 6; k++)
                VfxKit.Emit(m_pebbles, at, Random.insideUnitSphere * 2.5f, Random.Range(0.05f, 0.1f), 0.5f, new Color(0.35f, 0.28f, 0.22f));
        }
        if (!m_cutC && age >= ShotC)
        {
            m_cutC = true;
            m_shake = 0.7f;
            m_giant.gameObject.SetActive(true);
        }
        // 昇る：「ゴオォッ」
        if (!m_riseSe && age >= ShotC + 0.05f)
        {
            m_riseSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 0.55f);
            Dust(World(Vector3.zero), 50, 6f);
        }
        if (!m_cutD && age >= ShotD)
        {
            m_cutD = true;
            m_giant.gameObject.SetActive(false);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 0.45f);
        }
        // ぶつかる：「ズドォン！」
        if (!m_impactDone && age >= ImpactAt)
        {
            m_impactDone = true;
            m_shake = 1.3f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.42f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.8f, 0.7f);
        }
    }

    void Dust(Vector3 at, int count, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_dust, at + dir * 0.5f + Vector3.up * 0.15f, dir * Random.Range(speed * 0.4f, speed) + Vector3.up * Random.Range(0.2f, 1.2f),
                Random.Range(0.6f, 1.2f), Random.Range(0.5f, 0.9f), new Color(0.5f, 0.42f, 0.34f, 0.55f));
        }
    }

    // ---------------- 動き ----------------
    // 岩の球の中心の高さ・位置（C で昇り、D で画面へ落ちてくる）
    Vector3 BallPos(float age)
    {
        if (age < ShotC) return BallCenter;
        if (age < ShotD) { float u = (age - ShotC) / (ShotD - ShotC); return BallCenter + Vector3.up * 14f * Ease(u * 1.1f); }
        float d = Mathf.Clamp01((age - ShotD) / (ImpactAt - ShotD));
        return Vector3.Lerp(new Vector3(0.6f, 16f, 10f), new Vector3(0f, 1.2f, -3.4f), d * d);
    }

    protected override void Animate(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 pos = Vector3.zero, scale = Vector3.one;
        float yaw = 0f, leanX = 0f;

        if (age < ShotB)
        {
            // どっしり構えて、片足（体）を持ち上げて踏み鳴らす
            float u = age / ShotB;
            float lift = Mathf.Sin(Mathf.Clamp01(u / 0.5f) * Mathf.PI) * 0.25f;
            pos.y = lift;
            float sq = Mathf.Clamp01(1f - Mathf.Abs(u - 0.55f) / 0.15f);
            scale = new Vector3(1f + 0.2f * sq, 1f - 0.22f * sq, 1f + 0.2f * sq);
            yaw = Mathf.Lerp(25f, 0f, Ease(u));
        }
        else
        {
            // 岩をまとう間は体を丸める
            float u = Mathf.Clamp01((age - ShotB) / 0.5f);
            scale = Vector3.one * Mathf.Lerp(1f, 0.85f, u);
            leanX = 15f * u;
        }
        m_hero.localPosition = pos;
        m_hero.localRotation = BodyRot(yaw, leanX, 0f);
        m_hero.localScale = scale;
        m_hero.gameObject.SetActive(age < ShotC);   // 昇ってからは岩の中

        // 岩の球
        var bp = BallPos(age);
        m_ball.localPosition = bp - BallCenter;
        m_ball.localRotation = Quaternion.Euler(age > ShotC ? (age - ShotC) * 400f : 0f, (age - ShotB) * 60f, 0f);
        m_ball.localScale = Vector3.one * (age < ShotD ? 1f : 1.5f);
        for (int i = 0; i < RockCount; i++)
        {
            float e = (age - m_rockAt[i]) / 0.2f;
            var r = m_rocks[i];
            bool on = e >= 0f;
            if (r.gameObject.activeSelf != on) r.gameObject.SetActive(on);
            if (!on) continue;
            float u = Mathf.Clamp01(e);
            r.localPosition = BallCenter + Vector3.LerpUnclamped(m_rockFrom[i], m_rockHome[i], u * u);
        }
        bool ballDone = age > m_rockAt[RockCount - 1] + 0.2f;
        float lavaHot = Mathf.Clamp01((age - (ShotB + 0.5f)) / 0.6f) * (0.8f + 0.2f * Mathf.Sin(age * 25f));
        foreach (var lr in m_lava)
        {
            lr.enabled = lavaHot > 0.01f;
            lr.transform.localPosition = BallCenter;
            lr.widthMultiplier = 0.09f + 0.05f * lavaHot;
            SetColor(lr, Fire, lavaHot);
        }

        // 炎：昇り始めてから
        bool burning = age >= ShotC - 0.1f;
        Vector3 world = World(bp);
        m_fireGlow.gameObject.SetActive(burning);
        m_fireCore.gameObject.SetActive(burning);
        if (burning)
        {
            float flick = 0.9f + 0.1f * Mathf.Sin(age * 41f);
            float big = age < ShotD ? 1f : 1.5f;
            // 炎の光は球の後ろ（進む向きの反対）にずらして、岩の形が見えるようにする
            Vector3 behind = (World(BallPos(age - 0.05f)) - world);
            behind = age < ShotD ? Vector3.down * 0.8f : (behind.sqrMagnitude > 1e-4f ? behind.normalized * 1.2f : Vector3.zero);
            AkadaruHeroCutIn.SetBillboard(m_fireGlow, world + behind * big, camRot, 6f * big * flick, new Color(Fire.r, Fire.g, Fire.b, 0.85f));
            AkadaruHeroCutIn.SetBillboard(m_fireCore, world + behind * big * 0.6f, camRot, 2.8f * big * flick, new Color(Flame.r, Flame.g, Flame.b, 0.6f));
            if (dt > 0f)
            {
                Vector3 back = age < ShotD ? Vector3.down : (World(BallPos(age - 0.05f)) - world).normalized;
                int n = Mathf.RoundToInt(dt * 260f);
                for (int k = 0; k < n; k++)
                {
                    var from = world + Random.insideUnitSphere * BallR * big;
                    VfxKit.Emit(m_flames, from, back * Random.Range(5f, 12f) + Random.insideUnitSphere * 1.5f, Random.Range(0.6f, 1.3f) * big, Random.Range(0.2f, 0.4f),
                        Random.value < 0.6f ? new Color(Fire.r, Fire.g, Fire.b, 0.7f) : new Color(Flame.r, Flame.g, Flame.b, 0.7f));
                    if (Random.value < 0.4f)
                        VfxKit.Emit(m_embers, from, back * Random.Range(8f, 16f) + Random.insideUnitSphere * 3f, Random.Range(0.05f, 0.1f), Random.Range(0.3f, 0.6f), Flame);
                }
            }
        }

        // 構え〜岩鎧：地面の揺れで小石が浮き、溶岩の火の粉が立つ
        if (dt > 0f && age < ShotC)
        {
            int n = Mathf.RoundToInt(dt * (age < ShotB ? 30f : 60f));
            for (int k = 0; k < n; k++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
                var at = World(dir * Random.Range(0.6f, 2.5f));
                VfxKit.Emit(m_pebbles, at, Vector3.up * Random.Range(2f, 4f), Random.Range(0.05f, 0.12f), Random.Range(0.4f, 0.7f), new Color(0.32f, 0.26f, 0.2f));
                if (ballDone && Random.value < 0.7f)
                    VfxKit.Emit(m_embers, World(BallCenter) + Random.insideUnitSphere * BallR, Vector3.up * Random.Range(1f, 3f), Random.Range(0.04f, 0.08f), 0.5f, Fire);
            }
        }

        // 踏み鳴らし・昇る瞬間の、地面の輪
        float ringE = age >= ShotC ? (age - ShotC) / 0.5f : (age - 0.32f) / 0.4f;
        bool ringOn = ringE >= 0f && ringE < 1f && age < ShotD;
        m_dustRing.gameObject.SetActive(ringOn);
        if (ringOn)
        {
            m_dustRing.position = World(new Vector3(0f, 0.04f, 0f));
            m_dustRing.rotation = m_stage.transform.rotation * Quaternion.Euler(90f, 0f, 0f);
            m_dustRing.localScale = Vector3.one * Mathf.Lerp(1f, age >= ShotC ? 14f : 6f, Ease(ringE));
            m_dustRing.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(Flame.r, Flame.g, Flame.b, 0.8f * (1f - ringE));
        }

        m_groundMat.color = new Color(0.15f, 0.11f, 0.08f);
        AnimateGiant(age);
    }

    // 背後の空の巨大ないわだる：腕組みのように胸を張って見下ろす
    void AnimateGiant(float age)
    {
        if (!m_giant.gameObject.activeSelf) return;
        float u = Ease(Mathf.Clamp01((age - ShotC) / 0.45f));
        float y = BallPos(age).y;
        m_giant.localPosition = new Vector3(-4.5f, y - 4f + 2.5f * u, 12f);
        m_giant.localScale = Vector3.one * 7f;
        m_giant.localRotation = BodyRot(20f, -8f, 0f);
        m_giantMat.color = new Color(1f, 0.3f, 0.05f, 0.5f * u * (0.9f + 0.1f * Mathf.Sin(age * 18f)));
    }

    // ---------------- カメラ ----------------
    protected override void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll)
    {
        roll = 0f;
        if (age < ShotB)
        {
            float u = age / ShotB;
            pos = Vector3.Lerp(new Vector3(-0.9f, 0.18f, -3.2f), new Vector3(-0.6f, 0.2f, -2.6f), Ease(u));
            look = new Vector3(0f, 0.55f, 0f);
            fov = 50f;
            roll = 4f;
        }
        else if (age < ShotC)
        {
            float u = (age - ShotB) / (ShotC - ShotB);
            float ang = Mathf.Lerp(-50f, 40f, u) * Mathf.Deg2Rad;
            float r = Mathf.Lerp(6.2f, 5.2f, u);
            pos = new Vector3(Mathf.Sin(ang) * r, Mathf.Lerp(0.7f, 1.5f, u), -Mathf.Cos(ang) * r);
            look = BallCenter;
            fov = 48f;
            roll = -5f;
        }
        else if (age < ShotD)
        {
            // 真下から見上げて、昇っていく球を追う
            float y = BallPos(age).y;
            pos = new Vector3(0.9f, Mathf.Max(0.3f, y - 4.5f), -2.6f);
            look = new Vector3(0f, y + 0.4f, 0.3f);
            fov = 64f;
            roll = 6f;
        }
        else
        {
            // 地面から空を見上げる。隕石がまっすぐ落ちてくる
            float u = Mathf.Clamp01((age - ShotD) / (ImpactAt - ShotD));
            pos = new Vector3(0f, 0.5f, -6.5f);
            look = Vector3.Lerp(new Vector3(0.4f, 9f, 8f), BallPos(age), 0.6f + 0.4f * u);
            fov = 62f;
            roll = -3f;
        }
    }

    protected override void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin)
    {
        var earth = new Color(0.16f, 0.1f, 0.06f);
        if (age < ShotB) { baseCol = earth; raysCol = new Color(0.8f, 0.6f, 0.4f, 0.2f); spin = -20f; }
        else if (age < ShotC)
        {
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            baseCol = Color.Lerp(earth, new Color(0.22f, 0.08f, 0.03f), u);
            raysCol = new Color(Fire.r, Fire.g, Fire.b, 0.15f + 0.25f * u);
            spin = 30f + 60f * u;
        }
        else if (age < ShotD) { baseCol = new Color(0.08f, 0.04f, 0.12f); raysCol = new Color(Fire.r, Fire.g, Fire.b, 0.4f); spin = 25f; }
        else
        {
            float u = Mathf.Clamp01((age - ShotD) / (ImpactAt - ShotD));
            baseCol = Color.Lerp(new Color(0.08f, 0.02f, 0.03f), new Color(0.3f, 0.06f, 0.02f), u * u);
            raysCol = new Color(Fire.r, Fire.g, Fire.b, 0.2f + 0.25f * u);
            spin = 90f + 120f * u;
        }
    }

    protected override float FlashAt(float age)
    {
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Mathf.Max(Spike(age, ShotC, 0.1f), Spike(age, ShotD, 0.08f))));
        // ぶつかったら白く飛んで、そのまま試合へ
        float hit = Mathf.Clamp01((age - ImpactAt) / 0.06f) * (1f - Mathf.Clamp01((age - (TotalTime - 0.08f)) / 0.08f));
        return Mathf.Max(flash, hit);
    }

    protected override float SpeedLinesAt(float age) => age < ShotB ? 0.45f : age < ShotC ? 0.35f : 0.7f;
    protected override bool LettersWhiteAt(float age) => age >= ImpactAt;
}
