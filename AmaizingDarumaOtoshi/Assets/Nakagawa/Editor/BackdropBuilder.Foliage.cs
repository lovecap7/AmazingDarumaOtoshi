using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Nakagawa.EditorTools
{
    // 葉の1枚1枚が見える木と植え込み(BackdropBuilder.Places.cs の校庭で使う)
    //  ・葉は、小枝の絵を切り抜いた板(Merger.Card)を、葉の塊の表面にたくさん並べて作る。塊の中は暗い芯でふさぐ
    //  ・板の法線は塊の中心から外向きにそろえる(板の向きのままだと、1枚ごとに明るさがばらばらになる)
    //  ・幹と枝は、先が細くなる管(BuildLimb)に樹皮の模様を貼る
    public static partial class BackdropBuilder
    {
        const int kLeafCells = 2;   // 葉の絵は 2×2 の4種類(0・1 は暗い、2・3 は明るい)

        sealed class Foliage
        {
            public readonly Merger Leaves = new Merger(), Core = new Merger(), Wood = new Merger();
        }

        // 小枝の葉の絵(4種類)。葉の外は透明
        static Texture2D LeafTex(Detail d, string name, Color dark, Color light, int leaves, int seed)
        {
            var list = new List<(Vector2 at, Vector2 dir, float length, float width, Color color)>[kLeafCells * kLeafCells];
            for (int cell = 0; cell < list.Length; cell++)
            {
                var rng = new System.Random(seed + cell);
                list[cell] = new List<(Vector2, Vector2, float, float, Color)>();
                for (int i = 0; i < leaves; i++)
                {
                    // 外側の葉から先に置く(後に置いた葉が上に重なる)
                    float r = 0.41f * Mathf.Sqrt(1.0f - i / (float)leaves);
                    float a = i * 2.39996f + (float)rng.NextDouble() * 0.7f;
                    var at = new Vector2(0.5f + Mathf.Cos(a) * r, 0.5f + Mathf.Sin(a) * r);
                    float turn = a + ((float)rng.NextDouble() - 0.5f) * 1.8f;
                    float bright = Mathf.Clamp01((cell / 2) * 0.45f + (float)rng.NextDouble() * 0.45f + 0.15f * i / leaves);
                    Color c = Color.Lerp(dark, light, bright);
                    if (rng.NextDouble() < 0.06) c = Color.Lerp(c, new Color(0.5f, 0.48f, 0.16f), 0.35f);
                    float length = 0.135f + (float)rng.NextDouble() * 0.05f;
                    list[cell].Add((at, new Vector2(Mathf.Cos(turn), Mathf.Sin(turn)), length, length * 0.3f, c));
                }
            }
            Color clear = Color.Lerp(dark, light, 0.3f);
            clear.a = 0;
            return d.Tex(name, 1024, (u, v) =>
            {
                int cx = Mathf.Min(kLeafCells - 1, (int)(u * kLeafCells)), cy = Mathf.Min(kLeafCells - 1, (int)(v * kLeafCells));
                var p = new Vector2(u * kLeafCells - cx, v * kLeafCells - cy);
                var cells = list[cy * kLeafCells + cx];
                for (int i = cells.Count - 1; i >= 0; i--)
                {
                    var leaf = cells[i];
                    Vector2 q = p - leaf.at;
                    float t = Vector2.Dot(q, leaf.dir) / leaf.length + 0.5f;
                    if (t <= 0 || t >= 1) continue;
                    float s = (q.x * -leaf.dir.y + q.y * leaf.dir.x) / leaf.width;
                    float half = Mathf.Pow(Mathf.Sin(Mathf.Pow(t, 0.8f) * Mathf.PI), 0.8f);
                    float side = Mathf.Abs(s);
                    if (side > half) continue;
                    // 葉脈の筋・片側の陰・縁の暗がり
                    float shade = 0.86f + (s > 0 ? 0.16f : 0.0f) - 0.22f * Mathf.Pow(side / half, 3) + 0.08f * t;
                    if (side < 0.09f) shade += 0.16f;
                    Color c = leaf.color * shade;
                    c.a = 1;
                    return c;
                }
                return clear;
            }, false, false, true);
        }

        // 切り抜いて両面を描くマテリアル
        static Material CutoutMat(Detail d, string name, Texture2D tex, float smoothness, Color tint)
        {
            var mat = d.TexMat(name, tex, Vector2.one, smoothness, tint);
            mat.SetFloat("_AlphaClip", 1);
            mat.SetFloat("_AlphaToMask", 1);
            mat.SetFloat("_Cutoff", 0.45f);
            mat.SetFloat("_Cull", 0);
            mat.EnableKeyword("_ALPHATEST_ON");
            mat.SetOverrideTag("RenderType", "TransparentCutout");
            mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
            mat.doubleSidedGI = true;
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return mat;
        }

        // 葉の塊1つ(だ円の球)。minY より低い向きには葉を付けない(-1 〜 1)
        static void AddLeafClump(Foliage f, Vector3 center, Vector3 radius, float card, float density, float minY, int seed)
        {
            var rng = new System.Random(seed);
            float Rand(float range) => ((float)rng.NextDouble() - 0.5f) * 2 * range;
            f.Core.Add(BuildBall(10, 6), center, Quaternion.identity, radius * 0.76f, 0);
            float mean = (radius.x + radius.y + radius.z) / 3.0f;
            int count = Mathf.CeilToInt(4 * Mathf.PI * mean * mean / (card * card) * density);
            for (int i = 0; i < count; i++)
            {
                float y = 1 - 2 * (i + 0.5f) / count;
                if (y < minY) break;
                float a = i * 2.39996f + Rand(0.4f), flat = Mathf.Sqrt(1 - y * y);
                var dir = new Vector3(Mathf.Cos(a) * flat, y, Mathf.Sin(a) * flat);
                var at = center + Vector3.Scale(dir, radius) * (0.94f + Rand(0.14f));
                var face = (dir + new Vector3(Rand(0.42f), Rand(0.42f), Rand(0.42f))).normalized;
                var rot = Quaternion.LookRotation(-face, Mathf.Abs(face.y) > 0.95f ? Vector3.forward : Vector3.up) * Quaternion.Euler(0, 0, Rand(180));
                var normal = (dir + new Vector3(Rand(0.22f), 0.25f + Rand(0.22f), Rand(0.22f))).normalized;
                // 上を向いた所ほど明るい葉にする
                int cell = (y + Rand(0.55f) > 0.12f ? 2 : 0) + rng.Next(2);
                float size = card * (0.85f + (float)rng.NextDouble() * 0.35f);
                f.Leaves.Card(at, rot * Vector3.right * size, rot * Vector3.up * size, normal, new Rect((cell % kLeafCells) / (float)kLeafCells, (cell / kLeafCells) / (float)kLeafCells, 1.0f / kLeafCells, 1.0f / kLeafCells));
            }
        }

        // 木1本(根元の広がった幹・枝・枝先の葉の塊)
        static void AddLeafTree(Foliage f, Vector3 pos, float height, int seed)
        {
            var rng = new System.Random(seed);
            float R(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            float girth = height * 0.05f;
            Vector3 top = pos + new Vector3(R(-0.04f, 0.04f), 0.66f, R(-0.04f, 0.04f)) * height;
            top.y = pos.y + height * 0.66f;
            Vector3 mid = Vector3.Lerp(pos, top, 0.5f) + new Vector3(R(-0.02f, 0.02f), 0, R(-0.02f, 0.02f)) * height;
            f.Wood.Add(BuildLimb(new[] { pos, pos + (mid - pos) * 0.12f, mid, top }, new[] { girth * 1.7f, girth * 1.12f, girth * 0.88f, girth * 0.42f }, 14, 4.0f), Matrix4x4.identity);
            // 根の張り出し
            for (int i = 0; i < 5; i++)
            {
                float a = i * 1.2566f + R(-0.3f, 0.3f);
                var dir = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                f.Wood.Add(BuildLimb(new[] { pos + new Vector3(0, girth * 1.6f, 0) + dir * girth * 0.5f, pos + new Vector3(0, girth * 0.5f, 0) + dir * girth * 1.5f, pos - new Vector3(0, girth * 0.25f, 0) + dir * girth * 2.7f },
                    new[] { girth * 0.55f, girth * 0.42f, girth * 0.16f }, 8, 4.0f), Matrix4x4.identity);
            }
            // 枝と、枝先の塊。上の段ほど中心に寄せて、丸い樹形にする
            const int kBranches = 11;
            for (int i = 0; i < kBranches; i++)
            {
                float t = i / (float)(kBranches - 1);
                float a = i * 2.39996f + R(-0.25f, 0.25f);
                float reach = height * Mathf.Lerp(0.25f, 0.05f, t * t) * R(0.88f, 1.12f);
                var tip = pos + new Vector3(Mathf.Cos(a) * reach, height * (Mathf.Lerp(0.5f, 0.87f, t) + R(-0.02f, 0.02f)), Mathf.Sin(a) * reach);
                Vector3 from = Vector3.Lerp(pos, top, Mathf.Lerp(0.52f, 0.97f, t));
                Vector3 bend = Vector3.Lerp(from, tip, 0.5f) + Vector3.down * height * 0.012f;
                f.Wood.Add(BuildLimb(new[] { from, bend, tip }, new[] { girth * Mathf.Lerp(0.4f, 0.24f, t), girth * 0.24f, girth * 0.1f }, 7, 4.0f), Matrix4x4.identity);
                float s = height * R(0.125f, 0.165f);
                AddLeafClump(f, tip, new Vector3(s * 1.12f, s * 0.82f, s * 1.12f), height * 0.08f, 2.1f, -0.8f, seed * 31 + i);
            }
        }

        // 太さの変わる管(幹・枝)。UV の u は1周、v は長さ ÷ uvPeriod
        static Mesh BuildLimb(Vector3[] path, float[] radius, int sides, float uvPeriod)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            const int kSteps = 4;
            int rings = (path.Length - 1) * kSteps + 1;
            Vector3 At(float t)
            {
                // 点をなめらかにつなぐ(Catmull-Rom)
                int i = Mathf.Min((int)t, path.Length - 2);
                float f = t - i;
                Vector3 b = path[i], c = path[i + 1], a = i > 0 ? path[i - 1] : b * 2 - c, e = i + 2 < path.Length ? path[i + 2] : c * 2 - b;
                return 0.5f * (2 * b + (c - a) * f + (2 * a - 5 * b + 4 * c - e) * f * f + (3 * b - a - 3 * c + e) * f * f * f);
            }
            float length = 0;
            for (int r = 0; r < rings; r++)
            {
                float t = r / (float)kSteps;
                Vector3 p = At(t), axis = (At(Mathf.Min(t + 0.1f, path.Length - 1)) - At(Mathf.Max(t - 0.1f, 0))).normalized;
                if (r > 0) length += Vector3.Distance(p, At(t - 1.0f / kSteps));
                Vector3 side = Vector3.Cross(axis, Mathf.Abs(axis.y) > 0.9f ? Vector3.forward : Vector3.up).normalized, up = Vector3.Cross(side, axis);
                int i = Mathf.Min((int)t, path.Length - 2);
                float width = Mathf.Lerp(radius[i], radius[i + 1], t - i);
                for (int k = 0; k <= sides; k++)
                {
                    float a = k * Mathf.PI * 2 / sides;
                    Vector3 n = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    vertices.Add(p + n * width);
                    normals.Add(n);
                    uvs.Add(new Vector2(k / (float)sides, length / uvPeriod));
                }
            }
            int ring = sides + 1;
            for (int r = 0; r < rings - 1; r++)
                for (int k = 0; k < sides; k++)
                {
                    int s = r * ring + k, n = s + ring;
                    triangles.AddRange(new[] { s, s + 1, n, s + 1, n + 1, n });
                }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            return mesh;
        }

        // 樹皮(縦に割れた筋)の高さ
        static float Bark(float u, float v)
        {
            float bend = (Fbm(u * 4, v * 4, 4, 641) - 0.5f) * 0.12f;
            float crack = Mathf.Abs(Fbm((u + bend) * 14, v * 3, 14, 642) - 0.5f) * 2;
            return Mathf.Clamp01(crack * 2.6f) * 0.75f + Fbm(u * 48, v * 24, 48, 643) * 0.25f;
        }
    }
}
