using UnityEngine;

namespace Yurube.Story
{
    // ストーリーの調整値。Assets/Yurube/Story/Resources/StorySettings.asset（無くても動く）
    // メニューの「Assets > Create > Daruma > Story Settings」で作り、Resources フォルダに置くと読み込まれる。
    // 会話の文字送り速度・小さいウィンドウの表示時間・背景の暗さを、コードを変えずに調整できる。
    [CreateAssetMenu(menuName = "Daruma/Story Settings", fileName = "StorySettings")]
    public class StorySettings : ScriptableObject
    {
        [Header("会話")]
        [Tooltip("1秒あたりに表示する文字数（大きいほど速い）")]
        [SerializeField, Min(1f)] float m_charsPerSecond = 34f;
        [Tooltip("対戦中の小さいウィンドウを自動で閉じるまでの秒数")]
        [SerializeField, Min(0.5f)] float m_smallSeconds = 3.0f;
        [Tooltip("大きいウィンドウのとき、背景を暗くする濃さ")]
        [SerializeField, Range(0f, 0.9f)] float m_dimAlpha = 0.62f;
        [Tooltip("必殺技の覚醒イベントが、対戦開始から自動で起きるまでの秒数（保険。ストックが残り1になれば早く起きる）")]
        [SerializeField, Min(5f)] float m_awakeningSeconds = 90f;
        [Tooltip("序章ゲージチュートリアル：手順1のあと時間経過の説明を出すまでの秒数（仮の初期値は15秒）")]
        [SerializeField, Min(1f)] float m_gaugeTimeHintSeconds = 15f;
        [Tooltip("チュートリアルCPUの積み木の上限（0 なら章データの cpuBlockLimit を使う）")]
        [SerializeField, Min(0)] int m_tutorialCpuBlockLimit;
        [Tooltip("会話カメラが S_DOLL_FAR（窓際の人形）へ寄るときのブレンド秒数")]
        [SerializeField, Min(0.05f)] float m_dollFarBlendSeconds = 0.8f;
        [Tooltip("だるま人形がカタと小さく揺れる往復の秒数")]
        [SerializeField, Min(0.05f)] float m_dollShakeSeconds = 0.5f;
        [Tooltip("章選択画面で、次の章が初めて解放されるときの演出秒数")]
        [SerializeField, Min(0.2f)] float m_unlockAnimSeconds = 1.4f;

        [System.Serializable]
        public struct MemberStackConfig
        {
            public string id;
            [Min(0)] public int stackCount;
        }

        [System.Serializable]
        public struct SpeakerColorEntry
        {
            public string speakerName;
            public Color color;
        }

        [System.Serializable]
        public struct PreludeBlockLaunch
        {
            public Vector3 velocity;
            public Vector3 angularVelocity;
        }

        static readonly PreludeBlockLaunch[] DefaultKingBlockLaunches = new[]
        {
            // [0] 上段（Block_1）：大きく右奥へ弾け飛ぶ
            new PreludeBlockLaunch { velocity = new Vector3(4.2f, 3.3f, 2.6f), angularVelocity = new Vector3(6.5f, 4.0f, -9.0f) },
            // [1] 下段（Block_0）：衝撃の向きどおり王の右後ろ（奥側）へ転がって止まり、顔アップ時に王の前面へ被らず画面端に残る
            new PreludeBlockLaunch { velocity = new Vector3(2.4f, 1.35f, 0.25f), angularVelocity = new Vector3(4.5f, -3.2f, -6.5f) },
        };

        // 既定の帯スタイル・話者色（StorySettings.asset が無い／未保存でも同じ見た目で動作させる）
        public static readonly Color DefaultBandColor = new Color(10f / 255f, 10f / 255f, 18f / 255f, 0.78f);       // #0A0A12 a=0.78
        public static readonly Color DefaultBandTextColor = new Color(245f / 255f, 238f / 255f, 220f / 255f, 1f);     // #F5EEDC
        public static readonly Color DefaultNarrationColor = new Color(184f / 255f, 178f / 255f, 160f / 255f, 1f);    // #B8B2A0

        static readonly SpeakerColorEntry[] DefaultSpeakerColors = new[]
        {
            new SpeakerColorEntry { speakerName = "父", color = new Color(142f / 255f, 27f / 255f, 27f / 255f, 1f) },           // #8E1B1B
            new SpeakerColorEntry { speakerName = "幼きあつだる", color = new Color(217f / 255f, 53f / 255f, 43f / 255f, 1f) }, // #D9352B
            new SpeakerColorEntry { speakerName = "あつだる", color = new Color(217f / 255f, 53f / 255f, 43f / 255f, 1f) },     // #D9352B
            new SpeakerColorEntry { speakerName = "だるきんぐ", color = new Color(122f / 255f, 63f / 255f, 160f / 255f, 1f) },  // #7A3FA0
            new SpeakerColorEntry { speakerName = "だるげんき", color = new Color(232f / 255f, 185f / 255f, 48f / 255f, 1f) },  // #E8B930
            new SpeakerColorEntry { speakerName = "だるクール", color = new Color(58f / 255f, 111f / 255f, 216f / 255f, 1f) },  // #3A6FD8
            new SpeakerColorEntry { speakerName = "ちえだる", color = new Color(63f / 255f, 164f / 255f, 106f / 255f, 1f) },    // #3FA46A
            new SpeakerColorEntry { speakerName = "いわだる", color = new Color(138f / 255f, 143f / 255f, 150f / 255f, 1f) },   // #8A8F96
            new SpeakerColorEntry { speakerName = "へびだる", color = new Color(46f / 255f, 139f / 255f, 139f / 255f, 1f) },    // #2E8B8B
        };

