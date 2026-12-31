using System;
using System.IO;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // 雀卓(Stage22)の地のラシャ
    //  ・卓全体(28m 四方)を1枚の絵にして、模様の繰り返しが見えないようにする
    //  ・短い毛を1本ずつ描き、毛の高さから色と凹凸(法線)の両方を作る。毛並みの向きは場所でゆるく変わる
    //  ・SurfaceDetail シェーダーのワールド座標で貼るので、4枚に分かれた床と、開くふたの板で模様がつながる
    public static partial class BackdropBuilder
    {
        const string kMahjongFeltId = "Mahjong";
        const int kFeltSize = 2048;
        const float kFeltWorld = 28.0f;     // 絵1枚の大きさ(m)。床の一辺と同じ

        static readonly Detailing kMahjongFeltDetail = new Detailing
        {
            Tex = "Felt", Normal = "FeltNormal", Scale = kFeltWorld, Gain = 1.0f, Bump = 1.0f, Smoothness = 0.04f, Sheen = new Color(0.05f, 0.085f, 0.065f), World = true,
        };

        // 雀卓の地のマテリアルに、ラシャの模様と凹凸を付ける。rebuild でなければ、ある絵をそのまま使う
        internal static void ApplyMahjongFelt(Material mat, bool rebuild)
        {
            if (mat == null) return;
            if (rebuild || !File.Exists($"{kTextureDir}/{kMahjongFeltId}_Felt.png")) MakeMahjongFelt();
            mat.SetColor("_BaseColor", new Color(0.2f, 0.36f, 0.27f));
            ApplyDetailing(mat, kMahjongFeltId, kMahjongFeltDetail);
            AssetDatabase.SaveAssetIfDirty(mat);
        }

        static void MakeMahjongFelt()
        {
            const int n = kFeltSize;
            int Wrap(int i) => i & (n - 1);
            // 毛の高さ(0 が平均)。絵の端はつながるように巻き込む
            var height = new float[n * n];
            var rng = new System.Random(2222);
            for (int i = 0; i < 260000; i++)
            {
                float x = (float)rng.NextDouble() * n, y = (float)rng.NextDouble() * n;
                // 毛並み: 場所でゆるく変わる向きに、大きなばらつきを足す
                float angle = Fbm(x / n * 5, y / n * 5, 5, 951) * 9.0f + ((float)rng.NextDouble() - 0.5f) * 2.6f;
                float curl = ((float)rng.NextDouble() - 0.5f) * 0.16f;
                int length = 12 + rng.Next(22);
                float lift = ((float)rng.NextDouble() - 0.42f) * 0.9f;
                for (int k = 0; k < length; k++)
                {
                    float w = lift * Mathf.Sin((k + 0.5f) / length * Mathf.PI);
                    int ix = Mathf.FloorToInt(x), iy = Mathf.FloorToInt(y);
                    float fx = x - ix, fy = y - iy;
                    height[Wrap(iy) * n + Wrap(ix)] += w * (1 - fx) * (1 - fy);
                    height[Wrap(iy) * n + Wrap(ix + 1)] += w * fx * (1 - fy);
                    height[Wrap(iy + 1) * n + Wrap(ix)] += w * (1 - fx) * fy;
                    height[Wrap(iy + 1) * n + Wrap(ix + 1)] += w * fx * fy;
                    x += Mathf.Cos(angle);
                    y += Mathf.Sin(angle);
                    angle += curl;
                }
            }
            float H(int x, int y) => height[Wrap(y) * n + Wrap(x)];

            SaveFeltTexture("Felt", false, (x, y) =>
            {
                float u = (x + 0.5f) / n, v = (y + 0.5f) / n;
                float k = 0.86f + Mathf.Clamp(H(x, y), -2.0f, 2.0f) * 0.21f;
                // 手や牌でなでた所の毛の寝かた(大きなむら)
                k *= 1.0f + (Fbm(u * 4, v * 4, 4, 961) - 0.5f) * 0.1f + (Fbm(u * 18, v * 18, 18, 962) - 0.5f) * 0.05f;
                // 絵の角がステージの中心(ワールド座標の原点)になる。枠のそば(13m)は、毛が立って光が届きにくい
                float wx = Mathf.Abs(u < 0.5f ? u : u - 1) * kFeltWorld, wz = Mathf.Abs(v < 0.5f ? v : v - 1) * kFeltWorld;
                float edge = Mathf.Clamp01((13.0f - Mathf.Max(wx, wz)) / 1.1f);
                k *= Mathf.Lerp(0.66f, 1.0f, Mathf.Sqrt(edge));
                // 明るい毛はわずかに黄みに、暗い所は青みにする
                float warm = Mathf.Clamp(H(x, y), -1, 1) * 0.02f;
                return new Color(k + warm, k, k - warm);
            });
            SaveFeltTexture("FeltNormal", true, (x, y) =>
            {
                const float kStrength = 0.26f;
                var normal = new Vector3((H(x - 1, y) - H(x + 1, y)) * kStrength, (H(x, y - 1) - H(x, y + 1)) * kStrength, 1).normalized;
                return new Color(normal.x * 0.5f + 0.5f, normal.y * 0.5f + 0.5f, normal.z * 0.5f + 0.5f);
            });
        }

        static void SaveFeltTexture(string name, bool normal, Func<int, int, Color> pixel)
        {
            var tex = new Texture2D(kFeltSize, kFeltSize, TextureFormat.RGB24, false);
            var px = new Color[kFeltSize * kFeltSize];
            for (int y = 0; y < kFeltSize; y++)
                for (int x = 0; x < kFeltSize; x++)
                    px[y * kFeltSize + x] = pixel(x, y);
            tex.SetPixels(px);
            EnsureFolder(kTextureDir);
            string path = $"{kTextureDir}/{kMahjongFeltId}_{name}.png";
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.textureType = normal ? TextureImporterType.NormalMap : TextureImporterType.Default;
            importer.sRGBTexture = !normal;
            importer.wrapMode = TextureWrapMode.Repeat;
            importer.mipmapEnabled = true;
            importer.anisoLevel = 8;
            importer.maxTextureSize = kFeltSize;
            importer.SaveAndReimport();
        }
    }
}
