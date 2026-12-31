using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

// 10-2. だるまおとしの必殺技「だるま疾走」の試合中の演出。色はプレイヤーの色
//    末原さんの DarumaotoshiSpecial（動き・当たり判定はそちら）を読んで、見た目を重ねるだけ。動き・当たり判定・効果時間は変えない
//    ・必殺技の間（オーラ）：体の形をした光（2重。ゆらゆら揺れる）・下から立ちのぼる炎のような光・体のまわりの稲妻・足元の光の輪
//    ・狙っている間：もとの狙いの線のかわりに、光の道（にじみ＋芯）・道を流れていく矢印・行き先の輪。撃てない向きは赤く点滅
//    ・突進中：体の形の残像・腰の高さの光の帯（もとの跡のかわり）・後ろへ流れる光の筋・足元の火花
//    ・敵に当たったとき：閃光・衝撃波の輪・飛び散る火花
public class DarumaotoshiDashVfx : MonoBehaviour
{
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo F_trail = typeof(Yurube.DarumaotoshiSpecial).GetField("m_trail", Priv);
    static readonly FieldInfo F_aim = typeof(Yurube.DarumaotoshiSpecial).GetField("m_aimLine", Priv);
    const int Chevrons = 7, Bolts = 3, TrailPoints = 16, GhostSnapshots = 6;
    static readonly Color Blocked = new Color(1f, 0.22f, 0.18f);

    // 体の形を描くための、メッシュ1つ分
    struct Part { public Mesh mesh; public Transform t; public Renderer r; }

    class Snapshot { public Matrix4x4[] m; public Mesh[] mesh; public float age; }

    class Runner
    {
        public Yurube.DarumaotoshiSpecial special;
        public Nakahira.DarumaCharacter character;
        public bool built;
        public Color color, core;
        public float age, flameAcc, boltTimer, snapTimer, chevronPhase;
        public Transform ring, ring2, pillar, endRing, startGlow;
        public Material ringMat, ring2Mat, pillarMat, endMat, startMat;
        public bool wasDashing;
        public LineRenderer burnGlow, burnCore;          // 今の突進で地面に焼きつけている光の線
        public readonly List<Vector3> burnPts = new List<Vector3>();
        public LineRenderer[] bolts;
        public LineRenderer aimGlow, aimCore, trailGlow, trailCore;
        public Transform[] chevrons;
        public Material[] chevronMats;
        public readonly List<Part> parts = new List<Part>();
        public readonly List<Snapshot> snaps = new List<Snapshot>();
        public readonly List<Vector3> trail = new List<Vector3>();
        public readonly List<float> trailAge = new List<float>();
        public Vector3[] aimPts = new Vector3[64];
    }

    class Hit
    {
        public Vector3 at;
        public float age;
        public Color color, core;
        public Transform flash, ring;
        public Material flashMat, ringMat;
    }

    readonly Dictionary<Yurube.DarumaotoshiSpecial, Runner> m_runners = new Dictionary<Yurube.DarumaotoshiSpecial, Runner>();
    readonly List<Yurube.DarumaotoshiSpecial> m_dead = new List<Yurube.DarumaotoshiSpecial>();
    readonly List<Hit> m_hits = new List<Hit>();
    // 突進のあとに地面に残る光の線（少しずつ消える）・突進の始まりと終わりの衝撃
    class Burn { public LineRenderer glow, core; public float age; public Color color, coreColor; }
    readonly List<Burn> m_burns = new List<Burn>();
    ParticleSystem m_sparks, m_streaks, m_flames;
    Material m_bodyMat, m_glowMat, m_coreMat;
    MaterialPropertyBlock m_block;
    float m_scan;
    static Texture2D s_chevron;

    static float Dt => Mathf.Min(Time.deltaTime, 0.1f);

    void OnEnable() => Nakahira.DarumaHammer.Hit += OnHammerHit;
    void OnDisable() => Nakahira.DarumaHammer.Hit -= OnHammerHit;

