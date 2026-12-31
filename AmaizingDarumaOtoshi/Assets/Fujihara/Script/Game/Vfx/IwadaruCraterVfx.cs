using UnityEngine;
using UnityEngine.Rendering;

// いわだるの必殺技「巨岩墜落」の跡（IwadaruMeteorVfx が着地の瞬間に出す）
//  ・床：板が砕け、割れ目の奥に溶岩が見える。数秒で冷えて黒くなり、最後に消える（シェーダー Fujihara/IwaBrokenGround）
//  ・まわり：めくれ上がった岩の板が、外へ傾いて突き出る（低いので、キャラは隠れない。当たり判定は無い）
//  ・冷えるまでの間、火の粉と薄い煙が立ちのぼる
// ゆるべさんの元の跡（クレーター・亀裂・焦げ）は、同じフレームのうちに片付ける（HideOriginal）
public class IwadaruCraterVfx : MonoBehaviour
{
    const float Extent = 1.4f;          // 板の大きさ（当たりの半径に対する割合。亀裂が外へはみ出す分）
    const int SlabCount = 13;
    const float FadeTime = 1.8f;        // 消えるのにかける時間（秒）

    static readonly int SeedId = Shader.PropertyToID("_Seed"), GrowId = Shader.PropertyToID("_Grow"),
                        HeatId = Shader.PropertyToID("_Heat"), FadeId = Shader.PropertyToID("_Fade");
    static readonly Color Ember = new Color(1f, 0.5f, 0.12f);

    static Mesh s_ground;
    static Mesh[] s_slabs;

    Material m_groundMat, m_slabMat;
    Transform[] m_slabs;
    Vector3[] m_slabHome;
    float[] m_slabDelay, m_slabHeight;
    ParticleSystem m_embers, m_smoke;
    float m_radius, m_life, m_age, m_emberAcc, m_smokeAcc, m_floorCheck;
    bool[] m_slabFalling;               // 足元の床が無くなって落ちている板
    float[] m_slabFallSpeed, m_slabFall;

    // center：着地した床の位置 / radius：即死の範囲 / life：残る時間（秒）
    public static void Spawn(Transform parent, Vector3 center, float radius, float life, ParticleSystem embers, ParticleSystem smoke)
    {
        var shader = Shader.Find("Fujihara/IwaBrokenGround");
        if (shader == null) return;
        var go = new GameObject("IwaBrokenGround");
        go.transform.SetParent(parent, false);
        go.transform.position = center;
        go.AddComponent<IwadaruCraterVfx>().Build(shader, radius, life, embers, smoke);
    }

    // 元の跡を片付ける。着地したフレームに呼ぶ（1コマも映らないように、消える前に隠す）
    public static void HideOriginal(Vector3 center)
    {
        foreach (var c in FindObjectsByType<Yurube.IwaCraterEffect>()) if (Near(c.transform.position, center)) Remove(c.gameObject);
        // 亀裂と焦げは、置き場所ではなく形の方に位置が入っている
        foreach (var c in FindObjectsByType<Yurube.IwaGroundCracks>())
        {
            var r = c.GetComponentInChildren<Renderer>();
            if (r == null || (r.bounds.center - center).magnitude < 12f) Remove(c.gameObject);
        }
        foreach (var s in FindObjectsByType<Yurube.GroundScorch>())
        {
            var f = s.GetComponent<MeshFilter>();
            if (s.name == "GroundScorchCircle" && f != null && f.sharedMesh != null && Near(f.sharedMesh.bounds.center, center)) Remove(s.gameObject);
        }
    }

    static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < 0.25f;

    static void Remove(GameObject go)
    {
        go.SetActive(false);
        Destroy(go);
    }

