using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

// 9. いわだるの必殺技「いわだる崩し」の試合中の演出。
//    ゆるべさんの IwadaruSpecial（予告・隕石・着弾。判定はそちら）を読んで、見た目を足すだけ。動き・判定は変えない
//    ・予告（カウントダウン）：予告円のふちで回る警告の輪、地面を走る溶岩のひび、円の中から立ちのぼる火の粉。1秒ごとに脈打つ
//    ・隕石（上昇〜落下）：燃える光、炎の粒、火の粉の尾
//    ・着弾：火柱、炎の衝撃波、火の粉の爆発
public class IwadaruMeteorVfx : MonoBehaviour
{
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly System.Type T = typeof(Yurube.IwadaruSpecial);
    static readonly FieldInfo F_state = T.GetField("m_state", Priv);
    static readonly FieldInfo F_meteor = T.GetField("m_meteor", Priv);
    static readonly FieldInfo F_target = T.GetField("m_targetPosition", Priv);
    static readonly FieldInfo F_groundY = T.GetField("m_groundY", Priv);
    static readonly FieldInfo F_scale = T.GetField("m_meteorScale", Priv);
    static readonly FieldInfo F_countdown = T.GetField("m_countdown", Priv);
    static readonly FieldInfo F_stateTime = T.GetField("m_stateTime", Priv);
    // IwadaruSpecial.State の番号（Idle, Countdown, Rising, CutIn, Falling, Impact）
    const int Idle = 0, Countdown = 1, Rising = 2, CutIn = 3, Falling = 4, Impact = 5;
    const int CrackCount = 8, CrackPoints = 7;

    static readonly Color Fire = new Color(1f, 0.42f, 0.08f);
    static readonly Color Flame = new Color(1f, 0.75f, 0.2f);
    static readonly Color Lava = new Color(1f, 0.25f, 0.05f);

    class Watch
    {
        public Yurube.IwadaruSpecial sp;
        public int lastState;
        public Transform ring, disc, meteorGlow, meteorCore;
        public Material ringMat, discMat, glowMat, coreMat;
        public LineRenderer[] cracks;
        public Vector3[][] crackShape;
        public float emberAcc, flameAcc;
        public Vector3 lastMeteor;
    }

    class Blast
    {
        public Vector3 center;
        public float radius, age;
        public Transform pillar, ring, glow;
        public Material pillarMat, ringMat, glowMat;
    }

    readonly Dictionary<Yurube.IwadaruSpecial, Watch> m_watch = new Dictionary<Yurube.IwadaruSpecial, Watch>();
    readonly List<Yurube.IwadaruSpecial> m_dead = new List<Yurube.IwadaruSpecial>();
    readonly List<Blast> m_blasts = new List<Blast>();
    ParticleSystem m_embers, m_flames;
    Material m_crackMat;
    static Texture2D s_hazard;
    float m_scan;

    static float Dt => Mathf.Min(Time.deltaTime, 0.1f);

    void LateUpdate()
    {
        var s = MatchVfxSettings.Current;
        if (m_embers == null)
        {
            m_embers = VfxKit.CreateSystem("IwaEmbers", transform, true, VfxKit.SoftDot, 1500, 0.3f, -0.15f, false, 0.03f, 3f);
            m_flames = VfxKit.CreateSystem("IwaFlames", transform, true, VfxKit.SoftDot, 1500, 1.8f, -0.3f, false, 0f, 2.4f);
            m_crackMat = VfxKit.AddMat(VfxKit.Beam, 2.6f);
        }

        if ((m_scan -= Time.unscaledDeltaTime) <= 0f)
        {
            m_scan = 0.25f;
            foreach (var sp in FindObjectsByType<Yurube.IwadaruSpecial>())
                if (sp != null && !m_watch.ContainsKey(sp)) m_watch[sp] = new Watch { sp = sp };
        }

        m_dead.Clear();
        foreach (var kv in m_watch)
        {
            if (kv.Key == null) { Drop(kv.Value); m_dead.Add(kv.Key); continue; }
            Step(kv.Value, s);
        }
        foreach (var k in m_dead) m_watch.Remove(k);

        for (int i = m_blasts.Count - 1; i >= 0; i--)
            if (!StepBlast(m_blasts[i])) { DestroyBlast(m_blasts[i]); m_blasts.RemoveAt(i); }
    }

