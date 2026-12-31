using UnityEngine;

// ちえだるの必殺技「包囲殲滅」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// SpecialHeroCutInRouter（SpecialCutIn の差し替え口）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・知恵で敵を囲む技なので「作戦盤（光る方眼）に三角形の作戦を描く → 分身して三角形に立つ → 囲いの中を光で殲滅」
//  ・光・線の色はプレイヤーの色
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.65 登場　：全身のアップ。跳ねて着地し、ハンマーを構える
//    B 0.65〜1.75 作戦　：真上寄りから見下ろす。足元に光る方眼の作戦盤が広がり、ハンマーで指した所に
//                         三角形の頂点が「ピッ」と打たれ、線が三角形を描いていく
//    C 1.75〜2.70 分身　：正面の低い所から。ちえだるが左右に分身し、三角形の頂点に立つ。背後に巨大なちえだる
//    D 2.70〜3.50 殲滅　：少し引いて上から。3人がハンマーを掲げて同時に振り下ろすと、三角形の中が光で満ち、
//                         頂点から光の柱が立って、白く飛んで試合へ
public class MidaruHeroCutIn : HeroCutInBase
{
    const float ShotB = 0.65f, ShotC = 1.75f, ShotD = 2.7f, SlamAt = 3.0f, OutAt = 3.32f;
    const float TotalTime = 3.5f;
    // 三角形の頂点（舞台の中。0 = 本人の立つ所（手前）、1 = 左奥、2 = 右奥。カメラは -Z 側）
    static readonly Vector3[] Vertex = { new Vector3(0f, 0f, -0.3f), new Vector3(-2.6f, 0f, 3.0f), new Vector3(2.6f, 0f, 3.0f) };
    static readonly float[] MarkAt = { 0.85f, 1.1f, 1.35f };   // 頂点が打たれる時刻（作戦のカット）
    const float DrawEnd = 1.65f;                               // 三角形を描き終わる時刻

