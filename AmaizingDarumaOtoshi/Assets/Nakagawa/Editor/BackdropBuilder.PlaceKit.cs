using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // 作り直した背景(BackdropBuilder.Places.cs)で使う部品
    public static partial class BackdropBuilder
    {
        // 小さな形をたくさんまとめて1つのメッシュにする(観客・消波ブロック・木など。描画の回数を減らす)
        // swatch を指定すると、その形の UV をパレット(PaletteTex)の色の升に集める
        sealed class Merger
        {
            readonly List<Vector3> m_vertices = new List<Vector3>();
            readonly List<Vector3> m_normals = new List<Vector3>();
            readonly List<Vector2> m_uvs = new List<Vector2>();
            readonly List<int> m_triangles = new List<int>();

            // cell: 元の UV を収める範囲(1枚の絵を升に分けて使うとき)
            public void Add(Mesh mesh, Matrix4x4 matrix, Rect cell)
            {
                int start = m_uvs.Count;
                Add(mesh, matrix);
                for (int i = start; i < m_uvs.Count; i++) m_uvs[i] = new Vector2(cell.x + m_uvs[i].x * cell.width, cell.y + m_uvs[i].y * cell.height);
            }

            // 四角い板1枚(葉など)。法線は面の向きと別に決められる
            public void Card(Vector3 center, Vector3 width, Vector3 height, Vector3 normal, Rect uv)
            {
                int s = m_vertices.Count;
                for (int i = 0; i < 4; i++)
                {
                    float x = i % 2, y = i / 2;
                    m_vertices.Add(center + width * (x - 0.5f) + height * (y - 0.5f));
                    m_normals.Add(normal);
                    m_uvs.Add(new Vector2(uv.x + uv.width * x, uv.y + uv.height * y));
                }
                m_triangles.AddRange(new[] { s, s + 2, s + 1, s + 1, s + 2, s + 3 });
            }

            public void Add(Mesh mesh, Matrix4x4 matrix, int swatch = -1)
            {
                int start = m_vertices.Count;
                var normalMatrix = matrix.inverse.transpose;
                var vertices = mesh.vertices;
                var normals = mesh.normals;
                var uvs = mesh.uv;
                for (int i = 0; i < vertices.Length; i++)
                {
                    m_vertices.Add(matrix.MultiplyPoint3x4(vertices[i]));
                    m_normals.Add(normalMatrix.MultiplyVector(normals[i]).normalized);
                    m_uvs.Add(swatch >= 0 ? SwatchUv(swatch) : (i < uvs.Length ? uvs[i] : Vector2.zero));
                }
                foreach (int t in mesh.triangles) m_triangles.Add(start + t);
            }

            public void Add(Mesh mesh, Vector3 pos, Quaternion rot, Vector3 scale, int swatch = -1) => Add(mesh, Matrix4x4.TRS(pos, rot, scale), swatch);
            public void Box(Vector3 pos, Vector3 size, Quaternion rot, int swatch = -1) => Add(BuiltinMesh("Cube.fbx"), pos, rot, size, swatch);

            // 2点をつなぐ丸い棒
            public void Rod(Vector3 a, Vector3 b, float radius, int swatch = -1)
            {
                Vector3 v = b - a;
                Add(BuiltinMesh("New-Cylinder.fbx"), (a + b) * 0.5f, Quaternion.FromToRotation(Vector3.up, v.normalized), new Vector3(radius * 2, v.magnitude * 0.5f, radius * 2), swatch);
            }

            public Mesh Build()
            {
                var mesh = new Mesh();
                if (m_vertices.Count > 65000) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(m_vertices);
                mesh.SetNormals(m_normals);
                mesh.SetUVs(0, m_uvs);
                mesh.SetTriangles(m_triangles, 0);
                mesh.RecalculateTangents();
                return mesh;
            }
        }

        // 背景のマテリアルを読み込む(StageBuilder から使う)
        internal static Material LoadMaterial(string backdropId, string name) => AssetDatabase.LoadAssetAtPath<Material>($"{kMaterialDir}/{backdropId}_{name}.mat");

        // 円柱は "New-Cylinder.fbx"(直径 1・高さ 2)を使う。"Cylinder.fbx" は直径 2 の別の形
        static Mesh BuiltinMesh(string name) => Resources.GetBuiltinResource<Mesh>(name);

        const int kPaletteSide = 8;
        static Vector2 SwatchUv(int i) => new Vector2((i % kPaletteSide + 0.5f) / kPaletteSide, (i / kPaletteSide + 0.5f) / kPaletteSide);

        // 色の升を並べたテクスチャ(Merger の swatch の番号順)
        static Texture2D PaletteTex(Detail d, string name, params Color[] colors)
        {
            return d.Tex(name, kPaletteSide * 8, (u, v) =>
            {
                int i = Mathf.FloorToInt(v * kPaletteSide) * kPaletteSide + Mathf.FloorToInt(u * kPaletteSide);
                return i < colors.Length ? colors[i] : Color.gray;
            }, false);
        }

        // 色と凹凸(法線)のテクスチャを貼ったマテリアル
        static Material SurfaceMat(Detail d, string name, Texture2D tex, Texture2D normal, float normalScale, Vector2 tiling, float smoothness, Color tint, float metallic = 0.0f)
        {
            var mat = d.TexMat(name, tex, tiling, smoothness, tint);
            mat.SetFloat("_Metallic", metallic);
            if (normal != null)
            {
                mat.SetTexture("_BumpMap", normal);
                mat.SetTextureScale("_BumpMap", tiling);
                mat.SetFloat("_BumpScale", normalScale);
                mat.EnableKeyword("_NORMALMAP");
            }
            EditorUtility.SetDirty(mat);
            AssetDatabase.SaveAssetIfDirty(mat);
            return mat;
        }

        // 光の当たり方に関係なく同じ明るさで描くマテリアル(電光掲示・ランプ)
        static Material GlowMat(Ctx c, string name, Color color, Texture2D tex = null, Vector2? tiling = null)
        {
            var mat = GetMaterial(c.Id, name, Shader.Find("Universal Render Pipeline/Unlit"), color, 0, 0);
            mat.SetTexture("_BaseMap", tex);
            mat.SetTextureScale("_BaseMap", tiling ?? Vector2.one);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 立てて置く文字(-Z を向く)
        static TMPro.TextMeshPro Label(Ctx c, Transform parent, string name, string text, Vector3 pos, Quaternion rot, Vector2 box, float maxSize, Color color)
        {
            var font = PresentationSettings.DefaultFont;
            string path = $"{kMaterialDir}/{c.Id}_Text_{ColorUtility.ToHtmlStringRGB(color)}.mat";
            var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(font.material);
                mat.SetColor("_FaceColor", color);
                AssetDatabase.CreateAsset(mat, path);
            }
            var label = ToyKit.Text3D(font, mat, text, parent, box, maxSize);
            label.name = name;
            label.transform.position = c.Root.TransformPoint(pos);
            label.transform.rotation = rot;
            label.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return label;
        }

        // だ円に沿った段(上面と、中心を向いた前面)。角度は東(+X)から左回り(度)
        static Mesh BuildArcStep(float rx, float rz, float depth, float bottom, float top, float fromDeg, float toDeg, int segments, float uvPeriod)
        {
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            float length = 0.0f;
            Vector3 last = Vector3.zero;
            for (int i = 0; i <= segments; i++)
            {
                float a = Mathf.Lerp(fromDeg, toDeg, i / (float)segments) * Mathf.Deg2Rad;
                var inner = new Vector3(Mathf.Cos(a) * rx, 0, Mathf.Sin(a) * rz);
                var outer = new Vector3(Mathf.Cos(a) * (rx + depth), 0, Mathf.Sin(a) * (rz + depth));
                if (i > 0) length += Vector3.Distance(inner, last);
                last = inner;
                Vector3 inward = -new Vector3(Mathf.Cos(a) / rx, 0, Mathf.Sin(a) / rz).normalized;
                float u = length / uvPeriod;
                vertices.Add(inner + Vector3.up * top); normals.Add(Vector3.up); uvs.Add(new Vector2(u, 0));
                vertices.Add(outer + Vector3.up * top); normals.Add(Vector3.up); uvs.Add(new Vector2(u, depth / uvPeriod));
                vertices.Add(inner + Vector3.up * bottom); normals.Add(inward); uvs.Add(new Vector2(u, 0));
                vertices.Add(inner + Vector3.up * top); normals.Add(inward); uvs.Add(new Vector2(u, (top - bottom) / uvPeriod));
                if (i == segments) break;
                int s = i * 4, n = s + 4;
                triangles.AddRange(new[] { s, n, s + 1, n, n + 1, s + 1 });
                if (top > bottom) triangles.AddRange(new[] { s + 2, n + 2, n + 3, s + 2, n + 3, s + 3 });
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateTangents();
            return mesh;
        }

        // 角を丸めた円柱(中心が原点)
        internal static Mesh NewRoundedCylinder(float radius, float height, float bevel, int segments)
        {
            float h = height * 0.5f, b = bevel * 0.3f;
            var mesh = BuildLathe(new[]
            {
                new Vector2(0, -h), new Vector2(radius - bevel, -h), new Vector2(radius - bevel, -h), new Vector2(radius - b, -h + b), new Vector2(radius, -h + bevel), new Vector2(radius, -h + bevel),
                new Vector2(radius, h - bevel), new Vector2(radius, h - bevel), new Vector2(radius - b, h - b), new Vector2(radius - bevel, h), new Vector2(radius - bevel, h), new Vector2(0, h),
            }, segments);
            mesh.RecalculateBounds();
            return mesh;
        }

        // 粗い球(下から上へ。観客の目・ボールなど)
        static Mesh BuildBall(int segments, int rings)
        {
            var profile = new Vector2[rings + 1];
            for (int i = 0; i <= rings; i++)
            {
                float a = (i / (float)rings - 0.5f) * Mathf.PI;
                profile[i] = new Vector2(Mathf.Max(0, Mathf.Cos(a)), Mathf.Sin(a));
            }
            return BuildLathe(profile, segments);
        }

        // でこぼこした丸い塊(木の葉・植え込み。半径 1)
        static Mesh BuildClump(int seed)
        {
            const int kSegments = 18, kRings = 12;
            var mesh = BuildBall(kSegments, kRings);
            var vertices = mesh.vertices;
            var normals = new Vector3[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                int ring = i / (kSegments + 1), seg = i % (kSegments + 1);
                float u = seg / (float)kSegments, v = ring / (float)kRings;
                float amount = Mathf.Sin(v * Mathf.PI);
                float n = Fbm(u * 6, v * 5, 6, seed) - 0.5f;
                normals[i] = vertices[i].normalized;
                vertices[i] = vertices[i].normalized * (1.0f + n * 0.7f * amount);
            }
            mesh.vertices = vertices;
            mesh.RecalculateNormals();
            // 面ごとの陰を少し残しつつ、丸みのある陰にする(つなぎ目も目立たない)
            var hard = mesh.normals;
            for (int i = 0; i < hard.Length; i++) hard[i] = (hard[i] * 0.5f + normals[i]).normalized;
            mesh.normals = hard;
            return mesh;
        }

        // 打ちっぱなしのコンクリート(むら・細かい穴・雨だれのしみ)
        static Color Concrete(float u, float v, int seed, Color light, Color dark, bool holes = true)
        {
            float n = Fbm(u * 5, v * 5, 5, seed) * 0.6f + Fbm(u * 40, v * 40, 40, seed + 1) * 0.4f;
            Color c = Color.Lerp(dark, light, n);
            float stain = Mathf.Clamp01((Fbm(u * 8, v * 3, 8, seed + 2) - 0.55f) * 3.0f);
            c *= 1.0f - stain * 0.16f;
            if (holes && Hash01(Mathf.FloorToInt(u * 256), Mathf.FloorToInt(v * 256), seed + 3) > 0.992f) c *= 0.78f;
            c.a = 1;
            return c;
        }

        // 船体(船首が +Z。長さ・幅・深さ)。UV の v は、ふち(0・1)から船底(0.5)
        static Mesh BuildHull(float length, float width, float depth)
        {
            const int kStations = 14, kSide = 12;
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var triangles = new List<int>();
            for (int i = 0; i <= kStations; i++)
            {
                float s = i / (float)kStations;
                float bow = Mathf.Clamp01((s - 0.5f) / 0.5f);
                float half = width * 0.5f * Mathf.Max(0.02f, Mathf.Pow(Mathf.Max(0, Mathf.Cos(bow * Mathf.PI * 0.5f)), 0.75f)) * Mathf.Lerp(0.86f, 1.0f, Mathf.Clamp01(s * 4));
                float sheer = depth * (0.55f * bow * bow + 0.06f * (1 - s));
                float keel = depth * (1.0f - 0.35f * bow * bow);
                for (int k = 0; k <= kSide; k++)
                {
                    float a = k / (float)kSide * Mathf.PI;
                    float x = -Mathf.Cos(a);
                    x = Mathf.Sign(x) * Mathf.Pow(Mathf.Abs(x), 0.6f) * half;
                    float y = sheer - Mathf.Pow(Mathf.Max(0, Mathf.Sin(a)), 0.8f) * (keel + sheer);
                    vertices.Add(new Vector3(x, y, (s - 0.5f) * length + bow * bow * sheer * 0.4f));
                    uvs.Add(new Vector2(s, k / (float)kSide));
                }
            }
            int ring = kSide + 1;
            for (int i = 0; i < kStations; i++)
                for (int k = 0; k < kSide; k++)
                {
                    int a = i * ring + k, b = a + ring;
                    triangles.AddRange(new[] { a, b, a + 1, a + 1, b, b + 1 });
                }
            // 船尾の板
            for (int k = 1; k < kSide; k++) triangles.AddRange(new[] { 0, k, k + 1 });
            // 甲板(ふちより少し下)
            int deck = vertices.Count;
            for (int i = 0; i <= kStations; i++)
            {
                Vector3 l = vertices[i * ring], r = vertices[i * ring + kSide];
                Vector3 down = Vector3.down * depth * 0.18f;
                vertices.Add(l + down); uvs.Add(new Vector2(i / (float)kStations, 0.03f));
                vertices.Add(r + down); uvs.Add(new Vector2(i / (float)kStations, 0.03f));
                if (i == kStations) break;
                int s = deck + i * 2;
                triangles.AddRange(new[] { s, s + 2, s + 1, s + 1, s + 2, s + 3 });
            }
            var mesh = new Mesh();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateTangents();
            return mesh;
        }

        static void Bob(GameObject go, float height, float tilt, float frequency, float phase, bool jump)
        {
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.isStatic = false;
            go.AddComponent<BackdropBob>().Set(height, tilt, frequency, phase, jump);
        }

        static void NoShadow(GameObject go) => go.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
    }
}
