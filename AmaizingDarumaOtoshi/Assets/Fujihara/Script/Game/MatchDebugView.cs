using System.Collections.Generic;
using Nakahira;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 試合の仮の表示（ゲーム画面の UI ができるまでの、動作確認用）。DarumaMatch と MatchPlayer を読むだけで、試合には影響しない。
//  ・頭の上に「1P」「CPU1」の名札（幽霊は薄く、復活待ち・脱落は出さない）
//  ・頭の色をキャラの色にする（キャラごとのモデルができるまでの目印）
//  ・時間制限があれば残り時間、試合が終わったら結果
// セレクトから始めた試合で、DarumaMatch が自分の GameObject に付ける（DarumaMatch の「試合の仮の表示を付ける」で切り替え）。
// 本番の HUD を作ったら、それをオフにする（または HUD に置き換える）。
public class MatchDebugView : MonoBehaviour
{
    class Tag
    {
        public MatchPlayer player;
        public RectTransform rect;
        public CanvasGroup group;
        public Object tinted;   // 頭の色を付けたキャラクター（復活で作り直されたら付け直す）
    }

    DarumaMatch m_director;
    readonly List<Tag> m_tags = new List<Tag>();
    RectTransform m_canvas;
    CanvasGroup m_finishGroup;
    GameObject m_finish;
    TextMeshProUGUI m_finishText, m_timerText;
    Image m_timerPlate;
    CanvasGroup m_hintGroup;
    float m_hintTime;
    const float HintShowTime = 8f;   // 「Select：…」の案内を出しておく時間（秒）
    TMP_FontAsset m_font;
    Material m_letterMat, m_popMat;

    void Start()
    {
        m_director = GetComponent<DarumaMatch>();
        m_font = PresentationSettings.DefaultFont;
        m_letterMat = ToyKit.LetterMaterial(m_font);
        m_popMat = ToyKit.PopMaterial(m_letterMat);
        BuildUI();

        // DarumaMatch の Start（プレイヤーを出す）がまだなら、出てから名札を作る
        if (m_director.Players.Count > 0) MakeTags();
        else m_director.Started += MakeTags;
        m_director.Finished += ShowResult;
    }

    void MakeTags()
    {
        foreach (var p in m_director.Players) m_tags.Add(MakeTag(p));
    }

    void Update()
    {
        foreach (var t in m_tags)
        {
            TintHead(t);
            UpdateTag(t);
        }

        if (m_director.HasTimeLimit)
        {
            int sec = Mathf.CeilToInt(m_director.TimeLeft);
            m_timerText.text = $"{sec / 60}:{sec % 60:00}";
            m_timerPlate.color = sec <= 10 ? new Color(0.8f, 0.1f, 0.08f, 0.95f) : new Color(0.07f, 0.06f, 0.08f, 0.88f);   // 残り10秒は板を赤くする
            m_timerText.rectTransform.localScale = Vector3.one * (sec <= 10 && !m_director.IsFinished ? 1f + 0.12f * Mathf.Pow(1f - (m_director.TimeLeft % 1f), 4f) : 1f);
        }
        // 操作の案内は始めだけ出して、試合の邪魔にならないように消す
        m_hintTime += Time.unscaledDeltaTime;
        m_hintGroup.alpha = Mathf.Clamp01(HintShowTime - m_hintTime);
        if (m_director.IsFinished) m_finishGroup.alpha = Mathf.MoveTowards(m_finishGroup.alpha, 1f, Time.unscaledDeltaTime * 3f);
    }

    void ShowResult(DarumaMatch.MatchResult result)
    {
        string title = result.Reason == DarumaMatch.FinishReason.TimeUp ? "タイムアップ！" : "しあい しゅうりょう！";
        string winnerText;
        if (result.Winner == null) winnerText = "ひきわけ";
        else if (result.WinnerTeam >= 0) winnerText = "しょうしゃ：" + TeamWinnerText(result.WinnerTeam);
        else
        {
            // ストーリー中は「1P きだる」ではなく、だるまの名前だけにする
            string name = CharaName(result.Winner);
            winnerText = MatchSetup.StoryNames && name != "-"
                ? "しょうしゃ：" + name
                : "しょうしゃ：" + result.Winner.Label + "　" + name;
        }
        m_finishText.text = $"{title}\n<size=70%>{winnerText}</size>";
    }

    // ストーリー用(Yurube): 実績カードと重ならないように、試合結果の表示を消す
    public void SetResultVisible(bool visible)
    {
        if (m_finish != null) m_finish.SetActive(visible);
    }

    // チーム戦の勝者：「赤チーム（1P、CPU）」
    string TeamWinnerText(int team)
    {
        int t = team % MatchSetup.TeamCount;
        var members = new System.Collections.Generic.List<string>();
        foreach (var p in m_director.Players)
            if (p != null && p.Entry != null && p.Entry.team == team) members.Add(p.Label);
        string names = members.Count > 0 ? "（" + string.Join("、", members) + "）" : "";
        return $"{MatchSetup.TeamNames[t]}チーム{names}";
    }

