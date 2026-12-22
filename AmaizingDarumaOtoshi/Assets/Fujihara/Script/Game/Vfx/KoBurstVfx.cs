using System.Collections;
using System.Collections.Generic;
using Nakahira;
using UnityEngine;
using UnityEngine.Rendering;

// 11. 撃墜の爆発（ふつうの撃墜）
//    カメラが寄るのは試合が決まる撃墜だけにしたので（中川さんの EliminationCinematic）、
//    それ以外の撃墜でも「どこで誰がやられたか」がひと目で分かるよう、やられた場所でエフェクトを出す。
//    即死の大爆発（KillExplosionVfx）ほど派手にはしない：溜めなし・画面の色は変えない・短い。
//    ・撃墜の瞬間に画面全体を一瞬止める（ヒットストップ。中平さんの TimeStop を使うので、ほかの時間を止める演出と重なっても大丈夫）
//    ・やられた場所をしばらく画面に収めて、カメラがすぐに残りの人へ寄り直さないようにする
//    見た目はインスペクターで切り替える（設定 koBurstStyle）：
//    【爆発】  白っぽい光 → 橙の火の玉・2重の衝撃波・床の輪 → 太い火花・炎のかたまり・火柱・煙
//    【稲妻】  白く光る芯・赤いにじみ・黒いふちの3枚重ねの稲妻が、細かくギザギザに枝分かれしながら四方へ走り、
//              激しく形を変えて点滅する（ビリビリ）。真ん中のまわりにも小さな放電がはう
//    【衝撃波】真ん中が黒く、外へ向かって暗い赤のトゲと明るい光の筋が放射状に飛び出し（漫画の衝撃のコマのような絵）、
//              黒いふち付きの衝撃波の前線と、床の輪が広がる
//    【稲妻と衝撃波】上の2つをいっしょに
//    【黒煙】  黒い煙のかたまりが一気にふくらみ、その中から炎がのぞく。床には焦げ跡が少し残る
//    どれも細かい粒は少なくして、大きなかたまりで見せる（粉っぽく浮いて見えないように）
//    即死の大爆発が出る撃墜では出さない（重ならないように）。スロー中も同じ速さで動くよう、実時間で動かす
//    【吹っ飛び】やられたキャラが回りながら場外へ吹っ飛び、画面の端から光の柱が立つ（KoBurstVfx.Fly.cs）
public partial class KoBurstVfx : MonoBehaviour
{
    ParticleSystem m_spark, m_fire, m_smoke, m_blackSmoke, m_innerFire;
    Material m_glowMat, m_ringMat, m_darkRingMat, m_scorchMat;
    Nakagawa.EliminationCinematic m_cinematic;

    void OnEnable() => DarumaCharacter.AnyEliminated += OnEliminated;
    void OnDisable()
    {
        DarumaCharacter.AnyEliminated -= OnEliminated;
        // 止めている途中で消えたときも、時間を止めたままにしない
        foreach (var owner in m_stopOwners) TimeStop.End(owner);
        m_stopOwners.Clear();
    }

    // いま時間を止めている自分の演出（TimeStop の目印）
    readonly System.Collections.Generic.List<object> m_stopOwners = new System.Collections.Generic.List<object>();

    void OnEliminated(DarumaCharacter c)
    {
        var s = MatchVfxSettings.Current;
        if (c == null) return;
        bool fall = c.EliminationCause == EliminationCause.Fall;
        // 撃墜の瞬間に画面全体を一瞬止める（止めてよいかは、自分で止め始める前に決めておく）
        bool canStop = CanHitStop();
        if (s.koHitStop && s.koHitStopTime > 0f && canStop) StartCoroutine(HitStop(s.koHitStopTime, s.koHitStopScale));
        // カメラがすぐに残りの人へ寄り直さないよう、やられた場所をしばらく画面に収めておく
        if (s.koCameraHold && s.koCameraHoldTime > 0f) StartCoroutine(HoldCamera(fall ? c.EliminationPosition : c.transform.position, s.koCameraHoldTime));
        if (!s.koBurst) return;
        if (fall && !s.koBurstOnFall) return;
        // 吹っ飛び：キャラはこの直後に消されるので、いま（同じフレームのうちに）見た目を写し取って飛ばす。奈落に落ちたときは飛ばさない
        if (s.koBurstStyle == MatchVfxSettings.KoBurstStyle.吹っ飛び)
        {
            if (!fall) StartFly(c, s, canStop);
            return;
        }
        // 墨と筆：キャラはこの直後に消されるので、いま見た目を写し取る（KoBurstVfx.Ink.cs）。奈落に落ちたときは出さない
        if (s.koBurstStyle == MatchVfxSettings.KoBurstStyle.墨と筆)
        {
            if (!fall && !ReferenceEquals(KillExplosionVfx.LastBigKill, c)) StartInk(c, s);
            return;
        }
        Vector3 at =(fall ? c.EliminationPosition : c.transform.position) + Vector3.up * 0.7f;
        StartCoroutine(Burst(c, at));
    }

