using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // 実際の場所として作り直した背景
    //  ・ArenaReal: 満員のアリーナ(Stage23 特設ステージ)
    //  ・SchoolyardReal: 運動会の校庭(DebugStage22 加速サーキット)
    //  ・HarborReal: 港の防波堤(DebugStage21 波打つ防波堤)
    public static partial class BackdropBuilder
    {
        internal const string kArenaRealId = "ArenaReal";
        internal const string kSchoolyardRealId = "SchoolyardReal";
        internal const string kHarborRealId = "HarborReal";

        static IEnumerable<BackdropDef> PlaceDefinitions()
        {
            yield return new BackdropDef
            {
                Id = kArenaRealId,
                Title = "満員のアリーナ",
                Description = "照明を落としたアリーナの中央に組んだ特設ステージ。まわりを電光掲示の帯とすり鉢状の客席が囲み、客席はペンライトを振るだるまの観客で埋まっている。フロアにはテレビカメラと表彰台がある。",
                Build = BuildArenaReal,
            };
            yield return new BackdropDef
            {
                Id = kSchoolyardRealId,
                Title = "運動会の校庭",
                Description = "石灰でトラックの線を引いた土の校庭。ステージはトラックの内側に組んだ台で、まわりにはカラーコーン・ハードル・サッカーボールとゴール・跳び箱・ラインカーが置いてあり、奥には植え込みと木、校舎が並んでいる。",
                Build = BuildSchoolyardReal,
            };
            yield return new BackdropDef
            {
                Id = kHarborRealId,
                Title = "港の防波堤",
                Description = "海に突き出たコンクリートの防波堤。まわりは消波ブロックが囲み、沖には漁船が浮かび、右には赤い灯台、左には釣り道具を並べた浮き桟橋がある。",
                Build = BuildHarborReal,
            };
        }

        //========================================
        // 満員のアリーナ(Stage23)
        //========================================

        static void BuildArenaReal(Ctx c)
        {
            float T = kTableTop;
            var d = new Detail(c);

            // 床(黒に近い紺の、つやのある床に、光の輪)
            const float kFloorSize = 130.0f;
            var floorTex = d.Tex("Floor", 2048, (u, v) =>
            {
                float x = (u - 0.5f) * kFloorSize, z = (v - 0.5f) * kFloorSize;
                float n = Fbm(u * 40, v * 40, 40, 501);
                Color k = Color.Lerp(new Color(0.055f, 0.065f, 0.105f), new Color(0.08f, 0.09f, 0.14f), n);
                float px = Mathf.Abs(Frac(x / 4.0f) - 0.5f), pz = Mathf.Abs(Frac(z / 4.0f) - 0.5f);
                if (Mathf.Max(px, pz) > 0.49f) k *= 0.55f;
                float r = Mathf.Sqrt(x * x + z * z * 1.08f);
                float ring = Mathf.Exp(-Mathf.Pow((r - 18.5f) / 0.22f, 2)) + Mathf.Exp(-Mathf.Pow((r - 19.6f) / 0.12f, 2)) * 0.7f;
                float halo = Mathf.Exp(-Mathf.Pow((r - 18.8f) / 1.8f, 2)) * 0.12f;
                k += new Color(0.45f, 0.62f, 0.9f) * (ring * 0.75f + halo);
                k.a = 1;
                return k;
            }, false);
            {
                var g = c.Group("ArenaFloor");
                c.Prim(PrimitiveType.Quad, g, "Floor", new Vector3(0, T, 0), new Vector3(kFloorSize, kFloorSize, 1), Quaternion.Euler(90, 0, 0), d.TexMat("Floor", floorTex, Vector2.one, 0.45f, Color.white));
            }

            // 客席(だ円に沿った段)と、いちばん前の電光掲示の帯
            const float kFrom = -30, kTo = 210;
            const int kRows = 8;
            const float kRx = 30.0f, kRz = 27.0f, kRowDepth = 2.7f, kRowHeight = 1.75f, kFascia = 3.2f;
            {
                var g = c.Group("Stands");
                var stepTex = d.Tex("Step", 256, (u, v) => Concrete(u, v, 511, new Color(0.17f, 0.18f, 0.25f), new Color(0.12f, 0.13f, 0.19f)));
                var step = d.TexMat("Step", stepTex, Vector2.one, 0.25f, Color.white);
                var edge = c.Mat("StepEdge", new Color(0.32f, 0.36f, 0.48f), 0.4f);
                for (int i = 0; i < kRows; i++)
                {
                    float off = i * kRowDepth, y = T + kFascia + i * kRowHeight;
                    int row = i;
                    d.Obj(g, $"Step_{i}", d.Custom($"Step_{i}", () => BuildArcStep(kRx + off, kRz + off, kRowDepth, row == 0 ? T : y - kRowHeight, y, kFrom, kTo, 96, 6)), Vector3.zero, Quaternion.identity, Vector3.one, step);
                    d.Obj(g, $"Edge_{i}", d.Custom($"Edge_{i}", () => BuildArcStep(kRx + off - 0.03f, kRz + off - 0.03f, 0.22f, y - 0.16f, y + 0.02f, kFrom, kTo, 96, 6)), Vector3.zero, Quaternion.identity, Vector3.one, edge);
                }
                float back = kRows * kRowDepth;
                d.Obj(g, "BackWall", d.Custom("BackWall", () => BuildArcStep(kRx + back, kRz + back, 1, T, T + 45, kFrom, kTo, 96, 6)), Vector3.zero, Quaternion.identity, Vector3.one, c.Mat("BackWall", new Color(0.06f, 0.065f, 0.1f), 0.2f));

                // 電光掲示の帯(紺の地に、金の矢羽と赤い線)
                var ledTex = d.Tex("Led", 512, (u, v) =>
                {
                    float w = Mathf.Abs(v - 0.5f) * 2;
                    if (w > 0.86f) return new Color(0.95f, 0.75f, 0.32f);
                    if (w > 0.74f) return new Color(0.05f, 0.07f, 0.18f);
                    float chevron = Frac(u * 8 + w * 0.35f);
                    Color k = Color.Lerp(new Color(0.07f, 0.1f, 0.27f), new Color(0.12f, 0.18f, 0.42f), 1 - w);
                    if (chevron < 0.18f) k = Color.Lerp(k, new Color(0.75f, 0.2f, 0.2f), 0.85f);
                    else if (chevron < 0.24f) k = new Color(0.9f, 0.86f, 0.78f);
                    float dot = (Mathf.Abs(Frac(u * 128) - 0.5f) + Mathf.Abs(Frac(v * 32) - 0.5f)) * 0.35f;
                    k *= 1.0f - dot * 0.5f;
                    k.a = 1;
                    return k;
                });
                var led = GlowMat(c, "Led", new Color(0.92f, 0.92f, 0.95f), ledTex, new Vector2(1, 9.6f / 2.0f));
                d.Obj(g, "Led", d.Custom("LedBand", () => BuildArcStep(kRx - 0.12f, kRz - 0.12f, 0.1f, T + 0.7f, T + 2.7f, kFrom, kTo, 96, 9.6f)), Vector3.zero, Quaternion.identity, Vector3.one, led);
            }

            // 観客(だるま)。4組に分けて、少しずつずらして跳ねさせる
            {
                var g = c.Group("Crowd");
                var crowdTex = CrowdTex(d);
                var crowdMat = d.TexMat("Crowd", crowdTex, Vector2.one, 0.4f, new Color(0.54f, 0.54f, 0.6f));
                var glow = new[] { GlowMat(c, "PenlightA", new Color(0.95f, 0.5f, 0.5f)), GlowMat(c, "PenlightB", new Color(0.5f, 0.75f, 0.95f)) };

                var body = BuildLathe(kCrowdProfile, 16);
                // 回転体の UV の真ん中(-X)を、顔の向き(+Z)に合わせる
                var turn = Matrix4x4.Rotate(Quaternion.Euler(0, 90, 0));
                const int kGroups = 4;
                var mergers = new Merger[kGroups];
                var sticks = new[] { new Merger[kGroups], new Merger[kGroups] };
                for (int i = 0; i < kGroups; i++) { mergers[i] = new Merger(); sticks[0][i] = new Merger(); sticks[1][i] = new Merger(); }
                var rng = new System.Random(2301);
                for (int row = 0; row < kRows; row++)
                {
                    float off = (row + 0.5f) * kRowDepth, y = T + kFascia + row * kRowHeight;
                    float rx = kRx + off, rz = kRz + off;
                    float deg = kFrom + 2 + (row % 2) * 1.6f;
                    while (deg < kTo - 1)
                    {
                        float a = deg * Mathf.Deg2Rad;
                        float speed = Mathf.Sqrt(Mathf.Pow(Mathf.Sin(a) * rx, 2) + Mathf.Pow(Mathf.Cos(a) * rz, 2));
                        deg += 2.35f / speed * Mathf.Rad2Deg;
                        if (rng.NextDouble() < 0.07) continue;
                        var p = new Vector3(Mathf.Cos(a) * rx, y, Mathf.Sin(a) * rz);
                        var rot = Quaternion.LookRotation(new Vector3(-p.x, 0, -p.z).normalized) * Quaternion.Euler(0, (float)(rng.NextDouble() - 0.5) * 24, (float)(rng.NextDouble() - 0.5) * 7);
                        float s = 0.92f + (float)rng.NextDouble() * 0.22f;
                        int k = rng.Next(kGroups);
                        var m = Matrix4x4.TRS(p, rot, Vector3.one * s);
                        // 赤いだるまを多めに
                        int color = rng.NextDouble() < 0.4 ? 0 : rng.Next(1, 6);
                        mergers[k].Add(body, m * turn, CrowdCell(color));
                        if (rng.NextDouble() < 0.42)
                        {
                            Vector3 hand = m.MultiplyPoint3x4(new Vector3(0.95f, 1.2f, 0.25f));
                            Vector3 tip = hand + rot * Quaternion.Euler(0, 0, (float)(rng.NextDouble() - 0.5) * 60) * new Vector3(0, 1.3f, 0);
                            sticks[rng.Next(2)][k].Rod(hand, tip, 0.14f);
                        }
                    }
                }
                for (int i = 0; i < kGroups; i++)
                {
                    int k = i;
                    var group = new GameObject($"Crowd_{i}").transform;
                    group.SetParent(g, false);
                    NoShadow(d.Obj(group, "Body", d.Custom($"Crowd_{i}", () => mergers[k].Build()), Vector3.zero, Quaternion.identity, Vector3.one, crowdMat));
                    for (int s = 0; s < 2; s++)
                    {
                        int si = s;
                        NoShadow(d.Obj(group, $"Penlight_{s}", d.Custom($"Penlight_{i}_{s}", () => sticks[si][k].Build()), Vector3.zero, Quaternion.identity, Vector3.one, glow[s]));
                    }
                    Bob(group.gameObject, 0.42f, 0, 1.5f, i * 0.25f, true);
                }
            }

            var black = c.Mat("Black", new Color(0.06f, 0.06f, 0.07f), 0.45f);
            var metal = c.Mat("Metal", new Color(0.5f, 0.52f, 0.56f), 0.65f, 0.8f);

            // テレビカメラ(西)
            {
                var g = c.Anchored("TvCamera", new Vector2(-1, 0.15f), 8.5f);
                foreach (float a in new[] { 90f, 210f, 330f })
                {
                    var foot = new Vector3(Mathf.Cos(a * Mathf.Deg2Rad) * 2.6f, T + 0.1f, Mathf.Sin(a * Mathf.Deg2Rad) * 2.6f);
                    d.Obj(g, "Leg", d.Tube($"CamLeg_{a}", new List<Vector3> { Vector3.zero, new Vector3(0, T + 5.2f, 0) - foot }, 0.16f, 10), foot, Quaternion.identity, Vector3.one, metal);
                }
                c.Cylinder(g, "Head", new Vector3(0, T + 5.6f, 0), 0.7f, 0.9f, black);
                var rot = Quaternion.Euler(8, 98, 0);
                Vector3 at = new Vector3(0, T + 7.2f, 0);
                d.Obj(g, "Body", d.RoundedBox("CamBody", new Vector3(2.0f, 2.3f, 4.0f), 0.25f, 3), at, rot, Vector3.one, c.Mat("CamBody", new Color(0.13f, 0.14f, 0.17f), 0.5f));
                var lens = d.Lathe("CamLens", new[] { new Vector2(0, 0), new Vector2(0.62f, 0), new Vector2(0.62f, 1.4f), new Vector2(0.86f, 1.7f), new Vector2(0.86f, 2.3f), new Vector2(0.72f, 2.3f), new Vector2(0.6f, 2.0f), new Vector2(0, 2.0f) }, 28);
                d.Obj(g, "Lens", lens, at + rot * new Vector3(0, 0, 1.9f), rot * Quaternion.Euler(90, 0, 0), Vector3.one, black);
                d.Obj(g, "Finder", d.RoundedBox("CamFinder", new Vector3(0.7f, 0.7f, 1.4f), 0.15f, 2), at + rot * new Vector3(0.7f, 1.5f, -1.0f), rot, Vector3.one, black);
                c.Sphere(g, "Tally", at + rot * new Vector3(0, 1.35f, 1.7f), Vector3.one * 0.42f, GlowMat(c, "Tally", new Color(1.0f, 0.25f, 0.2f)));
                d.Obj(g, "Mic", d.Tube("CamMic", new List<Vector3> { Vector3.zero, new Vector3(0, 0, 2.4f) }, 0.22f, 12), at + rot * new Vector3(-0.6f, 1.6f, -0.2f), rot, Vector3.one, black);
            }

            // 表彰台とトロフィー(東)
            {
                var g = c.Anchored("Podium", new Vector2(1, 0.12f), 8.5f);
                var white = c.Mat("Podium", new Color(0.86f, 0.87f, 0.9f), 0.5f);
                var red = c.Mat("PodiumTop", new Color(0.6f, 0.13f, 0.13f), 0.25f);
                var rot = Quaternion.Euler(0, 58, 0);
                foreach (var (no, x, h) in new[] { ("2", -3.3f, 2.6f), ("1", 0f, 3.8f), ("3", 3.3f, 1.9f) })
                {
                    Vector3 p = rot * new Vector3(x, 0, 0) + new Vector3(0, T + h * 0.5f, 0);
                    d.Obj(g, $"Step{no}", d.RoundedBox($"Podium{no}", new Vector3(3.2f, h, 3.2f), 0.12f, 2), p, rot, Vector3.one, white);
                    d.Obj(g, $"Carpet{no}", d.RoundedBox("PodiumCarpet", new Vector3(2.8f, 0.12f, 2.8f), 0.05f, 1), p + new Vector3(0, h * 0.5f + 0.03f, 0), rot, Vector3.one, red);
                    Label(c, g, $"No{no}", no, p + rot * new Vector3(0, 0, -1.64f), rot, new Vector2(2.4f, h * 0.85f), 18, new Color(0.3f, 0.08f, 0.08f));
                }
                var gold = c.Mat("Gold", new Color(0.86f, 0.64f, 0.24f), 0.78f, 0.9f);
                var cup = d.Lathe("Trophy", new[]
                {
                    new Vector2(0, 0), new Vector2(0.75f, 0), new Vector2(0.75f, 0.4f), new Vector2(0.28f, 0.6f), new Vector2(0.18f, 1.2f), new Vector2(0.3f, 1.45f),
                    new Vector2(0.85f, 1.9f), new Vector2(1.08f, 2.6f), new Vector2(1.15f, 3.2f), new Vector2(1.05f, 3.2f), new Vector2(0.95f, 2.6f), new Vector2(0, 2.0f),
                }, 36);
                Vector3 top = new Vector3(0, T + 3.95f, 0);
                d.Obj(g, "Trophy", cup, top, Quaternion.identity, Vector3.one, gold);
                foreach (float side in new[] { -1f, 1f })
                {
                    var path = new List<Vector3>();
                    for (int i = 0; i <= 10; i++) { float a = Mathf.Lerp(-80, 80, i / 10f) * Mathf.Deg2Rad; path.Add(new Vector3(side * (0.95f + Mathf.Cos(a) * 0.62f), 2.45f + Mathf.Sin(a) * 0.6f, 0)); }
                    d.Obj(g, "Handle", d.Tube($"TrophyHandle{side}", path, 0.1f, 8), top, rot, Vector3.one, gold);
                }
            }

            // ステージの床下(紺の台と、光の帯)
            SetSupports(c, StageBackdrop.SupportStyle.Block, 1, 1, null, c.Mat("StageBase", new Color(0.09f, 0.1f, 0.17f), 0.5f));
            {
                var g = c.Group("StageLight");
                var strip = GlowMat(c, "StageStrip", new Color(0.75f, 0.88f, 1.0f));
                foreach (float s in new[] { -1f, 1f })
                {
                    NoShadow(c.Box(g, "StripX", new Vector3(0, -1.35f, s * 9.0f), new Vector3(20.2f, 0.28f, 0.2f), 0, strip));
                    NoShadow(c.Box(g, "StripZ", new Vector3(s * 10.0f, -1.35f, 0), new Vector3(0.2f, 0.28f, 18.2f), 0, strip));
                }
            }

            // 客席・フロアを照らす光
            {
                var g = c.Group("Lights");
                d.PointLight(g, "NorthLight", new Vector3(0, 12, 22), new Color(0.75f, 0.84f, 1.0f), 130, 48);
                d.PointLight(g, "WestLight", new Vector3(-24, 9, 14), new Color(1.0f, 0.66f, 0.55f), 100, 38);
                d.PointLight(g, "EastLight", new Vector3(24, 9, 14), new Color(0.6f, 0.75f, 1.0f), 100, 38);
            }

            // ステージの床(20×18。青みのある灰色のパネルと、中央の紋・金の縁取り)・壁
            var stageTex = d.Tex("StagePanel", 1024, (u, v) =>
            {
                float x = (u - 0.5f) * 20, z = (v - 0.5f) * 18;
                float shade = 0.94f + Hash01(Mathf.FloorToInt(u * 10), Mathf.FloorToInt(v * 9), 521) * 0.1f + (Fbm(u * 60, v * 60, 60, 522) - 0.5f) * 0.05f;
                Color k = new Color(0.34f, 0.4f, 0.51f) * shade;
                float seam = Mathf.Min(0.5f - Mathf.Abs(Frac(u * 10) - 0.5f), 0.5f - Mathf.Abs(Frac(v * 9) - 0.5f));
                if (seam < 0.012f) k *= 0.62f;
                else if (seam < 0.03f) k *= 1.08f;
                float r = Mathf.Sqrt(x * x + z * z);
                Color mark = new Color(0.5f, 0.56f, 0.66f);
                if (Mathf.Abs(r - 3.4f) < 0.11f || Mathf.Abs(r - 3.05f) < 0.04f) k = mark;
                float border = Mathf.Min(10 - Mathf.Abs(x), 9 - Mathf.Abs(z));
                if (Mathf.Abs(border - 1.55f) < 0.08f) k = new Color(0.68f, 0.56f, 0.32f);
                k.a = 1;
                return k;
            }, false);
            c.FloorMaterial = d.TexMat("StageFloor", stageTex, Vector2.one, 0.55f, Color.white);
            c.WallMaterial = c.SeeThroughMat("StageWall", new Color(0.78f, 0.8f, 0.85f), 0.55f);
            d.Save();
        }

        // 観客のだるま。プレイヤーのだるま(Fujihara/Model/Daruma)と同じ、筒の上が丸い形(半径 1)を粗くしたもの
        static readonly Vector2[] kCrowdProfile =
        {
            new Vector2(0.96f, 0), new Vector2(1, 0.06f), new Vector2(1, 1.14f), new Vector2(0.975f, 1.34f), new Vector2(0.93f, 1.5f),
            new Vector2(0.85f, 1.66f), new Vector2(0.7f, 1.79f), new Vector2(0.42f, 1.86f), new Vector2(0, 1.88f),
        };

        const int kCrowdColumns = 3, kCrowdRows = 2;

        // 絵の升(色ごと)。となりの色がにじまないように少し内側を使う
        static Rect CrowdCell(int color) => new Rect((color % kCrowdColumns + 0.01f) / kCrowdColumns, (color / kCrowdColumns + 0.01f) / kCrowdRows, 0.98f / kCrowdColumns, 0.98f / kCrowdRows);

        // 6色のだるまの絵(体の色と、金の縁の付いた白い顔。目と眉は描かない)
        static Texture2D CrowdTex(Detail d)
        {
            var colors = new[] { new Color(0.62f, 0.1f, 0.09f), new Color(0.72f, 0.55f, 0.16f), new Color(0.13f, 0.22f, 0.52f), new Color(0.17f, 0.4f, 0.24f), new Color(0.78f, 0.77f, 0.75f), new Color(0.63f, 0.5f, 0.35f) };
            Color gold = new Color(0.8f, 0.58f, 0.24f), face = new Color(0.9f, 0.85f, 0.76f);
            var length = new float[kCrowdProfile.Length];
            for (int i = 1; i < length.Length; i++) length[i] = length[i - 1] + Vector2.Distance(kCrowdProfile[i], kCrowdProfile[i - 1]);
            // 絵の縦の位置 → 高さ(m)
            float Height(float v)
            {
                float s = v * length[length.Length - 1];
                for (int i = 1; i < length.Length; i++)
                    if (s <= length[i]) return Mathf.Lerp(kCrowdProfile[i - 1].y, kCrowdProfile[i].y, (s - length[i - 1]) / (length[i] - length[i - 1]));
                return kCrowdProfile[length.Length - 1].y;
            }
            return d.Tex("Crowd", 1024, (u, v) =>
            {
                int column = Mathf.Min(kCrowdColumns - 1, (int)(u * kCrowdColumns)), row = Mathf.Min(kCrowdRows - 1, (int)(v * kCrowdRows));
                float cu = u * kCrowdColumns - column, cv = v * kCrowdRows - row;
                Color k = colors[row * kCrowdColumns + column] * (0.94f + Fbm(u * 24, v * 24, 24, 531) * 0.12f);
                float angle = (cu - 0.5f) * Mathf.PI * 2;
                if (Mathf.Abs(angle) < 1.4f)
                {
                    // 正面から見た角の丸い四角(中心の高さ 1.04m)
                    float x = Mathf.Sin(angle), y = Height(cv) - 1.04f;
                    float Rim(float w, float h) => Mathf.Pow(Mathf.Pow(Mathf.Abs(x) / w, 3.4f) + Mathf.Pow(Mathf.Abs(y) / h, 3.4f), 1 / 3.4f);
                    if (Rim(0.6f, 0.53f) < 1) k = face;
                    else if (Rim(0.69f, 0.61f) < 1) k = gold;
                }
                k.a = 1;
                return k;
            }, false);
        }

        //========================================
        // 運動会の校庭(DebugStage22)
        //========================================

        static void BuildSchoolyardReal(Ctx c)
        {
            float T = kTableTop;
            var d = new Detail(c);

            Color Dirt(float u, float v)
            {
                float n = Fbm(u * 5, v * 5, 5, 601) * 0.55f + Fbm(u * 34, v * 34, 34, 602) * 0.45f;
                Color k = Color.Lerp(new Color(0.56f, 0.44f, 0.31f), new Color(0.7f, 0.57f, 0.42f), n);
                float h = Hash01(Mathf.FloorToInt(u * 256), Mathf.FloorToInt(v * 256), 603);
                if (h > 0.985f) k *= 0.8f;
                else if (h < 0.01f) k *= 1.12f;
                k.a = 1;
                return k;
            }
            var dirtTex = d.Tex("Dirt", 512, Dirt);
            var dirtNormal = NormalTex(d, "DirtNormal", 512, (u, v) => Fbm(u * 24, v * 24, 24, 604) * 0.25f + Fbm(u * 80, v * 80, 80, 605) * 0.08f, 10);
            var grassTex = d.Tex("Grass", 512, (u, v) =>
            {
                float n = Fbm(u * 6, v * 6, 6, 611) * 0.5f + Fbm(u * 60, v * 60, 60, 612) * 0.5f;
                return Color.Lerp(new Color(0.24f, 0.36f, 0.14f), new Color(0.44f, 0.55f, 0.24f), n);
            });
            var chalkTex = d.Tex("Chalk", 256, (u, v) =>
            {
                float n = Fbm(u * 30, v * 30, 30, 613);
                return Color.Lerp(Dirt(u, v), new Color(0.95f, 0.94f, 0.9f), Mathf.Clamp01((n - 0.22f) * 5));
            });
            var chalk = d.TexMat("Chalk", chalkTex, Vector2.one, 0.1f, Color.white);

            // 地面・トラックの線・外側の芝
            {
                var g = c.Group("Ground");
                c.Prim(PrimitiveType.Quad, g, "Dirt", new Vector3(0, T, 0), new Vector3(300, 300, 1), Quaternion.Euler(90, 0, 0),
                    SurfaceMat(d, "Dirt", dirtTex, dirtNormal, 0.9f, new Vector2(20, 20), 0.08f, Color.white));
                for (int i = 0; i < 6; i++)
                {
                    float r = 21.5f + i * 3.4f;
                    int k = i;
                    NoShadow(d.Obj(g, $"Lane_{i}", d.Custom($"Lane_{i}", () => BuildArcStep(r, r + 2.5f, 0.34f, 0, 0, 0, 360, 120, 6)), new Vector3(0, T + 0.05f, 0), Quaternion.identity, Vector3.one, chalk));
                }
                NoShadow(d.Obj(g, "Grass", d.Custom("Grass", () => BuildArcStep(42, 42, 120, 0, 0, 0, 360, 120, 7)), new Vector3(0, T + 0.04f, 0), Quaternion.identity, Vector3.one, d.TexMat("Grass", grassTex, Vector2.one, 0.08f, Color.white)));
                // スタートの線
                foreach (float x in new[] { -30f, 30f }) c.Box(g, "StartLine", new Vector3(x, T + 0.03f, 0), new Vector3(17, 0.06f, 0.45f), 0, chalk);
            }

            // 植え込みと木
            {
                var g = c.Group("Trees");
                var dark = new Color(0.13f, 0.25f, 0.08f);
                var leafTex = LeafTex(d, "Leaf", dark, new Color(0.38f, 0.54f, 0.2f), 72, 660);
                var leafMat = CutoutMat(d, "Leaf", leafTex, 0.12f, Color.white);
                var coreMat = c.Mat("LeafCore", new Color(0.09f, 0.17f, 0.06f), 0.02f);
                var barkTex = d.Tex("Bark", 512, (u, v) => Color.Lerp(new Color(0.17f, 0.12f, 0.085f), new Color(0.43f, 0.34f, 0.26f), Bark(u, v)));
                var barkMat = SurfaceMat(d, "Bark", barkTex, NormalTex(d, "BarkNormal", 512, (u, v) => Bark(u, v) * 0.1f, 4), 1.0f, Vector2.one, 0.08f, Color.white);

                var rng = new System.Random(2201);
                float R(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
                void Build(string name, Foliage f)
                {
                    d.Obj(g, name + "Leaf", d.Custom(name + "Leaf", () => f.Leaves.Build()), Vector3.zero, Quaternion.identity, Vector3.one, leafMat);
                    NoShadow(d.Obj(g, name + "Core", d.Custom(name + "Core", () => f.Core.Build()), Vector3.zero, Quaternion.identity, Vector3.one, coreMat));
                }
                // 植え込み(刈り込んだ低木を並べる。葉は木より小さい)
                var hedge = new Foliage();
                for (int i = 0; i < 52; i++)
                    AddLeafClump(hedge, new Vector3(-69 + i * 2.7f + R(-0.2f, 0.2f), T + 0.9f, 47 + R(0, 0.7f)), new Vector3(R(1.9f, 2.2f), R(1.75f, 2.1f), R(1.6f, 1.9f)), 0.95f, 2.3f, -0.45f, 5000 + i);
                Build("Hedge", hedge);

                var trees = new Foliage();
                for (int i = 0; i < 9; i++) AddLeafTree(trees, new Vector3(-60 + i * 15 + R(0, 4), T, 51 + R(0, 2)), R(15, 19), 700 + i);
                foreach (var p in new[] { new Vector3(-46, T, 30), new Vector3(47, T, 32), new Vector3(-50, T, 14), new Vector3(51, T, 12) }) AddLeafTree(trees, p, 16, 820 + (int)p.x);
                Build("Tree", trees);
                d.Obj(g, "TreeWood", d.Custom("TreeWood", () => trees.Wood.Build()), Vector3.zero, Quaternion.identity, Vector3.one, barkMat);
            }

            // 校舎(1階の窓と、腰壁)
            {
                var g = c.Group("School");
                var schoolTex = d.Tex("School", 1024, (u, v) =>
                {
                    float n = Fbm(u * 12, v * 12, 12, 631);
                    Color wall = Color.Lerp(new Color(0.78f, 0.74f, 0.66f), new Color(0.86f, 0.83f, 0.75f), n);
                    float fx = Frac(u * 2), fy = Frac(v * 2);
                    if (fy < 0.06f) return wall * 0.72f;
                    bool window = fx > 0.08f && fx < 0.92f && fy > 0.34f && fy < 0.82f;
                    if (!window) return wall;
                    float wx = Frac((fx - 0.08f) / 0.84f * 4), wy = (fy - 0.34f) / 0.48f;
                    if (wx < 0.05f || wx > 0.95f || wy < 0.04f || wy > 0.96f || Mathf.Abs(wy - 0.68f) < 0.02f) return new Color(0.62f, 0.65f, 0.67f);
                    Color glass = Color.Lerp(new Color(0.22f, 0.32f, 0.38f), new Color(0.48f, 0.62f, 0.7f), Mathf.Clamp01(wy * 0.7f + Mathf.Abs(Frac(wx + wy * 0.6f) - 0.5f) * 0.5f));
                    return wx < 0.34f ? Color.Lerp(glass, new Color(0.88f, 0.85f, 0.76f), 0.65f) : glass;
                });
                c.Box(g, "Building", new Vector3(0, T + 13, 64), new Vector3(150, 26, 12), 0, d.TexMat("School", schoolTex, new Vector2(4, 1), 0.3f, Color.white));
                c.Box(g, "Base", new Vector3(0, T + 0.6f, 57.8f), new Vector3(152, 1.2f, 1.4f), 0, c.Mat("SchoolBase", new Color(0.5f, 0.49f, 0.46f), 0.15f));
            }

            // カラーコーン(北西・南東)
            {
                var orange = c.Mat("ConeOrange", new Color(0.86f, 0.33f, 0.12f), 0.4f);
                var white = c.Mat("ConeWhite", new Color(0.9f, 0.9f, 0.88f), 0.4f);
                var body = d.Lathe("ConeBody", new[] { new Vector2(1.0f, 0), new Vector2(1.0f, 0.02f), new Vector2(0.2f, 3.9f), new Vector2(0.16f, 4.0f), new Vector2(0, 4.0f) }, 28);
                var band = d.Lathe("ConeBand", new[] { new Vector2(0.72f, 1.5f), new Vector2(0.5f, 2.55f) }, 28);
                var foot = d.RoundedBox("ConeFoot", new Vector3(2.7f, 0.28f, 2.7f), 0.1f, 2);
                void AddCone(Transform g, Vector3 p, float yaw)
                {
                    d.Obj(g, "Foot", foot, p + new Vector3(0, 0.14f, 0), Quaternion.Euler(0, yaw, 0), Vector3.one, orange);
                    d.Obj(g, "Cone", body, p + new Vector3(0, 0.2f, 0), Quaternion.identity, Vector3.one, orange);
                    d.Obj(g, "Band", band, p + new Vector3(0, 0.2f, 0), Quaternion.identity, new Vector3(1.02f, 1, 1.02f), white);
                }
                var nw = c.Anchored("Cones", new Vector2(-1, 0.6f), 10);
                AddCone(nw, new Vector3(0, T, 0), 10);
                AddCone(nw, new Vector3(-0.6f, T, 5), 32);
                AddCone(nw, new Vector3(2.0f, T, 9.6f), -8);
                var se = c.Anchored("Cones2", new Vector2(1, -0.2f), 7.5f);
                AddCone(se, new Vector3(0, T, 0), 15);
            }

            // ハードル(北東のレーン)
            {
                var g = c.Anchored("Hurdles", new Vector2(0.9f, 1), 7);
                var steel = c.Mat("HurdleSteel", new Color(0.6f, 0.62f, 0.65f), 0.65f, 0.7f);
                var barTex = d.Tex("HurdleBar", 128, (u, v) => Frac(u * 3) < 0.5f ? new Color(0.92f, 0.92f, 0.9f) : new Color(0.12f, 0.12f, 0.14f));
                var bar = d.TexMat("HurdleBar", barTex, Vector2.one, 0.4f, Color.white);
                foreach (var p in new[] { new Vector3(0, T, 0), new Vector3(7.8f, T, -6.0f) })
                {
                    var m = new Merger();
                    foreach (float x in new[] { -2.7f, 2.7f })
                    {
                        m.Rod(new Vector3(x, 0.15f, 0), new Vector3(x, 4.2f, 0), 0.2f);
                        m.Rod(new Vector3(x, 0.15f, 0.2f), new Vector3(x, 0.15f, -2.6f), 0.2f);
                    }
                    m.Rod(new Vector3(-2.7f, 0.15f, -2.6f), new Vector3(2.7f, 0.15f, -2.6f), 0.1f);
                    d.Obj(g, "Frame", d.Custom("HurdleFrame", () => m.Build()), p, Quaternion.Euler(0, 12, 0), Vector3.one, steel);
                    c.Prim(PrimitiveType.Cube, g, "Bar", p + new Vector3(0, 4.0f, 0), new Vector3(6.0f, 0.95f, 0.16f), Quaternion.Euler(0, 12, 0), bar);
                }
            }

            // サッカーボール(東)
            {
                var g = c.Anchored("SoccerBall", new Vector2(1, 0.12f), 9.0f);
                var centers = SoccerCenters();
                var ballTex = d.Tex("SoccerBall", 1024, (u, v) =>
                {
                    float th = (v - 0.5f) * Mathf.PI, ph = u * Mathf.PI * 2;
                    var dir = new Vector3(Mathf.Cos(th) * Mathf.Cos(ph), Mathf.Sin(th), Mathf.Cos(th) * Mathf.Sin(ph));
                    float best = 9, second = 9;
                    int bestIndex = 0;
                    for (int i = 0; i < centers.Count; i++)
                    {
                        // 五角形(先頭の12個)は、六角形より小さい
                        float a = Mathf.Acos(Mathf.Clamp(Vector3.Dot(dir, centers[i]), -1, 1)) + (i < 12 ? 0.055f : 0);
                        if (a < best) { second = best; best = a; bestIndex = i; }
                        else if (a < second) second = a;
                    }
                    Color k = bestIndex < 12 ? new Color(0.09f, 0.09f, 0.1f) : new Color(0.93f, 0.93f, 0.9f);
                    if (second - best < 0.022f) k = bestIndex < 12 ? new Color(0.2f, 0.2f, 0.2f) : new Color(0.55f, 0.55f, 0.53f);
                    float dirt = Mathf.Clamp01((Fbm(u * 8, v * 8, 8, 641) - 0.5f) * 2.5f);
                    return Color.Lerp(k, new Color(0.6f, 0.48f, 0.34f), dirt * 0.4f);
                });
                d.Obj(g, "Ball", d.Custom("SoccerBall", () => BuildBall(40, 24)), new Vector3(0, T + 2.3f, 0), Quaternion.Euler(25, 40, 15), Vector3.one * 2.3f, d.TexMat("SoccerBall", ballTex, Vector2.one, 0.5f, Color.white));
            }

            // 跳び箱(西)
            {
                var g = c.Anchored("VaultingBox", new Vector2(-1, 0.16f), 9);
                var woodTex = d.Tex("BoxWood", 256, (u, v) => WoodGrain(v, u, 651, new Color(0.8f, 0.63f, 0.42f), new Color(0.68f, 0.5f, 0.31f)));
                var wood = d.TexMat("BoxWood", woodTex, Vector2.one, 0.35f, Color.white);
                var pad = c.Mat("BoxPad", new Color(0.88f, 0.87f, 0.82f), 0.25f);
                var line = c.Mat("BoxLine", new Color(0.3f, 0.21f, 0.13f), 0.2f);
                var rot = Quaternion.Euler(0, 14, 0);
                for (int i = 0; i < 4; i++)
                {
                    float w = 5.2f - i * 0.5f;
                    d.Obj(g, $"Tier_{i}", d.RoundedBox("BoxTier", new Vector3(w, 1.22f, 8.0f - i * 0.2f), 0.1f, 2), new Vector3(0, T + 0.64f + i * 1.3f, 0), rot, Vector3.one, wood);
                    c.Prim(PrimitiveType.Cube, g, $"Gap_{i}", new Vector3(0, T + 1.28f + i * 1.3f, 0), new Vector3(w - 0.4f, 0.12f, 7.5f - i * 0.2f), rot, line);
                }
                d.Obj(g, "Pad", d.RoundedBox("BoxPad", new Vector3(3.5f, 0.9f, 7.4f), 0.35f, 4), new Vector3(0, T + 5.65f, 0), rot, Vector3.one, pad);
            }

            // ラインカー(南西)
            {
                var g = c.Anchored("LineMarker", new Vector2(-1, -0.3f), 8.0f);
                var red = c.Mat("MarkerRed", new Color(0.66f, 0.16f, 0.14f), 0.5f);
                var steel = c.Mat("HurdleSteel", new Color(0.6f, 0.62f, 0.65f), 0.65f, 0.7f);
                var rubber = c.Mat("Rubber", new Color(0.1f, 0.1f, 0.11f), 0.3f);
                var rot = Quaternion.Euler(0, 24, 0);
                Vector3 at = new Vector3(0, T, 0);
                d.Obj(g, "Tank", d.RoundedBox("MarkerTank", new Vector3(2.3f, 2.0f, 3.2f), 0.25f, 3), at + new Vector3(0, 1.9f, 0), rot, Vector3.one, red);
                var wheel = d.Lathe("MarkerWheel", new[] { new Vector2(0, -0.2f), new Vector2(0.62f, -0.2f), new Vector2(0.75f, -0.1f), new Vector2(0.75f, 0.1f), new Vector2(0.62f, 0.2f), new Vector2(0, 0.2f) }, 24);
                foreach (float x in new[] { -1.4f, 1.4f }) foreach (float z in new[] { -1.1f, 1.1f })
                    d.Obj(g, "Wheel", wheel, at + rot * new Vector3(x, 0.75f, z), rot * Quaternion.Euler(0, 0, 90), Vector3.one, rubber);
                var path = new List<Vector3> { new Vector3(-0.9f, 2.4f, -1.4f), new Vector3(-0.9f, 5.2f, -4.4f), new Vector3(0.9f, 5.2f, -4.4f), new Vector3(0.9f, 2.4f, -1.4f) };
                d.Obj(g, "Handle", d.Tube("MarkerHandle", path, 0.13f, 10), at, rot, Vector3.one, steel);
            }

            // サッカーゴール(北の奥)
            {
                var g = c.Group("Goal");
                var white = c.Mat("GoalWhite", new Color(0.9f, 0.9f, 0.9f), 0.5f);
                var m = new Merger();
                foreach (float x in new[] { -8f, 8f })
                {
                    m.Rod(new Vector3(x, 0, 0), new Vector3(x, 8, 0), 0.28f);
                    m.Rod(new Vector3(x, 8, 0), new Vector3(x, 0.2f, 5), 0.14f);
                    m.Rod(new Vector3(x, 0.2f, 0), new Vector3(x, 0.2f, 5), 0.14f);
                }
                m.Rod(new Vector3(-8.2f, 8, 0), new Vector3(8.2f, 8, 0), 0.28f);
                m.Rod(new Vector3(-8, 0.2f, 5), new Vector3(8, 0.2f, 5), 0.14f);
                for (int i = 1; i < 16; i++) m.Rod(new Vector3(-8 + i, 8, 0), new Vector3(-8 + i, 0.2f, 5), 0.035f);
                for (int i = 1; i < 9; i++) { float t = i / 9f; m.Rod(new Vector3(-8, Mathf.Lerp(8, 0.2f, t), 5 * t), new Vector3(8, Mathf.Lerp(8, 0.2f, t), 5 * t), 0.035f); }
                d.Obj(g, "Goal", d.Custom("Goal", () => m.Build()), new Vector3(0, T, 38), Quaternion.identity, Vector3.one, white);
            }

            // ステージの床(踏み固めた土に、石灰のコースの線)・壁(赤と白の縁石)・床下(木の台)
            var stageTex = d.Tex("StageGround", 1024, (u, v) =>
            {
                float x = (u - 0.5f) * 32, z = (v - 0.5f) * 32;
                float n = Fbm(u * 10, v * 10, 10, 661) * 0.6f + Fbm(u * 90, v * 90, 90, 662) * 0.4f;
                Color k = Color.Lerp(new Color(0.47f, 0.385f, 0.3f), new Color(0.56f, 0.465f, 0.365f), n);
                // コース(角の丸い四角)の内側・外側の線と、走った跡
                float r = Mathf.Pow(Mathf.Pow(Mathf.Abs(x), 4) + Mathf.Pow(Mathf.Abs(z), 4), 0.25f);
                if (r > 7.2f && r < 12.8f) k *= 0.93f + (Fbm(u * 6, v * 6, 6, 663) - 0.5f) * 0.1f;
                float line = Mathf.Min(Mathf.Abs(r - 7.2f), Mathf.Abs(r - 12.8f));
                float powder = Fbm(u * 70, v * 70, 70, 664);
                if (line < 0.17f) k = Color.Lerp(k, new Color(0.88f, 0.86f, 0.8f), Mathf.Clamp01((powder - 0.2f) * 4) * 0.85f);
                k.a = 1;
                return k;
            }, false);
            c.FloorMaterial = d.TexMat("StageFloor", stageTex, Vector2.one, 0.1f, Color.white);
            c.WallMaterial = c.SeeThroughMat("StageWall", new Color(0.7f, 0.2f, 0.17f), 0.4f);
            c.SeeThroughMat("StageWallB", new Color(0.88f, 0.87f, 0.83f), 0.4f);
            SetSupports(c, StageBackdrop.SupportStyle.Block, 1, 1, null, c.Mat("StageBase", new Color(0.42f, 0.33f, 0.24f), 0.2f));
            d.Save();
        }

        // サッカーボールの模様の中心(先頭の12個が五角形、残り20個が六角形)
        static List<Vector3> SoccerCenters()
        {
            float p = (1 + Mathf.Sqrt(5)) * 0.5f;
            var five = new List<Vector3>();
            foreach (float a in new[] { -1f, 1f }) foreach (float b in new[] { -p, p })
            {
                five.Add(new Vector3(0, a, b).normalized);
                five.Add(new Vector3(a, b, 0).normalized);
                five.Add(new Vector3(b, 0, a).normalized);
            }
            var list = new List<Vector3>(five);
            for (int i = 0; i < 12; i++) for (int j = i + 1; j < 12; j++) for (int k = j + 1; k < 12; k++)
            {
                if (Vector3.Dot(five[i], five[j]) < 0.4f || Vector3.Dot(five[j], five[k]) < 0.4f || Vector3.Dot(five[i], five[k]) < 0.4f) continue;
                list.Add((five[i] + five[j] + five[k]).normalized);
            }
            return list;
        }

        //========================================
        // 港の防波堤(DebugStage21)
        //========================================

        static void BuildHarborReal(Ctx c)
        {
            const float kSea = -3.2f;
            var d = new Detail(c);

            var concreteTex = d.Tex("Concrete", 512, (u, v) => Concrete(u, v, 801, new Color(0.68f, 0.67f, 0.64f), new Color(0.53f, 0.52f, 0.5f)));
            var concreteNormal = NormalTex(d, "ConcreteNormal", 512, (u, v) => Fbm(u * 30, v * 30, 30, 804) * 0.12f + Fbm(u * 100, v * 100, 100, 805) * 0.05f, 6);
            var concrete = SurfaceMat(d, "Concrete", concreteTex, concreteNormal, 0.45f, Vector2.one, 0.18f, Color.white);

            // 海(氷の海 IceSea と同じ水面のシェーダー。色は昼の港の青緑、うねりは少し大きく)
            {
                var g = c.Group("Sea");
                float WaveHeight(float u, float v)
                {
                    float swell = 1.0f - Mathf.Abs(Fbm(u * 5, v * 5, 5, 811) * 2.0f - 1.0f);
                    return Mathf.Pow(swell, 1.5f) * 0.32f + Fbm(u * 11, v * 11, 11, 812) * 0.09f + Fbm(u * 29, v * 29, 29, 813) * 0.018f;
                }
                var normal = NormalTex(d, "SeaNormal", 512, WaveHeight, 12);
                var foam = d.Tex("SeaFoam", 256, (u, v) =>
                {
                    float streak = Mathf.Pow(1.0f - Mathf.Abs(Fbm(u * 6, v * 6, 6, 814) * 2.0f - 1.0f), 4.0f);
                    float k = Mathf.Clamp01(streak * 0.8f + (Fbm(u * 40, v * 40, 40, 815) - 0.5f) * 0.6f + 0.1f);
                    return new Color(k, k, k);
                });
                var sea = GetMaterial(c.Id, "Sea", Shader.Find("Nakagawa/Water"), new Color(0.03f, 0.15f, 0.24f), 0.93f, 0);
                sea.SetTexture("_NormalMap", normal);
                sea.SetTexture("_FoamMap", foam);
                sea.SetColor("_ShallowColor", new Color(0.12f, 0.36f, 0.42f));
                sea.SetColor("_ScatterColor", new Color(0.16f, 0.42f, 0.5f));
                sea.SetFloat("_WaveHeight", 0.27f);
                sea.SetFloat("_WaveTimeScale", 0.9f);
                sea.SetFloat("_WaveScale", 12);
                sea.SetFloat("_NormalStrength", 0.34f);
                sea.SetFloat("_WaveSpeed", 0.05f);
                sea.SetFloat("_Opacity", 0.88f);
                sea.SetFloat("_ShallowOpacity", 0.5f);
                sea.SetFloat("_FoamDistance", 0.9f);
                EditorUtility.SetDirty(sea);
                NoShadow(d.Obj(g, "Water", d.Grid("WaterGrid", 1500, 0.45f, 0.1f), new Vector3(0, kSea, 0), Quaternion.identity, Vector3.one, sea));
                c.Box(g, "Seabed", new Vector3(0, kTableTop - 0.5f, 0), new Vector3(3000, 1, 3000), 0, c.Mat("Seabed", new Color(0.03f, 0.09f, 0.12f), 0.05f));
            }

            // 消波ブロック(4本足)。防波堤の東西と北を囲む
            {
                var g = c.Group("Tetrapods");
                var leg = BuildLathe(new[] { new Vector2(0.62f, 0), new Vector2(0.4f, 1.5f), new Vector2(0.36f, 1.62f), new Vector2(0.25f, 1.7f), new Vector2(0, 1.7f) }, 12);
                var unit = new Merger();
                unit.Add(leg, Vector3.zero, Quaternion.identity, Vector3.one);
                for (int i = 0; i < 3; i++) unit.Add(leg, Vector3.zero, Quaternion.Euler(0, i * 120, 0) * Quaternion.Euler(109.5f, 0, 0), Vector3.one);
                unit.Add(BuildBall(12, 8), Vector3.zero, Quaternion.identity, Vector3.one * 0.62f);
                var unitMesh = unit.Build();
                var all = new Merger();
                var rng = new System.Random(2101);
                void Put(float x, float z, float y, float scale)
                {
                    var rot = Quaternion.Euler((float)(rng.NextDouble() - 0.5) * 70, (float)rng.NextDouble() * 360, (float)(rng.NextDouble() - 0.5) * 70);
                    all.Add(unitMesh, new Vector3(x + (float)(rng.NextDouble() - 0.5) * 0.9f, y + (float)(rng.NextDouble() - 0.5) * 0.5f, z + (float)(rng.NextDouble() - 0.5) * 0.9f), rot, Vector3.one * scale);
                }
                // 北の列(手前が高く、沖へ向かって低い)
                for (int i = 0; i < 15; i++) Put(-20.5f + i * 2.95f, 16.6f, -2.5f, 1.55f);
                for (int i = 0; i < 14; i++) Put(-19.0f + i * 2.95f, 19.6f, -3.5f, 1.55f);
                foreach (float side in new[] { -1f, 1f })
                {
                    for (int i = 0; i < 11; i++) Put(side * 17.8f, -13.0f + i * 2.85f, -2.6f, 1.5f);
                    for (int i = 0; i < 9; i++) if (side > 0 || i > 5) Put(side * 20.8f, -11.0f + i * 3.1f, -3.6f, 1.5f);
                }
                d.Obj(g, "Tetrapods", d.Custom("Tetrapods", () => all.Build()), Vector3.zero, Quaternion.identity, Vector3.one, concrete);
            }

            // 灯台(北東。小さな岩場の上)
            {
                var g = c.Anchored("Lighthouse", new Vector2(1, 0.72f), 12);
                var redTex = d.Tex("TowerRed", 256, (u, v) =>
                {
                    float n = Fbm(u * 8, v * 8, 8, 821);
                    float stain = Mathf.Clamp01((Fbm(u * 16, v * 3, 16, 822) - 0.55f) * 3);
                    return Color.Lerp(new Color(0.72f, 0.17f, 0.13f), new Color(0.6f, 0.14f, 0.12f), n) * (1 - stain * 0.2f);
                });
                var red = d.TexMat("TowerRed", redTex, Vector2.one, 0.35f, Color.white);
                var white = c.Mat("TowerWhite", new Color(0.88f, 0.87f, 0.84f), 0.35f);
                d.Obj(g, "Base", d.Lathe("TowerBase", new[] { new Vector2(0, 0), new Vector2(4.4f, 0), new Vector2(4.0f, 5.2f), new Vector2(4.0f, 5.2f), new Vector2(0, 5.2f) }, 8), new Vector3(0, -6.8f, 0), Quaternion.Euler(0, 22, 0), Vector3.one, concrete);
                float y = -1.6f;
                d.Obj(g, "Tower", d.Lathe("Tower", new[] { new Vector2(2.1f, 0), new Vector2(1.9f, 0.5f), new Vector2(1.35f, 6.2f), new Vector2(1.35f, 6.2f), new Vector2(2.0f, 6.5f), new Vector2(2.0f, 6.5f), new Vector2(2.0f, 6.85f), new Vector2(2.0f, 6.85f), new Vector2(0, 6.85f) }, 32), new Vector3(0, y, 0), Quaternion.identity, Vector3.one, red);
                d.Obj(g, "Belt", d.Lathe("TowerBelt", new[] { new Vector2(1.71f, 3.0f), new Vector2(1.58f, 4.4f) }, 32), new Vector3(0, y, 0), Quaternion.identity, Vector3.one, white);
                var rail = new Merger();
                for (int i = 0; i < 12; i++)
                {
                    float a = i * Mathf.PI / 6, b = a + Mathf.PI / 6;
                    var p = new Vector3(Mathf.Cos(a) * 1.85f, 6.85f, Mathf.Sin(a) * 1.85f);
                    var q = new Vector3(Mathf.Cos(b) * 1.85f, 6.85f, Mathf.Sin(b) * 1.85f);
                    rail.Rod(p, p + Vector3.up * 0.9f, 0.08f);
                    rail.Rod(p + Vector3.up * 0.9f, q + Vector3.up * 0.9f, 0.08f);
                }
                d.Obj(g, "Rail", d.Custom("TowerRail", () => rail.Build()), new Vector3(0, y, 0), Quaternion.identity, Vector3.one, white);
                c.Cylinder(g, "Lamp", new Vector3(0, y + 7.7f, 0), 0.75f, 1.6f, GlowMat(c, "Lamp", new Color(1.0f, 0.93f, 0.7f)));
                d.Obj(g, "Roof", d.Lathe("TowerRoof", new[] { new Vector2(0, 8.5f), new Vector2(1.05f, 8.5f), new Vector2(1.0f, 8.7f), new Vector2(0.2f, 9.4f), new Vector2(0, 9.5f) }, 24), new Vector3(0, y, 0), Quaternion.identity, Vector3.one, red);
                c.Prim(PrimitiveType.Cube, g, "Door", new Vector3(-1.0f, y + 1.3f, -1.68f), new Vector3(1.0f, 2.0f, 0.2f), Quaternion.Euler(-5, 30, 0), white);
            }

            // 漁船(沖に2そう。集魚灯を下げたイカ釣り船)
            {
                var hullTexA = HullTex(d, "HullA", new Color(0.16f, 0.32f, 0.5f));
                var hullTexB = HullTex(d, "HullB", new Color(0.6f, 0.2f, 0.17f));
                AddBoat(c, d, "BoatA", new Vector3(-15, kSea + 0.3f, 32), 112, hullTexA, 0.0f);
                AddBoat(c, d, "BoatB", new Vector3(12, kSea + 0.3f, 37), 74, hullTexB, 0.4f);
            }

            // 沖の岸壁(黄色い車止めと、係船柱・積んだ魚の箱)
            {
                var g = c.Group("Quay");
                var quay = SurfaceMat(d, "Quay", concreteTex, concreteNormal, 0.8f, new Vector2(16, 3), 0.15f, new Color(0.92f, 0.92f, 0.92f));
                c.Box(g, "Quay", new Vector3(0, -6.2f, 62), new Vector3(260, 9.6f, 28), 0, quay);
                var stopTex = d.Tex("CarStop", 128, (u, v) => Frac(u * 2 + v * 0.5f) < 0.5f ? new Color(0.86f, 0.68f, 0.16f) : new Color(0.13f, 0.13f, 0.13f));
                c.Box(g, "CarStop", new Vector3(0, -1.1f, 48.9f), new Vector3(260, 0.7f, 0.8f), 0, d.TexMat("CarStop", stopTex, new Vector2(40, 1), 0.2f, Color.white));
                var tire = d.Lathe("Fender", new[] { new Vector2(0.55f, -0.4f), new Vector2(1.1f, -0.42f), new Vector2(1.3f, -0.2f), new Vector2(1.3f, 0.2f), new Vector2(1.1f, 0.42f), new Vector2(0.55f, 0.4f), new Vector2(0.45f, 0), new Vector2(0.55f, -0.4f) }, 24);
                var rubber = c.Mat("Rubber", new Color(0.09f, 0.09f, 0.1f), 0.3f);
                for (int i = 0; i < 15; i++) d.Obj(g, "Fender", tire, new Vector3(-56 + i * 8, -2.4f, 47.6f), Quaternion.Euler(90, 0, 0), Vector3.one, rubber);
            }

            // 浮き(オレンジと黄色のブイの列)
            {
                var g = c.Group("Buoys");
                var orange = c.Mat("BuoyOrange", new Color(0.86f, 0.36f, 0.12f), 0.5f);
                var yellow = c.Mat("BuoyYellow", new Color(0.88f, 0.7f, 0.18f), 0.5f);
                var buoy = d.Lathe("Buoy", new[] { new Vector2(0, -0.9f), new Vector2(0.6f, -0.7f), new Vector2(0.9f, 0), new Vector2(0.65f, 0.7f), new Vector2(0.2f, 0.95f), new Vector2(0.2f, 1.25f), new Vector2(0, 1.25f) }, 20);
                for (int i = 0; i < 12; i++)
                {
                    float t = i / 11f;
                    var p = new Vector3(Mathf.Lerp(-46, 44, t), kSea + 0.15f, 26 + Mathf.Sin(t * 7) * 1.5f - t * 3);
                    if (p.x > 18 && p.x < 34) continue;
                    Bob(d.Obj(g, "Buoy", buoy, p, Quaternion.identity, Vector3.one * 0.85f, i % 3 == 0 ? yellow : orange), 0.18f, 9, 0.35f, t * 3, false);
                }
            }

            // 浮き桟橋(西)と釣り道具
            {
                var g = c.Anchored("Pontoon", new Vector2(-1, 0.1f), 9.8f);
                var plankTex = d.Tex("PierPlanks", 512, (u, v) => Planks(u, v, 8, 831));
                var plank = d.TexMat("PierPlanks", plankTex, new Vector2(1, 1.6f), 0.2f, new Color(0.78f, 0.74f, 0.7f));
                float y = kSea + 1.2f;
                d.Obj(g, "Deck", d.RoundedBox("PierDeck", new Vector3(8, 0.6f, 20), 0.12f, 2), new Vector3(0, y - 0.3f, 0), Quaternion.identity, Vector3.one, plank);
                var drum = c.Mat("Drum", new Color(0.2f, 0.36f, 0.5f), 0.4f);
                foreach (float z in new[] { -7f, 0f, 7f }) c.Prim(PrimitiveType.Cylinder, g, "Float", new Vector3(0, y - 1.3f, z), new Vector3(1.7f, 3.9f, 1.7f), Quaternion.Euler(0, 0, 90), drum);
                var post = c.Mat("Post", new Color(0.36f, 0.27f, 0.19f), 0.2f);
                foreach (float x in new[] { -3.6f, 3.6f }) foreach (float z in new[] { -9f, 9f }) c.Cylinder(g, "Post", new Vector3(x, y + 0.4f, z), 0.32f, 4.4f, post);

                // クーラーボックス
                var rot = Quaternion.Euler(0, 24, 0);
                Vector3 at = new Vector3(-0.8f, y, 4.0f);
                d.Obj(g, "Cooler", d.RoundedBox("Cooler", new Vector3(3.4f, 1.8f, 2.1f), 0.22f, 3), at + new Vector3(0, 0.92f, 0), rot, Vector3.one, c.Mat("CoolerBlue", new Color(0.18f, 0.38f, 0.6f), 0.5f));
                d.Obj(g, "CoolerLid", d.RoundedBox("CoolerLid", new Vector3(3.6f, 0.5f, 2.3f), 0.18f, 3), at + new Vector3(0, 1.95f, 0), rot, Vector3.one, c.Mat("CoolerWhite", new Color(0.9f, 0.9f, 0.88f), 0.5f));
                // バケツ
                d.Obj(g, "Bucket", d.Lathe("Bucket", new[] { new Vector2(0, 0), new Vector2(0.8f, 0), new Vector2(1.1f, 1.7f), new Vector2(1.2f, 1.75f), new Vector2(1.02f, 1.7f), new Vector2(0.85f, 1.1f), new Vector2(0, 1.1f) }, 28), new Vector3(1.6f, y, 0.4f), Quaternion.identity, Vector3.one, c.Mat("Bucket", new Color(0.8f, 0.62f, 0.15f), 0.45f));
                // 救命浮き輪(紅白)
                var ringTex = d.Tex("LifeRing", 128, (u, v) => Frac(v * 4) < 0.28f ? new Color(0.78f, 0.2f, 0.15f) : new Color(0.92f, 0.91f, 0.88f));
                var ringPath = new List<Vector3>();
                for (int i = 0; i <= 40; i++) { float a = i * Mathf.PI / 20; ringPath.Add(new Vector3(Mathf.Cos(a) * 1.35f, 0, Mathf.Sin(a) * 1.35f)); }
                d.Obj(g, "LifeRing", d.Tube("LifeRing", ringPath, 0.4f, 14), new Vector3(-0.6f, y + 0.42f, -4.4f), Quaternion.Euler(0, 20, 0), Vector3.one, d.TexMat("LifeRing", ringTex, Vector2.one, 0.4f, Color.white));
                // 釣り竿(西の海へ)
                var rod = c.Mat("Rod", new Color(0.14f, 0.14f, 0.16f), 0.6f);
                foreach (float z in new[] { -1.2f, 1.6f })
                    d.Obj(g, "Rod", d.Tube("Rod", new List<Vector3> { Vector3.zero, new Vector3(-3, 1.8f, 0), new Vector3(-6, 2.9f, 0), new Vector3(-8.5f, 3.1f, 0), new Vector3(-10, 2.7f, 0) }, 0.07f, 8), new Vector3(-1.8f, y + 0.5f, z), Quaternion.Euler(0, z * 6, 0), Vector3.one, rod);
            }

            // ステージの床(30×26。継ぎ目のあるコンクリート。縁は潮で黒ずむ)・壁・床下
            var stageTex = d.Tex("StageConcrete", 1024, (u, v) =>
            {
                float x = (u - 0.5f) * 30, z = (v - 0.5f) * 26;
                Color k = Concrete(u, v, 841, new Color(0.51f, 0.51f, 0.495f), new Color(0.42f, 0.42f, 0.415f), false);
                float edge = Mathf.Min(15 - Mathf.Abs(x), 13 - Mathf.Abs(z));
                float damp = Mathf.Clamp01((3.4f - edge) / 2.4f + (Fbm(u * 12, v * 12, 12, 845) - 0.5f) * 1.4f);
                k = Color.Lerp(k, new Color(0.27f, 0.31f, 0.29f), damp * 0.6f);
                float jx = Mathf.Abs(Frac(x / 7.0f + 0.5f) - 0.5f) * 7.0f, jz = Mathf.Abs(Frac(z / 6.0f + 0.5f) - 0.5f) * 6.0f;
                float joint = Mathf.Min(3.5f - jx, 3.0f - jz);
                if (joint < 0.05f) k *= 0.55f;
                else if (joint < 0.12f) k *= 0.9f;
                k.a = 1;
                return k;
            }, false);
            c.FloorMaterial = d.TexMat("StageFloor", stageTex, Vector2.one, 0.3f, Color.white);
            c.WallMaterial = c.SeeThroughMat("StageWall", Color.white, 0.2f);
            c.WallMaterial.SetTexture("_BaseMap", concreteTex);
            EditorUtility.SetDirty(c.WallMaterial);
            SetSupports(c, StageBackdrop.SupportStyle.Block, 1, 1, null, concrete);
            c.Backdrop.Supports.Inset = 0.05f;
            d.Save();
        }

        // 船体の塗り(上は白、水ぎわは色の帯、船底は赤さび色)
        static Material HullTex(Detail d, string name, Color stripe)
        {
            var tex = d.Tex(name, 256, (u, v) =>
            {
                float w = Mathf.Min(v, 1 - v) * 2;   // 0: ふち 1: 船底
                float grime = Mathf.Clamp01((Fbm(u * 20, v * 3, 20, 851) - 0.55f) * 3) * 0.25f;
                Color k = w < 0.05f ? new Color(0.72f, 0.7f, 0.64f) : w < 0.3f ? new Color(0.88f, 0.88f, 0.86f) : w < 0.44f ? stripe : new Color(0.45f, 0.17f, 0.13f);
                return Color.Lerp(k, new Color(0.45f, 0.33f, 0.24f), grime);
            });
            var mat = d.TexMat(name, tex, Vector2.one, 0.45f, Color.white);
            mat.SetFloat("_Cull", 0);
            mat.doubleSidedGI = true;
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 漁船1そう(船首の向きは yaw)。波で揺れる
        static void AddBoat(Ctx c, Detail d, string name, Vector3 pos, float yaw, Material hull, float phase)
        {
            var g = new GameObject(name).transform;
            g.SetParent(c.Group(name + "Root"), false);
            var white = c.Mat("BoatWhite", new Color(0.88f, 0.88f, 0.85f), 0.45f);
            var glass = c.Mat("BoatGlass", new Color(0.12f, 0.2f, 0.26f), 0.85f);
            var steel = c.Mat("BoatSteel", new Color(0.55f, 0.57f, 0.6f), 0.6f, 0.6f);
            var none = Quaternion.identity;
            d.Obj(g, "Hull", d.Custom("Hull", () => BuildHull(17, 5.4f, 2.4f)), new Vector3(0, 1.2f, 0), none, Vector3.one, hull);
            d.Obj(g, "Cabin", d.RoundedBox("BoatCabin", new Vector3(3.2f, 3.2f, 4.6f), 0.25f, 3), new Vector3(0, 2.4f, -2.6f), none, Vector3.one, white);
            d.Obj(g, "Window", d.RoundedBox("BoatWindow", new Vector3(3.3f, 0.95f, 3.9f), 0.12f, 2), new Vector3(0, 3.1f, -2.6f), none, Vector3.one, glass);
            d.Obj(g, "WindowFront", d.RoundedBox("BoatWindowF", new Vector3(2.6f, 0.95f, 4.7f), 0.12f, 2), new Vector3(0, 3.1f, -2.6f), none, Vector3.one, glass);
            d.Obj(g, "Roof", d.RoundedBox("BoatRoof", new Vector3(3.8f, 0.28f, 5.4f), 0.12f, 2), new Vector3(0, 4.12f, -2.5f), none, Vector3.one, white);
            var m = new Merger();
            m.Rod(new Vector3(0, 0.6f, 4.6f), new Vector3(0, 6.6f, 4.6f), 0.18f);
            m.Rod(new Vector3(0, 4.0f, -4.6f), new Vector3(0, 7.0f, -4.6f), 0.18f);
            foreach (float x in new[] { -1.5f, 1.5f })
            {
                m.Rod(new Vector3(x, 5.6f, 4.6f), new Vector3(x, 5.6f, -4.6f), 0.05f);
                m.Rod(new Vector3(x, 5.6f, 4.6f), new Vector3(0, 6.2f, 4.6f), 0.05f);
                m.Rod(new Vector3(x, 5.6f, -4.6f), new Vector3(0, 6.2f, -4.6f), 0.05f);
            }
            d.Obj(g, "Mast", d.Custom("BoatMast", () => m.Build()), Vector3.zero, none, Vector3.one, steel);
            var lamps = new Merger();
            var ball = BuildBall(10, 7);
            for (int i = 0; i < 8; i++) foreach (float x in new[] { -1.5f, 1.5f }) lamps.Add(ball, new Vector3(x, 5.22f, 4.0f - i * 1.15f), none, new Vector3(0.28f, 0.34f, 0.28f));
            d.Obj(g, "Lamps", d.Custom("BoatLamps", () => lamps.Build()), Vector3.zero, none, Vector3.one, GlowMat(c, "BoatLamp", new Color(1.0f, 0.97f, 0.86f)));
            g.localPosition = pos;
            g.localRotation = Quaternion.Euler(0, yaw, 0);
            Bob(g.gameObject, 0.22f, 2.2f, 0.16f, phase, false);
        }
    }
}
