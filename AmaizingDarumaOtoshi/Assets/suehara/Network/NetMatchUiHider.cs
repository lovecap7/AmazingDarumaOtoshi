using System.Collections.Generic;
using UnityEngine;

// ネット対戦の試合中の UI をまとめて隠す(作品展の動画の撮影用。2026-12-31)
//  ・試合が始まってから、リザルト画面へ移るまで隠す。ロビー・メニュー・待機画面・リザルト画面はそのまま
//  ・今は隠さない(2026-12-31 に戻した)。また撮影で隠すときは、下の kHideInMatch を true にする
//  ・表示(Canvas)を見えなくするだけなので、試合の動き・ローカルプレイには影響しない
//  ・カットイン・撃墜の光・集中線は演出なので残す
// NetLobbyUI が自分の GameObject に付ける
[DefaultExecutionOrder(32000)]   // ほかの表示が自分の Canvas を出したあとに隠す(DashStaminaGauge は毎フレーム出し直す)
public class NetMatchUiHider : MonoBehaviour
{
    const bool kHideInMatch = false;

    // 隠す Canvas の名前(プレハブから作ったものは後ろに (Clone) が付くので、前の方だけ見る)
    static readonly string[] kNames =
    {
        "MatchHud",                  // 画面下のパネル
        "SpecialGaugeHud",           // 必殺技ゲージ
        "MatchDebugUI",              // 頭の上の名札・残り時間・終わったときの文字
        "LevelHudUI",                // 頭の上のレベル
        "StartCountdown",            // 開始のカウントダウンの数字
        "StageMessageCanvas",        // ステージのギミックのお知らせ
        "RouletteBetView",           // ルーレットの小さい画面
        "AchievementNotification",   // 実績のお知らせ
    };
    const string kSessionMenu = "NetSessionMenu";   // 右上の部屋の情報(メニューを開いている間は出す)

    readonly List<Canvas> m_hidden = new List<Canvas>();

    static bool Hiding => kHideInMatch && NetMatch.Instance != null && NetMatch.Instance.IsSpawned && NetMatch.Instance.IsStarted;

    void LateUpdate()
    {
        bool hiding = Hiding;
        if (!hiding && m_hidden.Count == 0) return;

        // 出し直すもの(試合が終わった・メニューを開いた)
        for (int i = m_hidden.Count - 1; i >= 0; i--)
        {
            var c = m_hidden[i];
            if (c != null && hiding && ShouldHide(c)) continue;
            if (c != null) c.enabled = true;
            m_hidden.RemoveAt(i);
        }
        if (!hiding) return;

        // 試合中に新しく作られるものもあるので、毎フレーム探す
        foreach (var c in FindObjectsByType<Canvas>())
        {
            if (!c.enabled || !ShouldHide(c)) continue;
            c.enabled = false;
            if (!m_hidden.Contains(c)) m_hidden.Add(c);
        }
    }

    void OnDestroy()
    {
        foreach (var c in m_hidden) if (c != null) c.enabled = true;
        m_hidden.Clear();
    }

    static bool ShouldHide(Canvas canvas)
    {
        string name = canvas.name;
        if (name == kSessionMenu) return !NetSessionMenu.IsOpen;
        foreach (var n in kNames) if (name.StartsWith(n, System.StringComparison.Ordinal)) return true;
        return canvas.GetComponent<DashStaminaGauge>() != null;   // 頭の上のダッシュのスタミナ
    }
}
