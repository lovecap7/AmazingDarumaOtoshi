using System;
using System.Collections.Generic;
using Nakahira;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // まとめたシーン(AllStages)のステージの見た目だけを、作り直した背景(BackdropBuilder.Realized.cs)に差し替える
    //  ・変えるのは、背景・床のマテリアル・壁の見た目(角を丸めた枠)だけ。当たり判定・ギミック・生成エリアには触らない
    //  ・ステージを作り直さないので、シーンで手直しした配置が残る。何度実行しても同じ結果になる
    public static partial class StageBuilder
    {
        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/Stage24 部室")]
        public static void LookStage24() => ApplyLook("Stage24", BackdropBuilder.kClubroomRealId, 0.12f, 5.0f);

        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/Stage23 アリーナ")]
        public static void LookStage23() => ApplyLook("Stage23", BackdropBuilder.kArenaRealId, 0.12f, 5.0f);

        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/DebugStage22 校庭")]
        public static void LookDebugStage22()
        {
            // 壁は赤と白の縁石(2m ごとに塗り分け)
            var entry = ApplyLook("DebugStage22", BackdropBuilder.kSchoolyardRealId, 0.14f, 5.0f, false);
            if (entry != null) DressCurbs(entry.transform.Find("Stage"), "DebugStage22", BackdropBuilder.LoadMaterial(BackdropBuilder.kSchoolyardRealId, "StageWall"), BackdropBuilder.LoadMaterial(BackdropBuilder.kSchoolyardRealId, "StageWallB"));
        }

        [MenuItem("Nakagawa/Stages/見た目を作り直した背景に差し替える/DebugStage21 港")]
        public static void LookDebugStage21() => ApplyLook("DebugStage21", BackdropBuilder.kHarborRealId, 0.16f, 5.0f);

        // 作り込みの枠を入れる入れ物(定義から作るときの Dress(照明塔など)とは分けておく)
        const string kLookRootName = "Look";

        // backdropId の背景を作り直して stageId に置き、床・壁の見た目を合わせる
        // wallRadius: 壁の角の丸み(m) / wallPeriod: 壁の模様が1回繰り返す長さ(m)
        static StageEntry ApplyLook(string stageId, string backdropId, float wallRadius, float wallPeriod, bool dressWalls = true)
        {
            var backdrop = BackdropBuilder.Rebuild(backdropId);
            Scene scene = SceneManager.GetActiveScene();
            StageEntry entry = null;
            foreach (var root in scene.GetRootGameObjects()) if (root.name == stageId) entry = root.GetComponent<StageEntry>();
            if (entry == null || backdrop == null)
            {
                Debug.LogError($"[StageBuilder] {stageId} が開いているシーンにありません(AllStages を開いてください)");
                return null;
            }

            Undo.RecordObject(entry, "ステージの見た目を差し替える");
            entry.SetBackdrop(backdrop);
            EditorUtility.SetDirty(entry);
            BackdropBuilder.ApplyToEntry(entry);

            Transform stage = entry.transform.Find("Stage");
            foreach (Transform t in stage)
            {
                if (!t.name.StartsWith("Floor_") || backdrop.FloorMaterial == null) continue;
                if (t.TryGetComponent<Renderer>(out var r)) r.sharedMaterial = backdrop.FloorMaterial;
            }
            if (dressWalls) DressWalls(stage, stageId, backdrop.WallMaterial, wallRadius, wallPeriod);
            // 台・円盤が専用の作りのステージ(Stage19・20)以外は、ギミックの見た目も整える
            if (stageId != "Stage19" && stageId != "Stage20") DressGimmicks(entry, stageId, new Color(0.8f, 0.84f, 0.9f));
            // ステージごとのギミックの見た目と、プレビュー用の文字(StageBuilder.GimmickLooks.cs)
            DressGimmickLook(entry);
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log($"[StageBuilder] {stageId} の見た目を {backdropId} にしました。シーンを保存してください");
            return entry;
        }

        // 前回の枠を消し、隠した壁の描画を戻す(AxisWalls は描画していない壁を除くため)。新しい入れ物を返す
        static Transform ResetLook(Transform stage)
        {
            var old = stage.Find(kLookRootName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            foreach (var w in stage.GetComponentsInChildren<ReflectWall>(true))
            {
                if (w.name == "Wall" && w.TryGetComponent<Renderer>(out var r)) r.enabled = true;
            }
            var look = new GameObject(kLookRootName).transform;
            look.SetParent(stage, false);
            return look;
        }

        // 見える壁(Wall)の箱を隠し、角を丸めた枠を重ねる(当たり判定は元の箱のまま)
        static void DressWalls(Transform stage, string stageId, Material material, float radius, float period)
        {
            var look = ResetLook(stage);
            var store = new MeshAssetStore($"{kMeshDir}/{stageId}_Look.asset");
            int index = 0;
            foreach (var w in AxisWalls(stage))
            {
                if (w.name != "Wall") continue;
                Bounds b = BoxBounds(w);
                var renderer = w.GetComponent<Renderer>();
                renderer.sharedMaterial = material;
                renderer.enabled = false;
                // 角で重なる壁どうしの上面がちらつかないよう、長い向きが Z の壁(東西)を少し低くする
                float drop = b.size.z > b.size.x ? 0.012f : 0.0f;
                var size = new Vector3(b.size.x, b.size.y - drop, b.size.z);
                var mesh = BackdropBuilder.NewRoundedBox(size, radius, 3, period);
                mesh.name = $"Rim_{index}";
                store.Add(mesh);
                MeshObject(look, $"Rim_{index}", mesh, new Vector3(b.center.x, b.min.y + size.y * 0.5f, b.center.z), Quaternion.identity, material);
                index++;
            }
            store.Save();
        }

        // 見える壁を、2m ごとに a・b の色を交互に並べた縁石にする
        static void DressCurbs(Transform stage, string stageId, Material a, Material b)
        {
            const float kLength = 2.0f;
            var look = ResetLook(stage);
            var store = new MeshAssetStore($"{kMeshDir}/{stageId}_Look.asset");
            int index = 0;
            foreach (var w in AxisWalls(stage))
            {
                if (w.name != "Wall") continue;
                Bounds box = BoxBounds(w);
                var renderer = w.GetComponent<Renderer>();
                renderer.sharedMaterial = a;
                renderer.enabled = false;
                bool alongZ = box.size.z > box.size.x;
                float length = alongZ ? box.size.z : box.size.x;
                int count = Mathf.Max(1, Mathf.RoundToInt(length / kLength));
                float piece = length / count;
                float height = box.size.y - (alongZ ? 0.012f : 0.0f);
                var mesh = BackdropBuilder.NewRoundedBox(alongZ ? new Vector3(box.size.x, height, piece) : new Vector3(piece, height, box.size.z), 0.1f, 3, 2.0f);
                for (int color = 0; color < 2; color++)
                {
                    var combine = new List<CombineInstance>();
                    for (int i = color; i < count; i += 2)
                    {
                        float at = -length * 0.5f + piece * (i + 0.5f);
                        combine.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.Translate(alongZ ? new Vector3(0, 0, at) : new Vector3(at, 0, 0)) });
                    }
                    if (combine.Count == 0) continue;
                    var merged = new Mesh { name = $"Curb_{index}_{color}" };
                    merged.CombineMeshes(combine.ToArray(), true, true);
                    store.Add(merged);
                    MeshObject(look, merged.name, merged, new Vector3(box.center.x, box.min.y + height * 0.5f, box.center.z), Quaternion.identity, color == 0 ? a : b);
                }
                Object.DestroyImmediate(mesh);
                index++;
            }
            store.Save();
        }
    }
}
