using System;
using System.Collections.Generic;
using Nakahira;
using UnityEngine;
using UnityEngine.SceneManagement;
using Random = System.Random;

namespace Nakagawa
{
    // ギミックの粒子の見た目
    public enum GimmickBurstLook
    {
        // 設定から決める(加算 + 引き伸ばし = 火花 / 加算 = きらめき / 半透明 = 煙)
        Auto,
        // 飾りのない単色の粒(以前からの見た目)
        Plain,
        // 先の細い火花
        Spark,
        // 十字に光るきらめき
        Glow,
        // ふくらんで消える土煙
        Smoke,
        // 角ばった破片と土煙
        Debris,
        // ひらひら落ちる紙吹雪
        Paper,
        // 氷のかけらと冷気
        Ice,
        // しずく
        Droplet,
    }

    // ギミックのエフェクトで使う絵・マテリアル・メッシュ(どれも最初に使うときに作り、全体で使い回す)
    //  ・粒子の絵は白で描く。色は粒子の色(GimmickBurstSettings の ColorA・ColorB)が掛かる
    //  ・メッシュは床に平らで半径1。EffectMeshes の円・輪・筒と同じ使い方で差し替えられる
    public static class GimmickFx
    {
        //========================================
        // 粒子の見た目
        //========================================

        public static GimmickBurstLook Resolve(GimmickBurstLook look, bool additive, bool stretch)
        {
            if (look != GimmickBurstLook.Auto) return look;
            if (!additive) return GimmickBurstLook.Smoke;
            return stretch ? GimmickBurstLook.Spark : GimmickBurstLook.Glow;
        }

        // 粒子に見た目を付ける(数・速さ・色・出る形は、呼ぶ側が先に決めておく)
        public static void ApplyLook(ParticleSystem ps, GimmickBurstLook look)
        {
            var main = ps.main;
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            float speed = main.startSpeed.constantMax;
            switch (look)
            {
                case GimmickBurstLook.Spark:
                    renderer.sharedMaterial = SparkMaterial;
                    ScaleSize(ref main, 1.25f);
                    renderer.renderMode = ParticleSystemRenderMode.Stretch;
                    renderer.velocityScale = 0.09f;
                    renderer.lengthScale = 3.6f;
                    SetColor(ps, new Color(1.0f, 0.62f, 0.35f), 1.0f, 1.0f, 0.55f);
                    SetSize(ps, Curve(1.0f, 0.75f, 0.1f));
                    Drag(ps, speed * 0.3f, 0.16f);
                    break;

                case GimmickBurstLook.Glow:
                    renderer.sharedMaterial = TwinkleMaterial;
                    ScaleSize(ref main, 3.0f);
                    Spin(ps, 60.0f);
                    SetColor(ps, Color.white, 1.0f, 0.9f, 0.6f);
                    SetSize(ps, Curve(0.35f, 1.0f, 0.0f));
                    Drag(ps, speed * 0.3f, 0.12f);
                    break;

                case GimmickBurstLook.Smoke:
                    renderer.sharedMaterial = SmokeMaterial;
                    ScaleSize(ref main, 4.6f);
                    // 床に半分埋まって下が切れないよう、絵を少し上へずらす
                    renderer.pivot = new Vector3(0.0f, 0.4f, 0.0f);
                    ScaleLifetime(ref main, 1.5f);
                    // 煙は落ちない(落ちる設定は、沈む程度に弱める)
                    if (main.gravityModifier.constant > 0.0f) main.gravityModifier = main.gravityModifier.constant * 0.15f;
                    Sheet(ps);
                    Spin(ps, 35.0f);
                    SetColor(ps, Color.white, 0.8f, 0.55f, 0.35f);
                    SetSize(ps, Curve(0.45f, 1.0f, 1.3f));
                    Drag(ps, speed * 0.12f, 0.16f);
                    break;

                case GimmickBurstLook.Debris:
                    renderer.sharedMaterial = ChipMaterial;
                    ScaleSize(ref main, 1.5f);
                    ScaleLifetime(ref main, 1.3f);
                    main.gravityModifier = Mathf.Max(1.6f, main.gravityModifier.constant);
                    Sheet(ps);
                    Spin(ps, 420.0f);
                    SetColor(ps, Color.white, 1.0f, 1.0f, 0.75f);
                    SetSize(ps, Curve(1.0f, 0.95f, 0.6f));
                    break;

                case GimmickBurstLook.Ice:
                    renderer.sharedMaterial = IceMaterial;
                    ScaleSize(ref main, 3.8f);
                    ScaleLifetime(ref main, 1.4f);
                    main.gravityModifier = Mathf.Max(1.4f, main.gravityModifier.constant);
                    Sheet(ps);
                    Spin(ps, 360.0f);
                    SetColor(ps, Color.white, 1.0f, 1.0f, 0.75f);
                    SetSize(ps, Curve(1.0f, 0.95f, 0.5f));
                    break;

                case GimmickBurstLook.Droplet:
                    renderer.sharedMaterial = DropletMaterial;
                    ScaleSize(ref main, 1.4f);
                    ScaleLifetime(ref main, 1.2f);
                    main.gravityModifier = Mathf.Max(1.5f, main.gravityModifier.constant);
                    renderer.renderMode = ParticleSystemRenderMode.Stretch;
                    renderer.velocityScale = 0.05f;
                    renderer.lengthScale = 1.15f;
                    SetColor(ps, Color.white, 1.0f, 1.0f, 0.8f);
                    SetSize(ps, Curve(1.0f, 0.85f, 0.4f));
                    break;

                case GimmickBurstLook.Paper:
                    renderer.sharedMaterial = PaperMaterial;
                    ScaleSize(ref main, 1.4f);
                    ScaleLifetime(ref main, 2.4f);
                    main.gravityModifier = Mathf.Clamp(main.gravityModifier.constant, 0.25f, 0.45f);
                    main.startRotation3D = true;
                    main.startRotationX = main.startRotationY = main.startRotationZ = new ParticleSystem.MinMaxCurve(0.0f, Mathf.PI * 2.0f);
                    var spin = ps.rotationOverLifetime;
                    spin.enabled = true;
                    spin.separateAxes = true;
                    spin.x = spin.y = new ParticleSystem.MinMaxCurve(-7.0f, 7.0f);
                    spin.z = new ParticleSystem.MinMaxCurve(-2.0f, 2.0f);
                    SetColor(ps, Color.white, 1.0f, 1.0f, 0.8f);
                    SetSize(ps, Curve(1.0f, 1.0f, 0.8f));
                    Drag(ps, 1.2f, 0.12f);
                    break;
            }
        }