    void Build(Shader shader, float radius, float life, ParticleSystem embers, ParticleSystem smoke)
    {
        m_radius = Mathf.Max(0.5f, radius);
        m_life = Mathf.Max(FadeTime + 0.5f, life);
        m_embers = embers;
        m_smoke = smoke;

        m_groundMat = new Material(shader);
        m_groundMat.SetFloat(SeedId, Random.Range(0f, 50f));
        var ground = Part("Ground", GroundMesh(), m_groundMat, false);
        ground.localPosition = Vector3.up * 0.06f;   // 床の模様・薄い床の飾りより上
        ground.localScale = new Vector3(m_radius, 1f, m_radius);

        m_slabMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
        m_slabMat.SetColor("_BaseColor", new Color(0.30f, 0.27f, 0.25f));
        m_slabMat.SetFloat("_Smoothness", 0.05f);
        m_slabs = new Transform[SlabCount];
        m_slabHome = new Vector3[SlabCount];
        m_slabDelay = new float[SlabCount];
        m_slabHeight = new float[SlabCount];
        m_slabFalling = new bool[SlabCount];
        m_slabFallSpeed = new float[SlabCount];
        m_slabFall = new float[SlabCount];
        for (int i = 0; i < SlabCount; i++)
        {
            float ang = (i + Random.Range(-0.35f, 0.35f)) / SlabCount * Mathf.PI * 2f;
            float dist = m_radius * Random.Range(0.5f, 0.86f);
            var dir = new Vector3(Mathf.Sin(ang), 0f, Mathf.Cos(ang));
            // 床の無い所・段差の上には出さない
            if (!HasFloor(dir * dist, 0.15f)) continue;
            var slab = Part("Slab", SlabMesh(i), m_slabMat, true);
            float size = Random.Range(0.55f, 1f) * Mathf.Clamp(m_radius / 4.5f, 0.6f, 1.3f);
            // 外側へめくれ上がるように傾ける
            slab.localRotation = Quaternion.LookRotation(dir) * Quaternion.Euler(Random.Range(-38f, -20f), Random.Range(-25f, 25f), Random.Range(-10f, 10f));
            slab.localScale = Vector3.one * size;
            m_slabs[i] = slab;
            m_slabHome[i] = dir * dist;
            m_slabHeight[i] = size;
            m_slabDelay[i] = dist / m_radius * 0.08f;
        }
        Apply();
    }

    static readonly RaycastHit[] s_hits = new RaycastHit[16];

    // その場所に、着地した床と同じ高さの床があるか（キャラ・積み木は床に数えない）
    bool HasFloor(Vector3 offset, float tolerance)
    {
        int n = Physics.RaycastNonAlloc(transform.position + offset + Vector3.up * 0.6f, Vector3.down, s_hits, 0.6f + tolerance, ~0, QueryTriggerInteraction.Ignore);
        for (int i = 0; i < n; i++)
        {
            if (s_hits[i].point.y > transform.position.y + tolerance) continue;
            if (s_hits[i].collider.GetComponentInParent<Nakahira.DarumaCharacter>() != null || s_hits[i].collider.GetComponentInParent<Nakahira.TumikiBlock>() != null) continue;
            return true;
        }
        return false;
    }

    // 床が割れて落ちる・動くステージで、板だけ宙に残らないように、床が無くなった板は落とす
    void DropSlabs()
    {
        if ((m_floorCheck -= Time.deltaTime) <= 0f)
        {
            m_floorCheck = 0.15f;
            for (int i = 0; i < m_slabs.Length; i++)
                if (m_slabs[i] != null && !m_slabFalling[i] && !HasFloor(m_slabHome[i], 0.3f)) m_slabFalling[i] = true;
        }
        for (int i = 0; i < m_slabs.Length; i++)
        {
            if (!m_slabFalling[i] || m_slabs[i] == null) continue;
            m_slabFallSpeed[i] += 20f * Time.deltaTime;
            m_slabFall[i] += m_slabFallSpeed[i] * Time.deltaTime;
            if (m_slabFall[i] > 12f) m_slabs[i].gameObject.SetActive(false);
        }
    }