    void Step(Watch w, MatchVfxSettings s)
    {
        int state = System.Convert.ToInt32(F_state.GetValue(w.sp));
        float radius = w.sp.AttackRadius;
        Vector3 center = state == Countdown && w.sp.Caster != null ? w.sp.Caster.transform.position : (Vector3)F_target.GetValue(w.sp);
        float groundY = state == Countdown ? center.y : (float)F_groundY.GetValue(w.sp);
        center.y = groundY;

        // 着弾した瞬間
        if (state == Impact && w.lastState != Impact && s.iwadaruImpactVfx) SpawnBlast(center, radius);
        w.lastState = state;

        // ---- 予告 ----
        bool warn = s.iwadaruWarningVfx && state >= Countdown && state <= Falling;
        if (warn && w.ring == null) BuildWarning(w);
        if (!warn && w.ring != null) DropWarning(w);
        if (warn)
        {
            float dt = Dt;
            float countdown = (float)F_countdown.GetValue(w.sp);
            float t = (float)F_stateTime.GetValue(w.sp);
            float charge = state == Countdown ? Mathf.Clamp01(t / Mathf.Max(0.1f, countdown)) : 1f;
            float beat = state == Countdown ? Mathf.Pow(1f - Mathf.Repeat(t, 1f), 3f) : 0.5f + 0.5f * Mathf.Sin(Time.time * 20f);

            w.ring.position = center + Vector3.up * 0.1f;
            w.ring.rotation = Quaternion.Euler(90f, Time.time * 40f, 0f);
            w.ring.localScale = Vector3.one * radius * 2.15f * (1f + 0.03f * beat);
            w.ringMat.color = new Color(Lava.r, Lava.g, Lava.b, 0.55f + 0.4f * beat);
            w.disc.position = center + Vector3.up * 0.06f;
            w.disc.rotation = Quaternion.Euler(90f, 0f, 0f);
            w.disc.localScale = Vector3.one * radius * 2.4f;
            w.discMat.color = new Color(Fire.r, Fire.g, Fire.b, 0.12f + 0.25f * charge + 0.15f * beat);

            // 溶岩のひび：カウントダウンが進むほど外へ伸びる
            float len = radius * Mathf.Lerp(0.25f, 0.95f, charge);
            for (int i = 0; i < CrackCount; i++)
            {
                var lr = w.cracks[i];
                for (int k = 0; k < CrackPoints; k++) lr.SetPosition(k, center + w.crackShape[i][k] * len + Vector3.up * 0.05f);
                lr.widthMultiplier = (0.18f + 0.12f * beat) * (0.6f + 0.4f * charge);
                var c = Color.Lerp(Lava, Flame, beat * 0.6f);
                c.a = 0.7f + 0.3f * beat;
                lr.startColor = lr.endColor = c;
            }

            // 円の中から火の粉が立ちのぼる
            w.emberAcc += dt * Mathf.Lerp(20f, 90f, charge) * Mathf.Clamp(radius / 5f, 0.6f, 2.5f);
            while (w.emberAcc >= 1f)
            {
                w.emberAcc -= 1f;
                var p = Random.insideUnitCircle * radius;
                VfxKit.Emit(m_embers, center + new Vector3(p.x, 0.1f, p.y), Vector3.up * Random.Range(1.5f, 4f) + new Vector3(p.x, 0f, p.y).normalized * 0.2f,
                    Random.Range(0.05f, 0.11f), Random.Range(0.6f, 1.2f), Random.value < 0.6f ? Fire : Flame);
            }
        }

        // ---- 隕石 ----
        var meteor = F_meteor.GetValue(w.sp) as GameObject;
        bool burning = s.iwadaruMeteorVfx && meteor != null && (state == Rising || state == CutIn || state == Falling);
        if (burning && w.meteorGlow == null)
        {
            w.meteorGlow = Quad("IwaMeteorGlow", VfxKit.SoftDot, 2.4f, out w.glowMat);
            w.meteorCore = Quad("IwaMeteorCore", VfxKit.SoftDot, 3.5f, out w.coreMat);
            w.lastMeteor = meteor.transform.position;
        }
        if (!burning && w.meteorGlow != null) DropMeteor(w);
        if (burning)
        {
            float dt = Dt;
            float scale = (float)F_scale.GetValue(w.sp);
            Vector3 mp = meteor.transform.position;
            Vector3 vel = dt > 0f ? (mp - w.lastMeteor) / dt : Vector3.zero;
            w.lastMeteor = mp;
            var cam = Camera.main;
            float flick = 0.9f + 0.1f * Mathf.Sin(Time.time * 37f);
            w.meteorGlow.position = mp;
            w.meteorCore.position = mp;
            if (cam != null) { w.meteorGlow.rotation = cam.transform.rotation; w.meteorCore.rotation = cam.transform.rotation; }
            w.meteorGlow.localScale = Vector3.one * 7f * scale * flick;
            w.meteorCore.localScale = Vector3.one * 3.2f * scale * flick;
            w.glowMat.color = new Color(Fire.r, Fire.g, Fire.b, 0.75f);
            w.coreMat.color = new Color(Flame.r, Flame.g, Flame.b, state == Falling ? 0.9f : 0.6f);

            // 炎と火の粉：進む向きの反対へ流れる
            Vector3 back = vel.sqrMagnitude > 0.01f ? -vel.normalized : Vector3.up;
            w.flameAcc += dt * (state == Falling ? 160f : 80f);
            while (w.flameAcc >= 1f)
            {
                w.flameAcc -= 1f;
                Vector3 from = mp + Random.insideUnitSphere * 1.3f * scale;
                VfxKit.Emit(m_flames, from, back * Random.Range(4f, 10f) + Random.insideUnitSphere * 1.5f, Random.Range(0.5f, 1.1f) * scale, Random.Range(0.2f, 0.4f),
                    Random.value < 0.6f ? new Color(Fire.r, Fire.g, Fire.b, 0.7f) : new Color(Flame.r, Flame.g, Flame.b, 0.7f));
                if (Random.value < 0.5f)
                    VfxKit.Emit(m_embers, from, back * Random.Range(6f, 14f) + Random.insideUnitSphere * 3f, Random.Range(0.05f, 0.1f), Random.Range(0.4f, 0.8f), Flame);
            }
        }
    }

