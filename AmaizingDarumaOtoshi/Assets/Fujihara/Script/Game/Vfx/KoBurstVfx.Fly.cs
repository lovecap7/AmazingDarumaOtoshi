using System.Collections;
using System.Collections.Generic;
using Nakahira;
using UnityEngine;
using UnityEngine.Rendering;

// 11-2. 吹っ飛び（スマブラのような撃墜）
//    1. やられた瞬間：キャラの見た目だけを写し取る（本物のキャラはすぐ消されるので）。
//       ヒットストップの間、写し取った体がその場でブルブル震え、漫画の黒い集中線が一瞬入り、
//       プレイヤーの色のトゲトゲのバーストがはじける
//    2. 吹っ飛ぶ：叩かれた向きへ、回りながら一直線に飛ぶ。炎のようにゆらめく光の尾（黒いふち付き）と、煙を少し残す
//    3. 画面の外へ出たら（出なくても少したったら）、出た所の画面の端から、ステージのほうへ向けて光の柱がドーンと立つ。
//       柱は炎のようにゆらめくふちと、中を流れる光の筋。根元には大きなトゲトゲのバーストと、画面の端に沿った十字の光、
//       ビリビリした放電、火花。カメラが大きく揺れる
//    光の柱・尾はシェーダー Fujihara/VfxKoBeam、トゲトゲは Fujihara/VfxKoBurst（どちらも画像を使わずその場で形を作る）
//    実時間で動かすので、スロー中も同じ速さ
public partial class KoBurstVfx
{
    Material m_koBeamMat, m_koBurstMat, m_focusMat, m_dimMat;

    // キャラ → プレイヤーの色。撃墜されたときには試合の側でキャラとプレイヤーのつながりが外されているので、ふだんから覚えておく
    readonly Dictionary<DarumaCharacter, Color> m_playerColors = new Dictionary<DarumaCharacter, Color>();

    void LateUpdate()
    {
        var match = DarumaMatch.Current;
        if (match == null) return;
        if (m_playerColors.Count > 32) m_playerColors.Clear();   // 消えたキャラがたまりすぎないように
        foreach (var p in match.Players)
            if (p != null && p.Character != null) m_playerColors[p.Character] = MatchVfx.ColorOf(p);
    }

    static Material ShaderMat(Shader shader, string name, int queue)
    {
        if (shader == null) shader = Shader.Find(name);
        if (shader == null) return null;
        return Always(new Material(shader), queue);
    }

    void EnsureFly(MatchVfxSettings s)
    {
        if (m_koBeamMat == null) m_koBeamMat = ShaderMat(s.koBeamShader, "Fujihara/VfxKoBeam", 3100);
        if (m_koBurstMat == null) m_koBurstMat = ShaderMat(s.koBurstShader, "Fujihara/VfxKoBurst", 3090);
        if (m_focusMat == null) m_focusMat = Always(VfxKit.AlphaMat(VfxKit.SpeedLines), 3060);
        if (m_dimMat == null) m_dimMat = Always(VfxKit.AlphaMat(VfxKit.Hole), 3030);   // まわりを暗くする幕（ほかの演出より先＝奥に描く）
    }

    void StartFly(DarumaCharacter c, MatchVfxSettings s, bool canStop)
    {
        Ensure(s);
        EnsureFly(s);
        if (m_koBeamMat == null || m_koBurstMat == null) return;   // シェーダーが見つからない（ふつうは起きない）
        var baked = new List<Mesh>();
        var body = CopyLook(c, baked, out float bodySize);
        if (body == null) return;
        Color pc = s.koBlastColor;
        if (s.koBlastUsePlayerColor && !m_playerColors.TryGetValue(c, out pc)) pc = DaruKingHeroCutIn.PlayerColor(c, s.koBlastColor);
        m_playerColors.Remove(c);
        StartCoroutine(Fly(c, body, baked, bodySize, c.EliminationDirection, pc, s, canStop));
    }