    void LateUpdate()
    {
        var s = MatchVfxSettings.Current;
        EnsureParts();

        if ((m_scan -= Time.unscaledDeltaTime) <= 0f)
        {
            m_scan = 0.25f;
            foreach (var sp in FindObjectsByType<Yurube.DarumaotoshiSpecial>())
                if (sp != null && !m_runners.ContainsKey(sp)) m_runners[sp] = new Runner { special = sp, character = sp.GetComponent<Nakahira.DarumaCharacter>() };
        }

        m_dead.Clear();
        foreach (var kv in m_runners)
        {
            var r = kv.Value;
            if (kv.Key == null || r.character == null) { Drop(r); m_dead.Add(kv.Key); continue; }
            bool on = s.darumaotoshiDashVfx && r.special.IsActive && !r.character.IsEliminated;
            if (on) Step(r, s.darumaotoshiRecolor);
            else Drop(r);
        }
        foreach (var k in m_dead) m_runners.Remove(k);

        for (int i = m_hits.Count - 1; i >= 0; i--)
            if (!StepHit(m_hits[i])) { DestroyHit(m_hits[i]); m_hits.RemoveAt(i); }
        for (int i = m_burns.Count - 1; i >= 0; i--)
        {
            var b = m_burns[i];
            b.age += Dt;
            float k = b.age / 1.3f;
            if (k >= 1f || b.glow == null) { if (b.glow != null) Destroy(b.glow.gameObject); if (b.core != null) Destroy(b.core.gameObject); m_burns.RemoveAt(i); continue; }
            float flick = 0.85f + 0.15f * Mathf.Sin(b.age * 40f);
            b.glow.widthMultiplier = 1.6f * (1f - k * 0.5f) * flick;
            b.core.widthMultiplier = 0.35f * (1f - k * 0.5f);
            SetColor(b.glow, b.color, 0.8f * (1f - k));
            SetColor(b.core, b.coreColor, 1f - k);
        }
    }

