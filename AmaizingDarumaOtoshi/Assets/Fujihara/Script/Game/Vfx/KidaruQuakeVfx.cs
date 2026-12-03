using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

// 8. だるげんきの必殺技「烈震跳撃」の試合中の演出。色はプレイヤーの色
//    末原さんの KidaruQuake（着地の衝撃波。当たり判定はそちら）と、ゆるべさんの KidaruSpecial（効果時間）を読んで、見た目を重ねるだけ。
//    当たり判定・効果時間は変えない（設定でもとの黄色い輪を隠すだけ）
//    ・必殺技の間（オーラ）：足元で回る光の輪、体から立ちのぼる力の粒、ハンマーの先の光。跳んでいる間は足元から光の筋が落ちる
//    ・着地の衝撃波（ブラスト）：白い閃光、二重に広がる衝撃波、地面を走る光る地割れ、真ん中の光の柱、土煙・岩・火花
public class KidaruQuakeVfx : MonoBehaviour
{
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo F_radius = typeof(Yurube.KidaruQuake).GetField("m_radius", Priv);
    const float BlastTime = 1.1f;
    const int CrackPoints = 8;

    // ---- 必殺技の間のオーラ（だるげんき1人分） ----
    class Aura
    {
        public Yurube.KidaruSpecial special;
        public Nakahira.DarumaCharacter character;
        public Transform ring, disc, tip;
        public Material ringMat, discMat, tipMat;
        public float age, sparkAcc;
        public Color color, core;
    }

    // ---- 着地の衝撃波1回分 ----
    class Blast
    {
        public Vector3 center;
        public float radius, age;
        public Color color, core;
        public Transform flash, pillar;
        public Transform[] rings;
        public Material flashMat, pillarMat;
        public Material[] ringMats;
        public LineRenderer[] cracks, cores;
    }

    readonly Dictionary<Yurube.KidaruSpecial, Aura> m_auras = new Dictionary<Yurube.KidaruSpecial, Aura>();
    readonly List<Yurube.KidaruSpecial> m_dead = new List<Yurube.KidaruSpecial>();
    readonly List<Blast> m_blasts = new List<Blast>();
    readonly HashSet<Yurube.KidaruQuake> m_seen = new HashSet<Yurube.KidaruQuake>();
    ParticleSystem m_sparks, m_dust, m_rocks;
    Material m_crackMat, m_coreMat;
    float m_scan;

    // 試合の時間で動く（カットインで止まっている間は止まる）
    static float Dt => Mathf.Min(Time.deltaTime, 0.1f);

    void LateUpdate()
    {
        var s = MatchVfxSettings.Current;
        EnsureParts();

        // だるげんきを探す（重くならないよう、ときどき）
        if ((m_scan -= Time.unscaledDeltaTime) <= 0f)
        {
            m_scan = 0.25f;
            foreach (var sp in FindObjectsByType<Yurube.KidaruSpecial>())
                if (sp != null && !m_auras.ContainsKey(sp)) m_auras[sp] = new Aura { special = sp, character = sp.GetComponent<Nakahira.DarumaCharacter>() };
        }

        // 必殺技の間のオーラ
        m_dead.Clear();
        foreach (var kv in m_auras)
        {
            var a = kv.Value;
            if (kv.Key == null || a.character == null) { DropAura(a); m_dead.Add(kv.Key); continue; }
            bool on = s.kidaruQuakeAura && a.special.UsesQuake && a.special.IsActive && a.character.CanBeAffected;
            if (on) StepAura(a);
            else DropAura(a);
        }
        foreach (var k in m_dead) m_auras.Remove(k);

        // 新しく出た衝撃波を見つける
        foreach (var q in FindObjectsByType<Yurube.KidaruQuake>())
        {
            if (q == null || !m_seen.Add(q)) continue;
            if (s.kidaruHideOriginal)
                foreach (var lr in q.GetComponentsInChildren<LineRenderer>(true)) lr.enabled = false;
            if (s.kidaruQuakeBlast) SpawnBlast(q, s);
        }
        m_seen.RemoveWhere(q => q == null);

        for (int i = m_blasts.Count - 1; i >= 0; i--)
            if (!StepBlast(m_blasts[i])) { DestroyBlast(m_blasts[i]); m_blasts.RemoveAt(i); }
    }