    // キャラの見た目（メッシュ）だけを写し取った物を作る。スクリプト・当たり判定・名前の札などは写さない。
    // 体の真ん中に置いた親の下にまとめるので、親を回すと体の真ん中を中心に回る
    GameObject CopyLook(DarumaCharacter c, List<Mesh> baked, out float bodySize)
    {
        bodySize = 1f;
        var renderers = c.GetComponentsInChildren<Renderer>();
        bool has = false;
        var bounds = new Bounds();
        foreach (var r in renderers)
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy) continue;
            if (!(r is MeshRenderer) && !(r is SkinnedMeshRenderer)) continue;
            if (IsEffect(r)) continue;
            if (r is MeshRenderer && (r.GetComponent<MeshFilter>() == null || r.GetComponent<MeshFilter>().sharedMesh == null)) continue;
            if (!has) { bounds = r.bounds; has = true; }
            else bounds.Encapsulate(r.bounds);
        }
        if (!has) return null;
        bodySize = Mathf.Max(0.5f, bounds.extents.magnitude);

        var root = new GameObject("KoFlyer");
        root.transform.SetParent(transform, false);
        root.transform.position = bounds.center;
        var block = new MaterialPropertyBlock();
        foreach (var r in renderers)
        {
            if (!r.enabled || !r.gameObject.activeInHierarchy || IsEffect(r)) continue;
            Mesh mesh;
            Vector3 scale;
            if (r is SkinnedMeshRenderer skinned)
            {
                // 動いている形のまま固める（大きさも含めて焼き込むので、倍率は 1）
                mesh = new Mesh { name = "KoFlyerBaked" };
                skinned.BakeMesh(mesh, true);
                baked.Add(mesh);
                scale = Vector3.one;
            }
            else if (r is MeshRenderer)
            {
                var mf = r.GetComponent<MeshFilter>();
                if (mf == null || mf.sharedMesh == null) continue;
                mesh = mf.sharedMesh;
                scale = r.transform.lossyScale;
            }
            else continue;

            var part = new GameObject(r.name);
            part.transform.SetParent(root.transform, false);
            part.transform.SetPositionAndRotation(r.transform.position, r.transform.rotation);
            part.transform.localScale = scale;
            part.AddComponent<MeshFilter>().sharedMesh = mesh;
            var pr = part.AddComponent<MeshRenderer>();
            pr.sharedMaterials = r.sharedMaterials;
            // プレイヤーの色などを MaterialPropertyBlock で付けている場合も、同じ色になるよう写す
            if (r.HasPropertyBlock())
            {
                r.GetPropertyBlock(block);
                pr.SetPropertyBlock(block);
            }
            pr.shadowCastingMode = ShadowCastingMode.Off;
        }
        return root;
    }

    // 体に付いている演出用の板（毒の輪・泡など）か。元のキャラと一緒にマテリアルが消えてピンクになるので、写し取らない
    static bool IsEffect(Renderer r)
    {
        var m = r.sharedMaterial;
        return m == null || m.renderQueue >= (int)RenderQueue.Transparent;
    }

    void CleanupFlyer(GameObject body, List<Mesh> baked)
    {
        if (body != null) Destroy(body);
        foreach (var m in baked) if (m != null) Destroy(m);
    }

    // ---- シェーダーの値をまとめて入れる ----
    static void SetKoColors(Material m, Color main, MatchVfxSettings s, float fade, float time)
    {
        m.SetColor("_Color", main);
        m.SetColor("_CoreColor", s.koBurstBoltColor);
        m.SetColor("_OutlineColor", s.koBurstOutlineColor);
        m.SetFloat("_Intensity", s.glowIntensity);
        m.SetFloat("_Fade", Mathf.Clamp01(fade));
        m.SetFloat("_T", time);
    }

    // 光の柱：根元（root）からステージのほう（dir）へ伸びる、カメラを向いた板
    static void SetBeam(GameObject quad, Camera cam, Vector3 root, Vector3 dir, float length, float width)
    {
        quad.transform.position = root + dir * (length * 0.5f);
        quad.transform.rotation = Quaternion.LookRotation(cam.transform.forward, dir);
        quad.transform.localScale = new Vector3(width, Mathf.Max(0.001f, length), 1f);
    }

    // カメラを向いた板を、位置・大きさだけ合わせる（色はシェーダーの値で付ける）
    static void Face(GameObject quad, Camera cam, Vector3 at, float size)
    {
        quad.transform.position = at;
        quad.transform.rotation = Quaternion.LookRotation(cam.transform.forward, cam.transform.up);
        quad.transform.localScale = Vector3.one * Mathf.Max(0.001f, size);
    }

    IEnumerator Fly(DarumaCharacter victim, GameObject body, List<Mesh> baked, float bodySize, Vector3 dir, Color pc, MatchVfxSettings s, bool canStop)
    {
        // 即死の大爆発が出る撃墜なら、吹っ飛ばさない（大爆発のほうを見せる）
        yield return null;
        var cam = Camera.main;
        if (ReferenceEquals(KillExplosionVfx.LastBigKill, victim) || cam == null)
        {
            CleanupFlyer(body, baked);
            yield break;
        }

        bodySize *= s.koFlyScale;   // ここから先の bodySize はエフェクトの大きさにだけ使う（飛ぶ体はそのまま）
        Vector3 start = body.transform.position;
        Color hot = s.koBurstBoltColor;
        Color outline = s.koBurstOutlineColor;
        float seed = Random.Range(0f, 100f);
        float hitDepth = Mathf.Max(2f, cam.WorldToViewportPoint(start).z);
        float hitH = 2f * hitDepth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);   // そこでの画面の高さ（m）

        var shaker = cam.GetComponent<Nakagawa.CameraShake>();
        if (shaker != null && s.koBurstShake > 0f) shaker.Shake(new Nakagawa.CameraShake.ShakeSettings(s.koBurstShake * 0.8f, 0.3f));
        // 漫画のインパクトのコマ（一瞬まっ黒 → 白黒反転。KoBurstVfx.Ink.cs）
        AddImpactOnly(start, pc);

        Vector3 flat = dir;
        flat.y = 0f;
        if (flat.sqrMagnitude < 0.0001f) { float a = Random.Range(0f, Mathf.PI * 2f); flat = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)); }
        flat.Normalize();
        Vector3 vel = (flat + Vector3.up * s.koFlyUp).normalized * s.koFlySpeed;

        // 火花：吹っ飛ぶ向きへ
        for (int i = 0; i < 14; i++)
        {
            Vector3 d = (vel.normalized + Random.insideUnitSphere * 0.7f).normalized;
            VfxKit.Emit(m_spark, start, d * Random.Range(12f, 24f), Random.Range(0.14f, 0.22f), Random.Range(0.18f, 0.32f),
                Random.value < 0.5f ? hot : pc);
        }

        // 1. やられた瞬間：トゲトゲのバースト・白い光・漫画の黒い集中線
        var hitBurst = MakeQuad("KoHitBurst", m_koBurstMat);
        var hitBurstMat = hitBurst.GetComponent<MeshRenderer>().material;
        hitBurstMat.SetFloat("_Seed", seed);
        hitBurstMat.SetFloat("_Spikes", 14f);
        var flash = MakeQuad("KoHitFlash", m_glowMat);
        var focus = MakeQuad("KoFocusLines", m_focusMat);
        var dim = MakeQuad("KoDim", m_dimMat);
        float hitTime = 0f;
        float freeze = Mathf.Max(0.06f, s.koHitStop ? s.koHitStopTime : 0f, s.koFlyFreezeTime);
        float hitFxTime = freeze + 0.22f;

        // 決め打ち：画面全体をピタッと止める（ふつうのヒットストップより長く）
        object stopOwner = null;
        if (canStop && s.koFlyFreezeTime > 0f)
        {
            stopOwner = new object();
            m_stopOwners.Add(stopOwner);
            TimeStop.Begin(stopOwner, s.koHitStopScale);
        }

        // 止めている間は、その場でブルブル震え、色がチカチカ変わる白い光が明滅する
        for (float t = 0f; t < freeze && cam != null; t += Time.unscaledDeltaTime)
        {
            body.transform.position = start + Random.insideUnitSphere * 0.12f * bodySize;
            hitTime += Time.unscaledDeltaTime;
            UpdateHit(hitBurst, hitBurstMat, flash, focus, dim, cam, start, bodySize, hitH, hitTime, freeze, hitFxTime, pc, hot, s);
            yield return null;
        }
        body.transform.position = start;
        if (stopOwner != null)
        {
            TimeStop.End(stopOwner);
            m_stopOwners.Remove(stopOwner);
        }

        // 飛び出す瞬間の衝撃の輪（飛ぶ向きに垂直な輪。黒いふち付き）
        var boomDark = MakeQuad("KoBoomOutline", m_shockDarkMat);
        var boom = MakeQuad("KoBoom", m_shockGlowMat);
        Quaternion boomRot = Quaternion.LookRotation(vel.normalized);
        float boomTime = 0.28f;

        // 2. 吹っ飛ぶ：回りながら一直線に。光の尾（シェーダーでゆらめく）と煙を少し残す
        Material trailMat = null;
        if (s.koFlyTrailTime > 0f)
        {
            var tgo = new GameObject("KoTrail");
            tgo.transform.SetParent(body.transform, false);
            var tr = tgo.AddComponent<TrailRenderer>();
            tr.material = new Material(m_koBeamMat) { renderQueue = m_koBeamMat.renderQueue };
            trailMat = tr.material;
            trailMat.SetFloat("_UVSwap", 1f);
            trailMat.SetFloat("_Seed", seed);
            trailMat.SetFloat("_Speed", 1.6f);
            tr.time = s.koFlyTrailTime;
            tr.minVertexDistance = 0.1f;
            tr.alignment = LineAlignment.View;
            tr.textureMode = LineTextureMode.Stretch;
            tr.widthMultiplier = bodySize * 2.6f;
            tr.widthCurve = AnimationCurve.Constant(0f, 1f, 1f);   // 細くしていくのはシェーダーがやる
            tr.shadowCastingMode = ShadowCastingMode.Off;
            tr.receiveShadows = false;
        }
        var inkOuter = TrailLine("KoFlyInkOuter", VfxKit.Mat(TrailBrush()), 3065);
        var inkMid = TrailLine("KoFlyInkMid", VfxKit.Mat(TrailBrush()), 3066);
        var inkCore = TrailLine("KoFlyInkCore", VfxKit.AddMat(VfxKit.Beam, s.glowIntensity * 1.6f), 3067);
        var inkPath = new List<Vector3> { start };
        Vector3 axis = Random.onUnitSphere;
        float puff = 0f;
        bool exited = false;
        Vector3 vp = Vector3.zero;
        float flyTime = 0f;
        for (float t = 0f; t < s.koFlyMaxTime; t += Time.unscaledDeltaTime)
        {
            if (cam == null) break;   // 途中でシーンが切り替わって、カメラが無くなった
            float dt = Time.unscaledDeltaTime;
            flyTime += dt;
            body.transform.position += vel * dt;
            body.transform.Rotate(axis, s.koFlySpin * dt, Space.World);
            // 筆跡：通った道をなぞる（頭の所が太い）
            inkPath.Add(body.transform.position);
            float inkW = bodySize * 2.2f;
            SetTrail(inkOuter, inkPath, inkW * 1.25f, new Color(0.03f, 0.02f, 0.03f, 0.95f));
            SetTrail(inkMid, inkPath, inkW, new Color(pc.r, pc.g, pc.b, 1f));
            SetTrail(inkCore, inkPath, inkW * 0.3f, Color.Lerp(pc, Color.white, 0.6f));
            // 体のまわりに火花（後ろへ散る）
            for (int i = 0; i < 5; i++)
                VfxKit.Emit(m_spark, body.transform.position + Random.insideUnitSphere * bodySize * 0.4f, -vel * Random.Range(0.05f, 0.2f) + Random.insideUnitSphere * 3f,
                    Random.Range(0.1f, 0.22f) * bodySize, Random.Range(0.15f, 0.35f), i % 2 == 0 ? hot : pc);
            if (trailMat != null) SetKoColors(trailMat, pc, s, 1f, flyTime);

            // やられた瞬間の演出の続き（すぐ消える）
            hitTime += dt;
            if (hitBurst != null)
            {
                UpdateHit(hitBurst, hitBurstMat, flash, focus, dim, cam, start, bodySize, hitH, hitTime, freeze, hitFxTime, pc, hot, s);
                if (hitTime >= hitFxTime) { Kill(hitBurst); Kill(flash); Kill(focus); Kill(dim); hitBurst = null; }
            }

            // 衝撃の輪：飛び出した所から、一気に広がって消える
            if (boom != null)
            {
                float bu = Mathf.Clamp01(flyTime / boomTime);
                float br = bodySize * Mathf.Lerp(0.8f, 5f, 1f - Mathf.Pow(1f - bu, 3f));
                float ba = (1f - bu) * (1f - bu);
                foreach (var q in new[] { boomDark, boom })
                {
                    q.transform.position = start + vel.normalized * bodySize * 1.2f * bu;
                    q.transform.rotation = boomRot;
                    q.transform.localScale = Vector3.one * (q == boomDark ? br * 1.06f : br);
                }
                boomDark.GetComponent<MeshRenderer>().material.color = new Color(outline.r, outline.g, outline.b, outline.a * ba);
                boom.GetComponent<MeshRenderer>().material.color = new Color(pc.r, pc.g, pc.b, ba);
                if (bu >= 1f) { Kill(boomDark); Kill(boom); boom = null; }
            }

            // 煙の尾：大きめの煙のかたまりを、すき間なく次々に残す（最初ほど大きい）
            puff -= dt;
            if (puff <= 0f)
            {
                puff = 0.03f;
                float big = Mathf.Lerp(1.6f, 1f, Mathf.Clamp01(flyTime / 0.4f));
                VfxKit.Emit(m_smoke, body.transform.position - vel * 0.01f, Random.insideUnitSphere * 0.6f,
                    Random.Range(0.9f, 1.25f) * bodySize * big, Random.Range(0.45f, 0.65f), new Color(0.86f, 0.85f, 0.84f, 0.6f));
            }

            vp = cam.WorldToViewportPoint(body.transform.position);
            if (vp.z <= 0f || vp.x < -0.02f || vp.x > 1.02f || vp.y < -0.02f || vp.y > 1.02f) { exited = true; break; }
            yield return null;
        }
        if (hitBurst != null) { Kill(hitBurst); Kill(flash); Kill(focus); Kill(dim); }
        if (boom != null) { Kill(boomDark); Kill(boom); }

        // シーンが切り替わっていたら、続き（光の柱）は出さずに片付けて終わる
        if (cam == null)
        {
            CleanupFlyer(body, baked);
            if (trailMat != null) Destroy(trailMat);
            foreach (var lr in new[] { inkOuter, inkMid, inkCore }) { Destroy(lr.sharedMaterial); Destroy(lr.gameObject); }
            yield break;
        }

        // 3. 画面の端から光の柱
        Vector3 pos = body.transform.position;
        Vector3 va = cam.WorldToViewportPoint(pos);
        Vector3 vb = cam.WorldToViewportPoint(pos + vel * 0.02f);
        var sd = new Vector2((vb.x - va.x) * cam.aspect, vb.y - va.y);
        if (sd.sqrMagnitude < 1e-8f) sd = Vector2.up;
        sd.Normalize();
        Vector2 edge = exited ? new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y)) : EdgeAlong(new Vector2(vp.x, vp.y), sd, cam.aspect);
        float depth = Mathf.Max(2f, Mathf.Abs(vp.z));
        CleanupFlyer(body, baked);
        if (trailMat != null) Destroy(trailMat);
        StartCoroutine(FadeInk(inkOuter, inkMid, inkCore, inkPath, bodySize * 2.2f, pc));
        yield return Blast(cam, edge, depth, sd, pc, s, seed);
    }

    // 飛び終わった筆跡：少し残してから、細くなって消える
    IEnumerator FadeInk(LineRenderer outer, LineRenderer mid, LineRenderer core, List<Vector3> path, float width, Color pc)
    {
        const float hold = 0.25f, fade = 0.5f;
        var light = Color.Lerp(pc, Color.white, 0.6f);
        for (float t = 0f; t < hold + fade; t += Time.unscaledDeltaTime)
        {
            float a = 1f - Mathf.Clamp01((t - hold) / fade);
            float thin = Mathf.Lerp(1f, 0.35f, Mathf.Clamp01(t / (hold + fade)));
            if (path.Count >= 2)
            {
                SetTrail(outer, path, width * 1.25f * thin, new Color(0.03f, 0.02f, 0.03f, 0.95f * a));
                SetTrail(mid, path, width * thin, new Color(pc.r, pc.g, pc.b, a));
                SetTrail(core, path, width * 0.3f * thin, new Color(light.r, light.g, light.b, a));
            }
            yield return null;
        }
        foreach (var lr in new[] { outer, mid, core }) { Destroy(lr.sharedMaterial); Destroy(lr.gameObject); }
    }

    // やられた瞬間の演出（トゲトゲ・白い光・集中線）を、経過時間 t に合わせる
    void UpdateHit(GameObject burst, Material burstMat, GameObject flash, GameObject focus, GameObject dim, Camera cam, Vector3 at, float bodySize, float screenH,
        float t, float freeze, float total, Color pc, Color hot, MatchVfxSettings s)
    {
        float u = Mathf.Clamp01(t / total);
        // まわりを暗くする：止まった瞬間にサッと暗くなり、飛び出したらすぐ戻る
        float da = t < freeze ? Mathf.Clamp01(t / 0.04f) : 1f - Mathf.Clamp01((t - freeze) / 0.15f);
        Face(dim, cam, at, screenH * 3.2f);
        dim.GetComponent<MeshRenderer>().material.color = new Color(0f, 0f, 0f, s.koFlyDim * da);
        // トゲトゲ：一気にはじけて、少し大きくなりながら消える
        float grow = 1f - Mathf.Pow(1f - Mathf.Clamp01(t / 0.08f), 3f);
        Face(burst, cam, at, bodySize * 7f);
        burstMat.SetFloat("_Grow", Mathf.Lerp(0.15f, 1f, grow) * Mathf.Lerp(1f, 1.15f, u));
        SetKoColors(burstMat, pc, s, u < 0.5f ? 1f : 1f - (u - 0.5f) / 0.5f, t);
        // 光：止まっている間、白とプレイヤーの色でチカチカ明滅する
        float pop = t < freeze ? 1f : Mathf.Clamp01(1f - (t - freeze) / 0.08f);
        Color fc = (Mathf.FloorToInt(t / 0.04f) % 2 == 0) ? hot : Color.Lerp(pc, hot, 0.3f);
        SetQuad(flash, at, bodySize * (t < freeze ? 3.2f + Random.Range(0f, 0.8f) : 4f), new Color(fc.r, fc.g, fc.b, pop));
        // 集中線：画面いっぱいに一瞬。少し縮みながら消える
        float fa = u < 0.35f ? 0.85f : 0.85f * (1f - (u - 0.35f) / 0.65f);
        Face(focus, cam, at, screenH * Mathf.Lerp(2.4f, 1.9f, u));
        focus.GetComponent<MeshRenderer>().material.color = new Color(0f, 0f, 0f, fa);
    }

    // 画面の中の点 p から、画面の向き dir（横は画面の縦横比をかけた向き）へ進んで、画面の端に着く点
    static Vector2 EdgeAlong(Vector2 p, Vector2 dir, float aspect)
    {
        p = new Vector2(Mathf.Clamp01(p.x), Mathf.Clamp01(p.y));
        var d = new Vector2(dir.x / aspect, dir.y);
        float tx = d.x > 1e-5f ? (1f - p.x) / d.x : d.x < -1e-5f ? -p.x / d.x : float.MaxValue;
        float ty = d.y > 1e-5f ? (1f - p.y) / d.y : d.y < -1e-5f ? -p.y / d.y : float.MaxValue;
        float t = Mathf.Min(tx, ty);
        if (t == float.MaxValue) t = 0f;
        var e = p + d * t;
        return new Vector2(Mathf.Clamp01(e.x), Mathf.Clamp01(e.y));
    }

    IEnumerator Blast(Camera cam, Vector2 edgeVp, float depth, Vector2 screenDir, Color pc, MatchVfxSettings s, float seed)
    {
        float h = 2f * depth * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * s.koFlyScale;   // その奥行きでの画面の高さ（m）× 大きさの倍率
        Vector3 right = cam.transform.right, up = cam.transform.up;
        Vector3 edge = cam.ViewportToWorldPoint(new Vector3(edgeVp.x, edgeVp.y, depth));
        Vector3 inward = -(right * screenDir.x + up * screenDir.y).normalized;   // 吹っ飛んだ向きの反対 = ステージのほう
        Vector3 side = Vector3.Cross(cam.transform.forward, inward).normalized;   // 画面の端に沿った向き
        Color hot = s.koBurstBoltColor;
        Color outline = s.koBurstOutlineColor;
        float length = s.koBlastLength * h;
        float width = s.koBlastWidth * h;
        float time = s.koBlastTime;
        float k = h / 22f;

        if (shakerOf(cam) is Nakagawa.CameraShake shaker && s.koBlastShake > 0f) shaker.Shake(new Nakagawa.CameraShake.ShakeSettings(s.koBlastShake, 0.5f));

        // 火花：根元からステージのほうへ扇形に
        for (int i = 0; i < 18; i++)
        {
            Vector3 d = (inward + (right * Random.Range(-1f, 1f) + up * Random.Range(-1f, 1f)) * 0.7f).normalized;
            VfxKit.Emit(m_spark, edge, d * Random.Range(0.8f, 1.6f) * h, Random.Range(0.012f, 0.02f) * h, Random.Range(0.25f, 0.45f),
                Random.value < 0.5f ? hot : pc);
        }

        // 光の柱（太い本体）と、画面の端に沿った十字の光（左右へ短く）
        var beam = MakeQuad("KoBlast", m_koBeamMat);
        var flareA = MakeQuad("KoBlastFlareA", m_koBeamMat);
        var flareB = MakeQuad("KoBlastFlareB", m_koBeamMat);
        var beamMat = beam.GetComponent<MeshRenderer>().material;
        var flareAMat = flareA.GetComponent<MeshRenderer>().material;
        var flareBMat = flareB.GetComponent<MeshRenderer>().material;
        beamMat.SetFloat("_Seed", seed); beamMat.SetFloat("_Speed", 1f);
        flareAMat.SetFloat("_Seed", seed + 11f); flareAMat.SetFloat("_Speed", 1.4f);
        flareBMat.SetFloat("_Seed", seed + 23f); flareBMat.SetFloat("_Speed", 1.4f);
        // 根元のトゲトゲ
        var burst = MakeQuad("KoBlastBurst", m_koBurstMat);
        var burstMat = burst.GetComponent<MeshRenderer>().material;
        burstMat.SetFloat("_Seed", seed + 5f);
        burstMat.SetFloat("_Spikes", 20f);
        var flash = MakeQuad("KoBlastFlash", m_glowMat);
        // ビリビリした放電
        var arcs = new List<Arc>();
        for (int i = 0; i < 5; i++)
        {
            var arc = MakeArc(Vector2.right, h * Random.Range(0.08f, 0.14f), 0.6f, k);
            arc.crawl = true;
            arcs.Add(arc);
        }
        var on = new bool[arcs.Count];
        float interval = Mathf.Max(0.01f, s.koBurstBoltFlickerInterval);
        float reshape = 0f;

        for (float t = 0f; t < time && cam != null; t += Time.unscaledDeltaTime)
        {
            float u = t / time;
            float alpha = u < 0.55f ? 1f : 1f - (u - 0.55f) / 0.45f;

            // 柱：一瞬で伸び、はじめに太くふくらんでから細くなる
            float len = length * (1f - Mathf.Pow(1f - Mathf.Clamp01(u / 0.1f), 3f));
            float wMul = u < 0.06f ? Mathf.Lerp(0.5f, 1.5f, u / 0.06f) : Mathf.Lerp(1.5f, 0.45f, (u - 0.06f) / 0.94f);
            SetBeam(beam, cam, edge, inward, len, width * 1.5f * wMul);
            SetKoColors(beamMat, pc, s, alpha, t);
            // 十字の光：画面の端に沿って左右へ。柱より早く消える
            float fu = Mathf.Clamp01(u / 0.55f);
            float flen = h * 0.32f * (1f - Mathf.Pow(1f - Mathf.Clamp01(fu / 0.15f), 3f));
            float fw = width * 0.7f * Mathf.Lerp(1.2f, 0.3f, fu);
            SetBeam(flareA, cam, edge, side, flen, fw);
            SetBeam(flareB, cam, edge, -side, flen, fw);
            SetKoColors(flareAMat, pc, s, 1f - fu, t);
            SetKoColors(flareBMat, pc, s, 1f - fu, t);

            // 根元：トゲトゲがはじけ、パッと光る
            float ru = Mathf.Clamp01(u / 0.7f);
            float rGrow = 1f - Mathf.Pow(1f - Mathf.Clamp01(ru / 0.15f), 3f);
            Face(burst, cam, edge, h * 0.75f);
            burstMat.SetFloat("_Grow", Mathf.Lerp(0.15f, 1f, rGrow) * Mathf.Lerp(1f, 1.1f, ru));
            SetKoColors(burstMat, pc, s, ru < 0.4f ? 1f : 1f - (ru - 0.4f) / 0.6f, t);
            float pop = Mathf.Clamp01(1f - t / 0.2f);
            SetQuad(flash, edge, h * 0.5f, new Color(hot.r, hot.g, hot.b, pop));

            // 放電
            reshape -= Time.unscaledDeltaTime;
            if (reshape <= 0f)
            {
                reshape = interval;
                for (int i = 0; i < arcs.Count; i++) on[i] = Random.value > Mathf.Lerp(0.1f, 0.8f, u);
                foreach (var arc in arcs) ShapeArc(arc, edge, right, up, 1f, k);
            }
            for (int i = 0; i < arcs.Count; i++) ColorArc(arcs[i], hot, pc, outline, on[i] ? alpha * Random.Range(0.75f, 1f) : 0f);
            yield return null;
        }

        foreach (var arc in arcs) { Destroy(arc.dark.gameObject); Destroy(arc.halo.gameObject); Destroy(arc.core.gameObject); }
        Kill(beam); Kill(flareA); Kill(flareB); Kill(burst); Kill(flash);
    }

    static Nakagawa.CameraShake shakerOf(Camera cam) => cam != null ? cam.GetComponent<Nakagawa.CameraShake>() : null;
}
