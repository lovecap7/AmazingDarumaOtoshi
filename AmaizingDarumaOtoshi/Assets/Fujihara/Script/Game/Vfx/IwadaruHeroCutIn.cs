using System.Collections.Generic;
using UnityEngine;

// いわだるの必殺技「巨岩墜落」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの化身召喚と必殺技）。
// ゆるべさんの IwadaruCutIn の差し替え口（IwadaruCutIn.Override）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・技（2026-12-04 末原さん版）は「岩になって真上へ跳び、その場へ叩きつける。まわりは即死、少し遅れて広い余震で段を削る。
//    パッシブの落石の岩は、届くと砕けてまわりの敵に当たる」
//  ・見せ方（化身召喚の場面がお手本）：地面から岩がゴゴゴと光の柱と一緒に飛び出して頭上に集まり、巨大な岩の塊になる。
//    いわだるが塊より高く跳び、空中でハンマーを振りかぶって塊を地面へ叩き落とす → 即死の輪 → 余震 → まわりの落石が砕ける
//  ・岩は茶色、光の柱・ひびは金と橙（土の技）。名札・技名の色はプレイヤーの色
//  ・カット割り（約 2.7 秒）
//    A 0.00〜0.50 構え　：低い位置から。いわだるが着地して、どっしり構える
//    B 0.50〜1.45 隆起　：見上げながら回るカメラ。足元のまわりの地面が割れ、岩が光の柱と一緒に次々に飛び出して昇っていく
//    C 1.45〜2.50 集結　：真下から見上げる。岩が頭上で集まって巨大な岩の塊になる。背後に巨大ないわだる。
//                         いわだるが塊より高く跳び（カメラも上がる）、空中で頭の後ろまで振りかぶって、一気に振り下ろす
//    D 2.50〜2.66 墜落　：引きの横から。叩かれた岩の塊が真っ逆さまに落ち始めたところで、白く飛んで試合へ
//                         （地面に落ちるのは試合の中の演出が見せるので、カットインでは落とさない）
public class IwadaruHeroCutIn : HeroCutInBase
{
    // StompAt = ハンマーが岩の塊に当たって、塊が落ち始める時刻
    const float ShotB = 0.5f, ShotC = 1.45f, ShotD = 2.5f, StompAt = 2.5f, ImpactAt = 2.7f, AfterAt = 3.0f;
    // 地面に落ちる前に切る（落ちる・叩きつけるのは試合の中の演出が見せる。末原さんの要望 2026-12-07）
    // ※ ImpactAt・AfterAt より後の演出（即死の輪・余震・落石が砕ける）は、今は流れない。カットインを長くすれば戻る
    const float TotalTime = 2.66f;
    const float JumpAt = 1.75f, ApexAt = 2.12f, SwingAt = 2.4f; // 塊より高く跳ぶ → 空中で振りかぶる → 振り下ろす
    static readonly Vector3 ApexOffset = new Vector3(1.3f, 1.7f, 0f);   // 跳んだ先（塊のてっぺんから見て、横・上）
    static readonly Vector3 SwingOffset = new Vector3(1.15f, 1.1f, 0f); // 振り下ろしたときの位置（塊のてっぺんへ近づく）

    // ハンマーの角度（いわだるの体から見て、前＝0°・真上＝90°・頭の後ろ＝150°・前の下＝-45°）
    const float RaisedAngle = 90f, BackAngle = 125f, DownAngle = -45f;

    // 頭の上を通る円弧に沿ったハンマーの持ち方（振り下ろしが必ず頭の上を通るように、角度で決める）
    static Pose SwingPose(float angle)
    {
        float rad = angle * Mathf.Deg2Rad;
        var pos = new Vector3(0f, 0.72f + 0.3f * Mathf.Sin(rad), 0.3f * Mathf.Cos(rad));
        return new Pose(pos, Quaternion.AngleAxis(-angle, Vector3.right));
    }
    const int RockCount = 30, CrackCount = 10, CrackPoints = 8, FallenRocks = 6, Pillars = 8;
    const float BigR = 1.9f, BoulderY = 6.5f;                   // 岩の塊の半径・高さ
    const float KillRadius = 4.5f, AfterRadius = 13f;           // 舞台の上での見た目の大きさ（本番の比 4.5 : 11 に近づけた）
    static readonly Color Lava = new Color(1f, 0.42f, 0.08f);
    static readonly Color Gold = new Color(1f, 0.82f, 0.25f);
    static readonly Color Kill = new Color(1f, 0.25f, 0.08f);
    static readonly Color Earth = new Color(0.5f, 0.42f, 0.34f);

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

