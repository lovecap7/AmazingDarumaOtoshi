using System.Collections;
using System.Collections.Generic;
using Nakahira;
using UnityEngine;
using UnityEngine.Rendering;

// 11-3. 墨と筆（撃墜の見た目「墨と筆」のとき）
//    技名と同じ筆文字・和風の世界に合わせた、漫画の「決まった！」コマのような撃墜。
//    1. 撃墜の瞬間（約 0.1 秒）：インパクトのコマ。画面が一瞬まっ黒になって、やられた所から白い集中線がはじけ、
//       次のコマで白黒が反転する（白地に黒い集中線）
//    2. 墨の一閃：やられた所を、叩かれた向きに沿って、プレイヤーの色の太い筆の一太刀がザッと横切る（黒いふち付き）。
//       まわりに墨のしぶきが飛び散る
//    3. やられただるまが、叩かれた向きへ回りながら一直線に画面の外へ吹っ飛ぶ。通った道に、墨の太い筆跡（黒いふち・プレイヤーの色・光る芯）が残る
//    4. 画面の外へ出た所で、画面の端に墨が大きくはじける（しみ・内側へはじける3本の筆跡・光）。カメラが揺れる
//    5. 床には、プレイヤーの色の墨のしみが広がって、少しのあいだ残る
//    実時間で動かすので、スロー中も同じ速さ
public partial class KoBurstVfx
{
    class InkKo
    {
        public Vector3 at;           // やられた所（体の真ん中）
        public Vector2 dir2;         // 叩かれた向き（画面の上）
        public Color color;
        public float age;
        public float seed;
        public bool impactOnly;      // インパクトのコマだけ（吹っ飛びの撃墜で使う）
        public Vector2[] drops;      // 墨のしぶき（向き・速さ）
        public float[] dropSize;
    }

    readonly List<InkKo> m_inks = new List<InkKo>();
    static Texture2D s_brush, s_splat, s_star;
    Material m_splatMat;

    const float InkTime = 1.1f;      // 画面の演出の長さ（秒）
    // 確認用：0 以上なら、画面の演出をこの時刻で止めて見せる（エディタでの撮影用）
    public static float DebugInkAge = -1f;
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetInkStatics() => DebugInkAge = -1f;

    // 画像は作るのに少し時間がかかるので、撃墜の瞬間に止まらないよう、はじめに作っておく
    void Start()
    {
        Brush(); Splat(); ImpactLines(); TrailBrush();
    }