        // 扇風機の風: 風下へ流れる細い筋にする
        public static void StyleWind(ParticleSystem ps)
        {
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.07f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.85f, 0.93f, 0.97f, 0.22f), new Color(1.0f, 1.0f, 1.0f, 0.42f));
            SetColor(ps, Color.white, 0.0f, 1.0f, 0.5f);
            var renderer = ps.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = SparkMaterial;
            renderer.renderMode = ParticleSystemRenderMode.Stretch;
            renderer.velocityScale = 0.3f;
            renderer.lengthScale = 1.0f;
            // 筋が少しうねる
            var noise = ps.noise;
            noise.enabled = true;
            noise.strength = 0.35f;
            noise.frequency = 0.35f;
            noise.scrollSpeed = 0.4f;
        }

        static void ScaleSize(ref ParticleSystem.MainModule main, float k)
        {
            main.startSize = new ParticleSystem.MinMaxCurve(main.startSize.constantMin * k, main.startSize.constantMax * k);
        }

        static void ScaleLifetime(ref ParticleSystem.MainModule main, float k)
        {
            main.startLifetime = new ParticleSystem.MinMaxCurve(main.startLifetime.constantMin * k, main.startLifetime.constantMax * k);
        }

        // 出た直後だけ速く、すぐに limit まで落ちる(はじけた勢いを出す)
        static void Drag(ParticleSystem ps, float limit, float dampen)
        {
            var v = ps.limitVelocityOverLifetime;
            v.enabled = true;
            v.limit = Mathf.Max(0.05f, limit);
            v.dampen = dampen;
        }

        static void Spin(ParticleSystem ps, float degreesPerSecond)
        {
            var main = ps.main;
            main.startRotation = new ParticleSystem.MinMaxCurve(0.0f, Mathf.PI * 2.0f);
            var spin = ps.rotationOverLifetime;
            spin.enabled = true;
            float r = degreesPerSecond * Mathf.Deg2Rad;
            spin.z = new ParticleSystem.MinMaxCurve(-r, r);
        }

        // 2×2 に並べた絵から、粒ごとに1つ選ぶ
        static void Sheet(ParticleSystem ps)
        {
            var sheet = ps.textureSheetAnimation;
            sheet.enabled = true;
            sheet.numTilesX = sheet.numTilesY = 2;
            sheet.frameOverTime = 0.0f;
            sheet.startFrame = new ParticleSystem.MinMaxCurve(0.0f, 0.999f);
        }

        // 白 → end の色へ変わりながら、不透明度が from → middle(時刻 at)→ 0 になる
        static void SetColor(ParticleSystem ps, Color end, float from, float middle, float at)
        {
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0.0f), new GradientColorKey(Color.white, 0.3f), new GradientColorKey(end, 1.0f) },
                new[] { new GradientAlphaKey(from, 0.0f), new GradientAlphaKey(middle, at), new GradientAlphaKey(0.0f, 1.0f) });
            var color = ps.colorOverLifetime;
            color.enabled = true;
            color.color = gradient;
        }

        static void SetSize(ParticleSystem ps, AnimationCurve curve)
        {
            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1.0f, curve);
        }

        static AnimationCurve Curve(float start, float middle, float end)
        {
            return new AnimationCurve(new Keyframe(0.0f, start), new Keyframe(0.35f, middle), new Keyframe(1.0f, end));
        }

        // 紙吹雪の色: 設定の2色に、金と生成りを混ぜる
        public static ParticleSystem.MinMaxGradient PaperColors(Color a, Color b)
        {
            Color gold = new Color(0.93f, 0.74f, 0.30f), cream = new Color(0.97f, 0.93f, 0.82f);
            var g = new Gradient { mode = GradientMode.Fixed };
            g.SetKeys(
                new[] { new GradientColorKey(a, 0.3f), new GradientColorKey(gold, 0.55f), new GradientColorKey(b, 0.8f), new GradientColorKey(cream, 1.0f) },
                new[] { new GradientAlphaKey(1.0f, 0.0f), new GradientAlphaKey(1.0f, 1.0f) });
            return new ParticleSystem.MinMaxGradient(g) { mode = ParticleSystemGradientMode.RandomColor };
        }

        //========================================
        // マテリアル
        //========================================

        static readonly Dictionary<string, Material> s_materials = new Dictionary<string, Material>();

        public static Material SparkMaterial => GetMaterial("Spark", true, () => Paint(64, SparkPixel));
        public static Material GlowMaterial => GetMaterial("Glow", true, () => Paint(64, GlowPixel));
        public static Material TwinkleMaterial => GetMaterial("Twinkle", true, () => Paint(64, TwinklePixel));
        public static Material SmokeMaterial => GetMaterial("Smoke", false, BuildSmoke);
        public static Material ChipMaterial => GetMaterial("Chip", false, () => BuildChips(false));
        public static Material IceMaterial => GetMaterial("Ice", false, () => BuildChips(true));
        public static Material DropletMaterial => GetMaterial("Droplet", false, () => Paint(64, DropletPixel));
        public static Material PaperMaterial => GetMaterial("Paper", false, () => Paint(32, PaperPixel));

        static Material GetMaterial(string name, bool additive, Func<Texture2D> texture)
        {
            if (s_materials.TryGetValue(name, out var m) && m != null) return m;
            m = new Material(additive ? EffectMeshes.AdditiveMaterial : EffectMeshes.AlphaMaterial) { name = "GimmickFx_" + name, hideFlags = HideFlags.DontSave };
            var tex = texture();
            tex.name = "GimmickFx_" + name;
            tex.hideFlags = HideFlags.DontSave;
            m.SetTexture("_BaseMap", tex);
            s_materials[name] = m;
            return m;
        }

        // 試合のシーンを読んだときに作っておく(最初の1回の噴き出しで引っかからないように)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Install()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
            Prewarm();
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Prewarm();

        static void Prewarm()
        {
            if (DarumaMatch.Current == null) return;
            foreach (var m in new[] { SparkMaterial, GlowMaterial, TwinkleMaterial, SmokeMaterial, ChipMaterial, IceMaterial, DropletMaterial, PaperMaterial }) _ = m;
        }

        //========================================
        // 粒子の絵(x・y は -1〜1。色は白のまま、明るさと不透明度で描く)
        //========================================

        static Texture2D Paint(int size, Func<float, float, Color> pixel)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            var px = new Color[size * size];
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    px[y * size + x] = pixel((x + 0.5f) / size * 2.0f - 1.0f, (y + 0.5f) / size * 2.0f - 1.0f);
            tex.SetPixels(px);
            tex.Apply(true);
            return tex;
        }

        static Color White(float alpha, float shade = 1.0f) => new Color(shade, shade, shade, Mathf.Clamp01(alpha));
        static float Smooth(float edge0, float edge1, float v) => Mathf.SmoothStep(0.0f, 1.0f, Mathf.InverseLerp(edge0, edge1, v));

        // 引き伸ばすと、両端のとがった筋になる
        static Color SparkPixel(float x, float y)
        {
            float d = Mathf.Abs(x) + Mathf.Abs(y);
            float core = Smooth(0.75f, 0.25f, d);
            float halo = Mathf.Pow(Mathf.Clamp01(1.0f - Mathf.Sqrt(x * x + y * y)), 2.0f);
            return White(core + halo * 0.45f);
        }

        static Color GlowPixel(float x, float y)
        {
            float d = Mathf.Clamp01(1.0f - Mathf.Sqrt(x * x + y * y));
            return White(d * d * (3.0f - 2.0f * d) * d);
        }

        static Color TwinklePixel(float x, float y)
        {
            // 星の形(4つの角がとがる)と、まわりのにじみ
            float star = Mathf.Sqrt(Mathf.Abs(x)) + Mathf.Sqrt(Mathf.Abs(y));
            float d = Mathf.Clamp01(1.0f - Mathf.Sqrt(x * x + y * y));
            return White(Smooth(1.0f, 0.72f, star) + Mathf.Pow(d, 3.0f) * 0.55f);
        }

        static Color DropletPixel(float x, float y)
        {
            float d = Mathf.Sqrt(x * x + y * y);
            // 縁を少し濃く、左上に照り返し
            float shine = Smooth(0.34f, 0.12f, Mathf.Sqrt((x + 0.28f) * (x + 0.28f) + (y - 0.3f) * (y - 0.3f)));
            return White(Smooth(0.95f, 0.78f, d), Mathf.Lerp(Mathf.Lerp(0.92f, 0.70f, d), 1.0f, shine));
        }

        static Color PaperPixel(float x, float y)
        {
            float edge = Mathf.Max(Mathf.Abs(x) / 0.60f, Mathf.Abs(y) / 0.92f);
            return White(Smooth(1.03f, 0.95f, edge), Mathf.Lerp(0.86f, 1.0f, (y + 1.0f) * 0.5f));
        }

        // 2×2 のマスに1つずつ描く
        static Texture2D PaintSheet(int cell, Func<int, float, float, Color> pixel)
        {
            return Paint(cell * 2, (x, y) =>
            {
                int cx = x < 0.0f ? 0 : 1, cy = y < 0.0f ? 0 : 1;
                return pixel(cy * 2 + cx, x * 2.0f - (cx * 2 - 1), y * 2.0f - (cy * 2 - 1));
            });
        }

        // もくもくした煙: 丸をいくつか重ね、上を明るく、下を少し暗くする
        static Texture2D BuildSmoke()
        {
            var rng = new Random(41);
            var puffs = new Vector3[4][];
            for (int i = 0; i < 4; i++)
            {
                puffs[i] = new Vector3[8];
                puffs[i][0] = new Vector3(0.0f, 0.0f, 0.78f);
                for (int k = 1; k < 8; k++)
                {
                    float a = (k - 1 + (float)rng.NextDouble() * 0.6f) / 7.0f * Mathf.PI * 2.0f, r = 0.34f + (float)rng.NextDouble() * 0.12f;
                    puffs[i][k] = new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, 0.40f + (float)rng.NextDouble() * 0.12f);
                }
            }
            return PaintSheet(64, (i, x, y) =>
            {
                float alpha = 0.0f, light = 0.0f;
                foreach (var p in puffs[i])
                {
                    float dx = x - p.x, dy = y - p.y;
                    float inside = 1.0f - Mathf.Sqrt(dx * dx + dy * dy) / p.z;
                    if (inside <= 0.0f) continue;
                    float a = Smooth(0.0f, 0.85f, inside);
                    // 丸ごとに上側を明るくする(ふくらみが見えるように)
                    light = Mathf.Lerp(light, 0.86f + 0.14f * Mathf.Clamp(dy / p.z + inside * 0.4f, -1.0f, 1.0f), a);
                    alpha = 1.0f - (1.0f - alpha) * (1.0f - a);
                }
                float grain = 0.85f + 0.15f * Mathf.PerlinNoise(x * 4.0f + i * 7.0f + 20.0f, y * 4.0f + 20.0f);
                return White(alpha * grain, alpha > 0.0f ? light : 1.0f);
            });
        }

        // 角ばった破片。ice: 中が透けて、縁と面の境目が光る
        static Texture2D BuildChips(bool ice)
        {
            var rng = new Random(ice ? 73 : 59);
            var planes = new Vector3[4][];
            for (int i = 0; i < 4; i++)
            {
                int n = ice ? 5 : 6;
                planes[i] = new Vector3[n];
                float squeeze = ice ? 0.45f : 0.8f;
                for (int k = 0; k < n; k++)
                {
                    float a = (k + (float)rng.NextDouble() * 0.7f) / n * Mathf.PI * 2.0f;
                    float d = Mathf.Lerp(0.55f, 0.85f, (float)rng.NextDouble()) * Mathf.Lerp(squeeze, 1.0f, Mathf.Abs(Mathf.Sin(a)));
                    planes[i][k] = new Vector3(Mathf.Cos(a), Mathf.Sin(a), d);
                }
            }
            return PaintSheet(64, (i, x, y) =>
            {
                float first = float.MaxValue, second = float.MaxValue;
                int face = 0;
                for (int k = 0; k < planes[i].Length; k++)
                {
                    float d = planes[i][k].z - (planes[i][k].x * x + planes[i][k].y * y);
                    if (d < first) { second = first; first = d; face = k; }
                    else if (d < second) second = d;
                }
                float alpha = Smooth(0.0f, 0.07f, first) * (Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) < 0.96f ? 1.0f : 0.0f);
                float shade = 0.68f + 0.32f * (face * 37 % 5) / 4.0f;
                if (!ice) return White(alpha, shade);
                float edge = Mathf.Max(Smooth(0.16f, 0.05f, first), Smooth(0.07f, 0.02f, second - first) * 0.7f);
                return White(alpha * Mathf.Lerp(0.85f, 1.0f, edge), Mathf.Lerp(0.55f + shade * 0.35f, 1.0f, edge));
            });
        }

        //========================================
        // 床に描く形(半径1)
        //========================================

        const int kSegments = 72;
        static readonly Dictionary<string, Mesh> s_meshes = new Dictionary<string, Mesh>();

        // 予告の範囲: 中は薄く、縁に向かって濃くなり、縁の線がくっきり出る
        public static Mesh Zone => GetMesh("Zone", () => Rows(new[] { 0.0f, 0.55f, 0.86f, 0.93f, 0.95f, 0.985f, 1.0f }, new[] { 0.42f, 0.48f, 0.72f, 0.80f, 1.0f, 1.0f, 0.0f }));
        // 輪: 外側に細くくっきりした線、内側ににじみ
        public static Mesh Rim => GetMesh("Rim", () => Rows(new[] { 0.70f, 0.86f, 0.92f, 0.94f, 0.98f, 1.0f }, new[] { 0.0f, 0.16f, 0.30f, 1.0f, 1.0f, 0.0f }));
        // 光だまり: 中心から外へなめらかに消える
        public static Mesh Halo => GetMesh("Halo", () => Rows(new[] { 0.0f, 0.2f, 0.4f, 0.6f, 0.8f, 1.0f }, new[] { 1.0f, 0.86f, 0.55f, 0.27f, 0.08f, 0.0f }));
        // 影: 中は一様で、縁だけがぼける
        public static Mesh Shadow => GetMesh("Shadow", () => Rows(new[] { 0.0f, 0.6f, 0.8f, 0.92f, 1.0f }, new[] { 1.0f, 0.92f, 0.6f, 0.2f, 0.0f }));
        // 点: 縁だけを少しぼかした丸
        public static Mesh Dot => GetMesh("Dot", () => Rows(new[] { 0.0f, 0.78f, 1.0f }, new[] { 1.0f, 1.0f, 0.0f }));
        // 光の柱(半径1・高さ1。上へ消え、縦の筋が入る)
        public static Mesh Beam => GetMesh("Beam", BuildBeam);

        static Mesh GetMesh(string name, Func<Mesh> build)
        {
            if (s_meshes.TryGetValue(name, out var m) && m != null) return m;
            m = build();
            m.name = "GimmickFx_" + name;
            m.hideFlags = HideFlags.DontSave;
            return s_meshes[name] = m;
        }

        // 同心円の帯。半径ごとの不透明度を並べる
        static Mesh Rows(float[] radii, float[] alphas)
        {
            return Grid(radii.Length, kSegments, (r, a, i) => new Vector3(Mathf.Cos(a) * radii[r], 0.0f, Mathf.Sin(a) * radii[r]), (r, i) => alphas[r]);
        }

        static Mesh BuildBeam()
        {
            float[] heights = { 0.0f, 0.06f, 0.25f, 0.55f, 1.0f };
            float[] alphas = { 1.0f, 0.75f, 0.45f, 0.18f, 0.0f };
            return Grid(heights.Length, kSegments, (r, a, i) => new Vector3(Mathf.Cos(a), heights[r], Mathf.Sin(a)),
                (r, i) => alphas[r] * (r == 0 ? 1.0f : 0.62f + 0.38f * Mathf.Sin(i * 1.7f) * Mathf.Sin(i * 0.61f + 1.0f)));
        }

        static Mesh Grid(int rows, int segments, Func<int, float, int, Vector3> position, Func<int, int, float> alpha)
        {
            var v = new Vector3[rows * segments];
            var c = new Color[v.Length];
            for (int r = 0; r < rows; r++)
            {
                for (int i = 0; i < segments; i++)
                {
                    v[r * segments + i] = position(r, i * Mathf.PI * 2.0f / segments, i);
                    c[r * segments + i] = White(alpha(r, i));
                }
            }
            var mesh = new Mesh { vertices = v, colors = c, triangles = BandTriangles(rows, segments) };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        public static int[] BandTriangles(int rows, int segments)
        {
            var t = new int[(rows - 1) * segments * 6];
            int k = 0;
            for (int r = 0; r < rows - 1; r++)
            {
                for (int i = 0; i < segments; i++)
                {
                    int a = r * segments + i, b = r * segments + (i + 1) % segments;
                    t[k++] = a; t[k++] = a + segments; t[k++] = b;
                    t[k++] = b; t[k++] = a + segments; t[k++] = b + segments;
                }
            }
            return t;
        }

        // 回る花火: 中心から弧を描いて伸びる、先の細い火花の腕(反時計回りに尾を引く)
        public static Mesh Pinwheel(int arms)
        {
            return GetMesh("Pinwheel" + arms, () =>
            {
                const int kSteps = 9;
                var rng = new Random(arms * 31 + 5);
                var v = new List<Vector3>();
                var c = new List<Color>();
                var t = new List<int>();
                for (int i = 0; i < arms; i++)
                {
                    float start = (i + (float)rng.NextDouble() * 0.5f) / arms * Mathf.PI * 2.0f;
                    float length = Mathf.Lerp(0.75f, 1.35f, (float)rng.NextDouble());
                    float rise = Mathf.Lerp(-0.05f, 0.12f, (float)rng.NextDouble());
                    int first = v.Count;
                    for (int k = 0; k <= kSteps; k++)
                    {
                        float p = (float)k / kSteps;
                        float a = start - p * p * 1.1f;
                        float r = Mathf.Lerp(0.45f, 0.45f + length, p);
                        float half = Mathf.Lerp(0.10f, 0.012f, p);
                        var dir = new Vector3(Mathf.Cos(a), 0.0f, Mathf.Sin(a));
                        var side = new Vector3(-dir.z, 0.35f, dir.x).normalized;
                        var center = dir * r + Vector3.up * (rise * p);
                        float alpha = Mathf.Clamp01(p * 6.0f) * Mathf.Pow(1.0f - p, 0.8f);
                        v.Add(center - side * half); c.Add(White(0.0f));
                        v.Add(center); c.Add(White(alpha));
                        v.Add(center + side * half); c.Add(White(0.0f));
                        if (k == kSteps) continue;
                        int s = first + k * 3;
                        t.AddRange(new[] { s, s + 3, s + 1, s + 1, s + 3, s + 4, s + 1, s + 4, s + 2, s + 2, s + 4, s + 5 });
                    }
                }
                var mesh = new Mesh();
                mesh.SetVertices(v);
                mesh.SetColors(c);
                mesh.SetTriangles(t, 0);
                mesh.RecalculateBounds();
                return mesh;
            });
        }
    }
}