    void EnsureParts()
    {
        if (m_sparks != null) return;
        m_sparks = VfxKit.CreateSystem("KidaruSparks", transform, true, VfxKit.SoftDot, 1500, 0.3f, 0.4f, false, 0.04f, 3f);
        m_dust = VfxKit.CreateSystem("KidaruDust", transform, false, VfxKit.SoftDot, 800, 2.6f, -0.03f, false);
        m_rocks = VfxKit.CreateSystem("KidaruRocks", transform, false, VfxKit.SoftDot, 600, 0.8f, 1.8f, false);
        m_crackMat = VfxKit.AddMat(VfxKit.Beam, 2.2f);
        m_coreMat = VfxKit.AddMat(VfxKit.Beam, 3.5f);
    }

    static Color ColorOf(Nakahira.DarumaCharacter c)
    {
        var p = MatchVfx.PlayerOf(c);
        return p != null ? MatchVfx.ColorOf(p) : new Color(1f, 0.75f, 0.15f);
    }

    // ================= 必殺技の間のオーラ =================
    void StepAura(Aura a)
    {
        if (a.ring == null)
        {
            a.color = ColorOf(a.character);
            a.core = Color.Lerp(a.color, Color.white, 0.6f);
            a.ring = FlatQuad("KidaruAuraRing", VfxKit.Ring, 2.6f, out a.ringMat);
            a.disc = FlatQuad("KidaruAuraDisc", VfxKit.SoftDot, 1.6f, out a.discMat);
            a.tip = FlatQuad("KidaruHammerGlow", VfxKit.SoftDot, 3f, out a.tipMat);
            a.age = 0f;
        }
        float dt = Dt;
        a.age += dt;
        var ch = a.character;
        Vector3 feet = ch.transform.position;
        float pulse = 1f + 0.08f * Mathf.Sin(a.age * 14f);
        float appear = Mathf.Clamp01(a.age / 0.25f);
        bool air = !ch.IsGrounded;

        // 足元：回る光の輪と、やわらかい光。跳んでいる間は地面に残さず体についていく
        a.ring.position = feet + Vector3.up * 0.06f;
        a.ring.rotation = Quaternion.Euler(90f, a.age * 160f, 0f);
        a.ring.localScale = Vector3.one * 2.4f * pulse * appear;
        a.ringMat.color = new Color(a.color.r, a.color.g, a.color.b, 0.75f);
        a.disc.position = feet + Vector3.up * 0.05f;
        a.disc.rotation = Quaternion.Euler(90f, 0f, 0f);
        a.disc.localScale = Vector3.one * 3.2f * appear;
        a.discMat.color = new Color(a.color.r, a.color.g, a.color.b, 0.35f);

        // ハンマーの先の光
        var hammer = ch.Hammer;
        bool hammerOn = hammer != null && hammer.gameObject.activeInHierarchy;
        a.tip.gameObject.SetActive(hammerOn);
        var cam = Camera.main;
        if (hammerOn)
        {
            Vector3 tip = hammer.transform.TransformPoint(0f, 0f, Mathf.Max(0.5f, hammer.ArmLength));
            a.tip.position = tip;
            if (cam != null) a.tip.rotation = cam.transform.rotation;
            a.tip.localScale = Vector3.one * 1.1f * pulse * appear;
            a.tipMat.color = new Color(a.color.r, a.color.g, a.color.b, 0.8f);
        }

        // 力の粒が体から立ちのぼる。跳んでいる間は、足元から下へ光の筋が落ちる
        a.sparkAcc += dt * (air ? 70f : 45f);
        while (a.sparkAcc >= 1f)
        {
            a.sparkAcc -= 1f;
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            if (air)
                VfxKit.Emit(m_sparks, feet + dir * Random.Range(0.1f, 0.5f), Vector3.down * Random.Range(4f, 8f), Random.Range(0.05f, 0.1f), Random.Range(0.15f, 0.3f), Random.value < 0.6f ? a.color : a.core);
            else
                VfxKit.Emit(m_sparks, feet + dir * Random.Range(0.4f, 0.9f) + Vector3.up * Random.Range(0f, 0.8f), Vector3.up * Random.Range(1.5f, 3.5f) + dir * 0.3f,
                    Random.Range(0.04f, 0.09f), Random.Range(0.35f, 0.7f), Random.value < 0.6f ? a.color : a.core);
        }
    }

    void DropAura(Aura a)
    {
        if (a.ring == null) return;
        Destroy(a.ring.gameObject); Destroy(a.disc.gameObject); Destroy(a.tip.gameObject);
        Destroy(a.ringMat); Destroy(a.discMat); Destroy(a.tipMat);
        a.ring = a.disc = a.tip = null;
    }

