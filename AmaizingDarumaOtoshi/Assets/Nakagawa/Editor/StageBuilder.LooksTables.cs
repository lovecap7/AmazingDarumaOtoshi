using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // Stage18(もんじゃ)・Stage19(ビリヤード)・Stage20(ルーレット)の見た目を、作り直した背景(BackdropBuilder.Shops.cs)に差し替える
    //  ・Stage19・20 は台がステージ側にあるので、台のマテリアルに木目・ラシャの質感を付け、角ばった箱と円柱を角の丸いメッシュに替える
    //  ・当たり判定・ギミックには触らない(箱・円柱の Collider は元の大きさのまま)。何度実行しても同じ結果になる
    public static partial class StageBuilder
    {
        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/Stage18 もんじゃ")]
        public static void LookStage18() => ApplyLook("Stage18", BackdropBuilder.kMonjaRealId, 0, 0, false);

        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/Stage19 ビリヤード")]
        public static void LookStage19()
        {
            var entry = ApplyLook("Stage19", BackdropBuilder.kBilliardRealId, 0, 0, false);
            if (entry == null) return;
            Transform root = entry.transform;
            root.Find("BilliardHall").gameObject.SetActive(false);
            var wood = BackdropBuilder.kWoodDetail;
            var felt = BackdropBuilder.kFeltDetail;
            DetailMaterials(root, BackdropBuilder.kBilliardRealId, new Dictionary<string, BackdropBuilder.Detailing>
            {
                { "Billiard_Wood", wood }, { "Billiard_WoodLight", wood }, { "Billiard_WoodDark", wood }, { "Billiard_Felt", felt },
            });
            RoundMeshes("Stage19", f => f.transform.IsChildOf(root.Find("Stage")) && (f.name == "Cushion" || f.name == "PocketBack" || f.transform.IsChildOf(root.Find("Stage/TableDecor"))), root);
        }

        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/Stage20 ルーレット")]
        public static void LookStage20()
        {
            var entry = ApplyLook("Stage20", BackdropBuilder.kCasinoRealId, 0, 0, false);
            if (entry == null) return;
            Transform root = entry.transform, hall = root.Find("CasinoHall");
            foreach (Transform t in hall)
            {
                if (t.name == "Carpet" || t.name == "BackWall" || t.name == "Dice" || t.name.StartsWith("Slot_")) t.gameObject.SetActive(false);
            }
            var wood = BackdropBuilder.kWoodDetail;
            var felt = BackdropBuilder.kFeltDetail;
            DetailMaterials(root, BackdropBuilder.kCasinoRealId, new Dictionary<string, BackdropBuilder.Detailing>
            {
                { "Roulette_Wood", wood }, { "Roulette_WoodDark", wood }, { "Roulette_WoodLight", wood }, { "Roulette_PocketWood", wood }, { "Roulette_Track", wood },
                { "Roulette_TableFelt", felt }, { "Roulette_TableFeltDark", felt },
            });
            // 金は、空の映り込みだけだとくすんで見えるので、金属の割合を下げて色を出す
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
                if (r.sharedMaterial != null && r.sharedMaterial.name.StartsWith("Roulette_Gold"))
                {
                    r.sharedMaterial.SetFloat("_Metallic", 0.3f);
                    r.sharedMaterial.SetFloat("_Smoothness", 0.7f);
                    EditorUtility.SetDirty(r.sharedMaterial);
                }
            RoundMeshes("Stage20", f => f.transform.IsChildOf(hall) && !f.transform.IsChildOf(hall.Find("BetLayout")) && !f.name.StartsWith("TableTop"), root);
        }

        // 雀卓の地のラシャの絵を作り直して、マテリアルに貼る(シーンは変えない)
        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/Stage22 雀卓の地")]
        public static void LookStage22() => BackdropBuilder.ApplyMahjongFelt(Load<Material>($"{kMaterialDir}/MahjongFelt.mat"), true);

        // root の下で使っているマテリアル(名前で選ぶ)を、模様と凹凸の付くシェーダーに替える。色はそのまま
        static void DetailMaterials(Transform root, string backdropId, Dictionary<string, BackdropBuilder.Detailing> settings)
        {
            var done = new HashSet<Material>();
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                foreach (var mat in r.sharedMaterials)
                {
                    if (mat == null || !done.Add(mat)) continue;
                    if (settings.TryGetValue(mat.name, out var s)) BackdropBuilder.ApplyDetailing(mat, backdropId, s);
                }
            }
            AssetDatabase.SaveAssets();
        }

        // ギミックの見た目: 円盤のふちをなめらかにし、せり上がる壁を縞鋼板にする(動き・当たり判定には触らない)
        static void DressGimmicks(StageEntry entry, string stageId, Color plateTint)
        {
            Transform gimmicks = entry.transform.Find("Gimmicks");
            if (gimmicks == null) return;
            RoundMeshes(stageId, f => f.transform.IsChildOf(gimmicks) && (IsPrimitive(f.sharedMesh, "Cylinder") || IsPrimitive(f.sharedMesh, "pCylinder1") || f.sharedMesh.name.StartsWith("RoundCylinder")), entry.transform, "Gimmicks");
            Material plate = null;
            foreach (var wall in gimmicks.GetComponentsInChildren<RisingWallGimmick>(true))
            {
                var panel = wall.transform.Find("Panel");
                if (panel == null || !panel.TryGetComponent<Renderer>(out var r)) continue;
                if (plate == null) plate = RisingPlateMaterial(stageId, plateTint);
                r.sharedMaterial = plate;
                EditorUtility.SetDirty(r);
                PrefabUtility.RecordPrefabInstancePropertyModifications(r);
            }
        }

        // 縞鋼板(ひし形のすべり止め)と、ふちの黄色と黒の注意の帯。透過するときも同じ模様になるよう、URP の Lit で作る
        static Material RisingPlateMaterial(string stageId, Color tint)
        {
            var tex = BackdropBuilder.StageTexture("RisingPlate", 1024, (u, v) =>
            {
                float edge = Mathf.Min(Mathf.Min(u, 1 - u), Mathf.Min(v, 1 - v));
                float n = 0.96f + BackdropBuilder.NoiseFbm(u * 12, v * 12, 12, 1201) * 0.08f;
                if (edge < 0.035f) return (BackdropBuilder.Fract((u + v) * 14) < 0.5f ? new Color(0.86f, 0.68f, 0.2f) : new Color(0.16f, 0.16f, 0.17f)) * n;
                if (edge < 0.041f) return new Color(0.3f, 0.3f, 0.32f);
                float x = BackdropBuilder.Fract(u * 16) - 0.5f, y = BackdropBuilder.Fract(v * 16) - 0.5f;
                bool turn = (Mathf.FloorToInt(u * 16) + Mathf.FloorToInt(v * 16)) % 2 == 0;
                float a = (turn ? x + y : x - y) * 0.7071f, b = (turn ? x - y : x + y) * 0.7071f;
                float bar = Mathf.Abs(a) / 0.34f + Mathf.Abs(b) / 0.1f;
                float k = bar < 0.75f ? 0.8f : bar < 1.0f ? 0.58f : 0.68f;
                return new Color(k, k, k) * n;
            }, false);
            return BackdropBuilder.StageMaterial($"RisingPlate_{stageId}", tint, 0.45f, 0.2f, tex, Vector2.one);
        }

        // Unity に組み込みの形か(同じ形でも、読み込み方で別のメッシュになることがあるので、名前で見分ける)
        static bool IsPrimitive(Mesh mesh, string name) => mesh != null && mesh.name == name && AssetDatabase.GetAssetPath(mesh).StartsWith("Library/unity");

        // Unity の箱・円柱の見た目を、同じ大きさで角の丸いメッシュに替える(拡大率は変えない)
        static void RoundMeshes(string stageId, Func<MeshFilter, bool> filter, Transform root, string assetSuffix = "Look")
        {
            // 前に替えたメッシュは作り直しで消えるので、先に元の形へ戻しておく
            var cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
            var cylinder = Resources.GetBuiltinResource<Mesh>("New-Cylinder.fbx");
            var targets = new List<MeshFilter>();
            foreach (var f in root.GetComponentsInChildren<MeshFilter>(true))
            {
                if (f.sharedMesh == null || !filter(f)) continue;
                if (f.sharedMesh.name.StartsWith("RoundBox")) f.sharedMesh = cube;
                else if (f.sharedMesh.name.StartsWith("RoundCylinder") || IsPrimitive(f.sharedMesh, "pCylinder1")) f.sharedMesh = cylinder;
                if (IsPrimitive(f.sharedMesh, "Cube") || IsPrimitive(f.sharedMesh, "Cylinder")) targets.Add(f);
            }

            var store = new MeshAssetStore($"{kMeshDir}/{stageId}_{assetSuffix}.asset");
            var made = new Dictionary<string, Mesh>();
            foreach (var f in targets)
            {
                Vector3 s = f.transform.lossyScale;
                bool box = IsPrimitive(f.sharedMesh, "Cube");
                Vector3 size = box ? s : new Vector3(s.x, s.y * 2, s.z);
                float min = Mathf.Min(size.x, Mathf.Min(size.y, size.z));
                if (min < 0.05f) continue;
                string key = $"{(box ? "RoundBox" : "RoundCylinder")}_{size.x:F2}x{size.y:F2}x{size.z:F2}";
                if (!made.TryGetValue(key, out var mesh))
                {
                    mesh = box ? BackdropBuilder.NewRoundedBox(size, Mathf.Min(min * 0.28f, 0.35f), 4, 4) : BackdropBuilder.NewRoundedCylinder(size.x * 0.5f, size.y, Mathf.Min(min * 0.12f, 0.12f), 48);
                    // 拡大率の掛かった物に付けるので、その分を割っておく(法線は掛けておくと、描くときに元に戻る)
                    var vertices = mesh.vertices;
                    var normals = mesh.normals;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        vertices[i] = new Vector3(vertices[i].x / s.x, vertices[i].y / s.y, vertices[i].z / s.z);
                        normals[i] = Vector3.Scale(normals[i], s).normalized;
                    }
                    mesh.vertices = vertices;
                    mesh.normals = normals;
                    mesh.RecalculateBounds();
                    mesh.name = key;
                    store.Add(mesh);
                    made[key] = mesh;
                }
                f.sharedMesh = mesh;
                EditorUtility.SetDirty(f);
                PrefabUtility.RecordPrefabInstancePropertyModifications(f);
            }
            store.Save();
            EditorSceneManager.MarkSceneDirty(root.gameObject.scene);
        }
    }
}