        [Header("会話帯（全場面共通）")]
        [Tooltip("画面高さに対する帯の高さ割合（既定 0.18 = 画面下約18%、2行まで収まる）")]
        [SerializeField, Range(0.10f, 0.35f)] float m_bandHeightRatio = 0.18f;
        [Tooltip("帯の背景色と不透明度（既定 #0A0A12、不透明度 0.78）")]
        [SerializeField] Color m_bandColor = new Color(10f / 255f, 10f / 255f, 18f / 255f, 0.78f);
        [Tooltip("帯の上端に向かって不透明度が下がるグラデーションの高さ割合（既定 0.20 = 帯高さの20%）")]
        [SerializeField, Range(0f, 0.5f)] float m_bandTopGradientRatio = 0.20f;
        [Tooltip("本文・話者名の文字色（既定 生成り #F5EEDC）")]
        [SerializeField] Color m_bandTextColor = new Color(245f / 255f, 238f / 255f, 220f / 255f, 1f);
        [Tooltip("本文の文字サイズ（既定 48 = 従来の約1.3倍・1行約30文字で折り返し）")]
        [SerializeField, Min(20f)] float m_bandBodyFontSize = 48f;
        [Tooltip("本文・話者名のTMP黒アウトライン太さ（既定 0.30）")]
        [SerializeField, Range(0f, 0.4f)] float m_bandOutlineWidth = 0.30f;
        [Tooltip("画面幅に対する左右余白の割合（既定 0.10 = 左右各10%）")]
        [SerializeField, Range(0.02f, 0.25f)] float m_bandSideMarginRatio = 0.10f;
        [Tooltip("話者名の下に引く話者色ラインの高さ（px、既定 3）")]
        [SerializeField, Range(1f, 6f)] float m_bandSpeakerLineHeight = 3f;
        [Tooltip("帯の表示／非表示フェード秒数（unscaledDeltaTime、既定 0.15）")]
        [SerializeField, Min(0.02f)] float m_bandFadeSeconds = 0.15f;
        [Tooltip("話者アイコン（丸いポートレート枠）を表示するか（将来用フラグ。初期値 OFF）")]
        [SerializeField] bool m_bandShowPortrait;