    // ================= 着地の衝撃波 =================
    void SpawnBlast(Yurube.KidaruQuake q, MatchVfxSettings s)
    {
        float radius = F_radius != null ? (float)F_radius.GetValue(q) : 3f;
        var b = new Blast { center = q.transform.position, radius = Mathf.Max(0.5f, radius) };

        // 衝撃波の持ち主（いちばん近くで必殺技中のだるげんき）の色
        Nakahira.DarumaCharacter owner = null;
        float best = float.MaxValue;
        foreach (var kv in m_auras)
        {
            if (kv.Value.character == null) continue;
            float d = (kv.Value.character.transform.position - b.center).sqrMagnitude;
            if (d < best) { best = d; owner = kv.Value.character; }
        }
        b.color = owner != null ? ColorOf(owner) : new Color(1f, 0.75f, 0.15f);
        b.core = Color.Lerp(b.color, Color.white, 0.6f);

        b.flash = FlatQuad("KidaruBlastFlash", VfxKit.SoftDot, 2.5f, out b.flashMat);
        b.pillar = FlatQuad("KidaruBlastPillar", VfxKit.Pillar, 3f, out b.pillarMat);
        b.rings = new Transform[2];
        b.ringMats = new Material[2];
        for (int i = 0; i < 2; i++) b.rings[i] = FlatQuad("KidaruBlastRing", VfxKit.Ring, 2.8f, out b.ringMats[i]);

        // 光る地割れ：中心から外へ、ジグザグに
        int n = Mathf.Clamp(s.kidaruCracks, 4, 16);
        b.cracks = new LineRenderer[n];
        b.cores = new LineRenderer[n];
        var taper = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.15f));
        for (int i = 0; i < n; i++)
        {
            float ang = (i + Random.Range(-0.3f, 0.3f)) / n * Mathf.PI * 2f;
            float len = b.radius * Random.Range(0.6f, 0.95f);
            var pts = new Vector3[CrackPoints];
            for (int k = 0; k < CrackPoints; k++)
            {
                float t = (float)k / (CrackPoints - 1);
                float a = ang + (k == 0 ? 0f : Random.Range(-0.28f, 0.28f));
                pts[k] = b.center + new Vector3(Mathf.Sin(a), 0f, Mathf.Cos(a)) * len * t + Vector3.up * 0.04f;
            }
            b.cracks[i] = CrackLine(m_crackMat, pts, taper);
            b.cores[i] = CrackLine(m_coreMat, pts, taper);
        }

        // 土煙・岩・火花
        float amount = Mathf.Max(0f, s.kidaruDebris);
        for (int i = 0; i < Mathf.RoundToInt(36 * amount); i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_dust, b.center + dir * Random.Range(0.2f, 0.6f) + Vector3.up * 0.2f, dir * Random.Range(2f, b.radius * 1.6f) + Vector3.up * Random.Range(0.3f, 1.4f),
                Random.Range(0.6f, 1.3f), Random.Range(0.5f, 0.9f), new Color(0.55f, 0.48f, 0.4f, 0.55f));
        }
        for (int i = 0; i < Mathf.RoundToInt(28 * amount); i++)
        {
            var dir = new Vector3(Random.Range(-1f, 1f), 0f, Random.Range(-1f, 1f)).normalized;
            VfxKit.Emit(m_rocks, b.center + dir * Random.Range(0.2f, b.radius * 0.5f) + Vector3.up * 0.1f, dir * Random.Range(1f, 4f) + Vector3.up * Random.Range(3f, 7f),
                Random.Range(0.1f, 0.22f), Random.Range(0.6f, 1f), Color.Lerp(new Color(0.25f, 0.18f, 0.12f), new Color(0.45f, 0.36f, 0.26f), Random.value));
        }
        for (int i = 0; i < Mathf.RoundToInt(60 * amount); i++)
            VfxKit.Emit(m_sparks, b.center + Vector3.up * 0.2f, new Vector3(Random.Range(-1f, 1f), Random.Range(0.3f, 1.2f), Random.Range(-1f, 1f)) * Random.Range(3f, 9f),
                Random.Range(0.04f, 0.1f), Random.Range(0.2f, 0.45f), Random.value < 0.5f ? b.color : b.core);

        m_blasts.Add(b);
    }

    LineRenderer CrackLine(Material mat, Vector3[] pts, AnimationCurve taper)
    {
        var go = new GameObject("KidaruCrack");
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.positionCount = pts.Length;
        lr.SetPositions(pts);
        lr.alignment = LineAlignment.TransformZ;            // 地面に寝かせる
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        lr.widthCurve = taper;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
    }

    // 1フレーム進める。終わったら false
    bool StepBlast(Blast b)
    {
        b.age += Dt;
        float t = b.age / BlastTime;
        if (t >= 1f) return false;
        var cam = Camera.main;

        // 閃光：一瞬大きく光ってしぼむ
        float f = Mathf.Clamp01(1f - b.age / 0.3f);
        b.flash.position = b.center + Vector3.up * 0.3f;
        if (cam != null) b.flash.rotation = cam.transform.rotation;
        b.flash.localScale = Vector3.one * b.radius * Mathf.Lerp(1.2f, 0.6f, 1f - f);
        b.flashMat.color = new Color(b.core.r, b.core.g, b.core.b, 0.9f * f);

        // 光の柱：真ん中から上へ伸びて細く消える（カメラの方を向く）
        float p = Mathf.Clamp01(b.age / 0.5f);
        b.pillar.gameObject.SetActive(p < 1f);
        if (p < 1f)
        {
            float h = Mathf.Lerp(2f, 7f, 1f - (1f - p) * (1f - p));
            b.pillar.position = b.center + Vector3.up * h * 0.5f;
            if (cam != null)
            {
                Vector3 to = cam.transform.position - b.pillar.position; to.y = 0f;
                if (to.sqrMagnitude > 1e-4f) b.pillar.rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
            }
            b.pillar.localScale = new Vector3(Mathf.Lerp(1.6f, 0.4f, p), h, 1f);
            b.pillarMat.color = new Color(b.color.r, b.color.g, b.color.b, 0.85f * (1f - p));
        }

        // 二重の衝撃波：外側が先に、内側が少し遅れて広がる
        for (int i = 0; i < 2; i++)
        {
            float e = (b.age - i * 0.1f) / 0.45f;
            bool on = e >= 0f && e < 1f;
            b.rings[i].gameObject.SetActive(on);
            if (!on) continue;
            float ease = 1f - (1f - e) * (1f - e);
            b.rings[i].position = b.center + Vector3.up * (0.08f + 0.05f * i);
            b.rings[i].rotation = Quaternion.Euler(90f, 0f, 0f);
            b.rings[i].localScale = Vector3.one * b.radius * 2.35f * (i == 0 ? 1f : 0.7f) * Mathf.Max(0.05f, ease);
            var c = i == 0 ? b.core : b.color;
            b.ringMats[i].color = new Color(c.r, c.g, c.b, (1f - e) * 0.95f);
        }

        // 地割れ：一気に走って、だんだん冷えて消える
        float grow = Mathf.Clamp01(b.age / 0.15f);
        float fade = Mathf.Clamp01((b.age - 0.35f) / (BlastTime - 0.35f));
        for (int i = 0; i < b.cracks.Length; i++)
        {
            float flick = 0.85f + 0.15f * Mathf.Sin(b.age * 40f + i);
            b.cracks[i].widthMultiplier = 0.32f * grow * flick;
            b.cores[i].widthMultiplier = 0.08f * grow;
            SetColor(b.cracks[i], b.color, 0.9f * (1f - fade));
            SetColor(b.cores[i], b.core, 1f - fade);
        }
        return true;
    }

    static void SetColor(LineRenderer lr, Color c, float a) { c.a = Mathf.Clamp01(a); lr.startColor = c; lr.endColor = c; }

    void DestroyBlast(Blast b)
    {
        Destroy(b.flash.gameObject); Destroy(b.flashMat);
        Destroy(b.pillar.gameObject); Destroy(b.pillarMat);
        for (int i = 0; i < b.rings.Length; i++) { Destroy(b.rings[i].gameObject); Destroy(b.ringMats[i]); }
        foreach (var lr in b.cracks) if (lr != null) Destroy(lr.gameObject);
        foreach (var lr in b.cores) if (lr != null) Destroy(lr.gameObject);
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

    void OnDestroy()
    {
        foreach (var a in m_auras.Values) DropAura(a);
        foreach (var b in m_blasts) DestroyBlast(b);
        if (m_crackMat != null) Destroy(m_crackMat);
        if (m_coreMat != null) Destroy(m_coreMat);
    }
}
