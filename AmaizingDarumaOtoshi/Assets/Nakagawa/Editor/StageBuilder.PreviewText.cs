using System.Collections.Generic;
using TMPro;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // ステージの文字(ルーレットの番号・ビンのラベル・貼り紙など)を、ふつうのメッシュにする
    //  ・ステージセレクトのプレビューは、メッシュ(MeshFilter と MeshRenderer)以外の部品をすべて外して作るので、
    //    TextMesh と TextMeshPro の文字は消えてしまう
    //  ・文字の形を写したメッシュを子の「TextLook」に置き、元の文字は描画を切って残す(試合中の見た目はほぼ同じ)
    //  ・TextMesh は、同じ大きさの TextMeshPro(LiberationSans)の形にする
    //  ・もう一度実行すると、元の文字から作り直す
    public static partial class StageBuilder
    {
        const string kTextLookName = "TextLook";

        static TMP_FontAsset TextFont => Load<TMP_FontAsset>("Assets/TextMesh Pro/Resources/Fonts & Materials/LiberationSans SDF.asset");

        static void BuildPreviewTexts(StageEntry entry)
        {
            var legacy = new List<TextMesh>();
            foreach (var t in entry.GetComponentsInChildren<TextMesh>(true)) if (IsShown(t.transform, entry.transform)) legacy.Add(t);
            var pro = new List<TextMeshPro>();
            foreach (var t in entry.GetComponentsInChildren<TextMeshPro>(true)) if (IsShown(t.transform, entry.transform)) pro.Add(t);
            if (legacy.Count + pro.Count == 0) return;

            var store = new MeshAssetStore($"{kMeshDir}/{entry.name}_TextLook.asset");
            // 同じ文字・大きさ・色は、メッシュを使い回す
            var meshes = new Dictionary<string, Mesh>();
            int n = 0;
            foreach (var t in legacy)
            {
                float size = t.fontSize * t.characterSize;
                string key = $"{t.text}|{size}|{t.color}|{t.fontStyle}";
                if (!meshes.TryGetValue(key, out var mesh))
                {
                    mesh = TextMeshOf(t.text, size, t.color, t.fontStyle == FontStyle.Bold);
                    mesh.name = $"Text_{n++}";
                    store.Add(mesh);
                    meshes.Add(key, mesh);
                }
                PlaceText(t.gameObject, mesh, TextFont.material);
            }
            foreach (var t in pro)
            {
                // 表示していないステージの文字は形が作られていないので、複製を表示して形を作る
                var copy = Object.Instantiate(t);
                copy.gameObject.hideFlags = HideFlags.HideAndDontSave;
                copy.transform.localScale = t.transform.lossyScale;
                copy.gameObject.SetActive(true);
                copy.enabled = true;
                copy.ForceMeshUpdate(true, true);
                var mesh = Object.Instantiate(copy.mesh);
                Object.DestroyImmediate(copy.gameObject);
                mesh.name = $"Text_{n++}";
                mesh.hideFlags = HideFlags.None;
                mesh.RecalculateBounds();
                store.Add(mesh);
                PlaceText(t.gameObject, mesh, t.fontSharedMaterial);
                t.enabled = false;
                Record(t);
            }
            store.Save();
        }

        static bool IsShown(Transform t, Transform root)
        {
            for (; t != null && t != root; t = t.parent) if (!t.gameObject.activeSelf) return false;
            return true;
        }

        static void PlaceText(GameObject source, Mesh mesh, Material mat)
        {
            var old = source.transform.Find(kTextLookName);
            if (old != null) Object.DestroyImmediate(old.gameObject);
            var go = new GameObject(kTextLookName);
            go.transform.SetParent(source.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            var original = source.GetComponent<MeshRenderer>();
            original.enabled = false;
            Record(original);
        }

        // 1行の文字のメッシュ(中央ぞろえ)。size は TextMeshPro の文字の大きさ(10 で高さ約 1m)
        static Mesh TextMeshOf(string text, float size, Color color, bool bold)
        {
            var go = new GameObject("TextLookTemp") { hideFlags = HideFlags.HideAndDontSave };
            var t = go.AddComponent<TextMeshPro>();
            t.font = TextFont;
            t.text = text;
            t.fontSize = size;
            t.color = color;
            t.fontStyle = bold ? FontStyles.Bold : FontStyles.Normal;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.ForceMeshUpdate(true, true);
            var mesh = Object.Instantiate(t.mesh);
            mesh.hideFlags = HideFlags.None;
            mesh.RecalculateBounds();
            Object.DestroyImmediate(go);
            return mesh;
        }
    }
}
