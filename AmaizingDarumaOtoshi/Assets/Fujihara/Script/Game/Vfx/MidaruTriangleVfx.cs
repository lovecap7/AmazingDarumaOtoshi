using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Rendering;

// 10. ちえだるの必殺技「分身三角形」の見た目。色はプレイヤーの色
//    末原さんの MidaruMirrorTriangle（三角形の形・即死の判定はそちら）を読んで、見た目だけを作り直す。
//    形・判定・発動のタイミングは変えない（設定でもとの三角形と分身を隠すだけ）
//    ・分身：鏡写しの位置の分身に加えて、開始点（最初の位置）にも分身を出す（三角形の3つの頂点にちえだるが立つ）
//    ・結界：三角形の中にやわらかい光と、流れる斜めの縞。ふちは光る帯と白い芯、ふちの上を光の粒が流れる
//    ・頂点：3つの頂点に光の柱と回る輪
//    ・発動：ふちが太く白く光り、柱が高く伸び、ふちから火花が散って消える。途中でやられたら静かに消える
public class MidaruTriangleVfx : MonoBehaviour
{
    const BindingFlags Priv = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly System.Type T = typeof(Yurube.MidaruMirrorTriangle);
    static readonly FieldInfo F_start = T.GetField("m_start", Priv);
    static readonly FieldInfo F_self = T.GetField("m_self", Priv);
    static readonly FieldInfo F_ghost = T.GetField("m_ghost", Priv);
    static readonly FieldInfo F_axis = T.GetField("m_axis", Priv);
    static readonly FieldInfo F_side = T.GetField("m_side", Priv);
    static readonly FieldInfo F_closed = T.GetField("m_closed", Priv);
    static readonly FieldInfo F_endedAt = T.GetField("m_endedAt", Priv);
    static readonly FieldInfo F_fill = T.GetField("m_fillRenderer", Priv);
    static readonly FieldInfo F_line = T.GetField("m_line", Priv);
    static readonly FieldInfo F_ghostMat = T.GetField("m_ghostMaterial", Priv);
    const float FadeTime = 0.8f;     // 発動・中止のあと消えるまで（MidaruMirrorTriangle.kFadeTime と同じ）
    const float Ground = 0.07f;

    class GhostPart
    {
        public Renderer src;
        public Mesh mesh, baked;
        public int subMeshes;
    }

    class Tri
    {
        public Yurube.MidaruMirrorTriangle src;
        public Nakahira.DarumaCharacter owner;
        public Color color, core;
        public float age, sparkAcc;
        public bool hidden;
        public Mesh fillMesh;
        public Transform fill, hatch;
        public Material fillMat, hatchMat, ghostMat;
        public LineRenderer glow, coreLine, dash;
        public Transform[] pillars = new Transform[3], rings = new Transform[3];
        public Material[] pillarMats = new Material[3], ringMats = new Material[3];
        public readonly List<GhostPart> parts = new List<GhostPart>();
        public MaterialPropertyBlock block;
        public Vector3 startForward;   // 開始点の分身の向き
    }

    readonly Dictionary<Yurube.MidaruMirrorTriangle, Tri> m_tris = new Dictionary<Yurube.MidaruMirrorTriangle, Tri>();
    readonly List<Yurube.MidaruMirrorTriangle> m_dead = new List<Yurube.MidaruMirrorTriangle>();
    ParticleSystem m_sparks;
    Material m_glowMat, m_coreMat, m_dashMat;
    static Texture2D s_hatch, s_dash;

    static float Dt => Mathf.Min(Time.deltaTime, 0.1f);

    void LateUpdate()
    {
        var s = MatchVfxSettings.Current;
        if (!s.midaruTriangleVfx) { ClearAll(); return; }
        EnsureParts();

        foreach (var src in FindObjectsByType<Yurube.MidaruMirrorTriangle>())
            if (src != null && !m_tris.ContainsKey(src)) m_tris[src] = Create(src);

        m_dead.Clear();
        foreach (var kv in m_tris)
        {
            if (kv.Key == null) { Drop(kv.Value); m_dead.Add(kv.Key); continue; }
            Step(kv.Value, s);
        }
        foreach (var k in m_dead) m_tris.Remove(k);
    }