    // subject は岩（隕石）。その岩を出しているいわだるを探す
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
        return s_instance.Begin(specialName, caster, "巨岩墜落", "いわだる", new Color(0.7f, 0.55f, 0.4f));
    }

    protected override float Total => TotalTime;
    protected override float FreezeAt => DebugFreezeAt;
    // 短縮版：構え → 岩の塊より高く跳んで叩き落とす
    protected override float[] ShortParts => new[] { 0f, ShotB, 0.3f, JumpAt, TotalTime, 0.95f };
    protected override Vector3 StageOrigin => new Vector3(20000f, 20000f, 21200f);

    // 地面から飛び出して、岩の塊に集まる岩1つ分
    class Rock
    {
        public Transform t;
        public Vector3 ground, home;        // 飛び出す地面の場所・岩の塊の中での場所
        public float emergeAt, gatherAt;     // 飛び出す時刻・集まり終える時刻
        public Quaternion spinAxis;
        public int pillar;                   // 一緒に光る柱
    }

    // 砕ける落石の岩1つ分
    class Fallen
    {
        public Transform rock, flash;
        public Vector3 pos;
        public float radius, burstAt = -1f;
        public Transform[] pieces;
        public Vector3[] vel;
    }

    // ---------------- 舞台の中身 ----------------
    Transform m_ground, m_giant, m_core, m_dustRing, m_killRing, m_afterRing, m_crater;
    Material m_groundMat, m_rockMat, m_giantMat;
    readonly List<Rock> m_rocks = new List<Rock>();
    Transform[] m_pillars;
    Vector3[] m_pillarAt;
    float[] m_pillarFlash;
    LineRenderer[] m_cracks, m_crackCores;
    Vector3[][] m_crackShape;
    readonly List<Fallen> m_fallen = new List<Fallen>();
    ParticleSystem m_sparks, m_pebbles, m_dust;
    bool m_cutB, m_cutC, m_jumpSe, m_landSe, m_cutD, m_stompSe, m_impactDone, m_afterDone;
    Pose m_restPose;   // 跳ぶ前のハンマーの持ち方（ここから振りかぶりへつなぐ）
    int m_emerged;
    float m_dustAcc, m_rumbleAcc;

    protected override void BuildScene(Transform visual)
    {
        m_cutB = m_cutC = m_jumpSe = m_landSe = m_cutD = m_stompSe = m_impactDone = m_afterDone = false;
        m_emerged = 0;
        m_dustAcc = m_rumbleAcc = 0f;
        m_rocks.Clear();
        m_fallen.Clear();

        AddLight(new Vector3(-1.6f, 2.5f, -2.5f), new Color(1f, 0.92f, 0.82f), 4.5f, 16f);
        AddLight(new Vector3(0.8f, 0.4f, -1.2f), Gold, 4f, 7f);
        AddLight(new Vector3(0f, BoulderY - 2.5f, -2f), Gold, 6f, 9f);   // 岩の塊を下から照らす

        m_groundMat = VfxKit.Mat(Texture2D.whiteTexture);
        m_owned.Add(m_groundMat);
        m_ground = Quad("Ground", m_groundMat, m_stage.transform);
        m_ground.localPosition = new Vector3(0f, -0.005f, 0f);
        m_ground.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m_ground.localScale = Vector3.one * 90f;

        m_rockMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m_rockMat.SetColor("_BaseColor", new Color(0.42f, 0.34f, 0.27f));
        m_rockMat.SetFloat("_Smoothness", 0.15f);
        m_owned.Add(m_rockMat);

        // 光の柱（岩が飛び出すところに立つ）
        m_pillars = new Transform[Pillars];
        m_pillarAt = new Vector3[Pillars];
        m_pillarFlash = new float[Pillars];
        for (int i = 0; i < Pillars; i++)
        {
            float a = (i + 0.5f) / Pillars * Mathf.PI * 2f;
            m_pillarAt[i] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * Random.Range(2.2f, 3.6f);
            m_pillars[i] = GlowQuad("Pillar" + i, VfxKit.Pillar, 3f);
            m_pillars[i].gameObject.SetActive(false);
            m_pillarFlash[i] = -1f;
        }

        // 地面から飛び出して、頭上の岩の塊に集まる岩
        for (int i = 0; i < RockCount; i++)
        {
            int pillar = i % Pillars;
            var r = new Rock { pillar = pillar };
            r.t = RockMesh("Rock" + i, m_stage.transform, i % 6);
            var near = m_pillarAt[pillar];
            r.ground = near + new Vector3(Random.Range(-0.8f, 0.8f), 0f, Random.Range(-0.8f, 0.8f));
            // 岩の塊の表面に、まんべんなく並べる（黄金角）
            float k = (i + 0.5f) / RockCount;
            float phi = Mathf.Acos(1f - 2f * k), theta = Mathf.PI * (1f + Mathf.Sqrt(5f)) * i;
            r.home = new Vector3(Mathf.Sin(phi) * Mathf.Cos(theta), Mathf.Cos(phi), Mathf.Sin(phi) * Mathf.Sin(theta)) * BigR;
            r.emergeAt = ShotB + 0.05f + 0.75f * ((float)i / RockCount) + Random.Range(0f, 0.05f);
            r.gatherAt = Mathf.Max(r.emergeAt + 0.55f, ShotC + 0.05f + 0.3f * ((float)i / RockCount));
            r.spinAxis = Random.rotation;
            r.t.localScale = Vector3.one * Random.Range(1.1f, 1.6f);
            r.t.gameObject.SetActive(false);
            m_rocks.Add(r);
        }

        // 地割れ（隆起で足元に走り、叩きつけで即死の範囲まで、余震でもっと遠くへ）
        var crackMat = OwnedAdd(VfxKit.Beam, 2.2f);
        var crackCoreMat = OwnedAdd(VfxKit.Beam, 3.5f);
        m_cracks = new LineRenderer[CrackCount];
        m_crackCores = new LineRenderer[CrackCount];
        m_crackShape = new Vector3[CrackCount][];
        var taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f));
        for (int i = 0; i < CrackCount; i++)
        {
            m_cracks[i] = Line("Crack", crackMat, CrackPoints);
            m_crackCores[i] = Line("CrackCore", crackCoreMat, CrackPoints);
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

        // まわりの落石の岩（パッシブ「落石」。余震が届くと砕ける）
        for (int i = 0; i < FallenRocks; i++)
        {
            float a = (i + 0.3f) / FallenRocks * Mathf.PI * 2f + 0.4f;
            float r = Random.Range(6f, 10f);
            var f = new Fallen { pos = new Vector3(Mathf.Sin(a) * r, 0f, Mathf.Cos(a) * r + 1.5f) };
            f.radius = new Vector2(f.pos.x, f.pos.z).magnitude;
            f.rock = RockMesh("Fallen" + i, m_stage.transform, i % 6);
            f.rock.localPosition = f.pos + Vector3.up * 0.45f;
            f.rock.localRotation = Quaternion.Euler(Random.Range(-10f, 10f), Random.Range(0f, 360f), 0f);
            f.rock.localScale = new Vector3(1.2f, 1.4f, 1.2f);
            f.flash = GlowQuad("FallenFlash" + i, VfxKit.SoftDot, 2.6f);
            f.flash.gameObject.SetActive(false);
            f.pieces = new Transform[6];
            f.vel = new Vector3[6];
            for (int k = 0; k < 6; k++)
            {
                f.pieces[k] = RockMesh("Piece", m_stage.transform, k);
                f.pieces[k].localScale = Vector3.one * Random.Range(0.25f, 0.45f);
                f.pieces[k].gameObject.SetActive(false);
            }
            m_fallen.Add(f);
        }

        m_core = GlowQuad("Core", VfxKit.SoftDot, 3f);
        m_crater = GlowQuad("Crater", VfxKit.SoftDot, 2.2f);
        m_dustRing = GlowQuad("DustRing", VfxKit.Ring, 2f);
        m_killRing = GlowQuad("KillRing", VfxKit.Ring, 3f);
        m_afterRing = GlowQuad("AfterRing", VfxKit.Ring, 2.6f);

        m_giant = Ghost(visual, "Giant", out m_giantMat, 0.7f);
        m_giant.gameObject.SetActive(false);

        m_sparks = Particles("IwaSparks", true, 0.3f, 0.5f, 0.03f, 3f);
        m_pebbles = Particles("IwaPebbles", false, 1f, 1.6f, 0f, 1f);
        m_dust = Particles("IwaDust", false, 2.8f, -0.03f, 0f, 1f);
    }

    Transform RockMesh(string name, Transform parent, int shape)
    {
        var go = new GameObject(name) { layer = Layer };
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = Yurube.IwaCraterEffect.GetRockMesh(shape);
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = m_rockMat;
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        return go.transform;
    }

    // ---------------- きっかけ ----------------
    protected override void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        // 隆起の始まり：「ゴゴゴゴ…」と低く鳴り続ける
        if (!m_cutB && age >= ShotB)
        {
            m_cutB = true;
            m_shake = 0.4f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.6f, 0.45f);
        }
        // 岩が地面から飛び出すたびに「ドゴッ」
        while (m_emerged < m_rocks.Count && age >= m_rocks[m_emerged].emergeAt)
        {
            var r = m_rocks[m_emerged++];
            m_shake = Mathf.Max(m_shake, 0.3f);
            m_pillarFlash[r.pillar] = age;
            if (m_emerged % 3 == 0) PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.4f, 0.55f + 0.02f * m_emerged);
            var at = World(r.ground);
            for (int k = 0; k < 8; k++)
                VfxKit.Emit(m_pebbles, at + Vector3.up * 0.1f, Random.insideUnitSphere * 2f + Vector3.up * Random.Range(3f, 6f), Random.Range(0.06f, 0.14f), Random.Range(0.5f, 0.8f), new Color(0.35f, 0.28f, 0.22f));
            Dust(at, 6, 2f);
        }
        if (!m_cutC && age >= ShotC) { m_cutC = true; m_shake = 0.6f; m_giant.gameObject.SetActive(true); }
        // 塊より高く跳ぶ：「シュッ」
        if (!m_jumpSe && age >= JumpAt) { m_jumpSe = true; PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.9f, 0.9f); }
        // 振り下ろし始め：「ブォン」
        if (!m_landSe && age >= SwingAt)
        {
            m_landSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 0.6f);
        }
        if (!m_cutD && age >= ShotD) { m_cutD = true; m_giant.gameObject.SetActive(false); }
        // ハンマーが当たって突き落とす：「ガキィン！」→「ゴォッ」
        if (!m_stompSe && age >= StompAt)
        {
            m_stompSe = true;
            m_shake = Mathf.Max(m_shake, 0.9f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.8f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.7f, 0.5f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 0.45f);
            // 当たったところから金と橙の火花、岩のかけら
            var hit = World(BoulderPos(age) + new Vector3(0.4f, BigR, 0f));
            for (int k = 0; k < 70; k++)
                VfxKit.Emit(m_sparks, hit, new Vector3(Random.Range(-1f, 1f), Random.Range(-0.2f, 1f), Random.Range(-1f, 1f)) * Random.Range(4f, 11f),
                    Random.Range(0.05f, 0.12f), Random.Range(0.3f, 0.5f), Random.value < 0.5f ? Gold : Lava);
            for (int k = 0; k < 16; k++)
                VfxKit.Emit(m_pebbles, hit, new Vector3(Random.Range(-1f, 1f), Random.Range(0.2f, 1f), Random.Range(-1f, 1f)) * Random.Range(3f, 7f),
                    Random.Range(0.1f, 0.22f), Random.Range(0.6f, 0.9f), new Color(0.38f, 0.3f, 0.23f));
        }
        // 叩きつけ：「ズドォン！」（即死の範囲）
        if (!m_impactDone && age >= ImpactAt)
        {
            m_impactDone = true;
            m_shake = 1.3f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.42f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.8f, 0.7f);
            var at = World(Vector3.zero);
            for (int i = 0; i < 110; i++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
                VfxKit.Emit(m_pebbles, at + dir * 1.5f + Vector3.up * 0.2f, dir * Random.Range(2f, 9f) + Vector3.up * Random.Range(4f, 12f),
                    Random.Range(0.12f, 0.32f), Random.Range(0.8f, 1.3f), Color.Lerp(new Color(0.25f, 0.2f, 0.15f), new Color(0.45f, 0.37f, 0.28f), Random.value));
            }
            for (int i = 0; i < 140; i++)
                VfxKit.Emit(m_sparks, at + Vector3.up * 0.3f, new Vector3(Random.Range(-1f, 1f), Random.Range(0.3f, 1.3f), Random.Range(-1f, 1f)) * Random.Range(4f, 13f),
                    Random.Range(0.05f, 0.12f), Random.Range(0.25f, 0.55f), Random.value < 0.5f ? Lava : Gold);
            Dust(at, 90, 7f);
        }
        // 余震：「ゴゴゴッ」と低く広がる
        if (!m_afterDone && age >= AfterAt)
        {
            m_afterDone = true;
            m_shake = Mathf.Max(m_shake, 0.9f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.9f, 0.35f);
        }
    }

    void Dust(Vector3 at, int count, float speed)
    {
        for (int i = 0; i < count; i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_dust, at + dir * 0.5f + Vector3.up * 0.15f, dir * Random.Range(speed * 0.4f, speed) + Vector3.up * Random.Range(0.2f, 1.2f),
                Random.Range(0.6f, 1.3f), Random.Range(0.5f, 0.9f), new Color(Earth.r, Earth.g, Earth.b, 0.55f));
        }
    }

    // ---------------- 動き ----------------
    // 岩の塊の中心：頭上に集まり、踏みつけで真っ逆さまに落ちて地面にめりこむ
    Vector3 BoulderPos(float age)
    {
        float rest = BigR * 0.7f;
        if (age < StompAt) return new Vector3(0f, BoulderY + 0.15f * Mathf.Sin(age * 6f), 0f);
        if (age < ImpactAt)
        {
            float d = (age - StompAt) / (ImpactAt - StompAt);
            return new Vector3(0f, Mathf.Lerp(BoulderY, rest, d * d), 0f);
        }
        return new Vector3(0f, rest, 0f);
    }

    // 岩の塊の回り方（集まる間はゆっくり回り、落ちたら止まる）
    Quaternion BoulderRot(float age) => Quaternion.Euler(0f, Mathf.Min(age, ImpactAt) * 40f, 0f);

    // いわだるの足元（地面 → 塊より高く跳ぶ → 振り下ろしながら塊へ近づく → 落ちる塊を追いかけて乗る）
    Vector3 HeroPos(float age)
    {
        Vector3 top = BoulderPos(age) + Vector3.up * BigR;
        Vector3 apex = new Vector3(0f, BoulderY + BigR, 0f) + ApexOffset;
        if (age < JumpAt) return Vector3.zero;
        if (age < ApexAt)
        {
            float u = (age - JumpAt) / (ApexAt - JumpAt);
            float e = 1f - (1f - u) * (1f - u);                 // 勢いよく飛び出して、頂点でふわっと止まる
            var p = Vector3.Lerp(Vector3.zero, apex, e);
            p.x -= 1.2f * Mathf.Sin(u * Mathf.PI);              // 塊をよけて外側を回り込む
            return p;
        }
        if (age < SwingAt)
            return apex + Vector3.up * (0.25f * Mathf.Sin((age - ApexAt) / (SwingAt - ApexAt) * Mathf.PI));   // 頂点で少し浮く
        Vector3 swing = new Vector3(0f, BoulderY + BigR, 0f) + SwingOffset;
        if (age < StompAt)
            return Vector3.Lerp(apex, swing, Ease((age - SwingAt) / (StompAt - SwingAt)));
        // 叩いたあと：落ちていく塊を追いかけて、てっぺんに乗る
        float f = Ease(Mathf.Clamp01((age - StompAt) / (ImpactAt - StompAt + 0.1f)));
        return Vector3.Lerp(swing, top + new Vector3(0.5f, 0.85f, 0f), f);   // 岩のでこぼこに埋もれない高さ
    }

    protected override void Animate(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 scale = Vector3.one;
        float yaw = 0f, leanX = 0f;

        if (age < ShotB)
        {
            // 上から着地して、どっしり構える
            float u = age / ShotB;
            float sq = Mathf.Clamp01(1f - Mathf.Abs(u - 0.35f) / 0.2f);
            scale = new Vector3(1f + 0.2f * sq, 1f - 0.22f * sq, 1f + 0.2f * sq);
            yaw = Mathf.Lerp(25f, 0f, Ease(u));
        }
        else if (age < JumpAt)
        {
            // 岩を呼び出す：体をそらして見上げ、力をこめて震える
            float u = Mathf.Clamp01((age - ShotB) / 0.3f);
            leanX = -14f * u;
            scale = Vector3.one * (1f + 0.04f * Mathf.Sin(age * 60f) * u);
        }
        else if (age < ApexAt)
        {
            // 塊より高く跳ぶ：伸び上がって一回転しながら、塊のほう（横向き）へ向き直る
            float u = (age - JumpAt) / (ApexAt - JumpAt);
            leanX = -360f * Ease(u);
            yaw = 90f * Ease(u);
            scale = new Vector3(0.9f, 1.15f, 0.9f);
        }
        else if (age < SwingAt)
        {
            // 空中で、ハンマーを頭の後ろまで振りかぶる（体を反らせて力をためる）
            float u = Mathf.Clamp01((age - ApexAt) / 0.15f);
            yaw = 90f;
            leanX = -10f * Ease(u);
            scale = Vector3.one * (1f + 0.04f * Mathf.Sin(age * 70f) * u);
        }
        else if (age < StompAt)
        {
            // 振り下ろす：体ごと前へ倒れこむ
            float u = (age - SwingAt) / (StompAt - SwingAt);
            yaw = 90f;
            leanX = Mathf.Lerp(-10f, 30f, u * u);
            scale = new Vector3(0.95f, 1.08f, 0.95f);
        }
        else
        {
            // 叩き落としたあと：落ちる塊を追いかけ、着いたら踏ん張る
            float sq = age < ImpactAt ? 0.4f : Mathf.Clamp01(1f - (age - ImpactAt) / 0.3f);
            yaw = 90f;
            scale = new Vector3(1f + 0.22f * sq, 1f - 0.25f * sq, 1f + 0.22f * sq);
            leanX = 30f * Mathf.Clamp01(1f - (age - StompAt) / 0.4f) + 10f * sq;
        }
        m_hero.localPosition = HeroPos(age);
        m_hero.localRotation = BodyRot(yaw, leanX, 0f);
        m_hero.localScale = scale;

        // ハンマー：跳ぶ前は元の持ち方のまま。跳びながら掲げ、空中で頭の後ろまで振りかぶり、一気に振り下ろす
        if (m_heroPivot != null)
        {
            if (age < JumpAt) m_restPose = new Pose(m_heroPivot.localPosition, m_heroPivot.localRotation);
            else
            {
                Pose hammer;
                if (age < ApexAt) hammer = Blend(m_restPose, SwingPose(RaisedAngle), Ease((age - JumpAt) / (ApexAt - JumpAt)));
                else if (age < SwingAt) hammer = SwingPose(Mathf.Lerp(RaisedAngle, BackAngle, Ease(Mathf.Clamp01((age - ApexAt) / 0.15f))));
                else if (age < StompAt) { float u = (age - SwingAt) / (StompAt - SwingAt); hammer = SwingPose(Mathf.Lerp(BackAngle, DownAngle, u * u)); }
                else hammer = SwingPose(DownAngle);
                m_heroPivot.localPosition = hammer.position;
                m_heroPivot.localRotation = hammer.rotation;
            }
        }

        // 岩：地面から飛び出し、光の柱と一緒に昇って、頭上の岩の塊に集まる
        var bp = BoulderPos(age);
        var brot = BoulderRot(age);
        foreach (var r in m_rocks)
        {
            bool on = age >= r.emergeAt;
            if (r.t.gameObject.activeSelf != on) r.t.gameObject.SetActive(on);
            if (!on) continue;
            Vector3 slot = bp + brot * r.home;
            float e = (age - r.emergeAt) / 0.18f;
            Vector3 p;
            if (e < 1f)
                p = r.ground + Vector3.up * Mathf.Lerp(-1.2f, 0.6f, Ease(e));      // 地面を割って飛び出す
            else
            {
                float u = Mathf.Clamp01((age - r.emergeAt - 0.18f) / Mathf.Max(0.1f, r.gatherAt - r.emergeAt - 0.18f));
                var from = r.ground + Vector3.up * 0.6f;
                // 一度まっすぐ昇ってから、塊のところへ吸いこまれる
                p = ToyKit.Bezier(from, from + Vector3.up * 3.5f, slot + (from - slot).normalized * 1.5f + Vector3.down * 1f, slot, u * u * (3f - 2f * u));
            }
            r.t.localPosition = p;
            r.t.localRotation = Quaternion.AngleAxis((age - r.emergeAt) * (age < r.gatherAt ? 220f : 20f), r.spinAxis * Vector3.up) * r.spinAxis;
        }

        // 光の柱：岩が飛び出した場所で一瞬光る（隆起の間はうすく立ち続ける）
        for (int i = 0; i < Pillars; i++)
        {
            float e = m_pillarFlash[i] < 0f ? -1f : age - m_pillarFlash[i];
            float glow = e < 0f ? 0f : Mathf.Clamp01(1f - e / 0.35f);
            float idle = age >= ShotB && age < ShotD ? 0.25f : 0f;
            float a = Mathf.Max(glow, idle);
            var pl = m_pillars[i];
            pl.gameObject.SetActive(a > 0.01f);
            if (a <= 0.01f) continue;
            float h = 7f + 4f * glow;
            pl.position = World(m_pillarAt[i] + Vector3.up * h * 0.5f);
            Vector3 to = m_camera.transform.position - pl.position; to.y = 0f;
            if (to.sqrMagnitude > 1e-4f) pl.rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
            pl.localScale = new Vector3(0.9f + 0.8f * glow, h, 1f);
            pl.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(Gold.r, Gold.g, Gold.b, a);
        }

        // 隆起の間：地面が揺れて小石と金の粒が昇る
        if (dt > 0f && age >= ShotB && age < ShotD)
        {
            m_rumbleAcc += dt * 90f;
            while (m_rumbleAcc >= 1f)
            {
                m_rumbleAcc -= 1f;
                var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
                var at = World(dir * Random.Range(1f, 4.5f));
                if (Random.value < 0.5f)
                    VfxKit.Emit(m_pebbles, at, Vector3.up * Random.Range(2f, 5f), Random.Range(0.05f, 0.12f), Random.Range(0.4f, 0.7f), new Color(0.32f, 0.26f, 0.2f));
                VfxKit.Emit(m_sparks, at, Vector3.up * Random.Range(3f, 7f), Random.Range(0.04f, 0.08f), Random.Range(0.4f, 0.8f), Gold);
            }
        }

        // 落ちる間：岩の塊の下に光、上へ火花の尾
        bool falling = age >= StompAt && age < ImpactAt + 0.25f;
        m_core.gameObject.SetActive(falling);
        if (falling)
        {
            AkadaruHeroCutIn.SetBillboard(m_core, World(bp + Vector3.down * BigR * 0.6f), camRot, 6f * (0.9f + 0.1f * Mathf.Sin(age * 41f)), new Color(Lava.r, Lava.g, Lava.b, 0.75f));
            if (dt > 0f && age < ImpactAt)
                for (int k = 0; k < Mathf.RoundToInt(dt * 200f); k++)
                    VfxKit.Emit(m_sparks, World(bp) + Random.insideUnitSphere * BigR, Vector3.up * Random.Range(8f, 16f) + Random.insideUnitSphere * 2f,
                        Random.Range(0.05f, 0.1f), Random.Range(0.2f, 0.4f), Random.value < 0.6f ? Lava : Gold);
        }

        // 着地（構え）・飛び乗りの地面の輪
        float ringE = (age - 0.18f) / 0.4f;
        bool ringOn = ringE >= 0f && ringE < 1f;
        m_dustRing.gameObject.SetActive(ringOn);
        if (ringOn) FlatRing(m_dustRing, Vector3.zero, Mathf.Lerp(0.5f, 3.5f, Ease(ringE)), Gold, 0.8f * (1f - ringE));

        AnimateGround(age, dt, camRot);
        m_groundMat.color = new Color(0.15f, 0.11f, 0.08f);
        AnimateGiant(age);
    }

    // 地面に寝かせた輪（radius は輪の半径。Ring の画像は外周が板の 0.85 のところ）
    void FlatRing(Transform t, Vector3 local, float radius, Color c, float a)
    {
        t.position = World(local + Vector3.up * 0.05f);
        t.rotation = m_stage.transform.rotation * Quaternion.Euler(90f, 0f, 0f);
        t.localScale = Vector3.one * Mathf.Max(0.01f, radius * 2f / 0.85f);
        t.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(c.r, c.g, c.b, Mathf.Clamp01(a));
    }

    // 地面（隆起のひび・即死の輪・余震の輪・土煙の壁・落石が砕ける）
    void AnimateGround(float age, float dt, Quaternion camRot)
    {
        // 地割れ：隆起で足元に短く走り、叩きつけで即死の範囲まで、余震でもっと遠くへ
        float len = age < ShotB ? 0f
            : age < ImpactAt ? 3.2f * Ease((age - ShotB) / 0.6f)
            : age < AfterAt ? Mathf.Lerp(3.2f, KillRadius, Ease((age - ImpactAt) / 0.15f))
            : Mathf.Lerp(KillRadius, AfterRadius * 0.85f, Ease((age - AfterAt) / 0.4f));
        float hot = age < ImpactAt ? 0.7f : Mathf.Lerp(1.6f, 1f, Mathf.Clamp01((age - ImpactAt) / 0.4f));
        for (int i = 0; i < CrackCount; i++)
        {
            bool on = len > 0.05f;
            m_cracks[i].enabled = m_crackCores[i].enabled = on;
            if (!on) continue;
            for (int k = 0; k < CrackPoints; k++)
            {
                var p = World(m_crackShape[i][k] * len + Vector3.up * 0.03f);
                m_cracks[i].SetPosition(k, p);
                m_crackCores[i].SetPosition(k, p);
            }
            float flick = 0.85f + 0.15f * Mathf.Sin(age * 35f + i);
            m_cracks[i].widthMultiplier = 0.4f * hot * flick;
            m_crackCores[i].widthMultiplier = 0.1f * hot;
            SetColor(m_cracks[i], age < ImpactAt ? Gold : Lava, 0.9f);
            SetColor(m_crackCores[i], Gold, 1f);
        }

        // めりこんだ跡の光
        bool craterOn = age >= ImpactAt;
        m_crater.gameObject.SetActive(craterOn);
        if (craterOn)
        {
            float u = Mathf.Clamp01((age - ImpactAt) / 0.8f);
            m_crater.position = World(new Vector3(0f, 0.04f, 0f));
            m_crater.rotation = m_stage.transform.rotation * Quaternion.Euler(90f, 0f, 0f);
            m_crater.localScale = Vector3.one * Mathf.Lerp(10f, 7f, u);
            m_crater.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(Lava.r, Lava.g, Lava.b, Mathf.Lerp(0.9f, 0.45f, u));
        }

        // 即死の輪：叩きつけで一気に広がり、赤く残ってから消える
        float ke = (age - ImpactAt) / 0.25f;
        bool killOn = ke >= 0f && age < AfterAt + 0.2f;
        m_killRing.gameObject.SetActive(killOn);
        if (killOn) FlatRing(m_killRing, Vector3.zero, KillRadius * Ease(Mathf.Min(1f, ke)), Kill, 1f - Mathf.Clamp01((age - AfterAt) / 0.2f));

        // 余震の輪：遅れて大きく広がる。輪のところに土煙の壁が立つ
        float ae = (age - AfterAt) / 0.5f;
        bool afterOn = ae >= 0f && ae < 1f;
        m_afterRing.gameObject.SetActive(afterOn);
        float afterR = afterOn ? Mathf.Lerp(KillRadius * 0.8f, AfterRadius, Ease(ae)) : 0f;
        if (afterOn)
        {
            FlatRing(m_afterRing, Vector3.zero, afterR, Gold, 0.95f * (1f - ae));
            if (dt > 0f)
            {
                m_dustAcc += dt * 240f;
                while (m_dustAcc >= 1f)
                {
                    m_dustAcc -= 1f;
                    float a = Random.Range(0f, Mathf.PI * 2f);
                    var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                    VfxKit.Emit(m_dust, World(dir * afterR + Vector3.up * 0.2f), dir * Random.Range(2f, 4f) + Vector3.up * Random.Range(1.5f, 3.5f),
                        Random.Range(0.8f, 1.6f), Random.Range(0.5f, 0.8f), new Color(Earth.r, Earth.g, Earth.b, 0.5f));
                }
            }
        }

        // 落石の岩：余震の輪が届いたら砕けて、まわりへ飛び散る
        foreach (var f in m_fallen)
        {
            bool show = age >= ShotD - 0.1f;   // 引きのカットからだけ映す
            if (f.burstAt < 0f && afterOn && afterR >= f.radius) Burst(f, age);
            f.rock.gameObject.SetActive(show && f.burstAt < 0f);
            if (f.burstAt < 0f) continue;
            float e = age - f.burstAt;
            float fl = Mathf.Clamp01(1f - e / 0.25f);
            f.flash.gameObject.SetActive(fl > 0f);
            if (fl > 0f) AkadaruHeroCutIn.SetBillboard(f.flash, World(f.pos + Vector3.up * 0.6f), camRot, 3.2f * (1.2f - fl * 0.4f), new Color(Gold.r, Gold.g, Gold.b, fl));
            for (int k = 0; k < f.pieces.Length; k++)
            {
                var p = f.pieces[k];
                if (!p.gameObject.activeSelf) continue;
                f.vel[k] += Vector3.down * 18f * dt;
                p.localPosition += f.vel[k] * dt;
                p.Rotate(f.vel[k] * 40f * dt, Space.Self);
                if (p.localPosition.y < 0.1f) p.gameObject.SetActive(false);
            }
        }
    }

    void Burst(Fallen f, float age)
    {
        f.burstAt = age;
        m_shake = Mathf.Max(m_shake, 0.4f);
        PlaySe(DaruKingHeroCutIn.Clip(null, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 0.35f, 1.3f + Random.Range(0f, 0.3f));
        var outward = new Vector3(f.pos.x, 0f, f.pos.z).normalized;
        for (int k = 0; k < f.pieces.Length; k++)
        {
            f.pieces[k].gameObject.SetActive(true);
            f.pieces[k].localPosition = f.pos + Vector3.up * Random.Range(0.3f, 0.9f);
            f.vel[k] = (outward + Random.insideUnitSphere * 0.8f).normalized * Random.Range(3f, 7f) + Vector3.up * Random.Range(4f, 9f);
        }
        var at = World(f.pos + Vector3.up * 0.5f);
        for (int i = 0; i < 30; i++)
            VfxKit.Emit(m_sparks, at, Random.insideUnitSphere * Random.Range(3f, 8f) + Vector3.up * 2f, Random.Range(0.05f, 0.1f), Random.Range(0.2f, 0.45f), Random.value < 0.5f ? Lava : Gold);
        Dust(World(f.pos), 14, 3f);
    }

    // 背後の巨大ないわだる（集結のカット）：岩の塊のうしろで腕を広げて見下ろす
    static readonly Pose GiantPose = new Pose(new Vector3(0.12f, 0.95f, 0f), Quaternion.LookRotation(new Vector3(0.04f, 1f, -0.04f), Vector3.back));
    void AnimateGiant(float age)
    {
        if (!m_giant.gameObject.activeSelf) return;
        float u = Ease(Mathf.Clamp01((age - ShotC) / 0.45f));
        m_giant.localPosition = new Vector3(-1.2f, BoulderY - 7f + 2.5f * u, 13f);
        m_giant.localScale = Vector3.one * 8f;
        m_giant.localRotation = BodyRot(15f, -10f, 0f);
        var gp = AkadaruHeroCutIn.FindChild(m_giant, "HammerPivot");
        if (gp != null) { gp.localPosition = GiantPose.position; gp.localRotation = GiantPose.rotation; }
        m_giantMat.color = new Color(1f, 0.7f, 0.25f, 0.4f * u * (0.9f + 0.1f * Mathf.Sin(age * 18f)));
    }

    // ---------------- カメラ ----------------
    protected override void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll)
    {
        roll = 0f;
        if (age < ShotB)
        {
            float u = age / ShotB;
            pos = Vector3.Lerp(new Vector3(-0.9f, 0.18f, -3.2f), new Vector3(-0.6f, 0.2f, -2.7f), Ease(u));
            look = new Vector3(0f, 0.55f, 0f);
            fov = 50f;
            roll = 4f;
        }
        else if (age < ShotC)
        {
            // 低い位置から見上げつつ、ゆっくり回る（飛び出す岩と昇っていく岩が見えるように）
            float u = (age - ShotB) / (ShotC - ShotB);
            float ang = Mathf.Lerp(-35f, 25f, u) * Mathf.Deg2Rad;
            float r = Mathf.Lerp(7.5f, 6.5f, u);
            pos = new Vector3(Mathf.Sin(ang) * r, 0.35f, -Mathf.Cos(ang) * r);
            look = new Vector3(0f, Mathf.Lerp(1.2f, 3.5f, Ease(u)), 0f);
            fov = 60f;
            roll = -5f;
        }
        else if (age < ShotD)
        {
            // 最初は真下から見上げ（岩が集まる）。いわだるが跳んだらカメラも上がり、
            // 塊の上で振りかぶって叩き落とすまでを横から見せる（振り下ろしでぐっと寄る）
            float u = Mathf.Clamp01((age - ShotC) / (JumpAt - ShotC));
            float up = Ease(Mathf.Clamp01((age - (JumpAt - 0.1f)) / (ApexAt + 0.05f - JumpAt)));
            float push = Mathf.Clamp01((age - SwingAt) / (StompAt - SwingAt));
            Vector3 low = Vector3.Lerp(new Vector3(1.6f, 0.3f, -6.5f), new Vector3(1.3f, 0.6f, -6f), u);
            Vector3 high = Vector3.Lerp(new Vector3(1.3f, BoulderY + 3.6f, -14.5f), new Vector3(1.1f, BoulderY + 3.2f, -12.5f), push * push);
            pos = Vector3.Lerp(low, high, up);
            float lookY = Mathf.Lerp(BoulderY + 1.2f, BoulderY + 0.9f, push);   // いわだると岩の塊が、技名より上に両方おさまる高さ
            look = Vector3.Lerp(new Vector3(0f, BoulderY - 0.5f, 0f), new Vector3(0.8f, lookY, 0f), up);
            fov = Mathf.Lerp(64f, 62f, up);
            roll = Mathf.Lerp(6f, -4f, push);
        }
        else
        {
            // 引きの横から：落ちてくる岩の塊と、広がる輪・砕ける落石が全部見えるように
            float u = Mathf.Clamp01((age - ShotD) / (TotalTime - ShotD));
            pos = Vector3.Lerp(new Vector3(3f, 6.5f, -15f), new Vector3(2.5f, 7.5f, -16.5f), Ease(u));
            float y = BoulderPos(age).y;
            // 叩いた直後は、上のいわだるも入るように高めを見る。塊が落ちるにつれて下へ
            look = new Vector3(0f, Mathf.Lerp(0.5f, 5.8f, Mathf.Clamp01((y - 1f) / BoulderY)), 2f);
            fov = 55f;
            roll = -3f;
        }
    }

    protected override void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin)
    {
        var earth = new Color(0.16f, 0.1f, 0.06f);
        if (age < ShotB) { baseCol = earth; raysCol = new Color(0.8f, 0.6f, 0.4f, 0.2f); spin = -20f; }
        else if (age < ShotC)
        {
            // 隆起：金色の光が強まっていく
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            baseCol = Color.Lerp(earth, new Color(0.3f, 0.18f, 0.05f), u);
            raysCol = new Color(Gold.r, Gold.g, Gold.b, 0.15f + 0.35f * u);
            spin = 30f + 60f * u;
        }
        else if (age < ShotD) { baseCol = new Color(0.32f, 0.2f, 0.06f); raysCol = new Color(Gold.r, Gold.g, Gold.b, 0.55f); spin = 20f; }
        else
        {
            float flash = Mathf.Max(Mathf.Clamp01(1f - Mathf.Abs(age - ImpactAt) / 0.15f), 0.6f * Mathf.Clamp01(1f - Mathf.Abs(age - AfterAt) / 0.15f));
            baseCol = Color.Lerp(new Color(0.14f, 0.07f, 0.04f), new Color(0.5f, 0.25f, 0.08f), flash);
            raysCol = new Color(Gold.r, Gold.g, Gold.b, 0.25f + 0.4f * flash);
            spin = 120f;
        }
    }

    protected override float FlashAt(float age)
    {
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Mathf.Max(Spike(age, ShotC, 0.1f), Spike(age, ShotD, 0.08f))));
        flash = Mathf.Max(flash, Mathf.Max(0.6f * Spike(age, ImpactAt, 0.18f), 0.35f * Spike(age, AfterAt, 0.15f)));
        // 最後は白く飛んで試合へ
        // （叩いた瞬間を白で隠さないよう、切る直前だけ短く）
        float outro = Mathf.Clamp01((age - (TotalTime - 0.08f)) / 0.06f);
        return Mathf.Max(flash, outro);
    }

    protected override float SpeedLinesAt(float age) => age < ShotB ? 0.45f : age < ShotC ? 0.35f : 0.7f;
    protected override bool LettersWhiteAt(float age) => age >= ImpactAt && age < ImpactAt + 0.12f;
}
