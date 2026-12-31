using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // お店・遊技場として作り直した背景
    //  ・MonjaReal: お好み焼き・もんじゃ焼き屋のテーブル(Stage18。ステージの床が鉄板そのもの)
    //  ・BilliardReal: ビリヤード場(Stage19。台そのものはステージ側にある)
    //  ・CasinoReal: カジノのフロア(Stage20。ルーレットのテーブルはステージ側にある)
    public static partial class BackdropBuilder
    {
        internal const string kMonjaRealId = "MonjaReal";
        internal const string kBilliardRealId = "BilliardReal";
        internal const string kCasinoRealId = "CasinoReal";

        static IEnumerable<BackdropDef> ShopDefinitions()
        {
            yield return new BackdropDef
            {
                Id = kMonjaRealId,
                Title = "お好み焼き屋のテーブル",
                Description = "お好み焼き屋の木のテーブル。ステージは、テーブルにはめ込まれた鉄板そのもので、床の溝の下にはガスの火が見える。まわりの天板には、皿に盛ったお好み焼き・具の入ったボウル・ソース・青のり・かつおぶし・取り皿・割りばし・ラムネが置いてあり、向こうには畳と座布団が見える。",
                Build = BuildMonjaReal,
            };
            yield return new BackdropDef
            {
                Id = kBilliardRealId,
                Title = "ビリヤード場",
                Description = "板張りの落ち着いたビリヤード場。台は模様の入った敷物の上にあり、左右には球を並べた台、奥には革のソファと丸テーブル、まわりには革張りの丸いすが置いてある。",
                Build = BuildBilliardReal,
            };
            yield return new BackdropDef
            {
                Id = kCasinoRealId,
                Title = "カジノのフロア",
                Description = "模様の入ったじゅうたんを敷いたカジノのフロア。ルーレットのテーブルの奥に、金の柱と赤いロープの仕切りがあり、その先に明かりのついたスロットマシンと丸いすが並んでいる。",
                Build = BuildCasinoReal,
            };
        }

        //---------- 共通の質感 ----------

        // 模様と凹凸を物の大きさ(m)に合わせて貼るマテリアル(Nakagawa/SurfaceDetail)
        internal struct Detailing
        {
            public string Tex, Normal;      // 背景のテクスチャの名前
            public float Scale, Gain, Bump, Smoothness, Variation, Metallic;
            public Color Sheen;
            public bool World, Grain;
        }

        internal static void ApplyDetailing(Material mat, string backdropId, Detailing s)
        {
            mat.shader = Shader.Find("Nakagawa/SurfaceDetail");
            mat.SetTexture("_BaseMap", AssetDatabase.LoadAssetAtPath<Texture2D>($"{kTextureDir}/{backdropId}_{s.Tex}.png"));
            mat.SetTexture("_BumpMap", string.IsNullOrEmpty(s.Normal) ? null : AssetDatabase.LoadAssetAtPath<Texture2D>($"{kTextureDir}/{backdropId}_{s.Normal}.png"));
            mat.SetFloat("_BumpScale", s.Bump);
            mat.SetFloat("_Scale", s.Scale);
            mat.SetFloat("_Gain", s.Gain);
            mat.SetFloat("_Smoothness", s.Smoothness);
            mat.SetFloat("_SmoothnessVariation", s.Variation);
            mat.SetFloat("_Metallic", s.Metallic);
            mat.SetColor("_Sheen", s.Sheen);
            mat.SetFloat("_World", s.World ? 1 : 0);
            mat.SetFloat("_Grain", s.Grain ? 1 : 0);
            EditorUtility.SetDirty(mat);
        }

        static Material DetailMat(Ctx c, string name, Color color, Detailing s)
        {
            var mat = GetMaterial(c.Id, name, Shader.Find("Nakagawa/SurfaceDetail"), color, s.Smoothness, s.Metallic);
            ApplyDetailing(mat, c.Id, s);
            return mat;
        }

        internal static readonly Detailing kWoodDetail = new Detailing { Tex = "WoodGrain", Normal = "WoodNormal", Scale = 7, Gain = 1.25f, Bump = 0.16f, Smoothness = 0.58f, Variation = 0.35f, Grain = true };
        internal static readonly Detailing kFeltDetail = new Detailing { Tex = "Felt", Normal = "FeltNormal", Scale = 5, Gain = 1.15f, Bump = 0.5f, Smoothness = 0.05f, Sheen = new Color(0.05f, 0.09f, 0.06f), World = true };

        // 木目・ラシャ(灰色の濃淡。マテリアルの色に掛けて使う)
        static void MakeHallTextures(Detail d)
        {
            d.Tex("WoodGrain", 512, (u, v) => WoodGrain(v, u, 901, new Color(0.93f, 0.9f, 0.86f), new Color(0.56f, 0.5f, 0.45f)));
            NormalTex(d, "WoodNormal", 512, (u, v) => WoodGrain(v, u, 901, Color.white, Color.black).r * 0.05f, 7);
            d.Tex("Felt", 512, (u, v) =>
            {
                float k = 0.84f + (Fbm(u * 6, v * 6, 6, 911) - 0.5f) * 0.1f + (Hash01(Mathf.FloorToInt(u * 512), Mathf.FloorToInt(v * 512), 912) - 0.5f) * 0.16f;
                return new Color(k, k, k);
            });
            NormalTex(d, "FeltNormal", 512, (u, v) => Fbm(u * 128, v * 128, 128, 913) * 0.02f, 5);
        }

        // 革張りの丸いす(足・足掛けの輪・座面)。base は床の上の位置
        static void AddStool(Detail d, Transform g, Vector3 at, float height, Material metal, Material leather)
        {
            var leg = d.Lathe($"StoolLeg{height}", new[]
            {
                new Vector2(0, 0), new Vector2(1.7f, 0), new Vector2(1.75f, 0.12f), new Vector2(1.5f, 0.3f), new Vector2(0.4f, 0.55f), new Vector2(0.26f, 0.9f),
                new Vector2(0.26f, height - 0.5f), new Vector2(0.9f, height - 0.25f), new Vector2(0.9f, height),
            }, 28);
            var ring = new List<Vector3>();
            for (int i = 0; i <= 32; i++) { float a = i * Mathf.PI / 16; ring.Add(new Vector3(Mathf.Cos(a) * 1.25f, 0, Mathf.Sin(a) * 1.25f)); }
            var seat = d.Lathe("StoolSeat", new[]
            {
                new Vector2(0, 0), new Vector2(1.8f, 0), new Vector2(2.05f, 0.2f), new Vector2(2.1f, 0.5f), new Vector2(1.95f, 0.85f), new Vector2(1.5f, 1.05f), new Vector2(0.4f, 1.12f), new Vector2(0, 1.0f),
            }, 36);
            var band = d.Lathe("StoolBand", new[] { new Vector2(1.95f, 0), new Vector2(2.12f, 0.02f), new Vector2(2.12f, 0.2f), new Vector2(1.95f, 0.22f) }, 36);
            d.Obj(g, "Leg", leg, at, Quaternion.identity, Vector3.one, metal);
            d.Obj(g, "FootRing", d.Tube("StoolRing", ring, 0.1f, 8), at + new Vector3(0, height * 0.42f, 0), Quaternion.identity, Vector3.one, metal);
            d.Obj(g, "Seat", seat, at + new Vector3(0, height, 0), Quaternion.identity, Vector3.one, leather);
            d.Obj(g, "Band", band, at + new Vector3(0, height, 0), Quaternion.identity, Vector3.one, metal);
        }

        //========================================
        // もんじゃ焼き屋の鉄板(Stage18)
        //========================================

        // 細く切ったキャベツ1本(反った細長い板。両面)
        static Mesh BuildShred(float length, float width, float bend)
        {
            const int kSteps = 5;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int side = 0; side < 2; side++)
                for (int i = 0; i <= kSteps; i++)
                {
                    float t = i / (float)kSteps - 0.5f;
                    float y = (0.25f - t * t) * bend;
                    float w = width * (1.0f - Mathf.Abs(t) * 0.7f);
                    float lift = side == 0 ? 0.03f : -0.03f;
                    vertices.Add(new Vector3(t * length, y + lift + width * 0.18f, -w * 0.5f));
                    vertices.Add(new Vector3(t * length, y + lift, w * 0.5f));
                }
            for (int i = 0; i < kSteps; i++)
            {
                int a = i * 2;
                triangles.AddRange(new[] { a, a + 1, a + 2, a + 1, a + 3, a + 2 });
                int b = (kSteps + 1) * 2 + a;
                triangles.AddRange(new[] { b, b + 2, b + 1, b + 1, b + 2, b + 3 });
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, new Vector2[vertices.Count]);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        // いびつな円の生地(半径 1 前後。UV はふちが半径 0.5 になるように貼る)
        static Mesh BuildBatter(float radius, float height, int seed)
        {
            const int kRings = 22, kSegments = 80;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            for (int r = 0; r <= kRings; r++)
                for (int s = 0; s <= kSegments; s++)
                {
                    float t = r / (float)kRings, a = s * Mathf.PI * 2 / kSegments;
                    float edge = 1.0f + (Fbm(s * 12.0f / kSegments, 0.5f, 12, seed) - 0.5f) * 0.42f;
                    float x = Mathf.Cos(a) * t, z = Mathf.Sin(a) * t;
                    float lump = (Fbm((x + 1) * 5, (z + 1) * 5, 64, seed + 1) - 0.5f) * 0.9f;
                    float y = height * Mathf.Sqrt(Mathf.Clamp01(1.0f - Mathf.Pow(t, 7))) * (1.0f + lump);
                    vertices.Add(new Vector3(x * radius * edge, y, z * radius * edge));
                    uvs.Add(new Vector2(x * 0.5f + 0.5f, z * 0.5f + 0.5f));
                }
            int ring = kSegments + 1;
            for (int r = 0; r < kRings; r++)
                for (int s = 0; s < kSegments; s++)
                {
                    int a = r * ring + s, b = a + ring;
                    triangles.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
                }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        // ステージの床そのものが、木のテーブルにはめ込まれた鉄板。天板は鉄板のふちのすぐ外から広がり、床の溝の下にはガスの火が見える
        static void BuildMonjaReal(Ctx c)
        {
            var d = new Detail(c);
            // ステージの枠の外側までの大きさ(中心から。鉄板をはめ込む穴)
            const float kHoleX = 14.5f, kHoleZ = 11.0f;
            const float kTop = 0.0f;   // 天板の上面(鉄板の面と同じ高さ)

            // 鉄(油がなじんで黒い。焼けた茶色のむらと、へらでこすった細い傷)
            d.Tex("Iron", 1024, (u, v) =>
            {
                float n = Fbm(u * 6, v * 6, 6, 1001) * 0.6f + Fbm(u * 30, v * 30, 30, 1002) * 0.4f;
                float burn = Mathf.Clamp01((Fbm(u * 4, v * 4, 4, 1003) - 0.5f) * 3.5f);
                Color k = Color.Lerp(new Color(0.62f, 0.62f, 0.63f), new Color(0.82f, 0.81f, 0.8f), n);
                k = Color.Lerp(k, new Color(0.66f, 0.53f, 0.42f) * (0.8f + n * 0.4f), burn * 0.65f);
                if (Fbm(u * 3, v * 90, 90, 1004) > 0.73f) k *= 1.1f;
                k.a = 1;
                return k;
            });
            NormalTex(d, "IronNormal", 1024, (u, v) => Fbm(u * 16, v * 16, 16, 1005) * 0.12f + Fbm(u * 90, v * 90, 90, 1006) * 0.035f, 14);
            var ironDetail = new Detailing { Tex = "Iron", Normal = "IronNormal", Scale = 16, Gain = 1.2f, Bump = 0.4f, Smoothness = 0.6f, Variation = 0.5f, Metallic = 0.25f, World = true };
            var iron = DetailMat(c, "Iron", new Color(0.17f, 0.165f, 0.165f), ironDetail);
            d.Tex("WoodGrain", 512, (u, v) => WoodGrain(v, u, 901, new Color(0.93f, 0.9f, 0.86f), new Color(0.56f, 0.5f, 0.45f)));
            NormalTex(d, "WoodNormal", 512, (u, v) => WoodGrain(v, u, 901, Color.white, Color.black).r * 0.05f, 7);
            var tableDetail = kWoodDetail;
            tableDetail.Scale = 15;
            var wood = DetailMat(c, "Counter", new Color(0.4f, 0.265f, 0.17f), tableDetail);
            var woodEdge = DetailMat(c, "CounterEdge", new Color(0.38f, 0.21f, 0.11f), tableDetail);
            var handle = DetailMat(c, "Handle", new Color(0.45f, 0.26f, 0.14f), kWoodDetail);
            var steel = c.Mat("Steel", new Color(0.72f, 0.73f, 0.75f), 0.72f, 0.75f);

            // 木のテーブル(鉄板の四方の天板)と、鉄板を囲むステンレスの枠
            {
                var g = c.Group("Table");
                const float kThick = 2.0f, kY = kTop - kThick * 0.5f, kOuterX = 46, kNorth = 30, kSouth = 30;
                // 北・南の天板は、横に長い板を並べる
                for (int i = 0; i < 3; i++)
                {
                    float w = (kNorth - kHoleZ) / 3;
                    d.Obj(g, "BoardN", d.RoundedBox("BoardN", new Vector3(kOuterX * 2, kThick, w), 0.1f, 2), new Vector3(0, kY, kHoleZ + w * (i + 0.5f)), Quaternion.identity, Vector3.one, wood);
                    d.Obj(g, "BoardS", d.RoundedBox("BoardS", new Vector3(kOuterX * 2, kThick, w), 0.1f, 2), new Vector3(0, kY, -kHoleZ - w * (i + 0.5f)), Quaternion.identity, Vector3.one, wood);
                }
                foreach (float s in new[] { -1f, 1f })
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float w = kHoleZ * 2 / 3;
                        d.Obj(g, "BoardX", d.RoundedBox("BoardX", new Vector3(kOuterX - kHoleX, kThick, w), 0.1f, 2), new Vector3(s * (kHoleX + kOuterX) * 0.5f, kY, -kHoleZ + w * (i + 0.5f)), Quaternion.identity, Vector3.one, wood);
                    }
                    d.Obj(g, "FrameX", d.RoundedBox("FrameX", new Vector3(0.8f, 0.36f, kHoleZ * 2 + 1.4f), 0.12f, 3), new Vector3(s * (kHoleX + 0.35f), kTop + 0.04f, 0), Quaternion.identity, Vector3.one, steel);
                    d.Obj(g, "FrameZ", d.RoundedBox("FrameZ", new Vector3(kHoleX * 2 + 1.4f, 0.34f, 0.8f), 0.12f, 3), new Vector3(0, kTop + 0.04f, s * (kHoleZ + 0.35f)), Quaternion.identity, Vector3.one, steel);
                    d.Obj(g, "EdgeX", d.RoundedBox("EdgeX", new Vector3(1.6f, 3, kNorth + kSouth + 3), 0.6f, 5), new Vector3(s * (kOuterX + 0.6f), kTop - 1.3f, 0), Quaternion.identity, Vector3.one, woodEdge);
                }
                d.Obj(g, "EdgeN", d.RoundedBox("EdgeN", new Vector3(kOuterX * 2 + 2.6f, 3, 1.6f), 0.6f, 5), new Vector3(0, kTop - 1.3f, kNorth + 0.6f), Quaternion.identity, Vector3.one, woodEdge);
            }

            // 鉄板の下(ふちの受けと、溝から見えるガスの火)
            {
                var g = c.Group("Burner");
                var dark = c.Mat("Pit", new Color(0.05f, 0.045f, 0.045f), 0.3f);
                foreach (float s in new[] { -1f, 1f })
                {
                    c.Box(g, "LedgeX", new Vector3(s * (kHoleX - 0.6f), -0.53f, 0), new Vector3(1.4f, 1, kHoleZ * 2), 0, iron);
                    c.Box(g, "LedgeZ", new Vector3(0, -0.53f, s * (kHoleZ - 0.6f)), new Vector3(kHoleX * 2, 1, 1.4f), 0, iron);
                    c.Box(g, "PitX", new Vector3(s * kHoleX, -4.5f, 0), new Vector3(0.6f, 7, kHoleZ * 2), 0, dark);
                    c.Box(g, "PitZ", new Vector3(0, -4.5f, s * kHoleZ), new Vector3(kHoleX * 2, 7, 0.6f), 0, dark);
                }
                c.Box(g, "PitFloor", new Vector3(0, -8, 0), new Vector3(kHoleX * 2, 0.5f, kHoleZ * 2), 0, dark);
                var pipe = new Merger();
                var blue = new Merger();
                var tip = new Merger();
                var flame = BuildLathe(new[] { new Vector2(0, 0), new Vector2(0.2f, 0.12f), new Vector2(0.24f, 0.35f), new Vector2(0.13f, 0.75f), new Vector2(0, 1.1f) }, 8);
                foreach (float x in new[] { -12.9f, 13.1f })
                {
                    pipe.Rod(new Vector3(x, -5.2f, -9), new Vector3(x, -5.2f, 9), 0.55f);
                    for (int i = 0; i < 44; i++)
                    {
                        var p = new Vector3(x + (i % 2 - 0.5f) * 0.5f, -4.95f, -8.6f + i * 0.4f);
                        float h = 0.5f + Hash01(i, Mathf.RoundToInt(x * 10), 1040) * 0.4f;
                        blue.Add(flame, p, Quaternion.identity, new Vector3(0.8f, h, 0.8f));
                        tip.Add(flame, p + new Vector3(0, h * 0.75f, 0), Quaternion.identity, new Vector3(0.35f, h * 0.55f, 0.35f));
                    }
                }
                d.Obj(g, "Pipe", d.Custom("BurnerPipe", () => pipe.Build()), Vector3.zero, Quaternion.identity, Vector3.one, c.Mat("BurnerPipe", new Color(0.25f, 0.23f, 0.22f), 0.4f, 0.5f));
                NoShadow(d.Obj(g, "Flame", d.Custom("BurnerFlame", () => blue.Build()), Vector3.zero, Quaternion.identity, Vector3.one, GlowMat(c, "FlameBlue", new Color(0.16f, 0.32f, 0.72f))));
                NoShadow(d.Obj(g, "FlameTip", d.Custom("BurnerFlameTip", () => tip.Build()), Vector3.zero, Quaternion.identity, Vector3.one, GlowMat(c, "FlameTip", new Color(0.75f, 0.5f, 0.35f))));
                foreach (float x in new[] { -12.4f, 12.6f }) d.PointLight(g, "FireLight", new Vector3(x, -3.6f, 0), new Color(1.0f, 0.55f, 0.28f), 26, 9);
            }

            // 畳と座布団(テーブルの向こう)
            {
                var g = c.Group("Tatami");
                const float F = -10.0f;
                var tatamiTex = d.Tex("Tatami", 1024, (u, v) =>
                {
                    float weave = 0.93f + 0.07f * Mathf.Sin(v * 1024 * 0.9f) + (Fbm(u * 8, v * 60, 60, 1011) - 0.5f) * 0.12f;
                    Color k = new Color(0.66f, 0.62f, 0.4f) * weave;
                    float fx = Frac(u * 2), fz = Frac(v * 4);
                    if (fz < 0.05f || fz > 0.95f) k = new Color(0.13f, 0.18f, 0.13f);
                    else if (fx < 0.004f) k *= 0.6f;
                    k.a = 1;
                    return k;
                });
                c.Prim(PrimitiveType.Quad, g, "Tatami", new Vector3(0, F, 70), new Vector3(240, 80, 1), Quaternion.Euler(90, 0, 0), d.TexMat("Tatami", tatamiTex, new Vector2(2, 1), 0.12f, new Color(0.8f, 0.8f, 0.8f)));
                var cushionTex = d.Tex("Cushion", 256, (u, v) =>
                {
                    float x = Frac(u * 6) - 0.5f, z = Frac(v * 6) - 0.5f;
                    bool line = Mathf.Abs(Mathf.Abs(x) + Mathf.Abs(z) - 0.46f) < 0.05f;
                    float n = 0.9f + Fbm(u * 40, v * 40, 40, 1012) * 0.2f;
                    return (line ? new Color(0.72f, 0.62f, 0.46f) : new Color(0.42f, 0.1f, 0.1f)) * n;
                });
                var cushion = d.TexMat("Cushion", cushionTex, Vector2.one, 0.08f, Color.white);
                foreach (var (x, yaw) in new[] { (-36f, 6f), (-12f, -4f), (13f, 3f), (37f, -7f) })
                    d.Obj(g, "Zabuton", d.RoundedBox("Zabuton", new Vector3(17, 3, 14), 1.45f, 6), new Vector3(x, F + 1.5f, 64), Quaternion.Euler(0, yaw, 0), Vector3.one, cushion);
            }

            // 具の色見本
            var palette = PaletteTex(d, "FoodPalette", new Color(0.8f, 0.84f, 0.58f), new Color(0.58f, 0.7f, 0.34f), new Color(0.9f, 0.9f, 0.74f),
                new Color(0.86f, 0.42f, 0.32f), new Color(0.85f, 0.66f, 0.36f), new Color(0.32f, 0.5f, 0.2f), new Color(0.82f, 0.6f, 0.44f), new Color(0.7f, 0.42f, 0.3f));
            const int kPale = 0, kGreen = 1, kWhite = 2, kShrimp = 3, kTenkasu = 4, kNegi = 5, kFlakeA = 6, kFlakeB = 7;
            var food = d.TexMat("Food", palette, Vector2.one, 0.42f, Color.white);
            var shreds = new[] { BuildShred(1.7f, 0.42f, 0.9f), BuildShred(1.3f, 0.6f, 0.6f), BuildShred(2.1f, 0.34f, 1.3f) };
            var ball = BuildBall(8, 6);
            var shrimpPath = new List<Vector3>();
            for (int i = 0; i <= 7; i++) { float a = Mathf.Lerp(20, 200, i / 7f) * Mathf.Deg2Rad; shrimpPath.Add(new Vector3(Mathf.Cos(a) * 0.42f, 0, Mathf.Sin(a) * 0.42f)); }
            var shrimp = BuildTube(shrimpPath, 0.12f, 6);
            var negi = BuildLathe(new[] { new Vector2(0.14f, 0), new Vector2(0.28f, 0), new Vector2(0.28f, 0.16f), new Vector2(0.14f, 0.16f), new Vector2(0.14f, 0) }, 10);

            Quaternion Tumble(System.Random rng, float tilt) => Quaternion.Euler((float)(rng.NextDouble() - 0.5) * tilt, (float)rng.NextDouble() * 360, (float)(rng.NextDouble() - 0.5) * tilt);

            // 皿(白地に藍の絵付け。半径 4.15)
            var plateTex = d.Tex("Plate", 512, (u, v) =>
            {
                float r = Mathf.Sqrt((u - 0.5f) * (u - 0.5f) + (v - 0.5f) * (v - 0.5f)) * 2;
                Color blue = new Color(0.17f, 0.26f, 0.5f);
                if (Mathf.Abs(r - 0.93f) < 0.025f || Mathf.Abs(r - 0.7f) < 0.012f) return blue;
                float a = Mathf.Atan2(v - 0.5f, u - 0.5f) / (Mathf.PI * 2);
                if (r > 0.74f && r < 0.88f && Mathf.Abs(r - 0.81f - Mathf.Sin(a * Mathf.PI * 32) * 0.045f) < 0.014f) return blue;
                return new Color(0.88f, 0.87f, 0.84f);
            }, false);
            var plateMat = d.TexMat("Plate", plateTex, Vector2.one, 0.75f, Color.white);
            var plate = d.Custom("Plate", () =>
            {
                var mesh = BuildLathe(new[] { new Vector2(0, 0), new Vector2(2.2f, 0), new Vector2(2.4f, 0.2f), new Vector2(4.1f, 0.75f), new Vector2(4.15f, 0.85f), new Vector2(4.0f, 0.88f), new Vector2(2.5f, 0.4f), new Vector2(0, 0.34f) }, 48);
                var v = mesh.vertices;
                var uv = new Vector2[v.Length];
                for (int i = 0; i < v.Length; i++) uv[i] = new Vector2(v[i].x / 8.3f + 0.5f, v[i].z / 8.3f + 0.5f);
                mesh.uv = uv;
                return mesh;
            });

            // 小物は原点で組み立ててから、テーブルの上の置き場所へ動かす
            void PutOnTable(Transform g, float x, float z, float yaw, float scale)
            {
                g.localPosition = new Vector3(x, kTop, z);
                g.localRotation = Quaternion.Euler(0, yaw, 0);
                g.localScale = Vector3.one * scale;
            }

            // 小さなへら
            void Hera(Transform g, Vector3 at, float yaw, float tilt, float scale)
            {
                var rot = Quaternion.Euler(tilt, yaw, 0);
                d.Obj(g, "Blade", d.RoundedBox("HeraBlade", new Vector3(2.3f, 0.12f, 2.4f), 0.05f, 2), at + rot * new Vector3(0, 0, 0.9f) * scale, rot, Vector3.one * scale, steel);
                d.Obj(g, "Neck", d.RoundedBox("HeraNeck", new Vector3(0.7f, 0.12f, 2.6f), 0.05f, 2), at + rot * new Vector3(0, 0, -1.2f) * scale, rot, Vector3.one * scale, steel);
                d.Obj(g, "Grip", d.RoundedBox("HeraGrip", new Vector3(0.95f, 0.6f, 3.6f), 0.28f, 4), at + rot * new Vector3(0, 0.05f, -3.9f) * scale, rot, Vector3.one * scale, handle);
            }

            // 焼き上がったお好み焼き(左。ソース・マヨネーズの線・青のり・かつおぶし)
            {
                var g = c.Group("Okonomiyaki");
                var topTex = d.Tex("Okonomiyaki", 1024, (u, v) =>
                {
                    float x = u * 2 - 1, z = v * 2 - 1, r = Mathf.Sqrt(x * x + z * z);
                    float n = Fbm(u * 10, v * 10, 10, 1021) * 0.6f + Fbm(u * 40, v * 40, 40, 1022) * 0.4f;
                    Color dough = Color.Lerp(new Color(0.62f, 0.38f, 0.16f), new Color(0.86f, 0.66f, 0.36f), n);
                    Color sauce = Color.Lerp(new Color(0.17f, 0.065f, 0.03f), new Color(0.29f, 0.12f, 0.055f), n);
                    Color k = Color.Lerp(sauce, dough, Mathf.Clamp01((r - 0.8f + (n - 0.5f) * 0.35f) / 0.05f));
                    // マヨネーズの細い線(少し波打つ)
                    float along = x * 0.8f + z * 0.6f, across = -x * 0.6f + z * 0.8f;
                    float line = Mathf.Abs(Frac(across * 4.6f + 0.05f * Mathf.Sin(along * 9)) - 0.5f);
                    if (line < 0.075f && r < 0.84f) k = new Color(0.93f, 0.87f, 0.66f);
                    // 青のり
                    int cx = Mathf.FloorToInt(u * 200), cy = Mathf.FloorToInt(v * 200);
                    if (r < 0.8f && Hash01(cx, cy, 1023) > 0.93f - 0.12f * Fbm(u * 6, v * 6, 6, 1024)) k = Color.Lerp(k, new Color(0.13f, 0.27f, 0.09f), 0.85f);
                    k.a = 1;
                    return k;
                }, false);
                var normal = NormalTex(d, "OkonomiyakiNormal", 512, (u, v) => Fbm(u * 18, v * 18, 18, 1027) * 0.25f + Fbm(u * 60, v * 60, 60, 1028) * 0.05f, 10);
                var mat = SurfaceMat(d, "Okonomiyaki", topTex, normal, 0.6f, Vector2.one, 0.62f, Color.white);
                d.Obj(g, "Plate", plate, Vector3.zero, Quaternion.identity, new Vector3(1.28f, 1, 1.28f), plateMat);
                d.Obj(g, "Body", d.Custom("OkonomiyakiBody", () => BuildBatter(3.9f, 1.05f, 1030)), new Vector3(0, 0.36f, 0), Quaternion.identity, Vector3.one, mat);
                var m = new Merger();
                var rng = new System.Random(1801);
                for (int i = 0; i < 34; i++)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2, r = (float)rng.NextDouble() * 1.7f;
                    m.Add(shreds[i % 2], new Vector3(Mathf.Cos(a) * r, 1.45f + (1.7f - r) * 0.3f, Mathf.Sin(a) * r), Tumble(rng, 60), new Vector3(0.62f, 0.7f, 0.9f), i % 3 == 0 ? kFlakeB : kFlakeA);
                }
                d.Obj(g, "Flakes", d.Custom("Flakes", () => m.Build()), Vector3.zero, Quaternion.identity, Vector3.one, food);
                PutOnTable(g, -21.6f, 3.2f, 0, 1);
            }
            {
                var g = c.Group("Heras");
                Hera(g, new Vector3(0, 0.1f, 0), 0, 0, 1);
                Hera(g, new Vector3(2.9f, 0.1f, 0.5f), 9, 0, 1);
                PutOnTable(g, -21.5f, 12.8f, 58, 0.8f);
            }

            // これから焼く具の入ったボウル(左の奥)
            {
                var g = c.Group("Bowl");
                var bowl = d.Lathe("SteelBowl", new[]
                {
                    new Vector2(0, 0), new Vector2(3.0f, 0), new Vector2(3.2f, 0.2f), new Vector2(5.2f, 2.2f), new Vector2(6.1f, 4.6f), new Vector2(6.5f, 4.75f), new Vector2(6.45f, 4.9f), new Vector2(5.9f, 4.75f), new Vector2(5.0f, 2.5f), new Vector2(0, 1.2f),
                }, 48);
                d.Obj(g, "Bowl", bowl, Vector3.zero, Quaternion.identity, Vector3.one, steel);
                var m = new Merger();
                var rng = new System.Random(1802);
                for (int i = 0; i < 420; i++)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2, r = Mathf.Sqrt((float)rng.NextDouble()) * 5.0f;
                    double pick = rng.NextDouble();
                    m.Add(shreds[rng.Next(3)], new Vector3(Mathf.Cos(a) * r, 3.3f + (1 - r * r / 26) * 1.9f + (float)rng.NextDouble() * 0.4f, Mathf.Sin(a) * r), Tumble(rng, 60), Vector3.one, pick < 0.5 ? kPale : pick < 0.8 ? kGreen : kWhite);
                }
                for (int i = 0; i < 56; i++)
                {
                    float a = (float)rng.NextDouble() * Mathf.PI * 2, r = Mathf.Sqrt((float)rng.NextDouble()) * 3.4f;
                    var p = new Vector3(Mathf.Cos(a) * r, 5.6f, Mathf.Sin(a) * r);
                    if (i % 4 == 0) m.Add(shrimp, p, Tumble(rng, 40), Vector3.one, kShrimp);
                    else if (i % 4 == 1) m.Add(negi, p, Tumble(rng, 50), Vector3.one, kNegi);
                    else { float s = 0.16f + (float)rng.NextDouble() * 0.14f; m.Add(ball, p, Quaternion.identity, new Vector3(s, s * 0.8f, s), kTenkasu); }
                }
                d.Obj(g, "Food", d.Custom("BowlFood", () => m.Build()), Vector3.zero, Quaternion.identity, Vector3.one, food);
                c.Sphere(g, "Yolk", new Vector3(-1.2f, 5.5f, -1.4f), new Vector3(2.0f, 1.3f, 2.0f), c.Mat("Yolk", new Color(0.93f, 0.58f, 0.1f), 0.82f));
                PutOnTable(g, -17.5f, 20.5f, 0, 0.72f);
            }

            // 調味料(奥の中央)
            {
                var g = c.Group("Condiments");
                var red = c.Mat("CapRed", new Color(0.68f, 0.13f, 0.1f), 0.5f);
                var paper = c.Mat("LabelPaper", new Color(0.88f, 0.78f, 0.45f), 0.2f);
                var bottle = d.Lathe("SauceBottle", new[]
                {
                    new Vector2(0, 0), new Vector2(1.95f, 0), new Vector2(2.15f, 0.25f), new Vector2(2.15f, 6.0f), new Vector2(1.95f, 7.2f), new Vector2(0.95f, 8.5f), new Vector2(0.8f, 9.2f), new Vector2(0.8f, 9.6f), new Vector2(0, 9.6f),
                }, 40);
                var cap = d.Lathe("SauceCap", new[] { new Vector2(1.0f, 0), new Vector2(1.0f, 0.9f), new Vector2(0.75f, 1.05f), new Vector2(0.4f, 1.9f), new Vector2(0.25f, 2.0f), new Vector2(0, 2.0f) }, 28);
                var band = d.Lathe("SauceLabel", new[] { new Vector2(2.2f, 1.4f), new Vector2(2.2f, 5.2f) }, 40);
                foreach (var (x, color, text) in new[] { (-8.2f, new Color(0.13f, 0.06f, 0.035f), "ソース"), (-2.8f, new Color(0.1f, 0.05f, 0.04f), "醤油") })
                {
                    var at = new Vector3(x, 0, 0);
                    d.Obj(g, "Bottle", bottle, at, Quaternion.identity, Vector3.one, c.Mat(text == "醤油" ? "Soy" : "Sauce", color, 0.85f));
                    d.Obj(g, "Label", band, at, Quaternion.identity, Vector3.one, paper);
                    d.Obj(g, "Cap", cap, at + new Vector3(0, 9.0f, 0), Quaternion.identity, Vector3.one, red);
                    Label(c, g, "Text", text, at + new Vector3(0, 3.3f, -2.5f), Quaternion.identity, new Vector2(2.8f, 2.4f), 16, new Color(0.45f, 0.08f, 0.06f));
                }
                // 青のり・かつおぶしの入れ物(木のふた)
                var jar = d.Lathe("Jar", new[] { new Vector2(0, 0), new Vector2(1.75f, 0), new Vector2(1.95f, 0.25f), new Vector2(1.95f, 4.2f), new Vector2(1.75f, 4.5f), new Vector2(0, 4.5f) }, 36);
                var lid = d.Lathe("JarLid", new[] { new Vector2(0, 0), new Vector2(2.1f, 0), new Vector2(2.1f, 0.6f), new Vector2(1.95f, 0.75f), new Vector2(0.5f, 0.75f), new Vector2(0.5f, 0.75f), new Vector2(0.5f, 1.2f), new Vector2(0, 1.3f) }, 36);
                foreach (var (x, name, color) in new[] { (2.8f, "Aonori", new Color(0.17f, 0.32f, 0.12f)), (7.9f, "Katsuo", new Color(0.72f, 0.47f, 0.32f)) })
                {
                    d.Obj(g, name, jar, new Vector3(x, 0, 0), Quaternion.identity, Vector3.one, c.Mat(name, color, 0.8f));
                    d.Obj(g, "Lid", lid, new Vector3(x, 4.5f, 0), Quaternion.identity, Vector3.one, handle);
                }
                PutOnTable(g, -1, 19.5f, 0, 0.62f);
            }

            // 重ねた取り皿と割りばし立て(右の奥)
            {
                var g = c.Group("Dishes");
                for (int i = 0; i < 4; i++) d.Obj(g, "Plate", plate, new Vector3((i % 2) * 0.12f, i * 0.42f, (i % 3) * 0.08f), Quaternion.Euler(0, i * 40, 0), Vector3.one, plateMat);
                PutOnTable(g, 13, 19.5f, 0, 0.9f);
                var s = c.Group("ChopStand");
                var chop = new Merger();
                var crng = new System.Random(1803);
                for (int i = 0; i < 14; i++)
                {
                    float a = i * 0.9f, r = 0.4f + 0.7f * (float)crng.NextDouble();
                    var p = new Vector3(Mathf.Cos(a) * r, 0.4f, Mathf.Sin(a) * r);
                    chop.Rod(p, p * 1.5f + new Vector3(0, 7.2f, 0), 0.24f);
                }
                d.Obj(s, "Stand", d.Lathe("ChopStand", new[] { new Vector2(0, 0), new Vector2(1.6f, 0), new Vector2(1.7f, 0.2f), new Vector2(1.8f, 4.4f), new Vector2(1.6f, 4.4f), new Vector2(1.4f, 0.5f), new Vector2(0, 0.5f) }, 32), Vector3.zero, Quaternion.identity, Vector3.one, handle);
                d.Obj(s, "Chopsticks", d.Custom("Chopsticks", () => chop.Build()), Vector3.zero, Quaternion.identity, Vector3.one, c.Mat("Chopstick", new Color(0.82f, 0.67f, 0.45f), 0.25f));
                PutOnTable(s, 20.5f, 19.5f, 0, 0.75f);
            }

            // ラムネ(右)
            {
                var g = c.Group("Ramune");
                var bottle = d.Lathe("RamuneBottle", new[]
                {
                    new Vector2(0, 0), new Vector2(1.6f, 0), new Vector2(1.85f, 0.3f), new Vector2(1.85f, 5.0f), new Vector2(1.6f, 6.0f), new Vector2(0.95f, 6.7f), new Vector2(0.9f, 7.0f), new Vector2(1.25f, 7.7f), new Vector2(1.2f, 8.5f), new Vector2(0.85f, 9.3f), new Vector2(0.8f, 10.2f), new Vector2(0, 10.2f),
                }, 40);
                d.Obj(g, "Bottle", bottle, Vector3.zero, Quaternion.identity, Vector3.one, c.Mat("RamuneGlass", new Color(0.3f, 0.6f, 0.62f), 0.92f, 0.1f));
                d.Obj(g, "Label", d.Lathe("RamuneLabel", new[] { new Vector2(1.9f, 1.2f), new Vector2(1.9f, 4.4f) }, 40), Vector3.zero, Quaternion.identity, Vector3.one, c.Mat("RamuneLabel", new Color(0.88f, 0.9f, 0.9f), 0.3f));
                Label(c, g, "Text", "ラムネ", new Vector3(0, 2.8f, -2.2f), Quaternion.identity, new Vector2(2.6f, 1.9f), 14, new Color(0.12f, 0.28f, 0.55f));
                d.Obj(g, "Cap", d.Lathe("RamuneCap", new[] { new Vector2(1.0f, 0), new Vector2(1.0f, 0.9f), new Vector2(0.8f, 1.1f), new Vector2(0, 1.1f) }, 28), new Vector3(0, 9.6f, 0), Quaternion.identity, Vector3.one, c.Mat("RamuneCap", new Color(0.16f, 0.32f, 0.62f), 0.5f));
                PutOnTable(g, 21.5f, 7.5f, 36, 0.6f);
            }
            // 使いかけの取り皿とへら(右)
            {
                var g = c.Group("Dish");
                d.Obj(g, "Plate", plate, Vector3.zero, Quaternion.identity, Vector3.one, plateMat);
                Hera(g, new Vector3(0.4f, 0.95f, 0.6f), -34, -6, 0.85f);
                PutOnTable(g, 19.8f, -0.5f, 0, 0.85f);
            }

            // 店の明かり(あたたかい色)
            {
                var g = c.Group("Lights");
                d.PointLight(g, "Left", new Vector3(-24, 13, 12), new Color(1.0f, 0.78f, 0.52f), 120, 38);
                d.PointLight(g, "Right", new Vector3(24, 13, 12), new Color(1.0f, 0.78f, 0.52f), 120, 38);
                d.PointLight(g, "Back", new Vector3(0, 8, 56), new Color(1.0f, 0.82f, 0.6f), 260, 60);
            }

            // ステージの床(鉄板)
            c.FloorMaterial = DetailMat(c, "StageFloor", new Color(0.32f, 0.31f, 0.305f), ironDetail);
            c.WallMaterial = c.SeeThroughMat("StageWall", new Color(0.3f, 0.3f, 0.3f), 0.5f);
            c.Backdrop.Supports.Style = StageBackdrop.SupportStyle.None;
            d.Save();
        }

        //========================================
        // ビリヤード場(Stage19)
        //========================================

        static void BuildBilliardReal(Ctx c)
        {
            const float F = -11.0f;
            var d = new Detail(c);
            MakeHallTextures(d);
            var wood = DetailMat(c, "Wood", new Color(0.4f, 0.2f, 0.1f), kWoodDetail);
            var woodDark = DetailMat(c, "WoodDark", new Color(0.24f, 0.125f, 0.07f), kWoodDetail);
            var felt = DetailMat(c, "Felt", new Color(0.07f, 0.4f, 0.24f), kFeltDetail);
            var brass = c.Mat("Brass", new Color(0.78f, 0.58f, 0.28f), 0.72f, 0.75f);
            d.Tex("Leather", 512, (u, v) => { float k = 0.8f + Fbm(u * 40, v * 40, 40, 921) * 0.2f; return new Color(k, k, k); });
            NormalTex(d, "LeatherNormal", 512, (u, v) => Fbm(u * 48, v * 48, 48, 922) * 0.05f, 4);
            var leatherDetail = new Detailing { Tex = "Leather", Normal = "LeatherNormal", Scale = 4, Gain = 1.1f, Bump = 0.6f, Smoothness = 0.5f, Variation = 0.3f };
            var leather = DetailMat(c, "Leather", new Color(0.36f, 0.12f, 0.08f), leatherDetail);

            // 板張りの床・敷物・奥の腰板
            {
                var g = c.Group("Room");
                d.Tex("Boards", 1024, (u, v) =>
                {
                    float pv = v * 8;
                    int plank = Mathf.FloorToInt(pv);
                    float within = pv - plank, end = Frac(u + Hash01(plank, 2, 931));
                    Color k = WoodGrain(within * 0.25f + plank * 0.37f, Frac(u + Hash01(plank, 1, 931)), 932 + plank, new Color(0.9f, 0.86f, 0.8f), new Color(0.62f, 0.55f, 0.48f));
                    k *= 0.8f + Hash01(plank, 0, 931) * 0.25f;
                    if (within < 0.03f || end < 0.004f) k *= 0.35f;
                    k.a = 1;
                    return k;
                });
                c.Prim(PrimitiveType.Quad, g, "Floor", new Vector3(0, F, 40), new Vector3(320, 200, 1), Quaternion.Euler(90, 0, 0),
                    DetailMat(c, "Floor", new Color(0.36f, 0.21f, 0.125f), new Detailing { Tex = "Boards", Scale = 26, Gain = 1.2f, Bump = 0, Smoothness = 0.55f, Variation = 0.5f, World = true }));

                // 敷物(64×44。紺の地に、金と赤の縁取りとひし形の模様)
                var rugTex = d.Tex("Rug", 1024, (u, v) =>
                {
                    float x = (u - 0.5f) * 64, z = (v - 0.5f) * 44;
                    float edge = Mathf.Min(32 - Mathf.Abs(x), 22 - Mathf.Abs(z));
                    Color navy = new Color(0.1f, 0.15f, 0.25f), red = new Color(0.38f, 0.09f, 0.09f), gold = new Color(0.6f, 0.45f, 0.24f);
                    Color k;
                    if (edge < 0.8f) k = gold;
                    else if (edge < 4.2f)
                    {
                        k = red;
                        float along = Mathf.Abs(x) / 32 > Mathf.Abs(z) / 22 ? z : x;
                        float dia = Mathf.Abs(Frac(along / 3.2f) - 0.5f) * 3.2f + Mathf.Abs(edge - 2.5f);
                        if (dia < 1.1f) k = gold;
                        if (dia < 0.6f) k = navy;
                    }
                    else if (edge < 4.8f) k = gold;
                    else
                    {
                        k = navy;
                        float a = Mathf.Abs(Frac(x / 5) - 0.5f) + Mathf.Abs(Frac(z / 5) - 0.5f);
                        if (Mathf.Abs(a - 0.5f) < 0.035f) k = Color.Lerp(navy, gold, 0.55f);
                        else if (a < 0.13f) k = red;
                    }
                    k *= 0.85f + Hash01(Mathf.FloorToInt(u * 1024), Mathf.FloorToInt(v * 1024), 933) * 0.25f;
                    k.a = 1;
                    return k;
                }, false);
                c.Prim(PrimitiveType.Quad, g, "Rug", new Vector3(0, F + 0.06f, 0), new Vector3(64, 44, 1), Quaternion.Euler(90, 0, 0), d.TexMat("Rug", rugTex, Vector2.one, 0.05f, Color.white));

                c.Box(g, "Wall", new Vector3(0, F + 20, 73), new Vector3(300, 40, 2), 0, woodDark);
                for (int i = 0; i < 17; i++)
                    d.Obj(g, "Panel", d.RoundedBox("WallPanel", new Vector3(8.4f, 9, 1), 0.35f, 3), new Vector3(-80 + i * 10, F + 6.5f, 71.8f), Quaternion.identity, Vector3.one, wood);
                d.Obj(g, "Skirting", d.RoundedBox("Skirting", new Vector3(200, 1.4f, 1.6f), 0.3f, 2), new Vector3(0, F + 0.7f, 71.6f), Quaternion.identity, Vector3.one, wood);
            }

            // 左右の台(縦向き。球を三角に並べてある)
            {
                var ballColors = new[] { new Color(0.86f, 0.66f, 0.14f), new Color(0.13f, 0.22f, 0.6f), new Color(0.7f, 0.12f, 0.12f), new Color(0.32f, 0.16f, 0.42f), new Color(0.82f, 0.4f, 0.12f), new Color(0.1f, 0.38f, 0.2f), new Color(0.4f, 0.1f, 0.1f), new Color(0.06f, 0.06f, 0.06f) };
                var ballMat = d.TexMat("Balls", PaletteTex(d, "BallPalette", ballColors), Vector2.one, 0.9f, Color.white);
                var balls = new Merger();
                var ball = BuildBall(20, 14);
                int n = 0;
                for (int row = 0; row < 5; row++)
                    for (int i = 0; i <= row; i++) balls.Add(ball, new Vector3((i - row * 0.5f) * 1.5f, 0.75f, row * 1.3f), Quaternion.identity, Vector3.one * 0.74f, n++ % ballColors.Length);
                var legMesh = d.Lathe("TableLeg", new[]
                {
                    new Vector2(0, 0), new Vector2(0.9f, 0), new Vector2(1.1f, 0.5f), new Vector2(0.75f, 1.0f), new Vector2(0.8f, 1.8f), new Vector2(1.3f, 3.4f), new Vector2(1.0f, 4.6f), new Vector2(1.45f, 5.0f), new Vector2(1.45f, 6.2f),
                }, 24);
                foreach (float side in new[] { -1f, 1f })
                {
                    var g = c.Group(side < 0 ? "TableL" : "TableR");
                    var at = new Vector3(side * 41, 0, 33);
                    const float kTop = F + 8.4f;
                    d.Obj(g, "Body", d.RoundedBox("SideBody", new Vector3(20, 2.4f, 36), 0.3f, 3), at + new Vector3(0, kTop - 1.6f, 0), Quaternion.identity, Vector3.one, woodDark);
                    d.Obj(g, "Felt", d.RoundedBox("SideFelt", new Vector3(18, 0.4f, 34), 0.05f, 1), at + new Vector3(0, kTop - 0.3f, 0), Quaternion.identity, Vector3.one, felt);
                    foreach (float s in new[] { -1f, 1f })
                    {
                        d.Obj(g, "RailX", d.RoundedBox("SideRailX", new Vector3(1.8f, 1.6f, 38), 0.4f, 4), at + new Vector3(s * 9.9f, kTop + 0.1f, 0), Quaternion.identity, Vector3.one, wood);
                        d.Obj(g, "RailZ", d.RoundedBox("SideRailZ", new Vector3(18.2f, 1.58f, 1.8f), 0.4f, 4), at + new Vector3(0, kTop + 0.1f, s * 18.1f), Quaternion.identity, Vector3.one, wood);
                        foreach (float t in new[] { -1f, 1f })
                        {
                            d.Obj(g, "CushionX", d.RoundedBox("SideCushionX", new Vector3(0.9f, 0.8f, 14.2f), 0.3f, 3), at + new Vector3(s * 8.7f, kTop + 0.3f, t * 8.2f), Quaternion.identity, Vector3.one, felt);
                            d.Obj(g, "Leg", legMesh, at + new Vector3(s * 7.5f, F, t * 14.5f), Quaternion.identity, Vector3.one, wood);
                        }
                        d.Obj(g, "CushionZ", d.RoundedBox("SideCushionZ", new Vector3(14.2f, 0.8f, 0.9f), 0.3f, 3), at + new Vector3(0, kTop + 0.3f, s * 16.8f), Quaternion.identity, Vector3.one, felt);
                    }
                    var pocket = c.Mat("Pocket", new Color(0.02f, 0.02f, 0.02f), 0.2f);
                    foreach (float s in new[] { -1f, 1f }) foreach (float z in new[] { -16.8f, 0f, 16.8f })
                        c.Cylinder(g, "Pocket", at + new Vector3(s * 8.7f, kTop - 0.05f, z), 0.95f, 0.14f, pocket);
                    d.Obj(g, "Balls", d.Custom("Balls", () => balls.Build()), at + new Vector3(0, kTop - 0.1f, 5), Quaternion.identity, Vector3.one, ballMat);
                    d.Obj(g, "Cue", d.Lathe("Cue", new[] { new Vector2(0, 0), new Vector2(0.26f, 0), new Vector2(0.12f, 19), new Vector2(0, 19) }, 14), at + new Vector3(side * 3.0f, kTop + 0.15f, -15), Quaternion.Euler(90, side * -16, 0), Vector3.one, c.Mat("CueMaple", new Color(0.78f, 0.62f, 0.4f), 0.7f));
                    d.PointLight(g, "Lamp", at + new Vector3(0, 11, 0), new Color(1.0f, 0.82f, 0.56f), 220, 30);
                }
            }

            // 奥の革のソファと丸テーブル
            {
                var g = c.Group("Lounge");
                foreach (float x in new[] { -14f, 14f })
                {
                    var at = new Vector3(x, F, 62);
                    d.Obj(g, "Seat", d.RoundedBox("SofaSeat", new Vector3(20, 3, 7), 0.6f, 4), at + new Vector3(0, 2.1f, 0), Quaternion.identity, Vector3.one, leather);
                    for (int i = 0; i < 3; i++) d.Obj(g, "Pad", d.RoundedBox("SofaPad", new Vector3(6.3f, 1.6f, 6.6f), 0.7f, 5), at + new Vector3((i - 1) * 6.4f, 4.1f, -0.5f), Quaternion.identity, Vector3.one, leather);
                    d.Obj(g, "Back", d.RoundedBox("SofaBack", new Vector3(21.5f, 7, 2.6f), 1.2f, 6), at + new Vector3(0, 5.2f, 4.0f), Quaternion.identity, Vector3.one, leather);
                    foreach (float s in new[] { -1f, 1f }) d.Obj(g, "Arm", d.RoundedBox("SofaArm", new Vector3(2.6f, 5.6f, 8.4f), 1.2f, 6), at + new Vector3(s * 10.6f, 3.4f, 0.2f), Quaternion.identity, Vector3.one, leather);
                }
                var top = new Vector3(0, F, 57);
                d.Obj(g, "Table", d.Lathe("RoundTable", new[]
                {
                    new Vector2(0, 0), new Vector2(2.2f, 0), new Vector2(2.2f, 0.3f), new Vector2(0.5f, 0.8f), new Vector2(0.4f, 4.6f), new Vector2(1.2f, 5.1f), new Vector2(3.6f, 5.2f), new Vector2(3.75f, 5.4f), new Vector2(3.6f, 5.65f), new Vector2(0, 5.65f),
                }, 40), top, Quaternion.identity, Vector3.one, wood);
                var glass = d.Lathe("Glass", new[] { new Vector2(0, 0), new Vector2(0.62f, 0), new Vector2(0.72f, 1.5f), new Vector2(0.62f, 1.5f), new Vector2(0.55f, 0.95f), new Vector2(0, 0.95f) }, 24);
                foreach (var p in new[] { new Vector3(-1.3f, 5.65f, -0.8f), new Vector3(1.4f, 5.65f, 0.4f) }) d.Obj(g, "Glass", glass, top + p, Quaternion.identity, Vector3.one, c.Mat("Whisky", new Color(0.62f, 0.34f, 0.12f), 0.92f));
                d.PointLight(g, "Lamp", new Vector3(0, 6, 54), new Color(1.0f, 0.78f, 0.5f), 200, 34);
            }

            // 丸いす
            {
                var g = c.Group("Stools");
                foreach (var p in new[] { new Vector3(-26, F, 12), new Vector3(26, F, 13), new Vector3(-21, F, 24), new Vector3(20, F, 26) }) AddStool(d, g, p, 6.2f, brass, leather);
            }

            c.Backdrop.Supports.Style = StageBackdrop.SupportStyle.None;
            d.Save();
        }

        //========================================
        // カジノのフロア(Stage20)
        //========================================

        static void BuildCasinoReal(Ctx c)
        {
            const float F = -14.0f;
            var d = new Detail(c);
            MakeHallTextures(d);
            var gold = c.Mat("Gold", new Color(0.85f, 0.62f, 0.27f), 0.75f, 0.75f);
            var velvet = c.Mat("Velvet", new Color(0.42f, 0.05f, 0.08f), 0.2f);
            var black = c.Mat("Black", new Color(0.05f, 0.05f, 0.06f), 0.6f);

            // じゅうたん(えんじの地に、金の唐草と丸い花の模様)と奥の壁
            {
                var g = c.Group("Room");
                d.Tex("Carpet", 1024, (u, v) =>
                {
                    Color wine = new Color(0.3f, 0.055f, 0.08f), dark = new Color(0.19f, 0.03f, 0.06f), leaf = new Color(0.58f, 0.4f, 0.18f), blue = new Color(0.12f, 0.16f, 0.32f);
                    Color k = wine;
                    // 花の丸(2×2 個。1つおきにずらす)
                    float gx = Frac(u * 2 + (Mathf.FloorToInt(v * 2) % 2) * 0.5f) - 0.5f, gz = Frac(v * 2) - 0.5f;
                    float r = Mathf.Sqrt(gx * gx + gz * gz), a = Mathf.Atan2(gz, gx);
                    float petal = 0.2f + 0.045f * Mathf.Cos(a * 8);
                    if (r < petal) k = dark;
                    if (Mathf.Abs(r - petal) < 0.009f) k = leaf;
                    if (r < 0.12f + 0.025f * Mathf.Cos(a * 8 + Mathf.PI)) k = blue;
                    if (Mathf.Abs(r - 0.125f) < 0.006f || r < 0.035f) k = leaf;
                    // 花をつなぐ波線
                    if (r > petal + 0.02f)
                    {
                        float w1 = Mathf.Abs(Frac(v * 2 + 0.07f * Mathf.Sin(u * Mathf.PI * 8)) - 0.02f), w2 = Mathf.Abs(Frac(u * 4 + 0.12f * Mathf.Sin(v * Mathf.PI * 8)) - 0.5f);
                        if (w1 < 0.012f || w2 < 0.014f) k = leaf * 0.85f;
                    }
                    k *= 0.85f + Hash01(Mathf.FloorToInt(u * 1024), Mathf.FloorToInt(v * 1024), 941) * 0.3f;
                    k.a = 1;
                    return k;
                });
                c.Prim(PrimitiveType.Quad, g, "Carpet", new Vector3(0, F, 40), new Vector3(360, 220, 1), Quaternion.Euler(90, 0, 0),
                    DetailMat(c, "Carpet", Color.white, new Detailing { Tex = "Carpet", Normal = "FeltNormal", Scale = 26, Gain = 1.0f, Bump = 0.5f, Smoothness = 0.05f, Sheen = new Color(0.08f, 0.03f, 0.03f), World = true }));
                c.Box(g, "Wall", new Vector3(0, F + 25, 76), new Vector3(360, 50, 2), 0, c.Mat("Wall", new Color(0.13f, 0.05f, 0.08f), 0.2f));
            }

            // スロットマシン
            {
                var bodies = new[] { c.Mat("SlotRed", new Color(0.5f, 0.07f, 0.09f), 0.65f), c.Mat("SlotBlue", new Color(0.09f, 0.15f, 0.42f), 0.65f), c.Mat("SlotPurple", new Color(0.28f, 0.09f, 0.36f), 0.65f) };
                var screen = GlowMat(c, "SlotScreen", new Color(0.93f, 0.9f, 0.8f));
                var bulb = GlowMat(c, "Bulb", new Color(1.0f, 0.86f, 0.5f));
                var buttons = GlowMat(c, "SlotButton", new Color(0.95f, 0.45f, 0.3f));
                var bulbs = new Merger();
                var ball = BuildBall(8, 5);
                for (int i = 0; i <= 8; i++) foreach (float y in new[] { -2.75f, 2.75f }) bulbs.Add(ball, new Vector3(-4.0f + i, y, 0), Quaternion.identity, Vector3.one * 0.24f);
                for (int i = 1; i <= 5; i++) foreach (float x in new[] { -4.0f, 4.0f }) bulbs.Add(ball, new Vector3(x, -2.75f + i * 0.92f, 0), Quaternion.identity, Vector3.one * 0.24f);
                var knobPath = new List<Vector3> { Vector3.zero, new Vector3(1.0f, 0, 0), new Vector3(1.3f, 0.6f, 0), new Vector3(1.4f, 4.0f, 0) };
                for (int i = 0; i < 8; i++)
                {
                    var g = c.Group($"Slot_{i}");
                    var at = new Vector3(-59.5f + i * 17, F, 63);
                    d.Obj(g, "Body", d.RoundedBox("SlotBody", new Vector3(10, 21, 7), 0.8f, 5), at + new Vector3(0, 10.5f, 0), Quaternion.identity, Vector3.one, bodies[i % 3]);
                    d.Obj(g, "Trim", d.RoundedBox("SlotTrim", new Vector3(8.9f, 6.4f, 0.8f), 0.35f, 4), at + new Vector3(0, 9.6f, -3.4f), Quaternion.identity, Vector3.one, gold);
                    d.Obj(g, "Glass", d.RoundedBox("SlotGlass", new Vector3(7.4f, 4.8f, 0.4f), 0.2f, 3), at + new Vector3(0, 9.6f, -3.75f), Quaternion.identity, Vector3.one, black);
                    for (int r = 0; r < 3; r++)
                    {
                        d.Obj(g, "Reel", d.RoundedBox("SlotReel", new Vector3(2.1f, 4.1f, 0.2f), 0.09f, 2), at + new Vector3((r - 1) * 2.35f, 9.6f, -3.95f), Quaternion.identity, Vector3.one, screen);
                        bool seven = (i * 3 + r * 2) % 4 != 1;
                        Label(c, g, "Mark", seven ? "7" : "福", at + new Vector3((r - 1) * 2.35f, 9.6f, -4.1f), Quaternion.identity, new Vector2(2.0f, 3.6f), 34, seven ? new Color(0.72f, 0.08f, 0.08f) : new Color(0.1f, 0.2f, 0.5f));
                    }
                    NoShadow(d.Obj(g, "Bulbs", d.Custom("SlotBulbs", () => bulbs.Build()), at + new Vector3(0, 9.6f, -3.8f), Quaternion.identity, Vector3.one, bulb));
                    d.Obj(g, "Deck", d.RoundedBox("SlotDeck", new Vector3(9.4f, 1.2f, 3.6f), 0.45f, 4), at + new Vector3(0, 5.2f, -4.6f), Quaternion.Euler(-14, 0, 0), Vector3.one, bodies[i % 3]);
                    for (int b = 0; b < 4; b++) c.Prim(PrimitiveType.Cylinder, g, "Button", at + new Vector3(-2.7f + b * 1.8f, 5.95f, -4.9f), new Vector3(1.1f, 0.12f, 1.1f), Quaternion.Euler(-14, 0, 0), b == 3 ? buttons : bulb);
                    d.Obj(g, "Tray", d.RoundedBox("SlotTray", new Vector3(6.4f, 1.6f, 1.6f), 0.4f, 3), at + new Vector3(0, 1.9f, -3.7f), Quaternion.identity, Vector3.one, gold);
                    d.Obj(g, "Lever", d.Tube("SlotLever", knobPath, 0.2f, 10), at + new Vector3(5.0f, 8.0f, -1), Quaternion.identity, Vector3.one, gold);
                    c.Sphere(g, "Knob", at + new Vector3(6.4f, 12.3f, -1), Vector3.one * 1.3f, velvet);
                    AddStool(d, g, at + new Vector3(0, 0, -11), 5.0f, gold, velvet);
                }
            }

            // 金の柱と赤いロープ
            {
                var g = c.Group("Ropes");
                var post = d.Lathe("RopePost", new[]
                {
                    new Vector2(0, 0), new Vector2(1.5f, 0), new Vector2(1.55f, 0.2f), new Vector2(1.2f, 0.5f), new Vector2(0.35f, 0.75f), new Vector2(0.28f, 6.6f), new Vector2(0.5f, 6.8f), new Vector2(0.28f, 7.0f), new Vector2(0.62f, 7.4f), new Vector2(0.62f, 7.8f), new Vector2(0.3f, 8.2f), new Vector2(0, 8.25f),
                }, 28);
                var path = new List<Vector3>();
                for (int i = 0; i <= 16; i++) { float t = i / 16f; path.Add(new Vector3(t * 13, -Mathf.Sin(t * Mathf.PI) * 1.9f, 0)); }
                for (int i = 0; i < 9; i++)
                {
                    float x = -52 + i * 13;
                    d.Obj(g, "Post", post, new Vector3(x, F, 40), Quaternion.identity, Vector3.one, gold);
                    if (i < 8) d.Obj(g, "Rope", d.Tube("Rope", path, 0.34f, 12), new Vector3(x, F + 6.8f, 40), Quaternion.identity, Vector3.one, velvet);
                }
            }

            // テーブルの上のサイコロ(角を丸め、くぼんだ目を付ける)
            {
                var g = c.Group("Dice");
                var ivory = c.Mat("Ivory", new Color(0.88f, 0.85f, 0.77f), 0.7f);
                var pips = new Merger();
                var ball = BuildBall(12, 8);
                void Face(Vector3 n, Vector3 a, Vector3 b, params Vector2[] at)
                {
                    foreach (var p in at) pips.Add(ball, n * 0.99f + a * p.x + b * p.y, Quaternion.LookRotation(n), new Vector3(0.19f, 0.19f, 0.05f));
                }
                const float k = 0.48f;
                Face(Vector3.up, Vector3.right, Vector3.forward, new Vector2(-k, -k), new Vector2(k, -k), new Vector2(-k, k), new Vector2(k, k), Vector2.zero);
                Face(Vector3.back, Vector3.right, Vector3.up, new Vector2(-k, -k), Vector2.zero, new Vector2(k, k));
                Face(Vector3.right, Vector3.up, Vector3.forward, Vector2.zero);
                Face(Vector3.left, Vector3.up, Vector3.forward, new Vector2(-k, -k), new Vector2(k, k), new Vector2(-k, k), new Vector2(k, -k), new Vector2(0, k), new Vector2(0, -k));
                foreach (var (p, yaw) in new[] { (new Vector3(-21.4f, 0.5f, -6.8f), 24f), (new Vector3(-20.2f, 0.5f, -10.2f), -18f) })
                {
                    d.Obj(g, "Die", d.RoundedBox("Die", Vector3.one * 2, 0.28f, 5), p, Quaternion.Euler(0, yaw, 0), Vector3.one, ivory);
                    d.Obj(g, "Pips", d.Custom("Pips", () => pips.Build()), p, Quaternion.Euler(0, yaw, 0), Vector3.one, black);
                }
            }

            {
                var g = c.Group("Lights");
                d.PointLight(g, "SlotL", new Vector3(-32, 6, 46), new Color(1.0f, 0.75f, 0.45f), 320, 42);
                d.PointLight(g, "SlotR", new Vector3(32, 6, 46), new Color(1.0f, 0.75f, 0.45f), 320, 42);
            }

            c.Backdrop.Supports.Style = StageBackdrop.SupportStyle.None;
            d.Save();
        }
    }
}
