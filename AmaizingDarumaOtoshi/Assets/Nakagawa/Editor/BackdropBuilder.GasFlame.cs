using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Nakagawa.EditorTools
{
    // お好み焼き屋(MonjaReal。Stage18)の、鉄板の溝の下に見えるガスの火
    //  ・火1つを四角1枚で置き、形・色・ゆらぎは Nakagawa/GasFlame シェーダーが描く
    //  ・背景を丸ごと作り直すと全部のメッシュの fileID が変わるので、火だけを直すときは下のメニューを使う
    //    (メッシュとマテリアルの中身だけを書き換える。プレハブ・シーンは変わらない)
    public static partial class BackdropBuilder
    {
        // ガスの管の位置(X)
        static readonly float[] s_burnerX = { -12.9f, 13.1f };
        const int kFlamesPerBurner = 44;

        [MenuItem("Nakagawa/Backdrops/お好み焼き屋のガスの火だけ作り直す")]
        public static void RebuildGasFlames()
        {
            const string kId = "MonjaReal";
            RefillGasFlames($"{kDetailMeshDir}/{kId}.asset", "BurnerFlame", false);
            RefillGasFlames($"{kDetailMeshDir}/{kId}.asset", "BurnerFlameTip", true);
            AssetDatabase.SaveAssetIfDirty(GasFlameMat(kId, false));
            AssetDatabase.SaveAssetIfDirty(GasFlameMat(kId, true));
        }

        // 保存済みのメッシュの中身だけを作り直す
        // (EditorUtility.CopySerialized で写すと、GPU 側のデータが古いままで何も描かれなくなるので、直接書き込む)
        static void RefillGasFlames(string path, string name, bool tip)
        {
            foreach (var sub in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
            {
                if (!(sub is Mesh saved) || saved.name != name) continue;
                FillGasFlames(saved, tip);
                EditorUtility.SetDirty(saved);
                AssetDatabase.SaveAssetIfDirty(saved);
                return;
            }
            Debug.LogError($"{path} に {name} がない");
        }

        static Mesh BuildGasFlames(bool tip)
        {
            var mesh = new Mesh();
            FillGasFlames(mesh, tip);
            return mesh;
        }

        // tip: 青い火の先に、ところどころ混ざる橙色の火
        static void FillGasFlames(Mesh mesh, bool tip)
        {
            var vertices = new List<Vector3>();
            var uvs = new List<Vector2>();
            var flames = new List<Vector3>();
            var triangles = new List<int>();
            foreach (float x in s_burnerX)
            {
                int seed = Mathf.RoundToInt(x * 10);
                for (int i = 0; i < kFlamesPerBurner; i++)
                {
                    if (tip && Hash01(i, seed, 1043) > 0.45f) continue;
                    var p = new Vector3(x + (i % 2 - 0.5f) * 0.5f, -4.95f, -8.6f + i * 0.4f);
                    float h = 0.95f + Hash01(i, seed, 1040) * 0.45f;
                    float w = 0.27f + Hash01(i, seed, 1041) * 0.06f;
                    if (tip)
                    {
                        p.y += h * 0.45f;
                        h *= 0.85f;
                        w *= 0.6f;
                    }
                    var flame = new Vector3(w, h, Hash01(i, seed, 1042));
                    int start = vertices.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        var uv = new Vector2(k == 0 || k == 3 ? -1 : 1, k < 2 ? 0 : 1);
                        vertices.Add(p + new Vector3(uv.x * w, uv.y * h, 0));
                        uvs.Add(uv);
                        flames.Add(flame);
                    }
                    triangles.AddRange(new[] { start, start + 2, start + 1, start, start + 3, start + 2 });
                }
            }
            mesh.Clear();
            mesh.SetVertices(vertices);
            mesh.SetUVs(0, uvs);
            mesh.SetUVs(1, flames);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateBounds();
            mesh.UploadMeshData(false);
        }

        static Material GasFlameMat(string backdropId, bool tip)
        {
            var color = tip ? new Color(0.95f, 0.45f, 0.18f, 0.6f) : new Color(0.16f, 0.32f, 0.78f, 0.85f);
            var mat = GetMaterial(backdropId, tip ? "FlameTip" : "FlameBlue", Shader.Find("Nakagawa/GasFlame"), color, 0, 0);
            mat.renderQueue = -1;
            mat.SetColor("_CoreColor", tip ? new Color(1.0f, 0.75f, 0.35f) : new Color(0.6f, 0.82f, 0.95f));
            mat.SetFloat("_Core", tip ? 0.35f : 1.0f);
            mat.SetFloat("_Flicker", tip ? 0.7f : 0.35f);
            mat.SetFloat("_Speed", tip ? 0.8f : 1.0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }
    }
}
