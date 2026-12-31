using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace Nakagawa.EditorTools
{
    // ステージの見た目を、試合のカメラと同じ位置・画角で撮る(作り込みの前後を見比べる用)
    // 開いている AllStages の表示・ライト・設定は、撮り終わったら元に戻す(シーンもアセットも変えない)
    public static class StageLookTools
    {
        const string kShotDir = "Temp/StageLook";

        [MenuItem("Nakagawa/Stages/選んだステージを試合のカメラで撮る")]
        static void ShootSelected()
        {
            var ids = new List<string>();
            foreach (var go in Selection.gameObjects)
            {
                var entry = go.GetComponentInParent<StageEntry>(true);
                if (entry != null && !ids.Contains(entry.name)) ids.Add(entry.name);
            }
            foreach (var id in ids) Shoot(id, $"{kShotDir}/{id}.png");
            Debug.Log($"[StageLookTools] {ids.Count} ステージを撮りました({kShotDir})");
        }

        // id のステージだけを表示して path に PNG で保存する
        public static bool Shoot(string id, string path, int width = 1600, int height = 900)
        {
            Scene scene = SceneManager.GetActiveScene();
            var entries = new List<StageEntry>();
            Camera source = null;
            StageSwitcher switcher = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.TryGetComponent<StageEntry>(out var e)) entries.Add(e);
                if (source == null) source = root.GetComponentInChildren<Camera>(true);
                if (switcher == null) switcher = root.GetComponentInChildren<StageSwitcher>(true);
            }
            StageEntry target = entries.Find(e => e.name == id);
            if (target == null || source == null || switcher == null)
            {
                Debug.LogError($"[StageLookTools] {id} を撮れません(AllStages を開いてください)");
                return false;
            }

            var active = new List<bool>();
            foreach (var e in entries) active.Add(e.gameObject.activeSelf);
            var pipeline = GraphicsSettings.currentRenderPipeline as UniversalRenderPipelineAsset;
            var drawer = pipeline != null ? pipeline.gpuResidentDrawerMode : GPUResidentDrawerMode.Disabled;
            var hidden = new List<Renderer>();
            GameObject camGo = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            var prevActive = RenderTexture.active;
            try
            {
                // GPU Resident Drawer は、同じフレームで表示を切り替えると前のステージが残るので、撮る間だけ止める
                if (pipeline != null) pipeline.gpuResidentDrawerMode = GPUResidentDrawerMode.Disabled;
                foreach (var e in entries) e.gameObject.SetActive(e == target);
                // 生成エリアの目印は、試合の見た目ではないので隠す
                foreach (var area in target.GetComponentsInChildren<TumikiSpawnArea>(true))
                    foreach (var r in area.GetComponentsInChildren<Renderer>(true))
                    {
                        if (r.forceRenderingOff) continue;
                        r.forceRenderingOff = true;
                        hidden.Add(r);
                    }

                camGo = Object.Instantiate(source.gameObject);
                camGo.hideFlags = HideFlags.HideAndDontSave;
                foreach (var b in camGo.GetComponentsInChildren<MonoBehaviour>(true))
                    if (!(b is UniversalAdditionalCameraData)) b.enabled = false;
                var cam = camGo.GetComponentInChildren<Camera>(true);
                switcher.GetCameraPose(target, out var pos, out var rot, out var fov);
                cam.transform.SetPositionAndRotation(pos, rot);
                cam.fieldOfView = fov;
                rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
                cam.targetTexture = rt;
                cam.Render();
                cam.Render();
                RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                cam.targetTexture = null;
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllBytes(path, tex.EncodeToPNG());
                return true;
            }
            finally
            {
                RenderTexture.active = prevActive;
                foreach (var r in hidden) if (r != null) r.forceRenderingOff = false;
                for (int i = 0; i < entries.Count; i++) entries[i].gameObject.SetActive(active[i]);
                if (pipeline != null) pipeline.gpuResidentDrawerMode = drawer;
                if (camGo != null) Object.DestroyImmediate(camGo);
                if (rt != null) Object.DestroyImmediate(rt);
                if (tex != null) Object.DestroyImmediate(tex);
            }
        }
    }
}