    // ---------------- 目印 ----------------
    static void TintHead(Tag t)
    {
        var c = t.player.Character;
        var data = t.player.CharacterData;
        if (c == null || c == t.tinted || data == null) return;
        t.tinted = c;
        foreach (var tr in c.GetComponentsInChildren<Transform>())
        {
            if (tr.name != "Head") continue;
            var r = tr.GetComponent<Renderer>();
            if (r == null) continue;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", data.color);
            r.SetPropertyBlock(mpb);
        }
    }

    void UpdateTag(Tag t)
    {
        Transform body = t.player.Body;
        var cam = Camera.main;
        if (body == null || cam == null) { t.rect.gameObject.SetActive(false); return; }

        float height = t.player.Character != null ? t.player.Character.Stack.Height + 0.6f : 1.8f;
        Vector3 sp = cam.WorldToScreenPoint(body.position + Vector3.up * height);
        bool visible = sp.z > 0f;
        t.rect.gameObject.SetActive(visible);
        if (!visible) return;
        RectTransformUtility.ScreenPointToLocalPointInRectangle(m_canvas, sp, null, out var local);
        t.rect.anchoredPosition = local + new Vector2(0f, 24f);
        t.group.alpha = t.player.IsAlive ? 1f : 0.55f;   // 幽霊は薄く
    }

    // ---------------- UI ----------------
    void BuildUI()
    {
        m_canvas = ToyKit.CreateOverlayCanvas("MatchDebugUI", 20);

        var hint = ToyKit.UIText("Hint", m_canvas, m_font,
            "Select：キャラクターセレクトに戻る", 24f, Color.white);
        hint.fontSharedMaterial = m_letterMat;
        ToyKit.Anchor(hint.rectTransform, new Vector2(0.5f, 0f), new Vector2(0f, 24f), new Vector2(1800f, 40f));
        // プレイヤーカードは下のふちまで使うので、案内は右上に出す
        if (MatchSettings.Instance != null && MatchSettings.Instance.useHudCards)
        {
            ToyKit.Anchor(hint.rectTransform, new Vector2(1f, 1f), new Vector2(-330f, -34f), new Vector2(600f, 40f));
            hint.alignment = TextAlignmentOptions.Right;
        }
        // ストーリー用(Yurube): ストーリー中はセレクトに戻れないので、案内を出さない
        m_hintGroup = hint.gameObject.AddComponent<CanvasGroup>();
        hint.gameObject.SetActive(!Yurube.Story.StorySession.IsRunning);

        // 残り時間：ステージの色にまぎれないように、暗い板の上に出す
        var plate = ToyKit.UIRounded("TimerPlate", m_canvas, Color.black, 22f);
        ToyKit.Anchor(plate, new Vector2(0.5f, 1f), new Vector2(0f, -58f), new Vector2(230f, 84f));
        m_timerPlate = plate.GetComponent<Image>();
        plate.gameObject.SetActive(m_director.HasTimeLimit);
        m_timerText = ToyKit.UIText("Timer", plate, m_font, "", 68f, Color.white);
        m_timerText.fontSharedMaterial = m_popMat;
        ToyKit.Stretch(m_timerText.rectTransform);

        var finish = ToyKit.UIImage("Finish", m_canvas, new Color(0f, 0f, 0f, 0.45f));
        ToyKit.Stretch(finish);
        m_finish = finish.gameObject;
        m_finishGroup = finish.gameObject.AddComponent<CanvasGroup>();
        m_finishGroup.alpha = 0f;
        m_finishGroup.blocksRaycasts = false;
        m_finishText = ToyKit.UIText("Text", finish, m_font, "", 110f, Color.white);
        m_finishText.fontSharedMaterial = m_popMat;
        ToyKit.Stretch(m_finishText.rectTransform);
    }

    // 「1P」の名札（CPU は灰色で「CPU」、複数いるときは「CPU1」「CPU2」）
    Tag MakeTag(MatchPlayer p)
    {
        string label = p.Label;
        // ストーリー用(Yurube): 黄色キャラの白文字ネームタグがステージ上で潰れないよう濃いアンバー背景に補正する
        Color bgColor = p.Color;
        if (MatchSetup.StoryNames && (bgColor.r * 0.299f + bgColor.g * 0.587f + bgColor.b * 0.114f) > 0.65f)
            bgColor = new Color(0.706f, 0.325f, 0.035f, 1f); // #B45309
        var bg = ToyKit.UIImage("Tag" + label, m_canvas, bgColor);
        ToyKit.Anchor(bg, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(28f + label.Length * 24f, 36f));
        bg.gameObject.AddComponent<Outline>().effectColor = ToyKit.Ink;
        var t = ToyKit.UIText("Text", bg, m_font, label, 24f, Color.white);
        t.fontSharedMaterial = m_letterMat;
        t.enableAutoSizing = true;
        t.fontSizeMin = 14f;
        t.fontSizeMax = 24f;
        ToyKit.Stretch(t.rectTransform);
        return new Tag { player = p, rect = bg, group = bg.gameObject.AddComponent<CanvasGroup>() };
    }

    static string CharaName(MatchPlayer p) => p.CharacterData != null ? p.CharacterData.displayName : "-";
}