    public static float DebugFreezeAt = -1f;
    static MidaruHeroCutIn s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; }

    internal static bool IsPlaying => s_instance != null && s_instance.m_active;

    // ちえだるの「包囲殲滅」（分身三角形・作戦ボード）のときだけ受け持つ
    internal static bool TryShow(string specialName, Nakahira.DarumaCharacter character)
    {
        if (!MatchVfxSettings.Current.midaruHeroCutIn || character == null) return false;
        var special = character.GetComponent<Yurube.MidaruSpecial>();
        if (special == null || !(special.UsesMirror || special.UsesBoard)) return false;
        if (s_instance == null)
        {
            var go = new GameObject("MidaruHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<MidaruHeroCutIn>();
        }
        return s_instance.Begin(specialName, character, "包囲殲滅", "ちえだる", new Color(0.3f, 0.85f, 0.4f));
    }

    protected override float Total => TotalTime;
    protected override float FreezeAt => DebugFreezeAt;
    // 短縮版：構え → 3人で振り下ろす
    protected override float[] ShortParts => new[] { 0f, ShotB, 0.3f, ShotD, TotalTime, 0.95f };
    protected override Vector3 StageOrigin => new Vector3(20000f, 20000f, 20400f);

    // ---------------- 舞台の中身 ----------------
    Transform[] m_clones;
    Transform[] m_clonePivots;
    Material[] m_cloneMats;
    Transform m_giant;
    Material m_giantMat;
    Transform m_grid, m_fill, m_handGlow;
    Material m_gridMat, m_fillMat;
    Transform[] m_marks;
    LineRenderer m_triGlow, m_triCore;
    LineRenderer[] m_pillars, m_links;
    ParticleSystem m_sparks, m_motes;
    int m_marksDone;
    bool m_cutB, m_cutC, m_cutD, m_slamDone, m_cloneSe;
    static Texture2D s_grid;

    protected override void BuildScene(Transform visual)
    {
        m_marksDone = 0;
        m_cutB = m_cutC = m_cutD = m_slamDone = m_cloneSe = false;

        AddLight(new Vector3(-1.5f, 2.6f, -2.5f), new Color(0.9f, 1f, 0.95f), 4.5f, 9f);
        AddLight(new Vector3(0f, 1.5f, 1.8f), m_color, 6f, 9f);

        // 作戦盤：足元に広がる光る方眼
        m_gridMat = OwnedAdd(Grid(), 1.3f);
        m_grid = Quad("TacticsGrid", m_gridMat, m_stage.transform);
        m_grid.localPosition = new Vector3(0f, 0.01f, 1.4f);
        m_grid.localRotation = Quaternion.Euler(90f, 0f, 0f);

        // 三角形の中を満たす光
        m_fillMat = OwnedAdd(Texture2D.whiteTexture, 1.6f);
        var fillGo = new GameObject("TriangleFill") { layer = Layer };
        fillGo.transform.SetParent(m_stage.transform, false);
        var mesh = new Mesh { name = "MidaruTriangle" };
        mesh.vertices = new[] { Vertex[0] + Vector3.up * 0.03f, Vertex[1] + Vector3.up * 0.03f, Vertex[2] + Vector3.up * 0.03f };
        mesh.uv = new[] { new Vector2(0.5f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
        mesh.triangles = new[] { 0, 1, 2, 0, 2, 1 };
        m_owned.Add(mesh);
        fillGo.AddComponent<MeshFilter>().sharedMesh = mesh;
        var fr = fillGo.AddComponent<MeshRenderer>();
        fr.sharedMaterial = m_fillMat;
        fr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        m_fill = fillGo.transform;

        // 三角形の線（光・芯）・頂点の印・頂点から立つ光の柱・分身どうしをつなぐ線
        var glowMat = OwnedAdd(VfxKit.Beam, 2.2f);
        var coreMat = OwnedAdd(VfxKit.Beam, 4f);
        m_triGlow = Line("TriGlow", glowMat, 40);
        m_triCore = Line("TriCore", coreMat, 40);
        m_marks = new Transform[3];
        for (int i = 0; i < 3; i++) m_marks[i] = GlowQuad("Mark" + i, VfxKit.Ring, 2.5f);
        m_pillars = new LineRenderer[3];
        for (int i = 0; i < 3; i++) m_pillars[i] = Line("Pillar" + i, glowMat, 2);
        m_links = new LineRenderer[3];
        for (int i = 0; i < 3; i++) m_links[i] = Line("Link" + i, coreMat, 2);
        m_handGlow = GlowQuad("HandGlow", VfxKit.SoftDot, 3f);

        // 分身（左奥・右奥）と、背後の巨大なちえだる
        m_clones = new Transform[2];
        m_clonePivots = new Transform[2];
        m_cloneMats = new Material[2];
        for (int i = 0; i < 2; i++)
        {
            m_clones[i] = Ghost(visual, "Clone" + i, out m_cloneMats[i], 1.1f);
            m_clonePivots[i] = AkadaruHeroCutIn.FindChild(m_clones[i], "HammerPivot");
            m_clones[i].gameObject.SetActive(false);
        }
        m_giant = Ghost(visual, "Giant", out m_giantMat, 0.7f);
        m_giant.gameObject.SetActive(false);

        m_sparks = Particles("MiSparks", true, 0.3f, 0.3f, 0.03f, 3f);
        m_motes = Particles("MiMotes", true, 0.4f, -0.05f, 0f, 2.5f);
    }

    // 光る方眼（作戦盤）。外へ行くほど薄くなる
    static Texture2D Grid()
    {
        if (s_grid != null) return s_grid;
        const int n = 256, cell = 16;
        s_grid = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "MidaruGrid" };
        var px = new Color[n * n];
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
            {
                bool major = x % (cell * 4) < 2 || y % (cell * 4) < 2;
                bool minor = x % cell == 0 || y % cell == 0;
                float a = major ? 0.9f : minor ? 0.35f : 0f;
                float r = new Vector2(x - n * 0.5f, y - n * 0.5f).magnitude / (n * 0.5f);
                a *= Mathf.Clamp01(1.15f - r);
                px[y * n + x] = new Color(1f, 1f, 1f, a);
            }
        s_grid.SetPixels(px);
        s_grid.Apply();
        return s_grid;
    }

    // ---------------- きっかけ（効果音・揺れ） ----------------
    protected override void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB)
        {
            m_cutB = true;
            m_shake = Mathf.Max(m_shake, 0.25f);
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.55f, 1.3f);
        }
        // 頂点を打つ：「ピッ」（高い風切り音）
        while (m_marksDone < 3 && age >= MarkAt[m_marksDone])
        {
            int i = m_marksDone++;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.7f, 2.1f + 0.15f * i);
            m_shake = Mathf.Max(m_shake, 0.15f);
            Burst(World(Vertex[i]) + Vector3.up * 0.1f, 40, 4f);
        }
        if (!m_cutC && age >= ShotC) { m_cutC = true; m_shake = 0.45f; m_giant.gameObject.SetActive(true); }
        // 分身が飛び出す：「シュバッ」×2
        if (!m_cloneSe && age >= ShotC + 0.05f)
        {
            m_cloneSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.9f, 1.3f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.7f, 1.6f);
        }
        if (!m_cutD && age >= ShotD) { m_cutD = true; m_shake = Mathf.Max(m_shake, 0.3f); m_giant.gameObject.SetActive(false); }
        // 3人で同時に振り下ろす：「ズドン！」
        if (!m_slamDone && age >= SlamAt)
        {
            m_slamDone = true;
            m_shake = 1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.75f);
            for (int i = 0; i < 3; i++) Burst(World(Vertex[i]) + Vector3.up * 0.2f, 70, 8f);
        }
    }

    void Burst(Vector3 at, int count, float speed)
    {
        for (int i = 0; i < count; i++)
            VfxKit.Emit(m_sparks, at, Random.onUnitSphere * Random.Range(speed * 0.3f, speed), Random.Range(0.04f, 0.1f), Random.Range(0.2f, 0.5f),
                Random.value < 0.5f ? m_color : m_core);
    }

    // ---------------- 動き ----------------
    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.6f, 0.65f, 0.2f), Vector3.up));
    static readonly Pose RaisedPose = new Pose(new Vector3(0.12f, 0.95f, 0f), Quaternion.LookRotation(new Vector3(0.04f, 1f, -0.04f), Vector3.back));
    static readonly Pose SlamPose = new Pose(new Vector3(0f, 0.5f, 0.35f), Quaternion.LookRotation(new Vector3(0f, -0.75f, 1f), Vector3.up));

    // ハンマーで、体から見て dir（体の中の向き）を指す形
    static Pose PointPose(Vector3 dir)
    {
        dir.y = 0.15f;
        return new Pose(new Vector3(Mathf.Sign(dir.x) * 0.2f, 0.6f, 0.2f), Quaternion.LookRotation(dir.normalized, Vector3.up));
    }

    // 作戦のカットで、頂点 t を指す形（0 = 自分の足元なので斜め下を指す）
    static Pose AimPose(int t)
    {
        if (t == 0) return new Pose(new Vector3(0.25f, 0.55f, 0.25f), Quaternion.LookRotation(new Vector3(0.2f, -0.7f, 1f).normalized, Vector3.up));
        return PointPose(Quaternion.Inverse(BodyRot(0f, 0f, 0f)) * (Vertex[t] - Vertex[0]));
    }

    // 本人・分身がする形（掲げる → 振り下ろす）。決めのカット
    static Pose FinishPose(float age, out float lean, out float squash)
    {
        float raise = Ease(Mathf.Clamp01((age - ShotD) / 0.18f));
        float strike = Mathf.Clamp01((age - (SlamAt - 0.06f)) / 0.06f);
        lean = strike > 0f ? 14f * strike : -8f * raise;
        float after = Mathf.Clamp01((age - SlamAt) / 0.25f);
        squash = age >= SlamAt ? 1f - after : 0f;
        return strike > 0f ? Blend(RaisedPose, SlamPose, strike) : Blend(ReadyPose, RaisedPose, raise);
    }

    protected override void Animate(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 pos = Vertex[0];
        Vector3 scale = Vector3.one;
        float yaw = 0f, leanX = 0f, leanZ = 0f;
        Pose hammer = ReadyPose;

        if (age < ShotB)
        {
            // 縮んで跳ね、着地でつぶれて構える
            float u = age / ShotB;
            float hop = Mathf.Sin(Mathf.Clamp01((u - 0.12f) / 0.55f) * Mathf.PI);
            pos.y = 0.45f * hop;
            float sq = u < 0.12f ? Mathf.Sin(u / 0.12f * Mathf.PI) : (u > 0.67f ? Mathf.Sin((u - 0.67f) / 0.33f * Mathf.PI) * 0.8f : 0f);
            scale = new Vector3(1f + 0.14f * sq, 1f - 0.17f * sq + 0.08f * hop, 1f + 0.14f * sq);
            yaw = Mathf.Lerp(-30f, 0f, Ease(u));
        }
        else if (age < ShotC)
        {
            // 作戦：ハンマーで頂点を1つずつ指す（自分の足元 → 左奥 → 右奥）
            int target = age < MarkAt[1] - 0.06f ? 0 : age < MarkAt[2] - 0.06f ? 1 : 2;
            float since = age - (target == 0 ? ShotB : MarkAt[target] - 0.06f);
            hammer = Blend(target == 0 ? ReadyPose : AimPose(target - 1), AimPose(target), Ease(since / 0.1f));
            leanX = 6f;
        }
        else if (age < ShotD)
        {
            // 分身：構えたまま、少しずつ前へ（自信満々）
            float u = Mathf.Clamp01((age - ShotC) / (ShotD - ShotC));
            hammer = Blend(PointPose(new Vector3(-0.4f, 0f, 1f)), ReadyPose, Ease(u * 3f));
            pos.z -= 0.15f * Ease(u);
            leanX = -4f;
        }
        else
        {
            hammer = FinishPose(age, out leanX, out float sq);
            scale = new Vector3(1f + 0.12f * sq, 1f - 0.15f * sq, 1f + 0.12f * sq);
        }
        m_hero.localPosition = pos;
        m_hero.localRotation = BodyRot(yaw, leanX, leanZ);
        m_hero.localScale = scale;
        if (m_heroPivot != null) { m_heroPivot.localPosition = hammer.position; m_heroPivot.localRotation = hammer.rotation; }

        AnimateClones(age, dt);
        AnimateBoard(age, dt, camRot);
        AnimateGiant(age);
    }

    // 分身：本人の所から左奥・右奥へ飛び出し、頂点で本人と同じ動きをする
    void AnimateClones(float age, float dt)
    {
        bool on = age >= ShotC;
        for (int i = 0; i < 2; i++)
        {
            var c = m_clones[i];
            if (c.gameObject.activeSelf != on) c.gameObject.SetActive(on);
            if (!on) continue;
            float u = Ease(Mathf.Clamp01((age - ShotC - 0.05f) / 0.3f));
            var to = Vertex[i + 1];
            var p = Vector3.Lerp(Vertex[0], to, u);
            p.y = Mathf.Sin(u * Mathf.PI) * 0.6f;
            c.localPosition = p;
            // 外から中心（本人）の方を向く。決めでは正面へ
            Vector3 toCenter = (new Vector3(0f, 0f, 1.6f) - to).normalized;
            float faceYaw = Mathf.Atan2(toCenter.x, toCenter.z) * Mathf.Rad2Deg;
            float lean = 0f;
            Pose hammer = ReadyPose;
            Vector3 scale = Vector3.one;
            if (age >= ShotD)
            {
                hammer = FinishPose(age, out lean, out float sq);
                scale = new Vector3(1f + 0.12f * sq, 1f - 0.15f * sq, 1f + 0.12f * sq);
            }
            c.localRotation = Quaternion.Euler(0f, Mathf.LerpAngle(180f, faceYaw, 0.35f), 0f) * Quaternion.Euler(lean, 0f, 0f);
            c.localScale = scale;
            if (m_clonePivots[i] != null)
            {
                // 右側の分身は左右を逆に（鏡写し）
                var hp = hammer.position; if (i == 1) hp.x = -hp.x;
                m_clonePivots[i].localPosition = hp;
                m_clonePivots[i].localRotation = i == 1 ? new Quaternion(hammer.rotation.x, -hammer.rotation.y, -hammer.rotation.z, hammer.rotation.w) : hammer.rotation;
            }
            float flick = 0.85f + 0.15f * Mathf.Sin(age * 40f + i * 2f);
            m_cloneMats[i].color = new Color(m_color.r, m_color.g, m_color.b, (0.55f + 0.45f * (1f - u)) * flick);
            // 飛び出す間は残像の粒
            if (dt > 0f && u < 1f)
                for (int k = 0; k < 6; k++)
                    VfxKit.Emit(m_motes, World(p + Vector3.up * Random.Range(0.1f, 0.9f)), Random.insideUnitSphere * 0.4f, Random.Range(0.08f, 0.16f), 0.25f, m_color);
        }
    }

    // 作戦盤・三角形の線・頂点の印・光の柱・三角形の中の光
    void AnimateBoard(float age, float dt, Quaternion camRot)
    {
        // 方眼：作戦のカットで広がり、そのあとも薄く残る
        float gridIn = Ease(Mathf.Clamp01((age - ShotB) / 0.25f));
        float gridA = age < ShotB ? 0f : age < ShotC ? 0.7f * gridIn : age < SlamAt ? 0.4f : 0.4f * (1f - Mathf.Clamp01((age - SlamAt) / 0.2f));
        m_grid.localScale = Vector3.one * Mathf.Lerp(2f, 13f, gridIn);
        m_gridMat.color = new Color(m_color.r, m_color.g, m_color.b, gridA);

        // 頂点の印：打たれた瞬間に大きく、そのあとは脈打つ
        for (int i = 0; i < 3; i++)
        {
            float e = age - MarkAt[i];
            bool on = e >= 0f;
            m_marks[i].gameObject.SetActive(on);
            if (!on) continue;
            float pop = Mathf.Lerp(2.4f, 0.9f, Ease(e / 0.15f)) + 0.08f * Mathf.Sin(age * 18f + i);
            m_marks[i].position = World(Vertex[i] + Vector3.up * 0.04f);
            m_marks[i].rotation = m_stage.transform.rotation * Quaternion.Euler(90f, 0f, 0f);
            m_marks[i].localScale = Vector3.one * pop;
            m_marks[i].GetComponent<MeshRenderer>().sharedMaterial.color = new Color(m_core.r, m_core.g, m_core.b, 0.9f);
        }

        // 三角形の線：作戦のカットで 0 → 1 → 2 → 0 と描いていく。決めでは太く光る
        float drawn = age < MarkAt[0] ? 0f : Mathf.Clamp01((age - MarkAt[0]) / (DrawEnd - MarkAt[0]));
        bool triOn = drawn > 0f;
        m_triGlow.enabled = m_triCore.enabled = triOn;
        if (triOn)
        {
            int n = m_triGlow.positionCount;
            for (int i = 0; i < n; i++)
            {
                float t = drawn * i / (n - 1) * 3f;
                int seg = Mathf.Min(2, Mathf.FloorToInt(t));
                var p = Vector3.Lerp(Vertex[seg], Vertex[(seg + 1) % 3], t - seg) + Vector3.up * 0.05f;
                m_triGlow.SetPosition(i, World(p));
                m_triCore.SetPosition(i, World(p));
            }
            float boost = age >= SlamAt ? 2.2f : age >= ShotD ? 1.4f : 1f;
            float hum = 0.9f + 0.1f * Mathf.Sin(age * 30f);
            m_triGlow.widthMultiplier = 0.32f * boost * hum;
            m_triCore.widthMultiplier = 0.08f * boost;
            SetColor(m_triGlow, m_color, 0.85f);
            SetColor(m_triCore, m_core, 1f);
        }

        // 分身どうし・本人をつなぐ光の線（分身のカット。頭の高さ）
        for (int i = 0; i < 3; i++)
        {
            bool on = age >= ShotC + 0.35f && age < SlamAt;
            m_links[i].enabled = on;
            if (!on) continue;
            var a = Vertex[i] + Vector3.up * 0.75f;
            var b = Vertex[(i + 1) % 3] + Vector3.up * 0.75f;
            m_links[i].SetPosition(0, World(a));
            m_links[i].SetPosition(1, World(b));
            m_links[i].widthMultiplier = 0.05f * Random.Range(0.7f, 1.3f);
            SetColor(m_links[i], m_core, 0.7f);
        }

        // 三角形の中：決めで光が満ちる
        float fill = age < ShotD ? 0f : age < SlamAt ? 0.15f * Ease((age - ShotD) / (SlamAt - ShotD)) : Mathf.Lerp(0.7f, 0.4f, Mathf.Clamp01((age - SlamAt) / 0.3f));
        m_fill.gameObject.SetActive(fill > 0.001f);
        m_fillMat.color = new Color(m_color.r, m_color.g, m_color.b, fill);

        // 頂点から立つ光の柱（振り下ろした瞬間から）
        for (int i = 0; i < 3; i++)
        {
            float e = age - SlamAt;
            bool on = e >= 0f;
            m_pillars[i].enabled = on;
            if (!on) continue;
            float up = Ease(e / 0.12f);
            m_pillars[i].SetPosition(0, World(Vertex[i]));
            m_pillars[i].SetPosition(1, World(Vertex[i] + Vector3.up * 14f * up));
            m_pillars[i].widthMultiplier = Mathf.Lerp(1.4f, 0.8f, Mathf.Clamp01(e / 0.3f));
            SetColor(m_pillars[i], Color.Lerp(m_color, Color.white, 0.3f), 0.9f);
        }

        // ハンマーの先の光（作戦のカットで、指している所が光る）
        bool handOn = age >= ShotB && age < ShotC && m_heroPivot != null;
        m_handGlow.gameObject.SetActive(handOn);
        if (handOn)
        {
            var tip = m_heroPivot.TransformPoint(0f, 0f, m_hammerLen * 0.95f);
            AkadaruHeroCutIn.SetBillboard(m_handGlow, tip, camRot, 0.7f + 0.1f * Mathf.Sin(age * 40f), new Color(m_core.r, m_core.g, m_core.b, 0.8f));
            if (dt > 0f)
                for (int k = 0; k < 3; k++)
                    VfxKit.Emit(m_motes, tip, Random.insideUnitSphere * 0.8f, Random.Range(0.03f, 0.06f), 0.3f, m_core);
        }

        // 三角形の中：殲滅の光の粒が噴き上がる
        if (dt > 0f && age >= SlamAt)
        {
            int n = Mathf.RoundToInt(dt * 500f);
            for (int k = 0; k < n; k++)
            {
                float a = Random.value, b = Random.value;
                if (a + b > 1f) { a = 1f - a; b = 1f - b; }
                var p = Vertex[0] + (Vertex[1] - Vertex[0]) * a + (Vertex[2] - Vertex[0]) * b;
                VfxKit.Emit(m_sparks, World(p), Vector3.up * Random.Range(4f, 12f) + Random.insideUnitSphere, Random.Range(0.05f, 0.12f), Random.Range(0.2f, 0.45f),
                    Random.value < 0.5f ? m_color : m_core);
            }
        }
    }

    // 背後の巨大なちえだる（分身のカット）：奥の下からせり上がり、ハンマーを掲げる
    void AnimateGiant(float age)
    {
        if (!m_giant.gameObject.activeSelf) return;
        float u = Ease(Mathf.Clamp01((age - ShotC) / 0.4f));
        m_giant.localPosition = new Vector3(0f, Mathf.Lerp(-5f, 0.6f, u), 15f);
        m_giant.localScale = Vector3.one * 6f;
        m_giant.localRotation = BodyRot(0f, -6f, 0f);
        var gp = AkadaruHeroCutIn.FindChild(m_giant, "HammerPivot");
        if (gp != null) { gp.localPosition = RaisedPose.position; gp.localRotation = RaisedPose.rotation; }
        m_giantMat.color = new Color(m_color.r, m_color.g, m_color.b, 0.4f * u * (0.9f + 0.1f * Mathf.Sin(age * 20f)));
    }

    // ---------------- カメラ ----------------
    protected override void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll)
    {
        roll = 0f;
        if (age < ShotB)
        {
            float u = age / ShotB;
            float follow = m_hero != null ? m_hero.localPosition.y * 0.7f : 0f;
            pos = Vector3.Lerp(new Vector3(0.75f, 0.3f, -2.8f), new Vector3(0.5f, 0.32f, -2.4f), Ease(u)) + Vector3.up * follow * 0.5f;
            look = new Vector3(0.05f, 0.5f + follow, -0.3f);
            fov = 44f;
            roll = -4f;
        }
        else if (age < ShotC)
        {
            // 真上寄りから見下ろして、作戦盤と三角形を見せる（ゆっくり回る）
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            float ang = Mathf.Lerp(-18f, 12f, u) * Mathf.Deg2Rad;
            var center = new Vector3(0f, 0f, 1.6f);
            float r = Mathf.Lerp(4.2f, 3.6f, Ease(u));
            pos = center + new Vector3(Mathf.Sin(ang) * r, Mathf.Lerp(7.5f, 7f, u), -Mathf.Cos(ang) * r);
            look = center;
            fov = 58f;
        }
        else if (age < ShotD)
        {
            // 正面の低い所から。手前に本人、左右の奥に分身、その上に巨大なちえだる
            float u = Mathf.Clamp01((age - ShotC) / (ShotD - ShotC));
            pos = Vector3.Lerp(new Vector3(0f, 0.45f, -4.6f), new Vector3(0f, 0.55f, -4.0f), Ease(u));
            look = new Vector3(0f, 0.75f, 1.5f);
            fov = 62f;
            roll = 3f * Mathf.Sin(u * Mathf.PI);
        }
        else
        {
            // 少し引いて上から：三角形の囲い全体と光の柱
            float u = Mathf.Clamp01((age - ShotD) / (Total - ShotD));
            pos = Vector3.Lerp(new Vector3(0.8f, 3.2f, -5.6f), new Vector3(0.5f, 3.6f, -5.0f), Ease(u));
            look = new Vector3(0f, 0.1f, 1.4f);
            fov = 60f;
            roll = -3f;
        }
    }

    protected override void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin)
    {
        var deep = Color.Lerp(m_color, Color.black, 0.9f);
        var night = new Color(0.02f, 0.03f, 0.06f);
        if (age < ShotB) { baseCol = Color.Lerp(night, deep, 0.5f); raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.22f); spin = -25f; }
        else if (age < ShotC) { baseCol = night; raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.08f); spin = -8f; }
        else if (age < ShotD) { baseCol = deep; raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.35f); spin = -90f; }
        else
        {
            float flash = Mathf.Clamp01(1f - Mathf.Abs(age - SlamAt) / 0.2f);
            baseCol = Color.Lerp(deep, m_color, 0.6f * flash);
            raysCol = new Color(m_color.r, m_color.g, m_color.b, 0.3f + 0.3f * flash);
            spin = -180f;
        }
    }

    protected override float FlashAt(float age)
    {
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Mathf.Max(Spike(age, ShotC, 0.1f), Spike(age, ShotD, 0.08f))));
        flash = Mathf.Max(flash, 0.5f * Spike(age, SlamAt, 0.15f));
        float outro = Mathf.Clamp01((age - OutAt) / 0.08f) * (1f - Mathf.Clamp01((age - (Total - 0.06f)) / 0.06f));
        return Mathf.Max(flash, outro);
    }

    protected override float SpeedLinesAt(float age) => age < ShotB ? 0.5f : age < ShotC ? 0.25f : 0.6f;
    protected override bool LettersWhiteAt(float age) => age >= SlamAt && age < SlamAt + 0.12f;
}
