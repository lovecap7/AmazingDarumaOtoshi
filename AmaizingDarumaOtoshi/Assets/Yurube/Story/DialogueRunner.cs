using System;
using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace Yurube.Story
{
    // 会話ウィンドウを出す係（表示だけ）。台本は StoryChapter（JSON）から受け取る。
    //  ・大きいウィンドウ：物語の会話。背景を暗くし、外側で試合をポーズする
    //  ・小さいウィンドウ：対戦中の説明。ポーズせず、数秒で自動的に閉じる
    //  ・A／Enter／クリック：表示中なら全文、表示済みなら次へ　B／Esc：残りを全部スキップ
    //  ・ト書き（direction）は小さめの字で出す。eventId があれば、その行で演出を起こす
    // 操作説明は画面右下に「A：つぎへ　B：スキップ」を出す（ほかの画面と同じ場所）。
    public class DialogueRunner : MonoBehaviour
    {
        const string HintText = StoryText.Hint;
        const string ChoiceHintText = "{btn:NavigateUpDown}：えらぶ　{btn:Submit}：けってい";

        static readonly Color ChoiceSelectedBg = new Color(0.11f, 0.10f, 0.14f, 0.94f);
        static readonly Color ChoiceNormalBg = new Color(0.05f, 0.06f, 0.09f, 0.78f);
        static readonly Color ChoiceSelectedBorder = new Color(1.0f, 0.85f, 0.36f, 0.96f);
        static readonly Color ChoiceNormalBorder = new Color(1.0f, 1.0f, 1.0f, 0.20f);
        static readonly Color ChoiceSelectedText = new Color(1.0f, 0.98f, 0.92f, 1.0f);
        static readonly Color ChoiceNormalText = new Color(0.80f, 0.82f, 0.87f, 0.88f);
        static readonly Color ChoiceAccentFallback = new Color(0.95f, 0.76f, 0.28f, 1.0f);

        // 文字送りの速さ（1秒あたりの文字数）。インスペクターで変えられる
        [SerializeField, Min(1f)] float m_charsPerSecond = 34f;
        // 小さいウィンドウを自動で閉じるまでの秒数
        [SerializeField, Min(0.5f)] float m_smallSeconds = 3.0f;
        // 背景を暗くする濃さ（大きいウィンドウのとき）
        [SerializeField, Range(0f, 0.9f)] float m_dimAlpha = 0.62f;
        // 新聞の表示完了後に微小Z回転の揺れを続けるか（false なら 0° 水平固定＋微細な上下浮遊・呼吸のみでジャギーを防ぐ）
        [SerializeField] bool m_newsIdleTiltSway = false;

        static readonly Color PanelColor = new Color(1f, 0.98f, 0.94f, 0.97f);
        static readonly Color Ink = ToyKit.Ink;

        TMP_FontAsset m_font;
        RectTransform m_root, m_bigPanel, m_bigPlate, m_smallPanel, m_smallPlate, m_newsPanel, m_objectivePanel, m_koPanel;
        Image m_dim, m_portrait, m_koDim, m_portraitFace;
        Image m_speakerLine, m_smallSpeakerLine;
        RectTransform m_speakerLineRect, m_smallSpeakerLineRect;
        Texture2D m_bandGradTex;
        Sprite m_bandGradSprite;
        Material m_bandTextMat;
        TextMeshProUGUI m_bigName, m_bigText, m_smallName, m_smallText, m_hint;
        RectTransform m_hintPlate;
        RectTransform m_gaugeHintPanel;
        CanvasGroup m_gaugeHintGroup;
        TextMeshProUGUI m_gaugeHintText;
        MatchPlayer m_gaugeHintPlayer;
        RectTransform m_victoryPanel;
        CanvasGroup m_victoryGroup;
        Image m_victoryAccent;
        TextMeshProUGUI m_victoryMain, m_victorySub;
        TextMeshProUGUI m_newsHeader, m_newsHeadline, m_newsSubhead, m_newsBody;
        TextMeshProUGUI m_objectiveText, m_koMain, m_koSub;
        Image m_newsImage, m_newsAccentMark;
        RawImage m_newsPhotoRaw;
        RectTransform m_newsPhotoFrame, m_newsPhotoClip, m_newsSubheadBar, m_newsColumnLine, m_newsGogaiRect;
        GameObject m_newsGogaiStamp;
        Material m_newsHeadlineMat, m_newsSubMat, m_newsBodyPrintMat, m_newsPhotoMat;
        Texture2D m_newsAccentTex, m_newsSoftRectTex, m_newsSoftLineTex, m_newsSoftBarTex, m_newsSoftBorderTex, m_newsSoftShadowTex;
        Sprite m_newsAccentSprite, m_newsSoftRectSprite, m_newsSoftLineSprite, m_newsSoftBarSprite, m_newsSoftBorderSprite, m_newsSoftShadowSprite;
        RenderTexture m_newsPhotoRt;
        TextMeshProUGUI m_newsCaption;
        LayoutElement m_newsCaptionLayout;
        GameObject m_newsCaptionBg;
        RectTransform m_newsSubBg;
        TextMeshProUGUI m_newsSubHeader, m_newsSubBody;
        CanvasGroup m_bigGroup, m_smallGroup, m_newsGroup, m_objectiveGroup, m_koGroup, m_hintGroup;
        CanvasGroup m_newsHeadlineGroup, m_newsSubheadGroup, m_newsSubheadBarGroup, m_newsImageGroup, m_newsCaptionBgGroup, m_newsCaptionGroup, m_newsBodyGroup, m_newsSubBgGroup, m_newsGogaiGroup;

        // 全場面共通の会話帯スタイル（StorySettings から読み込み）
        float m_bandHeightRatio = 0.18f;
        Color m_bandColor = StorySettings.DefaultBandColor;
        float m_bandTopGradRatio = 0.20f;
        Color m_bandTextColor = StorySettings.DefaultBandTextColor;
        float m_bandBodyFontSize = 48f;
        float m_bandOutlineWidth = 0.30f;
        float m_bandSideMarginRatio = 0.10f;
        float m_bandSpeakerLineHeight = 3f;
        float m_bandFadeSeconds = 0.15f;
        bool m_bandShowPortrait;
        Color m_narrationTextColor = StorySettings.DefaultNarrationColor;
        class ChoiceButton
        {
            public RectTransform Rect;
            public CanvasGroup Group;
            public Image Shadow;
            public Image Bg;
            public Image Sheen;
            public Image Border;
            public Image AccentBar;
            public Image Arrow;
            public RectTransform ArrowRect;
            public TextMeshProUGUI Label;
            public TextMeshProUGUI SubmitBadge;
            public Vector2 BasePos;
            public float Focus;
        }

        RectTransform m_choiceRoot;
        CanvasGroup m_choiceGroup;
        GameObject m_choiceBackdrop;
        CanvasGroup m_choiceBackdropGroup;
        readonly List<ChoiceButton> m_choiceButtons = new List<ChoiceButton>();
        Texture2D m_choiceCardTex, m_choiceBorderTex, m_choiceSheenTex, m_choiceArrowTex, m_choiceVignetteTex;
        Sprite m_choiceCardSprite, m_choiceBorderSprite, m_choiceSheenSprite, m_choiceArrowSprite, m_choiceVignetteSprite;
        Color m_choiceAccentColor = ChoiceAccentFallback;
        RectTransform m_unlockBanner;
        CanvasGroup m_unlockBannerGroup;
        TextMeshProUGUI m_unlockBannerText;
        Coroutine m_unlockBannerRoutine;
        RectTransform m_chainToastPanel;
        CanvasGroup m_chainToastGroup;
        TextMeshProUGUI m_chainToastText;
        Coroutine m_chainToastRoutine;
        GameObject m_darkCardRoot;
        CanvasGroup m_darkCardGroup;
        CanvasGroup m_darkCardTextGroup;
        TextMeshProUGUI m_darkCardText;
        RectTransform m_matchCardPanel;
        CanvasGroup m_matchCardGroup;
        TextMeshProUGUI m_matchCardTitle, m_matchCardSub;
        bool m_skipped;
        bool m_smallShowing;
        bool m_bigShowing;
        bool m_choiceShowing;
        readonly List<string> m_bigPages = new List<string>();
        // いま出している小窓のコルーチン。新しい小窓が来たら止めて、すぐ切り替える
        Coroutine m_smallRoutine;
        // 同じ上部タグを条件継続で連打しないための再表示クールダウン（10秒）
        readonly Dictionary<string, float> m_smallLastShownAt = new Dictionary<string, float>();
        const float SmallTagRepeatCooldownSeconds = 10f;

        // 2択の選択中か（マウスカーソル表示の判定などに使う）
        public static bool IsChoiceActive { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStaticState() => IsChoiceActive = false;

        // 大きいウィンドウ・小さいウィンドウ・選択肢・新聞のどれかが出ているか
        public bool IsShowing => m_bigShowing || m_smallShowing || m_choiceShowing;

        // 直前の会話で B（スキップ）が押されたか。エピローグのように「Bで残りを飛ばす」場面で使う
        public bool WasSkipped => m_skipped;

        // 直前の2択で選ばれた結果（未選択なら null）。セーブには書かず、呼び出し元の分岐判定に使う
        public StoryChoiceResult? LastChoiceResult { get; private set; }

        // 1行を表示し始めた（話者ID。ト書きは空）。会話中にカメラを話者へ寄せる演出用
        public event Action<string> LineStarted;
        // 1行を表示し始めた（行データ全体。ショットIDなどを使ったカメラ切り替え用）
        public event Action<StoryLine> StoryLineStarted;
        // 1行の文字送りが完了した（timing="end" の演出キュー発火用）
        public event Action<StoryLine> StoryLineTextCompleted;
        // Bスキップで会話を飛ばした（演出キューのキャンセル・暗転整合用）
        public event Action DialogueSkipped;
        // 2択の選択肢を決定した（最終章のエンディング分岐などで使用）
        public event Action<StoryChoiceResult> ChoiceSelected;

        // 操作バナーを目立たせる（連鎖の詰まり防止）
        bool m_objectiveEmphasis;

        // 会話の入力を最後に受け取ったフレーム。
        // MenuInput は「このフレームで押されたか」を返すので、同じフレームで2回見ると
        // A を1回押しただけで「全文表示」と「次へ」や、次の行の分まで進んでしまう（1行おきに台詞が抜けていた）。
        // 1回の押下は1回の操作にだけ使う。
        int m_inputFrame = -1;

        bool InputFree => Time.frameCount != m_inputFrame;
        void ConsumeInput() => m_inputFrame = Time.frameCount;

        // A／Enter／クリック（このフレームでまだ使っていない押下だけ）
        bool AdvancePressed()
        {
            if (!InputFree) return false;
            if (!(MenuInput.Submit() || MenuInput.AnyClick())) return false;
            ConsumeInput();
            return true;
        }

        // B／Esc（このフレームでまだ使っていない押下だけ）
        bool SkipPressed()
        {
            if (!InputFree) return false;
            if (!MenuInput.Cancel()) return false;
            ConsumeInput();
            return true;
        }

        //========================================
        // 作る
        //========================================

        public static DialogueRunner Create()
        {
            var go = new GameObject("StoryDialogue");
            var runner = go.AddComponent<DialogueRunner>();
            runner.Build();
            return runner;
        }

        void OnDestroy()
        {
            if (m_choiceShowing) IsChoiceActive = false;
            if (m_root != null)
            {
                m_root.gameObject.SetActive(false);
                Destroy(m_root.gameObject);
                m_root = null;
            }
            if (m_bandGradSprite != null) { Destroy(m_bandGradSprite); m_bandGradSprite = null; }
            if (m_bandGradTex != null) { Destroy(m_bandGradTex); m_bandGradTex = null; }
            if (m_bandTextMat != null) { Destroy(m_bandTextMat); m_bandTextMat = null; }
            if (m_newsHeadlineMat != null) { Destroy(m_newsHeadlineMat); m_newsHeadlineMat = null; }
            if (m_newsSubMat != null) { Destroy(m_newsSubMat); m_newsSubMat = null; }
            if (m_newsBodyPrintMat != null) { Destroy(m_newsBodyPrintMat); m_newsBodyPrintMat = null; }
            if (m_newsPhotoMat != null) { Destroy(m_newsPhotoMat); m_newsPhotoMat = null; }
            if (m_newsAccentSprite != null) { Destroy(m_newsAccentSprite); m_newsAccentSprite = null; }
            if (m_newsAccentTex != null) { Destroy(m_newsAccentTex); m_newsAccentTex = null; }
            if (m_newsSoftRectSprite != null) { Destroy(m_newsSoftRectSprite); m_newsSoftRectSprite = null; }
            if (m_newsSoftRectTex != null) { Destroy(m_newsSoftRectTex); m_newsSoftRectTex = null; }
            if (m_newsSoftLineSprite != null) { Destroy(m_newsSoftLineSprite); m_newsSoftLineSprite = null; }
            if (m_newsSoftLineTex != null) { Destroy(m_newsSoftLineTex); m_newsSoftLineTex = null; }
            if (m_newsSoftBarSprite != null) { Destroy(m_newsSoftBarSprite); m_newsSoftBarSprite = null; }
            if (m_newsSoftBarTex != null) { Destroy(m_newsSoftBarTex); m_newsSoftBarTex = null; }
            if (m_newsSoftBorderSprite != null) { Destroy(m_newsSoftBorderSprite); m_newsSoftBorderSprite = null; }
            if (m_newsSoftBorderTex != null) { Destroy(m_newsSoftBorderTex); m_newsSoftBorderTex = null; }
            if (m_newsSoftShadowSprite != null) { Destroy(m_newsSoftShadowSprite); m_newsSoftShadowSprite = null; }
            if (m_newsSoftShadowTex != null) { Destroy(m_newsSoftShadowTex); m_newsSoftShadowTex = null; }
            if (m_choiceCardSprite != null) { Destroy(m_choiceCardSprite); m_choiceCardSprite = null; }
            if (m_choiceCardTex != null) { Destroy(m_choiceCardTex); m_choiceCardTex = null; }
            if (m_choiceBorderSprite != null) { Destroy(m_choiceBorderSprite); m_choiceBorderSprite = null; }
            if (m_choiceBorderTex != null) { Destroy(m_choiceBorderTex); m_choiceBorderTex = null; }
            if (m_choiceSheenSprite != null) { Destroy(m_choiceSheenSprite); m_choiceSheenSprite = null; }
            if (m_choiceSheenTex != null) { Destroy(m_choiceSheenTex); m_choiceSheenTex = null; }
            if (m_choiceArrowSprite != null) { Destroy(m_choiceArrowSprite); m_choiceArrowSprite = null; }
            if (m_choiceArrowTex != null) { Destroy(m_choiceArrowTex); m_choiceArrowTex = null; }
            if (m_choiceVignetteSprite != null) { Destroy(m_choiceVignetteSprite); m_choiceVignetteSprite = null; }
            if (m_choiceVignetteTex != null) { Destroy(m_choiceVignetteTex); m_choiceVignetteTex = null; }
            if (m_newsPhotoRt != null) { StoryNewspaperPhoto.Release(m_newsPhotoRt); m_newsPhotoRt = null; }
        }

        // 進行中のUI（新聞・会話・暗幕）を即座に非表示にする（シーンを跨がない終了時用）
        public void HideAllImmediate()
        {
            m_bigShowing = false;
            m_smallShowing = false;
            m_choiceShowing = false;
            IsChoiceActive = false;
            if (m_newsPanel != null) m_newsPanel.gameObject.SetActive(false);
            if (m_newsGroup != null) m_newsGroup.alpha = 0f;
            if (m_bigPanel != null) m_bigPanel.gameObject.SetActive(false);
            if (m_bigGroup != null) m_bigGroup.alpha = 0f;
            if (m_choiceBackdrop != null) m_choiceBackdrop.SetActive(false);
            if (m_choiceBackdropGroup != null) m_choiceBackdropGroup.alpha = 0f;
            if (m_choiceRoot != null) m_choiceRoot.gameObject.SetActive(false);
            if (m_choiceGroup != null) m_choiceGroup.alpha = 0f;
            if (m_smallPanel != null) m_smallPanel.gameObject.SetActive(false);
            if (m_gaugeHintPanel != null) m_gaugeHintPanel.gameObject.SetActive(false);
            if (m_gaugeHintGroup != null) m_gaugeHintGroup.alpha = 0f;
            if (m_victoryPanel != null) m_victoryPanel.gameObject.SetActive(false);
            if (m_victoryGroup != null) m_victoryGroup.alpha = 0f;
            if (m_hintGroup != null)
            {
                m_hintGroup.alpha = 0f;
                m_hintGroup.gameObject.SetActive(false);
            }
            if (m_dim != null)
            {
                var c = m_dim.color;
                c.a = 0f;
                m_dim.color = c;
            }
            if (m_root != null) m_root.gameObject.SetActive(false);
        }

        void Build()
        {
            if (m_root != null) return;
            m_font = PresentationSettings.DefaultFont;

            // 調整値（StorySettings があればそちらを使う）
            var settings = StorySettings.Instance;
            if (settings != null)
            {
                m_charsPerSecond = settings.CharsPerSecond;
                m_smallSeconds = settings.SmallSeconds;
                m_dimAlpha = settings.DimAlpha;
                m_bandHeightRatio = settings.BandHeightRatio;
                m_bandColor = settings.BandColor;
                m_bandTopGradRatio = settings.BandTopGradientRatio;
                m_bandTextColor = settings.BandTextColor;
                m_bandBodyFontSize = settings.BandBodyFontSize;
                m_bandOutlineWidth = settings.BandOutlineWidth;
                m_bandSideMarginRatio = settings.BandSideMarginRatio;
                m_bandSpeakerLineHeight = settings.BandSpeakerLineHeight;
                m_bandFadeSeconds = settings.BandFadeSeconds;
                m_bandShowPortrait = settings.BandShowPortrait;
                m_narrationTextColor = settings.DefaultSpeakerColor;
            }

            // TMP Mobile/Distance Field は OUTLINE_ON を明示有効化したマテリアルでないと黒縁が描画されないため共通生成する
            m_bandTextMat = CreateBandTextMaterial(m_font, Mathf.Clamp(Mathf.Max(0.28f, m_bandOutlineWidth), 0f, 0.4f));

            var canvas = ToyKit.CreateOverlayCanvas("StoryUI", 60);
            m_root = canvas;

            // 背景を暗くする膜（新聞表示時などに使用。通常の帯会話では背景を見せるため使わない）
            var dim = ToyKit.UIImage("Dim", m_root, new Color(0.04f, 0.02f, 0.01f, 0f));
            ToyKit.Stretch(dim);
            m_dim = dim.GetComponent<Image>();

            BuildBig();
            BuildChoice();
            BuildSmall();
            BuildGaugeHint();
            BuildVictoryBanner();
            BuildNews();
            BuildObjective();
            BuildKo();
            BuildUnlockBanner();
            BuildChainToast();
            BuildDarkCard();
            BuildMatchCard();

            // 右下の送りボタン案内（帯の右下内側に収める控えめな白文字。角丸プレートは廃止）
            float hintMarginX = Mathf.Max(28f, 1920f * m_bandSideMarginRatio * 0.35f);
            var hintGo = new GameObject("HintWrap", typeof(RectTransform), typeof(CanvasGroup));
            hintGo.transform.SetParent(m_root, false);
            var hintRect = (RectTransform)hintGo.transform;
            hintRect.anchorMin = hintRect.anchorMax = new Vector2(1f, 0f);
            hintRect.pivot = new Vector2(1f, 0f);
            hintRect.anchoredPosition = new Vector2(-hintMarginX, 10f);
            hintRect.sizeDelta = new Vector2(460f, 34f);
            m_hintPlate = hintRect;
            m_hintGroup = hintGo.GetComponent<CanvasGroup>();
            m_hint = ToyKit.UIText("Hint", hintRect, m_font, "", 22f, new Color(1f, 1f, 1f, 0.88f));
            ApplyBandTextOutline(m_hint);
            var hintShadow = m_hint.gameObject.AddComponent<Shadow>();
            hintShadow.effectColor = new Color(0f, 0f, 0f, 0.82f);
            hintShadow.effectDistance = new Vector2(1.5f, -1.5f);
            ToyKit.Stretch(m_hint.rectTransform);
            m_hint.alignment = TextAlignmentOptions.Right;
            m_hint.textWrappingMode = TextWrappingModes.NoWrap;
            UpdateHint(HintText);
            m_hintGroup.alpha = 0f;
            hintGo.SetActive(false);
        }

        // 対戦中に「いま何をすればいいか」を上に出す帯（キャラ名タグなしのミッション表示）
        void BuildObjective()
        {
            var plate = ToyKit.UIRounded("Objective", m_root, new Color(0.07f, 0.05f, 0.04f, 0.92f), 24f);
            plate.pivot = new Vector2(0.5f, 1f);
            ToyKit.Anchor(plate, new Vector2(0.5f, 1f), new Vector2(0f, -26f), new Vector2(1180f, 88f));
            plate.gameObject.AddComponent<Outline>().effectColor = new Color(1f, 0.82f, 0.25f, 0.9f);
            m_objectivePanel = plate;
            m_objectiveGroup = plate.gameObject.AddComponent<CanvasGroup>();

            m_objectiveText = ToyKit.UIText("Text", plate, m_font, "", 32f, Color.white);
            ApplyBandTextOutline(m_objectiveText);
            m_objectiveText.alignment = TextAlignmentOptions.Center;
            m_objectiveText.textWrappingMode = TextWrappingModes.Normal;
            m_objectiveText.enableAutoSizing = true;
            m_objectiveText.fontSizeMin = 20f;
            m_objectiveText.fontSizeMax = 32f;
            var textRect = m_objectiveText.rectTransform;
            textRect.anchorMin = textRect.anchorMax = new Vector2(0.5f, 0.5f);
            textRect.pivot = new Vector2(0.5f, 0.5f);
            textRect.anchoredPosition = Vector2.zero;
            textRect.sizeDelta = new Vector2(1110f, 70f);

            m_objectiveGroup.alpha = 0f;
            plate.gameObject.SetActive(false);
        }

        // やられたときの赤い閃光と大きな文字（ストックが残っているときだけ）
        void BuildKo()
        {
            var dim = ToyKit.UIImage("KoDim", m_root, new Color(0.55f, 0.04f, 0.03f, 0f));
            ToyKit.Stretch(dim);
            m_koDim = dim.GetComponent<Image>();

            m_koPanel = new GameObject("KoText", typeof(RectTransform)).GetComponent<RectTransform>();
            m_koPanel.SetParent(m_root, false);
            ToyKit.Anchor(m_koPanel, new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1400f, 320f));
            m_koGroup = m_koPanel.gameObject.AddComponent<CanvasGroup>();

            m_koMain = ToyKit.UIText("Main", m_koPanel, m_font, "やられた！", 130f, Color.white);
            m_koMain.fontStyle = FontStyles.Bold;
            m_koMain.outlineWidth = 0.22f;
            m_koMain.outlineColor = new Color32(20, 8, 6, 255);
            ToyKit.Anchor(m_koMain.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 40f), new Vector2(1400f, 190f));

            m_koSub = ToyKit.UIText("Sub", m_koPanel, m_font, "", 40f, new Color(1f, 0.92f, 0.7f));
            m_koSub.outlineWidth = 0.15f;
            m_koSub.outlineColor = new Color32(20, 8, 6, 255);
            ToyKit.Anchor(m_koSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -90f), new Vector2(1400f, 60f));

            m_koGroup.alpha = 0f;
            m_koPanel.gameObject.SetActive(false);
        }

        // キャラ解放などの画面表示バナー（例：「だるきんぐが使えるようになった！」）
        void BuildUnlockBanner()
        {
            var panel = ToyKit.UIRounded("UnlockBanner", m_root, new Color(0.14f, 0.08f, 0.22f, 0.96f), 26f);
            ToyKit.Anchor(panel, new Vector2(0.5f, 0.5f), new Vector2(0f, 180f), new Vector2(1140f, 126f));
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(1f, 0.84f, 0.26f, 1f);
            outline.effectDistance = new Vector2(4f, -4f);
            m_unlockBanner = panel;
            m_unlockBannerGroup = panel.gameObject.AddComponent<CanvasGroup>();
            m_unlockBannerGroup.blocksRaycasts = false;
            m_unlockBannerGroup.interactable = false;

            m_unlockBannerText = ToyKit.UIText("Text", panel, m_font, "", 44f, new Color(1f, 0.95f, 0.78f));
            m_unlockBannerText.fontStyle = FontStyles.Bold;
            m_unlockBannerText.enableAutoSizing = true;
            m_unlockBannerText.fontSizeMin = 24f;
            m_unlockBannerText.fontSizeMax = 44f;
            ToyKit.Stretch(m_unlockBannerText.rectTransform);
            m_unlockBannerText.rectTransform.offsetMin = new Vector2(30f, 10f);
            m_unlockBannerText.rectTransform.offsetMax = new Vector2(-30f, -10f);

            m_unlockBannerGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        // バッドエンド用の黒背景白文字画面表示（例：「アメイジングだるま落としは、終わった」）
        void BuildDarkCard()
        {
            var bg = ToyKit.UIImage("DarkCard", m_root, Color.black);
            ToyKit.Stretch(bg);
            m_darkCardRoot = bg.gameObject;
            m_darkCardGroup = m_darkCardRoot.AddComponent<CanvasGroup>();
            m_darkCardGroup.blocksRaycasts = false;
            m_darkCardGroup.interactable = false;

            var textGo = new GameObject("DarkCardTextWrap", typeof(RectTransform)).GetComponent<RectTransform>();
            textGo.SetParent(bg, false);
            ToyKit.Stretch(textGo);
            m_darkCardTextGroup = textGo.gameObject.AddComponent<CanvasGroup>();
            m_darkCardText = ToyKit.UIText("Text", textGo, m_font, "", 56f, Color.white);
            m_darkCardText.fontStyle = FontStyles.Bold;
            m_darkCardText.enableAutoSizing = true;
            m_darkCardText.fontSizeMin = 28f;
            m_darkCardText.fontSizeMax = 56f;
            ToyKit.Anchor(m_darkCardText.rectTransform, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(1500f, 220f));

            m_darkCardGroup.alpha = 0f;
            m_darkCardTextGroup.alpha = 0f;
            m_darkCardRoot.SetActive(false);
        }

        // 会話（前）から練習試合へ入る直前のタイトルカード（例：「七転高校 練習試合」）
        void BuildMatchCard()
        {
            var panel = ToyKit.UIImage("MatchCard", m_root, new Color(0.05f, 0.04f, 0.06f, 0.88f));
            panel.anchorMin = new Vector2(0f, 0.5f);
            panel.anchorMax = new Vector2(1f, 0.5f);
            panel.pivot = new Vector2(0.5f, 0.5f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(0f, 200f);
            m_matchCardPanel = panel;
            m_matchCardGroup = panel.gameObject.AddComponent<CanvasGroup>();
            m_matchCardGroup.blocksRaycasts = false;
            m_matchCardGroup.interactable = false;

            var topLine = ToyKit.UIImage("TopLine", panel, new Color(0.92f, 0.28f, 0.22f, 0.95f));
            topLine.anchorMin = new Vector2(0.22f, 1f);
            topLine.anchorMax = new Vector2(0.78f, 1f);
            topLine.pivot = new Vector2(0.5f, 1f);
            topLine.anchoredPosition = Vector2.zero;
            topLine.sizeDelta = new Vector2(0f, 4f);

            var bottomLine = ToyKit.UIImage("BottomLine", panel, new Color(0.92f, 0.28f, 0.22f, 0.95f));
            bottomLine.anchorMin = new Vector2(0.22f, 0f);
            bottomLine.anchorMax = new Vector2(0.78f, 0f);
            bottomLine.pivot = new Vector2(0.5f, 0f);
            bottomLine.anchoredPosition = Vector2.zero;
            bottomLine.sizeDelta = new Vector2(0f, 4f);

            m_matchCardTitle = ToyKit.UIText("Title", panel, m_font, "", 64f, Color.white);
            m_matchCardTitle.fontStyle = FontStyles.Bold;
            m_matchCardTitle.outlineWidth = 0.20f;
            m_matchCardTitle.outlineColor = new Color32(10, 6, 4, 240);
            m_matchCardTitle.enableAutoSizing = true;
            m_matchCardTitle.fontSizeMin = 34f;
            m_matchCardTitle.fontSizeMax = 64f;
            ToyKit.Anchor(m_matchCardTitle.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 16f), new Vector2(1400f, 84f));

            m_matchCardSub = ToyKit.UIText("Sub", panel, m_font, "", 28f, new Color(1f, 0.86f, 0.52f, 1f));
            m_matchCardSub.fontStyle = FontStyles.Bold;
            m_matchCardSub.outlineWidth = 0.14f;
            m_matchCardSub.outlineColor = new Color32(10, 6, 4, 220);
            ToyKit.Anchor(m_matchCardSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -44f), new Vector2(1200f, 42f));

            m_matchCardGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        static Material CreateBandTextMaterial(TMP_FontAsset font, float outlineWidth)
        {
            if (font == null || font.material == null) return null;
            var mat = new Material(font.material) { name = "StoryBandTextOutline" };
            mat.SetColor(ShaderUtilities.ID_FaceColor, Color.white);
            mat.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.02f, 0.02f, 0.04f, 1f));
            mat.SetFloat(ShaderUtilities.ID_OutlineWidth, outlineWidth);
            mat.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0.02f);
            mat.EnableKeyword("OUTLINE_ON");
            mat.EnableKeyword("UNDERLAY_ON");
            mat.SetColor(ShaderUtilities.ID_UnderlayColor, new Color(0f, 0f, 0f, 0.92f));
            mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetX, 0.45f);
            mat.SetFloat(ShaderUtilities.ID_UnderlayOffsetY, -0.45f);
            mat.SetFloat(ShaderUtilities.ID_UnderlayDilate, 0.40f);
            mat.SetFloat(ShaderUtilities.ID_UnderlaySoftness, 0.25f);
            return mat;
        }

        void ApplyBandTextOutline(TextMeshProUGUI text)
        {
            if (text == null) return;
            text.extraPadding = true;
            if (m_bandTextMat != null)
            {
                text.fontSharedMaterial = m_bandTextMat;
            }
            else
            {
                text.outlineWidth = Mathf.Clamp(Mathf.Max(0.28f, m_bandOutlineWidth), 0f, 0.4f);
                text.outlineColor = new Color32(5, 5, 10, 245);
            }
            text.UpdateMeshPadding();
        }

        Sprite CreateBandGradientSprite(float topGradientRatio)
        {
            const int height = 64;
            m_bandGradTex = new Texture2D(1, height, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryDialogueBandGrad"
            };
            float gradStart = 1f - Mathf.Clamp(topGradientRatio, 0f, 0.5f);
            var px = new Color[height];
            for (int y = 0; y < height; y++)
            {
                float v = (y + 0.5f) / height;
                float a;
                if (topGradientRatio <= 0.001f || v <= gradStart)
                {
                    a = 1f;
                }
                else
                {
                    float u = Mathf.Clamp01((v - gradStart) / topGradientRatio);
                    a = 1f - Mathf.SmoothStep(0f, 1f, u);
                }
                px[y] = new Color(1f, 1f, 1f, a);
            }
            m_bandGradTex.SetPixels(px);
            m_bandGradTex.Apply();
            m_bandGradSprite = Sprite.Create(m_bandGradTex, new Rect(0f, 0f, 1f, height), new Vector2(0.5f, 0.5f), 100f);
            return m_bandGradSprite;
        }

        void BuildBig()
        {
            float bandH = 1080f * m_bandHeightRatio;
            float gradH = bandH * m_bandTopGradRatio;
            float sideMargin = 1920f * m_bandSideMarginRatio;

            // 画面下端に接する横全幅の暗い半透明の帯（上端約20%が柔らかいグラデーション）
            var panelGo = new GameObject("Big", typeof(RectTransform), typeof(Image), typeof(CanvasGroup));
            panelGo.transform.SetParent(m_root, false);
            var panel = (RectTransform)panelGo.transform;
            panel.anchorMin = new Vector2(0f, 0f);
            panel.anchorMax = new Vector2(1f, 0f);
            panel.pivot = new Vector2(0.5f, 0f);
            panel.anchoredPosition = Vector2.zero;
            panel.sizeDelta = new Vector2(0f, bandH);

            var bandImg = panelGo.GetComponent<Image>();
            bandImg.sprite = CreateBandGradientSprite(m_bandTopGradRatio);
            bandImg.type = Image.Type.Simple;
            // 明るい背景でも白文字が埋もれないよう、帯の不透明度を最低 0.78 以上に保つ
            var bandCol = m_bandColor;
            bandCol.a = Mathf.Max(0.78f, bandCol.a);
            bandImg.color = bandCol;
            bandImg.raycastTarget = false;

            m_bigPanel = panel;
            m_bigGroup = panelGo.GetComponent<CanvasGroup>();

            // 顔アイコン（将来用フラグ m_bandShowPortrait が ON のときのみ表示。既定は OFF で非表示）
            var portrait = ToyKit.UIRounded("Portrait", panel, Color.white, 999f);
            float portraitSize = Mathf.Clamp(bandH - gradH - 26f, 84f, 136f);
            portrait.anchorMin = portrait.anchorMax = new Vector2(0f, 0.5f);
            portrait.pivot = new Vector2(0f, 0.5f);
            portrait.anchoredPosition = new Vector2(sideMargin, -gradH * 0.35f);
            portrait.sizeDelta = new Vector2(portraitSize, portraitSize);
            var portraitOutline = portrait.gameObject.AddComponent<Outline>();
            portraitOutline.effectColor = new Color(0f, 0f, 0f, 0.75f);
            portraitOutline.effectDistance = new Vector2(2f, -2f);
            m_portrait = portrait.GetComponent<Image>();
            portrait.gameObject.AddComponent<Mask>().showMaskGraphic = true;
            var face = ToyKit.UIImage("Face", portrait, Color.white);
            ToyKit.Stretch(face);
            face.offsetMin = new Vector2(4f, 4f);
            face.offsetMax = new Vector2(-4f, -4f);
            m_portraitFace = face.GetComponent<Image>();
            m_portraitFace.preserveAspect = true;
            m_portraitFace.enabled = false;
            portrait.gameObject.SetActive(false);

            // 話者名（帯の上端に近接配置。文字は生成り＋黒縁、下に話者色の細いライン）
            var headerGo = new GameObject("SpeakerHeader", typeof(RectTransform));
            headerGo.transform.SetParent(panel, false);
            var plate = (RectTransform)headerGo.transform;
            plate.anchorMin = plate.anchorMax = new Vector2(0f, 1f);
            plate.pivot = new Vector2(0f, 0f);
            plate.anchoredPosition = new Vector2(sideMargin, 2f);
            plate.sizeDelta = new Vector2(640f, 52f);
            m_bigPlate = plate;

            m_bigName = ToyKit.UIText("Name", plate, m_font, "", 36f, m_bandTextColor);
            m_bigName.alignment = TextAlignmentOptions.BottomLeft;
            m_bigName.fontStyle = FontStyles.Bold;
            m_bigName.textWrappingMode = TextWrappingModes.NoWrap;
            ApplyBandTextOutline(m_bigName);
            var nameShadow = m_bigName.gameObject.AddComponent<Shadow>();
            nameShadow.effectColor = new Color(0f, 0f, 0f, 0.88f);
            nameShadow.effectDistance = new Vector2(2f, -2f);
            var nameRect = m_bigName.rectTransform;
            nameRect.anchorMin = nameRect.anchorMax = new Vector2(0f, 0f);
            nameRect.pivot = new Vector2(0f, 0f);
            nameRect.anchoredPosition = new Vector2(0f, m_bandSpeakerLineHeight + 5f);
            nameRect.sizeDelta = new Vector2(640f, 44f);

            var lineRect = ToyKit.UIImage("SpeakerLine", plate, m_narrationTextColor);
            lineRect.anchorMin = lineRect.anchorMax = new Vector2(0f, 0f);
            lineRect.pivot = new Vector2(0f, 0f);
            lineRect.anchoredPosition = Vector2.zero;
            lineRect.sizeDelta = new Vector2(180f, m_bandSpeakerLineHeight);
            var lineOutline = lineRect.gameObject.AddComponent<Outline>();
            lineOutline.effectColor = new Color(0f, 0f, 0f, 0.85f);
            lineOutline.effectDistance = new Vector2(1.5f, -1.5f);
            m_speakerLineRect = lineRect;
            m_speakerLine = lineRect.GetComponent<Image>();

            // 本文（生成り・黒アウトライン＋影・固定文字サイズ・最大2行収容／超過時は自動ページ送り）
            m_bigText = ToyKit.UIText("Text", panel, m_font, "", m_bandBodyFontSize, m_bandTextColor);
            m_bigText.alignment = TextAlignmentOptions.TopLeft;
            m_bigText.textWrappingMode = TextWrappingModes.Normal;
            m_bigText.enableAutoSizing = false;
            m_bigText.lineSpacing = 8f;
            ApplyBandTextOutline(m_bigText);
            var bodyShadow = m_bigText.gameObject.AddComponent<Shadow>();
            bodyShadow.effectColor = new Color(0f, 0f, 0f, 0.86f);
            bodyShadow.effectDistance = new Vector2(2f, -2f);
            ApplyBandContentRect(showPortrait: false);

            m_bigGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        void ApplyBandContentRect(bool showPortrait)
        {
            if (m_bigPanel == null || m_bigText == null) return;
            float bandH = 1080f * m_bandHeightRatio;
            float gradH = bandH * m_bandTopGradRatio;
            float sideMargin = 1920f * m_bandSideMarginRatio;
            float portraitOffset = 0f;
            if (showPortrait && m_portrait != null)
            {
                portraitOffset = m_portrait.rectTransform.sizeDelta.x + 28f;
            }
            float left = sideMargin + portraitOffset;
            float topPad = Mathf.Max(14f, gradH * 0.58f);
            float bottomPad = 36f; // 右下ヒント行と被らない余白

            if (m_bigPlate != null)
            {
                m_bigPlate.anchoredPosition = new Vector2(left, 6f);
            }
            var textRect = m_bigText.rectTransform;
            textRect.anchorMin = new Vector2(0f, 0f);
            textRect.anchorMax = new Vector2(1f, 1f);
            textRect.pivot = new Vector2(0f, 1f);
            textRect.offsetMin = new Vector2(left, bottomPad);
            textRect.offsetMax = new Vector2(-sideMargin, -topPad);
        }

        float BigBodyWidth(bool showPortrait)
        {
            float sideMargin = 1920f * m_bandSideMarginRatio;
            float portraitOffset = (showPortrait && m_portrait != null) ? (m_portrait.rectTransform.sizeDelta.x + 28f) : 0f;
            return Mathf.Max(200f, 1920f - (sideMargin + portraitOffset) - sideMargin);
        }

        void EnsureChoiceSprites()
        {
            if (m_choiceCardSprite != null) return;

            // 9スライス用の端正な角丸カード（極端な楕円にならない控えめな角丸 r=10px）
            const int size = 64;
            const float radius = 10f;
            const float borderPx = 2.2f;
            const float aa = 1.25f;

            m_choiceCardTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryChoiceCard"
            };
            m_choiceBorderTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryChoiceBorder"
            };
            var cardPx = new Color[size * size];
            var borderPxArr = new Color[size * size];
            float half = size * 0.5f;
            float innerHalf = half - radius - 1f;
            for (int y = 0; y < size; y++)
            {
                float py = y + 0.5f - half;
                for (int x = 0; x < size; x++)
                {
                    float px = x + 0.5f - half;
                    float dx = Mathf.Max(Mathf.Abs(px) - innerHalf, 0f);
                    float dy = Mathf.Max(Mathf.Abs(py) - innerHalf, 0f);
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - radius;
                    float fillA = Mathf.Clamp01(0.5f - dist / aa);
                    float innerA = Mathf.Clamp01(0.5f - (dist + borderPx) / aa);
                    float ringA = Mathf.Clamp01(fillA - innerA);
                    int idx = y * size + x;
                    cardPx[idx] = new Color(1f, 1f, 1f, fillA);
                    borderPxArr[idx] = new Color(1f, 1f, 1f, ringA);
                }
            }
            m_choiceCardTex.SetPixels(cardPx);
            m_choiceCardTex.Apply();
            m_choiceBorderTex.SetPixels(borderPxArr);
            m_choiceBorderTex.Apply();

            var sliceBorder = new Vector4(16f, 16f, 16f, 16f);
            m_choiceCardSprite = Sprite.Create(m_choiceCardTex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, sliceBorder);
            m_choiceBorderSprite = Sprite.Create(m_choiceBorderTex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, sliceBorder);

            // 左から右へやわらかく抜けるハイライト帯（選択中のカード内側に重ねる）
            const int sheenW = 128;
            m_choiceSheenTex = new Texture2D(sheenW, 2, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryChoiceSheen"
            };
            var sheenPx = new Color[sheenW * 2];
            for (int x = 0; x < sheenW; x++)
            {
                float u = x / (float)(sheenW - 1);
                float a = Mathf.Pow(1f - u, 1.65f);
                var c = new Color(1f, 1f, 1f, a);
                sheenPx[x] = c;
                sheenPx[sheenW + x] = c;
            }
            m_choiceSheenTex.SetPixels(sheenPx);
            m_choiceSheenTex.Apply();
            m_choiceSheenSprite = Sprite.Create(m_choiceSheenTex, new Rect(0f, 0f, sheenW, 2), new Vector2(0.5f, 0.5f), 100f);

            // フォント依存（豆腐文字化け）をなくすプロシージャル右向き矢尻カーソル
            const int arrowS = 40;
            m_choiceArrowTex = new Texture2D(arrowS, arrowS, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryChoiceArrow"
            };
            var arrowPx = new Color[arrowS * arrowS];
            for (int y = 0; y < arrowS; y++)
            {
                float v = (y + 0.5f) / arrowS * 2f - 1f; // -1..+1
                float av = Mathf.Abs(v);
                for (int x = 0; x < arrowS; x++)
                {
                    float u = (x + 0.5f) / arrowS; // 0..1
                    // 右向きシャープな矢尻（左側にくぼみを持たせた現代的なポインタ形状）
                    float rightEdge = 0.88f - av * 0.72f;
                    float leftEdge = 0.22f - av * 0.14f;
                    float aRight = Mathf.Clamp01((rightEdge - u) * 24f);
                    float aLeft = Mathf.Clamp01((u - leftEdge) * 24f);
                    float aY = Mathf.Clamp01((0.82f - av) * 24f);
                    arrowPx[y * arrowS + x] = new Color(1f, 1f, 1f, aRight * aLeft * aY);
                }
            }
            m_choiceArrowTex.SetPixels(arrowPx);
            m_choiceArrowTex.Apply();
            m_choiceArrowSprite = Sprite.Create(m_choiceArrowTex, new Rect(0f, 0f, arrowS, arrowS), new Vector2(0.5f, 0.5f), 100f);

            // 選択肢表示中に背景を柔らかく落とすビネット暗幕テクスチャ
            const int vigS = 128;
            m_choiceVignetteTex = new Texture2D(vigS, vigS, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "StoryChoiceVignette"
            };
            var vigPx = new Color[vigS * vigS];
            for (int y = 0; y < vigS; y++)
            {
                float ny = (y + 0.5f) / vigS * 2f - 1f;
                for (int x = 0; x < vigS; x++)
                {
                    float nx = (x + 0.5f) / vigS * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx * 0.78f + ny * ny * 0.92f);
                    float edge = Mathf.SmoothStep(0.18f, 1.15f, r);
                    // 中央も薄く落として選択肢の視認性を高め、周辺はしっかり暗める
                    float a = Mathf.Lerp(0.32f, 0.68f, edge);
                    vigPx[y * vigS + x] = new Color(0.02f, 0.02f, 0.05f, a);
                }
            }
            m_choiceVignetteTex.SetPixels(vigPx);
            m_choiceVignetteTex.Apply();
            m_choiceVignetteSprite = Sprite.Create(m_choiceVignetteTex, new Rect(0f, 0f, vigS, vigS), new Vector2(0.5f, 0.5f), 100f);
        }

        void BuildChoice()
        {
            EnsureChoiceSprites();
            var backdrop = ToyKit.UIImage("ChoiceBackdrop", m_root, Color.white, m_choiceVignetteSprite);
            ToyKit.Stretch(backdrop);
            var backdropImg = backdrop.GetComponent<Image>();
            backdropImg.type = Image.Type.Simple;
            backdropImg.raycastTarget = false;
            m_choiceBackdrop = backdrop.gameObject;
            m_choiceBackdropGroup = m_choiceBackdrop.AddComponent<CanvasGroup>();
            m_choiceBackdropGroup.blocksRaycasts = false;
            m_choiceBackdropGroup.interactable = false;
            m_choiceBackdropGroup.alpha = 0f;
            m_choiceBackdrop.SetActive(false);

            float bandH = 1080f * m_bandHeightRatio;
            var root = new GameObject("Choice", typeof(RectTransform)).GetComponent<RectTransform>();
            root.SetParent(m_root, false);
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0f);
            root.pivot = new Vector2(0.5f, 0f);
            root.anchoredPosition = new Vector2(0f, bandH + 86f);
            root.sizeDelta = new Vector2(880f, 180f);
            m_choiceRoot = root;
            m_choiceGroup = root.gameObject.AddComponent<CanvasGroup>();
            m_choiceGroup.alpha = 0f;
            root.gameObject.SetActive(false);
        }

        void EnsureChoiceButtons(int count)
        {
            EnsureChoiceSprites();
            const float itemWidth = 880f;
            const float itemHeight = 80f;
            const float gap = 16f;
            float totalHeight = count > 0 ? count * itemHeight + (count - 1) * gap : itemHeight;
            m_choiceRoot.sizeDelta = new Vector2(itemWidth, totalHeight);

            while (m_choiceButtons.Count < count)
            {
                int i = m_choiceButtons.Count;
                var go = new GameObject("Option" + i, typeof(RectTransform), typeof(CanvasGroup));
                go.transform.SetParent(m_choiceRoot, false);
                var rect = (RectTransform)go.transform;
                rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 1f);
                rect.pivot = new Vector2(0.5f, 1f);
                var group = go.GetComponent<CanvasGroup>();

                // ドロップシャドウ
                var shadowRect = ToyKit.UIImage("Shadow", rect, new Color(0f, 0f, 0f, 0.42f), m_choiceCardSprite);
                var shadowImg = shadowRect.GetComponent<Image>();
                shadowImg.type = Image.Type.Sliced;
                shadowImg.pixelsPerUnitMultiplier = 1f;
                shadowImg.raycastTarget = false;
                ToyKit.Stretch(shadowRect);
                shadowRect.offsetMin = new Vector2(2f, -6f);
                shadowRect.offsetMax = new Vector2(4f, -2f);

                // ダークガラス本体
                var bgRect = ToyKit.UIImage("Bg", rect, ChoiceNormalBg, m_choiceCardSprite);
                var bgImg = bgRect.GetComponent<Image>();
                bgImg.type = Image.Type.Sliced;
                bgImg.pixelsPerUnitMultiplier = 1f;
                bgImg.raycastTarget = false;
                ToyKit.Stretch(bgRect);

                // 選択時の柔らかな横グラデーションハイライト
                var sheenRect = ToyKit.UIImage("Sheen", bgRect, new Color(1f, 0.85f, 0.36f, 0f), m_choiceSheenSprite);
                var sheenImg = sheenRect.GetComponent<Image>();
                sheenImg.type = Image.Type.Simple;
                sheenImg.raycastTarget = false;
                ToyKit.Stretch(sheenRect);
                sheenRect.offsetMin = new Vector2(4f, 3f);
                sheenRect.offsetMax = new Vector2(-4f, -3f);

                // 鮮明な9スライス外枠
                var borderRect = ToyKit.UIImage("Border", rect, ChoiceNormalBorder, m_choiceBorderSprite);
                var borderImg = borderRect.GetComponent<Image>();
                borderImg.type = Image.Type.Sliced;
                borderImg.pixelsPerUnitMultiplier = 1f;
                borderImg.raycastTarget = false;
                ToyKit.Stretch(borderRect);

                // 左側のアクセント縦ライン（話者カラー／選択ハイライト）
                var accentRect = ToyKit.UIImage("AccentBar", rect, new Color(1f, 1f, 1f, 0.22f));
                var accentImg = accentRect.GetComponent<Image>();
                accentImg.raycastTarget = false;
                accentRect.anchorMin = accentRect.anchorMax = new Vector2(0f, 0.5f);
                accentRect.pivot = new Vector2(0f, 0.5f);
                accentRect.anchoredPosition = new Vector2(14f, 0f);
                accentRect.sizeDelta = new Vector2(6f, 46f);

                // 右向きポインタカーソル（プロシージャル画像で文字化けなし）
                var arrowRect = ToyKit.UIImage("Arrow", rect, ChoiceSelectedBorder, m_choiceArrowSprite);
                var arrowImg = arrowRect.GetComponent<Image>();
                arrowImg.type = Image.Type.Simple;
                arrowImg.preserveAspect = true;
                arrowImg.raycastTarget = false;
                arrowRect.anchorMin = arrowRect.anchorMax = new Vector2(0f, 0.5f);
                arrowRect.pivot = new Vector2(0.5f, 0.5f);
                arrowRect.anchoredPosition = new Vector2(44f, 0f);
                arrowRect.sizeDelta = new Vector2(22f, 22f);

                // 本文（会話帯と同じ白文字＋黒アウトライン＋影）
                var label = ToyKit.UIText("Label", rect, m_font, "", 32f, ChoiceNormalText);
                label.alignment = TextAlignmentOptions.Left;
                label.fontStyle = FontStyles.Bold;
                label.textWrappingMode = TextWrappingModes.Normal;
                label.enableAutoSizing = true;
                label.fontSizeMin = 22f;
                label.fontSizeMax = 32f;
                label.raycastTarget = false;
                ApplyBandTextOutline(label);
                var labelShadow = label.gameObject.AddComponent<Shadow>();
                labelShadow.effectColor = new Color(0f, 0f, 0f, 0.85f);
                labelShadow.effectDistance = new Vector2(1.5f, -1.5f);
                var labelRect = label.rectTransform;
                labelRect.anchorMin = labelRect.anchorMax = new Vector2(0f, 0.5f);
                labelRect.pivot = new Vector2(0f, 0.5f);
                labelRect.anchoredPosition = new Vector2(72f, 0f);
                labelRect.sizeDelta = new Vector2(itemWidth - 168f, itemHeight - 16f);

                // 右端の決定ボタン案内（選択中の行だけ表示）
                var badge = ToyKit.UIText("SubmitBadge", rect, m_font, "", 22f, new Color(1f, 0.90f, 0.54f, 0.95f));
                badge.alignment = TextAlignmentOptions.Right;
                badge.textWrappingMode = TextWrappingModes.NoWrap;
                badge.raycastTarget = false;
                ApplyBandTextOutline(badge);
                var badgeRect = badge.rectTransform;
                badgeRect.anchorMin = badgeRect.anchorMax = new Vector2(1f, 0.5f);
                badgeRect.pivot = new Vector2(1f, 0.5f);
                badgeRect.anchoredPosition = new Vector2(-24f, 0f);
                badgeRect.sizeDelta = new Vector2(90f, 40f);
                StoryButtonPrompt.Apply(badge, "{btn:Submit}");

                m_choiceButtons.Add(new ChoiceButton
                {
                    Rect = rect,
                    Group = group,
                    Shadow = shadowImg,
                    Bg = bgImg,
                    Sheen = sheenImg,
                    Border = borderImg,
                    AccentBar = accentImg,
                    Arrow = arrowImg,
                    ArrowRect = arrowRect,
                    Label = label,
                    SubmitBadge = badge,
                });
            }

            for (int i = 0; i < m_choiceButtons.Count; i++)
            {
                bool active = i < count;
                var btn = m_choiceButtons[i];
                btn.Rect.gameObject.SetActive(active);
                if (active)
                {
                    btn.BasePos = new Vector2(0f, -i * (itemHeight + gap));
                    btn.Rect.anchoredPosition = btn.BasePos;
                    btn.Rect.sizeDelta = new Vector2(itemWidth, itemHeight);
                    btn.Rect.localScale = Vector3.one;
                    btn.Group.alpha = 1f;
                    btn.Focus = 0f;
                }
            }
        }

        void UpdateChoiceVisuals(int selectedIndex, int count, float dt = 1f, float time = 0f)
        {
            Color sheenTint = Color.Lerp(m_choiceAccentColor, ChoiceSelectedBorder, 0.45f);
            float blend = dt >= 0.99f ? 1f : 1f - Mathf.Exp(-18f * Mathf.Max(0f, dt));
            for (int i = 0; i < count && i < m_choiceButtons.Count; i++)
            {
                bool selected = i == selectedIndex;
                var btn = m_choiceButtons[i];
                btn.Focus = Mathf.Lerp(btn.Focus, selected ? 1f : 0f, blend);
                float f = btn.Focus;

                btn.Bg.color = Color.Lerp(ChoiceNormalBg, ChoiceSelectedBg, f);
                btn.Border.color = Color.Lerp(ChoiceNormalBorder, ChoiceSelectedBorder, f);
                btn.Sheen.color = new Color(sheenTint.r, sheenTint.g, sheenTint.b, 0.24f * f);
                btn.AccentBar.color = Color.Lerp(new Color(1f, 1f, 1f, 0.22f), m_choiceAccentColor, f);
                btn.AccentBar.rectTransform.sizeDelta = new Vector2(Mathf.Lerp(4f, 7f, f), Mathf.Lerp(38f, 52f, f));
                btn.Label.color = Color.Lerp(ChoiceNormalText, ChoiceSelectedText, f);

                float slideX = 10f * f;
                btn.Rect.anchoredPosition = btn.BasePos + new Vector2(slideX, 0f);
                btn.Rect.localScale = Vector3.one * Mathf.Lerp(1f, 1.025f, f);

                if (btn.Arrow != null)
                {
                    btn.Arrow.enabled = f > 0.05f;
                    float pulse = selected ? Mathf.Sin(time * 6.5f) * 3.5f : 0f;
                    btn.ArrowRect.anchoredPosition = new Vector2(40f + 4f * f + pulse, 0f);
                    btn.Arrow.color = new Color(ChoiceSelectedBorder.r, ChoiceSelectedBorder.g, ChoiceSelectedBorder.b, f);
                }
                if (btn.SubmitBadge != null)
                {
                    btn.SubmitBadge.gameObject.SetActive(selected);
                }
            }
        }

        void UpdateHint(string text)
        {
            if (m_hint == null || m_hintPlate == null) return;
            StoryButtonPrompt.Apply(m_hint, text, RefreshHintLayout);
        }

        void RefreshHintLayout()
        {
            if (m_hint == null || m_hintPlate == null) return;
            m_hint.ForceMeshUpdate();
            m_hintPlate.sizeDelta = new Vector2(Mathf.Clamp(m_hint.preferredWidth + 24f, 220f, 960f), 34f);
        }

        // 対戦中の掛け合いも会話と同じ「下部の暗い半透明の帯」に統合する（白い吹き出し＋顔アイコンは廃止）
        void BuildSmall()
        {
            // 戦闘中の台詞・開始告知は画面上部の視認性の高い1行タグにする（中央ステージや開始位置を隠さない）
            var panel = ToyKit.UIRounded("Small", m_root, new Color(0.03f, 0.04f, 0.08f, 0.92f), 14f);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 1f);
            panel.pivot = new Vector2(0.5f, 1f);
            panel.anchoredPosition = new Vector2(0f, -20f);
            panel.sizeDelta = new Vector2(720f, 62f);
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(1f, 1f, 1f, 0.42f);
            outline.effectDistance = new Vector2(2f, -2f);
            var panelImg = panel.GetComponent<Image>();
            panelImg.raycastTarget = false;

            m_smallPanel = panel;
            m_smallGroup = panel.GetComponent<CanvasGroup>();
            if (m_smallGroup == null) m_smallGroup = panel.gameObject.AddComponent<CanvasGroup>();
            m_smallGroup.blocksRaycasts = false;
            m_smallGroup.interactable = false;

            // 左端の話者カラー縦ライン
            var accentRect = ToyKit.UIImage("SpeakerAccent", panel, m_narrationTextColor);
            accentRect.anchorMin = accentRect.anchorMax = new Vector2(0f, 0.5f);
            accentRect.pivot = new Vector2(0f, 0.5f);
            accentRect.anchoredPosition = new Vector2(16f, 0f);
            accentRect.sizeDelta = new Vector2(7f, 38f);
            accentRect.GetComponent<Image>().raycastTarget = false;
            m_smallSpeakerLineRect = accentRect;
            m_smallSpeakerLine = accentRect.GetComponent<Image>();

            // 話者名（ト書きや「開始！」告知では非表示）
            var headerGo = new GameObject("SpeakerHeader", typeof(RectTransform));
            headerGo.transform.SetParent(panel, false);
            var plate = (RectTransform)headerGo.transform;
            plate.anchorMin = plate.anchorMax = new Vector2(0f, 0.5f);
            plate.pivot = new Vector2(0f, 0.5f);
            plate.anchoredPosition = new Vector2(32f, 0f);
            plate.sizeDelta = new Vector2(160f, 46f);
            m_smallPlate = plate;

            m_smallName = ToyKit.UIText("Name", plate, m_font, "", 28f, m_bandTextColor);
            m_smallName.alignment = TextAlignmentOptions.Left;
            m_smallName.fontStyle = FontStyles.Bold;
            m_smallName.textWrappingMode = TextWrappingModes.NoWrap;
            m_smallName.raycastTarget = false;
            ApplyBandTextOutline(m_smallName);
            ToyKit.Stretch(m_smallName.rectTransform);

            // 1行本文（背景が明るい観客席の上でも読みやすい大きめ文字＋縁取り＋影）
            m_smallText = ToyKit.UIText("Text", panel, m_font, "", 30f, m_bandTextColor);
            m_smallText.alignment = TextAlignmentOptions.Left;
            m_smallText.textWrappingMode = TextWrappingModes.NoWrap;
            m_smallText.enableAutoSizing = true;
            m_smallText.fontSizeMin = 22f;
            m_smallText.fontSizeMax = 30f;
            m_smallText.raycastTarget = false;
            ApplyBandTextOutline(m_smallText);
            var bodyShadow = m_smallText.gameObject.AddComponent<Shadow>();
            bodyShadow.effectColor = new Color(0f, 0f, 0f, 0.92f);
            bodyShadow.effectDistance = new Vector2(2f, -2f);
            var textRect = m_smallText.rectTransform;
            textRect.anchorMin = textRect.anchorMax = new Vector2(0f, 0.5f);
            textRect.pivot = new Vector2(0f, 0.5f);
            textRect.anchoredPosition = new Vector2(32f, 0f);
            textRect.sizeDelta = new Vector2(1280f, 48f);

            m_smallGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        // 連鎖成立時に画面右上へ短く浮かせる「連鎖！」トースト
        void BuildChainToast()
        {
            var panel = ToyKit.UIRounded("ChainToast", m_root, new Color(0.08f, 0.06f, 0.04f, 0.90f), 14f);
            panel.anchorMin = panel.anchorMax = new Vector2(1f, 1f);
            panel.pivot = new Vector2(1f, 1f);
            panel.anchoredPosition = new Vector2(-42f, -24f);
            panel.sizeDelta = new Vector2(240f, 56f);
            var outline = panel.gameObject.AddComponent<Outline>();
            outline.effectColor = new Color(1f, 0.82f, 0.25f, 0.95f);
            outline.effectDistance = new Vector2(2f, -2f);
            panel.GetComponent<Image>().raycastTarget = false;

            m_chainToastPanel = panel;
            m_chainToastGroup = panel.gameObject.AddComponent<CanvasGroup>();
            m_chainToastGroup.blocksRaycasts = false;
            m_chainToastGroup.interactable = false;

            m_chainToastText = ToyKit.UIText("Text", panel, m_font, "連鎖！", 30f, new Color(1f, 0.88f, 0.34f, 1f));
            m_chainToastText.fontStyle = FontStyles.Bold;
            m_chainToastText.alignment = TextAlignmentOptions.Center;
            m_chainToastText.textWrappingMode = TextWrappingModes.NoWrap;
            m_chainToastText.raycastTarget = false;
            ApplyBandTextOutline(m_chainToastText);
            ToyKit.Stretch(m_chainToastText.rectTransform);

            m_chainToastGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        // 必殺技ゲージ付近に出す短い指示文（ゲージ本体に被らないようすぐ上に浮かせる）
        void BuildGaugeHint()
        {
            var panel = ToyKit.UIRounded("GaugeHint", m_root, new Color(0.05f, 0.05f, 0.09f, 0.90f), 16f);
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 0f);
            panel.pivot = new Vector2(0.5f, 0f);
            panel.sizeDelta = new Vector2(540f, 84f);
            panel.gameObject.AddComponent<Outline>().effectColor = new Color(1f, 0.80f, 0.22f, 0.92f);
            m_gaugeHintPanel = panel;
            m_gaugeHintGroup = panel.gameObject.AddComponent<CanvasGroup>();

            m_gaugeHintText = ToyKit.UIText("Text", panel, m_font, "", 24f, m_bandTextColor);
            m_gaugeHintText.alignment = TextAlignmentOptions.Center;
            m_gaugeHintText.textWrappingMode = TextWrappingModes.Normal;
            m_gaugeHintText.enableAutoSizing = true;
            m_gaugeHintText.fontSizeMin = 17f;
            m_gaugeHintText.fontSizeMax = 24f;
            m_gaugeHintText.outlineWidth = 0.14f;
            m_gaugeHintText.outlineColor = new Color32(0, 0, 0, 235);
            ToyKit.Stretch(m_gaugeHintText.rectTransform);
            m_gaugeHintText.rectTransform.offsetMin = new Vector2(18f, 10f);
            m_gaugeHintText.rectTransform.offsetMax = new Vector2(-18f, -10f);

            m_gaugeHintGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        // 勝利時の短い演出バナー（勝者名を大きく表示）
        void BuildVictoryBanner()
        {
            var band = ToyKit.UIImage("VictoryBanner", m_root, new Color(0.04f, 0.04f, 0.07f, 0.78f));
            band.anchorMin = new Vector2(0f, 0.5f);
            band.anchorMax = new Vector2(1f, 0.5f);
            band.pivot = new Vector2(0.5f, 0.5f);
            band.anchoredPosition = new Vector2(0f, 16f);
            band.sizeDelta = new Vector2(0f, 220f);
            m_victoryPanel = band;
            m_victoryGroup = band.gameObject.AddComponent<CanvasGroup>();
            m_victoryGroup.blocksRaycasts = false;

            var accent = ToyKit.UIImage("Accent", band, new Color(0.95f, 0.30f, 0.22f, 1f));
            accent.anchorMin = new Vector2(0f, 0f);
            accent.anchorMax = new Vector2(1f, 0f);
            accent.pivot = new Vector2(0.5f, 0f);
            accent.anchoredPosition = Vector2.zero;
            accent.sizeDelta = new Vector2(0f, 6f);
            m_victoryAccent = accent.GetComponent<Image>();

            m_victorySub = ToyKit.UIText("Sub", band, m_font, "VICTORY!", 34f, new Color(1f, 0.88f, 0.42f, 1f));
            m_victorySub.fontStyle = FontStyles.Bold;
            m_victorySub.outlineWidth = 0.18f;
            m_victorySub.outlineColor = new Color32(10, 6, 4, 255);
            ToyKit.Anchor(m_victorySub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 56f), new Vector2(1400f, 52f));

            m_victoryMain = ToyKit.UIText("Winner", band, m_font, "", 96f, Color.white);
            m_victoryMain.fontStyle = FontStyles.Bold;
            m_victoryMain.outlineWidth = 0.24f;
            m_victoryMain.outlineColor = new Color32(10, 6, 4, 255);
            m_victoryMain.enableAutoSizing = true;
            m_victoryMain.fontSizeMin = 44f;
            m_victoryMain.fontSizeMax = 96f;
            ToyKit.Anchor(m_victoryMain.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -18f), new Vector2(1600f, 130f));

            m_victoryGroup.alpha = 0f;
            band.gameObject.SetActive(false);
        }

        const float NewsWidth = 1340f;
        const float NewsHeight = 860f;
        const float NewsMarginX = 42f;          // 紙面の左右約 3% 余白
        const float NewsMarginY = 26f;          // 紙面の上下約 3% 余白
        const float NewsContentWidth = NewsWidth - NewsMarginX * 2f; // 1256f
        const float NewsPhotoWidth = 744f;      // 下段の約 60%
        const float NewsColumnGap = 26f;
        const float NewsRightX = NewsMarginX + NewsPhotoWidth + NewsColumnGap; // 812f
        const float NewsRightWidth = NewsWidth - NewsMarginX - NewsRightX;     // 486f
        const float NewsBottomY = -(NewsHeight - NewsMarginY - 16f);           // -818f（下罫線の直上）
        const float NewsPhotoBorderInset = 9f; // 外枠3px + 生成りマット4px + 内枠2px
        const float NewsHeadlineFontMax = 88f;
        const float NewsSubheadFontMax = 36f;
        const float NewsBodyFontMax = 30f;

        static Material CreateNewsTextMaterial(TMP_FontAsset font, string name, float faceDilate, float weightBold, Color outlineInk)
        {
            if (font == null || font.material == null) return null;
            var mat = new Material(font.material) { name = name };
            mat.SetFloat(ShaderUtilities.ID_FaceDilate, faceDilate);
            mat.SetFloat(ShaderUtilities.ID_WeightBold, weightBold);
            mat.SetColor(ShaderUtilities.ID_OutlineColor, outlineInk);
            mat.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.015f);
            mat.SetFloat(ShaderUtilities.ID_OutlineSoftness, 0.08f);
            mat.EnableKeyword("OUTLINE_ON");
            return mat;
        }

        void BuildNews()
        {
            EnsureNewsUiSprites();

            // 紙面ルート（回転・ズームはこのルートで行い、影・紙端・二重枠をすべて同一姿勢で滑らかに描く）
            var panelGo = new GameObject("News", typeof(RectTransform), typeof(CanvasGroup));
            panelGo.transform.SetParent(m_root, false);
            var panel = (RectTransform)panelGo.transform;
            ToyKit.Anchor(panel, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(NewsWidth, NewsHeight));
            m_newsPanel = panel;
            m_newsGroup = panelGo.GetComponent<CanvasGroup>();

            // ソフトドロップシャドウ（UI.Shadow の角ばった複製ではなく 9-Slice のぼかし影）
            var shadowRect = ToyKit.UIImage("PaperShadow", panel, new Color(0f, 0f, 0f, 0.54f), m_newsSoftShadowSprite);
            ToyKit.Anchor(shadowRect, new Vector2(0.5f, 0.5f), new Vector2(10f, -12f), new Vector2(NewsWidth + 28f, NewsHeight + 28f));

            // 古紙本体（四辺に 2px 透明パディング＋滑らかな AA 縁を持つ Texture）
            var paperRect = ToyKit.UIImage("Paper", panel, Color.white);
            ToyKit.Stretch(paperRect);
            var paperImg = paperRect.GetComponent<Image>();
            paperImg.sprite = StoryNewspaperPaper.Resolve();
            paperImg.type = Image.Type.Simple;

            // 外周の黒い二重線（Outline コンポーネントの4方向複製を廃止し、9-Slice ソフト枠 Sprite で途切れゼロにする）
            var outerBorderRect = ToyKit.UIImage("PaperOuterBorder", panel, Ink, m_newsSoftBorderSprite);
            ToyKit.Stretch(outerBorderRect);
            outerBorderRect.offsetMin = new Vector2(8f, 8f);
            outerBorderRect.offsetMax = new Vector2(-8f, -8f);
            var outerBorderImg = outerBorderRect.GetComponent<Image>();
            outerBorderImg.pixelsPerUnitMultiplier = 1.5f;
            outerBorderImg.fillCenter = false;

            var innerBorderRect = ToyKit.UIImage("PaperInnerBorder", panel, new Color(Ink.r, Ink.g, Ink.b, 0.80f), m_newsSoftBorderSprite);
            ToyKit.Stretch(innerBorderRect);
            innerBorderRect.offsetMin = new Vector2(14f, 14f);
            innerBorderRect.offsetMax = new Vector2(-14f, -14f);
            var innerBorderImg = innerBorderRect.GetComponent<Image>();
            innerBorderImg.pixelsPerUnitMultiplier = 2.2f;
            innerBorderImg.fillCenter = false;

            // 記事内容のクリップ領域（padding 18px で紙のソフト縁や二重枠を切らずに中身のはみ出しだけ防止する）
            var contentGo = new GameObject("ContentClip", typeof(RectTransform), typeof(RectMask2D));
            contentGo.transform.SetParent(panel, false);
            var contentRoot = (RectTransform)contentGo.transform;
            ToyKit.Stretch(contentRoot);
            contentGo.GetComponent<RectMask2D>().padding = new Vector4(18f, 18f, 18f, 18f);

            // 上部題字エリア（「だるま新聞」を大きく中央に＋ソフトエッジ二重線）
            var topRule = ToyKit.UIImage("TopRule", contentRoot, Ink);
            var topRuleImg = topRule.GetComponent<Image>();
            topRuleImg.sprite = m_newsSoftLineSprite;
            topRuleImg.type = Image.Type.Simple;
            ToyKit.Anchor(topRule, new Vector2(0.5f, 1f), new Vector2(0f, -NewsMarginY), new Vector2(NewsContentWidth, 6.5f));

            // 新聞用 TMP マテリアル（既存フォントを壊さず別マテリアルへわずかな SDF ソフトネスを付与）
            m_newsHeadlineMat = CreateNewsTextMaterial(m_font, "StoryNewspaperHeadline", 0.14f, 0.72f, Ink);
            m_newsSubMat = CreateNewsTextMaterial(m_font, "StoryNewspaperSubArticle", 0.06f, 0.42f, Ink);
            m_newsBodyPrintMat = CreateNewsTextMaterial(m_font, "StoryNewspaperBody", 0.015f, 0.20f, Ink);

            m_newsHeader = ToyKit.UIText("Header", contentRoot, m_font, "だるま新聞", 58f, Ink);
            m_newsHeader.alignment = TextAlignmentOptions.Center;
            m_newsHeader.fontStyle = FontStyles.Bold;
            m_newsHeader.extraPadding = true;
            if (m_newsSubMat != null) m_newsHeader.fontSharedMaterial = m_newsSubMat;
            ToyKit.Anchor(m_newsHeader.rectTransform, new Vector2(0.5f, 1f), new Vector2(0f, -64f), new Vector2(860f, 66f));

            var subRule1 = ToyKit.UIImage("HeaderRuleMain", contentRoot, Ink);
            var subRule1Img = subRule1.GetComponent<Image>();
            subRule1Img.sprite = m_newsSoftLineSprite;
            subRule1Img.type = Image.Type.Simple;
            ToyKit.Anchor(subRule1, new Vector2(0.5f, 1f), new Vector2(0f, -102f), new Vector2(NewsContentWidth, 8f));
            var subRule2 = ToyKit.UIImage("HeaderRuleSub", contentRoot, Ink);
            var subRule2Img = subRule2.GetComponent<Image>();
            subRule2Img.sprite = m_newsSoftLineSprite;
            subRule2Img.type = Image.Type.Simple;
            ToyKit.Anchor(subRule2, new Vector2(0.5f, 1f), new Vector2(0f, -110f), new Vector2(NewsContentWidth, 5f));

            m_newsHeadline = ToyKit.UIText("Headline", contentRoot, m_font, "", NewsHeadlineFontMax, Ink);
            m_newsHeadline.alignment = TextAlignmentOptions.Top;
            m_newsHeadline.fontStyle = FontStyles.Bold;
            m_newsHeadline.textWrappingMode = TextWrappingModes.Normal;
            m_newsHeadline.enableAutoSizing = true;
            m_newsHeadline.fontSizeMin = 34f;
            m_newsHeadline.fontSizeMax = NewsHeadlineFontMax;
            m_newsHeadline.characterSpacing = 0f;
            m_newsHeadline.lineSpacing = -10f;
            m_newsHeadline.extraPadding = true;
            if (m_newsHeadlineMat != null) m_newsHeadline.fontSharedMaterial = m_newsHeadlineMat;
            var headRect = m_newsHeadline.rectTransform;
            headRect.anchorMin = headRect.anchorMax = new Vector2(0f, 1f);
            headRect.pivot = new Vector2(0f, 1f);
            headRect.anchoredPosition = new Vector2(NewsMarginX, -122f);
            headRect.sizeDelta = new Vector2(NewsContentWidth, 200f);
            m_newsHeadlineGroup = m_newsHeadline.gameObject.AddComponent<CanvasGroup>();

            // 小見出し（縦の朱赤アクセント線＋太字。空のときはバーごと非表示）
            var subheadAccent = ToyKit.UIImage("SubheadBar", contentRoot, new Color(0.74f, 0.15f, 0.13f, 0.92f));
            var subBarImg = subheadAccent.GetComponent<Image>();
            subBarImg.sprite = m_newsSoftBarSprite;
            subBarImg.type = Image.Type.Simple;
            subheadAccent.anchorMin = subheadAccent.anchorMax = new Vector2(0f, 1f);
            subheadAccent.pivot = new Vector2(0f, 1f);
            subheadAccent.anchoredPosition = new Vector2(NewsMarginX - 1f, -322f);
            subheadAccent.sizeDelta = new Vector2(11f, 38f);
            m_newsSubheadBar = subheadAccent;
            m_newsSubheadBarGroup = subheadAccent.gameObject.AddComponent<CanvasGroup>();
            m_newsSubheadBar.gameObject.SetActive(false);

            m_newsSubhead = ToyKit.UIText("Subhead", contentRoot, m_font, "", NewsSubheadFontMax, Ink);
            m_newsSubhead.alignment = TextAlignmentOptions.MidlineLeft;
            m_newsSubhead.fontStyle = FontStyles.Bold;
            m_newsSubhead.textWrappingMode = TextWrappingModes.NoWrap;
            m_newsSubhead.enableAutoSizing = true;
            m_newsSubhead.fontSizeMin = 22f;
            m_newsSubhead.fontSizeMax = NewsSubheadFontMax;
            m_newsSubhead.extraPadding = true;
            if (m_newsSubMat != null) m_newsSubhead.fontSharedMaterial = m_newsSubMat;
            var subheadRect = m_newsSubhead.rectTransform;
            subheadRect.anchorMin = subheadRect.anchorMax = new Vector2(0f, 1f);
            subheadRect.pivot = new Vector2(0f, 1f);
            subheadRect.anchoredPosition = new Vector2(NewsMarginX + 18f, -319f);
            subheadRect.sizeDelta = new Vector2(NewsContentWidth - 18f, 44f);
            m_newsSubheadGroup = m_newsSubhead.gameObject.AddComponent<CanvasGroup>();
            m_newsSubhead.gameObject.SetActive(false);

            // 左カラム：写真枠（ソフト影＋ソフトエッジ二重枠＋内側 RectMask2D）
            var frame = new GameObject("PhotoFrame", typeof(RectTransform), typeof(CanvasGroup)).GetComponent<RectTransform>();
            frame.SetParent(contentRoot, false);
            frame.anchorMin = frame.anchorMax = new Vector2(0f, 1f);
            frame.pivot = new Vector2(0f, 1f);
            frame.anchoredPosition = new Vector2(NewsMarginX, -376f);
            frame.sizeDelta = new Vector2(NewsPhotoWidth, 442f);
            m_newsPhotoFrame = frame;
            m_newsImageGroup = frame.GetComponent<CanvasGroup>();

            var photoShadow = ToyKit.UIImage("PhotoShadow", frame, new Color(0f, 0f, 0f, 0.34f), m_newsSoftShadowSprite);
            ToyKit.Stretch(photoShadow);
            photoShadow.offsetMin = new Vector2(-4f, -10f);
            photoShadow.offsetMax = new Vector2(10f, 4f);

            var frameOuterImgRect = ToyKit.UIImage("PhotoOuter", frame, Ink, m_newsSoftRectSprite);
            ToyKit.Stretch(frameOuterImgRect);
            frameOuterImgRect.GetComponent<Image>().pixelsPerUnitMultiplier = 1.6f;

            var matRect = ToyKit.UIImage("PhotoMat", frame, new Color(0.95f, 0.90f, 0.79f, 1f), m_newsSoftRectSprite);
            ToyKit.Stretch(matRect);
            matRect.offsetMin = new Vector2(3f, 3f);
            matRect.offsetMax = new Vector2(-3f, -3f);
            matRect.GetComponent<Image>().pixelsPerUnitMultiplier = 2f;

            // 写真枠の背景は紙に近い暗めのセピア色（画像比率が異なる際の余白用）
            var photoInnerBorderRect = ToyKit.UIImage("PhotoInnerBorder", matRect, new Color(0.32f, 0.28f, 0.23f, 1f), m_newsSoftRectSprite);
            ToyKit.Stretch(photoInnerBorderRect);
            photoInnerBorderRect.offsetMin = new Vector2(4f, 4f);
            photoInnerBorderRect.offsetMax = new Vector2(-4f, -4f);
            photoInnerBorderRect.GetComponent<Image>().pixelsPerUnitMultiplier = 2.4f;

            var clipGo = new GameObject("PhotoClip", typeof(RectTransform), typeof(RectMask2D));
            clipGo.transform.SetParent(photoInnerBorderRect, false);
            var clipRect = (RectTransform)clipGo.transform;
            ToyKit.Stretch(clipRect);
            clipRect.offsetMin = new Vector2(2f, 2f);
            clipRect.offsetMax = new Vector2(-2f, -2f);
            m_newsPhotoClip = clipRect;

            var photoShader = Resources.Load<Shader>("NewspaperPhoto") ?? Shader.Find("Yurube/NewspaperPhoto");
            if (photoShader != null)
            {
                m_newsPhotoMat = new Material(photoShader) { name = "StoryNewspaperPhotoRuntime" };
            }

            var rawGo = new GameObject("PhotoRaw", typeof(RectTransform), typeof(RawImage));
            rawGo.transform.SetParent(clipRect, false);
            var rawRect = (RectTransform)rawGo.transform;
            ToyKit.Stretch(rawRect);
            m_newsPhotoRaw = rawGo.GetComponent<RawImage>();
            m_newsPhotoRaw.raycastTarget = false;
            if (m_newsPhotoMat != null) m_newsPhotoRaw.material = m_newsPhotoMat;

            // 従来の静止画パス（イラスト等そのまま出したいとき用）
            var imgGo = new GameObject("PhotoSprite", typeof(RectTransform), typeof(Image));
            imgGo.transform.SetParent(clipRect, false);
            var imgRect = (RectTransform)imgGo.transform;
            ToyKit.Stretch(imgRect);
            m_newsImage = imgGo.GetComponent<Image>();
            m_newsImage.raycastTarget = false;
            m_newsImage.preserveAspect = true;
            m_newsImage.gameObject.SetActive(false);

            // 赤丸アクセントマーク（指定対象がある写真の上だけに表示）
            EnsureAccentCircleSprite();
            var markGo = new GameObject("PhotoAccentMark", typeof(RectTransform), typeof(Image));
            markGo.transform.SetParent(clipRect, false);
            var markRect = (RectTransform)markGo.transform;
            markRect.anchorMin = markRect.anchorMax = Vector2.zero;
            markRect.pivot = new Vector2(0.5f, 0.5f);
            m_newsAccentMark = markGo.GetComponent<Image>();
            m_newsAccentMark.sprite = m_newsAccentSprite;
            m_newsAccentMark.preserveAspect = true;
            m_newsAccentMark.color = new Color(0.84f, 0.14f, 0.11f, 0.92f);
            m_newsAccentMark.raycastTarget = false;
            markGo.SetActive(false);

            // 写真キャプション（写真内の左下、左揃え・幅は文字に合わせ、最大で写真幅以内・超過時は折り返す）
            var captionBg = ToyKit.UIImage("CaptionBg", clipRect, new Color(0.08f, 0.07f, 0.06f, 0.86f), m_newsSoftRectSprite);
            captionBg.GetComponent<Image>().pixelsPerUnitMultiplier = 2f;
            captionBg.anchorMin = captionBg.anchorMax = new Vector2(0f, 0f);
            captionBg.pivot = new Vector2(0f, 0f);
            captionBg.anchoredPosition = new Vector2(10f, 10f);
            var capHlg = captionBg.gameObject.AddComponent<HorizontalLayoutGroup>();
            capHlg.padding = new RectOffset(14, 14, 6, 6);
            capHlg.childAlignment = TextAnchor.MiddleLeft;
            capHlg.childControlWidth = true;
            capHlg.childControlHeight = true;
            capHlg.childForceExpandWidth = false;
            capHlg.childForceExpandHeight = false;
            var capFitter = captionBg.gameObject.AddComponent<ContentSizeFitter>();
            capFitter.horizontalFit = ContentSizeFitter.FitMode.PreferredSize;
            capFitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            m_newsCaptionBg = captionBg.gameObject;
            m_newsCaptionBgGroup = m_newsCaptionBg.AddComponent<CanvasGroup>();

            m_newsCaption = ToyKit.UIText("Caption", captionBg, m_font, "", 22f, new Color(0.97f, 0.94f, 0.86f, 1f));
            m_newsCaption.alignment = TextAlignmentOptions.Left;
            m_newsCaption.textWrappingMode = TextWrappingModes.Normal;
            m_newsCaption.enableAutoSizing = false;
            m_newsCaption.lineSpacing = 2f;
            m_newsCaption.extraPadding = true;
            m_newsCaptionLayout = m_newsCaption.gameObject.AddComponent<LayoutElement>();
            m_newsCaptionLayout.preferredWidth = -1f;
            m_newsCaptionGroup = m_newsCaption.gameObject.AddComponent<CanvasGroup>();
            m_newsCaptionBg.SetActive(false);

            // 右カラム：本文（フォントを大きめにして上から詰める）
            m_newsBody = ToyKit.UIText("Body", contentRoot, m_font, "", NewsBodyFontMax, new Color(0.11f, 0.09f, 0.08f, 1f));
            m_newsBody.alignment = TextAlignmentOptions.TopLeft;
            m_newsBody.textWrappingMode = TextWrappingModes.Normal;
            m_newsBody.richText = true;
            m_newsBody.enableAutoSizing = true;
            m_newsBody.fontSizeMin = 20f;
            m_newsBody.fontSizeMax = NewsBodyFontMax;
            m_newsBody.lineSpacing = 8f;
            m_newsBody.extraPadding = true;
            if (m_newsBodyPrintMat != null) m_newsBody.fontSharedMaterial = m_newsBodyPrintMat;
            var bodyRect = m_newsBody.rectTransform;
            bodyRect.anchorMin = bodyRect.anchorMax = new Vector2(0f, 1f);
            bodyRect.pivot = new Vector2(0f, 1f);
            bodyRect.anchoredPosition = new Vector2(NewsRightX, -376f);
            bodyRect.sizeDelta = new Vector2(NewsRightWidth, 250f);
            m_newsBodyGroup = m_newsBody.gameObject.AddComponent<CanvasGroup>();

            // 右下：囲み記事（明るい生成り＋9-Slice ソフト枠で回転時のもや・欠けを防ぐ）
            var subBg = ToyKit.UIImage("SubArticle", contentRoot, new Color(0.98f, 0.95f, 0.88f, 0.94f), m_newsSoftRectSprite);
            subBg.GetComponent<Image>().pixelsPerUnitMultiplier = 2f;
            subBg.anchorMin = subBg.anchorMax = new Vector2(0f, 1f);
            subBg.pivot = new Vector2(0f, 1f);
            subBg.anchoredPosition = new Vector2(NewsRightX, -650f);
            subBg.sizeDelta = new Vector2(NewsRightWidth, 168f);
            m_newsSubBg = subBg;
            m_newsSubBgGroup = subBg.gameObject.AddComponent<CanvasGroup>();

            var subBorder = ToyKit.UIImage("SubBorder", subBg, Ink, m_newsSoftBorderSprite);
            ToyKit.Stretch(subBorder);
            subBorder.offsetMin = new Vector2(-2f, -2f);
            subBorder.offsetMax = new Vector2(2f, 2f);
            subBorder.GetComponent<Image>().pixelsPerUnitMultiplier = 2.0f;

            var deepInk = new Color(0.08f, 0.06f, 0.05f, 1f);
            m_newsSubHeader = ToyKit.UIText("SubHeader", subBg, m_font, "", 27f, deepInk);
            m_newsSubHeader.alignment = TextAlignmentOptions.MidlineLeft;
            m_newsSubHeader.fontStyle = FontStyles.Bold;
            m_newsSubHeader.textWrappingMode = TextWrappingModes.NoWrap;
            m_newsSubHeader.enableAutoSizing = true;
            m_newsSubHeader.fontSizeMin = 18f;
            m_newsSubHeader.fontSizeMax = 27f;
            m_newsSubHeader.extraPadding = true;
            if (m_newsSubMat != null) m_newsSubHeader.fontSharedMaterial = m_newsSubMat;
            m_newsSubHeader.rectTransform.anchorMin = m_newsSubHeader.rectTransform.anchorMax = new Vector2(0f, 1f);
            m_newsSubHeader.rectTransform.pivot = new Vector2(0f, 1f);
            m_newsSubHeader.rectTransform.anchoredPosition = new Vector2(18f, -10f);
            m_newsSubHeader.rectTransform.sizeDelta = new Vector2(NewsRightWidth - 36f, 36f);

            m_newsColumnLine = ToyKit.UIImage("SubRule", subBg, new Color(Ink.r, Ink.g, Ink.b, 0.72f));
            var subColLineImg = m_newsColumnLine.GetComponent<Image>();
            subColLineImg.sprite = m_newsSoftLineSprite;
            subColLineImg.type = Image.Type.Simple;
            m_newsColumnLine.anchorMin = m_newsColumnLine.anchorMax = new Vector2(0f, 1f);
            m_newsColumnLine.pivot = new Vector2(0f, 1f);
            m_newsColumnLine.anchoredPosition = new Vector2(18f, -49f);
            m_newsColumnLine.sizeDelta = new Vector2(NewsRightWidth - 36f, 5f);

            m_newsSubBody = ToyKit.UIText("SubBody", subBg, m_font, "", 23f, deepInk);
            m_newsSubBody.alignment = TextAlignmentOptions.TopLeft;
            m_newsSubBody.textWrappingMode = TextWrappingModes.Normal;
            m_newsSubBody.richText = true;
            m_newsSubBody.enableAutoSizing = true;
            m_newsSubBody.fontSizeMin = 17f;
            m_newsSubBody.fontSizeMax = 23f;
            m_newsSubBody.lineSpacing = 6f;
            m_newsSubBody.extraPadding = true;
            if (m_newsSubMat != null) m_newsSubBody.fontSharedMaterial = m_newsSubMat;
            m_newsSubBody.rectTransform.anchorMin = m_newsSubBody.rectTransform.anchorMax = new Vector2(0f, 1f);
            m_newsSubBody.rectTransform.pivot = new Vector2(0f, 1f);
            m_newsSubBody.rectTransform.anchoredPosition = new Vector2(18f, -57f);
            m_newsSubBody.rectTransform.sizeDelta = new Vector2(NewsRightWidth - 36f, 104f);
            subBg.gameObject.SetActive(false);

            // 赤い「号外」スタンプ（囲み記事が無いときは右下カラム空き中央、あるときは題字右上に配置）
            var crimson = new Color(0.76f, 0.12f, 0.11f, 0.94f);
            var gogaiRect = ToyKit.UIImage("GogaiStamp", contentRoot, new Color(0.76f, 0.12f, 0.11f, 0.08f), m_newsSoftRectSprite);
            var gogaiGo = gogaiRect.gameObject;
            gogaiRect.GetComponent<Image>().pixelsPerUnitMultiplier = 2f;
            gogaiRect.anchorMin = gogaiRect.anchorMax = new Vector2(0f, 1f);
            gogaiRect.pivot = new Vector2(0.5f, 0.5f);
            gogaiRect.anchoredPosition = new Vector2(NewsWidth - NewsMarginX - 74f, -64f);
            gogaiRect.sizeDelta = new Vector2(148f, 58f);
            gogaiRect.localRotation = Quaternion.Euler(0f, 0f, -10f);

            var gogaiBorder = ToyKit.UIImage("GogaiBorder", gogaiRect, crimson, m_newsSoftBorderSprite);
            ToyKit.Stretch(gogaiBorder);
            gogaiBorder.offsetMin = new Vector2(-2f, -2f);
            gogaiBorder.offsetMax = new Vector2(2f, 2f);
            gogaiBorder.GetComponent<Image>().pixelsPerUnitMultiplier = 1.4f;

            var gogaiLabel = ToyKit.UIText("Label", gogaiRect, m_font, "号 外", 68f, crimson);
            gogaiLabel.fontStyle = FontStyles.Bold;
            gogaiLabel.alignment = TextAlignmentOptions.Center;
            gogaiLabel.enableAutoSizing = true;
            gogaiLabel.fontSizeMin = 24f;
            gogaiLabel.fontSizeMax = 68f;
            gogaiLabel.extraPadding = true;
            ToyKit.Stretch(gogaiLabel.rectTransform);
            gogaiLabel.rectTransform.offsetMin = new Vector2(10f, 4f);
            gogaiLabel.rectTransform.offsetMax = new Vector2(-10f, -4f);
            m_newsGogaiStamp = gogaiGo;
            m_newsGogaiRect = gogaiRect;
            m_newsGogaiGroup = gogaiGo.AddComponent<CanvasGroup>();
            m_newsGogaiStamp.SetActive(false);

            // 紙面下部のフッター細線（上下左右 3% 余白の内側・ソフトエッジ線）
            var botRule = ToyKit.UIImage("BottomRule", contentRoot, Ink);
            var botRuleImg = botRule.GetComponent<Image>();
            botRuleImg.sprite = m_newsSoftLineSprite;
            botRuleImg.type = Image.Type.Simple;
            ToyKit.Anchor(botRule, new Vector2(0.5f, 0f), new Vector2(0f, NewsMarginY), new Vector2(NewsContentWidth, 5.5f));

            m_newsGroup.alpha = 0f;
            panel.gameObject.SetActive(false);
        }

        void EnsureNewsUiSprites()
        {
            if (m_newsSoftRectSprite == null)
            {
                const int s = 32;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
                {
                    name = "NewsSoftRect",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                {
                    int dy = Mathf.Min(y, s - 1 - y);
                    float ay = dy < 2 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dy - 1.5f) / 2.2f));
                    for (int x = 0; x < s; x++)
                    {
                        int dx = Mathf.Min(x, s - 1 - x);
                        float ax = dx < 2 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dx - 1.5f) / 2.2f));
                        px[y * s + x] = new Color(1f, 1f, 1f, Mathf.Min(ax, ay));
                    }
                }
                tex.SetPixels(px);
                tex.Apply(false, true);
                m_newsSoftRectTex = tex;
                m_newsSoftRectSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(6f, 6f, 6f, 6f));
            }

            if (m_newsSoftLineSprite == null)
            {
                const int s = 16;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
                {
                    name = "NewsSoftLine",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                {
                    int dy = Mathf.Min(y, s - 1 - y);
                    float ay = dy < 2 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dy - 1.5f) / 2.5f));
                    for (int x = 0; x < s; x++)
                    {
                        int dx = Mathf.Min(x, s - 1 - x);
                        float ax = dx < 1 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dx - 0.5f) / 1.5f));
                        px[y * s + x] = new Color(1f, 1f, 1f, ay * ax);
                    }
                }
                tex.SetPixels(px);
                tex.Apply(false, true);
                m_newsSoftLineTex = tex;
                m_newsSoftLineSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f), 100f);
            }

            if (m_newsSoftBarSprite == null)
            {
                const int s = 16;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
                {
                    name = "NewsSoftBar",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                {
                    int dy = Mathf.Min(y, s - 1 - y);
                    float ay = dy < 1 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dy - 0.5f) / 1.5f));
                    for (int x = 0; x < s; x++)
                    {
                        int dx = Mathf.Min(x, s - 1 - x);
                        float ax = dx < 2 ? 0f : Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((dx - 1.5f) / 2.5f));
                        px[y * s + x] = new Color(1f, 1f, 1f, ax * ay);
                    }
                }
                tex.SetPixels(px);
                tex.Apply(false, true);
                m_newsSoftBarTex = tex;
                m_newsSoftBarSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f), 100f);
            }

            if (m_newsSoftBorderSprite == null)
            {
                const int s = 64;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
                {
                    name = "NewsSoftBorder",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color[s * s];
                for (int y = 0; y < s; y++)
                {
                    int dy = Mathf.Min(y, s - 1 - y);
                    for (int x = 0; x < s; x++)
                    {
                        int dx = Mathf.Min(x, s - 1 - x);
                        int d = Mathf.Min(dx, dy);
                        // d = 0..1: 外側の完全透明余白, d = 2..8: ソフト縁の線, d >= 9: 内側透明
                        float aOuter = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - 1.5f) / 1.8f));
                        float aInner = 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((d - 6.5f) / 1.8f));
                        px[y * s + x] = new Color(1f, 1f, 1f, aOuter * aInner);
                    }
                }
                tex.SetPixels(px);
                tex.Apply(false, true);
                m_newsSoftBorderTex = tex;
                m_newsSoftBorderSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(14f, 14f, 14f, 14f));
            }

            if (m_newsSoftShadowSprite == null)
            {
                const int s = 48;
                var tex = new Texture2D(s, s, TextureFormat.RGBA32, false)
                {
                    name = "NewsSoftShadow",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                };
                var px = new Color[s * s];
                const float r = 14f;
                for (int y = 0; y < s; y++)
                {
                    for (int x = 0; x < s; x++)
                    {
                        float cx = Mathf.Clamp(x + 0.5f, r, s - r);
                        float cy = Mathf.Clamp(y + 0.5f, r, s - r);
                        float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(cx, cy));
                        float a = Mathf.SmoothStep(1f, 0f, Mathf.Clamp01(d / r));
                        px[y * s + x] = new Color(1f, 1f, 1f, a * a);
                    }
                }
                tex.SetPixels(px);
                tex.Apply(false, true);
                m_newsSoftShadowTex = tex;
                m_newsSoftShadowSprite = Sprite.Create(tex, new Rect(0f, 0f, s, s), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(16f, 16f, 16f, 16f));
            }
        }

        void EnsureAccentCircleSprite()
        {
            if (m_newsAccentSprite != null) return;
            const int size = 192;
            var tex = new Texture2D(size, size, TextureFormat.ARGB32, false)
            {
                name = "StoryNewspaperAccentCircle",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var px = new Color[size * size];
            float half = (size - 1) * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x - half) / half;
                    float ny = (y - half) / half;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float ang = Mathf.Atan2(ny, nx);
                    // わずかな手描き風の揺らぎを入れた赤丸線
                    float ringRadius = 0.78f + 0.022f * Mathf.Sin(ang * 2f + 0.5f) + 0.012f * Mathf.Cos(ang * 3f - 0.7f);
                    float dist = Mathf.Abs(r - ringRadius);
                    float edge = Mathf.Clamp01((dist - 0.045f) / 0.025f);
                    float alpha = 1f - Mathf.SmoothStep(0f, 1f, edge);
                    px[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }
            tex.SetPixels(px);
            tex.Apply(false, true);
            m_newsAccentTex = tex;
            m_newsAccentSprite = Sprite.Create(tex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        //========================================
        // 大きいウィンドウ（物語の会話）
        //========================================

        // onLine: 行を出し始めたときに呼ぶ（章ごとの演出を台詞に合わせるため。省略可）
        // onChoice: 2択の選択肢を選んだときに呼ぶ（最終章の分岐など。省略可）
        // onBeforeLine: 行を表示する前に挟む非同期演出（場面転換・暗転テロップ・専用演出など。省略可）
        public IEnumerator PlayBig(StoryChapter chapter, IList<StoryLine> lines,
                                   Action<int, StoryLine> onLine = null,
                                   Action<StoryChoiceResult> onChoice = null,
                                   Func<StoryLine, IEnumerator> onBeforeLine = null)
        {
            if (lines == null || lines.Count == 0) yield break;
            Build();
            while (m_smallShowing) yield return null;   // 小窓と重ねない
            m_bigShowing = true;
            m_skipped = false;
            HideObjective();

            // OnGUI の必殺技ゲージは会話より手前に描かれてしまうので、会話のあいだは描かせない
            bool gaugeWasSuppressed = SpecialGaugeHUD.Suppressed;
            SpecialGaugeHUD.Suppressed = true;

            // フェードインの前に最初の行を入れておく（空の帯が一瞬出ないように）
            var first = FirstLine(lines);
            bool firstSilent = first != null && first.autoAdvanceSeconds > 0f;
            bool firstDeferred = firstSilent || (first != null && first.fadeTransition && onBeforeLine != null);
            if (first != null && !firstDeferred)
            {
                m_bigPanel.gameObject.SetActive(true);
                m_smallPanel.gameObject.SetActive(false);
                UpdateHint(HintText);
                m_hintGroup.gameObject.SetActive(true);
                m_hintGroup.alpha = 0f;
                PrepareLine(chapter, first, true);
                yield return FadeBandAndHint(0f, 1f, m_bandFadeSeconds);
            }
            else
            {
                m_smallPanel.gameObject.SetActive(false);
                UpdateHint(HintText);
                SetBigVisible(false);
            }

            IList<StoryLine> currentLines = lines;
            int index = 0;
            bool firstPrepared = first != null && !firstDeferred;
            StoryLine lastDialogueLine = firstSilent ? null : first;
            while (currentLines != null && index < currentLines.Count)
            {
                var line = currentLines[index];
                if (line == null) { index++; continue; }
                if (line.HasChoice)
                {
                    if (m_bigPanel != null && (!m_bigPanel.gameObject.activeSelf || m_bigGroup.alpha < 0.99f))
                    {
                        SetBigVisible(true);
                    }
                    if (m_skipped)
                    {
                        // Bスキップは選択肢の手前で止める。スキップされた直前の台詞が画面に出た状態にする
                        m_skipped = false;
                        if (lastDialogueLine != null)
                        {
                            PrepareLine(chapter, lastDialogueLine, true, showLastPage: true);
                            m_bigText.maxVisibleCharacters = m_bigText.textInfo.characterCount;
                        }
                    }
                    string nextBranchId = null;
                    yield return RunChoice(chapter, line.choice, onChoice, id => nextBranchId = id);
                    firstPrepared = false;
                    lastDialogueLine = null;
                    if (m_skipped) break;

                    // 選んだ branchId に一致する分岐ブロックがあれば、そこへ切り替えて再生する
                    // （第1章〜第3章など branches が未定義の章は従来どおり元のリストの続きへ）
                    var branch = chapter != null ? chapter.FindBranch(nextBranchId) : null;
                    if (branch != null && branch.lines != null && branch.lines.Count > 0)
                    {
                        currentLines = branch.lines;
                        index = 0;
                        continue;
                    }
                    index++;
                    continue;
                }

                bool isSilentCut = line.autoAdvanceSeconds > 0f;
                if (!isSilentCut) lastDialogueLine = line;
                if (m_skipped) { index++; continue; }

                if (onBeforeLine != null)
                {
                    var pre = onBeforeLine(line);
                    if (pre != null)
                    {
                        yield return pre;
                        firstPrepared = false;
                        if (m_skipped) break;
                    }
                }

                if (isSilentCut)
                {
                    yield return ShowSilentCut(line, index, onLine);
                    firstPrepared = false;
                    index++;
                    continue;
                }

                if (!firstPrepared && m_bigPanel != null && (!m_bigPanel.gameObject.activeSelf || m_bigGroup.alpha < 0.99f))
                {
                    m_bigPanel.gameObject.SetActive(true);
                    m_hintGroup.gameObject.SetActive(true);
                    m_bigGroup.alpha = 0f;
                    m_hintGroup.alpha = 0f;
                    PrepareLine(chapter, line, true);
                    firstPrepared = true;
                    yield return FadeBandAndHint(0f, 1f, m_bandFadeSeconds);
                }

                yield return ShowLine(chapter, line, big: true, index, onLine, firstPrepared);
                firstPrepared = false;
                index++;
            }

            if (m_choiceBackdrop != null)
            {
                m_choiceBackdropGroup.alpha = 0f;
                m_choiceBackdrop.SetActive(false);
            }
            if (m_choiceRoot != null)
            {
                m_choiceGroup.alpha = 0f;
                m_choiceRoot.gameObject.SetActive(false);
            }
            m_choiceShowing = false;
            IsChoiceActive = false;
            UpdateHint(HintText);
            if (m_bigPanel != null && m_bigPanel.gameObject.activeSelf && m_bigGroup.alpha > 0.01f)
            {
                yield return FadeBandAndHint(m_bigGroup.alpha, 0f, m_bandFadeSeconds);
            }
            m_hintGroup.alpha = 0f;
            m_hintGroup.gameObject.SetActive(false);
            m_bigPanel.gameObject.SetActive(false);
            m_bigShowing = false;
            SpecialGaugeHUD.Suppressed = gaugeWasSuppressed;
        }

        // テキスト枠を隠した無言カット（autoAdvanceSeconds > 0）：指定秒数後に自動進行する
        IEnumerator ShowSilentCut(StoryLine line, int index, Action<int, StoryLine> onLine)
        {
            SetBigVisible(false);
            StoryLineStarted?.Invoke(line);
            LineStarted?.Invoke(line.speaker);
            if (onLine != null) onLine(index, line);
            if (!string.IsNullOrEmpty(line.eventId)) StoryData.PlayEvent(line.eventId);

            float elapsed = 0f;
            float duration = Mathf.Max(0.05f, line.autoAdvanceSeconds);
            while (elapsed < duration)
            {
                if (SkipPressed())
                {
                    m_skipped = true;
                    DialogueSkipped?.Invoke();
                    yield break;
                }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        // 会話中の場面転換などで、会話帯とヒントを一時的に隠す／戻す
        public void SetBigVisible(bool visible)
        {
            if (m_bigGroup != null) m_bigGroup.alpha = visible ? 1f : 0f;
            if (m_bigPanel != null) m_bigPanel.gameObject.SetActive(visible);
            if (m_hintGroup != null)
            {
                m_hintGroup.alpha = visible ? 1f : 0f;
                m_hintGroup.gameObject.SetActive(visible);
            }
        }

        IEnumerator FadeBandAndHint(float from, float to, float time)
        {
            float dur = Mathf.Max(0.01f, time);
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / dur)
            {
                float a = Mathf.Lerp(from, to, Mathf.Clamp01(t));
                if (m_bigGroup != null) m_bigGroup.alpha = a;
                if (m_hintGroup != null) m_hintGroup.alpha = a;
                yield return null;
            }
            if (m_bigGroup != null) m_bigGroup.alpha = to;
            if (m_hintGroup != null) m_hintGroup.alpha = to;
        }

        // キャラ解放の簡易バナーを表示する（例：「だるきんぐが使えるようになった！」）
        public void ShowUnlockBanner(string text, float seconds = 3.2f)
        {
            if (string.IsNullOrEmpty(text)) return;
            Build();
            if (m_unlockBannerRoutine != null) StopCoroutine(m_unlockBannerRoutine);
            m_unlockBannerRoutine = StartCoroutine(UnlockBannerRoutine(text, Mathf.Max(1.0f, seconds)));
        }

        public IEnumerator PlayUnlockBanner(string text, float seconds = 3.0f)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            Build();
            if (m_unlockBannerRoutine != null) StopCoroutine(m_unlockBannerRoutine);
            yield return UnlockBannerRoutine(text, Mathf.Max(1.0f, seconds));
        }

        IEnumerator UnlockBannerRoutine(string text, float seconds)
        {
            m_unlockBannerText.text = text;
            m_unlockBanner.gameObject.SetActive(true);
            m_unlockBanner.SetAsLastSibling();
            m_unlockBanner.localScale = Vector3.one * 0.92f;
            PreludeSfx.Play(PreludeSfx.Unlock, this);

            float t = 0f;
            while (t < 0.25f)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / 0.25f);
                m_unlockBannerGroup.alpha = u;
                m_unlockBanner.localScale = Vector3.one * Mathf.Lerp(0.92f, 1f, ToyKit.EaseOutBack(u));
                yield return null;
            }
            m_unlockBannerGroup.alpha = 1f;
            m_unlockBanner.localScale = Vector3.one;

            yield return new WaitForSecondsRealtime(seconds);

            yield return FadeGroup(m_unlockBannerGroup, 1f, 0f, 0.3f);
            m_unlockBanner.gameObject.SetActive(false);
            m_unlockBannerRoutine = null;
        }

        // バッドエンド用：黒背景に白文字のメッセージを表示し、その後の暗転＋SEを再生する
        public IEnumerator PlayDarkMessageCard(string text, float holdSeconds, string afterSe = null, float afterDarkSeconds = 0f)
        {
            Build();
            m_darkCardRoot.SetActive(true);
            m_darkCardRoot.transform.SetAsLastSibling();
            m_darkCardText.text = text ?? "";
            m_darkCardGroup.alpha = 1f;
            m_darkCardTextGroup.alpha = 0f;

            yield return FadeGroup(m_darkCardTextGroup, 0f, 1f, 0.65f);
            float end = Time.unscaledTime + Mathf.Max(0.8f, holdSeconds);
            while (Time.unscaledTime < end) yield return null;
            yield return FadeGroup(m_darkCardTextGroup, 1f, 0f, 0.65f);

            if (!string.IsNullOrEmpty(afterSe)) PreludeSfx.Play(afterSe, this);
            if (afterDarkSeconds > 0f)
                yield return new WaitForSecondsRealtime(afterDarkSeconds);

            m_darkCardGroup.alpha = 0f;
            m_darkCardRoot.SetActive(false);
        }

        IEnumerator RunChoice(StoryChapter chapter, StoryChoice choice, Action<StoryChoiceResult> onChoice, Action<string> onBranchResolved = null)
        {
            if (choice == null || choice.options == null || choice.options.Count == 0) yield break;

            int count = choice.options.Count;
            EnsureChoiceButtons(count);
            string choiceSpeakerId = !string.IsNullOrEmpty(choice.speaker)
                ? choice.speaker
                : (chapter != null && !string.IsNullOrEmpty(chapter.playerCharacter) ? chapter.playerCharacter : "akadaru");
            string choiceSpeakerName = StoryData.SpeakerName(chapter, choiceSpeakerId);
            m_choiceAccentColor = string.IsNullOrEmpty(choiceSpeakerName)
                ? ChoiceAccentFallback
                : StorySettings.ResolveSpeakerColorStatic(choiceSpeakerName);

            for (int i = 0; i < count; i++)
            {
                var opt = choice.options[i];
                m_choiceButtons[i].Label.text = opt != null && !string.IsNullOrEmpty(opt.text) ? opt.text : "";
                if (m_choiceButtons[i].SubmitBadge != null)
                    StoryButtonPrompt.Apply(m_choiceButtons[i].SubmitBadge, "{btn:Submit}");
            }

            int selected = 0;
            UpdateChoiceVisuals(selected, count, 1f, 0f);
            UpdateHint(ChoiceHintText);

            // 選択肢表示中は背景に薄い暗幕（ビネット）をかけ、下部会話帯を一時非表示にして選択肢へ視線を集中させる
            bool restoredBigBand = m_bigPanel != null && m_bigPanel.gameObject.activeSelf;
            if (m_bigPanel != null) m_bigPanel.gameObject.SetActive(false);
            if (m_choiceBackdrop != null)
            {
                m_choiceBackdrop.SetActive(true);
                m_choiceBackdropGroup.alpha = 0f;
            }
            if (m_hintGroup != null)
            {
                m_hintGroup.gameObject.SetActive(true);
                m_hintGroup.alpha = 1f;
            }

            m_choiceShowing = true;
            IsChoiceActive = true;
            m_choiceRoot.gameObject.SetActive(true);
            m_choiceGroup.alpha = 1f;

            // 各選択肢を下からふわっと時差スライドインさせる（背景ビネットも同時に立ち上げる）
            const float enterDur = 0.20f;
            const float stagger = 0.045f;
            float totalEnter = enterDur + stagger * Mathf.Max(0, count - 1);
            for (float e = 0f; e < totalEnter; e += Time.unscaledDeltaTime)
            {
                if (m_choiceBackdropGroup != null)
                    m_choiceBackdropGroup.alpha = Mathf.Clamp01(e / 0.16f);
                for (int i = 0; i < count; i++)
                {
                    float u = Mathf.Clamp01((e - i * stagger) / enterDur);
                    float ease = 1f - Mathf.Pow(1f - u, 3f);
                    var btn = m_choiceButtons[i];
                    btn.Group.alpha = ease;
                    float slideX = i == selected ? 10f : 0f;
                    btn.Rect.anchoredPosition = btn.BasePos + new Vector2(slideX, -18f * (1f - ease));
                }
                yield return null;
            }
            if (m_choiceBackdropGroup != null) m_choiceBackdropGroup.alpha = 1f;
            for (int i = 0; i < count; i++) m_choiceButtons[i].Group.alpha = 1f;

            float choiceTime = 0f;
            while (true)
            {
                float dt = Time.unscaledDeltaTime;
                choiceTime += dt;

                // B（スキップ）を押しても選択肢は閉じない・飛ばさない
                if (MenuInput.Up())
                {
                    selected = (selected - 1 + count) % count;
                    MenuSounds.Cursor();
                }
                else if (MenuInput.Down())
                {
                    selected = (selected + 1) % count;
                    MenuSounds.Cursor();
                }

                var mouse = Mouse.current;
                bool mouseMoved = mouse != null && mouse.delta.ReadValue().sqrMagnitude > 0f;
                bool click = InputFree && MenuInput.AnyClick();
                int hover = -1;
                if (mouse != null && (mouseMoved || click))
                {
                    Vector2 mp = mouse.position.ReadValue();
                    for (int i = 0; i < count; i++)
                    {
                        if (RectTransformUtility.RectangleContainsScreenPoint(m_choiceButtons[i].Rect, mp, null))
                        {
                            hover = i;
                            break;
                        }
                    }
                    if (hover >= 0 && hover != selected)
                    {
                        selected = hover;
                        MenuSounds.Cursor();
                    }
                }

                UpdateChoiceVisuals(selected, count, dt, choiceTime);

                bool submitKey = InputFree && MenuInput.Submit();
                bool clickOption = click && hover >= 0;
                if (submitKey || clickOption)
                {
                    ConsumeInput();
                    MenuSounds.Decide();
                    break;
                }
                yield return null;
            }

            // 決定フィードバック：選んだ行だけ軽く弾ませ、他行と背景ビネットを引かせてから閉じる
            const float confirmDur = 0.16f;
            for (float t = 0f; t < confirmDur; t += Time.unscaledDeltaTime)
            {
                float u = Mathf.Clamp01(t / confirmDur);
                if (m_choiceBackdropGroup != null)
                    m_choiceBackdropGroup.alpha = Mathf.Lerp(1f, 0f, u);
                for (int i = 0; i < count; i++)
                {
                    var btn = m_choiceButtons[i];
                    if (i == selected)
                    {
                        float pop = 1.025f + Mathf.Sin(u * Mathf.PI) * 0.03f;
                        btn.Rect.localScale = Vector3.one * pop;
                        btn.Sheen.color = new Color(1f, 0.94f, 0.68f, Mathf.Lerp(0.45f, 0.18f, u));
                        btn.Group.alpha = Mathf.Lerp(1f, 0f, Mathf.Clamp01((u - 0.45f) / 0.55f));
                    }
                    else
                    {
                        btn.Group.alpha = Mathf.Lerp(1f, 0f, Mathf.Clamp01(u * 2.2f));
                    }
                }
                yield return null;
            }

            if (m_choiceBackdropGroup != null) m_choiceBackdropGroup.alpha = 0f;
            if (m_choiceBackdrop != null) m_choiceBackdrop.SetActive(false);
            m_choiceGroup.alpha = 0f;
            m_choiceRoot.gameObject.SetActive(false);
            m_choiceShowing = false;
            IsChoiceActive = false;
            UpdateHint(HintText);

            var chosen = choice.options[selected];
            string chosenText = chosen != null ? chosen.text : "";
            string branchId = chosen != null ? chosen.branchId : "";
            var result = new StoryChoiceResult(choice.id, selected, branchId, chosenText);
            LastChoiceResult = result;
            onBranchResolved?.Invoke(branchId);
            onChoice?.Invoke(result);
            ChoiceSelected?.Invoke(result);

            bool hasFollowUp = !string.IsNullOrEmpty(chosenText) || (chosen != null && chosen.reaction != null && chosen.reaction.Count > 0);
            if (m_bigPanel != null && (hasFollowUp || restoredBigBand))
            {
                m_bigPanel.gameObject.SetActive(true);
                m_bigGroup.alpha = 1f;
            }

            // 選んだ選択肢を操作キャラ（または指定話者）の台詞として表示してから、反応を再生する
            string speakerId = !string.IsNullOrEmpty(choice.speaker)
                ? choice.speaker
                : (chapter != null && !string.IsNullOrEmpty(chapter.playerCharacter) ? chapter.playerCharacter : "akadaru");
            if (!string.IsNullOrEmpty(chosenText))
            {
                var selfLine = new StoryLine
                {
                    speaker = speakerId,
                    shot = choice.shot,
                    expression = choice.expression,
                    lookTarget = choice.lookTarget,
                    text = chosenText
                };
                yield return ShowLine(chapter, selfLine, big: true);
                if (m_skipped) yield break;
            }

            if (chosen != null && chosen.reaction != null)
            {
                foreach (var r in chosen.reaction)
                {
                    if (r == null) continue;
                    yield return ShowLine(chapter, r.ToStoryLine(), big: true);
                    if (m_skipped) yield break;
                }
            }
        }

        // 右下の操作ヒントを消す（GO!やメニュー移行時に残らないように）
        public void HideHint()
        {
            if (m_hintGroup == null) return;
            m_hintGroup.alpha = 0f;
            m_hintGroup.gameObject.SetActive(false);
        }

        // 背景を暗くする濃さを変える（ムービーを背景にするときは薄くする）
        public void SetDimAlpha(float alpha)
        {
            m_dimAlpha = Mathf.Clamp01(alpha);
        }

        // 全場面で共通の「暗い半透明の帯」スタイルを使用するため、場面ごとのレイアウト切替は行わない（互換用）
        public void SetCompactBottomLayout(bool compact)
        {
            Build();
        }

        public void ShowChainToast(string text, float seconds = 1.0f)
        {
            if (string.IsNullOrEmpty(text)) return;
            Build();
            if (m_chainToastRoutine != null) StopCoroutine(m_chainToastRoutine);
            m_chainToastRoutine = StartCoroutine(ChainToastRoutine(text, Mathf.Clamp(seconds, 0.5f, 2.5f)));
        }

        IEnumerator ChainToastRoutine(string text, float seconds)
        {
            m_chainToastText.text = text;
            m_chainToastText.ForceMeshUpdate();
            float w = Mathf.Clamp(m_chainToastText.preferredWidth + 46f, 180f, 420f);
            m_chainToastPanel.sizeDelta = new Vector2(w, 56f);
            m_chainToastPanel.gameObject.SetActive(true);
            m_chainToastPanel.SetAsLastSibling();

            float t = 0f;
            while (t < 0.14f)
            {
                t += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(t / 0.14f);
                m_chainToastGroup.alpha = u;
                m_chainToastPanel.localScale = Vector3.one * Mathf.Lerp(0.84f, 1f, ToyKit.EaseOutBack(u));
                yield return null;
            }
            m_chainToastGroup.alpha = 1f;
            m_chainToastPanel.localScale = Vector3.one;

            float hold = Mathf.Max(0.2f, seconds - 0.30f);
            yield return new WaitForSecondsRealtime(hold);

            yield return FadeGroup(m_chainToastGroup, 1f, 0f, 0.18f);
            m_chainToastPanel.gameObject.SetActive(false);
            m_chainToastRoutine = null;
        }

        // 対戦中の「いま何をすればいいか」を上に出す（操作のあいだ残す・キャラ名タグなし）
        public void ShowObjective(StoryChapter chapter, string speakerId, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Build();
            m_objectiveEmphasis = false;
            bool twoLines = text.IndexOf('\n') >= 0;
            if (m_objectivePanel != null)
            {
                m_objectivePanel.sizeDelta = twoLines ? new Vector2(1200f, 108f) : new Vector2(1180f, 88f);
            }
            if (m_objectiveText != null)
            {
                m_objectiveText.rectTransform.sizeDelta = twoLines ? new Vector2(1130f, 92f) : new Vector2(1110f, 70f);
                m_objectiveText.fontSizeMax = twoLines ? 28f : 32f;
            }
            StoryButtonPrompt.Apply(m_objectiveText, text, () => m_objectiveText.ForceMeshUpdate());
            m_objectivePanel.localScale = Vector3.one;
            m_objectivePanel.gameObject.SetActive(true);
            m_objectiveGroup.alpha = 1f;
        }

        // 操作バナーを点滅させて目立たせる（連鎖が起きないとき・無操作時のヒント強調）
        public void SetObjectiveEmphasis(bool on)
        {
            m_objectiveEmphasis = on;
            if (!on && m_objectivePanel != null) m_objectivePanel.localScale = Vector3.one;
        }

        public void HideObjective()
        {
            m_objectiveEmphasis = false;
            if (m_objectivePanel == null) return;
            m_objectivePanel.localScale = Vector3.one;
            m_objectiveGroup.alpha = 0f;
            m_objectivePanel.gameObject.SetActive(false);
        }

        // プレイヤーの必殺技ゲージ真上に短い説明を出す
        public void ShowGaugeHint(MatchPlayer player, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Build();
            m_gaugeHintPlayer = player;
            StoryButtonPrompt.Apply(m_gaugeHintText, text, () => m_gaugeHintText.ForceMeshUpdate());
            UpdateGaugeHintPosition();
            m_gaugeHintPanel.gameObject.SetActive(true);
            m_gaugeHintGroup.alpha = 1f;
        }

        public void HideGaugeHint()
        {
            m_gaugeHintPlayer = null;
            if (m_gaugeHintPanel == null) return;
            m_gaugeHintGroup.alpha = 0f;
            m_gaugeHintPanel.gameObject.SetActive(false);
        }

        void UpdateGaugeHintPosition()
        {
            if (m_gaugeHintPanel == null) return;
            Vector2 barPos = new Vector2(0f, 190f);
            Vector2 barSize = new Vector2(300f, 18f);
            if (m_gaugeHintPlayer != null && Nakahira.SpecialGaugeHud.Instance != null)
            {
                Nakahira.SpecialGaugeHud.Instance.TryGetBarRect(m_gaugeHintPlayer, out barPos, out barSize);
            }
            float halfW = m_gaugeHintPanel.sizeDelta.x * 0.5f;
            float clampedX = Mathf.Clamp(barPos.x, -960f + halfW + 24f, 960f - halfW - 24f);
            m_gaugeHintPanel.anchoredPosition = new Vector2(clampedX, barPos.y + barSize.y + 16f);
        }

        // 勝者名を大きく出す短い勝利演出（keepVisibleAtEnd=true のときは呼び出し側で暗転後に消す）
        public IEnumerator PlayVictoryBanner(string winnerName, Color accentColor, float seconds = 1.6f, bool keepVisibleAtEnd = false)
        {
            Build();
            m_victoryMain.text = string.IsNullOrEmpty(winnerName) ? "勝利！" : $"{winnerName} 勝利！";
            m_victorySub.text = "WINNER";
            if (m_victoryAccent != null) m_victoryAccent.color = accentColor;
            m_victoryPanel.gameObject.SetActive(true);
            m_victoryPanel.localScale = new Vector3(1f, 0.85f, 1f);
            m_victoryGroup.alpha = 0f;

            float inDur = 0.2f;
            float elapsed = 0f;
            while (elapsed < inDur)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / inDur);
                m_victoryGroup.alpha = u;
                m_victoryPanel.localScale = new Vector3(1f, Mathf.Lerp(0.85f, 1f, u), 1f);
                yield return null;
            }
            m_victoryGroup.alpha = 1f;
            m_victoryPanel.localScale = Vector3.one;

            yield return new WaitForSecondsRealtime(Mathf.Max(0.3f, seconds));
            if (!keepVisibleAtEnd)
            {
                yield return FadeOutVictoryBanner(0.22f);
            }
        }

        // 勝利バナーだけを滑らかに消す（裏側を暗転で覆った後に呼ぶことで通常画面のチラつきを防ぐ）
        public IEnumerator FadeOutVictoryBanner(float duration = 0.22f)
        {
            if (m_victoryPanel == null || !m_victoryPanel.gameObject.activeSelf) yield break;
            yield return FadeGroup(m_victoryGroup, m_victoryGroup.alpha, 0f, Mathf.Max(0.05f, duration));
            m_victoryPanel.gameObject.SetActive(false);
        }

        // 会話→試合の間に出す試合カード（「七転高校 練習試合」等）
        public IEnumerator PlayMatchCard(string title, string subtitle, float totalSeconds = 1.5f)
        {
            if (string.IsNullOrEmpty(title)) yield break;
            Build();
            m_matchCardTitle.text = title;
            m_matchCardSub.text = string.IsNullOrEmpty(subtitle) ? "" : subtitle;
            m_matchCardSub.gameObject.SetActive(!string.IsNullOrEmpty(subtitle));
            m_matchCardPanel.gameObject.SetActive(true);
            m_matchCardPanel.localScale = new Vector3(1f, 0.90f, 1f);

            const float inDur = 0.22f;
            const float outDur = 0.22f;
            float holdDur = Mathf.Max(0.25f, totalSeconds - inDur - outDur);

            float elapsed = 0f;
            while (elapsed < inDur)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / inDur));
                m_matchCardGroup.alpha = u;
                m_matchCardPanel.localScale = new Vector3(1f, Mathf.Lerp(0.90f, 1f, u), 1f);
                yield return null;
            }
            m_matchCardGroup.alpha = 1f;
            m_matchCardPanel.localScale = Vector3.one;

            yield return new WaitForSecondsRealtime(holdDur);
            yield return FadeGroup(m_matchCardGroup, 1f, 0f, outDur);
            m_matchCardPanel.gameObject.SetActive(false);
        }

        void Update()
        {
            if (m_gaugeHintPanel != null && m_gaugeHintPanel.gameObject.activeSelf)
            {
                UpdateGaugeHintPosition();
            }
            if (!m_objectiveEmphasis || m_objectivePanel == null || !m_objectivePanel.gameObject.activeSelf) return;
            float s = 1f + 0.035f * Mathf.Sin(Time.unscaledTime * 6f);
            m_objectivePanel.localScale = new Vector3(s, s, 1f);
        }

        // やられたときの赤い閃光（ストックが残っているとき）
        public IEnumerator PlayKoFlash(string main, string sub)
        {
            Build();
            bool gaugeWasSuppressed = SpecialGaugeHUD.Suppressed;
            SpecialGaugeHUD.Suppressed = true;

            m_koMain.text = main;
            m_koSub.text = sub;
            m_koPanel.gameObject.SetActive(true);
            m_koGroup.alpha = 1f;

            float t = 0f;
            while (t < 0.18f)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / 0.18f);
                m_koDim.color = new Color(0.55f, 0.04f, 0.03f, 0.45f * k);
                m_koMain.rectTransform.localScale = Vector3.one * Mathf.Lerp(1.2f, 1f, ToyKit.EaseOutBack(k));
                yield return null;
            }
            m_koDim.color = new Color(0.55f, 0.04f, 0.03f, 0.45f);
            m_koMain.rectTransform.localScale = Vector3.one;

            yield return new WaitForSecondsRealtime(0.85f);

            t = 0f;
            while (t < 0.3f)
            {
                t += Time.unscaledDeltaTime;
                float k = Mathf.Clamp01(t / 0.3f);
                m_koDim.color = new Color(0.55f, 0.04f, 0.03f, Mathf.Lerp(0.45f, 0f, k));
                m_koGroup.alpha = 1f - k;
                yield return null;
            }
            m_koGroup.alpha = 0f;
            m_koDim.color = new Color(0.55f, 0.04f, 0.03f, 0f);
            m_koPanel.gameObject.SetActive(false);
            SpecialGaugeHUD.Suppressed = gaugeWasSuppressed;
        }

        // 敗北時の1行（大きいウィンドウを使うが、すぐ閉じる）
        public IEnumerator PlayOneLine(StoryChapter chapter, IList<StoryLine> lines)
        {
            yield return PlayBig(chapter, lines);
        }

        //========================================
        // 小さいウィンドウ（対戦中の説明）
        //========================================

        // 小さいウィンドウ（対戦中の説明）。対戦の操作ボタン（Aジャンプ・Bショットなど）で
        // 消えないように、入力では閉じず、文字数に応じた時間で自動的に閉じる。
        // 新しい小窓が来たら、前の小窓を待たせずにすぐ入れ替える（台詞がキューに溜まらないように）。
        public IEnumerator PlaySmall(string speakerId, string text, StoryChapter chapter, float secondsOverride = -1f)
        {
            if (string.IsNullOrEmpty(text)) yield break;
            Build();
            if (m_bigShowing) yield break;   // 大きい会話の最中は割り込まない

            string repeatKey = (speakerId ?? "") + "|" + text;
            float now = Time.unscaledTime;
            if (m_smallLastShownAt.TryGetValue(repeatKey, out float lastShown)
                && now - lastShown < SmallTagRepeatCooldownSeconds)
            {
                yield break;
            }
            m_smallLastShownAt[repeatKey] = now;

            CloseSmallNow();

            m_smallRoutine = StartCoroutine(ShowSmall(speakerId, text, chapter, secondsOverride));
            // 新しい小窓が来たら、この小窓は閉じられる。そのときは待たずに戻る。
            // （待ち続けると、前の台詞の続きが新しい台詞を上書きしてしまう）
            Coroutine mine = m_smallRoutine;
            while (m_smallShowing && ReferenceEquals(m_smallRoutine, mine)) yield return null;
        }

        IEnumerator ShowSmall(string speakerId, string text, StoryChapter chapter, float secondsOverride)
        {
            m_smallShowing = true;

            // 上部1行タグとして、目標バナーが出ていればその直下・出ていなければ画面上端に配置する
            bool objVisible = m_objectivePanel != null && m_objectivePanel.gameObject.activeSelf;
            float topY = objVisible ? -(26f + m_objectivePanel.sizeDelta.y + 8f) : -20f;
            m_smallPanel.anchoredPosition = new Vector2(0f, topY);

            ApplySpeaker(chapter, speakerId, big: false, hidePortrait: false);
            m_smallText.maxVisibleCharacters = int.MaxValue;
            m_smallText.fontSize = 30f;
            m_smallText.textWrappingMode = TextWrappingModes.NoWrap;
            m_smallText.rectTransform.sizeDelta = new Vector2(1320f, 48f);
            StoryButtonPrompt.Apply(m_smallText, text, () => m_smallText.ForceMeshUpdate());
            m_smallText.ForceMeshUpdate();

            bool hasSpeaker = m_smallPlate != null && m_smallPlate.gameObject.activeSelf;
            float nameW = 0f;
            if (hasSpeaker && m_smallName != null)
            {
                m_smallName.ForceMeshUpdate();
                nameW = Mathf.Clamp(m_smallName.preferredWidth, 44f, 280f);
                m_smallPlate.anchoredPosition = new Vector2(32f, 0f);
                m_smallPlate.sizeDelta = new Vector2(nameW, 46f);
            }

            float bodyOffsetX = hasSpeaker ? (32f + nameW + 16f) : 32f;
            float maxPanelW = 1480f;
            float maxBodyW = Mathf.Max(240f, maxPanelW - bodyOffsetX - 28f);
            float prefBodyW = m_smallText.GetPreferredValues(m_smallText.text).x;
            float bodyW = Mathf.Min(prefBodyW, maxBodyW);
            m_smallText.rectTransform.anchoredPosition = new Vector2(bodyOffsetX, 0f);
            m_smallText.rectTransform.sizeDelta = new Vector2(maxBodyW, 48f);
            float panelW = Mathf.Clamp(bodyOffsetX + bodyW + 28f, 360f, maxPanelW);
            m_smallPanel.sizeDelta = new Vector2(panelW, 62f);

            m_smallPanel.gameObject.SetActive(true);
            yield return FadeGroup(m_smallGroup, m_smallGroup.alpha, 1f, 0.10f);

            // 既定は1.5秒前後（文字数が多いもののみ最大2.5秒まで延長）
            float defaultSeconds = Mathf.Clamp(1.5f + Mathf.Max(0, text.Length - 14) * 0.05f, 1.5f, 2.5f);
            float seconds = secondsOverride > 0f ? secondsOverride : defaultSeconds;
            float time = 0f;
            while (time < seconds)
            {
                time += Time.unscaledDeltaTime;
                yield return null;
            }

            yield return FadeGroup(m_smallGroup, 1f, 0f, 0.14f);
            m_smallPanel.gameObject.SetActive(false);
            m_smallShowing = false;
            m_smallRoutine = null;
        }

        // いま出ている小窓をすぐ閉じる（次の小窓に切り替えるとき・シーンを離れるとき）
        void CloseSmallNow()
        {
            if (m_smallRoutine != null)
            {
                StopCoroutine(m_smallRoutine);
                m_smallRoutine = null;
            }
            m_smallShowing = false;
            if (m_smallGroup != null) m_smallGroup.alpha = 0f;
            if (m_smallPanel != null) m_smallPanel.gameObject.SetActive(false);
        }

        // 外から小窓を閉じる（試合終了・敗北のときに、台詞が残らないように）
        public void CloseSmallWindow()
        {
            if (m_smallPanel == null) return;
            CloseSmallNow();
        }

        //========================================
        // だるま新聞
        //========================================

        static readonly char[] HeadlineBreakAfterChars = { '、', '，', '！', '？', '。', '　', ' ', '」', '』', '）', '―' };
        static readonly char[] KinsokuLineStartChars = { '、', '。', '，', '．', '！', '？', '」', '』', '）', '】', '・', 'ー', 'っ', 'ゃ', 'ゅ', 'ょ', 'ッ', 'ャ', 'ュ', 'ョ' };

        static bool IsKinsokuLineStart(char c)
        {
            for (int i = 0; i < KinsokuLineStartChars.Length; i++)
                if (KinsokuLineStartChars[i] == c) return true;
            return false;
        }

        static readonly char[] BodyParticleChars = { 'は', 'が', 'を', 'に', 'へ', 'と', 'で', 'の', 'も', 'や', 'か' };
        static readonly char[] BodyOpenBrackets = { '「', '『', '（', '【', '〔', '〈', '《' };
        static readonly char[] BodyClosePuncts = { '、', '。', '，', '．', '！', '？', '」', '』', '）', '】', '〕', '〉', '》', '・' };

        enum BodyCharKind
        {
            Other,
            Kanji,
            Katakana,
            Hiragana,
            Alnum,
            OpenBracket,
            ClosePunct,
        }

        static bool IsBodyParticle(char c)
        {
            for (int i = 0; i < BodyParticleChars.Length; i++)
                if (BodyParticleChars[i] == c) return true;
            return false;
        }

        static BodyCharKind ClassifyBodyChar(char c)
        {
            for (int i = 0; i < BodyOpenBrackets.Length; i++)
                if (BodyOpenBrackets[i] == c) return BodyCharKind.OpenBracket;
            for (int i = 0; i < BodyClosePuncts.Length; i++)
                if (BodyClosePuncts[i] == c) return BodyCharKind.ClosePunct;
            if ((c >= '\u4E00' && c <= '\u9FFF') || (c >= '\u3400' && c <= '\u4DBF') || c == '々' || c == 'ヶ' || c == '〆')
                return BodyCharKind.Kanji;
            if ((c >= '\u30A0' && c <= '\u30FF') || c == 'ー')
                return BodyCharKind.Katakana;
            if (c >= '\u3040' && c <= '\u309F')
                return BodyCharKind.Hiragana;
            if ((c >= '0' && c <= '9') || (c >= '０' && c <= '９') ||
                (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') ||
                c == '.' || c == '%' || c == '％')
                return BodyCharKind.Alnum;
            return BodyCharKind.Other;
        }

        static readonly string[] ProtectedPhraseTokens =
        {
            "あつだる", "だるクール", "ちえだる", "だるげんき", "へびだる", "いわだる", "だるきんぐ",
            "元チームメイト", "チームメイト", "だるま落とし部", "だるま落とし", "七転高校", "蛇ノ目学園",
            "王冠大会", "全国大会", "準々決勝", "準決勝", "決勝", "敗者復活",
            "落とす側", "全国制覇", "一撃入魂", "中学時代", "まっすぐ", "おにぎり",
            "あつせんぱい", "へびせんぱい", "せんぱい", "だるま", "積み木", "必殺技", "ストック", "連鎖", "もう"
        };

        static bool IsNoLineHeadChar(char c)
        {
            return c == 'ー' || c == 'っ' || c == 'ゃ' || c == 'ゅ' || c == 'ょ'
                || c == 'ぁ' || c == 'ぃ' || c == 'ぅ' || c == 'ぇ' || c == 'ぉ'
                || c == 'ゎ' || c == 'ん' || c == 'ッ' || c == 'ャ' || c == 'ュ'
                || c == 'ョ' || c == 'ァ' || c == 'ィ' || c == 'ゥ' || c == 'ェ'
                || c == 'ォ' || c == 'ン';
        }

        static bool[] BuildProtectedBreakMask(string line)
        {
            int len = line.Length;
            var blocked = new bool[len];
            for (int t = 0; t < ProtectedPhraseTokens.Length; t++)
            {
                string tok = ProtectedPhraseTokens[t];
                int searchFrom = 0;
                while (searchFrom < len)
                {
                    int idx = line.IndexOf(tok, searchFrom, StringComparison.Ordinal);
                    if (idx < 0) break;
                    for (int k = idx + 1; k < idx + tok.Length && k < len; k++)
                    {
                        blocked[k] = true;
                    }
                    searchFrom = idx + 1;
                }
            }
            return blocked;
        }

        // 本文・囲み記事を日本語の語句・文節単位で分割し、実測幅に収まる最大フォントサイズで自然な位置に改行を挿入する
        // （文字内容・文字数は変えず、熟語や固有名詞の途中で折り返さない）
        static List<string> SplitJapanesePhrases(string line)
        {
            var list = new List<string>();
            if (string.IsNullOrEmpty(line)) return list;
            int len = line.Length;
            bool[] protectedMid = BuildProtectedBreakMask(line);
            int start = 0;
            bool inBrace = line[0] == '{';
            bool inAngle = line[0] == '<';

            for (int i = 1; i < len; i++)
            {
                char prev = line[i - 1];
                char cur = line[i];

                if (inBrace)
                {
                    if (prev == '}') inBrace = false;
                    else continue;
                }
                if (inAngle)
                {
                    if (prev == '>') inAngle = false;
                    else continue;
                }
                if (cur == '{') inBrace = true;
                else if (cur == '<') inAngle = true;

                if (protectedMid[i]) continue;
                if (IsNoLineHeadChar(cur)) continue;

                var pk = ClassifyBodyChar(prev);
                var ck = ClassifyBodyChar(cur);

                bool canBreak = false;
                if (char.IsWhiteSpace(prev) || char.IsWhiteSpace(cur))
                {
                    canBreak = true;
                }
                else if (ck == BodyCharKind.ClosePunct)
                {
                    // 句読点・閉じ括弧・中黒・長音は前の文字にくっつける（行頭禁則）
                    canBreak = false;
                }
                else if (pk == BodyCharKind.OpenBracket)
                {
                    // 開き括弧の後では切らない（行末禁則）
                    canBreak = false;
                }
                else if (pk == BodyCharKind.ClosePunct)
                {
                    // 句読点・閉じ括弧・中黒の直後は自然に切れる
                    canBreak = true;
                }
                else if (ck == BodyCharKind.OpenBracket)
                {
                    // 開き括弧の手前は切れる
                    canBreak = true;
                }
                else if (pk == BodyCharKind.Kanji && ck == BodyCharKind.Kanji)
                {
                    // 漢字連続は熟語としてまとめる（極端な長大語のみ12文字上限）
                    canBreak = (i - start) >= 12;
                }
                else if (pk == BodyCharKind.Katakana && ck == BodyCharKind.Katakana)
                {
                    canBreak = (i - start) >= 12;
                }
                else if (pk == BodyCharKind.Alnum && ck == BodyCharKind.Alnum)
                {
                    canBreak = false;
                }
                else if (pk == BodyCharKind.Alnum && ck == BodyCharKind.Kanji)
                {
                    // 「3年」「1年」等の数値＋助数詞を切らない
                    canBreak = false;
                }
                else if ((prev == 'ー' || prev == 'っ' || prev == 'ッ') && (ck == BodyCharKind.Hiragana || ck == BodyCharKind.Katakana))
                {
                    // 「ー」「っ」の直後で単語途中を切らない
                    canBreak = false;
                }
                else if (pk == BodyCharKind.Hiragana && IsBodyParticle(prev))
                {
                    bool nextIsParticle = ck == BodyCharKind.Hiragana && IsBodyParticle(cur);
                    // ClosePunct（「、」「・」等）の直後のひらがなは単語先頭（例：「、もう」「・へびだる」）のため助詞扱いしない
                    bool prevWasWordHead = i >= 2 && (ClassifyBodyChar(line[i - 2]) == BodyCharKind.Kanji
                        || ClassifyBodyChar(line[i - 2]) == BodyCharKind.Katakana
                        || ClassifyBodyChar(line[i - 2]) == BodyCharKind.Alnum);
                    bool twoCharParticleTail = i >= 2 && (
                        (line[i - 2] == 'か' && prev == 'ら') ||
                        (line[i - 2] == 'ら' && prev == 'の') ||
                        (line[i - 2] == 'と' && prev == 'の') ||
                        (line[i - 2] == 'で' && prev == 'は') ||
                        (line[i - 2] == 'に' && prev == 'は'));
                    if (!nextIsParticle && (prevWasWordHead || twoCharParticleTail))
                    {
                        canBreak = true;
                    }
                }
                else if (pk == BodyCharKind.Hiragana && ck == BodyCharKind.Kanji && (i - start) >= 4)
                {
                    // ひらがな語・連体修飾の後で次の漢字語が始まる位置（「落ちる／事故」「静かに／拳」）
                    canBreak = true;
                }

                if (canBreak)
                {
                    list.Add(line.Substring(start, i - start));
                    start = i;
                }
            }

            if (start < len)
            {
                list.Add(line.Substring(start));
            }
            return list;
        }

        static void ApplyFormattedWrappedText(TextMeshProUGUI target, string raw, float width, float maxHeight, float minFont, float maxFont)
        {
            if (target == null) return;
            if (string.IsNullOrWhiteSpace(raw))
            {
                target.text = "";
                return;
            }

            string normalized = raw.Replace("\\n", "\n").Replace("\r\n", "\n").Trim();
            string[] paragraphs = normalized.Split('\n');
            var paraPhrases = new List<List<string>>(paragraphs.Length);
            for (int p = 0; p < paragraphs.Length; p++)
            {
                paraPhrases.Add(SplitJapanesePhrases(paragraphs[p].Trim()));
            }

            // わずかな小数誤差による勝手な再折り返しを防ぐため、判定幅に少し余裕を持たせる
            float measureWidth = Mathf.Max(20f, width - 6f);
            target.enableAutoSizing = false;

            var sb = new System.Text.StringBuilder(normalized.Length + 32);
            for (float size = maxFont; size >= minFont; size -= 1f)
            {
                target.fontSize = size;
                sb.Clear();
                bool phraseOverflow = false;

                for (int p = 0; p < paraPhrases.Count; p++)
                {
                    if (p > 0) sb.Append('\n');
                    var phrases = paraPhrases[p];
                    string curLine = "";

                    for (int k = 0; k < phrases.Count; k++)
                    {
                        string ph = phrases[k];
                        if (string.IsNullOrEmpty(ph)) continue;

                        if (string.IsNullOrEmpty(curLine))
                        {
                            string trimmed = ph.TrimStart();
                            if (target.GetPreferredValues(trimmed, 10000f, 1000f).x > measureWidth)
                            {
                                phraseOverflow = true;
                                break;
                            }
                            curLine = trimmed;
                        }
                        else
                        {
                            string combined = curLine + ph;
                            if (target.GetPreferredValues(combined, 10000f, 1000f).x <= measureWidth)
                            {
                                curLine = combined;
                            }
                            else
                            {
                                sb.Append(curLine.TrimEnd());
                                sb.Append('\n');
                                string trimmed = ph.TrimStart();
                                if (target.GetPreferredValues(trimmed, 10000f, 1000f).x > measureWidth)
                                {
                                    phraseOverflow = true;
                                    break;
                                }
                                curLine = trimmed;
                            }
                        }
                    }

                    if (phraseOverflow) break;
                    if (!string.IsNullOrEmpty(curLine)) sb.Append(curLine.TrimEnd());
                }

                if (phraseOverflow) continue;

                string built = sb.ToString();
                float totalH = target.GetPreferredValues(built, 10000f, 10000f).y;
                if (totalH <= maxHeight + 2f)
                {
                    target.text = built;
                    target.ForceMeshUpdate(true, true);
                    return;
                }
            }

            // 最小サイズでも収まらない極端な長文のみ TMP 自動縮小へフォールバック
            target.enableAutoSizing = true;
            target.fontSizeMin = minFont;
            target.fontSizeMax = maxFont;
            target.text = normalized;
            target.ForceMeshUpdate(true, true);
        }

        // 見出しを「最大2行」「1文字だけ次の行に落ちない」「禁則考慮」で整え、実描画高さを返す
        float ApplyFormattedHeadline(string rawHeadline)
        {
            if (m_newsHeadline == null) return 110f;
            var headRect = m_newsHeadline.rectTransform;
            headRect.sizeDelta = new Vector2(NewsContentWidth, 210f);

            string s = string.IsNullOrEmpty(rawHeadline) ? "" : rawHeadline.Replace("\\n", "\n").Replace("\r\n", "\n").Trim();
            if (string.IsNullOrEmpty(s))
            {
                m_newsHeadline.text = "";
                return 92f;
            }

            m_newsHeadline.enableAutoSizing = true;
            m_newsHeadline.fontSizeMin = 34f;
            m_newsHeadline.fontSizeMax = NewsHeadlineFontMax;
            m_newsHeadline.characterSpacing = 0f;

            // データ側で \n が指定されている場合は最大2行に収めて1行ごとの幅を優先する
            if (s.Contains("\n"))
            {
                string[] parts = s.Split('\n');
                string line1 = parts[0].Trim();
                string line2 = parts.Length > 1 ? string.Join("", parts, 1, parts.Length - 1).Trim() : "";
                s = string.IsNullOrEmpty(line2) ? line1 : line1 + "\n" + line2;

                for (float maxFont = NewsHeadlineFontMax; maxFont >= 36f; maxFont -= 2f)
                {
                    m_newsHeadline.fontSizeMax = maxFont;
                    m_newsHeadline.text = s;
                    m_newsHeadline.ForceMeshUpdate(true, true);
                    if (m_newsHeadline.textInfo.lineCount <= 2 && !HasSingleCharOrphan(m_newsHeadline.textInfo, s))
                        break;
                }
            }
            else
            {
                // 手動改行が無い既存データでも、極端な縮小や1〜2文字落ちを防いで均等2行へ組む
                bool ok = false;
                for (float maxFont = NewsHeadlineFontMax; maxFont >= 74f; maxFont -= 2f)
                {
                    m_newsHeadline.fontSizeMax = maxFont;
                    m_newsHeadline.text = s;
                    m_newsHeadline.ForceMeshUpdate(true, true);
                    if (m_newsHeadline.textInfo.lineCount <= 2 && !HasSingleCharOrphan(m_newsHeadline.textInfo, s))
                    {
                        ok = true;
                        break;
                    }
                }

                if (!ok)
                {
                    int splitIdx = FindBalancedHeadlineBreak(s);
                    if (splitIdx > 1 && splitIdx < s.Length - 1)
                    {
                        string split = s.Substring(0, splitIdx).TrimEnd() + "\n" + s.Substring(splitIdx).TrimStart();
                        for (float maxFont = NewsHeadlineFontMax; maxFont >= 36f; maxFont -= 2f)
                        {
                            m_newsHeadline.fontSizeMax = maxFont;
                            m_newsHeadline.text = split;
                            m_newsHeadline.ForceMeshUpdate(true, true);
                            if (m_newsHeadline.textInfo.lineCount <= 2 && !HasSingleCharOrphan(m_newsHeadline.textInfo, split))
                                break;
                        }
                    }
                }
            }

            m_newsHeadline.ForceMeshUpdate(true, true);
            int targetLines = Mathf.Clamp(m_newsHeadline.textInfo.lineCount, 1, 2);
            // 横幅に対して極端に短い見出しは、行数を増やさない範囲で適度に字間を広げて左右の余白バランスを整える
            if (m_newsHeadline.textBounds.size.x < NewsContentWidth * 0.86f)
            {
                for (float sp = 2f; sp <= 22f; sp += 2f)
                {
                    m_newsHeadline.characterSpacing = sp;
                    m_newsHeadline.ForceMeshUpdate(true, true);
                    if (m_newsHeadline.textInfo.lineCount > targetLines || m_newsHeadline.textBounds.size.x > NewsContentWidth * 0.93f)
                    {
                        m_newsHeadline.characterSpacing = sp - 2f;
                        m_newsHeadline.ForceMeshUpdate(true, true);
                        break;
                    }
                }
            }

            int lines = Mathf.Clamp(m_newsHeadline.textInfo.lineCount, 1, 2);
            float actualFont = m_newsHeadline.fontSize > 1f ? m_newsHeadline.fontSize : NewsHeadlineFontMax;
            float estHeight = lines == 1 ? actualFont * 1.24f : actualFont * 2.24f;
            float renderedH = Mathf.Clamp(Mathf.Max(estHeight, m_newsHeadline.textBounds.size.y + 12f), 92f, 208f);
            headRect.sizeDelta = new Vector2(NewsContentWidth, renderedH);
            return renderedH;
        }

        static bool HasSingleCharOrphan(TMP_TextInfo info, string text)
        {
            if (info == null || info.lineCount < 2) return false;
            int last = info.lineCount - 1;
            int count = info.lineInfo[last].characterCount;
            if (count <= 1) return true;
            if (count == 2)
            {
                if (info.lineInfo[0].characterCount >= 8) return true;
                int firstIdx = info.lineInfo[last].firstCharacterIndex;
                if (firstIdx >= 0 && firstIdx < info.characterCount)
                {
                    char c = info.characterInfo[firstIdx].character;
                    if (IsKinsokuLineStart(c)) return true;
                }
            }
            return false;
        }

        static int FindBalancedHeadlineBreak(string s)
        {
            int len = s.Length;
            int target = len / 2;
            int best = -1;
            int bestDist = int.MaxValue;

            for (int i = 2; i < len - 2; i++)
            {
                if (IsKinsokuLineStart(s[i])) continue;
                char prev = s[i - 1];
                bool isPunct = false;
                for (int k = 0; k < HeadlineBreakAfterChars.Length; k++)
                {
                    if (prev == HeadlineBreakAfterChars[k]) { isPunct = true; break; }
                }
                if (!isPunct) continue;
                int dist = Mathf.Abs(i - target);
                if (dist < bestDist)
                {
                    bestDist = dist;
                    best = i;
                }
            }
            if (best > 0) return best;

            for (int offset = 0; offset < len / 2; offset++)
            {
                int r = target + offset;
                if (r >= 2 && r < len - 2 && !IsKinsokuLineStart(s[r])) return r;
                int l = target - offset;
                if (l >= 2 && l < len - 2 && !IsKinsokuLineStart(s[l])) return l;
            }
            return -1;
        }

        void ApplyNewspaperContent(StoryNewspaper paper, Sprite overridePhoto = null)
        {
            if (m_newsPhotoRt != null)
            {
                StoryNewspaperPhoto.Release(m_newsPhotoRt);
                m_newsPhotoRt = null;
            }

            // 題字＋号外フラグ
            bool isGogai = paper.EffectiveIsGogai;
            string masthead = string.IsNullOrEmpty(paper.header) ? "だるま新聞" : paper.header.Replace("（号外）", "").Replace("(号外)", "").Trim();
            if (string.IsNullOrEmpty(masthead)) masthead = "だるま新聞";
            m_newsHeader.text = masthead;

            // 見出し・小見出し（小見出しが空なら赤バーごと隠し、下段を上に詰める）
            float headH = ApplyFormattedHeadline(paper.headline);
            float nextY = -122f - headH - 12f;

            bool hasSubhead = !string.IsNullOrWhiteSpace(paper.subhead);
            if (m_newsSubhead != null)
            {
                m_newsSubhead.gameObject.SetActive(hasSubhead);
                m_newsSubhead.text = hasSubhead ? paper.subhead.Trim() : "";
                m_newsSubhead.rectTransform.anchoredPosition = new Vector2(NewsMarginX + 18f, nextY);
            }
            if (m_newsSubheadBar != null)
            {
                m_newsSubheadBar.gameObject.SetActive(hasSubhead);
                m_newsSubheadBar.anchoredPosition = new Vector2(NewsMarginX, nextY - 3f);
            }

            float colTopY = hasSubhead ? (nextY - 44f - 14f) : (nextY - 4f);
            float colH = Mathf.Max(260f, colTopY - NewsBottomY);
            // 新聞の写真枠は 16:10 固定（左カラム枠内に収まる最大サイズで比率を保つ）
            const float newsPhotoTargetAspect = 16f / 10f;
            float maxClipW = NewsPhotoWidth - NewsPhotoBorderInset * 2f;
            float maxClipH = Mathf.Max(220f, colH - NewsPhotoBorderInset * 2f);
            float clipW, clipH;
            if (maxClipW / maxClipH > newsPhotoTargetAspect)
            {
                clipH = maxClipH;
                clipW = clipH * newsPhotoTargetAspect;
            }
            else
            {
                clipW = maxClipW;
                clipH = clipW / newsPhotoTargetAspect;
            }
            float frameW = clipW + NewsPhotoBorderInset * 2f;
            float frameH = clipH + NewsPhotoBorderInset * 2f;
            if (m_newsPhotoFrame != null)
            {
                float frameOffsetX = (NewsPhotoWidth - frameW) * 0.5f;
                float frameOffsetY = (colH - frameH) * 0.5f;
                m_newsPhotoFrame.anchoredPosition = new Vector2(NewsMarginX + frameOffsetX, colTopY - frameOffsetY);
                m_newsPhotoFrame.sizeDelta = new Vector2(frameW, frameH);
            }
            if (m_newsBody != null)
            {
                m_newsBody.rectTransform.anchoredPosition = new Vector2(NewsRightX, colTopY);
            }

            // 写真：静止画オーバーライド/Resources優先、無ければゲーム内カメラ撮影（RenderTexture＋モノクロ網点）、それも無ければ従来コードイラスト
            Vector2 focusViewport = new Vector2(0.5f, 0.5f);
            float photoAspect = (float)StoryNewspaperPhoto.PhotoWidth / StoryNewspaperPhoto.PhotoHeight;
            Rect photoCropUv = new Rect(0f, 0f, 1f, 1f);

            Sprite staticPhoto = overridePhoto != null
                ? overridePhoto
                : (StoryNewspaperArt.TryGetOverride(paper.art, out var ovSprite)
                    ? ovSprite
                    : (string.IsNullOrEmpty(paper.image) ? null : Resources.Load<Sprite>(paper.image)));
            if (staticPhoto != null)
            {
                ApplyStaticPhotoToNews(staticPhoto, applyNewsprintFilter: true, clipW, clipH, out photoAspect, out photoCropUv);
            }
            else if (StoryNewspaperPhoto.CanCapture(paper.photoShot))
            {
                m_newsPhotoRt = StoryNewspaperPhoto.Capture(paper.photoShot, out focusViewport);
                if (m_newsPhotoRt != null)
                {
                    m_newsImage.gameObject.SetActive(false);
                    m_newsPhotoRaw.gameObject.SetActive(true);
                    m_newsPhotoRaw.texture = m_newsPhotoRt;
                    photoAspect = (float)m_newsPhotoRt.width / Mathf.Max(1, m_newsPhotoRt.height);
                    photoCropUv = new Rect(0f, 0f, 1f, 1f);
                    m_newsPhotoRaw.uvRect = photoCropUv;
                    FitNewsPhotoRawContain(photoAspect, clipW, clipH);
                    if (m_newsPhotoMat != null)
                    {
                        m_newsPhotoMat.SetFloat("_ApplyFilter", 1f);
                        m_newsPhotoRaw.material = m_newsPhotoMat;
                    }
                }
                else
                {
                    ApplyFallbackArtToNews(paper.art, clipW, clipH, out photoAspect, out photoCropUv);
                }
            }
            else
            {
                ApplyFallbackArtToNews(paper.art, clipW, clipH, out photoAspect, out photoCropUv);
            }

            // 赤丸アクセントマーク（対象物がある写真だけ、UV トリミング後の正規化位置で表示）
            bool showAccent = paper.accentMark != null && paper.accentMark.enabled && m_newsAccentMark != null;
            if (m_newsAccentMark != null)
            {
                m_newsAccentMark.gameObject.SetActive(showAccent);
                if (showAccent)
                {
                    bool useFocus = paper.accentMark.x < 0f || paper.accentMark.x > 1f || paper.accentMark.y < 0f || paper.accentMark.y > 1f;
                    float vx = Mathf.Clamp01(useFocus ? focusViewport.x : paper.accentMark.x);
                    float vy = Mathf.Clamp01(useFocus ? focusViewport.y : paper.accentMark.y);
                    float radius = paper.accentMark.radius > 0.01f ? paper.accentMark.radius : 0.16f;
                    float diameter = Mathf.Clamp(Mathf.Min(clipW, clipH) * radius * 2f, 52f, 250f);

                    float nx = Mathf.Clamp01((vx - photoCropUv.x) / Mathf.Max(0.01f, photoCropUv.width));
                    float ny = Mathf.Clamp01((vy - photoCropUv.y) / Mathf.Max(0.01f, photoCropUv.height));
                    m_newsAccentMark.rectTransform.anchoredPosition = new Vector2(nx * clipW, ny * clipH);
                    m_newsAccentMark.rectTransform.sizeDelta = new Vector2(diameter, diameter);
                }
            }

            // 写真キャプション（写真幅以内・左揃え・空なら非表示）
            bool hasCaption = !string.IsNullOrWhiteSpace(paper.caption);
            m_newsCaption.text = hasCaption ? paper.caption.Trim() : "";
            m_newsCaption.gameObject.SetActive(hasCaption);
            m_newsCaptionBg.SetActive(hasCaption);

            // 右カラム：囲み記事（空なら枠ごと非表示。号外で囲み記事が無ければ右下の余白を赤い号外スタンプで埋める）
            string colTitle = string.IsNullOrWhiteSpace(paper.ResolvedColumnTitle) ? "" : paper.ResolvedColumnTitle.Trim();
            string colBody = string.IsNullOrWhiteSpace(paper.ResolvedColumnBody) ? "" : paper.ResolvedColumnBody.Trim();
            bool hasColBody = !string.IsNullOrEmpty(colBody);
            bool hasSub = !string.IsNullOrEmpty(colTitle) || hasColBody;
            m_newsSubBg.gameObject.SetActive(hasSub);

            bool stampInLowerRight = false;
            float stampCenterY = NewsBottomY + 130f;
            if (hasSub)
            {
                float subH = hasColBody ? 172f : 58f;
                m_newsSubHeader.text = string.IsNullOrEmpty(colTitle) ? "囲み記事" : colTitle;
                if (m_newsColumnLine != null) m_newsColumnLine.gameObject.SetActive(hasColBody);
                if (m_newsSubBody != null)
                {
                    m_newsSubBody.gameObject.SetActive(hasColBody);
                    if (hasColBody)
                        ApplyFormattedWrappedText(m_newsSubBody, colBody, NewsRightWidth - 36f, 104f, 17f, 23f);
                    else
                        m_newsSubBody.text = "";
                }
                if (m_newsSubBg != null)
                {
                    m_newsSubBg.anchoredPosition = new Vector2(NewsRightX, NewsBottomY + subH);
                    m_newsSubBg.sizeDelta = new Vector2(NewsRightWidth, subH);
                }
                if (m_newsBody != null)
                {
                    float bodyMaxH = Mathf.Max(140f, colTopY - (NewsBottomY + subH + 16f));
                    m_newsBody.rectTransform.sizeDelta = new Vector2(NewsRightWidth, bodyMaxH);
                    ApplyFormattedWrappedText(m_newsBody, paper.body, NewsRightWidth, bodyMaxH, 20f, NewsBodyFontMax);
                }
            }
            else if (m_newsBody != null)
            {
                ApplyFormattedWrappedText(m_newsBody, paper.body, NewsRightWidth, colH, 20f, NewsBodyFontMax);
                float bodyPrefH = m_newsBody.GetPreferredValues(m_newsBody.text, NewsRightWidth, colH).y;
                if (isGogai && bodyPrefH <= colH - 134f)
                {
                    stampInLowerRight = true;
                    float reducedH = Mathf.Max(120f, colH - 134f);
                    m_newsBody.rectTransform.sizeDelta = new Vector2(NewsRightWidth, reducedH);
                    ApplyFormattedWrappedText(m_newsBody, paper.body, NewsRightWidth, reducedH, 20f, NewsBodyFontMax);
                    float gapTopY = colTopY - Mathf.Max(80f, m_newsBody.GetPreferredValues(m_newsBody.text, NewsRightWidth, reducedH).y) - 14f;
                    stampCenterY = Mathf.Clamp(Mathf.Lerp(gapTopY, NewsBottomY, 0.44f), NewsBottomY + 96f, gapTopY - 68f);
                }
                else
                {
                    m_newsBody.rectTransform.sizeDelta = new Vector2(NewsRightWidth, colH);
                }
            }

            if (m_newsGogaiStamp != null && m_newsGogaiRect != null)
            {
                m_newsGogaiStamp.SetActive(isGogai);
                if (isGogai)
                {
                    if (stampInLowerRight)
                    {
                        m_newsGogaiRect.anchoredPosition = new Vector2(NewsRightX + NewsRightWidth * 0.5f, stampCenterY);
                        m_newsGogaiRect.sizeDelta = new Vector2(316f, 114f);
                        m_newsGogaiRect.localRotation = Quaternion.Euler(0f, 0f, -9f);
                    }
                    else
                    {
                        m_newsGogaiRect.anchoredPosition = new Vector2(NewsWidth - NewsMarginX - 74f, -64f);
                        m_newsGogaiRect.sizeDelta = new Vector2(148f, 58f);
                        m_newsGogaiRect.localRotation = Quaternion.Euler(0f, 0f, -10f);
                    }
                }
            }

            if (hasCaption && m_newsCaptionLayout != null)
            {
                float maxTextW = clipW - 44f;
                float rawW = m_newsCaption.GetPreferredValues(m_newsCaption.text).x;
                if (rawW <= maxTextW)
                {
                    m_newsCaptionLayout.preferredWidth = -1f;
                    m_newsCaptionLayout.preferredHeight = -1f;
                }
                else
                {
                    m_newsCaptionLayout.preferredWidth = maxTextW;
                    m_newsCaptionLayout.preferredHeight = Mathf.Ceil(m_newsCaption.GetPreferredValues(m_newsCaption.text, maxTextW, 240f).y);
                }
                LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)m_newsCaptionBg.transform);
            }
        }

        static Rect ComputeCenterCropUvRect(Rect baseUv, float srcAspect, float dstAspect)
        {
            if (srcAspect <= 0.01f || dstAspect <= 0.01f) return baseUv;
            if (dstAspect < srcAspect)
            {
                float visW = dstAspect / srcAspect;
                return new Rect(
                    baseUv.x + (1f - visW) * 0.5f * baseUv.width,
                    baseUv.y,
                    visW * baseUv.width,
                    baseUv.height);
            }
            float visH = srcAspect / dstAspect;
            return new Rect(
                baseUv.x,
                baseUv.y + (1f - visH) * 0.5f * baseUv.height,
                baseUv.width,
                visH * baseUv.height);
        }

        public IEnumerator PlayNewspaper(StoryNewspaper paper)
        {
            if (paper == null || string.IsNullOrEmpty(paper.headline)) yield break;
            Build();
            m_bigShowing = true;

            ApplyNewspaperContent(paper);

            UpdateHint("{btn:Submit}：とじる　{btn:Cancel}：スキップ");
            m_hintGroup.gameObject.SetActive(true);
            m_hintGroup.alpha = 1f;
            bool gaugeWasSuppressed = SpecialGaugeHUD.Suppressed;
            SpecialGaugeHUD.Suppressed = true;

            // 白フラッシュではなく暗転フェード
            yield return Fade(m_dim, m_dim.color.a, 0.74f, 0.22f);

            // 回転しながらズームインして停止（約 0.5 秒）
            m_newsPanel.anchoredPosition = new Vector2(-80f, -24f);
            m_newsPanel.localScale = Vector3.one * 0.24f;
            m_newsPanel.localRotation = Quaternion.Euler(0f, 0f, -18f);
            m_newsGroup.alpha = 0f;
            SetNewspaperPartsAlpha(1f, 1f, 1f);
            m_newsPanel.gameObject.SetActive(true);

            const float zoomSeconds = 0.50f;
            float restTiltZ = m_newsIdleTiltSway ? -1.2f : 0f;
            bool skipped = false;
            float elapsed = 0f;
            while (elapsed < zoomSeconds)
            {
                if (MenuInput.Cancel())
                {
                    skipped = true;
                    break;
                }
                elapsed += Time.unscaledDeltaTime;
                float t = Mathf.Clamp01(elapsed / zoomSeconds);
                float ease = 1f - Mathf.Pow(1f - t, 3f);
                float scalePop = t < 0.85f ? Mathf.Lerp(0.24f, 1.02f, ease) : Mathf.Lerp(1.02f, 1f, (t - 0.85f) / 0.15f);
                m_newsGroup.alpha = Mathf.Clamp01(t * 2.2f);
                m_newsPanel.localScale = Vector3.one * scalePop;
                m_newsPanel.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-18f, restTiltZ, ease));
                m_newsPanel.anchoredPosition = Vector2.Lerp(new Vector2(-80f, -24f), Vector2.zero, ease);
                yield return null;
            }
            m_newsGroup.alpha = 1f;
            m_newsPanel.localScale = Vector3.one;
            m_newsPanel.localRotation = Quaternion.Euler(0f, 0f, restTiltZ);
            m_newsPanel.anchoredPosition = Vector2.zero;

            // 停止後はゆっくり微揺れ（既定は 0° 水平固定＋上下浮遊・呼吸で細線と縁のジャギーを防ぐ）
            float idleTime = 0f;
            if (!skipped)
            {
                while (true)
                {
                    if (MenuInput.Cancel())
                    {
                        skipped = true;
                        break;
                    }
                    if (MenuInput.Submit() || MenuInput.AnyClick()) break;
                    idleTime += Time.unscaledDeltaTime;
                    float swayRot = m_newsIdleTiltSway
                        ? restTiltZ + Mathf.Sin(idleTime * 1.15f) * 0.65f
                        : 0f;
                    float swayY = Mathf.Sin(idleTime * 0.85f) * 3.5f;
                    float swayScale = 1f + Mathf.Sin(idleTime * 0.65f) * 0.004f;
                    m_newsPanel.localRotation = Quaternion.Euler(0f, 0f, swayRot);
                    m_newsPanel.anchoredPosition = new Vector2(0f, swayY);
                    m_newsPanel.localScale = Vector3.one * swayScale;
                    yield return null;
                }
            }

            m_hintGroup.alpha = 0f;
            m_hintGroup.gameObject.SetActive(false);
            UpdateHint(HintText);

            float outSeconds = skipped ? 0.09f : 0.22f;
            yield return FadeGroup(m_newsGroup, m_newsGroup.alpha, 0f, outSeconds);
            m_newsPanel.gameObject.SetActive(false);
            m_newsPanel.localScale = Vector3.one;
            m_newsPanel.localRotation = Quaternion.identity;
            m_newsPanel.anchoredPosition = Vector2.zero;
            if (m_newsPhotoRt != null)
            {
                StoryNewspaperPhoto.Release(m_newsPhotoRt);
                m_newsPhotoRt = null;
            }
            yield return Fade(m_dim, m_dim.color.a, 0f, outSeconds);
            m_bigShowing = false;
            SpecialGaugeHUD.Suppressed = gaugeWasSuppressed;
        }

        // 画像を拡大切り取りせず、縦横比を保って枠内に全体が収まるサイズ（Contain）へ合わせる
        void FitNewsPhotoRawContain(float photoAspect, float clipW, float clipH)
        {
            if (m_newsPhotoRaw == null) return;
            float safeAspect = photoAspect > 0.01f ? photoAspect : (16f / 10f);
            float clipAspect = clipW / Mathf.Max(1f, clipH);
            float fitW, fitH;
            if (safeAspect >= clipAspect)
            {
                fitW = clipW;
                fitH = clipW / safeAspect;
            }
            else
            {
                fitH = clipH;
                fitW = clipH * safeAspect;
            }
            var rt = m_newsPhotoRaw.rectTransform;
            rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = new Vector2(fitW, fitH);
        }

        void ApplyStaticPhotoToNews(Sprite sprite, bool applyNewsprintFilter, float clipW, float clipH, out float aspect, out Rect cropUv)
        {
            aspect = (float)StoryNewspaperPhoto.PhotoWidth / StoryNewspaperPhoto.PhotoHeight;
            cropUv = new Rect(0f, 0f, 1f, 1f);
            if (sprite == null) return;
            Rect r = sprite.textureRect;
            if (r.height > 1f) aspect = r.width / r.height;
            Rect baseUv = new Rect(
                r.x / sprite.texture.width,
                r.y / sprite.texture.height,
                r.width / sprite.texture.width,
                r.height / sprite.texture.height);
            cropUv = baseUv;

            m_newsImage.gameObject.SetActive(false);
            m_newsPhotoRaw.gameObject.SetActive(true);
            m_newsPhotoRaw.texture = sprite.texture;
            m_newsPhotoRaw.uvRect = baseUv;
            FitNewsPhotoRawContain(aspect, clipW, clipH);
            if (applyNewsprintFilter && m_newsPhotoMat != null)
            {
                m_newsPhotoMat.SetFloat("_ApplyFilter", 1f);
                m_newsPhotoRaw.material = m_newsPhotoMat;
            }
            else
            {
                m_newsPhotoRaw.material = null;
            }
        }

        void ApplyFallbackArtToNews(string artId, float clipW, float clipH, out float aspect, out Rect cropUv)
        {
            Sprite art = StoryNewspaperArt.Resolve(artId, null);
            ApplyStaticPhotoToNews(art, applyNewsprintFilter: false, clipW, clipH, out aspect, out cropUv);
        }

        void SetNewspaperPartsAlpha(float headlineAlpha, float imageAlpha, float bodyAlpha)
        {
            float ha = Mathf.Clamp01(headlineAlpha);
            float ia = Mathf.Clamp01(imageAlpha);
            float ba = Mathf.Clamp01(bodyAlpha);
            if (m_newsHeadlineGroup != null) m_newsHeadlineGroup.alpha = ha;
            if (m_newsSubheadGroup != null) m_newsSubheadGroup.alpha = ha;
            if (m_newsSubheadBarGroup != null) m_newsSubheadBarGroup.alpha = ha;
            if (m_newsImageGroup != null) m_newsImageGroup.alpha = ia;
            if (m_newsCaptionBgGroup != null) m_newsCaptionBgGroup.alpha = ia;
            if (m_newsCaptionGroup != null) m_newsCaptionGroup.alpha = ia;
            if (m_newsBodyGroup != null) m_newsBodyGroup.alpha = ba;
            if (m_newsSubBgGroup != null) m_newsSubBgGroup.alpha = ba;
            if (m_newsGogaiGroup != null) m_newsGogaiGroup.alpha = ba;
        }

        // プロローグ用：自動送り1行表示（Aで全文／即送り、Bでスキップ）
        // maxFadeInSeconds: フェードイン時間の上限指定（例：「父さん！！」は 0.12 秒以内）
        // emphasisPop: 表示直後に文字を 1.0 → 1.05 → 1.0（0.15秒）でわずかにスケール強調する
        public IEnumerator PlayAutoLine(StoryChapter chapter, StoryLine line, float totalSeconds,
                                        bool allowSkip = true, float maxFadeInSeconds = -1f, bool emphasisPop = false)
        {
            if (line == null) yield break;
            Build();
            m_bigShowing = true;
            m_skipped = false;

            bool gaugeWasSuppressed = SpecialGaugeHUD.Suppressed;
            SpecialGaugeHUD.Suppressed = true;

            m_smallPanel.gameObject.SetActive(false);
            m_bigPanel.gameObject.SetActive(true);
            UpdateHint(HintText);
            m_hintGroup.gameObject.SetActive(true);
            m_hintGroup.alpha = 0f;

            PrepareLine(chapter, line, big: true);
            // 最終文字色は必ず不透明度100%の生成り(#F5EEDC)を保証する
            if (!line.direction && !string.IsNullOrEmpty(line.speaker))
            {
                m_bigText.color = new Color(m_bandTextColor.r, m_bandTextColor.g, m_bandTextColor.b, 1f);
            }
            m_bigText.rectTransform.localScale = Vector3.one;
            m_bigGroup.alpha = 0f;

            // 帯とヒントをフェードイン（maxFadeInSeconds 指定時はその上限以内）
            float elapsed = 0f;
            float fadeSec = Mathf.Max(0.02f, m_bandFadeSeconds);
            float fadeInSec = maxFadeInSeconds > 0.01f ? Mathf.Min(fadeSec, maxFadeInSeconds) : fadeSec;
            while (elapsed < fadeInSec)
            {
                if (allowSkip && SkipPressed()) { m_skipped = true; break; }
                elapsed += Time.unscaledDeltaTime;
                float a = Mathf.Clamp01(elapsed / fadeInSec);
                m_bigGroup.alpha = a;
                m_hintGroup.alpha = a;
                yield return null;
            }
            m_bigGroup.alpha = 1f;
            m_hintGroup.alpha = 1f;

            if (!m_skipped)
            {
                int totalChars = m_bigText.textInfo.characterCount;
                float shown = 0f;
                float lineTime = fadeInSec;
                float popElapsed = 0f;
                const float popDuration = 0.15f;
                bool instantFinish = false;

                // 文字送り（emphasisPop 指定時は表示直後に 1.0 → 1.05 → 1.0 を 0.15 秒で実行）
                while (shown < totalChars)
                {
                    if (allowSkip && SkipPressed()) { m_skipped = true; break; }
                    if (AdvancePressed())
                    {
                        m_bigText.maxVisibleCharacters = totalChars;
                        break;
                    }
                    float dt = Time.unscaledDeltaTime;
                    lineTime += dt;
                    shown += m_charsPerSecond * dt;
                    m_bigText.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(shown), 0, totalChars);
                    if (emphasisPop && popElapsed < popDuration)
                    {
                        popElapsed += dt;
                        float pu = Mathf.Clamp01(popElapsed / popDuration);
                        float s = 1f + 0.05f * Mathf.Sin(pu * Mathf.PI);
                        m_bigText.rectTransform.localScale = Vector3.one * s;
                    }
                    yield return null;
                }
                m_bigText.maxVisibleCharacters = totalChars;

                if (!m_skipped)
                {
                    // 残り時間を自動待機（最低0.45秒は読めるように確保。Aで即送り）
                    float holdTarget = Mathf.Max(0.45f, Mathf.Max(0.6f, totalSeconds) - lineTime - fadeSec);
                    float held = 0f;
                    while (held < holdTarget && !instantFinish)
                    {
                        if (allowSkip && SkipPressed()) { m_skipped = true; break; }
                        if (AdvancePressed()) { instantFinish = true; break; }
                        float dt = Time.unscaledDeltaTime;
                        held += dt;
                        if (emphasisPop && popElapsed < popDuration)
                        {
                            popElapsed += dt;
                            float pu = Mathf.Clamp01(popElapsed / popDuration);
                            float s = 1f + 0.05f * Mathf.Sin(pu * Mathf.PI);
                            m_bigText.rectTransform.localScale = Vector3.one * s;
                        }
                        else if (emphasisPop)
                        {
                            m_bigText.rectTransform.localScale = Vector3.one;
                        }
                        yield return null;
                    }
                }
            }

            m_bigText.rectTransform.localScale = Vector3.one;
            if (m_skipped)
            {
                m_bigGroup.alpha = 0f;
                m_hintGroup.alpha = 0f;
            }
            else
            {
                yield return FadeBandAndHint(m_bigGroup.alpha, 0f, fadeSec);
            }
            m_bigPanel.gameObject.SetActive(false);
            m_hintGroup.alpha = 0f;
            m_hintGroup.gameObject.SetActive(false);
            m_bigShowing = false;
            SpecialGaugeHUD.Suppressed = gaugeWasSuppressed;
        }

        // プロローグ用：紙の音とともにスライドインし、見出し→写真→本文を0.5秒ずつフェードする自動進行だるま新聞
        public IEnumerator PlayPreludeNewspaper(StoryNewspaper paper, Sprite overridePhoto,
                                                float totalSeconds, float stepFadeSeconds,
                                                Action onSlideInSe = null,
                                                bool keepVisibleOnEnd = false)
        {
            if (paper == null || string.IsNullOrEmpty(paper.headline)) yield break;
            Build();
            m_bigShowing = true;
            m_skipped = false;

            ApplyNewspaperContent(paper, overridePhoto);
            m_newsPanel.gameObject.SetActive(true);

            UpdateHint(HintText);
            m_hintGroup.gameObject.SetActive(true);
            m_hintGroup.alpha = 1f;
            bool gaugeWasSuppressed = SpecialGaugeHUD.Suppressed;
            SpecialGaugeHUD.Suppressed = true;

            // スライドイン開始位置＆各要素は非表示から開始
            Vector2 startPos = new Vector2(0f, -900f);
            m_newsPanel.anchoredPosition = startPos;
            m_newsPanel.localRotation = Quaternion.Euler(0f, 0f, -3.5f);
            m_newsGroup.alpha = 1f;
            SetNewspaperPartsAlpha(0f, 0f, 0f);
            m_dim.color = new Color(m_dim.color.r, m_dim.color.g, m_dim.color.b, 0.72f);

            onSlideInSe?.Invoke();

            float step = Mathf.Max(0.15f, stepFadeSeconds);
            float slideSec = 0.42f;
            float total = Mathf.Max(slideSec + step * 3f + 0.5f, totalSeconds);
            float elapsed = 0f;
            bool revealAllNow = false;
            bool exitNow = false;

            while (elapsed < total && !exitNow)
            {
                if (SkipPressed())
                {
                    exitNow = true;
                    break;
                }
                if (AdvancePressed())
                {
                    bool fullyShown = revealAllNow || elapsed >= slideSec + step * 3f;
                    if (!fullyShown)
                    {
                        revealAllNow = true;
                        m_newsPanel.anchoredPosition = Vector2.zero;
                        m_newsPanel.localRotation = Quaternion.identity;
                        SetNewspaperPartsAlpha(1f, 1f, 1f);
                    }
                    else
                    {
                        exitNow = true;
                        break;
                    }
                }

                elapsed += Time.unscaledDeltaTime;
                if (!revealAllNow)
                {
                    float slideU = Mathf.Clamp01(elapsed / slideSec);
                    float ease = 1f - Mathf.Pow(1f - slideU, 3f);
                    m_newsPanel.anchoredPosition = Vector2.Lerp(startPos, Vector2.zero, ease);
                    m_newsPanel.localRotation = Quaternion.Euler(0f, 0f, Mathf.Lerp(-3.5f, 0f, ease));

                    float tAfterSlide = elapsed - slideSec;
                    float aHead = Mathf.Clamp01(tAfterSlide / step);
                    float aImg = Mathf.Clamp01((tAfterSlide - step) / step);
                    float aBody = Mathf.Clamp01((tAfterSlide - step * 2f) / step);
                    SetNewspaperPartsAlpha(aHead, aImg, aBody);
                }
                yield return null;
            }

            m_hintGroup.alpha = 0f;
            m_hintGroup.gameObject.SetActive(false);
            m_newsPanel.anchoredPosition = Vector2.zero;
            m_newsPanel.localRotation = Quaternion.identity;
            SetNewspaperPartsAlpha(1f, 1f, 1f);
            if (!keepVisibleOnEnd)
            {
                m_newsGroup.alpha = 0f;
                m_newsPanel.gameObject.SetActive(false);
                if (m_newsPhotoRt != null)
                {
                    StoryNewspaperPhoto.Release(m_newsPhotoRt);
                    m_newsPhotoRt = null;
                }
                m_dim.color = new Color(m_dim.color.r, m_dim.color.g, m_dim.color.b, 0f);
            }
            m_bigShowing = false;
            SpecialGaugeHUD.Suppressed = gaugeWasSuppressed;
        }

        //========================================
        // 1行の表示（文字送り）
        //========================================

        static StoryLine FirstLine(IList<StoryLine> lines)
        {
            if (lines == null) return null;
            foreach (var line in lines)
            {
                if (line != null && !line.HasChoice) return line;
            }
            return null;
        }

        // 文字送りを始める前の状態にする（フェードイン中に空の帯を見せないため）
        void PrepareLine(StoryChapter chapter, StoryLine line, bool big, bool showLastPage = false)
        {
            bool direction = line.direction || string.IsNullOrEmpty(line.speaker);
            bool hidePortrait = line.portrait == "none";
            bool showPortrait = ApplySpeakerAndGetPortraitShown(chapter, line.speaker, big, hidePortrait);
            StoryLineStarted?.Invoke(line);
            LineStarted?.Invoke(line.speaker);

            var text = big ? m_bigText : m_smallText;
            float size = direction ? Mathf.Max(26f, m_bandBodyFontSize * 0.88f) : m_bandBodyFontSize;
            text.enableAutoSizing = false;
            text.fontSize = size;
            text.fontSizeMax = size;
            text.fontStyle = FontStyles.Normal;
            text.color = direction ? m_narrationTextColor : m_bandTextColor;
            text.maxVisibleCharacters = 0;

            if (big)
            {
                BuildDialoguePages(text, line.text, BigBodyWidth(showPortrait), size, 2, m_bigPages);
                int pageIdx = showLastPage && m_bigPages.Count > 0 ? m_bigPages.Count - 1 : 0;
                string firstPage = m_bigPages.Count > 0 ? m_bigPages[pageIdx] : "";
                StoryButtonPrompt.Apply(text, firstPage, () => text.ForceMeshUpdate());
            }
            else
            {
                StoryButtonPrompt.Apply(text, line.text, () => text.ForceMeshUpdate());
            }
            text.ForceMeshUpdate();
        }

        static void BuildDialoguePages(TextMeshProUGUI target, string raw, float width, float fontSize, int maxLinesPerPage, List<string> outPages)
        {
            outPages.Clear();
            if (target == null || string.IsNullOrEmpty(raw))
            {
                outPages.Add(raw ?? "");
                return;
            }

            target.enableAutoSizing = false;
            target.fontSize = fontSize;
            StoryButtonPrompt.AttachSpriteAsset(target);
            // アウトライン幅・カーニング差で TMP 実描画が3行目へ溢れてクリップされるのを防ぐため安全マージンを取る
            float measureWidth = Mathf.Max(20f, width - 48f);

            string normalized = raw.Replace("\\n", "\n").Replace("\r\n", "\n").TrimEnd('\n', '\r');
            string[] paragraphs = normalized.Split('\n');
            var wrappedLines = new List<string>(paragraphs.Length + 2);

            for (int p = 0; p < paragraphs.Length; p++)
            {
                string para = paragraphs[p].Trim();
                if (string.IsNullOrEmpty(para))
                {
                    wrappedLines.Add("");
                    continue;
                }

                var phrases = SplitJapanesePhrases(para);
                string curLine = "";

                for (int k = 0; k < phrases.Count; k++)
                {
                    string ph = phrases[k];
                    if (string.IsNullOrEmpty(ph)) continue;

                    if (string.IsNullOrEmpty(curLine))
                    {
                        string trimmed = ph.TrimStart();
                        AppendMeasuredChunk(target, trimmed, measureWidth, ref curLine, wrappedLines);
                    }
                    else
                    {
                        string combined = curLine + ph;
                        if (target.GetPreferredValues(StoryButtonPrompt.Format(combined), 10000f, 1000f).x <= measureWidth)
                        {
                            curLine = combined;
                        }
                        else
                        {
                            wrappedLines.Add(curLine.TrimEnd());
                            curLine = "";
                            string trimmed = ph.TrimStart();
                            AppendMeasuredChunk(target, trimmed, measureWidth, ref curLine, wrappedLines);
                        }
                    }
                }

                if (!string.IsNullOrEmpty(curLine))
                    wrappedLines.Add(curLine.TrimEnd());
            }

            while (wrappedLines.Count > 1 && string.IsNullOrEmpty(wrappedLines[wrappedLines.Count - 1]))
                wrappedLines.RemoveAt(wrappedLines.Count - 1);

            if (wrappedLines.Count == 0)
            {
                outPages.Add("");
                return;
            }

            int linesPerPage = Mathf.Max(1, maxLinesPerPage);
            for (int i = 0; i < wrappedLines.Count; i += linesPerPage)
            {
                int take = Mathf.Min(linesPerPage, wrappedLines.Count - i);
                if (take == 1)
                {
                    outPages.Add(wrappedLines[i]);
                }
                else
                {
                    var pageSb = new System.Text.StringBuilder();
                    for (int j = 0; j < take; j++)
                    {
                        if (j > 0) pageSb.Append('\n');
                        pageSb.Append(wrappedLines[i + j]);
                    }
                    outPages.Add(pageSb.ToString());
                }
            }
        }

        // 1文節が横幅を超える極端に長い連続語句のみ、禁則を考慮して複数行に収める
        static void AppendMeasuredChunk(TextMeshProUGUI target, string chunk, float measureWidth, ref string curLine, List<string> wrappedLines)
        {
            if (string.IsNullOrEmpty(chunk)) return;
            if (target.GetPreferredValues(StoryButtonPrompt.Format(chunk), 10000f, 1000f).x <= measureWidth)
            {
                curLine = chunk;
                return;
            }

            // トークンが含まれない場合は文字単位で安全に折り返す
            if (chunk.IndexOf('{') >= 0 || chunk.IndexOf('<') >= 0)
            {
                curLine = chunk;
                return;
            }

            string acc = "";
            for (int i = 0; i < chunk.Length; i++)
            {
                char c = chunk[i];
                string next = acc + c;
                if (!string.IsNullOrEmpty(acc) && target.GetPreferredValues(next, 10000f, 1000f).x > measureWidth)
                {
                    wrappedLines.Add(acc);
                    acc = c.ToString();
                }
                else
                {
                    acc = next;
                }
            }
            curLine = acc;
        }

        IEnumerator ShowLine(StoryChapter chapter, StoryLine line, bool big, int index = -1,
                             Action<int, StoryLine> onLine = null, bool alreadyPrepared = false)
        {
            if (!alreadyPrepared) PrepareLine(chapter, line, big);
            var text = big ? m_bigText : m_smallText;

            // 行を出し始めたことを外へ知らせる（横断幕など、台詞に合わせて起こす演出用）
            if (onLine != null) onLine(index, line);

            // 演出イベント（行を出した瞬間）
            if (!string.IsNullOrEmpty(line.eventId)) StoryData.PlayEvent(line.eventId);

            int pageCount = big && m_bigPages.Count > 0 ? m_bigPages.Count : 1;
            for (int page = 0; page < pageCount; page++)
            {
                if (big && page > 0)
                {
                    text.maxVisibleCharacters = 0;
                    StoryButtonPrompt.Apply(text, m_bigPages[page], () => text.ForceMeshUpdate());
                    text.ForceMeshUpdate();
                }

                float shown = 0f;
                while (shown < text.textInfo.characterCount)
                {
                    if (SkipPressed()) { m_skipped = true; text.maxVisibleCharacters = int.MaxValue; DialogueSkipped?.Invoke(); yield break; }
                    if (AdvancePressed()) break;   // 全文表示（この押下では次へ進まない）
                    shown += m_charsPerSecond * Time.unscaledDeltaTime;
                    int totalNow = text.textInfo.characterCount;
                    text.maxVisibleCharacters = Mathf.Clamp(Mathf.FloorToInt(shown), 0, totalNow);
                    yield return null;
                }
                text.maxVisibleCharacters = int.MaxValue;

                if (page == pageCount - 1)
                    StoryLineTextCompleted?.Invoke(line);

                // 表示し終わったら次へ（入力待ち。全文表示に使った押下とは別の押下を待つ）
                if (big)
                {
                    while (true)
                    {
                        if (SkipPressed()) { m_skipped = true; DialogueSkipped?.Invoke(); yield break; }
                        if (AdvancePressed()) break;
                        yield return null;
                    }
                }
            }
        }

        void ApplySpeaker(StoryChapter chapter, string speakerId, bool big, bool hidePortrait = false)
        {
            ApplySpeakerAndGetPortraitShown(chapter, speakerId, big, hidePortrait);
        }

        bool ApplySpeakerAndGetPortraitShown(StoryChapter chapter, string speakerId, bool big, bool hidePortrait = false)
        {
            bool direction = string.IsNullOrEmpty(speakerId);
            string name = direction ? "" : StoryData.SpeakerName(chapter, speakerId);
            Color lineColor = StorySettings.ResolveSpeakerColorStatic(name);

            if (big)
            {
                ApplyBandHeader(m_bigPlate, m_bigName, m_speakerLineRect, m_speakerLine, name, lineColor, direction);

                // 話者アイコン（丸いポートレート枠）は既定 OFF。将来フラグ ON かつ画像ありのときのみ表示
                var sprite = (direction || hidePortrait || !m_bandShowPortrait) ? null : StoryData.Portrait(chapter, speakerId);
                bool showPortrait = m_bandShowPortrait && !direction && !hidePortrait && sprite != null;
                if (m_portrait != null) m_portrait.gameObject.SetActive(showPortrait);
                if (m_portraitFace != null)
                {
                    m_portraitFace.enabled = showPortrait;
                    if (showPortrait)
                    {
                        m_portraitFace.sprite = sprite;
                        m_portraitFace.color = Color.white;
                        m_portraitFace.preserveAspect = true;
                    }
                }
                if (m_portrait != null && showPortrait)
                {
                    m_portrait.color = new Color(0.12f, 0.12f, 0.16f, 0.85f);
                }
                ApplyBandContentRect(showPortrait);
                return showPortrait;
            }
            else
            {
                if (m_smallPlate != null) m_smallPlate.gameObject.SetActive(!direction);
                if (m_smallName != null)
                {
                    m_smallName.text = direction ? "" : name;
                    m_smallName.color = direction ? m_bandTextColor : Color.Lerp(lineColor, Color.white, 0.25f);
                }
                if (m_smallSpeakerLine != null)
                {
                    m_smallSpeakerLine.color = direction ? new Color(1f, 0.82f, 0.28f, 1f) : lineColor;
                }
                return false;
            }
        }

        void ApplyBandHeader(RectTransform plate, TextMeshProUGUI nameText, RectTransform lineRect, Image lineImg, string name, Color lineColor, bool direction)
        {
            if (plate != null) plate.gameObject.SetActive(!direction);
            if (nameText != null)
            {
                nameText.text = name;
                nameText.color = m_bandTextColor;
                if (!direction)
                {
                    nameText.ForceMeshUpdate();
                    float lineWidth = Mathf.Clamp(nameText.preferredWidth + 24f, 64f, 620f);
                    if (lineRect != null)
                        lineRect.sizeDelta = new Vector2(lineWidth, m_bandSpeakerLineHeight);
                }
            }
            if (lineImg != null) lineImg.color = lineColor;
        }

        //========================================
        // 補助
        //========================================

        IEnumerator Fade(Image image, float from, float to, float time)
        {
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / Mathf.Max(0.01f, time))
            {
                float a = Mathf.Lerp(from, to, Mathf.Clamp01(t));
                image.color = new Color(image.color.r, image.color.g, image.color.b, a);
                yield return null;
            }
            image.color = new Color(image.color.r, image.color.g, image.color.b, to);
        }

        IEnumerator FadeGroup(CanvasGroup group, float from, float to, float time)
        {
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / Mathf.Max(0.01f, time))
            {
                group.alpha = Mathf.Lerp(from, to, Mathf.Clamp01(t));
                yield return null;
            }
            group.alpha = to;
        }