    // 突進の始まり・終わりの衝撃（足元の閃光・広がる輪・火花・カメラの揺れ）
    void DashBurst(Runner r, Vector3 feet, float power)
    {
        var h = new Hit { at = feet + Vector3.up * 0.4f, color = r.color, core = r.core };
        h.flash = FlatQuad("DarumaotoshiDashFlash", VfxKit.SoftDot, 3f, out h.flashMat);
        h.ring = FlatQuad("DarumaotoshiDashRing", VfxKit.Ring, 2.8f, out h.ringMat);
        m_hits.Add(h);
        int n = Mathf.RoundToInt(80 * power);
        for (int i = 0; i < n; i++)
        {
            var d = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_sparks, feet + Vector3.up * 0.1f, d * Random.Range(4f, 12f) + Vector3.up * Random.Range(1f, 5f), Random.Range(0.06f, 0.13f), Random.Range(0.2f, 0.45f),
                Random.value < 0.5f ? r.color : r.core);
        }
        Shake(0.3f * power, 0.18f);
    }

    void StartBurn(Runner r)
    {
        EndBurn(r);
        r.burnPts.Clear();
        r.burnGlow = Line("DarumaotoshiBurn", m_glowMat, 2, true);
        r.burnCore = Line("DarumaotoshiBurnCore", m_coreMat, 2, true);
        r.burnGlow.widthMultiplier = 1.6f; r.burnCore.widthMultiplier = 0.35f;
        SetColor(r.burnGlow, r.color, 0.8f);
        SetColor(r.burnCore, r.core, 1f);
    }

    // 焼きつけ終わった線は、少しずつ消える線として残す
    void EndBurn(Runner r)
    {
        if (r.burnGlow == null) return;
        if (r.burnPts.Count >= 2) m_burns.Add(new Burn { glow = r.burnGlow, core = r.burnCore, color = r.color, coreColor = r.core });
        else { Destroy(r.burnGlow.gameObject); Destroy(r.burnCore.gameObject); }
        r.burnGlow = r.burnCore = null;
        r.burnPts.Clear();
    }

    static void Shake(float amount, float time)
    {
        var cam = Camera.main;
        var shaker = cam != null ? cam.GetComponent<Nakagawa.CameraShake>() : null;
        if (shaker != null) shaker.Shake(new Nakagawa.CameraShake.ShakeSettings(amount, time));
    }

    void EnsureParts()
    {
        if (m_sparks != null) return;
        m_sparks = VfxKit.CreateSystem("DarumaotoshiSparks", transform, true, VfxKit.SoftDot, 1500, 0.3f, 0.5f, false, 0.04f, 3f);
        m_streaks = VfxKit.CreateSystem("DarumaotoshiStreaks", transform, true, VfxKit.SoftDot, 800, 1f, 0f, false, 0.06f, 2.4f);
        m_flames = VfxKit.CreateSystem("DarumaotoshiFlames", transform, true, VfxKit.SoftDot, 1500, 0.5f, -0.2f, false, 0.07f, 2.6f);
        m_bodyMat = VfxKit.AddMat(Texture2D.whiteTexture, 1.4f);
        m_glowMat = VfxKit.AddMat(VfxKit.Beam, 2.2f);
        m_coreMat = VfxKit.AddMat(VfxKit.Beam, 3.6f);
        m_block = new MaterialPropertyBlock();
    }

    static Color ColorOf(Nakahira.DarumaCharacter c)
    {
        var p = MatchVfx.PlayerOf(c);
        return p != null ? MatchVfx.ColorOf(p) : new Color(0.97f, 0.82f, 0.24f);
    }

    // ================= 必殺技の間 =================
    void Build(Runner r)
    {
        r.built = true;
        r.color = ColorOf(r.character);
        r.core = Color.Lerp(r.color, Color.white, 0.6f);
        r.age = 0f;
        r.ring = FlatQuad("DarumaotoshiRing", VfxKit.Ring, 2.8f, out r.ringMat);
        r.ring2 = FlatQuad("DarumaotoshiRing2", VfxKit.Ring, 2.4f, out r.ring2Mat);
        r.pillar = FlatQuad("DarumaotoshiPillar", VfxKit.Pillar, 2.4f, out r.pillarMat);
        r.endRing = FlatQuad("DarumaotoshiAimEnd", VfxKit.Ring, 3f, out r.endMat);
        r.startGlow = FlatQuad("DarumaotoshiAimStart", VfxKit.SoftDot, 2.4f, out r.startMat);
        r.bolts = new LineRenderer[Bolts];
        for (int i = 0; i < Bolts; i++) r.bolts[i] = Line("DarumaotoshiBolt", i == 0 ? m_coreMat : m_glowMat, 7, false);
        r.aimGlow = Line("DarumaotoshiAimGlow", m_glowMat, 2, true);
        r.aimCore = Line("DarumaotoshiAimCore", m_coreMat, 2, true);
        r.trailGlow = Line("DarumaotoshiTrailGlow", m_glowMat, TrailPoints, false);
        r.trailCore = Line("DarumaotoshiTrailCore", m_coreMat, TrailPoints, false);
        var taper = new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(1f, 1f));
        r.trailGlow.widthCurve = taper;
        r.trailCore.widthCurve = taper;
        r.chevrons = new Transform[Chevrons];
        r.chevronMats = new Material[Chevrons];
        for (int i = 0; i < Chevrons; i++) r.chevrons[i] = FlatQuad("DarumaotoshiChevron", Chevron(), 2.6f, out r.chevronMats[i]);

        // 体の形（頭・積み木・ハンマー）
        r.parts.Clear();
        foreach (var mf in r.character.GetComponentsInChildren<MeshFilter>(true))
        {
            var rend = mf.GetComponent<Renderer>();
            if (mf.sharedMesh == null || rend == null || rend is ParticleSystemRenderer) continue;
            r.parts.Add(new Part { mesh = mf.sharedMesh, t = mf.transform, r = rend });
        }
        // ネット対戦用(suehara): 参加側の積み木は体の子になっていないので、積んでいる積み木を別に足す（ローカル・ホストでは通らない）
        if (Yurube.SpecialNet.IsClient)
            foreach (var b in Yurube.SpecialNet.StackBlocks(r.character))
                foreach (var mf in b.GetComponentsInChildren<MeshFilter>(true))
                {
                    var rend = mf.GetComponent<Renderer>();
                    if (mf.sharedMesh != null && rend != null) r.parts.Add(new Part { mesh = mf.sharedMesh, t = mf.transform, r = rend });
                }
    }

    void Step(Runner r, bool replace)
    {
        if (!r.built) Build(r);
        float dt = Dt;
        r.age += dt;
        var ch = r.character;
        Vector3 feet = ch.transform.position;
        float height = ch.Stack != null ? Mathf.Max(1f, ch.Stack.Height + 0.5f) : 1.2f;
        Vector3 center = feet + Vector3.up * height * 0.5f;
        Vector3 fwd = ch.transform.forward; fwd.y = 0f;
        if (fwd.sqrMagnitude < 1e-4f) fwd = Vector3.forward;
        fwd.Normalize();
        bool aiming = r.special.IsAiming, dashing = r.special.IsDashing;
        float appear = Mathf.Clamp01(r.age / 0.2f);

        // もとの跡・狙いの線は隠して、こちらで描く
        var theirTrail = F_trail != null ? F_trail.GetValue(r.special) as TrailRenderer : null;
        var theirAim = F_aim != null ? F_aim.GetValue(r.special) as LineRenderer : null;
        if (replace && theirTrail != null) theirTrail.enabled = false;

        // ---- オーラ：体の形の光（内側・外側の2重、ゆらゆら） ----
        float wob = 1f + 0.04f * Mathf.Sin(r.age * 29f) + 0.03f * Mathf.Sin(r.age * 47f);
        DrawBody(r, center, 1.15f * wob, new Color(r.color.r, r.color.g, r.color.b, 0.55f * appear));
        DrawBody(r, center, 1.45f * wob, new Color(r.color.r, r.color.g, r.color.b, 0.3f * appear * (0.8f + 0.2f * Mathf.Sin(r.age * 61f))));
        DrawBody(r, center, 1.9f * wob, new Color(r.color.r, r.color.g, r.color.b, 0.15f * appear * (0.7f + 0.3f * Mathf.Sin(r.age * 37f))));

        // 体を包む光の柱（下から上へ、ゆらゆら）
        var cam = Camera.main;
        float ph = height * 4.5f;
        r.pillar.position = feet + Vector3.up * ph * 0.45f;
        if (cam != null)
        {
            Vector3 to = cam.transform.position - r.pillar.position; to.y = 0f;
            if (to.sqrMagnitude > 1e-4f) r.pillar.rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
        }
        r.pillar.localScale = new Vector3(3.2f * (0.9f + 0.1f * Mathf.Sin(r.age * 33f)), ph, 1f) * appear;
        r.pillarMat.color = new Color(r.color.r, r.color.g, r.color.b, (dashing ? 0.55f : 0.85f) * (0.85f + 0.15f * Mathf.Sin(r.age * 47f)));

        // 足元の光の輪
        float pulse = 1f + 0.08f * Mathf.Sin(r.age * (aiming ? 22f : 12f));
        r.ring.position = feet + Vector3.up * 0.06f;
        r.ring.rotation = Quaternion.Euler(90f, r.age * (dashing ? 600f : 200f), 0f);
        r.ring.localScale = Vector3.one * (aiming ? 5f : 4f) * pulse * appear;
        r.ringMat.color = new Color(r.color.r, r.color.g, r.color.b, 0.9f);
        r.ring2.position = feet + Vector3.up * 0.07f;
        r.ring2.rotation = Quaternion.Euler(90f, -r.age * (dashing ? 800f : 320f), 0f);
        r.ring2.localScale = Vector3.one * (aiming ? 3.2f : 2.6f) * (2f - pulse) * appear;
        r.ring2Mat.color = new Color(r.core.r, r.core.g, r.core.b, 0.85f);

        // 体のまわりの稲妻
        r.boltTimer -= dt;
        bool reshape = r.boltTimer <= 0f;
        if (reshape) r.boltTimer = 0.05f;
        for (int i = 0; i < Bolts; i++)
        {
            var lr = r.bolts[i];
            if (reshape)
            {
                lr.enabled = Random.value < 0.75f;
                float a0 = Random.Range(0f, Mathf.PI * 2f);
                float h0 = Random.Range(0.1f, height * 0.9f);
                for (int k = 0; k < lr.positionCount; k++)
                {
                    float t = (float)k / (lr.positionCount - 1);
                    float ang = a0 + t * Random.Range(0.6f, 1.2f);
                    float rad = Random.Range(0.45f, 0.8f);
                    lr.SetPosition(k, feet + new Vector3(Mathf.Cos(ang) * rad, h0 + t * Random.Range(-0.4f, 0.7f), Mathf.Sin(ang) * rad));
                }
            }
            lr.widthMultiplier = (i == 0 ? 0.06f : 0.04f) * Random.Range(0.8f, 1.3f);
            SetColor(lr, i == 0 ? r.core : r.color, 1f);
        }

        // ---- 狙っている間：光の道・流れる矢印・行き先の輪 ----
        bool aimShown = false;
        if (aiming && replace && theirAim != null && theirAim.positionCount >= 2)
        {
            var sc = theirAim.startColor;
            bool blocked = sc.r > 0.9f && sc.g < 0.4f && sc.b < 0.4f;
            int n = theirAim.positionCount;
            if (r.aimPts.Length < n) r.aimPts = new Vector3[Mathf.NextPowerOfTwo(n)];
            theirAim.GetPositions(r.aimPts);
            theirAim.enabled = false;
            DrawAim(r, n, blocked, dt);
            aimShown = true;
        }
        if (!aimShown) HideAim(r);

        // ---- 突進の始まり・終わり：衝撃の輪・火花・カメラの揺れ。突進中は地面に光の線を焼きつける ----
        if (dashing && !r.wasDashing) { DashBurst(r, feet, 1f); StartBurn(r); }
        if (!dashing && r.wasDashing) { DashBurst(r, feet, 0.7f); EndBurn(r); }
        r.wasDashing = dashing;
        if (dashing && r.burnGlow != null)
        {
            var gp = new Vector3(feet.x, feet.y + 0.05f, feet.z);
            if (r.burnPts.Count == 0 || (r.burnPts[r.burnPts.Count - 1] - gp).sqrMagnitude > 0.09f) r.burnPts.Add(gp);
            if (r.burnPts.Count >= 2)
            {
                r.burnGlow.positionCount = r.burnCore.positionCount = r.burnPts.Count;
                for (int i = 0; i < r.burnPts.Count; i++) { r.burnGlow.SetPosition(i, r.burnPts[i]); r.burnCore.SetPosition(i, r.burnPts[i]); }
                r.burnGlow.enabled = r.burnCore.enabled = true;
            }
        }

        // ---- 突進中：光の帯・体の形の残像 ----
        UpdateTrail(r, center + Vector3.up * -height * 0.1f, dashing, dt);
        UpdateSnapshots(r, center, dashing, dt);

        if (dt <= 0f) return;
        // 下から立ちのぼる炎のような光（走っている間は後ろへなびく）
        r.flameAcc += dt * (dashing ? 300f : 220f);
        Vector3 back = dashing ? -fwd * 7f : Vector3.zero;
        while (r.flameAcc >= 1f)
        {
            r.flameAcc -= 1f;
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_flames, feet + dir * Random.Range(0.3f, 0.9f) + Vector3.up * Random.Range(0f, height * 0.8f),
                Vector3.up * Random.Range(5f, 11f) + back + dir * 0.8f, Random.Range(0.16f, 0.32f), Random.Range(0.22f, 0.45f),
                Random.value < 0.6f ? r.color : r.core);
            if (dashing && Random.value < 0.6f)
            {
                Vector3 side = Vector3.Cross(Vector3.up, fwd) * Random.Range(-0.8f, 0.8f);
                VfxKit.Emit(m_streaks, feet + side * 1.4f + Vector3.up * Random.Range(0.1f, height * 1.3f), -fwd * Random.Range(22f, 38f), Random.Range(0.07f, 0.14f), Random.Range(0.12f, 0.22f),
                    Random.value < 0.5f ? r.color : r.core);
                VfxKit.Emit(m_sparks, feet + side * 0.5f + Vector3.up * 0.05f, -fwd * Random.Range(2f, 5f) + Vector3.up * Random.Range(1f, 3f) + Random.insideUnitSphere,
                    Random.Range(0.04f, 0.08f), Random.Range(0.15f, 0.35f), Random.value < 0.5f ? r.color : r.core);
            }
        }
        // 狙っている間：まわりから力の粒が集まる
        if (aiming && Random.value < dt * 50f)
        {
            Vector3 from = center + Random.onUnitSphere * Random.Range(1.2f, 2f);
            float life = Random.Range(0.2f, 0.35f);
            VfxKit.Emit(m_sparks, from, (center - from) / life, Random.Range(0.04f, 0.08f), life, Random.value < 0.6f ? r.color : r.core);
        }
    }

    // 体の形を、center を中心に scale 倍して、光として描く
    void DrawBody(Runner r, Vector3 center, float scale, Color color)
    {
        m_block.SetColor("_Color", color);
        var s = Matrix4x4.TRS(center, Quaternion.identity, Vector3.one * scale) * Matrix4x4.Translate(-center);
        foreach (var p in r.parts)
        {
            if (p.t == null || p.r == null || !p.t.gameObject.activeInHierarchy) continue;
            for (int sub = 0; sub < p.mesh.subMeshCount; sub++)
                Graphics.DrawMesh(p.mesh, s * p.t.localToWorldMatrix, m_bodyMat, 0, null, sub, m_block, ShadowCastingMode.Off, false);
        }
    }

    // 狙いの光の道（にじみ・芯）・道を流れる矢印・行き先の輪・足元の光
    void DrawAim(Runner r, int n, bool blocked, float dt)
    {
        Color c = blocked ? Blocked : r.color;
        Color core = blocked ? Color.Lerp(Blocked, Color.white, 0.4f) : r.core;
        float blink = blocked ? 0.45f + 0.35f * Mathf.Sin(r.age * 20f) : 1f;

        r.aimGlow.positionCount = n;
        r.aimCore.positionCount = n;
        float length = 0f;
        for (int i = 0; i < n; i++)
        {
            var p = r.aimPts[i] + Vector3.up * 0.04f;
            r.aimGlow.SetPosition(i, p);
            r.aimCore.SetPosition(i, p);
            if (i > 0) length += Vector3.Distance(r.aimPts[i - 1], r.aimPts[i]);
        }
        r.aimGlow.enabled = r.aimCore.enabled = true;
        r.aimGlow.widthMultiplier = 1.3f * (0.9f + 0.1f * Mathf.Sin(r.age * 30f));
        r.aimCore.widthMultiplier = 0.26f;
        r.aimGlow.startColor = new Color(c.r, c.g, c.b, 0.75f * blink);
        r.aimGlow.endColor = new Color(c.r, c.g, c.b, 0.2f * blink);
        r.aimCore.startColor = new Color(core.r, core.g, core.b, 1f * blink);
        r.aimCore.endColor = new Color(core.r, core.g, core.b, 0.35f * blink);

        // 矢印：道に沿って行き先へ流れていく（撃てない向きでは止まる）
        if (!blocked) r.chevronPhase = Mathf.Repeat(r.chevronPhase + dt * 1.6f, 1f);
        for (int i = 0; i < Chevrons; i++)
        {
            var q = r.chevrons[i];
            float f = Mathf.Repeat(r.chevronPhase + (float)i / Chevrons, 1f);
            bool on = length > 0.5f;
            q.gameObject.SetActive(on);
            if (!on) continue;
            PointOnPath(r.aimPts, n, f * length, out var pos, out var dir);
            q.position = pos + Vector3.up * 0.06f;
            q.rotation = Quaternion.Euler(90f, Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, 0f);
            q.localScale = Vector3.one * 1.4f;
            float fade = Mathf.Sin(f * Mathf.PI);
            r.chevronMats[i].color = new Color(core.r, core.g, core.b, 0.95f * fade * blink);
        }

        // 行き先の輪（脈打つ）と、足元の光
        var end = r.aimPts[n - 1];
        r.endRing.gameObject.SetActive(true);
        r.endRing.position = end + Vector3.up * 0.07f;
        r.endRing.rotation = Quaternion.Euler(90f, -r.age * 240f, 0f);
        r.endRing.localScale = Vector3.one * (2.4f + 0.4f * Mathf.Sin(r.age * 14f));
        r.endMat.color = new Color(c.r, c.g, c.b, 0.9f * blink);
        r.startGlow.gameObject.SetActive(true);
        r.startGlow.position = r.aimPts[0] + Vector3.up * 0.05f;
        r.startGlow.rotation = Quaternion.Euler(90f, 0f, 0f);
        r.startGlow.localScale = Vector3.one * 2.4f;
        r.startMat.color = new Color(c.r, c.g, c.b, 0.4f * blink);
    }

    void HideAim(Runner r)
    {
        if (r.aimGlow == null) return;
        r.aimGlow.enabled = r.aimCore.enabled = false;
        foreach (var q in r.chevrons) q.gameObject.SetActive(false);
        r.endRing.gameObject.SetActive(false);
        r.startGlow.gameObject.SetActive(false);
    }

    // 道の上の、はじめから dist の所（と、その向き）
    static void PointOnPath(Vector3[] pts, int n, float dist, out Vector3 pos, out Vector3 dir)
    {
        for (int i = 1; i < n; i++)
        {
            float seg = Vector3.Distance(pts[i - 1], pts[i]);
            if (dist <= seg || i == n - 1)
            {
                float t = seg > 1e-4f ? Mathf.Clamp01(dist / seg) : 0f;
                pos = Vector3.Lerp(pts[i - 1], pts[i], t);
                dir = pts[i] - pts[i - 1]; dir.y = 0f;
                if (dir.sqrMagnitude < 1e-6f) dir = Vector3.forward;
                dir.Normalize();
                return;
            }
            dist -= seg;
        }
        pos = pts[0]; dir = Vector3.forward;
    }

    // 突進中の光の帯（直前 0.2 秒の通り道。止まると縮んで消える）
    void UpdateTrail(Runner r, Vector3 at, bool dashing, float dt)
    {
        for (int i = 0; i < r.trailAge.Count; i++) r.trailAge[i] += dt;
        if (dashing) { r.trail.Add(at); r.trailAge.Add(0f); }
        while (r.trailAge.Count > 0 && (r.trailAge[0] > 0.2f || r.trail.Count > 40)) { r.trail.RemoveAt(0); r.trailAge.RemoveAt(0); }
        bool on = r.trail.Count >= 2;
        r.trailGlow.enabled = r.trailCore.enabled = on;
        if (!on) return;
        for (int i = 0; i < TrailPoints; i++)
        {
            float f = (float)i / (TrailPoints - 1) * (r.trail.Count - 1);
            int a = Mathf.FloorToInt(f), b = Mathf.Min(a + 1, r.trail.Count - 1);
            var p = Vector3.Lerp(r.trail[a], r.trail[b], f - a);
            r.trailGlow.SetPosition(i, p);
            r.trailCore.SetPosition(i, p);
        }
        r.trailGlow.widthMultiplier = 2.6f;
        r.trailCore.widthMultiplier = 0.6f;
        var c = r.color; c.a = 0f; var c2 = r.color; c2.a = 0.8f;
        r.trailGlow.startColor = c; r.trailGlow.endColor = c2;
        var w = r.core; w.a = 0f; var w2 = r.core; w2.a = 1f;
        r.trailCore.startColor = w; r.trailCore.endColor = w2;
    }

    // 体の形の残像：突進中に少しずつ形を写し取り、すぐ薄くして消す
    void UpdateSnapshots(Runner r, Vector3 center, bool dashing, float dt)
    {
        r.snapTimer -= dt;
        if (dashing && r.snapTimer <= 0f && r.parts.Count > 0)
        {
            r.snapTimer = 0.035f;
            var snap = new Snapshot { m = new Matrix4x4[r.parts.Count], mesh = new Mesh[r.parts.Count] };
            for (int i = 0; i < r.parts.Count; i++)
            {
                var p = r.parts[i];
                bool ok = p.t != null && p.t.gameObject.activeInHierarchy;
                snap.mesh[i] = ok ? p.mesh : null;
                snap.m[i] = ok ? p.t.localToWorldMatrix : Matrix4x4.identity;
            }
            r.snaps.Add(snap);
            if (r.snaps.Count > GhostSnapshots) r.snaps.RemoveAt(0);
        }
        for (int s = r.snaps.Count - 1; s >= 0; s--)
        {
            var snap = r.snaps[s];
            snap.age += dt;
            float t = snap.age / 0.22f;
            if (t >= 1f) { r.snaps.RemoveAt(s); continue; }
            m_block.SetColor("_Color", new Color(r.color.r, r.color.g, r.color.b, 0.45f * (1f - t)));
            for (int i = 0; i < snap.mesh.Length; i++)
            {
                if (snap.mesh[i] == null) continue;
                for (int sub = 0; sub < snap.mesh[i].subMeshCount; sub++)
                    Graphics.DrawMesh(snap.mesh[i], snap.m[i], m_bodyMat, 0, null, sub, m_block, ShadowCastingMode.Off, false);
            }
        }
    }

    void Drop(Runner r)
    {
        if (!r.built) return;
        r.built = false;
        Destroy(r.ring.gameObject); Destroy(r.ringMat);
        Destroy(r.ring2.gameObject); Destroy(r.ring2Mat);
        Destroy(r.pillar.gameObject); Destroy(r.pillarMat);
        EndBurn(r);
        r.wasDashing = false;
        Destroy(r.endRing.gameObject); Destroy(r.endMat);
        Destroy(r.startGlow.gameObject); Destroy(r.startMat);
        foreach (var lr in r.bolts) if (lr != null) Destroy(lr.gameObject);
        foreach (var lr in new[] { r.aimGlow, r.aimCore, r.trailGlow, r.trailCore }) if (lr != null) Destroy(lr.gameObject);
        for (int i = 0; i < r.chevrons.Length; i++) { Destroy(r.chevrons[i].gameObject); Destroy(r.chevronMats[i]); }
        r.parts.Clear();
        r.snaps.Clear();
        r.trail.Clear();
        r.trailAge.Clear();
        // もとの跡は、次に使うときのために戻しておく（必殺技の外では出ない）
        if (r.special != null && F_trail != null && F_trail.GetValue(r.special) is TrailRenderer tr && tr != null) tr.enabled = true;
    }

    // ================= 当たったとき =================
    void OnHammerHit(Nakahira.HammerHitInfo info)
    {
        if (!MatchVfxSettings.Current.darumaotoshiDashVfx) return;
        foreach (var kv in m_runners)
        {
            var r = kv.Value;
            if (r.character == null || !ReferenceEquals(info.Owner, r.character)) continue;
            // ネット対戦用(suehara): 参加側では、命中の知らせが突進の始まりの知らせと前後することがあるので、必殺技の間なら出す
            if (!r.special.IsDashing && !(Yurube.SpecialNet.IsClient && r.special.IsActive)) continue;
            var h = new Hit { at = info.Point, color = ColorOf(r.character) };
            h.core = Color.Lerp(h.color, Color.white, 0.6f);
            h.flash = FlatQuad("DarumaotoshiHitFlash", VfxKit.SoftDot, 3f, out h.flashMat);
            h.ring = FlatQuad("DarumaotoshiHitRing", VfxKit.Ring, 2.8f, out h.ringMat);
            m_hits.Add(h);
            EnsureParts();
            for (int i = 0; i < 140; i++)
                VfxKit.Emit(m_sparks, h.at, Random.onUnitSphere * Random.Range(4f, 14f) + Vector3.up * 2f, Random.Range(0.07f, 0.16f), Random.Range(0.25f, 0.55f),
                    Random.value < 0.5f ? h.color : h.core);
            Shake(0.5f, 0.25f);
            return;
        }
    }

    bool StepHit(Hit h)
    {
        h.age += Dt;
        float t = h.age / 0.45f;
        if (t >= 1f) return false;
        var cam = Camera.main;
        float f = Mathf.Clamp01(1f - h.age / 0.2f);
        h.flash.position = h.at + Vector3.up * 0.2f;
        if (cam != null) h.flash.rotation = cam.transform.rotation;
        h.flash.localScale = Vector3.one * Mathf.Lerp(2f, 5.5f, 1f - f);
        h.flashMat.color = new Color(h.core.r, h.core.g, h.core.b, 0.95f * f);
        float ease = 1f - (1f - t) * (1f - t);
        h.ring.position = new Vector3(h.at.x, h.at.y - 0.15f, h.at.z);
        h.ring.rotation = Quaternion.Euler(90f, 0f, 0f);
        h.ring.localScale = Vector3.one * Mathf.Lerp(0.5f, 8f, ease);
        h.ringMat.color = new Color(h.color.r, h.color.g, h.color.b, 0.95f * (1f - t));
        return true;
    }

    void DestroyHit(Hit h)
    {
        Destroy(h.flash.gameObject); Destroy(h.flashMat);
        Destroy(h.ring.gameObject); Destroy(h.ringMat);
    }

    // ================= 部品 =================
    static void SetColor(LineRenderer lr, Color c, float a) { c.a = Mathf.Clamp01(a); lr.startColor = c; lr.endColor = c; }

    LineRenderer Line(string name, Material mat, int points, bool flat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.positionCount = points;
        lr.numCapVertices = 3;
        lr.textureMode = LineTextureMode.Stretch;
        if (flat)
        {
            // 地面に寝かせる（上から見ても太さが変わらない）
            lr.alignment = LineAlignment.TransformZ;
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        }
        else lr.alignment = LineAlignment.View;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    // 光る板（板ごとに別のマテリアル）
    Transform FlatQuad(string name, Texture tex, float intensity, out Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        mat = VfxKit.AddMat(tex, intensity);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    // 矢印「＾」の画像（上向き。ふちをぼかす）
    static Texture2D Chevron()
    {
        if (s_chevron != null) return s_chevron;
        const int n = 64;
        s_chevron = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "DarumaotoshiChevron" };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                // 「＾」の2本の線：頂点 (0, 0.55) から左右下へ
                float d = Mathf.Abs(v - (0.55f - Mathf.Abs(u) * 1.1f));
                float a = Mathf.Clamp01(1f - d / 0.22f) * Mathf.Clamp01((0.95f - Mathf.Abs(u)) / 0.15f);
                px[y * n + x] = new Color(1f, 1f, 1f, a * a);
            }
        s_chevron.SetPixels(px);
        s_chevron.Apply();
        return s_chevron;
    }

    void OnDestroy()
    {
        foreach (var r in m_runners.Values) Drop(r);
        foreach (var h in m_hits) DestroyHit(h);
        foreach (var m in new[] { m_bodyMat, m_glowMat, m_coreMat }) if (m != null) Destroy(m);
    }
}