    void StartInk(DarumaCharacter c, MatchVfxSettings s)
    {
        Ensure(s);
        Color pc = s.koBlastColor;
        if (s.koBlastUsePlayerColor && !m_playerColors.TryGetValue(c, out pc)) pc = DaruKingHeroCutIn.PlayerColor(c, s.koBlastColor);
        m_playerColors.Remove(c);

        Vector3 center = c.transform.position + Vector3.up * 0.7f;
        Vector3 dir = c.EliminationDirection; dir.y = 0f;
        if (dir.sqrMagnitude < 1e-4f) dir = Random.onUnitSphere; dir.y = 0f;
        dir.Normalize();

        // 叩かれた向きを画面の上の向きにする（一太刀・しぶき・頭の飛ぶ向き）
        Vector2 dir2 = Vector2.right;
        var cam = Camera.main;
        if (cam != null)
        {
            Vector3 a = cam.WorldToScreenPoint(center), b = cam.WorldToScreenPoint(center + dir);
            Vector2 d = new Vector2(b.x - a.x, -(b.y - a.y));
            if (d.sqrMagnitude > 1e-4f) dir2 = d.normalized;
        }

        var ink = new InkKo { at = center, dir2 = dir2, color = pc, seed = Random.value * 100f };
        int n = 26;
        ink.drops = new Vector2[n];
        ink.dropSize = new float[n];
        for (int i = 0; i < n; i++)
        {
            // しぶきは、叩かれた向きに多めに飛ぶ
            float ang = Mathf.Atan2(dir2.y, dir2.x) + Random.Range(-1.4f, 1.4f) * (Random.value < 0.7f ? 0.6f : 1.8f);
            ink.drops[i] = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)) * Random.Range(180f, 620f);
            ink.dropSize[i] = Random.Range(22f, 80f);
        }
        m_inks.Add(ink);

        // 頭が空の彼方へ吹っ飛ぶ・床の墨のしみ
        var baked = new List<Mesh>();
        var body = CopyLook(c, baked, out float size);
        StartCoroutine(InkWorld(body, baked, size, center, c.transform.position, dir, pc, s));

        var shaker = cam != null ? cam.GetComponent<Nakagawa.CameraShake>() : null;
        if (shaker != null && s.koBurstShake > 0f) shaker.Shake(new Nakagawa.CameraShake.ShakeSettings(s.koBurstShake * 1.2f, 0.5f));
    }

    // ---------------- 3D：吹っ飛ぶ頭・キラーン・床の墨のしみ・衝撃の輪 ----------------
    IEnumerator InkWorld(GameObject body, List<Mesh> baked, float size, Vector3 center, Vector3 feet, Vector3 dir, Color pc, MatchVfxSettings s)
    {
        if (m_splatMat == null) m_splatMat = VfxKit.Mat(Splat());

        // 床の墨のしみ（少しずつ広がって、ゆっくり消える）
        var splat = MakeQuadWith("KoInkSplat", Instantiate(m_splatMat));
        splat.transform.position = new Vector3(feet.x, feet.y + 0.03f, feet.z);
        splat.transform.rotation = Quaternion.Euler(90f, Random.Range(0f, 360f), 0f);
        var splatMat = splat.GetComponent<MeshRenderer>().sharedMaterial;
        // 衝撃の輪（地面すれすれに一気に広がる）
        var ring = MakeQuadWith("KoInkRing", Instantiate(m_ringMat));
        var ringMat = ring.GetComponent<MeshRenderer>().sharedMaterial;
        // 吹っ飛ぶ軌跡：墨の太い筆跡（黒いふち → プレイヤーの色 → 光る芯）。飛んだ道をなぞって残り、あとで細くなって消える
        var trailOuter = TrailLine("KoInkTrailOuter", VfxKit.Mat(TrailBrush()), 3070);
        var trailMid = TrailLine("KoInkTrailMid", VfxKit.Mat(TrailBrush()), 3071);
        var trailCore = TrailLine("KoInkTrailCore", VfxKit.AddMat(VfxKit.Beam, s.glowIntensity * 1.6f), 3072);
        var path = new List<Vector3>();

        // 頭が飛ぶ向き：叩かれた向きへ、少し上がりながら一直線に（画面の外まで）
        var cam = Camera.main;
        Vector3 flyDir = (dir + Vector3.up * 0.35f).normalized;
        Vector3 spinAxis = Vector3.Cross(Vector3.up, dir).normalized;
        if (spinAxis.sqrMagnitude < 0.01f) spinAxis = Vector3.right;
        const float flySpeed = 42f, maxFly = 1.2f;
        bool flying = body != null;
        float flyEnd = maxFly, trailHold = 0f;

        for (float t = 0f; t < 2.4f; t += Time.unscaledDeltaTime)
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            // 吹っ飛ぶ頭：回りながら一直線に画面の外へ
            if (flying && body != null)
            {
                body.transform.position += flyDir * flySpeed * dt * Mathf.Lerp(0.6f, 1f, Mathf.Clamp01(t / 0.1f));
                body.transform.Rotate(spinAxis, 1800f * dt, Space.World);
                path.Add(body.transform.position);
                // 頭のまわりに火花と、後ろへ散る墨のしぶき
                for (int i = 0; i < 6; i++)
                    VfxKit.Emit(m_spark, body.transform.position + Random.insideUnitSphere * 0.3f, -flyDir * Random.Range(2f, 6f) + Random.insideUnitSphere * 2f,
                        Random.Range(0.08f, 0.2f), Random.Range(0.2f, 0.4f), i % 3 == 0 ? Color.white : pc);
                for (int i = 0; i < 2; i++)
                    VfxKit.Emit(m_smoke, body.transform.position + Random.insideUnitSphere * 0.3f, Random.insideUnitSphere * 1.5f,
                        Random.Range(0.35f, 0.7f), Random.Range(0.3f, 0.6f), new Color(0.05f, 0.04f, 0.05f, 0.7f));

                // 画面の外へ出た（または時間切れ）：画面の端で墨がはじける
                Vector3 vp = cam != null ? cam.WorldToViewportPoint(body.transform.position) : Vector3.one * 2f;
                bool outside = vp.z <= 0f || vp.x < -0.03f || vp.x > 1.03f || vp.y < -0.03f || vp.y > 1.03f;
                if (outside || t >= maxFly)
                {
                    flying = false;
                    flyEnd = t;
                    if (cam != null) AddEdgeHit(cam, body.transform.position, pc);
                    CleanupFlyer(body, baked);
                    body = null;
                }
            }

            // 軌跡：頭のうしろを、太い筆の跡でなぞる（頭の所が太く、根元は細い）。飛び終わったら少し残して、細くなって消える
            if (path.Count >= 2)
            {
                if (!flying) trailHold = t - flyEnd;
                float tfade = flying ? 1f : 1f - Mathf.Clamp01((trailHold - 0.15f) / 0.45f);
                float thin = flying ? 1f : Mathf.Lerp(1f, 0.3f, Mathf.Clamp01(trailHold / 0.6f));
                SetTrail(trailOuter, path, 2.6f * thin, new Color(0.03f, 0.02f, 0.03f, 0.95f * tfade));
                SetTrail(trailMid, path, 2.0f * thin, new Color(pc.r, pc.g, pc.b, tfade));
                var lc = Color.Lerp(pc, Color.white, 0.6f);
                SetTrail(trailCore, path, 0.7f * thin, new Color(lc.r, lc.g, lc.b, tfade));
            }

            // 床の墨のしみ：一気に広がって、2 秒かけて消える
            float sp = Mathf.Clamp01(t / 0.18f);
            splat.transform.localScale = Vector3.one * Mathf.Lerp(0.6f, 3.6f, 1f - (1f - sp) * (1f - sp));
            float fade = 1f - Mathf.Clamp01((t - 1.2f) / 1f);
            var sc = Color.Lerp(pc, Color.black, 0.25f);
            splatMat.color = new Color(sc.r, sc.g, sc.b, 0.85f * fade);

            // 衝撃の輪
            float rk = t / 0.4f;
            ring.SetActive(rk < 1f);
            if (rk < 1f)
            {
                ring.transform.position = new Vector3(feet.x, feet.y + 0.08f, feet.z);
                ring.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
                ring.transform.localScale = Vector3.one * Mathf.Lerp(0.5f, 7f, 1f - (1f - rk) * (1f - rk));
                ringMat.color = new Color(1f, 1f, 1f, 0.9f * (1f - rk));
            }
            yield return null;
        }
        if (body != null) CleanupFlyer(body, baked);
        Destroy(splatMat); Destroy(splat);
        Destroy(ringMat); Destroy(ring);
        foreach (var lr in new[] { trailOuter, trailMid, trailCore }) { Destroy(lr.sharedMaterial); Destroy(lr.gameObject); }
    }

    LineRenderer TrailLine(string name, Material mat, int queue)
    {
        mat.renderQueue = queue;
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 4;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        // 根元（はじめ）は細く、頭の所は太く。途中は筆のように少しふくらむ
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 0.05f), new Keyframe(0.35f, 0.55f), new Keyframe(0.8f, 0.9f), new Keyframe(1f, 1f));
        lr.positionCount = 0;
        return lr;
    }

    static void SetTrail(LineRenderer lr, List<Vector3> path, float width, Color c)
    {
        lr.positionCount = path.Count;
        for (int i = 0; i < path.Count; i++) lr.SetPosition(i, path[i]);
        lr.widthMultiplier = width;
        var tail = c; tail.a *= 0.35f;
        lr.startColor = tail;
        lr.endColor = c;
    }

    // ---------------- 画面の端で墨がはじける（吹っ飛んだ頭が画面の外へ出た所） ----------------
    class EdgeHit { public Vector2 viewport; public Vector2 dir; public Color color; public float age; }
    readonly List<EdgeHit> m_edgeHits = new List<EdgeHit>();

    // 吹っ飛びの撃墜：やられた瞬間のインパクトのコマだけ出す
    void AddImpactOnly(Vector3 at, Color pc)
    {
        m_inks.Add(new InkKo { at = at, color = pc, seed = Random.value * 100f, impactOnly = true, dir2 = Vector2.right, drops = new Vector2[0], dropSize = new float[0] });
    }

    // 画面の端（ビューポートの点）で墨がはじける
    void AddEdgeHitVp(Vector2 vp, Color pc)
    {
        var c = new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y));
        var d = new Vector2(c.x - 0.5f, -(c.y - 0.5f));
        m_edgeHits.Add(new EdgeHit { viewport = c, dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector2.right, color = pc });
    }

    void AddEdgeHit(Camera cam, Vector3 world, Color pc)
    {
        Vector3 vp = cam.WorldToViewportPoint(world);
        if (vp.z <= 0f) { vp.x = 1f - vp.x; vp.y = 1f - vp.y; }
        var c = new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y));
        // 画面のまんなかから外へ向かう向き（はじけるしぶきの向き）
        var d = new Vector2(c.x - 0.5f, -(c.y - 0.5f));
        m_edgeHits.Add(new EdgeHit { viewport = c, dir = d.sqrMagnitude > 1e-4f ? d.normalized : Vector2.right, color = pc });
        var shaker = cam.GetComponent<Nakagawa.CameraShake>();
        if (shaker != null) shaker.Shake(new Nakagawa.CameraShake.ShakeSettings(0.6f, 0.3f));
    }

    void DrawEdgeHits(float w, float h)
    {
        for (int i = m_edgeHits.Count - 1; i >= 0; i--)
        {
            var e = m_edgeHits[i];
            e.age += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (e.age >= 0.7f) { m_edgeHits.RemoveAt(i); continue; }
            var p = new Vector2(e.viewport.x * w, (1f - e.viewport.y) * h);
            float pop = Mathf.Clamp01(e.age / 0.08f);
            float fade = 1f - Mathf.Clamp01((e.age - 0.3f) / 0.4f);
            // まんなか：大きな墨のしみ（黒 → プレイヤーの色）と光
            float s = Mathf.Lerp(120f, 520f, 1f - (1f - pop) * (1f - pop));
            GUI.color = new Color(0.03f, 0.02f, 0.03f, 0.9f * fade);
            GUI.DrawTexture(new Rect(p.x - s * 0.55f, p.y - s * 0.55f, s * 1.1f, s * 1.1f), Splat());
            GUI.color = new Color(e.color.r, e.color.g, e.color.b, fade);
            GUI.DrawTexture(new Rect(p.x - s * 0.45f, p.y - s * 0.45f, s * 0.9f, s * 0.9f), Splat());
            var lc = Color.Lerp(e.color, Color.white, 0.7f);
            GUI.color = new Color(lc.r, lc.g, lc.b, 0.9f * fade * (1f - pop * 0.5f));
            GUI.DrawTexture(new Rect(p.x - s * 0.3f, p.y - s * 0.3f, s * 0.6f, s * 0.6f), VfxKit.SoftDot);
            // 画面の内側へ向かって、太い筆の跡が3本はじける
            float baseAng = Mathf.Atan2(-e.dir.y, -e.dir.x) * Mathf.Rad2Deg;
            for (int k = 0; k < 3; k++)
            {
                float ang = baseAng + (k - 1) * 28f;
                float len = Mathf.Lerp(80f, 460f - k * 60f, pop);
                Matrix4x4 m0 = GUI.matrix;
                GUIUtility.RotateAroundPivot(ang, p * GUI.matrix.m00);
                GUI.color = new Color(0.03f, 0.02f, 0.03f, 0.9f * fade);
                GUI.DrawTexture(new Rect(p.x, p.y - 30f, len, 60f), Brush());
                GUI.color = new Color(e.color.r, e.color.g, e.color.b, fade);
                GUI.DrawTexture(new Rect(p.x + 6f, p.y - 22f, len - 12f, 44f), Brush());
                GUI.matrix = m0;
            }
        }
    }

    GameObject MakeQuadWith(string name, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        var r = go.GetComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    // ---------------- 2D：インパクトのコマ・墨の一閃・しぶき・「撃墜」の筆文字 ----------------
    void OnGUI()
    {
        if ((m_inks.Count == 0 && m_edgeHits.Count == 0) || Event.current.type != EventType.Repaint) return;
        var cam = Camera.main;
        if (cam == null) return;
        var s = MatchVfxSettings.Current;
        GUI.depth = -1500;
        var oldColor = GUI.color;
        var oldMatrix = GUI.matrix;
        float scale = Mathf.Max(0.4f, Screen.height / 1080f);
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
        float w = Screen.width / scale, h = Screen.height / scale;

        for (int i = m_inks.Count - 1; i >= 0; i--)
        {
            var k = m_inks[i];
            if (DebugInkAge >= 0f) k.age = DebugInkAge;
            else k.age += Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            if (k.age >= InkTime && DebugInkAge < 0f) { m_inks.RemoveAt(i); continue; }
            Vector3 sp = cam.WorldToScreenPoint(k.at);
            if (sp.z <= 0f) continue;
            var p = new Vector2(sp.x / scale, h - sp.y / scale);
            DrawImpactFrames(k, p, w, h, s);
            if (k.impactOnly) continue;
            DrawSlash(k, p);
            DrawDrops(k, p);
        }
        DrawEdgeHits(w, h);
        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
    }

    // インパクトのコマ：0〜0.05 秒は黒地に白い集中線、0.05〜0.1 秒は白地に黒い集中線
    void DrawImpactFrames(InkKo k, Vector2 p, float w, float h, MatchVfxSettings s)
    {
        if (!s.koInkImpactFrames || k.age >= 0.1f) return;
        bool first = k.age < 0.05f;
        GUI.color = first ? new Color(0f, 0f, 0f, 0.92f) : new Color(1f, 1f, 1f, 0.85f);
        GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        // 集中線の画像が、やられた所から一番遠い画面の角まで届く大きさ（線は画像の外側にあるので、真ん中は空く）
        float far = Mathf.Max(Mathf.Max(p.magnitude, (new Vector2(w, 0f) - p).magnitude), Mathf.Max((new Vector2(0f, h) - p).magnitude, (new Vector2(w, h) - p).magnitude));
        GUI.color = first ? Color.white : Color.black;
        // 円の中に収まる集中線（円の半径＝一番遠い画面の角まで。四角い画像の角で線が切れて見えないように）
        float size = far * 2.05f;
        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(k.seed * 37f % 360f, p * GUI.matrix.m00);
        GUI.DrawTexture(new Rect(p.x - size * 0.5f, p.y - size * 0.5f, size, size), ImpactLines());
        GUI.matrix = m0;
        // 真ん中に、プレイヤーの色のはじける光
        GUI.color = new Color(k.color.r, k.color.g, k.color.b, first ? 1f : 0.6f);
        float c = first ? 260f : 380f;
        GUI.DrawTexture(new Rect(p.x - c * 0.5f, p.y - c * 0.5f, c, c), VfxKit.SoftDot);
    }

    // 墨の一閃：叩かれた向きに沿って、やられた所を太い筆が横切る。黒いふち → プレイヤーの色 → 白っぽい芯
    void DrawSlash(InkKo k, Vector2 p)
    {
        float t = k.age - 0.06f;
        if (t < 0f) return;
        float grow = Mathf.Clamp01(t / 0.09f);
        float fade = 1f - Mathf.Clamp01((k.age - 0.6f) / 0.4f);
        if (fade <= 0f) return;
        float len = 900f, thick = 150f;
        float ang = Mathf.Atan2(k.dir2.y, k.dir2.x) * Mathf.Rad2Deg;
        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(ang, p * GUI.matrix.m00);
        // 先端が伸びていく（左から右へ描く。まだ描いていない所は切り取る）
        float shown = len * grow;
        float x0 = p.x - len + 60f;   // やられた所で終わる（そこから先は、吹っ飛ぶ軌跡の筆跡が続く）
        float squeeze = Mathf.Lerp(1f, 0.55f, Mathf.Clamp01((k.age - 0.3f) / 0.6f));   // だんだん細くなって消える
        GUI.BeginGroup(new Rect(x0, p.y - thick, shown, thick * 2f));
        var outer = new Rect(0f, thick - thick * 0.62f * squeeze, len, thick * 1.24f * squeeze);
        var mid = new Rect(10f, thick - thick * 0.5f * squeeze, len - 20f, thick * 1.0f * squeeze);
        var core = new Rect(40f, thick - thick * 0.16f * squeeze, len - 80f, thick * 0.32f * squeeze);
        GUI.color = new Color(0.03f, 0.02f, 0.03f, 0.95f * fade);
        GUI.DrawTexture(outer, Brush());
        GUI.color = new Color(k.color.r, k.color.g, k.color.b, fade);
        GUI.DrawTexture(mid, Brush());
        var light = Color.Lerp(k.color, Color.white, 0.65f);
        GUI.color = new Color(light.r, light.g, light.b, 0.9f * fade);
        GUI.DrawTexture(core, Brush());
        GUI.EndGroup();
        GUI.matrix = m0;
    }

    // 墨のしぶき：一閃と同時に飛び散って、少し落ちながら消える
    void DrawDrops(InkKo k, Vector2 p)
    {
        float t = k.age - 0.08f;
        if (t < 0f) return;
        float fade = 1f - Mathf.Clamp01((k.age - 0.45f) / 0.5f);
        if (fade <= 0f) return;
        float travel = 1f - Mathf.Exp(-t * 7f);
        for (int i = 0; i < k.drops.Length; i++)
        {
            var d = p + k.drops[i] * travel + Vector2.up * 260f * t * t;
            float sz = k.dropSize[i] * (1f - 0.3f * travel);
            GUI.color = new Color(0.03f, 0.02f, 0.03f, 0.9f * fade);
            GUI.DrawTexture(new Rect(d.x - sz * 0.6f, d.y - sz * 0.6f, sz * 1.2f, sz * 1.2f), Splat());
            GUI.color = new Color(k.color.r, k.color.g, k.color.b, fade);
            GUI.DrawTexture(new Rect(d.x - sz * 0.45f, d.y - sz * 0.45f, sz * 0.9f, sz * 0.9f), Splat());
        }
    }

    // ---------------- 画像（その場で作る） ----------------
    // 筆の一太刀：横長。入りは細く、まんなかで太く、抜きはかすれて細くなる。ふちはギザギザ、中にかすれの筋
    static Texture2D Brush()
    {
        if (s_brush != null) return s_brush;
        const int W = 512, H = 96;
        s_brush = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KoInkBrush" };
        var px = new Color[W * H];
        var rand = new System.Random(11);
        var streak = new float[H];
        for (int y = 0; y < H; y++) streak[y] = (float)rand.NextDouble();
        for (int x = 0; x < W; x++)
        {
            float u = x / (W - 1f);
            float body = Mathf.Sin(Mathf.Pow(u, 0.7f) * Mathf.PI);                    // 入り細く・まんなか太く・抜き細く
            float edge = 0.025f * Mathf.Sin(u * 151f) + 0.018f * Mathf.Sin(u * 317f + 1.3f);   // ふちのギザギザ（細かく）
            float half = Mathf.Clamp01(body * 0.95f + edge) * 0.5f;
            for (int y = 0; y < H; y++)
            {
                float v = Mathf.Abs(y / (H - 1f) - 0.5f);
                float a = Mathf.Clamp01((half - v) / 0.03f);
                // 抜き（右側）ほどかすれる：筋ごとに切れる
                float dry = Mathf.Clamp01((u - 0.55f) / 0.45f);
                if (streak[y] < dry * 0.75f) a *= Mathf.Clamp01((streak[y] - dry * 0.5f) * 6f);
                px[y * W + x] = new Color(1f, 1f, 1f, a);
            }
        }
        s_brush.SetPixels(px);
        s_brush.Apply();
        return s_brush;
    }

    // 墨のしみ・しぶき：まるいかたまりに、ふちのでこぼこと小さな飛び散り
    static Texture2D Splat()
    {
        if (s_splat != null) return s_splat;
        const int n = 128;
        s_splat = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KoInkSplat" };
        var px = new Color[n * n];
        var rand = new System.Random(5);
        var blobs = new Vector3[9];
        for (int i = 0; i < blobs.Length; i++)
        {
            float a = (float)rand.NextDouble() * Mathf.PI * 2f, r = 0.55f + (float)rand.NextDouble() * 0.35f;
            blobs[i] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0.04f + (float)rand.NextDouble() * 0.08f);
        }
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float ang = Mathf.Atan2(v, u);
                float rad = 0.5f + 0.07f * Mathf.Sin(ang * 5f + 0.7f) + 0.05f * Mathf.Sin(ang * 11f);
                float d = Mathf.Sqrt(u * u + v * v);
                float a = Mathf.Clamp01((rad - d) / 0.04f);
                foreach (var b in blobs)
                {
                    float bd = Mathf.Sqrt((u - b.x) * (u - b.x) + (v - b.y) * (v - b.y));
                    a = Mathf.Max(a, Mathf.Clamp01((b.z - bd) / 0.02f));
                }
                px[y * n + x] = new Color(1f, 1f, 1f, a);
            }
        s_splat.SetPixels(px);
        s_splat.Apply();
        return s_splat;
    }

    // 吹っ飛ぶ軌跡の筆跡（線の長さ方向が u。根元＝u 0 はかすれて切れ切れ、頭＝u 1 はべったり。幅方向のふちはギザギザ）
    static Texture2D s_trailBrush;
    static Texture2D TrailBrush()
    {
        if (s_trailBrush != null) return s_trailBrush;
        const int W = 256, H = 64;
        s_trailBrush = new Texture2D(W, H, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KoInkTrailBrush" };
        var px = new Color[W * H];
        var rand = new System.Random(31);
        var streak = new float[H];
        for (int y = 0; y < H; y++) streak[y] = (float)rand.NextDouble();
        for (int x = 0; x < W; x++)
        {
            float u = x / (W - 1f);
            float edge = 0.04f * Mathf.Sin(u * 97f) + 0.03f * Mathf.Sin(u * 211f + 0.7f);
            float half = 0.44f + edge;
            for (int y = 0; y < H; y++)
            {
                float v = Mathf.Abs(y / (H - 1f) - 0.5f);
                float a = Mathf.Clamp01((half - v) / 0.04f);
                float dry = Mathf.Clamp01((0.45f - u) / 0.45f);        // 根元ほどかすれる
                if (streak[y] < dry * 0.8f) a *= Mathf.Clamp01((streak[y] - dry * 0.55f) * 5f);
                px[y * W + x] = new Color(1f, 1f, 1f, a);
            }
        }
        s_trailBrush.SetPixels(px);
        s_trailBrush.Apply();
        return s_trailBrush;
    }

    // インパクトのコマの集中線：まんなかは空いて、外へ向かって太くなる線。円の外には描かない
    static Texture2D s_impact;
    static Texture2D ImpactLines()
    {
        if (s_impact != null) return s_impact;
        const int n = 384, count = 100;
        s_impact = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KoInkImpactLines" };
        var rand = new System.Random(23);
        var angle = new float[count];
        var width = new float[count];
        var start = new float[count];
        for (int i = 0; i < count; i++)
        {
            angle[i] = (float)rand.NextDouble() * 360f;
            width[i] = 0.4f + (float)rand.NextDouble() * 1.6f;     // 度
            start[i] = 0.12f + (float)rand.NextDouble() * 0.3f;    // 線の始まり（まんなかからの割合）
        }
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                var v = new Vector2(x + 0.5f - n * 0.5f, y + 0.5f - n * 0.5f) / (n * 0.5f);
                float r = v.magnitude;
                float a = 0f;
                if (r < 1f)
                {
                    float ang = Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;
                    for (int i = 0; i < count; i++)
                    {
                        if (r < start[i]) continue;
                        float w = width[i] * (0.3f + r);                    // 外へ行くほど太く
                        float da = ang - angle[i];                          // 角度の差（DeltaAngle は重いので、ここで -180〜180 に直す）
                        if (da < -180f) da += 360f;
                        if (da < 0f) da = -da;
                        if (da < w) a = Mathf.Max(a, (1f - da / w) * Mathf.Clamp01((r - start[i]) * 6f));
                    }
                    a *= Mathf.Clamp01((1f - r) / 0.04f);                    // 円のふちで消す
                }
                px[y * n + x] = new Color(1f, 1f, 1f, a);
            }
        s_impact.SetPixels(px);
        s_impact.Apply();
        return s_impact;
    }

    // 星（キラーン）：細い十字の光＋斜めの短い光＋まんなかの光
    static Texture2D Star()
    {
        if (s_star != null) return s_star;
        const int n = 128;
        s_star = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "KoInkStar" };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                float u = (x + 0.5f) / n * 2f - 1f, v = (y + 0.5f) / n * 2f - 1f;
                float cross = Mathf.Max(Mathf.Clamp01(1f - Mathf.Abs(u) / 0.035f) * Mathf.Clamp01(1f - Mathf.Abs(v)),
                                        Mathf.Clamp01(1f - Mathf.Abs(v) / 0.035f) * Mathf.Clamp01(1f - Mathf.Abs(u)));
                float du = (u + v) * 0.7071f, dv = (u - v) * 0.7071f;
                float diag = Mathf.Max(Mathf.Clamp01(1f - Mathf.Abs(du) / 0.03f) * Mathf.Clamp01(1f - Mathf.Abs(dv) / 0.45f),
                                       Mathf.Clamp01(1f - Mathf.Abs(dv) / 0.03f) * Mathf.Clamp01(1f - Mathf.Abs(du) / 0.45f));
                float core = Mathf.Clamp01(1f - Mathf.Sqrt(u * u + v * v) / 0.25f);
                float a = Mathf.Clamp01(Mathf.Max(cross, Mathf.Max(diag * 0.7f, core * core)));
                px[y * n + x] = new Color(1f, 1f, 1f, a);
            }
        s_star.SetPixels(px);
        s_star.Apply();
        return s_star;
    }
}