        [Header("話者色テーブル（話者名で検索・後から追加可能）")]
        [Tooltip("未登録の話者・ト書き用の既定色（既定 #B8B2A0 淡い生成り）")]
        [SerializeField] Color m_defaultSpeakerColor = new Color(184f / 255f, 178f / 255f, 160f / 255f, 1f);
        [Tooltip("話者名とライン色の対応表")]
        [SerializeField] SpeakerColorEntry[] m_speakerColors = new[]
        {
            new SpeakerColorEntry { speakerName = "父", color = new Color(142f / 255f, 27f / 255f, 27f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "幼きあつだる", color = new Color(217f / 255f, 53f / 255f, 43f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "あつだる", color = new Color(217f / 255f, 53f / 255f, 43f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "だるきんぐ", color = new Color(122f / 255f, 63f / 255f, 160f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "だるげんき", color = new Color(232f / 255f, 185f / 255f, 48f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "だるクール", color = new Color(58f / 255f, 111f / 255f, 216f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "ちえだる", color = new Color(63f / 255f, 164f / 255f, 106f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "いわだる", color = new Color(138f / 255f, 143f / 255f, 150f / 255f, 1f) },
            new SpeakerColorEntry { speakerName = "へびだる", color = new Color(46f / 255f, 139f / 255f, 139f / 255f, 1f) },
        };

        [Header("会話の部員見た目")]
        [Tooltip("会話シーン（部室）での各キャラクターの積み木段数（仮の見た目。初期値は3段）")]
        [SerializeField] MemberStackConfig[] m_roomMemberStacks = new[]
        {
            new MemberStackConfig { id = "kidaru", stackCount = 3 },
            new MemberStackConfig { id = "midaru", stackCount = 3 },
            new MemberStackConfig { id = "akadaru", stackCount = 3 },
            new MemberStackConfig { id = "aodaru", stackCount = 3 },
        };

        [Header("打ち返しチュートリアル")]
        [Tooltip("プレイヤーへ向かう積み木が来ないとき、補助で飛ばすまでの秒数（旧互換）")]
        [SerializeField, Min(3f)] float m_reflectAssistSeconds = 6f;
        [Tooltip("補助で飛ばす積み木の速さ（m/s）")]
        [SerializeField, Min(1f)] float m_reflectAssistSpeed = 18f;
        [Tooltip("チュートリアル中、いわだるがプレイヤーへ積み木を飛ばす間隔（秒・目安5秒）")]
        [SerializeField, Min(1f)] float m_reflectThrowInterval = 5f;
        [Tooltip("指示文の表示からボタン表示つきヒントを強めに出すまでの秒数（秒・目安15秒）")]
        [SerializeField, Min(3f)] float m_reflectHintSeconds = 15f;
        [Tooltip("さらに未達成のとき、連続で積み木を飛ばし始めるまでの秒数（秒・目安30秒）")]
        [SerializeField, Min(5f)] float m_reflectRapidSeconds = 30f;
        [Tooltip("連続発射モード中の発射間隔（秒・目安2秒）")]
        [SerializeField, Min(0.8f)] float m_reflectRapidInterval = 2f;

        [Header("連鎖チュートリアル")]
        [Tooltip("連鎖が起きないときに、操作バナーを強調するまでの秒数")]
        [SerializeField, Min(3f)] float m_chainHintSeconds = 30f;
        [Tooltip("強調してから、さらにこの秒数たっても起きないときに積み木を出す（合計 75 秒が既定）")]
        [SerializeField, Min(3f)] float m_chainAssistSeconds = 45f;

        [Header("必殺技イベント（追い詰められたら撃つ）")]
        [Tooltip("操作プロンプトを出しておく秒数。必殺技を使えば早く消える")]
        [SerializeField, Min(1f)] float m_specialPromptSeconds = 10f;
        [Tooltip("章データの時間保険を、Inspector から強制的に有効にする")]
        [SerializeField] bool m_specialFallbackEnabled;
        [Tooltip("時間保険の秒数（章データの timeSeconds が 0 のときに使う）")]
        [SerializeField, Min(5f)] float m_specialFallbackSeconds = 90f;
        [Tooltip("リトライ後に、ストック1でゲージ満タン＋READY＋プロンプトの補助を出す")]
        [SerializeField] bool m_specialReplayAssist = true;

        [Header("章の上書き（0 なら章データ）")]
        [Tooltip("章データのストック数の既定値を上書きする（0 なら章データ。CPU個別の stocks は優先）")]
        [SerializeField, Min(0)] int m_overrideStocks;
        [Tooltip("CPUの強さを上書きする（0 なら章データ。1〜3）")]
        [SerializeField, Min(0)] int m_overrideCpuLevel;
        [Tooltip("CPUの積み木の上限を上書きする（0 なら章データ）")]
        [SerializeField, Min(0)] int m_overrideCpuBlockLimit;

        [Header("演出エフェクト（VFX）")]
        [Tooltip("ストーリーカットシーン用エフェクトのカタログ（Yurube/ストーリーエフェクト/一括生成 で自動設定）")]
        [SerializeField] Yurube.Story.Vfx.StoryVfxCatalog m_vfxCatalog;

        [Header("プロローグ演出（八年前の槌音）")]
        [Tooltip("0.0〜2.5秒：タイトル表示（黒背景フェードイン／アウト）の秒数")]
        [SerializeField, Min(0.5f)] float m_preludeTitleSeconds = 2.5f;
        [Tooltip("2.5〜5.5秒：スポット点灯・逆光シルエット・カメラ前進・左下キャプションの秒数")]
        [SerializeField, Min(0.5f)] float m_preludeSpotRevealSeconds = 3.0f;
        [Tooltip("5.5〜7.0秒：父の台詞を自動で送るまでの秒数")]
        [SerializeField, Min(0.5f)] float m_preludeFatherLineSeconds = 1.5f;
        [Tooltip("7.0〜9.5秒：槌を振る〜連鎖崩壊パートの総秒数")]
        [SerializeField, Min(0.8f)] float m_preludeSwingSeconds = 2.5f;
        [Tooltip("槌を振った瞬間のヒットストップ秒数（実時間）")]
        [SerializeField, Range(0f, 0.3f)] float m_preludeSwingHitStopSeconds = 0.08f;
        [Tooltip("槌を振った瞬間のカメラ揺れ強さ")]
        [SerializeField, Range(0f, 1.5f)] float m_preludeSwingShakeAmount = 0.28f;
        [Tooltip("積み木崩壊時のスロー倍率（TimeStop経由）")]
        [SerializeField, Range(0.1f, 1f)] float m_preludeCollapseSlowScale = 0.3f;
        [Tooltip("積み木崩壊時のスロー継続秒数（実時間）")]
        [SerializeField, Min(0.1f)] float m_preludeCollapseSlowSeconds = 1.0f;
        [Tooltip("9.5〜11.0秒：だるきんぐの台詞を自動で送るまでの秒数")]
        [SerializeField, Min(0.5f)] float m_preludeKingLineSeconds = 1.5f;
        [Tooltip("11.0〜12.0秒：照明一斉消灯〜暗転の秒数")]
        [SerializeField, Min(0.2f)] float m_preludeBlackoutSeconds = 1.0f;
        [Tooltip("12.0〜14.0秒：暗闇で鋭い金属音が鳴るまでの待ち秒数")]
        [SerializeField, Min(0.05f)] float m_preludeDarkMetalDelay = 0.45f;
        [Tooltip("金属音のあとの無音秒数")]
        [SerializeField, Min(0.1f)] float m_preludeDarkSilenceAfterMetal = 0.8f;
        [Tooltip("14.0〜15.5秒：幼きあかだるの叫び台詞を自動で送るまでの秒数")]
        [SerializeField, Min(0.5f)] float m_preludeKidLineSeconds = 1.5f;
        [Tooltip("15.5〜17.0秒：明かりがゆっくり戻り、床の槌が見えるまでの秒数")]
        [SerializeField, Min(0.3f)] float m_preludeLightsReturnSeconds = 1.5f;
        [Tooltip("24.0〜25.0秒：拾った瞬間の白光→暗転と余韻の秒数")]
        [SerializeField, Min(0.3f)] float m_preludePickupFlashSeconds = 1.0f;
        [Tooltip("25.0〜29.0秒：だるま新聞（号外）の自動進行秒数")]
        [SerializeField, Min(1.5f)] float m_preludeNewspaperSeconds = 4.0f;
        [Tooltip("だるま新聞の見出し→写真→本文のフェード間隔（秒）")]
        [SerializeField, Min(0.1f)] float m_preludeNewspaperStepFadeSeconds = 0.5f;
        [Tooltip("29.0〜30.0秒：章選択へ戻る黒フェードの秒数")]
        [SerializeField, Min(0.1f)] float m_preludeExitBlackFadeSeconds = 0.5f;
        [Tooltip("プロローグだるま新聞の写真差し替えスロット（未設定なら JSON の image または仮イラストを使用）")]
        [SerializeField] Sprite m_preludeNewspaperPhoto;

        [Header("プロローグ操作パート（槌を拾う）")]
        [Tooltip("槌を拾うボタン長押し秒数（初回）")]
        [SerializeField, Min(0.1f)] float m_preludePickupHoldSeconds = 0.6f;
        [Tooltip("再プレイ（クリア済み）時のボタン長押し秒数")]
        [SerializeField, Min(0.05f)] float m_preludeReplayPickupHoldSeconds = 0.3f;
        [Tooltip("再プレイ（クリア済み）時は長押しせず自動で拾う扱いにする")]
        [SerializeField] bool m_preludeReplayAutoPickup;
        [Tooltip("放置時に操作アイコンを点滅させ始める秒数")]
        [SerializeField, Min(1f)] float m_preludePickupIdleBlinkSeconds = 8.0f;
        [Tooltip("放置時に自動で拾った扱いにして進める秒数")]
        [SerializeField, Min(3f)] float m_preludePickupAutoCompleteSeconds = 20.0f;
        [Tooltip("拾った瞬間のヒットストップ秒数（実時間）")]
        [SerializeField, Range(0f, 0.3f)] float m_preludePickupHitStopSeconds = 0.1f;
        [Tooltip("槌に近づいたときの最大ビネット濃さ")]
        [SerializeField, Range(0f, 0.95f)] float m_preludePickupMaxVignette = 0.72f;
        [Tooltip("槌へ向かう基本接近速度（進行度/秒）")]
        [SerializeField, Min(0.05f)] float m_preludePickupApproachSpeed = 0.36f;
        [Tooltip("槌に近づいたときの最低速度倍率（重さ演出）")]
        [SerializeField, Range(0.1f, 1f)] float m_preludePickupMinSpeedFactor = 0.35f;
        [Tooltip("明かりが戻り始めてから「A 長押しで拾う」プロンプトが出るまでの遅延（秒）")]
        [SerializeField, Min(0.1f)] float m_preludePickupPromptDelaySeconds = 0.80f;
        [Tooltip("プロンプトのフェードイン秒数")]
        [SerializeField, Min(0.05f)] float m_preludePickupPromptFadeSeconds = 0.20f;
        [Tooltip("プロンプト表示直後に長押し入力を無視する誤爆防止秒数")]
        [SerializeField, Min(0f)] float m_preludePickupInputIgnoreSeconds = 0.30f;
        [Tooltip("ボタンを途中で離したときにゲージと連動演出が0に戻る秒数")]
        [SerializeField, Min(0.05f)] float m_preludePickupReleaseReturnSeconds = 0.30f;
        [Tooltip("長押し0のときの基準ビネット濃さ")]
        [SerializeField, Range(0f, 0.7f)] float m_preludePickupBaseVignette = 0.24f;
        [Tooltip("長押し進行0→1でカメラが槌へ前進する最大割合（既定 0.10 = 約10%）")]
        [SerializeField, Range(0f, 0.35f)] float m_preludePickupHoldCameraForwardRatio = 0.10f;
        [Tooltip("長押し0のときの被写界深度F値（軽いぼけ）")]
        [SerializeField, Range(1f, 16f)] float m_preludePickupDofLightAperture = 9.0f;
        [Tooltip("長押し1のときの被写界深度F値（強いぼけ・槌だけにピント）")]
        [SerializeField, Range(0.8f, 10f)] float m_preludePickupDofStrongAperture = 1.6f;
        [Tooltip("長押し開始時の心臓音SE間隔（秒）")]
        [SerializeField, Min(0.2f)] float m_preludePickupHeartbeatStartInterval = 1.0f;
        [Tooltip("長押し完了間際の心臓音SE間隔（秒）")]
        [SerializeField, Min(0.15f)] float m_preludePickupHeartbeatEndInterval = 0.5f;
        [Tooltip("長押し中のコントローラ振動を有効にするか（対応機器のみ）")]
        [SerializeField] bool m_preludePickupEnableHaptics = true;
        [Tooltip("長押し開始時の弱い振動パルス強さ")]
        [SerializeField, Range(0f, 1f)] float m_preludePickupHapticsMin = 0.08f;
        [Tooltip("長押し完了間際の振動パルス強さ")]
        [SerializeField, Range(0f, 1f)] float m_preludePickupHapticsMax = 0.42f;
        [Tooltip("長押し進行度(0→1)に対するビネット・ぼけ・カメラ・心臓音・振動の連動カーブ")]
        [SerializeField] AnimationCurve m_preludePickupLinkCurve = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);
        [Tooltip("拾った瞬間の白閃光の最大不透明度（既定 0.80）")]
        [SerializeField, Range(0f, 1f)] float m_preludePickupWhiteFlashAlpha = 0.80f;
        [Tooltip("拾った瞬間の白閃光が消える秒数（既定 0.30）")]
        [SerializeField, Min(0.12f)] float m_preludePickupWhiteFlashSeconds = 0.30f;
        [Tooltip("拾った瞬間のカメラ沈み込み量（m、既定 0.05 = 5cm）")]
        [SerializeField, Range(0f, 0.3f)] float m_preludePickupCameraDipMeters = 0.05f;
        [Tooltip("カメラの沈み込みが戻る秒数（既定 0.15）")]
        [SerializeField, Min(0.05f)] float m_preludePickupCameraDipReturnSeconds = 0.15f;
        [Tooltip("拾った瞬間に槌が手前上方へ持ち上がる距離（m）")]
        [SerializeField, Range(0f, 0.8f)] float m_preludePickupHammerLiftMeters = 0.28f;
        [Tooltip("拾った瞬間にビネットを解除する秒数（既定 0.30）")]
        [SerializeField, Min(0.05f)] float m_preludePickupVignetteClearSeconds = 0.30f;
        [Tooltip("拾い完了から新聞シーンへの黒フェード開始までの時間（既定 0.50）")]
        [SerializeField, Min(0.1f)] float m_preludePickupBlackFadeDelaySeconds = 0.50f;
        [Tooltip("新聞シーンへ移る黒フェードの秒数（既定 0.30）")]
        [SerializeField, Min(0.05f)] float m_preludePickupBlackFadeSeconds = 0.30f;

        [Header("プロローグ照明消灯演出（約1.0秒）")]
        [Tooltip("t=0〜0.15：明滅で最初に落とすライト強度（0〜1、既定 0.60）")]
        [SerializeField, Range(0f, 1f)] float m_preludeFlickerDropIntensity = 0.60f;
        [Tooltip("t=0〜0.15：最初の明滅低下にかける秒数")]
        [SerializeField, Min(0.03f)] float m_preludeFlickerDropSeconds = 0.15f;
        [Tooltip("t=0.15〜0.35：フリッカーで戻るライト強度（0〜1、既定 0.80）")]
        [SerializeField, Range(0f, 1f)] float m_preludeFlickerRecoverIntensity = 0.80f;
        [Tooltip("t=0.15〜0.35：フリッカー復帰にかける秒数")]
        [SerializeField, Min(0.03f)] float m_preludeFlickerRecoverSeconds = 0.20f;
        [Tooltip("t=0.35：一斉消灯時の小さな画面揺れ強さ")]
        [SerializeField, Range(0f, 1f)] float m_preludeLightsOutShakeAmount = 0.22f;
        [Tooltip("t=0.35〜1.0：一斉消灯後の完全暗闇＋どよめき残響の秒数")]
        [SerializeField, Min(0.1f)] float m_preludeLightsOutDarkHoldSeconds = 0.65f;

        [Header("プロローグ打撃→崩壊演出（t=-0.5〜3.5秒）")]
        [Tooltip("t=-0.5〜0：振りかぶり＋カメラ引きの秒数")]
        [SerializeField, Min(0.1f)] float m_preludeWindupSeconds = 0.45f;
        [Tooltip("t=0.08〜0.9：積み木飛翔・カメラ追従の実時間（秒）")]
        [SerializeField, Min(0.2f)] float m_preludeFlyDurationSeconds = 0.82f;
        [Tooltip("積み木飛翔中および命中直後のスロー倍率")]
        [SerializeField, Range(0.1f, 1f)] float m_preludeFlySlowScale = 0.30f;
        [Tooltip("t=0.9：命中時のヒットストップ秒数（実時間）")]
        [SerializeField, Range(0f, 0.3f)] float m_preludeImpactHitStopSeconds = 0.10f;
        [Tooltip("命中ヒットストップ解除後、スロー(0.3倍)を維持する秒数（実時間）")]
        [SerializeField, Min(0.05f)] float m_preludeImpactSlowHoldSeconds = 0.50f;
        [Tooltip("スロー(0.3倍)から等倍(1.0)へイーズアウトして戻す秒数（実時間）")]
        [SerializeField, Min(0.05f)] float m_preludeSlowEaseOutSeconds = 0.40f;
        [Tooltip("だるきんぐの積み木が上から順に外れる連鎖間隔（秒）")]
        [SerializeField, Min(0.02f)] float m_preludeChainDelaySeconds = 0.12f;
        [Tooltip("だるきんぐ本体（頭）が床の高さまで落ちるイーズイン秒数")]
        [SerializeField, Min(0.04f)] float m_preludeKingDropSeconds = 0.15f;
        [Tooltip("t=1.8〜3.0：破片が転がって止まり、埃が舞う余韻の秒数")]
        [SerializeField, Min(0.2f)] float m_preludeAftermathSeconds = 1.20f;
        [Tooltip("t=3.0〜3.5：床に落ちた王の顔アップへカットしてから台詞までの間（秒）")]
        [SerializeField, Min(0.1f)] float m_preludeKingCloseupPreSeconds = 0.50f;
        [Tooltip("崩壊した積み木破片を静止・スリープさせるまでの秒数")]
        [SerializeField, Min(0.5f)] float m_preludeDebrisSleepSeconds = 3.0f;
        [Tooltip("t=0 打撃瞬間に一時的に広げるFOVパンチ量（度）")]
        [SerializeField, Range(0f, 15f)] float m_preludeImpactFovPunch = 5.0f;
        [Tooltip("t=0.9 命中時の強め画面揺れ量")]
        [SerializeField, Range(0f, 1.5f)] float m_preludeImpactShakeAmount = 0.55f;
        [Tooltip("だるきんぐ崩壊積み木の飛距離（初速度）全体倍率")]
        [SerializeField, Min(0.1f)] float m_preludeLaunchDistanceScale = 1.0f;
        [Tooltip("だるきんぐ崩壊積み木の回転量（角速度）全体倍率")]
        [SerializeField, Min(0.1f)] float m_preludeLaunchSpinScale = 1.0f;
        [Tooltip("だるきんぐ積み木の初速度・角速度（上から順：[0]=上段、[1]=下段）")]
        [SerializeField] PreludeBlockLaunch[] m_preludeKingBlockLaunches = new[]
        {
            new PreludeBlockLaunch { velocity = new Vector3(4.2f, 3.3f, 2.6f), angularVelocity = new Vector3(6.5f, 4.0f, -9.0f) },
            new PreludeBlockLaunch { velocity = new Vector3(2.4f, 1.35f, 0.25f), angularVelocity = new Vector3(4.5f, -3.2f, -6.5f) },
        };
        [Tooltip("本編準拠の飛翔エフェクト（FireAura・SmokeTrail）を複製する元の Tumiki プレハブ")]
        [SerializeField] GameObject m_preludeTumikiPrefab;
        [Tooltip("t=0 打撃カット：父の斜め後ろ・低い位置の中景カメラ座標（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeStrikeCamPos = new Vector3(-4.15f, 1.32f, -2.55f);
        [Tooltip("t=0 打撃カット：注視点（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeStrikeCamLook = new Vector3(0.55f, 0.72f, 0f);
        [Tooltip("t=0 打撃カット：基本FOV")]
        [SerializeField, Range(20f, 70f)] float m_preludeStrikeCamFov = 46f;
        [Tooltip("t=0.9 命中カット：だるきんぐの積み木高さのカメラ座標（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeHitCamPos = new Vector3(0.55f, 1.12f, -3.65f);
        [Tooltip("t=0.9 命中カット：注視点（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeHitCamLook = new Vector3(2.3f, 0.62f, 0f);
        [Tooltip("t=0.9 命中カット：FOV")]
        [SerializeField, Range(20f, 70f)] float m_preludeHitCamFov = 36f;
        [Tooltip("t=1.0〜1.8 崩壊カット：だるきんぐ中心にわずかに引くカメラ座標（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeCollapseCamPos = new Vector3(0.10f, 1.48f, -4.75f);
        [Tooltip("t=1.0〜1.8 崩壊カット：注視点（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeCollapseCamLook = new Vector3(2.15f, 0.42f, 0f);
        [Tooltip("t=1.0〜1.8 崩壊カット：FOV")]
        [SerializeField, Range(20f, 70f)] float m_preludeCollapseCamFov = 40f;
        [Tooltip("t=3.0〜 顔アップカット：床に落ちた王＋足元の転がる積み木1個が入るカメラ座標（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeKingFaceCamPos = new Vector3(0.45f, 0.52f, -3.15f);
        [Tooltip("t=3.0〜 顔アップカット：注視点（舞台ローカル）")]
        [SerializeField] Vector3 m_preludeKingFaceCamLook = new Vector3(2.15f, 0.25f, -0.15f);
        [Tooltip("t=3.0〜 顔アップカット：FOV")]
        [SerializeField, Range(20f, 70f)] float m_preludeKingFaceCamFov = 35f;

        public float CharsPerSecond => Mathf.Max(1f, m_charsPerSecond);
        public float SmallSeconds => Mathf.Max(0.5f, m_smallSeconds);
        public float DimAlpha => Mathf.Clamp(m_dimAlpha, 0f, 0.9f);
        public float AwakeningSeconds => Mathf.Max(5f, m_awakeningSeconds);
        public float GaugeTimeHintSeconds => m_gaugeTimeHintSeconds > 0f ? m_gaugeTimeHintSeconds : 15f;
        public int TutorialCpuBlockLimit => Mathf.Max(0, m_tutorialCpuBlockLimit);
        public float DollFarBlendSeconds => m_dollFarBlendSeconds > 0f ? m_dollFarBlendSeconds : 0.8f;
        public float DollShakeSeconds => m_dollShakeSeconds > 0f ? m_dollShakeSeconds : 0.5f;
        public float UnlockAnimSeconds => m_unlockAnimSeconds > 0.1f ? m_unlockAnimSeconds : 1.4f;

        public int GetRoomMemberStackCount(string id, int fallback = 3)
        {
            if (m_roomMemberStacks == null || string.IsNullOrEmpty(id)) return fallback;
            foreach (var c in m_roomMemberStacks)
            {
                if (c.id == id) return Mathf.Max(0, c.stackCount);
            }
            return fallback;
        }
        public float ReflectAssistSeconds => Mathf.Max(3f, m_reflectAssistSeconds);
        public float ReflectAssistSpeed => Mathf.Max(1f, m_reflectAssistSpeed);
        public float ReflectThrowInterval => m_reflectThrowInterval > 0.5f ? m_reflectThrowInterval : 5f;
        public float ReflectHintSeconds => m_reflectHintSeconds > 1f ? m_reflectHintSeconds : 15f;
        public float ReflectRapidSeconds => m_reflectRapidSeconds > 2f ? m_reflectRapidSeconds : 30f;
        public float ReflectRapidInterval => m_reflectRapidInterval > 0.5f ? m_reflectRapidInterval : 2f;
        public float ChainHintSeconds => Mathf.Max(3f, m_chainHintSeconds);
        public float ChainAssistSeconds => Mathf.Max(3f, m_chainAssistSeconds);
        public float SpecialPromptSeconds => Mathf.Max(1f, m_specialPromptSeconds);
        public bool SpecialFallbackEnabled => m_specialFallbackEnabled;
        public float SpecialFallbackSeconds => Mathf.Max(5f, m_specialFallbackSeconds);
        public bool SpecialReplayAssist => m_specialReplayAssist;
        public int OverrideStocks => Mathf.Max(0, m_overrideStocks);
        public int OverrideCpuLevel => Mathf.Max(0, m_overrideCpuLevel);
        public int OverrideCpuBlockLimit => Mathf.Max(0, m_overrideCpuBlockLimit);
        public Yurube.Story.Vfx.StoryVfxCatalog VfxCatalog => m_vfxCatalog;

        // プロローグ演出・操作パートの調整値（既存アセットに未保存でも安全な既定値を返す）
        public float PreludeTitleSeconds => m_preludeTitleSeconds > 0f ? m_preludeTitleSeconds : 2.5f;
        public float PreludeSpotRevealSeconds => m_preludeSpotRevealSeconds > 0f ? m_preludeSpotRevealSeconds : 3.0f;
        public float PreludeFatherLineSeconds => m_preludeFatherLineSeconds > 0f ? m_preludeFatherLineSeconds : 1.5f;
        public float PreludeSwingSeconds => m_preludeSwingSeconds > 0f ? m_preludeSwingSeconds : 2.5f;
        public float PreludeSwingHitStopSeconds => m_preludeSwingHitStopSeconds > 0f ? m_preludeSwingHitStopSeconds : 0.08f;
        public float PreludeSwingShakeAmount => m_preludeSwingShakeAmount > 0f ? m_preludeSwingShakeAmount : 0.28f;
        public float PreludeCollapseSlowScale => m_preludeCollapseSlowScale > 0f ? Mathf.Clamp(m_preludeCollapseSlowScale, 0.1f, 1f) : 0.3f;
        public float PreludeCollapseSlowSeconds => m_preludeCollapseSlowSeconds > 0f ? m_preludeCollapseSlowSeconds : 1.0f;
        public float PreludeKingLineSeconds => m_preludeKingLineSeconds > 0f ? m_preludeKingLineSeconds : 1.5f;
        public float PreludeBlackoutSeconds => m_preludeBlackoutSeconds > 0f ? m_preludeBlackoutSeconds : 1.0f;
        public float PreludeDarkMetalDelay => m_preludeDarkMetalDelay > 0f ? m_preludeDarkMetalDelay : 0.45f;
        public float PreludeDarkSilenceAfterMetal => m_preludeDarkSilenceAfterMetal > 0f ? m_preludeDarkSilenceAfterMetal : 0.8f;
        public float PreludeKidLineSeconds => m_preludeKidLineSeconds > 0f ? m_preludeKidLineSeconds : 1.5f;
        public float PreludeLightsReturnSeconds => m_preludeLightsReturnSeconds > 0f ? m_preludeLightsReturnSeconds : 1.5f;
        public float PreludePickupFlashSeconds => m_preludePickupFlashSeconds > 0f ? m_preludePickupFlashSeconds : 1.0f;
        public float PreludeNewspaperSeconds => m_preludeNewspaperSeconds > 0f ? m_preludeNewspaperSeconds : 4.0f;
        public float PreludeNewspaperStepFadeSeconds => m_preludeNewspaperStepFadeSeconds > 0f ? m_preludeNewspaperStepFadeSeconds : 0.5f;
        public float PreludeExitBlackFadeSeconds => m_preludeExitBlackFadeSeconds > 0f ? m_preludeExitBlackFadeSeconds : 0.5f;
        public Sprite PreludeNewspaperPhoto => m_preludeNewspaperPhoto;
        public float PreludePickupHoldSeconds => m_preludePickupHoldSeconds > 0f ? m_preludePickupHoldSeconds : 0.6f;
        public float PreludeReplayPickupHoldSeconds => m_preludeReplayPickupHoldSeconds > 0f ? m_preludeReplayPickupHoldSeconds : 0.3f;
        public bool PreludeReplayAutoPickup => m_preludeReplayAutoPickup;
        public float PreludePickupIdleBlinkSeconds => m_preludePickupIdleBlinkSeconds > 0f ? m_preludePickupIdleBlinkSeconds : 8.0f;
        public float PreludePickupAutoCompleteSeconds => m_preludePickupAutoCompleteSeconds > 0f ? m_preludePickupAutoCompleteSeconds : 20.0f;
        public float PreludePickupHitStopSeconds => m_preludePickupHitStopSeconds > 0f ? m_preludePickupHitStopSeconds : 0.1f;
        public float PreludePickupMaxVignette => m_preludePickupMaxVignette > 0f ? Mathf.Clamp(m_preludePickupMaxVignette, 0f, 0.95f) : 0.72f;
        public float PreludePickupApproachSpeed => m_preludePickupApproachSpeed > 0f ? m_preludePickupApproachSpeed : 0.36f;
        public float PreludePickupMinSpeedFactor => m_preludePickupMinSpeedFactor > 0f ? Mathf.Clamp(m_preludePickupMinSpeedFactor, 0.1f, 1f) : 0.35f;
        public float PreludePickupPromptDelaySeconds => m_preludePickupPromptDelaySeconds > 0.05f ? m_preludePickupPromptDelaySeconds : 0.80f;
        public float PreludePickupPromptFadeSeconds => m_preludePickupPromptFadeSeconds > 0.02f ? m_preludePickupPromptFadeSeconds : 0.20f;
        public float PreludePickupInputIgnoreSeconds => m_preludePickupPromptDelaySeconds > 0.05f ? Mathf.Max(0f, m_preludePickupInputIgnoreSeconds) : 0.30f;
        public float PreludePickupReleaseReturnSeconds => m_preludePickupReleaseReturnSeconds > 0.02f ? m_preludePickupReleaseReturnSeconds : 0.30f;
        public float PreludePickupBaseVignette => m_preludePickupPromptDelaySeconds > 0.05f ? Mathf.Clamp(m_preludePickupBaseVignette, 0f, 0.7f) : 0.24f;
        public float PreludePickupHoldCameraForwardRatio => m_preludePickupHoldCameraForwardRatio > 0.005f ? Mathf.Clamp(m_preludePickupHoldCameraForwardRatio, 0f, 0.35f) : 0.10f;
        public float PreludePickupDofLightAperture => m_preludePickupDofLightAperture > 0.5f ? m_preludePickupDofLightAperture : 9.0f;
        public float PreludePickupDofStrongAperture => m_preludePickupDofStrongAperture > 0.5f ? m_preludePickupDofStrongAperture : 1.6f;
        public float PreludePickupHeartbeatStartInterval => m_preludePickupHeartbeatStartInterval > 0.1f ? m_preludePickupHeartbeatStartInterval : 1.0f;
        public float PreludePickupHeartbeatEndInterval => m_preludePickupHeartbeatEndInterval > 0.1f ? m_preludePickupHeartbeatEndInterval : 0.5f;
        public bool PreludePickupEnableHaptics => m_preludePickupPromptDelaySeconds > 0.05f ? m_preludePickupEnableHaptics : true;
        public float PreludePickupHapticsMin => m_preludePickupPromptDelaySeconds > 0.05f ? Mathf.Clamp01(m_preludePickupHapticsMin) : 0.08f;
        public float PreludePickupHapticsMax => m_preludePickupHapticsMax > 0.01f ? Mathf.Clamp01(m_preludePickupHapticsMax) : 0.42f;
        public float EvaluatePickupLinkCurve(float u)
        {
            float cl = Mathf.Clamp01(u);
            if (m_preludePickupLinkCurve != null && m_preludePickupLinkCurve.length >= 2)
                return Mathf.Clamp01(m_preludePickupLinkCurve.Evaluate(cl));
            return Mathf.SmoothStep(0f, 1f, cl);
        }
        public float PreludePickupWhiteFlashAlpha => m_preludePickupWhiteFlashAlpha > 0.01f ? Mathf.Clamp01(m_preludePickupWhiteFlashAlpha) : 0.80f;
        public float PreludePickupWhiteFlashSeconds => m_preludePickupWhiteFlashSeconds > 0.05f ? Mathf.Max(0.12f, m_preludePickupWhiteFlashSeconds) : 0.30f;
        public float PreludePickupCameraDipMeters => m_preludePickupCameraDipMeters > 0.001f ? m_preludePickupCameraDipMeters : 0.05f;
        public float PreludePickupCameraDipReturnSeconds => m_preludePickupCameraDipReturnSeconds > 0.02f ? m_preludePickupCameraDipReturnSeconds : 0.15f;
        public float PreludePickupHammerLiftMeters => m_preludePickupHammerLiftMeters > 0.01f ? m_preludePickupHammerLiftMeters : 0.28f;
        public float PreludePickupVignetteClearSeconds => m_preludePickupVignetteClearSeconds > 0.02f ? m_preludePickupVignetteClearSeconds : 0.30f;
        public float PreludePickupBlackFadeDelaySeconds => m_preludePickupBlackFadeDelaySeconds > 0.05f ? m_preludePickupBlackFadeDelaySeconds : 0.50f;
        public float PreludePickupBlackFadeSeconds => m_preludePickupBlackFadeSeconds > 0.02f ? m_preludePickupBlackFadeSeconds : 0.30f;
        public float PreludeFlickerDropIntensity => m_preludeFlickerDropSeconds > 0.01f ? Mathf.Clamp01(m_preludeFlickerDropIntensity) : 0.60f;
        public float PreludeFlickerDropSeconds => m_preludeFlickerDropSeconds > 0.01f ? m_preludeFlickerDropSeconds : 0.15f;
        public float PreludeFlickerRecoverIntensity => m_preludeFlickerRecoverSeconds > 0.01f ? Mathf.Clamp01(m_preludeFlickerRecoverIntensity) : 0.80f;
        public float PreludeFlickerRecoverSeconds => m_preludeFlickerRecoverSeconds > 0.01f ? m_preludeFlickerRecoverSeconds : 0.20f;
        public float PreludeLightsOutShakeAmount => m_preludeLightsOutShakeAmount > 0.005f ? m_preludeLightsOutShakeAmount : 0.22f;
        public float PreludeLightsOutDarkHoldSeconds => m_preludeLightsOutDarkHoldSeconds > 0.05f ? m_preludeLightsOutDarkHoldSeconds : 0.65f;

        // プロローグ打撃→崩壊演出の調整値（既存アセット未保存時でも安全な既定値を返す）
        public float PreludeWindupSeconds => m_preludeWindupSeconds > 0.05f ? m_preludeWindupSeconds : 0.45f;
        public float PreludeFlyDurationSeconds => m_preludeFlyDurationSeconds > 0.1f ? m_preludeFlyDurationSeconds : 0.82f;
        public float PreludeFlySlowScale => m_preludeFlySlowScale > 0.05f ? Mathf.Clamp(m_preludeFlySlowScale, 0.1f, 1f) : 0.30f;
        public float PreludeImpactHitStopSeconds => m_preludeImpactHitStopSeconds > 0.001f ? m_preludeImpactHitStopSeconds : 0.10f;
        public float PreludeImpactSlowHoldSeconds => m_preludeImpactSlowHoldSeconds > 0.02f ? m_preludeImpactSlowHoldSeconds : 0.50f;
        public float PreludeSlowEaseOutSeconds => m_preludeSlowEaseOutSeconds > 0.02f ? m_preludeSlowEaseOutSeconds : 0.40f;
        public float PreludeChainDelaySeconds => m_preludeChainDelaySeconds > 0.01f ? m_preludeChainDelaySeconds : 0.12f;
        public float PreludeKingDropSeconds => m_preludeKingDropSeconds > 0.02f ? m_preludeKingDropSeconds : 0.15f;
        public float PreludeAftermathSeconds => m_preludeAftermathSeconds > 0.1f ? m_preludeAftermathSeconds : 1.20f;
        public float PreludeKingCloseupPreSeconds => m_preludeKingCloseupPreSeconds > 0.05f ? m_preludeKingCloseupPreSeconds : 0.50f;
        public float PreludeDebrisSleepSeconds => m_preludeDebrisSleepSeconds > 0.2f ? m_preludeDebrisSleepSeconds : 3.0f;
        public float PreludeImpactFovPunch => m_preludeImpactFovPunch > 0.01f ? m_preludeImpactFovPunch : 5.0f;
        public float PreludeImpactShakeAmount => m_preludeImpactShakeAmount > 0.01f ? m_preludeImpactShakeAmount : 0.55f;
        public float PreludeLaunchDistanceScale => m_preludeLaunchDistanceScale > 0.05f ? m_preludeLaunchDistanceScale : 1.0f;
        public float PreludeLaunchSpinScale => m_preludeLaunchSpinScale > 0.05f ? m_preludeLaunchSpinScale : 1.0f;
        public Vector3 PreludeStrikeCamPos => m_preludeStrikeCamPos.sqrMagnitude > 0.01f ? m_preludeStrikeCamPos : new Vector3(-4.15f, 1.32f, -2.55f);
        public Vector3 PreludeStrikeCamLook => m_preludeStrikeCamPos.sqrMagnitude > 0.01f ? m_preludeStrikeCamLook : new Vector3(0.55f, 0.72f, 0f);
        public float PreludeStrikeCamFov => m_preludeStrikeCamFov > 10f ? m_preludeStrikeCamFov : 46f;
        public Vector3 PreludeHitCamPos => m_preludeHitCamPos.sqrMagnitude > 0.01f ? m_preludeHitCamPos : new Vector3(0.55f, 1.12f, -3.65f);
        public Vector3 PreludeHitCamLook => m_preludeHitCamPos.sqrMagnitude > 0.01f ? m_preludeHitCamLook : new Vector3(2.3f, 0.62f, 0f);
        public float PreludeHitCamFov => m_preludeHitCamFov > 10f ? m_preludeHitCamFov : 36f;
        public Vector3 PreludeCollapseCamPos => m_preludeCollapseCamPos.sqrMagnitude > 0.01f ? m_preludeCollapseCamPos : new Vector3(0.10f, 1.48f, -4.75f);
        public Vector3 PreludeCollapseCamLook => m_preludeCollapseCamPos.sqrMagnitude > 0.01f ? m_preludeCollapseCamLook : new Vector3(2.15f, 0.42f, 0f);
        public float PreludeCollapseCamFov => m_preludeCollapseCamFov > 10f ? m_preludeCollapseCamFov : 40f;
        public Vector3 PreludeKingFaceCamPos => m_preludeKingFaceCamPos.sqrMagnitude > 0.01f ? m_preludeKingFaceCamPos : new Vector3(0.45f, 0.52f, -3.15f);
        public Vector3 PreludeKingFaceCamLook => m_preludeKingFaceCamPos.sqrMagnitude > 0.01f ? m_preludeKingFaceCamLook : new Vector3(2.15f, 0.25f, -0.15f);
        public float PreludeKingFaceCamFov => m_preludeKingFaceCamFov > 10f ? m_preludeKingFaceCamFov : 35f;
        public GameObject PreludeTumikiPrefab => m_preludeTumikiPrefab;

        public PreludeBlockLaunch GetKingBlockLaunch(int topDownIndex)
        {
            if (m_preludeKingBlockLaunches != null && topDownIndex >= 0 && topDownIndex < m_preludeKingBlockLaunches.Length
                && m_preludeKingBlockLaunches[topDownIndex].velocity.sqrMagnitude > 0.001f)
            {
                return m_preludeKingBlockLaunches[topDownIndex];
            }
            int idx = Mathf.Clamp(topDownIndex, 0, DefaultKingBlockLaunches.Length - 1);
            return DefaultKingBlockLaunches[idx];
        }

        // 全場面共通の会話帯スタイル・話者色（未保存アセットでも安全な初期値を返す）
        public float BandHeightRatio => m_bandHeightRatio > 0.01f ? Mathf.Clamp(m_bandHeightRatio, 0.10f, 0.35f) : 0.18f;
        public Color BandColor => m_bandColor.a > 0.001f ? m_bandColor : DefaultBandColor;
        public float BandTopGradientRatio => m_bandHeightRatio > 0.01f ? Mathf.Clamp(m_bandTopGradientRatio, 0f, 0.5f) : 0.20f;
        public Color BandTextColor => m_bandTextColor.a > 0.001f ? m_bandTextColor : DefaultBandTextColor;
        public float BandBodyFontSize => m_bandBodyFontSize > 1f ? Mathf.Max(20f, m_bandBodyFontSize) : 48f;
        public float BandOutlineWidth => m_bandHeightRatio > 0.01f ? Mathf.Clamp(m_bandOutlineWidth, 0f, 0.4f) : 0.30f;
        public float BandSideMarginRatio => m_bandSideMarginRatio > 0.001f ? Mathf.Clamp(m_bandSideMarginRatio, 0.02f, 0.25f) : 0.10f;
        public float BandSpeakerLineHeight => m_bandSpeakerLineHeight > 0.1f ? Mathf.Clamp(m_bandSpeakerLineHeight, 1f, 6f) : 3f;
        public float BandFadeSeconds => m_bandFadeSeconds > 0.005f ? Mathf.Max(0.02f, m_bandFadeSeconds) : 0.15f;
        public bool BandShowPortrait => m_bandShowPortrait;
        public Color DefaultSpeakerColor => m_defaultSpeakerColor.a > 0.001f ? m_defaultSpeakerColor : DefaultNarrationColor;

        // 話者名から話者色を引く（未登録・空はト書き色 #B8B2A0 にフォールバック）
        public Color ResolveSpeakerColorByName(string speakerName)
        {
            if (string.IsNullOrEmpty(speakerName)) return DefaultSpeakerColor;
            string key = speakerName.Trim();
            if (m_speakerColors != null && m_speakerColors.Length > 0)
            {
                for (int i = 0; i < m_speakerColors.Length; i++)
                {
                    if (!string.IsNullOrEmpty(m_speakerColors[i].speakerName) && m_speakerColors[i].speakerName.Trim() == key)
                        return m_speakerColors[i].color.a > 0.001f ? m_speakerColors[i].color : DefaultSpeakerColor;
                }
            }
            for (int i = 0; i < DefaultSpeakerColors.Length; i++)
            {
                if (DefaultSpeakerColors[i].speakerName == key)
                    return DefaultSpeakerColors[i].color;
            }
            return DefaultSpeakerColor;
        }

        public static Color ResolveSpeakerColorStatic(string speakerName)
        {
            var inst = Instance;
            if (inst != null) return inst.ResolveSpeakerColorByName(speakerName);
            if (!string.IsNullOrEmpty(speakerName))
            {
                string key = speakerName.Trim();
                for (int i = 0; i < DefaultSpeakerColors.Length; i++)
                {
                    if (DefaultSpeakerColors[i].speakerName == key)
                        return DefaultSpeakerColors[i].color;
                }
            }
            return DefaultNarrationColor;
        }

        static StorySettings s_instance;

        public static StorySettings Instance
        {
            get
            {
                if (s_instance == null) s_instance = Resources.Load<StorySettings>("StorySettings");
                return s_instance;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_instance = null;
    }
}
