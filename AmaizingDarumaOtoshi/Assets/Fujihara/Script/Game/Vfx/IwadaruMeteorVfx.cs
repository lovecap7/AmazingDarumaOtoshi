using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

// 9. いわだるの必殺技「巨岩墜落」の試合中の演出。
//    ゆるべさん・末原さんの IwadaruSpecial（跳ぶ・着地・追撃。判定はそちら）と IwaRockfall（パッシブの落石）を読んで、見た目を足すだけ。
//    動き・判定は変えない
//    ・予告（跳んでから余震まで）：内側（即死の範囲）に回る警告の輪と脈打つ光、外側（余震の範囲）にもう1本の輪
//    ・岩（跳ぶ〜落ちる）：燃える光と、火の粉の尾
//    ・着地：即死の範囲が赤く光り、土と火の柱、火の粉が飛び散る。跡は砕けた床と溶岩の割れ目（IwadaruCraterVfx）
//    ・余震（少し遅れて）：大きな輪が広がり、そのふちに土煙の壁が立ち、光る地割れが遠くまで走る
//    ・落石の岩が砕けたとき：閃光と、火花・土煙
public class IwadaruMeteorVfx : MonoBehaviour
{
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly System.Type T = typeof(Yurube.IwadaruSpecial);
    static readonly FieldInfo F_state = T.GetField("m_state", Priv);
    static readonly FieldInfo F_meteor = T.GetField("m_meteor", Priv);
    static readonly FieldInfo F_target = T.GetField("m_targetPosition", Priv);
    static readonly FieldInfo F_groundY = T.GetField("m_groundY", Priv);
    static readonly FieldInfo F_scale = T.GetField("m_meteorScale", Priv);
    static readonly FieldInfo F_rockSink = typeof(Yurube.IwaRockfall).GetField("m_sinkAge", Priv);
    // IwadaruSpecial.State の番号（Idle, Countdown, Rising, CutIn, Falling, Impact）
    const int Idle = 0, Countdown = 1, Rising = 2, CutIn = 3, Falling = 4, Impact = 5;
    const int CrackCount = 10, CrackPoints = 8;

    static readonly Color Fire = new Color(1f, 0.42f, 0.08f);
    static readonly Color Flame = new Color(1f, 0.75f, 0.2f);
    static readonly Color Lava = new Color(1f, 0.22f, 0.06f);
    static readonly Color Earth = new Color(0.55f, 0.47f, 0.38f);

    class Watch
    {
        public Yurube.IwadaruSpecial sp;
        public int lastState;
        public bool lastPending;
        public Vector3 center;
        public Transform killRing, killDisc, outerRing, meteorGlow, meteorCore;
        public Material killRingMat, killDiscMat, outerRingMat, glowMat, coreMat;
        public float emberAcc, flameAcc;
        public Vector3 lastMeteor;
    }

    // 着地・余震の1回分
    class Blast
    {
        public bool after;            // false = 着地、true = 余震
        public Vector3 center;
        public float radius, age, dustAcc;
        public Transform pillar, ring, glow;
        public Material pillarMat, ringMat, glowMat;
        public LineRenderer[] cracks;
        public Vector3[][] shape;
    }

    // 落石の岩（砕けたかどうかを見分けるため、最後に見た様子を覚えておく）
    class RockSeen
    {
        public Vector3 pos;
        public bool sinking;
    }

    readonly Dictionary<Yurube.IwadaruSpecial, Watch> m_watch = new Dictionary<Yurube.IwadaruSpecial, Watch>();
    readonly List<Yurube.IwadaruSpecial> m_dead = new List<Yurube.IwadaruSpecial>();
    readonly List<Blast> m_blasts = new List<Blast>();
    readonly Dictionary<Yurube.IwaRockfall, RockSeen> m_rocks = new Dictionary<Yurube.IwaRockfall, RockSeen>();
    readonly List<Yurube.IwaRockfall> m_rockGone = new List<Yurube.IwaRockfall>();
    readonly List<Transform> m_flashes = new List<Transform>();
    readonly List<Material> m_flashMats = new List<Material>();
    readonly List<float> m_flashAge = new List<float>();
    ParticleSystem m_embers, m_flames, m_dust;
    Material m_crackMat;
    static Texture2D s_hazard, s_dashed;
    float m_scan;

    static float Dt => Mathf.Min(Time.deltaTime, 0.1f);