    void BuildWarning(Watch w)
    {
        w.ring = Quad("IwaWarnRing", Hazard(), 2.2f, out w.ringMat);
        w.disc = Quad("IwaWarnDisc", VfxKit.SoftDot, 1.4f, out w.discMat);
        w.cracks = new LineRenderer[CrackCount];
        w.crackShape = new Vector3[CrackCount][];
        var taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f));
        for (int i = 0; i < CrackCount; i++)
        {
            float ang = (i + Random.Range(-0.3f, 0.3f)) / CrackCount * Mathf.PI * 2f;
            var shape = new Vector3[CrackPoints];
            for (int k = 0; k < CrackPoints; k++)
            {
                float t = (float)k / (CrackPoints - 1);
                float a = ang + (k == 0 ? 0f : Random.Range(-0.3f, 0.3f));
                shape[k] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * t;
            }
            w.crackShape[i] = shape;
            var go = new GameObject("IwaWarnCrack");
            go.transform.SetParent(transform, false);
            go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            var lr = go.AddComponent<LineRenderer>();
            lr.sharedMaterial = m_crackMat;
            lr.useWorldSpace = true;
            lr.positionCount = CrackPoints;
            lr.alignment = LineAlignment.TransformZ;
            lr.widthCurve = taper;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = ShadowCastingMode.Off;
            lr.receiveShadows = false;
            w.cracks[i] = lr;
        }
    }

    void DropWarning(Watch w)
    {
        if (w.ring == null) return;
        Destroy(w.ring.gameObject); Destroy(w.disc.gameObject); Destroy(w.ringMat); Destroy(w.discMat);
        foreach (var lr in w.cracks) if (lr != null) Destroy(lr.gameObject);
        w.ring = w.disc = null;
        w.cracks = null;
    }

    void DropMeteor(Watch w)
    {
        if (w.meteorGlow == null) return;
        Destroy(w.meteorGlow.gameObject); Destroy(w.meteorCore.gameObject); Destroy(w.glowMat); Destroy(w.coreMat);
        w.meteorGlow = w.meteorCore = null;
    }

    void Drop(Watch w) { DropWarning(w); DropMeteor(w); }

    // ---------------- 着弾 ----------------
    void SpawnBlast(Vector3 center, float radius)
    {
        var b = new Blast { center = center, radius = Mathf.Max(1f, radius) };
        b.pillar = Quad("IwaFirePillar", VfxKit.Pillar, 3f, out b.pillarMat);
        b.ring = Quad("IwaFireRing", VfxKit.Ring, 3f, out b.ringMat);
        b.glow = Quad("IwaFireGlow", VfxKit.SoftDot, 2.2f, out b.glowMat);
        int n = Mathf.RoundToInt(Mathf.Clamp(radius * 25f, 80f, 320f));
        for (int i = 0; i < n; i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), Random.Range(0.3f, 1.6f), Random.Range(-1f, 1f));
            VfxKit.Emit(m_embers, center + Vector3.up * 0.3f, dir * Random.Range(4f, 14f), Random.Range(0.06f, 0.14f), Random.Range(0.5f, 1.2f), Random.value < 0.5f ? Fire : Flame);
        }
        for (int i = 0; i < n / 3; i++)
        {
            var p = Random.insideUnitCircle * radius * 0.5f;
            VfxKit.Emit(m_flames, center + new Vector3(p.x, 0.3f, p.y), Vector3.up * Random.Range(3f, 9f), Random.Range(1f, 2.2f), Random.Range(0.3f, 0.6f),
                new Color(Fire.r, Fire.g, Fire.b, 0.7f));
        }
        m_blasts.Add(b);
    }

    bool StepBlast(Blast b)
    {
        b.age += Dt;
        const float life = 1.2f;
        if (b.age >= life) return false;
        var cam = Camera.main;

        float p = Mathf.Clamp01(b.age / 0.7f);
        b.pillar.gameObject.SetActive(p < 1f);
        if (p < 1f)
        {
            float h = Mathf.Lerp(4f, 16f, 1f - (1f - p) * (1f - p));
            b.pillar.position = b.center + Vector3.up * h * 0.5f;
            if (cam != null)
            {
                Vector3 to = cam.transform.position - b.pillar.position; to.y = 0f;
                if (to.sqrMagnitude > 1e-4f) b.pillar.rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
            }
            b.pillar.localScale = new Vector3(Mathf.Lerp(b.radius * 0.9f, b.radius * 0.3f, p), h, 1f);
            b.pillarMat.color = new Color(Fire.r, Fire.g, Fire.b, 0.9f * (1f - p));
        }

        float e = Mathf.Clamp01(b.age / 0.55f);
        b.ring.gameObject.SetActive(e < 1f);
        b.ring.position = b.center + Vector3.up * 0.15f;
        b.ring.rotation = Quaternion.Euler(90f, 0f, 0f);
        b.ring.localScale = Vector3.one * b.radius * 2.6f * Mathf.Max(0.05f, 1f - (1f - e) * (1f - e));
        b.ringMat.color = new Color(Flame.r, Flame.g, Flame.b, 1f - e);

        float g = Mathf.Clamp01(b.age / life);
        b.glow.position = b.center + Vector3.up * 0.1f;
        b.glow.rotation = Quaternion.Euler(90f, 0f, 0f);
        b.glow.localScale = Vector3.one * b.radius * 2.8f;
        b.glowMat.color = new Color(Lava.r, Lava.g, Lava.b, 0.7f * (1f - g));
        return true;
    }

    void DestroyBlast(Blast b)
    {
        Destroy(b.pillar.gameObject); Destroy(b.ring.gameObject); Destroy(b.glow.gameObject);
        Destroy(b.pillarMat); Destroy(b.ringMat); Destroy(b.glowMat);
    }

    Transform Quad(string name, Texture tex, float intensity, out Material mat)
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

    // 警告の輪：太いふちに、とびとびの目盛り
    static Texture2D Hazard()
    {
        if (s_hazard != null) return s_hazard;
        const int n = 256;
        s_hazard = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "IwaHazardRing" };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var v = new Vector2(x + 0.5f - n * 0.5f, y + 0.5f - n * 0.5f) / (n * 0.5f);
                float r = v.magnitude;
                float ang = Mathf.Atan2(v.y, v.x) / (Mathf.PI * 2f) + 0.5f;
                float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.9f) / 0.035f);
                float ticks = Mathf.Repeat(ang * 24f, 1f) < 0.55f ? Mathf.Clamp01(1f - Mathf.Abs(r - 0.82f) / 0.03f) : 0f;
                float inner = Mathf.Clamp01(1f - Mathf.Abs(r - 0.74f) / 0.01f) * 0.6f;
                px[y * n + x] = new Color(1f, 1f, 1f, Mathf.Clamp01(rim + ticks + inner));
            }
        s_hazard.SetPixels(px);
        s_hazard.Apply();
        return s_hazard;
    }

    void OnDestroy()
    {
        foreach (var w in m_watch.Values) Drop(w);
        foreach (var b in m_blasts) DestroyBlast(b);
        if (m_crackMat != null) Destroy(m_crackMat);
    }
}