    // ヒットストップをかけてよいか。
    // 試合が決まる撃墜のスロー（EliminationCinematic）・必殺技のカットインなど、ほかの演出が時間を変えているときは止めない
    bool CanHitStop()
    {
        if (Time.timeScale <= 0f || TimeStop.IsActive) return false;
        if (m_cinematic == null) m_cinematic = FindAnyObjectByType<Nakagawa.EliminationCinematic>();
        if (m_cinematic != null && m_cinematic.IsPlaying) return false;
        return true;
    }

    // 画面全体を一瞬止める（実時間で数える）。止めた人ごとに別の目印で TimeStop に頼むので、同時の撃墜が重なってもよい
    IEnumerator HitStop(float seconds, float scale)
    {
        var owner = new object();
        m_stopOwners.Add(owner);
        TimeStop.Begin(owner, scale);
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime) yield return null;
        TimeStop.End(owner);
        m_stopOwners.Remove(owner);
    }

    // やられた場所に、試合のカメラ（中川さんの MatchCamera）が「プレイヤーと同じように画面に収める目印」を置いておき、時間がたったら消す。
    // 目印が消えると、カメラはいつもどおりなめらかに残りの人へ寄り直す（実時間で数えるので、スロー中も同じ長さ）
    IEnumerator HoldCamera(Vector3 position, float seconds)
    {
        var go = new GameObject("KoCameraHold");
        go.transform.SetParent(transform, false);
        go.transform.position = position;
        go.AddComponent<Nakagawa.CameraFocusTarget>();
        for (float t = 0f; t < seconds; t += Time.unscaledDeltaTime) yield return null;
        Destroy(go);
    }

    void Ensure(MatchVfxSettings s)
    {
        if (m_spark == null) m_spark = VfxKit.CreateSystem("KoSpark", transform, true, VfxKit.SoftDot, 800, 0.4f, 0.6f, true, 0.035f, s.glowIntensity);
        if (m_fire == null) m_fire = VfxKit.CreateSystem("KoFire", transform, true, VfxKit.SoftDot, 300, 1.8f, -0.05f, true, 0f, s.glowIntensity);
        if (m_smoke == null) m_smoke = VfxKit.CreateSystem("KoSmoke", transform, false, VfxKit.SoftDot, 200, 2.4f, -0.04f, true);
        // 黒煙：ふつうに重ねる（暗い色を出すため）。その上に、中からのぞく炎を光らせて重ねる（描く順を後にする）
        if (m_blackSmoke == null) m_blackSmoke = VfxKit.CreateSystem("KoBlackSmoke", transform, false, VfxKit.SoftDot, 300, 1.9f, -0.03f, true);
        if (m_innerFire == null)
        {
            m_innerFire = VfxKit.CreateSystem("KoInnerFire", transform, true, VfxKit.SoftDot, 200, 1.4f, -0.05f, true, 0f, s.glowIntensity);
            m_innerFire.GetComponent<ParticleSystemRenderer>().sharedMaterial.renderQueue = 3100;
        }
        // 光の玉・輪は、床や積み木にめり込んで隠れないよう、いつも手前に描く
        if (m_glowMat == null) { m_glowMat = VfxKit.AddMat(VfxKit.SoftDot, s.glowIntensity); m_glowMat.SetFloat("_ZTest", (float)CompareFunction.Always); }
        if (m_ringMat == null) { m_ringMat = VfxKit.AddMat(VfxKit.Ring, s.glowIntensity); m_ringMat.SetFloat("_ZTest", (float)CompareFunction.Always); }
        if (m_darkRingMat == null) m_darkRingMat = VfxKit.Mat(VfxKit.Ring);
        if (m_scorchMat == null) m_scorchMat = VfxKit.Mat(VfxKit.SoftDot);
        EnsureElectric(s);
    }

    IEnumerator Burst(DarumaCharacter victim, Vector3 at)
    {
        // 同じフレームで即死の大爆発が決まるかを待ってから出す（大爆発のほうが先に呼ばれるとは限らないので、1フレーム待つ）
        yield return null;
        if (ReferenceEquals(KillExplosionVfx.LastBigKill, victim)) yield break;

        var s = MatchVfxSettings.Current;
        Ensure(s);
        var cam = Camera.main;
        var shaker = cam != null ? cam.GetComponent<Nakagawa.CameraShake>() : null;
        if (shaker != null && s.koBurstShake > 0f) shaker.Shake(new Nakagawa.CameraShake.ShakeSettings(s.koBurstShake, 0.45f));

        switch (s.koBurstStyle)
        {
            case MatchVfxSettings.KoBurstStyle.爆発: yield return FireBurst(s, at); break;
            case MatchVfxSettings.KoBurstStyle.稲妻: yield return Lightning(s, at); break;
            case MatchVfxSettings.KoBurstStyle.衝撃波: yield return Shockwave(s, at); break;
            case MatchVfxSettings.KoBurstStyle.稲妻と衝撃波:
                StartCoroutine(Shockwave(s, at));
                yield return Lightning(s, at);
                break;
            default: yield return SmokeBurst(s, at); break;
        }
    }

    // ================= 稲妻・衝撃波で使う部品 =================
    // 黒いふち：半透明で黒を下に敷く / 赤いにじみ・白い芯：その上に光らせて重ねる。どれも床や積み木に隠れない（ZTest Always）
    Material m_lineDarkMat, m_lineHaloMat, m_lineCoreMat;
    Material m_rayDarkMat, m_rayGlowMat, m_shockDarkMat, m_shockGlowMat;

    void EnsureElectric(MatchVfxSettings s)
    {
        if (m_lineDarkMat == null) m_lineDarkMat = Always(VfxKit.AlphaMat(VfxKit.Band), 3050);
        if (m_lineHaloMat == null) m_lineHaloMat = Always(VfxKit.AddMat(VfxKit.Beam, s.glowIntensity), 3100);
        if (m_lineCoreMat == null) m_lineCoreMat = Always(VfxKit.AddMat(VfxKit.Band, s.glowIntensity * 1.6f), 3110);
        if (m_rayDarkMat == null) m_rayDarkMat = Always(VfxKit.AlphaMat(null), 3040);
        if (m_rayGlowMat == null) m_rayGlowMat = Always(VfxKit.AddMat(null, s.glowIntensity), 3090);
        if (m_shockDarkMat == null) m_shockDarkMat = Always(VfxKit.AlphaMat(VfxKit.ShockRing), 3045);
        if (m_shockGlowMat == null) m_shockGlowMat = Always(VfxKit.AddMat(VfxKit.ShockRing, s.glowIntensity), 3095);
    }

    static Material Always(Material m, int queue)
    {
        m.SetFloat("_ZTest", (float)CompareFunction.Always);
        m.renderQueue = queue;
        return m;
    }

    // ---------------- 稲妻 ----------------
    // 1本の稲妻 = 黒いふち・赤いにじみ・白い芯の3本の線を重ねたもの
    class Arc
    {
        public LineRenderer dark, halo, core;
        public Vector2 dir;      // 画面の中での向き
        public float length;
        public float width;      // 太さの倍率（枝は細い）
        public Arc parent;       // 枝のとき、生えている元の稲妻
        public float from;       // 元の稲妻のどのあたりから生えるか（0〜1）
        public bool crawl;       // 真ん中のまわりをはう小さな放電（毎回向きが変わる）
        public Vector3[] points = new Vector3[0];
    }

    LineRenderer MakeArcLine(string name, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = true;
        lr.textureMode = LineTextureMode.Stretch;
        lr.alignment = LineAlignment.View;
        lr.numCornerVertices = 0;   // 角を丸めない（とがった折れ目にする）
        lr.numCapVertices = 1;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        // 根元が太く、先へ行くほど細い
        lr.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(0.6f, 0.75f), new Keyframe(1f, 0.1f));
        return lr;
    }

    Arc MakeArc(Vector2 dir, float length, float width, float k)
    {
        var a = new Arc
        {
            dir = dir, length = length, width = width,
            dark = MakeArcLine("KoArcOutline", m_lineDarkMat),
            halo = MakeArcLine("KoArcHalo", m_lineHaloMat),
            core = MakeArcLine("KoArcCore", m_lineCoreMat),
        };
        a.dark.widthMultiplier = 0.62f * k * width;
        a.halo.widthMultiplier = 0.95f * k * width;
        a.core.widthMultiplier = 0.17f * k * width;
        return a;
    }

    // 中点をずらしていく作り方で、細かくギザギザに折れた線を作る（depth 回くり返すと 2^depth + 1 点）
    static Vector3[] JaggedLine(Vector3 from, Vector3 to, Vector3 side, float roughness, int depth)
    {
        var pts = new List<Vector3> { from, to };
        float amp = Vector3.Distance(from, to) * roughness;
        for (int d = 0; d < depth; d++)
        {
            var next = new List<Vector3>(pts.Count * 2);
            for (int i = 0; i < pts.Count - 1; i++)
            {
                next.Add(pts[i]);
                next.Add((pts[i] + pts[i + 1]) * 0.5f + side * Random.Range(-amp, amp));
            }
            next.Add(pts[pts.Count - 1]);
            pts = next;
            amp *= 0.55f;
        }
        return pts.ToArray();
    }

    // 稲妻の形を作り直す（毎回ちがうギザギザにして、ビリビリ動いて見せる）
    static void ShapeArc(Arc a, Vector3 at, Vector3 right, Vector3 up, float grow, float k)
    {
        if (a.crawl)
        {
            // 小さな放電：毎回ちがう向きに、真ん中のまわりで短く光る
            float ang = Random.Range(0f, Mathf.PI * 2f);
            a.dir = new Vector2(Mathf.Cos(ang), Mathf.Sin(ang));
        }
        Vector3 dir = right * a.dir.x + up * a.dir.y;
        Vector3 side = right * -a.dir.y + up * a.dir.x;
        Vector3 start;
        if (a.parent != null && a.parent.points.Length > 1)
        {
            int idx = Mathf.Clamp(Mathf.RoundToInt(a.from * (a.parent.points.Length - 1)), 0, a.parent.points.Length - 1);
            start = a.parent.points[idx];
        }
        else start = at + dir * (a.crawl ? 0.2f : 0.35f) * k;
        // 向きも少しだけ毎回ぶらす
        Vector3 d = (dir + side * Random.Range(-0.12f, 0.12f)).normalized;
        Vector3 end = start + d * a.length * grow;
        a.points = JaggedLine(start, end, side, a.crawl ? 0.35f : 0.22f, a.crawl ? 3 : 5);
        foreach (var lr in new[] { a.dark, a.halo, a.core })
        {
            lr.positionCount = a.points.Length;
            lr.SetPositions(a.points);
        }
    }

    static void ColorArc(Arc a, Color core, Color halo, Color outline, float alpha)
    {
        a.dark.startColor = a.dark.endColor = new Color(outline.r, outline.g, outline.b, outline.a * Mathf.Clamp01(alpha * 1.3f));
        a.halo.startColor = a.halo.endColor = new Color(halo.r, halo.g, halo.b, alpha);
        a.core.startColor = a.core.endColor = new Color(core.r, core.g, core.b, alpha);
    }

    IEnumerator Lightning(MatchVfxSettings s, Vector3 at)
    {
        float size = s.koBurstSize;
        float time = s.koBurstTime;
        float k = size / 3.6f;
        Color core = s.koBurstBoltColor;
        Color halo = s.koBurstBoltHaloColor;
        Color outline = s.koBurstOutlineColor;
        var cam = Camera.main;
        Vector3 right = cam != null ? cam.transform.right : Vector3.right;
        Vector3 up = cam != null ? cam.transform.up : Vector3.up;

        // 火花：白い筋を少しだけ
        for (int i = 0; i < 12; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.6f + 0.15f;
            dir.Normalize();
            VfxKit.Emit(m_spark, at, dir * Random.Range(14f, 22f) * k, Random.Range(0.12f, 0.2f), Random.Range(0.2f, 0.35f),
                Random.value < 0.6f ? core : halo);
        }

        // 太い稲妻（四方へ。長いのと短いのを交互に）と、その枝、真ん中のまわりをはう小さな放電
        var arcs = new List<Arc>();
        int count = Mathf.Max(2, s.koBurstBoltCount);
        float startAngle = Random.Range(0f, 360f);
        for (int i = 0; i < count; i++)
        {
            float ang = (startAngle + 360f * i / count + Random.Range(-15f, 15f)) * Mathf.Deg2Rad;
            var main = MakeArc(new Vector2(Mathf.Cos(ang), Mathf.Sin(ang)),
                size * (i % 2 == 0 ? Random.Range(1.1f, 1.45f) : Random.Range(0.7f, 0.95f)), 1f, k);
            arcs.Add(main);
            int branches = Random.Range(1, 3);
            for (int b = 0; b < branches; b++)
            {
                float bang = ang + Random.Range(25f, 50f) * Mathf.Deg2Rad * (Random.value < 0.5f ? -1f : 1f);
                var br = MakeArc(new Vector2(Mathf.Cos(bang), Mathf.Sin(bang)), main.length * Random.Range(0.3f, 0.5f), 0.55f, k);
                br.parent = main;
                br.from = Random.Range(0.3f, 0.7f);
                arcs.Add(br);
            }
        }
        for (int i = 0; i < 4; i++)
        {
            var c = MakeArc(Vector2.right, size * Random.Range(0.25f, 0.4f), 0.5f, k);
            c.crawl = true;
            arcs.Add(c);
        }

        var flash = MakeQuad("KoFlash", m_glowMat);
        var light = new GameObject("KoLight").AddComponent<Light>();
        light.transform.SetParent(transform, false);
        light.transform.position = at;
        light.type = LightType.Point;
        light.color = Color.Lerp(core, halo, 0.4f);

        float interval = Mathf.Max(0.01f, s.koBurstBoltFlickerInterval);
        float reshape = 0f;
        var on = new bool[arcs.Count];
        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            float u = t / time;
            // 最初にパッと光る
            float pop = Mathf.Clamp01(1f - t / 0.08f);
            SetQuad(flash, at, size * 1.1f, new Color(core.r, core.g, core.b, pop));

            float grow = Mathf.Clamp01(t / 0.05f);   // 一瞬で伸びきる
            reshape -= Time.unscaledDeltaTime;
            bool doShape = reshape <= 0f;
            if (doShape)
            {
                reshape = interval;
                // 終わりに近いほど消えている時間が長くなる（パチパチと途切れながら消える）
                for (int i = 0; i < arcs.Count; i++) on[i] = Random.value > Mathf.Lerp(0.08f, 0.7f, u);
                // 親の形が先に決まるよう、順番どおりに作り直す（枝は親のあとに入っている）
                foreach (var a in arcs) ShapeArc(a, at, right, up, grow, k);
            }
            float baseAlpha = u < 0.6f ? 1f : 1f - (u - 0.6f) / 0.4f;
            for (int i = 0; i < arcs.Count; i++)
            {
                float alpha = on[i] ? baseAlpha * Random.Range(0.75f, 1f) : 0f;
                ColorArc(arcs[i], core, halo, outline, alpha);
            }
            light.intensity = Mathf.Lerp(20f, 0f, u) * Random.Range(0.4f, 1f);
            light.range = size * 2f;
            yield return null;
        }

        foreach (var a in arcs) { Destroy(a.dark.gameObject); Destroy(a.halo.gameObject); Destroy(a.core.gameObject); }
        Kill(flash);
        Destroy(light.gameObject);
    }

    // ---------------- 衝撃波 ----------------
    // 放射状のトゲの板（半径 1）。dark：太いトゲ（根元が黒、先が暗い赤）/ そうでなければ：細い光の筋（根元は透明、先が明るい）
    static Mesh BuildRays(int count, bool dark, Color baseColor, Color tipColor)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        for (int i = 0; i < count; i++)
        {
            float ang = (i + Random.Range(-0.4f, 0.4f)) / count * Mathf.PI * 2f;
            float r0 = dark ? 0.04f : Random.Range(0.25f, 0.45f);
            float r1 = dark ? Random.Range(0.55f, 1f) : Random.Range(0.65f, 1f);
            float half = dark ? Random.Range(0.1f, 0.2f) : Random.Range(0.012f, 0.03f);
            int v = verts.Count;
            verts.Add(new Vector3(Mathf.Cos(ang - half), Mathf.Sin(ang - half)) * r0);
            verts.Add(new Vector3(Mathf.Cos(ang + half), Mathf.Sin(ang + half)) * r0);
            verts.Add(new Vector3(Mathf.Cos(ang), Mathf.Sin(ang)) * r1);
            cols.Add(baseColor); cols.Add(baseColor); cols.Add(tipColor);
            tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
        }
        if (dark)
        {
            // 真ん中を黒くふさぐ（トゲの根元の間にすき間ができないように）
            int c = verts.Count;
            verts.Add(Vector3.zero); cols.Add(baseColor);
            const int seg = 20;
            for (int i = 0; i <= seg; i++)
            {
                float ang = i / (float)seg * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(ang), Mathf.Sin(ang)) * 0.22f);
                cols.Add(baseColor);
                if (i > 0) { tris.Add(c); tris.Add(c + i); tris.Add(c + i + 1); }
            }
        }
        var mesh = new Mesh { name = dark ? "KoRaysDark" : "KoRaysGlow" };
        mesh.SetVertices(verts);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    GameObject MakeMeshObject(string name, Mesh mesh, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.material = new Material(mat) { renderQueue = mat.renderQueue };
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    IEnumerator Shockwave(MatchVfxSettings s, Vector3 at)
    {
        float size = s.koBurstSize;
        float time = s.koBurstTime;
        float k = size / 3.6f;
        Color hot = s.koBurstBoltColor;
        Color red = s.koShockRayColor;
        Color outline = s.koBurstOutlineColor;
        Color black = new Color(outline.r, outline.g, outline.b, 1f);

        // 火花：太い筋を少しだけ
        for (int i = 0; i < 14; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.6f + 0.15f;
            dir.Normalize();
            VfxKit.Emit(m_spark, at, dir * Random.Range(14f, 22f) * k, Random.Range(0.16f, 0.26f), Random.Range(0.25f, 0.4f),
                Random.value < 0.5f ? hot : new Color(1f, 0.35f, 0.1f));
        }

        // 放射状のトゲ（黒い真ん中＋暗い赤のトゲ）と、その上の明るい光の筋。向きは毎回ランダム
        var darkMesh = BuildRays(Mathf.Max(8, s.koShockRayCount / 2), true, black, red);
        var glowMesh = BuildRays(s.koShockRayCount, false, new Color(red.r, red.g, red.b, 0f), hot);
        var raysDark = MakeMeshObject("KoRaysDark", darkMesh, m_rayDarkMat);
        var raysGlow = MakeMeshObject("KoRaysGlow", glowMesh, m_rayGlowMat);
        float roll = Random.Range(0f, 360f);

        var flash = MakeQuad("KoFlash", m_glowMat);
        var frontDark = MakeQuad("KoShockFrontOutline", m_shockDarkMat);
        var front = MakeQuad("KoShockFront", m_shockGlowMat);
        var floorDark = MakeQuad("KoShockFloorOutline", m_shockDarkMat);
        var floorFront = MakeQuad("KoShockFloor", m_shockGlowMat);
        Vector3 floor = new Vector3(at.x, at.y - 0.68f, at.z);
        var light = new GameObject("KoLight").AddComponent<Light>();
        light.transform.SetParent(transform, false);
        light.transform.position = at;
        light.type = LightType.Point;
        light.color = Color.Lerp(hot, red, 0.5f);

        float rayTime = time * 0.5f;   // 放射状のトゲは前半だけ
        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            float u = t / time;
            float grow = 1f - Mathf.Pow(1f - u, 4f);   // 一気に広がって、ゆっくり止まる
            float fade = Mathf.Pow(1f - u, 1.5f);

            // 1. パッと光る
            float pop = Mathf.Clamp01(1f - t / 0.08f);
            SetQuad(flash, at, size * 1.2f, new Color(hot.r, hot.g, hot.b, pop));

            // 2. 放射状のトゲ：一瞬で飛び出し、少し回りながら外へ伸びて消える
            float ru = Mathf.Clamp01(t / rayTime);
            float rGrow = 1f - Mathf.Pow(1f - ru, 3f);
            float rAlpha = ru < 0.45f ? 1f : 1f - (ru - 0.45f) / 0.55f;
            float rScale = Mathf.Lerp(size * 0.35f, size * 1.35f, rGrow);
            Billboard(raysDark, at, rScale, roll + ru * 8f, new Color(1f, 1f, 1f, rAlpha));
            Billboard(raysGlow, at, rScale * 1.05f, roll + ru * 8f, new Color(1f, 1f, 1f, rAlpha));

            // 3. 衝撃波の前線（黒いふちを少し外側に敷く）
            float fr = Mathf.Lerp(0.5f, size * 1.9f, grow);
            SetQuad(frontDark, at, fr * 1.06f, new Color(black.r, black.g, black.b, outline.a * fade));
            SetQuad(front, at, fr, new Color(Mathf.Lerp(hot.r, red.r, u), Mathf.Lerp(hot.g, red.g, u), Mathf.Lerp(hot.b, red.b, u), fade));

            // 4. 床の輪
            float ff = Mathf.Lerp(0.6f, size * 2.6f, grow);
            SetFlat(floorDark, floor, ff * 1.05f, new Color(black.r, black.g, black.b, outline.a * fade * 0.8f));
            SetFlat(floorFront, floor, ff, new Color(hot.r, hot.g, hot.b, fade * 0.8f));

            light.intensity = Mathf.Lerp(18f, 0f, u);
            light.range = size * (1.5f + grow);
            yield return null;
        }

        Destroy(raysDark.GetComponent<MeshRenderer>().sharedMaterial); Destroy(raysDark); Destroy(darkMesh);
        Destroy(raysGlow.GetComponent<MeshRenderer>().sharedMaterial); Destroy(raysGlow); Destroy(glowMesh);
        Kill(flash); Kill(frontDark); Kill(front); Kill(floorDark); Kill(floorFront);
        Destroy(light.gameObject);
    }

    // カメラを向く板（メッシュ）を、その位置・大きさ（半径）・画面の中の回転・色にする
    static void Billboard(GameObject go, Vector3 at, float radius, float rollDeg, Color color)
    {
        var cam = Camera.main;
        go.transform.position = at;
        if (cam != null)
            go.transform.rotation = Quaternion.LookRotation(at - cam.transform.position, cam.transform.up) * Quaternion.Euler(0f, 0f, rollDeg);
        go.transform.localScale = Vector3.one * radius;
        go.GetComponent<MeshRenderer>().material.color = color;
    }

    // 床に寝かせた板を、その位置・大きさ・色にする
    static void SetFlat(GameObject quad, Vector3 at, float size, Color color)
    {
        quad.transform.position = at;
        quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        quad.transform.localScale = Vector3.one * size;
        quad.GetComponent<MeshRenderer>().material.color = color;
    }

    // ---------------- 黒煙 ----------------
    IEnumerator SmokeBurst(MatchVfxSettings s, Vector3 at)
    {
        float size = s.koBurstSize * s.koBurstSmokeScale;   // 黒煙だけの大きさの倍率を掛ける
        float time = s.koBurstTime;
        float k = size / 3.6f;
        Color core = s.koBurstCoreColor;
        Color fire = s.koBurstFireColor;
        Color smoke = s.koBurstSmokeColor;

        // 黒煙のかたまり：大きいのを少しだけ。勢いよくふくらんで、少し上へのぼりながら薄れる
        for (int i = 0; i < 18; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.8f + 0.1f;
            dir.Normalize();
            float shade = Random.Range(0.8f, 1.6f);
            var col = new Color(smoke.r * shade, smoke.g * shade, smoke.b * shade, smoke.a * Random.Range(0.8f, 1f));
            VfxKit.Emit(m_blackSmoke, at + dir * 0.3f * k, dir * Random.Range(2f, 4.5f) * k + Vector3.up * 0.8f,
                Random.Range(1.3f, 2.1f) * k, Random.Range(0.9f, 1.4f), col);
        }
        // 中からのぞく炎：黒煙の上に重ねて光らせる（すぐ消える）
        for (int i = 0; i < 12; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            VfxKit.Emit(m_innerFire, at + dir * 0.5f * k, dir * Random.Range(1.5f, 3.5f) * k, Random.Range(0.8f, 1.3f) * k, Random.Range(0.2f, 0.35f),
                Color.Lerp(fire, core, Random.Range(0f, 0.5f)));
        }
        // 火花：黒煙を突き抜けて飛ぶ橙の筋を少し
        for (int i = 0; i < 28; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.6f + 0.15f;
            dir.Normalize();
            VfxKit.Emit(m_spark, at, dir * Random.Range(10f, 20f) * k, Random.Range(0.14f, 0.22f), Random.Range(0.25f, 0.45f),
                Random.value < 0.75f ? fire : core);
        }

        var flash = MakeQuad("KoFlash", m_glowMat);
        var shell = MakeQuad("KoDarkShockwave", m_darkRingMat);   // 黒っぽい衝撃波
        var scorch = MakeQuad("KoScorch", m_scorchMat);           // 床の焦げ跡
        Vector3 floor = new Vector3(at.x, at.y - 0.68f, at.z);
        var light = new GameObject("KoLight").AddComponent<Light>();
        light.transform.SetParent(transform, false);
        light.transform.position = at;
        light.type = LightType.Point;
        light.color = fire;

        float scorchTime = Mathf.Max(time, 1.6f);   // 焦げ跡は爆発より少し長く残す
        for (float t = 0f; t < scorchTime; t += Time.unscaledDeltaTime)
        {
            float u = Mathf.Clamp01(t / time);
            float grow = 1f - (1f - u) * (1f - u) * (1f - u);
            // 光：最初にパッと（黒煙の中で一瞬だけ）
            float pop = Mathf.Clamp01(1f - t / 0.1f);
            SetQuad(flash, at, size * Mathf.Lerp(0.7f, 0.5f, pop), new Color(core.r, core.g, core.b, pop));
            // 黒っぽい衝撃波
            SetQuad(shell, at, Mathf.Lerp(0.5f, size * 1.7f, grow), new Color(smoke.r, smoke.g, smoke.b, (1f - u) * (1f - u) * 0.7f));
            // 焦げ跡：すぐ広がって、ゆっくり消える
            float sg = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 0.15f), 3f);
            float sf = 1f - Mathf.Clamp01((t - scorchTime * 0.5f) / (scorchTime * 0.5f));
            scorch.transform.position = floor;
            scorch.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            scorch.transform.localScale = Vector3.one * size * 0.9f * sg;
            scorch.GetComponent<MeshRenderer>().material.color = new Color(0f, 0f, 0f, 0.55f * sf);
            light.intensity = Mathf.Lerp(10f, 0f, Mathf.Clamp01(t / 0.3f));
            light.range = size * 1.5f;
            yield return null;
        }

        Kill(flash); Kill(shell); Kill(scorch);
        Destroy(light.gameObject);
    }

    // ---------------- 爆発（はじめに作ったもの） ----------------
    IEnumerator FireBurst(MatchVfxSettings s, Vector3 at)
    {
        float size = s.koBurstSize;
        float time = s.koBurstTime;
        Color core = s.koBurstCoreColor;
        Color fire = s.koBurstFireColor;
        float k = size / 3.6f;   // 大きさに合わせて、飛ぶ速さ・粒の大きさを変える

        // 火花：太めの光の筋を少しだけ、四方へ（少し上向き）
        for (int i = 0; i < 36; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.6f + 0.15f;
            dir.Normalize();
            VfxKit.Emit(m_spark, at, dir * Random.Range(9f, 18f) * k, Random.Range(0.14f, 0.22f), Random.Range(0.25f, 0.45f),
                Random.value < 0.7f ? fire : core);
        }
        // 火のかたまり：数は少なく大きく。真ん中から重なり合ってふくらむ
        for (int i = 0; i < 16; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            VfxKit.Emit(m_fire, at + dir * 0.4f * k, dir * Random.Range(1.5f, 3.5f) * k, Random.Range(1.6f, 2.4f) * k, Random.Range(0.35f, 0.55f),
                Color.Lerp(fire, core, Random.Range(0f, 0.4f)));
        }
        // 火柱：大きな炎を数個、真上へ
        for (int i = 0; i < 6; i++)
        {
            Vector3 v = new Vector3(Random.Range(-0.4f, 0.4f), Random.Range(6f, 11f), Random.Range(-0.4f, 0.4f)) * k * 0.6f;
            VfxKit.Emit(m_fire, at + Random.insideUnitSphere * 0.3f, v, Random.Range(1.2f, 1.8f) * k, Random.Range(0.35f, 0.5f),
                Color.Lerp(fire, core, Random.Range(0.2f, 0.6f)));
        }
        // 煙：大きめのかたまりを少しだけ、地面ぎわに残す
        for (int i = 0; i < 8; i++)
        {
            Vector3 dir = Random.onUnitSphere;
            dir.y = Mathf.Abs(dir.y) * 0.4f;
            VfxKit.Emit(m_smoke, at + dir * 0.6f * k, dir * Random.Range(1f, 2.5f) * k + Vector3.up * 0.6f, Random.Range(1.6f, 2.4f) * k, Random.Range(0.8f, 1.2f),
                new Color(0.3f, 0.26f, 0.24f, 0.55f));
        }

        var flash = MakeQuad("KoFlash", m_glowMat);
        var ball = MakeQuad("KoFireball", m_glowMat);
        var shell = MakeQuad("KoShockwave", m_ringMat);
        var shell2 = MakeQuad("KoShockwave2", m_ringMat);   // 少し遅れて広がる2重目の衝撃波
        var floorRing = MakeQuad("KoFloorRing", m_ringMat);
        Vector3 floor = new Vector3(at.x, at.y - 0.65f, at.z);
        var light = new GameObject("KoLight").AddComponent<Light>();
        light.transform.SetParent(transform, false);
        light.transform.position = at;
        light.type = LightType.Point;
        light.color = fire;

        for (float t = 0f; t < time; t += Time.unscaledDeltaTime)
        {
            float u = t / time;
            float grow = 1f - (1f - u) * (1f - u) * (1f - u);
            float fade = (1f - u) * (1f - u);
            // 1. パッと光る（最初の2割で消える）
            float pop = Mathf.Clamp01(1f - u * 5f);
            SetQuad(flash, at, Mathf.Lerp(size * 0.6f, size * 1.3f, grow), new Color(core.r, core.g, core.b, pop));
            // 2. 火の玉・衝撃波・床の輪
            SetQuad(ball, at, Mathf.Lerp(size * 0.3f, size * 1.1f, grow), new Color(fire.r, fire.g, fire.b, fade * 0.9f));
            SetQuad(shell, at, Mathf.Lerp(0.5f, size * 1.8f, grow), new Color(fire.r, fire.g, fire.b, fade));
            float u2 = Mathf.Clamp01((u - 0.15f) / 0.85f);   // 2重目は少し遅れて、白っぽく
            float g2 = 1f - (1f - u2) * (1f - u2) * (1f - u2);
            SetQuad(shell2, at, Mathf.Lerp(0.3f, size * 1.3f, g2), new Color(core.r, core.g, core.b, u2 > 0f ? (1f - u2) * (1f - u2) * 0.8f : 0f));
            SetFlat(floorRing, floor, Mathf.Lerp(0.5f, size * 2.4f, grow), new Color(fire.r, fire.g, fire.b, fade * 0.8f));
            light.intensity = Mathf.Lerp(18f, 0f, u);
            light.range = size * (1.5f + grow);
            yield return null;
        }

        Kill(flash); Kill(ball); Kill(shell); Kill(shell2); Kill(floorRing);
        Destroy(light.gameObject);
    }

    // 板と、板ごとに作ったマテリアルを消す（撃墜のたびに作るので、残さない）
    static void Kill(GameObject quad)
    {
        Destroy(quad.GetComponent<MeshRenderer>().sharedMaterial);
        Destroy(quad);
    }

    GameObject MakeQuad(string name, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
        go.name = name;
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(transform, false);
        var r = go.GetComponent<MeshRenderer>();
        r.material = new Material(mat) { renderQueue = mat.renderQueue };   // 黒いふちを下に、光る輪を上に描く順を保つ
        r.shadowCastingMode = ShadowCastingMode.Off;
        r.receiveShadows = false;
        return go;
    }

    // カメラを向く板を、その位置・大きさ・色にする
    static void SetQuad(GameObject quad, Vector3 at, float size, Color color)
    {
        var cam = Camera.main;
        quad.transform.position = at;
        if (cam != null) quad.transform.rotation = Quaternion.LookRotation(quad.transform.position - cam.transform.position, cam.transform.up);
        quad.transform.localScale = Vector3.one * size;
        quad.GetComponent<MeshRenderer>().material.color = color;
    }
}
