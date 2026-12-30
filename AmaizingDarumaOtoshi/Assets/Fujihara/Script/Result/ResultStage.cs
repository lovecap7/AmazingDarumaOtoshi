using System;
using System.Collections.Generic;
using Nakagawa;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

// 試合で使ったステージを、リザルト画面の背景として持っていく係。
//  ・試合が終わったとき（ResultData.Capture）に、いま出ているステージの見た目だけを写しておく
//    （スクリプト・当たり判定・音は外すので、リザルト画面でギミックが動いたり音が鳴ったりしない）
//  ・リザルト画面が Show() で受け取って出す。使われなかった写しは、次の試合の終わりに捨てる
// ステージの部品はまとめて描く仕組み（静的バッチ）に入っていて動かせないので、位置は試合のときのまま使う
public static class ResultStage
{
    static GameObject s_holder;   // しまっておく入れ物（非表示。シーンをまたいで残す）

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_holder = null;

    public static bool Has => s_holder != null && s_holder.transform.childCount > 0;

    // いま出ているステージを写す
    public static void Capture()
    {
        Discard();
        var stage = CurrentStage();
        if (stage == null) return;

        // 非表示の入れ物の中に複製するので、ギミックの Awake などは一度も動かない
        s_holder = new GameObject("ResultStageHolder");
        s_holder.SetActive(false);
        Object.DontDestroyOnLoad(s_holder);
        var copy = Object.Instantiate(stage.gameObject, s_holder.transform, true);
        copy.name = "ResultStage";

        CopyPropertyBlocks(stage.gameObject, copy);
        Strip(copy);
        // 古い 3D 文字（TextMesh。ルーレットの数字など）は手前の物を突き抜けて見えるので、表彰台に重ならないように隠す
        foreach (var text in copy.GetComponentsInChildren<TextMesh>(true))
        {
            var r = text.GetComponent<Renderer>();
            if (r != null) r.enabled = false;
        }
    }

    // しまっておいたステージを、いまのシーンに出す。無ければ null
    public static GameObject Show()
    {
        if (!Has) return null;
        var stage = s_holder.transform.GetChild(0).gameObject;
        stage.transform.SetParent(null, true);
        SceneManager.MoveGameObjectToScene(stage, SceneManager.GetActiveScene());
        stage.SetActive(true);
        Discard();
        return stage;
    }

    public static void Discard()
    {
        if (s_holder != null) Object.Destroy(s_holder);
        s_holder = null;
    }

    static StageEntry CurrentStage()
    {
        var switcher = Object.FindAnyObjectByType<StageSwitcher>();
        if (switcher != null && switcher.Current != null) return switcher.Current;
        return Object.FindAnyObjectByType<StageEntry>();   // ステージが1つだけのシーン
    }

    // 色などの個別の設定（MaterialPropertyBlock）は複製されないので、写す
    static void CopyPropertyBlocks(GameObject from, GameObject to)
    {
        var a = from.GetComponentsInChildren<Renderer>(true);
        var b = to.GetComponentsInChildren<Renderer>(true);
        if (a.Length != b.Length) return;
        var block = new MaterialPropertyBlock();
        for (int i = 0; i < a.Length; i++)
        {
            if (!a[i].HasPropertyBlock()) continue;
            a[i].GetPropertyBlock(block);
            if (!block.isEmpty) b[i].SetPropertyBlock(block);
            for (int m = 0; m < a[i].sharedMaterials.Length; m++)
            {
                a[i].GetPropertyBlock(block, m);
                if (!block.isEmpty) b[i].SetPropertyBlock(block, m);
            }
        }
    }

    // 見た目に要るものだけ残す
    static bool IsVisual(Component c) =>
        c is Transform || c is MeshFilter || c is Renderer || c is ParticleSystem || c is Light
        || c is TMP_Text || c is TextMesh || c is LODGroup || c is CanvasRenderer
        || c is UnityEngine.Rendering.Universal.UniversalAdditionalLightData;

    static void Strip(GameObject root)
    {
        var rest = new List<Component>();
        foreach (var c in root.GetComponentsInChildren<Component>(true)) if (c != null && !IsVisual(c)) rest.Add(c);

        // 「この部品が要る」（RequireComponent）と言っている側から順に外す
        for (int pass = 0; pass < 8 && rest.Count > 0; pass++)
        {
            for (int i = rest.Count - 1; i >= 0; i--)
            {
                if (rest[i] != null && IsRequired(rest[i])) continue;
                if (rest[i] != null) Object.DestroyImmediate(rest[i]);
                rest.RemoveAt(i);
            }
        }
        // 外せなかったものは、動かないように止めておく
        foreach (var c in rest) if (c is Behaviour b) b.enabled = false;
    }

    static bool IsRequired(Component target)
    {
        Type type = target.GetType();
        foreach (var other in target.GetComponents<Component>())
        {
            if (other == null || other == target) continue;
            foreach (RequireComponent r in other.GetType().GetCustomAttributes(typeof(RequireComponent), true))
            {
                if (Needs(r.m_Type0, type) || Needs(r.m_Type1, type) || Needs(r.m_Type2, type)) return true;
            }
        }
        return false;
    }

    static bool Needs(Type required, Type type) => required != null && required.IsAssignableFrom(type);
}
