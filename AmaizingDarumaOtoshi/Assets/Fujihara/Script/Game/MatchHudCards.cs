using System.Collections.Generic;
using Nakagawa;
using Nakahira;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

// 試合中の画面下のプレイヤーカード（見やすくした版）。MatchSettings の「見やすいプレイヤーカードを使う」で切り替える。
//  ・中川さんの MatchHud のパネルの上に、IMatchHudPanelExtra（表示を足すための入口）で載せる。元の表示は透明にするだけで消さない。
//    並び・途中参加・近くに物があるときの半透明・麻雀の手牌・ネット対戦のロビー表示は、元のパネルのものがそのまま働く
//  ・必殺技ゲージは、中平さんの SpecialGaugeHud と同じ場所（パネルのすぐ上）に、カードとつなげて出す。元のバーは表示だけ止める
// 1枚のカードで見せるもの（大事な順に大きく）
//    左　：キャラの顔（プレイヤーの色の枠）と「1P」。やられている間は、復活までの秒数・順位・幽霊を顔に重ねる
//    右下：積み木の数（体力なので、いちばん大きく）
//    右上：ストック（顔のアイコン）／タイムは点数／ゴーストは撃墜数、右端にレベル
//    上　：必殺技ゲージ（満タンで金色に光る。文字は出さない）
public class MatchHudCards : IMatchHudPanelExtra
{
    static MatchHudCards s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Install()
    {
        // ドメインの再読み込みをしない設定では、前の再生で登録したものが残っているので外してから入れ直す
        if (s_instance != null) MatchHud.RemoveExtra(s_instance);
        s_instance = new MatchHudCards();
        MatchHud.AddExtra(s_instance);
    }

    // ---- 寸法（1920x1080 基準） ----
    const float GaugeHeight = 32f;
    const float GaugeGap = 6f;
    const int MaxStockIcons = 5;
    const float CardGap = 16f;         // カード同士のすき間

    // ---- 色 ----
    static readonly Color CardColor = new Color(0.07f, 0.06f, 0.08f, 0.88f);
    static readonly Color GaugeBack = new Color(0.22f, 0.21f, 0.25f, 1f);
    static readonly Color Gold = new Color(1f, 0.78f, 0.18f);
    static readonly Color SubText = new Color(0.82f, 0.82f, 0.86f);

    class Card
    {
        public RectTransform root;
        public Vector2 baseSize, basePos;  // MatchHud が並べたときの大きさと位置
        public Vector2 setSize, setPos;    // こちらで広げたあとの大きさと位置
        public CanvasGroup main;            // カードの中身
        public Image fill, gaugeGlow;
        public GameObject gauge;
        public TextMeshProUGUI gaugeText, blocks, score, caption, level, status;
        public Image face, faceShade;
        public RectTransform stockRoot;
        public readonly List<Image> stocks = new List<Image>();
        public TextMeshProUGUI stockMore;
        public Sprite portrait;
        public DarumaCharacter character;
        public Yurube.SpecialGauge specialGauge;
        public SpecialGaugeParams gaugeParams;
        public int lastBlocks = int.MinValue, lastScore = int.MinValue;
        public float blockPunch, scorePunch, blockLoss, gaugeShown;
    }

    readonly Dictionary<RectTransform, Card> m_cards = new Dictionary<RectTransform, Card>();
    TMP_FontAsset m_font;
    Material m_textMat;

    public void UpdatePanelExtra(MatchPlayer player, RectTransform panel)
    {
        var settings = MatchSettings.Instance;
        if (settings == null || !settings.useHudCards || player == null || panel == null) return;
        if (!m_cards.TryGetValue(panel, out var card) || card.root == null)
        {
            RemoveDead();
            card = Build(player, panel);
            m_cards[panel] = card;
        }
        HideOldGauge();
        Resize(card, panel, settings);
        UpdateMain(card, player);
        UpdateGauge(card, player);
    }

    // パネルそのものを大きくして下のふちに寄せる。中身（カード）は同じ比率で拡大する。
    // 半透明の判定や、ほかの人がパネルに合わせて出す表示は、パネルの大きさを見ているので一緒についてくる
    static void Resize(Card c, RectTransform panel, MatchSettings settings)
    {
        // 人数が変わると MatchHud が並べ直すので、こちらで決めた値と違えば元の配置として覚え直す
        if (panel.sizeDelta != c.setSize || panel.anchoredPosition != c.setPos)
        {
            c.baseSize = panel.sizeDelta;
            c.basePos = panel.anchoredPosition;
        }
        float s = Mathf.Max(0.1f, settings.hudCardScale);
        var size = c.baseSize * s;
        const float OldGap = 24f;   // MatchHud のすき間
        float x = c.basePos.x * (size.x + CardGap) / (c.baseSize.x + OldGap);
        c.setSize = size;
        c.setPos = new Vector2(x, settings.hudCardBottom + size.y * 0.5f);
        panel.sizeDelta = c.setSize;
        panel.anchoredPosition = c.setPos;
        c.root.sizeDelta = c.baseSize;
        c.root.localScale = Vector3.one * s;
    }