    Transform Part(string name, Mesh mesh, Material mat, bool shadow)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = mat;
        r.shadowCastingMode = shadow ? ShadowCastingMode.On : ShadowCastingMode.Off;
        r.receiveShadows = shadow;
        return go.transform;
    }

    void Update()
    {
        m_age += Time.deltaTime;
        if (m_age >= m_life) { Destroy(gameObject); return; }
        DropSlabs();
        Apply();
        EmitHeat();
    }

    // 溶岩の熱さ：着地の瞬間は白熱し、4秒ほどで冷えて、奥がわずかに赤いだけになる（いつまでも危なそうに見えないように）
    float Heat => Mathf.Lerp(1f, 0.16f, Mathf.SmoothStep(0f, 1f, (m_age - 0.3f) / 4f));

    void Apply()
    {
        float grow = Mathf.Clamp01(m_age / 0.16f);
        m_groundMat.SetFloat(GrowId, 0.3f + 0.7f * (1f - (1f - grow) * (1f - grow)));
        m_groundMat.SetFloat(HeatId, Heat);
        float fade = Mathf.Clamp01((m_life - m_age) / FadeTime);
        m_groundMat.SetFloat(FadeId, fade);

        for (int i = 0; i < m_slabs.Length; i++)
        {
            if (m_slabs[i] == null) continue;
            // 勢いよく突き出て、少し戻る。最後は床へ沈む
            float u = Mathf.Clamp01((m_age - m_slabDelay[i]) / 0.18f);
            float up = 1f - (1f - u) * (1f - u) + 0.35f * Mathf.Sin(u * Mathf.PI);
            float y = Mathf.LerpUnclamped(-0.9f, 0f, up) - (1f - fade) * 0.9f;
            m_slabs[i].localPosition = m_slabHome[i] + Vector3.up * (y * m_slabHeight[i] - m_slabFall[i]);
        }
    }

    void EmitHeat()
    {
        float hot = Mathf.InverseLerp(0.25f, 1f, Heat);
        if (hot <= 0f) return;
        m_emberAcc += Time.deltaTime * 32f * hot;
        while (m_emberAcc >= 1f)
        {
            m_emberAcc -= 1f;
            var p = Random.insideUnitCircle * m_radius * 0.6f;
            VfxKit.Emit(m_embers, transform.position + new Vector3(p.x, 0.1f, p.y), Vector3.up * Random.Range(0.8f, 2.4f), Random.Range(0.04f, 0.09f), Random.Range(0.5f, 1.1f), Ember);
        }
        m_smokeAcc += Time.deltaTime * 7f * hot;
        while (m_smokeAcc >= 1f)
        {
            m_smokeAcc -= 1f;
            var p = Random.insideUnitCircle * m_radius * 0.35f;
            VfxKit.Emit(m_smoke, transform.position + new Vector3(p.x, 0.15f, p.y), Vector3.up * Random.Range(0.5f, 1f), Random.Range(0.4f, 0.8f), Random.Range(0.9f, 1.4f),
                new Color(0.16f, 0.14f, 0.13f, 0.22f));
        }
    }

    void OnDestroy()
    {
        if (m_groundMat != null) Destroy(m_groundMat);
        if (m_slabMat != null) Destroy(m_slabMat);
    }

    // ---------------- 形（1回だけ作って使い回す） ----------------
    // 先に作っておく（AssetPreloader から）
    public static void Warmup()
    {
        Shader.Find("Fujihara/IwaBrokenGround");
        GroundMesh();
        SlabMesh(0);
    }

    // 床に寝かせた板。uv は、当たりの半径を 1 とした中心からの位置
    static Mesh GroundMesh()
    {
        if (s_ground != null) return s_ground;
        const float e = Extent;
        s_ground = new Mesh { name = "IwaBrokenGround" };
        s_ground.vertices = new[] { new Vector3(-e, 0f, -e), new Vector3(-e, 0f, e), new Vector3(e, 0f, e), new Vector3(e, 0f, -e) };
        s_ground.uv = new[] { new Vector2(-e, -e), new Vector2(-e, e), new Vector2(e, e), new Vector2(e, -e) };
        s_ground.triangles = new[] { 0, 1, 2, 0, 2, 3 };
        s_ground.RecalculateNormals();
        s_ground.RecalculateBounds();
        return s_ground;
    }

    // 割れた床板：ふちがいびつな、厚みのある板（面ごとに陰がはっきり出るよう、頂点を分ける）
    static Mesh SlabMesh(int index)
    {
        const int kinds = 5;
        // 再生を止めると形は消えるので、消えていたら作り直す
        if (s_slabs == null || s_slabs[0] == null)
        {
            s_slabs = new Mesh[kinds];
            for (int k = 0; k < kinds; k++) s_slabs[k] = MakeSlab(new System.Random(31 + k * 7));
        }
        return s_slabs[index % kinds];
    }

    static Mesh MakeSlab(System.Random rand)
    {
        float R(float a, float b) => a + (float)rand.NextDouble() * (b - a);
        int n = rand.Next(5, 7);
        var top = new Vector3[n];
        var bottom = new Vector3[n];
        for (int i = 0; i < n; i++)
        {
            float a = (i + R(-0.3f, 0.3f)) / n * Mathf.PI * 2f;
            var d = new Vector3(Mathf.Sin(a) * R(0.45f, 0.7f), 0f, Mathf.Cos(a) * R(0.4f, 0.6f));
            top[i] = d * 0.88f + Vector3.up * R(0.10f, 0.17f);
            bottom[i] = d + Vector3.down * R(0.12f, 0.25f);
        }
        var v = new System.Collections.Generic.List<Vector3>();
        void Tri(Vector3 a, Vector3 b, Vector3 c) { v.Add(a); v.Add(b); v.Add(c); }
        var mid = Vector3.up * 0.15f;
        for (int i = 0; i < n; i++)
        {
            int j = (i + 1) % n;
            Tri(mid, top[i], top[j]);
            Tri(top[i], bottom[i], bottom[j]);
            Tri(top[i], bottom[j], top[j]);
        }
        var t = new int[v.Count];
        for (int i = 0; i < t.Length; i++) t[i] = i;
        var mesh = new Mesh { name = "IwaSlab" };
        mesh.SetVertices(v);
        mesh.triangles = t;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }
}