#if UNITY_EDITOR
        // エディタ専用：だるま新聞を本編と同じレイアウト・写真撮影・シェーダーで 1920x1080 PNG にレンダリングする
        public static bool CaptureNewspaperToPng(StoryNewspaper paper, string outputPngPath, int width = 1920, int height = 1080)
        {
            if (paper == null || string.IsNullOrEmpty(paper.headline) || string.IsNullOrEmpty(outputPngPath))
                return false;

            const int uiCaptureLayer = 31;
            var hostGo = new GameObject("NewspaperScreenshotHost");
            var runner = hostGo.AddComponent<DialogueRunner>();
            var camGo = new GameObject("NewspaperScreenshotCamera");
            RenderTexture rt = null;
            Texture2D tex = null;

            try
            {
                runner.Build();
                runner.ApplyNewspaperContent(paper);

                if (runner.m_dim != null)
                {
                    runner.m_dim.color = new Color(0.04f, 0.02f, 0.01f, 0.82f);
                    runner.m_dim.gameObject.SetActive(true);
                }
                if (runner.m_hintGroup != null) runner.m_hintGroup.gameObject.SetActive(false);
                if (runner.m_newsPanel != null)
                {
                    runner.m_newsPanel.gameObject.SetActive(true);
                    runner.m_newsPanel.anchoredPosition = Vector2.zero;
                    runner.m_newsPanel.localScale = Vector3.one;
                    runner.m_newsPanel.localRotation = Quaternion.identity;
                }
                if (runner.m_newsGroup != null) runner.m_newsGroup.alpha = 1f;
                runner.SetNewspaperPartsAlpha(1f, 1f, 1f);

                rt = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32)
                {
                    name = "NewsCaptureRT",
                    antiAliasing = 2,
                };
                rt.Create();

                var cam = camGo.AddComponent<Camera>();
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = new Color(0.05f, 0.04f, 0.03f, 1f);
                cam.orthographic = true;
                cam.orthographicSize = 5f;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 20f;
                cam.cullingMask = 1 << uiCaptureLayer;
                cam.targetTexture = rt;
                cam.transform.position = new Vector3(4800f, 0f, -5f);
                cam.transform.rotation = Quaternion.identity;

                var canvas = runner.m_root != null ? runner.m_root.GetComponent<Canvas>() : null;
                if (canvas != null)
                {
                    canvas.renderMode = RenderMode.ScreenSpaceCamera;
                    canvas.worldCamera = cam;
                    canvas.planeDistance = 2f;
                    SetLayerRecursiveEditor(canvas.gameObject, uiCaptureLayer);
                }

                Canvas.ForceUpdateCanvases();
                if (runner.m_newsHeadline != null) runner.m_newsHeadline.ForceMeshUpdate(true, true);
                if (runner.m_newsSubhead != null) runner.m_newsSubhead.ForceMeshUpdate(true, true);
                if (runner.m_newsBody != null) runner.m_newsBody.ForceMeshUpdate(true, true);
                if (runner.m_newsSubHeader != null) runner.m_newsSubHeader.ForceMeshUpdate(true, true);
                if (runner.m_newsSubBody != null) runner.m_newsSubBody.ForceMeshUpdate(true, true);
                if (runner.m_newsCaption != null) runner.m_newsCaption.ForceMeshUpdate(true, true);
                Canvas.ForceUpdateCanvases();

                cam.Render();

                var prevActive = RenderTexture.active;
                RenderTexture.active = rt;
                tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
                tex.ReadPixels(new Rect(0, 0, width, height), 0, 0);
                tex.Apply();
                RenderTexture.active = prevActive;

                string dir = System.IO.Path.GetDirectoryName(outputPngPath);
                if (!string.IsNullOrEmpty(dir) && !System.IO.Directory.Exists(dir))
                    System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllBytes(outputPngPath, tex.EncodeToPNG());
                return true;
            }
            finally
            {
                if (tex != null) DestroyImmediate(tex);
                if (rt != null) { rt.Release(); DestroyImmediate(rt); }
                if (camGo != null) DestroyImmediate(camGo);
                if (runner != null)
                {
                    if (runner.m_newsPhotoRt != null)
                    {
                        StoryNewspaperPhoto.Release(runner.m_newsPhotoRt);
                        runner.m_newsPhotoRt = null;
                    }
                    if (runner.m_root != null) DestroyImmediate(runner.m_root.gameObject);
                }
                if (hostGo != null) DestroyImmediate(hostGo);
            }
        }

        static void SetLayerRecursiveEditor(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            var t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursiveEditor(t.GetChild(i).gameObject, layer);
        }
#endif
    }
}