    // 前の試合のパネルは消えているので、覚えておくのをやめる
    void RemoveDead()
    {
        var dead = new List<RectTransform>();
        foreach (var key in m_cards.Keys) if (key == null) dead.Add(key);
        foreach (var key in dead) m_cards.Remove(key);
    }

    static void HideOldGauge()
    {
        var hud = SpecialGaugeHud.Instance;
        if (hud == null) return;
        var canvas = hud.GetComponent<Canvas>();
        if (canvas != null && canvas.enabled) canvas.enabled = false;
    }

    // ================= 毎フレーム =================
    void UpdateMain(Card c, MatchPlayer p)
    {
        float dt = Time.unscaledDeltaTime;
        var match = DarumaMatch.Current;
        var mode = match != null ? match.Mode : MatchSetup.MatchMode.Stock;

        // 積み木の数（増えたら弾む、減ったら赤くなる）
        int blocks = p.StackCount;
        if (blocks != c.lastBlocks)
        {
            if (c.lastBlocks != int.MinValue)
            {
                c.blockPunch = 1f;
                c.blockLoss = blocks < c.lastBlocks ? 1f : 0f;
            }
            c.lastBlocks = blocks;
            c.blocks.text = blocks.ToString();
        }
        c.blockPunch = Mathf.MoveTowards(c.blockPunch, 0f, dt * 4f);
        c.blockLoss = Mathf.MoveTowards(c.blockLoss, 0f, dt * 1.6f);
        c.blocks.rectTransform.localScale = Vector3.one * (1f + 0.35f * Mathf.Sin(c.blockPunch * Mathf.PI));
        c.blocks.color = Color.Lerp(Color.white, new Color(1f, 0.3f, 0.25f), c.blockLoss);

        // ストック・点数・撃墜数
        bool stockMode = mode == MatchSetup.MatchMode.Stock;
        int score = stockMode ? Mathf.Max(0, p.Stocks) : mode == MatchSetup.MatchMode.Time ? p.Score : p.KOs;
        if (score != c.lastScore)
        {
            if (c.lastScore != int.MinValue) c.scorePunch = 1f;
            c.lastScore = score;
            if (stockMode) ShowStocks(c, score);
            else
            {
                c.score.text = score.ToString();
                c.caption.text = mode == MatchSetup.MatchMode.Time ? "てん" : "げきつい";
            }
        }
        c.stockRoot.gameObject.SetActive(stockMode);
        c.score.gameObject.SetActive(!stockMode);
        c.caption.gameObject.SetActive(!stockMode);
        c.scorePunch = Mathf.MoveTowards(c.scorePunch, 0f, dt * 3f);
        float s = 1f + 0.3f * Mathf.Sin(c.scorePunch * Mathf.PI);
        c.score.rectTransform.localScale = Vector3.one * s;
        c.stockRoot.localScale = Vector3.one * s;

        // レベル（頭の上の表示と同じ条件で出す）
        bool showLevel = !LevelHud.Suppress && Yurube.LevelParams.Instance.showLevel && !Yurube.DarumaLevel.LegacyPassives;
        c.level.gameObject.SetActive(showLevel);
        if (showLevel)
        {
            int level = Yurube.DarumaLevel.LevelOf(p);
            c.level.text = level >= Yurube.LevelParams.MaxLevel ? "MAX" : "Lv" + level;
            c.level.color = level >= Yurube.LevelParams.MaxLevel ? Gold : SubText;
        }

        // 状態（顔に重ねる）
        string status = "";
        float size = 30f;
        switch (p.State)
        {
            case MatchPlayer.PlayerState.Respawning:
                status = Mathf.CeilToInt(Mathf.Max(0f, p.RespawnTimeLeft)).ToString();
                size = 64f;
                break;
            case MatchPlayer.PlayerState.Ghost: status = "ゆうれい"; size = 25f; break;
            case MatchPlayer.PlayerState.Out:
                status = p.Rank > 0 ? p.Rank + "い" : "だつらく";
                size = p.Rank > 0 ? 50f : 25f;
                break;
        }
        c.status.text = status;
        c.status.fontSize = size;
        c.faceShade.enabled = status.Length > 0;
    }