    void EnsureParts()
    {
        if (m_sparks != null) return;
        m_sparks = VfxKit.CreateSystem("MidaruSparks", transform, true, VfxKit.SoftDot, 1500, 0.3f, 0.2f, false, 0.03f, 3f);
        m_glowMat = VfxKit.AddMat(VfxKit.Beam, 2.4f);
        m_coreMat = VfxKit.AddMat(VfxKit.Beam, 3.5f);
        m_dashMat = VfxKit.AddMat(Dash(), 3f);
    }

    Tri Create(Yurube.MidaruMirrorTriangle src)
    {
        var t = new Tri { src = src, owner = src.Owner, block = new MaterialPropertyBlock() };
        var p = MatchVfx.PlayerOf(t.owner);
        t.color = p != null ? MatchVfx.ColorOf(p) : new Color(0.25f, 0.95f, 0.5f);
        t.core = Color.Lerp(t.color, Color.white, 0.65f);
        Vector3 axis = (Vector3)F_axis.GetValue(src);
        t.startForward = axis.sqrMagnitude > 1e-4f ? axis : Vector3.forward;

        // 結界の塗り（真ん中は薄く、頂点のほうが明るい）と、流れる縞
        t.fillMesh = new Mesh { name = "MidaruTriangleFill" };
        t.fillMesh.MarkDynamic();
        t.fill = MeshObject("MidaruTriFill", t.fillMesh, VfxKit.SoftDot, 1.6f, out t.fillMat);
        t.fillMat.mainTexture = Texture2D.whiteTexture;
        t.hatch = MeshObject("MidaruTriHatch", t.fillMesh, Hatch(), 1.8f, out t.hatchMat);

        // ふち（光る帯・白い芯・流れる光の粒）
        t.glow = Loop("MidaruTriGlow", m_glowMat, LineTextureMode.Stretch);
        t.coreLine = Loop("MidaruTriCore", m_coreMat, LineTextureMode.Stretch);
        t.dash = Loop("MidaruTriDash", m_dashMat, LineTextureMode.Tile);

        // 頂点の光の柱と回る輪
        for (int i = 0; i < 3; i++)
        {
            t.pillars[i] = Quad("MidaruTriPillar", VfxKit.Pillar, 2.6f, out t.pillarMats[i]);
            t.rings[i] = Quad("MidaruTriRing", VfxKit.Ring, 2.6f, out t.ringMats[i]);
        }

        // 分身の見た目（ちえだるの体のメッシュ。積み木は入れない）
        t.ghostMat = VfxKit.AddMat(Texture2D.whiteTexture, 1.2f);
        if (t.owner != null)
            foreach (var r in t.owner.GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponentInParent<Nakahira.TumikiBlock>() != null) continue;
                if (r is SkinnedMeshRenderer sk && sk.sharedMesh != null)
                    t.parts.Add(new GhostPart { src = r, baked = new Mesh(), subMeshes = sk.sharedMesh.subMeshCount });
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null) t.parts.Add(new GhostPart { src = r, mesh = mf.sharedMesh, subMeshes = mf.sharedMesh.subMeshCount });
                }
            }
        return t;
    }

    void Step(Tri t, MatchVfxSettings s)
    {
        var src = t.src;
        float dt = Dt;
        t.age += dt;

        // もとの三角形と分身を隠す（見た目だけ。判定はそのまま）
        if (s.midaruHideOriginal && !t.hidden)
        {
            t.hidden = true;
            var fill = F_fill.GetValue(src) as Renderer;
            var line = F_line.GetValue(src) as LineRenderer;
            if (fill != null) fill.enabled = false;
            if (line != null) line.enabled = false;
            var gm = F_ghostMat.GetValue(src) as Material;
            F_ghostMat.SetValue(src, null);   // 分身を描かなくなる
            if (gm != null) Destroy(gm);
        }

        Vector3 start = (Vector3)F_start.GetValue(src);
        Vector3 self = (Vector3)F_self.GetValue(src);
        Vector3 ghost = (Vector3)F_ghost.GetValue(src);
        bool closed = (bool)F_closed.GetValue(src);
        bool active = src.IsActive;
        float ended = (float)F_endedAt.GetValue(src);
        float fade = active ? 0f : Mathf.Clamp01((Time.time - ended) / FadeTime);
        float burst = closed ? 1f - fade : 0f;               // 発動した直後ほど 1
        float appear = Mathf.Clamp01(t.age / 0.25f);
        float alpha = appear * (1f - fade);

        float y = start.y + Ground;
        Vector3 a = new Vector3(start.x, y, start.z), b = new Vector3(self.x, y, self.z), c = new Vector3(ghost.x, y, ghost.z);
        Vector3 centroid = (a + b + c) / 3f;
        float pulse = 1f + 0.1f * Mathf.Sin(t.age * 9f);
        var bright = Color.Lerp(t.color, Color.white, burst * 0.7f);

        // 塗り：頂点 3 つ＋真ん中。真ん中は薄く
        Color edgeCol = new Color(bright.r, bright.g, bright.b, (0.28f + 0.5f * burst) * alpha);
        Color midCol = new Color(bright.r, bright.g, bright.b, (0.06f + 0.4f * burst) * alpha);
        t.fillMesh.Clear();
        t.fillMesh.vertices = new[] { a, b, c, centroid };
        t.fillMesh.colors = new[] { edgeCol, edgeCol, edgeCol, midCol };
        var uv = new Vector2[4];
        Vector3[] vs = { a, b, c, centroid };
        for (int i = 0; i < 4; i++) uv[i] = new Vector2(vs[i].x, vs[i].z) * 0.6f;
        t.fillMesh.uv = uv;
        t.fillMesh.triangles = new[] { 0, 1, 3, 1, 2, 3, 2, 0, 3, 0, 3, 1, 1, 3, 2, 2, 3, 0 };   // 両面
        t.fillMesh.RecalculateBounds();
        t.fillMat.color = Color.white;
        t.hatchMat.color = new Color(1f, 1f, 1f, 0.55f);
        t.hatchMat.mainTextureOffset = new Vector2(t.age * 0.35f, t.age * 0.35f);
        t.hatch.position = Vector3.up * 0.01f;

        // ふち
        var loop = new[] { a, b, c };
        foreach (var lr in new[] { t.glow, t.coreLine, t.dash }) { lr.SetPositions(loop); lr.enabled = alpha > 0.001f; }
        t.glow.widthMultiplier = (0.5f + 0.9f * burst) * pulse;
        t.coreLine.widthMultiplier = 0.1f + 0.25f * burst;
        t.dash.widthMultiplier = 0.22f;
        SetColor(t.glow, t.color, 0.9f * alpha);
        SetColor(t.coreLine, t.core, alpha);
        SetColor(t.dash, t.core, active ? alpha : 0f);
        float perimeter = Vector3.Distance(a, b) + Vector3.Distance(b, c) + Vector3.Distance(c, a);
        t.dash.textureScale = new Vector2(0.3f, 1f);   // 光の粒の間隔（小さいほど間があく）
        m_dashMat.mainTextureOffset = new Vector2(-Time.time * 2.5f, 0f);

        // 頂点の柱と輪（発動で高く伸びる）
        var cam = Camera.main;
        Vector3[] tops = { a, b, c };
        for (int i = 0; i < 3; i++)
        {
            float h = Mathf.Lerp(2.2f, 7f, burst) * pulse;
            t.pillars[i].position = tops[i] + Vector3.up * h * 0.5f;
            if (cam != null)
            {
                Vector3 to = cam.transform.position - t.pillars[i].position; to.y = 0f;
                if (to.sqrMagnitude > 1e-4f) t.pillars[i].rotation = Quaternion.LookRotation(-to.normalized, Vector3.up);
            }
            t.pillars[i].localScale = new Vector3(0.9f + 0.6f * burst, h, 1f);
            t.pillarMats[i].color = new Color(bright.r, bright.g, bright.b, 0.75f * alpha);
            t.rings[i].position = tops[i] + Vector3.up * 0.05f;
            t.rings[i].rotation = Quaternion.Euler(90f, t.age * (i % 2 == 0 ? 140f : -140f), 0f);
            t.rings[i].localScale = Vector3.one * (1.4f + 1.6f * burst) * pulse;
            t.ringMats[i].color = new Color(t.color.r, t.color.g, t.color.b, 0.85f * alpha);
        }

        // ふちから立ちのぼる粒。発動の瞬間は火花が一気に散る
        t.sparkAcc += dt * (active ? Mathf.Clamp(perimeter * 4f, 6f, 60f) : 0f);
        while (t.sparkAcc >= 1f)
        {
            t.sparkAcc -= 1f;
            Vector3 p = PointOnLoop(loop, Random.value);
            VfxKit.Emit(m_sparks, p, Vector3.up * Random.Range(1f, 2.5f), Random.Range(0.04f, 0.08f), Random.Range(0.4f, 0.8f), Random.value < 0.5f ? t.color : t.core);
        }
        if (closed && burst > 0.98f && t.sparkAcc >= 0f)
        {
            t.sparkAcc = -1f;   // 1回だけ
            int n = Mathf.Clamp(Mathf.RoundToInt(perimeter * 10f), 40, 260);
            for (int i = 0; i < n; i++)
            {
                Vector3 p = PointOnLoop(loop, Random.value);
                VfxKit.Emit(m_sparks, p, (Vector3.up * Random.Range(2f, 6f) + Random.insideUnitSphere * 2f), Random.Range(0.05f, 0.12f), Random.Range(0.3f, 0.7f), Random.value < 0.5f ? t.color : t.core);
            }
        }

        // 分身：鏡写しの位置と、開始点（最初の位置）
        float ga = s.midaruGhostAlpha * alpha;
        if (ga > 0.001f && t.owner != null && t.owner.gameObject.activeInHierarchy)
        {
            Vector3 axis = (Vector3)F_axis.GetValue(src), side = (Vector3)F_side.GetValue(src);
            Transform o = t.owner.transform;
            Vector3 f = o.forward; f.y = 0f;
            if (f.sqrMagnitude < 1e-4f) f = axis;
            Vector3 mf = axis * Vector3.Dot(f, axis) - side * Vector3.Dot(f, side);
            if (mf.sqrMagnitude < 1e-4f) mf = axis;
            Vector3 d = o.position - start;
            Vector3 mirrorPos = start + axis * Vector3.Dot(d, axis) - side * Vector3.Dot(d, side) + Vector3.up * d.y;
            var ownerRoot = Matrix4x4.TRS(o.position, Quaternion.LookRotation(f.normalized, Vector3.up), Vector3.one);
            var mirrorRoot = Matrix4x4.TRS(mirrorPos, Quaternion.LookRotation(mf.normalized, Vector3.up), Vector3.one);
            DrawGhost(t, mirrorRoot * ownerRoot.inverse, ga);
            if (s.midaruStartGhost)
            {
                // 開始点の分身は、三角形の真ん中の方を向いて立つ
                Vector3 look = centroid - start; look.y = 0f;
                if (look.sqrMagnitude < 0.04f) look = t.startForward;
                var startRoot = Matrix4x4.TRS(start, Quaternion.LookRotation(look.normalized, Vector3.up), Vector3.one);
                DrawGhost(t, startRoot * ownerRoot.inverse, ga);
            }
        }
    }

    void DrawGhost(Tri t, Matrix4x4 toGhost, float alpha)
    {
        var c = Color.Lerp(t.color, Color.white, 0.25f);
        c.a = alpha;
        t.block.SetColor("_Color", c);
        foreach (var part in t.parts)
        {
            if (part.src == null || !part.src.enabled || !part.src.gameObject.activeInHierarchy) continue;
            Mesh mesh;
            Matrix4x4 world;
            if (part.baked != null)
            {
                ((SkinnedMeshRenderer)part.src).BakeMesh(part.baked, true);
                mesh = part.baked;
                world = Matrix4x4.TRS(part.src.transform.position, part.src.transform.rotation, Vector3.one);
            }
            else
            {
                mesh = part.mesh;
                world = part.src.transform.localToWorldMatrix;
            }
            for (int sm = 0; sm < part.subMeshes; sm++)
                Graphics.DrawMesh(mesh, toGhost * world, t.ghostMat, 0, null, sm, t.block, false, false);
        }
    }

    static Vector3 PointOnLoop(Vector3[] loop, float u)
    {
        float ab = Vector3.Distance(loop[0], loop[1]), bc = Vector3.Distance(loop[1], loop[2]), ca = Vector3.Distance(loop[2], loop[0]);
        float total = Mathf.Max(0.001f, ab + bc + ca), d = u * total;
        if (d < ab) return Vector3.Lerp(loop[0], loop[1], d / Mathf.Max(0.001f, ab));
        d -= ab;
        if (d < bc) return Vector3.Lerp(loop[1], loop[2], d / Mathf.Max(0.001f, bc));
        d -= bc;
        return Vector3.Lerp(loop[2], loop[0], d / Mathf.Max(0.001f, ca));
    }

    static void SetColor(LineRenderer lr, Color c, float a) { c.a = Mathf.Clamp01(a); lr.startColor = c; lr.endColor = c; }

    // ---------------- 部品 ----------------
    Transform MeshObject(string name, Mesh mesh, Texture tex, float intensity, out Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        mat = VfxKit.AddMat(tex, intensity);
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go.transform;
    }

    LineRenderer Loop(string name, Material mat, LineTextureMode mode)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);   // 地面に寝かせる
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.loop = true;
        lr.positionCount = 3;
        lr.alignment = LineAlignment.TransformZ;
        lr.textureMode = mode;
        lr.numCornerVertices = 3;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        return lr;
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

    // 斜めの縞（結界の中を流れる）
    static Texture2D Hatch()
    {
        if (s_hatch != null) return s_hatch;
        const int n = 64;
        s_hatch = new Texture2D(n, n, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "MidaruHatch" };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float v = Mathf.Repeat((x + y) / (float)n, 1f);
                float a = Mathf.Clamp01(1f - Mathf.Abs(v - 0.5f) / 0.12f);
                px[y * n + x] = new Color(1f, 1f, 1f, a * a * 0.6f);
            }
        s_hatch.SetPixels(px);
        s_hatch.Apply();
        return s_hatch;
    }

    // 流れる光の粒（線の向きに、光る点がとびとびに並ぶ）
    static Texture2D Dash()
    {
        if (s_dash != null) return s_dash;
        const int w = 64, h = 16;
        s_dash = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat, name = "MidaruDash" };
        var px = new Color[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = (x + 0.5f) / w, v = (y + 0.5f) / h * 2f - 1f;
                float along = Mathf.Clamp01(1f - Mathf.Abs(u - 0.5f) / 0.22f);
                px[y * w + x] = new Color(1f, 1f, 1f, along * along * Mathf.Exp(-v * v * 4f));
            }
        s_dash.SetPixels(px);
        s_dash.Apply();
        return s_dash;
    }

    void Drop(Tri t)
    {
        if (t.fill != null) Destroy(t.fill.gameObject);
        if (t.hatch != null) Destroy(t.hatch.gameObject);
        if (t.fillMesh != null) Destroy(t.fillMesh);
        foreach (var m in new[] { t.fillMat, t.hatchMat, t.ghostMat }) if (m != null) Destroy(m);
        foreach (var lr in new[] { t.glow, t.coreLine, t.dash }) if (lr != null) Destroy(lr.gameObject);
        for (int i = 0; i < 3; i++)
        {
            if (t.pillars[i] != null) Destroy(t.pillars[i].gameObject);
            if (t.rings[i] != null) Destroy(t.rings[i].gameObject);
            if (t.pillarMats[i] != null) Destroy(t.pillarMats[i]);
            if (t.ringMats[i] != null) Destroy(t.ringMats[i]);
        }
        foreach (var p in t.parts) if (p.baked != null) Destroy(p.baked);
    }

    void ClearAll()
    {
        foreach (var t in m_tris.Values) Drop(t);
        m_tris.Clear();
    }

    void OnDestroy()
    {
        ClearAll();
        foreach (var m in new[] { m_glowMat, m_coreMat, m_dashMat }) if (m != null) Destroy(m);
    }
}