    void LateUpdate()
    {
        var s = MatchVfxSettings.Current;
        if (m_embers == null)
        {
            m_embers = VfxKit.CreateSystem("IwaEmbers", transform, true, VfxKit.SoftDot, 1500, 0.3f, -0.15f, false, 0.03f, 3f);
            m_flames = VfxKit.CreateSystem("IwaFlames", transform, true, VfxKit.SoftDot, 1500, 1.8f, -0.3f, false, 0f, 2.4f);
            m_dust = VfxKit.CreateSystem("IwaDustWall", transform, false, VfxKit.SoftDot, 1500, 2.6f, -0.03f, false);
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

        if (s.iwadaruImpactVfx) WatchRocks();
        StepFlashes();
    }

    void Step(Watch w, MatchVfxSettings s)
    {
        int state = System.Convert.ToInt32(F_state.GetValue(w.sp));
        bool pending = w.sp.AftershockPending;
        if (state == Countdown && w.sp.Caster != null) w.center = w.sp.Caster.transform.position;
        else if (state != Idle)
        {
            w.center = (Vector3)F_target.GetValue(w.sp);
            w.center.y = (float)F_groundY.GetValue(w.sp);
        }

        // 着地した瞬間・余震が出た瞬間
        if (s.iwadaruImpactVfx)
        {
            if (state == Impact && w.lastState != Impact) SpawnBlast(w.center, w.sp.AttackRadius, false);
            if (w.lastState == Impact && w.lastPending && !pending) SpawnBlast(w.center, w.sp.AftershockRadius, true);
        }
        // 着地の跡：元の跡を片付けて、新しい跡を出す
        if (s.iwadaruCraterVfx && state == Impact && w.lastState != Impact)
        {
            IwadaruCraterVfx.HideOriginal(w.center);
            IwadaruCraterVfx.Spawn(transform, w.center, w.sp.AttackRadius * s.iwadaruCraterSize, s.iwadaruCraterSeconds, m_embers, m_dust);
        }
        w.lastState = state;
        w.lastPending = pending;

        // ---- 予告：跳んでから余震が出るまで ----
        bool warn = s.iwadaruWarningVfx && (state >= Countdown && state <= Falling || (state == Impact && pending));
        if (warn && w.killRing == null) BuildWarning(w);
        if (!warn && w.killRing != null) DropWarning(w);
        if (warn)
        {
            float beat = 0.5f + 0.5f * Mathf.Sin(Time.time * (state == Impact ? 30f : 16f));
            float kill = w.sp.AttackRadius, after = w.sp.AftershockRadius;
            bool killLive = state != Impact;   // 着地したら即死の輪は役目を終える
            w.killRing.gameObject.SetActive(killLive);
            w.killDisc.gameObject.SetActive(killLive);
            if (killLive)
            {
                Flat(w.killRing, w.center + Vector3.up * 0.1f, kill, Time.time * 50f);
                w.killRingMat.color = new Color(Lava.r, Lava.g, Lava.b, 0.6f + 0.4f * beat);
                Flat(w.killDisc, w.center + Vector3.up * 0.06f, kill * 1.15f, 0f);
                w.killDiscMat.color = new Color(Fire.r, Fire.g, Fire.b, 0.08f + 0.12f * beat);
            }
            // 外側の輪：余震の範囲。着地してからは、余震が来るまで強く点滅する
            Flat(w.outerRing, w.center + Vector3.up * 0.08f, after, -Time.time * 25f);
            float oa = state == Impact ? 0.5f + 0.5f * beat : 0.35f + 0.15f * beat;
            w.outerRingMat.color = new Color(Flame.r, Flame.g, Flame.b, oa);

            // 即死の範囲の中から火の粉が立ちのぼる
            w.emberAcc += Dt * 70f;
            while (w.emberAcc >= 1f)
            {
                w.emberAcc -= 1f;
                var p = Random.insideUnitCircle * kill;
                VfxKit.Emit(m_embers, w.center + new Vector3(p.x, 0.1f, p.y), Vector3.up * Random.Range(1.5f, 4f), Random.Range(0.05f, 0.11f), Random.Range(0.5f, 1f),
                    Random.value < 0.6f ? Fire : Flame);
            }
        }

        // ---- 岩（跳ぶ〜落ちる） ----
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
            w.meteorGlow.localScale = Vector3.one * 6f * scale * flick;
            w.meteorCore.localScale = Vector3.one * 2.8f * scale * flick;
            w.glowMat.color = new Color(Fire.r, Fire.g, Fire.b, 0.75f);
            w.coreMat.color = new Color(Flame.r, Flame.g, Flame.b, state == Falling ? 0.9f : 0.6f);

            // 炎と火の粉：進む向きの反対へ流れる
            Vector3 back = vel.sqrMagnitude > 0.01f ? -vel.normalized : Vector3.down;
            w.flameAcc += dt * (state == Falling ? 180f : 90f);
            while (w.flameAcc >= 1f)
            {
                w.flameAcc -= 1f;
                Vector3 from = mp + Random.insideUnitSphere * 1.2f * scale;
                VfxKit.Emit(m_flames, from, back * Random.Range(4f, 10f) + Random.insideUnitSphere * 1.5f, Random.Range(0.4f, 0.9f) * scale, Random.Range(0.15f, 0.3f),
                    Random.value < 0.6f ? new Color(Fire.r, Fire.g, Fire.b, 0.7f) : new Color(Flame.r, Flame.g, Flame.b, 0.7f));
                if (Random.value < 0.5f)
                    VfxKit.Emit(m_embers, from, back * Random.Range(6f, 14f) + Random.insideUnitSphere * 3f, Random.Range(0.05f, 0.1f), Random.Range(0.3f, 0.6f), Flame);
            }
        }
    }

