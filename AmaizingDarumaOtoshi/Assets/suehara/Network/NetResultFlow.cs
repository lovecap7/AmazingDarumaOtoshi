using System.Reflection;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

// ネット対戦のリザルト画面(ResultTowerScreen / ResultScreen)で、次へ進むのをホストに任せる。
//  ・リザルト画面は全員がそれぞれ再生する(結果は NetMatch が ResultData に入れておく)
//  ・リザルト画面は決定ボタンでセレクトへ移る(Fader.Load)が、ネット対戦では全員そろって試合のシーンに戻りたいので、
//    演出が終わったら画面自身の「次へ」を止め(leaving)、ホストの決定ボタン(または一定時間)で NetSceneFlow から戻る
//    (参加した人の画面では「A：つぎへ」の案内を、ホストを待っている案内に変える)
//  ・リザルトの途中で部屋に入ってきた人には結果が無い。そのまま再生すると見本の結果が出てしまうので、画面を止めて待つ案内を出す
// 接続中にリザルト画面のシーンが読み込まれたら、自動で付く(シーンに置く必要はない)。リザルト画面のスクリプトは変えない。
public class NetResultFlow : MonoBehaviour
{
    const BindingFlags kPrivate = BindingFlags.NonPublic | BindingFlags.Instance;

    // 結果(ResultData)が、いまの試合のものか。NetMatch が試合の終わりに入れ、試合のシーンに入ったら消す
    public static bool HasNetResult { get; set; }

    MonoBehaviour m_screen;
    FieldInfo m_done, m_leaving, m_autoReturnDelay, m_hintGroup;
    float m_doneTime = -1.0f;
    bool m_leavingNow;
    // 結果が無い(リザルトの途中で入ってきた)ので、待つ案内だけ出している
    bool m_waitOnly;
    bool m_hintChanged;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => HasNetResult = false;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Init()
    {
        // ドメインの再読み込みをしない設定では前の再生の分が残っていて、二重に付いてしまうので、外してから付ける
        SceneManager.sceneLoaded -= OnSceneLoaded;
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening) return;
        MonoBehaviour screen = FindAnyObjectByType<ResultTowerScreen>();
        if (screen == null) screen = FindAnyObjectByType<ResultScreen>();
        if (screen == null || screen.gameObject.scene != scene) return;
        var flow = screen.gameObject.AddComponent<NetResultFlow>();
        flow.m_screen = screen;
        // この知らせは、画面の Start(結果を読んで組み立てる)より先に来る
        if (!nm.IsServer && !HasNetResult) flow.WaitForNextMatch();
    }

    // 画面を止めて、待つ案内を出す(ホストが次へ進めると、いつもどおり試合のシーンに移って参加できる)
    void WaitForNextMatch()
    {
        m_waitOnly = true;
        m_screen.enabled = false;
        // 試合のシーンをまだ通っていないので、切れたときの戻り先が無い
        if (string.IsNullOrEmpty(NetSceneFlow.ReturnScene))
            NetSceneFlow.ReturnScene = string.IsNullOrEmpty(NetConnectScreen.SceneName) ? "NetStages" : NetConnectScreen.SceneName;

        ToyKit.CreateCamera();   // カメラもリザルト画面が作るので、代わりに作る
        var canvas = ToyKit.CreateOverlayCanvas("NetResultWait", 50);
        ToyKit.Stretch(ToyKit.UIImage("Back", canvas, ToyKit.Horizon));
        var text = ToyKit.UIText("Text", canvas, PresentationSettings.DefaultFont,
            "けっかはっぴょう中です\n<size=60%>ホストが すすめると さんかできます。すこし まっていてね</size>", 72.0f, ToyKit.Ink);
        ToyKit.Stretch(text.rectTransform);
    }

    void Start()
    {
        if (m_waitOnly) return;
        // ResultTowerScreen と ResultScreen は同じ名前のフィールドで「演出が終わった」「次へ移る途中」を持っている
        var t = m_screen.GetType();
        m_done = t.GetField("done", kPrivate);
        m_leaving = t.GetField("leaving", kPrivate);
        m_autoReturnDelay = t.GetField("autoReturnDelay", kPrivate);
        m_hintGroup = t.GetField("hintGroup", kPrivate);
        if (m_done == null || m_leaving == null)
        {
            Debug.LogError($"[NetResultFlow] {t.Name} の done / leaving が見つかりません(リザルト画面の作りが変わった?)。次へ進めません");
            enabled = false;
        }
    }

    void Update()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || m_leavingNow || m_waitOnly) return;
        if (!nm.IsServer && !m_hintChanged) ChangeHint();
        if (!(bool)m_done.GetValue(m_screen)) return;

        // 演出が終わったら、画面自身がセレクトへ移らないようにする(早送りは今までどおり画面が受け付ける)
        if (m_doneTime < 0.0f)
        {
            m_doneTime = Time.unscaledTime;
            m_leaving.SetValue(m_screen, true);
        }
        if (!nm.IsServer) return;

        // ホスト: 決定ボタン(この画面を選んでいるときだけ)か、一定時間たったら全員で戻る
        float delay = m_autoReturnDelay != null ? (float)m_autoReturnDelay.GetValue(m_screen) : 30.0f;
        bool submit = Application.isFocused && (MenuInput.Submit() || MenuInput.AnyClick()) && Time.unscaledTime - m_doneTime > 0.4f;
        bool timeout = delay > 0.0f && Time.unscaledTime - m_doneTime > delay;
        if (!submit && !timeout) return;

        m_leavingNow = true;
        if (submit) MenuSounds.Decide();
        NetSceneFlow.Load(NetSceneFlow.ReturnScene);
    }

    // クライアント: 次へ進められるのはホストだけなので、右下の「A：つぎへ」を変える
    void ChangeHint()
    {
        if (m_hintGroup == null)
        {
            m_hintChanged = true;
            return;
        }
        // 画面が案内を作るのを待つ
        if (!(m_hintGroup.GetValue(m_screen) is CanvasGroup group) || group == null) return;
        m_hintChanged = true;
        if (!group.TryGetComponent<TMPro.TextMeshProUGUI>(out var text)) return;
        text.text = "ホストが すすめるのを まっています";
        text.rectTransform.sizeDelta = new Vector2(900.0f, text.rectTransform.sizeDelta.y);
    }
}