    void ShowStocks(Card c, int count)
    {
        bool many = count > MaxStockIcons;
        int shown = many ? 1 : count;
        while (c.stocks.Count < shown)
        {
            var r = ToyKit.UIImage("Stock", c.stockRoot, Color.white);
            var img = r.GetComponent<Image>();
            if (c.portrait != null) { img.sprite = c.portrait; img.preserveAspect = true; }
            c.stocks.Add(img);
        }
        for (int i = 0; i < c.stocks.Count; i++)
        {
            c.stocks[i].gameObject.SetActive(i < shown);
            ToyKit.Anchor(c.stocks[i].rectTransform, new Vector2(0f, 0.5f), new Vector2(19f + i * Mathf.Min(42f, 108f / Mathf.Max(1, shown - 1)), 0f), new Vector2(38f, 38f));
        }
        c.stockMore.text = many ? "×" + count : "";
    }

    void UpdateGauge(Card c, MatchPlayer p)
    {
        // 体が入れ替わったら（復活など）ゲージも取り直す
        if (p.Character != c.character)
        {
            c.character = p.Character;
            c.specialGauge = p.Character != null ? p.Character.GetComponent<Yurube.SpecialGauge>() : null;
            if (c.specialGauge != null) c.gaugeParams = c.specialGauge.Params;
        }
        else if (p.Character != null && c.specialGauge == null)
        {
            c.specialGauge = p.Character.GetComponent<Yurube.SpecialGauge>();
            if (c.specialGauge != null) c.gaugeParams = c.specialGauge.Params;
        }

        bool has = p.Character != null ? c.specialGauge != null : c.gaugeParams != null;
        bool visible = has && !Yurube.SpecialGaugeHUD.Suppressed && Yurube.SpecialGaugeHUD.Visible;
        if (c.gauge.activeSelf != visible) c.gauge.SetActive(visible);
        if (!visible) return;

        float ratio = c.gaugeShown;
        bool full = false;
        string special = null;
        var match = DarumaMatch.Current;
        if (c.specialGauge != null)
        {
            ratio = c.specialGauge.Normalized;
            full = c.specialGauge.IsFull;
            special = c.specialGauge.StatusOverride;
        }
        else if (match != null && match.PeekSpecialGaugeCarry(p, out float carry))
        {
            // 体がない間は、次の体が受け取る分
            float max = Mathf.Max(1f, c.gaugeParams.MaxPoints);
            ratio = Mathf.Clamp01(carry / max);
            full = carry >= max;
        }
        // 減るときはすぐ、増えるときはなめらかに
        c.gaugeShown = full ? 1f : ratio < c.gaugeShown ? ratio : Mathf.MoveTowards(c.gaugeShown, ratio, Time.unscaledDeltaTime * 2.5f);

        float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 7f);
        c.fill.fillAmount = c.gaugeShown;
        c.fill.color = full ? Color.Lerp(Gold, Color.white, pulse * 0.6f) : Bright(p.Color);
        c.gaugeGlow.enabled = full;
        if (full) c.gaugeGlow.color = new Color(Gold.r, Gold.g, Gold.b, 0.35f + 0.5f * pulse);
        // 溜まり具合は長さと光り方で分かるので文字は出さない。必殺技の残り時間などだけ文字にする
        c.gaugeText.text = special ?? "";
    }

    // 暗いカードの上でも沈まないように、少し明るくする
    static Color Bright(Color c)
    {
        var b = Color.Lerp(c, Color.white, 0.18f);
        b.a = 1f;
        return b;
    }

    // ================= 組み立て =================
    Card Build(MatchPlayer player, RectTransform panel)
    {
        if (m_font == null) m_font = PresentationSettings.DefaultFont;
        if (m_textMat == null)
        {
            // 筆のフォントは線が細いので、少しだけ太らせて縁取りなしで使う（太らせすぎると小さい字の後ろに四角くにじむ）
            m_textMat = new Material(m_font.material);
            m_textMat.SetFloat("_FaceDilate", 0.1f);
            m_textMat.SetFloat("_OutlineWidth", 0f);
        }

        HideOldPanel(panel);

        var c = new Card();
        Vector2 size = panel.sizeDelta;
        c.root = new GameObject("Card", typeof(RectTransform)).GetComponent<RectTransform>();
        c.root.SetParent(panel, false);
        c.root.SetAsFirstSibling();   // ほかのギミックが足した表示（麻雀の手牌など）より後ろ
        ToyKit.Anchor(c.root, new Vector2(0.5f, 0.5f), Vector2.zero, size);

        // 下地：全員同じ暗い色。プレイヤーの色は枠だけに使って、文字を読みやすくする
        var frame = ToyKit.UIRounded("Frame", c.root, player.Color, 18f);
        ToyKit.Stretch(frame);
        frame.offsetMin = new Vector2(-4f, -4f);
        frame.offsetMax = new Vector2(4f, 4f);
        var back = ToyKit.UIRounded("Back", c.root, new Color(CardColor.r, CardColor.g, CardColor.b, 1f), 15f);
        ToyKit.Stretch(back);

        // 顔（プレイヤーの色の四角の上に大きく）
        float faceSize = size.y - 12f;
        var faceBack = ToyKit.UIRounded("FaceBack", c.root, player.Color, 12f);
        ToyKit.Anchor(faceBack, new Vector2(0f, 0.5f), new Vector2(6f + faceSize * 0.5f, 0f), new Vector2(faceSize, faceSize));
        var data = player.CharacterData;
        if (data != null) c.portrait = data.PortraitFor(GameModelSettings.CharacterColorOf(player.Entry));
        if (data != null && c.portrait == null) c.portrait = data.portrait;
        var face = ToyKit.UIImage("Face", faceBack, Color.white);
        ToyKit.Anchor(face, new Vector2(0.5f, 0.5f), new Vector2(0f, 14f), Vector2.one * (faceSize - 20f));
        c.face = face.GetComponent<Image>();
        c.face.sprite = c.portrait;
        c.face.preserveAspect = true;
        c.face.enabled = c.portrait != null;
        var shade = ToyKit.UIRounded("Shade", faceBack, new Color(0f, 0f, 0f, 0.62f), 12f);
        ToyKit.Stretch(shade);
        c.faceShade = shade.GetComponent<Image>();
        c.status = Text("Status", faceBack, "", 30f, Color.white);
        ToyKit.Anchor(c.status.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 12f), new Vector2(faceSize, 80f));

        // 名札（1P など。ストーリーではだるまの名前）
        var tag = ToyKit.UIRounded("Tag", faceBack, new Color(0.07f, 0.06f, 0.08f, 0.9f), 8f);
        ToyKit.Anchor(tag, new Vector2(0.5f, 0f), new Vector2(0f, 19f), new Vector2(faceSize - 6f, 36f));
        var label = Text("Label", tag, player.Label, 36f, Color.white);
        ToyKit.Stretch(label.rectTransform);
        label.enableAutoSizing = true;
        label.fontSizeMin = 12f;
        label.fontSizeMax = 36f;

        // 右側
        float left = faceSize + 18f;
        float width = size.x - left - 10f;

        c.stockRoot = new GameObject("Stocks", typeof(RectTransform)).GetComponent<RectTransform>();
        c.stockRoot.SetParent(c.root, false);
        ToyKit.Anchor(c.stockRoot, new Vector2(0f, 1f), new Vector2(left + 65f, -24f), new Vector2(130f, 32f));
        c.stockMore = Text("More", c.stockRoot, "", 30f, Color.white);
        c.stockMore.alignment = TextAlignmentOptions.Left;
        ToyKit.Anchor(c.stockMore.rectTransform, new Vector2(0f, 0.5f), new Vector2(82f, 0f), new Vector2(96f, 36f));

        c.score = Text("Score", c.root, "", 40f, Color.white);
        c.score.alignment = TextAlignmentOptions.Right;
        ToyKit.Anchor(c.score.rectTransform, new Vector2(0f, 1f), new Vector2(left + 25f, -25f), new Vector2(50f, 46f));
        c.caption = Text("Caption", c.root, "", 20f, SubText);
        c.caption.alignment = TextAlignmentOptions.Left;
        c.caption.enableAutoSizing = true;   // 「てん」は大きく、「げきつい」は幅に収める
        c.caption.fontSizeMin = 16f;
        c.caption.fontSizeMax = 30f;
        ToyKit.Anchor(c.caption.rectTransform, new Vector2(0f, 1f), new Vector2(left + 98f, -28f), new Vector2(84f, 30f));

        c.level = Text("Level", c.root, "", 25f, SubText);
        c.level.alignment = TextAlignmentOptions.Right;
        ToyKit.Anchor(c.level.rectTransform, new Vector2(1f, 0f), new Vector2(-34f, 24f), new Vector2(56f, 32f));

        var line = ToyKit.UIImage("Line", c.root, new Color(1f, 1f, 1f, 0.16f));
        ToyKit.Anchor(line, new Vector2(0f, 1f), new Vector2(left + width * 0.5f, -46f), new Vector2(width, 2f));

        // 積み木の絵（輪切りの木）と、大きな数
        var icon = new GameObject("BlockIcon", typeof(RectTransform)).GetComponent<RectTransform>();
        icon.SetParent(c.root, false);
        ToyKit.Anchor(icon, new Vector2(0f, 0f), new Vector2(left + 22f, 40f), new Vector2(54f, 40f));
        icon.localScale = Vector3.one * 0.85f;
        var side = ToyKit.UIRounded("Side", icon, new Color(0.72f, 0.5f, 0.32f), 11f);
        ToyKit.Anchor(side, new Vector2(0.5f, 0.5f), new Vector2(0f, -3f), new Vector2(52f, 32f));
        var top = ToyKit.UIRounded("Top", icon, new Color(0.97f, 0.82f, 0.62f), 10f);
        ToyKit.Anchor(top, new Vector2(0.5f, 0.5f), new Vector2(0f, 7f), new Vector2(52f, 21f));

        c.blocks = Text("Blocks", c.root, "0", 64f, Color.white);
        ToyKit.Anchor(c.blocks.rectTransform, new Vector2(0f, 0f), new Vector2(left + 80f, 40f), new Vector2(62f, 76f));
        c.blocks.enableAutoSizing = true;   // 2桁になったら、レベルと重ならない大きさに縮める
        c.blocks.fontSizeMin = 30f;
        c.blocks.fontSizeMax = 58f;

        BuildGauge(c, player, size);
        return c;
    }

    // 必殺技ゲージ：カードのすぐ上に、同じ幅で
    void BuildGauge(Card c, MatchPlayer player, Vector2 size)
    {
        var holder = new GameObject("Gauge", typeof(RectTransform)).GetComponent<RectTransform>();
        holder.SetParent(c.root, false);
        ToyKit.Anchor(holder, new Vector2(0.5f, 1f), new Vector2(0f, GaugeGap + GaugeHeight * 0.5f), new Vector2(size.x + 8f, GaugeHeight));
        c.gauge = holder.gameObject;

        var glow = ToyKit.UIRounded("Glow", holder, Gold, 15f);
        ToyKit.Stretch(glow);
        glow.offsetMin = new Vector2(-5f, -5f);
        glow.offsetMax = new Vector2(5f, 5f);
        c.gaugeGlow = glow.GetComponent<Image>();
        c.gaugeGlow.enabled = false;

        var back = ToyKit.UIRounded("Back", holder, new Color(CardColor.r, CardColor.g, CardColor.b, 1f), 12f);
        ToyKit.Stretch(back);
        var groove = ToyKit.UIImage("Groove", holder, GaugeBack);
        ToyKit.Stretch(groove);
        groove.offsetMin = new Vector2(5f, 5f);
        groove.offsetMax = new Vector2(-5f, -5f);

        var fill = ToyKit.UIImage("Fill", groove, player.Color);
        ToyKit.Stretch(fill);
        c.fill = fill.GetComponent<Image>();
        c.fill.sprite = WhiteSprite;   // Filled は絵が入っていないと効かない
        c.fill.type = Image.Type.Filled;
        c.fill.fillMethod = Image.FillMethod.Horizontal;
        c.fill.fillAmount = 0f;

        c.gaugeText = Text("Text", holder, "", 27f, Color.white);
        ToyKit.Stretch(c.gaugeText.rectTransform);
        c.gauge.SetActive(false);
    }

    static Sprite s_white;
    static Sprite WhiteSprite
    {
        get
        {
            if (s_white == null)
            {
                var tex = Texture2D.whiteTexture;
                s_white = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f));
            }
            return s_white;
        }
    }

    // 元のパネルの表示を透明にする（中身の更新はそのまま動くので、壊さない）
    static void HideOldPanel(RectTransform panel)
    {
        var image = panel.GetComponent<Image>();
        if (image != null) image.enabled = false;
        var outline = panel.GetComponent<Outline>();
        if (outline != null) outline.enabled = false;
        foreach (string name in new[] { "Tag", "Portrait", "Name", "Main", "Stocks", "Caption", "Sub", "Status" })
        {
            var child = panel.Find(name);
            if (child == null) continue;
            var group = child.GetComponent<CanvasGroup>();
            if (group == null) group = child.gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
        }
    }

    TextMeshProUGUI Text(string name, Transform parent, string text, float size, Color color)
    {
        var t = ToyKit.UIText(name, parent, m_font, text, size, color);
        t.fontSharedMaterial = m_textMat;
        return t;
    }
}