    void BuildWarning(Watch w)
    {
        w.killRing = Quad("IwaKillRing", Hazard(), 2.4f, out w.killRingMat);
        w.killDisc = Quad("IwaKillDisc", VfxKit.SoftDot, 1.4f, out w.killDiscMat);
        w.outerRing = Quad("IwaAfterRing", Dashed(), 2f, out w.outerRingMat);
    }

    void DropWarning(Watch w)
    {
        if (w.killRing == null) return;
        Destroy(w.killRing.gameObject); Destroy(w.killDisc.gameObject); Destroy(w.outerRing.gameObject);
        Destroy(w.killRingMat); Destroy(w.killDiscMat); Destroy(w.outerRingMat);
        w.killRing = w.killDisc = w.outerRing = null;
    }

    void DropMeteor(Watch w)
    {
        if (w.meteorGlow == null) return;
        Destroy(w.meteorGlow.gameObject); Destroy(w.meteorCore.gameObject); Destroy(w.glowMat); Destroy(w.coreMat);
        w.meteorGlow = w.meteorCore = null;
    }

    void Drop(Watch w) { DropWarning(w); DropMeteor(w); }

    // 地面に寝かせた板。輪の画像は、ふちが板の 0.9 のところにあるので、radius に合わせて大きさを決める
    static void Flat(Transform t, Vector3 at, float radius, float spin)
    {
        t.position = at;
        t.rotation = Quaternion.Euler(90f, spin, 0f);
        t.localScale = Vector3.one * radius * 2f / 0.9f;
    }

