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

        MeasureFloor(stage.transform);   // 当たり判定があるうちに、床の高さを調べておく

        // 非表示の入れ物の中に複製するので、ギミックの Awake などは一度も動かない
        s_holder = new GameObject("ResultStageHolder");
        s_holder.SetActive(false);
        Object.DontDestroyOnLoad(s_holder);
        var copy = Object.Instantiate(stage.gameObject, s_holder.transform, true);
        copy.name = "ResultStage";

        CopyPropertyBlocks(stage.gameObject, copy);
        // 積み木の生成エリアの床の目印（開発用の緑の印）は、表彰の床に残さない
        foreach (var area in copy.GetComponentsInChildren<TumikiSpawnArea>(true))
            foreach (var r in area.GetComponentsInChildren<Renderer>(true)) r.enabled = false;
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

    // ---- 表彰する場所さがし ----
    const float FloorStep = 0.5f;                 // 床を調べる間隔
    const int FloorHalfX = 28, FloorHalfZ = 24;   // 調べる範囲（真ん中から何マスか）
    const float NoFloor = float.NegativeInfinity;
    static readonly float[,] s_floor = new float[FloorHalfX * 2 + 1, FloorHalfZ * 2 + 1];   // 真上から見て一番上にある物の高さ
    static readonly RaycastHit[] s_hits = new RaycastHit[32];

    // ステージを真上から調べて、床の高さを覚える（穴は NoFloor。キャラと積み木は無視する）
    static void MeasureFloor(Transform stage)
    {
        Physics.SyncTransforms();
        for (int x = 0; x <= FloorHalfX * 2; x++)
            for (int z = 0; z <= FloorHalfZ * 2; z++)
            {
                var from = new Vector3((x - FloorHalfX) * FloorStep, 20f, (z - FloorHalfZ) * FloorStep);
                int n = Physics.RaycastNonAlloc(from, Vector3.down, s_hits, 40f, ~0, QueryTriggerInteraction.Ignore);
                float top = NoFloor;
                for (int i = 0; i < n; i++)
                {
                    var c = s_hits[i].collider;
                    if (s_hits[i].point.y <= top || !c.transform.IsChildOf(stage)) continue;
                    if (c.GetComponentInParent<Nakahira.TumikiBlock>() != null) continue;
                    top = s_hits[i].point.y;
                }
                s_floor[x, z] = top;
            }
    }

    // 横に並んで立てる平らな床をさがす。minX〜maxX は、返す場所から見て左右どこまで使うか。
    // なるべくステージの真ん中で、手前に物が無い所を選ぶ。見つからなければ false
    public static bool FindRow(float minX, float maxX, float halfDepth, out Vector3 at)
    {
        at = Vector3.zero;
        float best = float.MaxValue;
        for (int cx = 0; cx <= FloorHalfX * 2; cx++)
            for (int cz = 0; cz <= FloorHalfZ * 2; cz++)
            {
                float y = s_floor[cx, cz];
                if (y == NoFloor) continue;
                float px = (cx - FloorHalfX) * FloorStep, pz = (cz - FloorHalfZ) * FloorStep;
                float cost = Mathf.Abs(px + (minX + maxX) * 0.5f) + Mathf.Abs(pz + 1f);   // 列の真ん中が、ステージの真ん中の少し手前
                if (cost >= best) continue;

                int x0 = cx + Mathf.FloorToInt(minX / FloorStep), x1 = cx + Mathf.CeilToInt(maxX / FloorStep);
                int d = Mathf.CeilToInt(halfDepth / FloorStep);
                if (!IsFlat(x0, x1, cz - d, cz + d, y)) continue;
                // 手前（カメラとの間）に背の高い物があると隠れるので避ける
                int front = Mathf.RoundToInt(6f / FloorStep);
                for (int x = Mathf.Max(x0, 0); x <= Mathf.Min(x1, FloorHalfX * 2); x++)
                    for (int z = Mathf.Max(cz - d - front, 0); z < cz - d; z++)
                        if (s_floor[x, z] > y + 0.3f && s_floor[x, z] < y + 4.5f) cost += 0.5f;   // 高さ 5 の見えない壁は数えない
                if (cost >= best) continue;
                best = cost;
                at = new Vector3(px, y, pz);
            }
        return best < float.MaxValue;
    }

    static bool IsFlat(int x0, int x1, int z0, int z1, float y)
    {
        if (x0 < 0 || z0 < 0 || x1 > FloorHalfX * 2 || z1 > FloorHalfZ * 2) return false;
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
                if (Mathf.Abs(s_floor[x, z] - y) > 0.08f || s_floor[x, z] == NoFloor) return false;
        return true;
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