    // ---------------- 着地・余震 ----------------
    void SpawnBlast(Vector3 center, float radius, bool after)
    {
        var b = new Blast { center = center, radius = Mathf.Max(1f, radius), after = after };
        if (!after) b.pillar = Quad("IwaPillar", VfxKit.Pillar, 3f, out b.pillarMat);
        b.ring = Quad(after ? "IwaAfterWave" : "IwaKillWave", VfxKit.Ring, 3f, out b.ringMat);
        b.glow = Quad("IwaBlastGlow", VfxKit.SoftDot, 2.2f, out b.glowMat);

        // 光る地割れ：着地は即死の範囲まで、余震はそのずっと外まで
        b.cracks = new LineRenderer[CrackCount];
        b.shape = new Vector3[CrackCount][];
        var taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f));
        for (int i = 0; i < CrackCount; i++)
        {
            float ang = (i + Random.Range(-0.3f, 0.3f)) / CrackCount * Mathf.PI * 2f;
            var shape = new Vector3[CrackPoints];
            for (int k = 0; k < CrackPoints; k++)
            {
                float t = (float)k / (CrackPoints - 1);
                float a = ang + (k == 0 ? 0f : Random.Range(-0.28f, 0.28f));
                shape[k] = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * t;
            }
            b.shape[i] = shape;
            var go = new GameObject("IwaCrack");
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
            b.cracks[i] = lr;
        }

        if (!after)
        {
            // 着地：火の粉と土の柱が一気に飛び散る
            int n = Mathf.RoundToInt(Mathf.Clamp(radius * 30f, 80f, 260f));
            for (int i = 0; i < n; i++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), Random.Range(0.3f, 1.6f), Random.Range(-1f, 1f));
                VfxKit.Emit(m_embers, center + Vector3.up * 0.3f, dir * Random.Range(4f, 12f), Random.Range(0.06f, 0.14f), Random.Range(0.4f, 1f), Random.value < 0.5f ? Fire : Flame);
            }
            for (int i = 0; i < n / 3; i++)
            {
                var p = Random.insideUnitCircle * radius * 0.5f;
                VfxKit.Emit(m_flames, center + new Vector3(p.x, 0.3f, p.y), Vector3.up * Random.Range(3f, 8f), Random.Range(0.8f, 1.8f), Random.Range(0.25f, 0.5f),
                    new Color(Fire.r, Fire.g, Fire.b, 0.6f));
            }
        }
        m_blasts.Add(b);
    }

    bool StepBlast(Blast b)
    {
        float dt = Dt;
        b.age += dt;
        float life = b.after ? 1.1f : 0.9f;
        if (b.age >= life) return false;
        var cam = Camera.main;

        // 着地：土と火の柱（低い跳びなので、短く太く）
        if (b.pillar != null)
        {
            float p = Mathf.Clamp01(b.age / 0.5f);
            b.pillar.gameObject.SetActive(p < 1f);
            if (p < 1f)
            {
                float h = Mathf.Lerp(2.5f, 7f, 1f - (1f - p) * (1f - p));
                b.pillar.position = b.center + Vector3.up * h * 0.5f;
                if (cam != null)
                {
                    Vector3 to = cam.transform.position - b.pillar.position; to.y = 0f;
                    if (to.sqrMagnitude > 1e-4f) b.pillar.rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
                }
                b.pillar.localScale = new Vector3(Mathf.Lerp(b.radius * 0.8f, b.radius * 0.3f, p), h, 1f);
                b.pillarMat.color = new Color(Fire.r, Fire.g, Fire.b, 0.85f * (1f - p));
            }
        }

        // 輪：着地は即死の範囲まで赤く、余震は外側まで明るく広がる
        float span = b.after ? 0.5f : 0.25f;
        float e = Mathf.Clamp01(b.age / span);
        float fade = Mathf.Clamp01((b.age - span) / (life - span));
        b.ring.gameObject.SetActive(fade < 1f);
        float r = b.after ? Mathf.Lerp(b.radius * 0.35f, b.radius, 1f - (1f - e) * (1f - e)) : b.radius * (1f - (1f - e) * (1f - e));
        Flat(b.ring, b.center + Vector3.up * 0.15f, Mathf.Max(0.1f, r), 0f);
        var rc = b.after ? Flame : Lava;
        b.ringMat.color = new Color(rc.r, rc.g, rc.b, (b.after ? 1f - e * 0.3f : 1f) * (1f - fade));

        // 余震：輪のふちに土煙の壁が立つ
        if (b.after && e < 1f && dt > 0f)
        {
            b.dustAcc += dt * Mathf.Clamp(b.radius * 30f, 120f, 420f);
            while (b.dustAcc >= 1f)
            {
                b.dustAcc -= 1f;
                float a = Random.Range(0f, Mathf.PI * 2f);
                var dir = new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a));
                VfxKit.Emit(m_dust, b.center + dir * r + Vector3.up * 0.2f, dir * Random.Range(2f, 4f) + Vector3.up * Random.Range(1.5f, 3.5f),
                    Random.Range(0.9f, 1.7f), Random.Range(0.5f, 0.8f), new Color(Earth.r, Earth.g, Earth.b, 0.5f));
            }
        }

        // 地面の光
        b.glow.position = b.center + Vector3.up * 0.1f;
        b.glow.rotation = Quaternion.Euler(90f, 0f, 0f);
        b.glow.localScale = Vector3.one * b.radius * (b.after ? 1.6f : 2.6f);
        b.glowMat.color = new Color(Lava.r, Lava.g, Lava.b, (b.after ? 0.3f : 0.7f) * (1f - Mathf.Clamp01(b.age / life)));

        // 地割れ
        float len = b.radius * (b.after ? Mathf.Lerp(0.4f, 0.9f, Mathf.Clamp01(b.age / 0.4f)) : Mathf.Clamp01(b.age / 0.15f));
        float hot = 1f - Mathf.Clamp01((b.age - 0.3f) / (life - 0.3f));
        for (int i = 0; i < b.cracks.Length; i++)
        {
            var lr = b.cracks[i];
            for (int k = 0; k < CrackPoints; k++) lr.SetPosition(k, b.center + b.shape[i][k] * len + Vector3.up * 0.05f);
            lr.widthMultiplier = (b.after ? 0.22f : 0.32f) * (0.85f + 0.15f * Mathf.Sin(b.age * 40f + i));
            var c = Color.Lerp(Lava, Flame, 0.3f);
            c.a = hot;
            lr.startColor = lr.endColor = c;
        }
        return true;
    }

    void DestroyBlast(Blast b)
    {
        if (b.pillar != null) { Destroy(b.pillar.gameObject); Destroy(b.pillarMat); }
        Destroy(b.ring.gameObject); Destroy(b.glow.gameObject);
        Destroy(b.ringMat); Destroy(b.glowMat);
        foreach (var lr in b.cracks) if (lr != null) Destroy(lr.gameObject);
    }

    // ---------------- 落石の岩が砕けたとき ----------------
    // 砕けた岩はすぐ消えるので、「沈んでいないのに消えた岩」を砕けたものとして見つける
    void WatchRocks()
    {
        m_rockGone.Clear();
        foreach (var kv in m_rocks)
        {
            if (kv.Key != null)
            {
                kv.Value.pos = kv.Key.transform.position;
                kv.Value.sinking = F_rockSink != null && (float)F_rockSink.GetValue(kv.Key) >= 0f;
                continue;
            }
            if (!kv.Value.sinking) RockBurst(kv.Value.pos);
            m_rockGone.Add(kv.Key);
        }
        foreach (var k in m_rockGone) m_rocks.Remove(k);
        foreach (var r in FindObjectsByType<Yurube.IwaRockfall>())
            if (r != null && !m_rocks.ContainsKey(r)) m_rocks[r] = new RockSeen { pos = r.transform.position };
    }

    void RockBurst(Vector3 at)
    {
        for (int i = 0; i < 40; i++)
            VfxKit.Emit(m_embers, at + Vector3.up * 0.5f, Random.insideUnitSphere * Random.Range(3f, 8f) + Vector3.up * 3f, Random.Range(0.05f, 0.12f), Random.Range(0.3f, 0.6f),
                Random.value < 0.5f ? Fire : Flame);
        for (int i = 0; i < 12; i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_dust, at + dir * 0.3f + Vector3.up * 0.3f, dir * Random.Range(1.5f, 3.5f) + Vector3.up * Random.Range(0.5f, 2f),
                Random.Range(0.6f, 1.1f), Random.Range(0.4f, 0.7f), new Color(Earth.r, Earth.g, Earth.b, 0.55f));
        }
        var flash = Quad("IwaRockFlash", VfxKit.SoftDot, 3f, out var mat);
        flash.position = at + Vector3.up * 0.6f;
        m_flashes.Add(flash);
        m_flashMats.Add(mat);
        m_flashAge.Add(0f);
    }

    void StepFlashes()
    {
        var cam = Camera.main;
        for (int i = m_flashes.Count - 1; i >= 0; i--)
        {
            m_flashAge[i] += Dt;
            float u = m_flashAge[i] / 0.3f;
            if (u >= 1f)
            {
                Destroy(m_flashes[i].gameObject); Destroy(m_flashMats[i]);
                m_flashes.RemoveAt(i); m_flashMats.RemoveAt(i); m_flashAge.RemoveAt(i);
                continue;
            }
            if (cam != null) m_flashes[i].rotation = cam.transform.rotation;
            m_flashes[i].localScale = Vector3.one * Mathf.Lerp(1.5f, 3.5f, u);
            m_flashMats[i].color = new Color(Flame.r, Flame.g, Flame.b, 1f - u);
        }
    }

    // ---------------- 部品 ----------------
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

    // 警告の輪：太いふちに、とびとびの目盛り（ふちは板の 0.9 のところ）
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

    // 外側の輪：細い点線（ふちは板の 0.9 のところ）
    static Texture2D Dashed()
    {
        if (s_dashed != null) return s_dashed;
        const int n = 512;
        s_dashed = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "IwaDashedRing" };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var v = new Vector2(x + 0.5f - n * 0.5f, y + 0.5f - n * 0.5f) / (n * 0.5f);
                float r = v.magnitude;
                float ang = Mathf.Atan2(v.y, v.x) / (Mathf.PI * 2f) + 0.5f;
                float dash = Mathf.Repeat(ang * 48f, 1f) < 0.6f ? 1f : 0.15f;
                float rim = Mathf.Clamp01(1f - Mathf.Abs(r - 0.9f) / 0.012f) * dash;
                px[y * n + x] = new Color(1f, 1f, 1f, rim);
            }
        s_dashed.SetPixels(px);
        s_dashed.Apply();
        return s_dashed;
    }

    void OnDestroy()
    {
        foreach (var w in m_watch.Values) Drop(w);
        foreach (var b in m_blasts) DestroyBlast(b);
        for (int i = 0; i < m_flashes.Count; i++) { if (m_flashes[i] != null) Destroy(m_flashes[i].gameObject); if (m_flashMats[i] != null) Destroy(m_flashMats[i]); }
        if (m_crackMat != null) Destroy(m_crackMat);
    }
}
