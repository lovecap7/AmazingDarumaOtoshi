using System;
using System.Collections.Generic;
using UnityEngine;

namespace Yurube.Story
{
    // 汎用VFX演出キュー1件分（JSON の vfxCues に複数指定できる）。
    // ワールド空間エフェクト・画面効果（fx_fade / fx_vignette / fx_flash）・停止を統一書式で扱う。
    [Serializable]
    public class StoryVfxCue
    {
        // "play"（通常再生・既定）/ "fade_in"（暗転）/ "fade_out"（明転）/ "stop" / "stop_all"
        public string action = "play";
        // エフェクトキー（例: "fx_block_collapse_s" / "fx_fade"。"vfx:" プレフィックス付きも許容）
        public string key;
        // 発火タイミング："start"（行の表示開始時・既定）/ "end"（文字送り完了時）
        public string timing = "start";
        // 発火までの遅延（秒）
        public float delay;
        // ワールド空間の位置アンカー名（例: "king_blocks" / "stage_center"）
        public string anchor;
        // 3Dアンカー基準からの微調整オフセット
        public Vector3 offset;
        // true のとき、正規化画面座標（左下 0,0 〜 右上 1,1）でカメラ前方に配置する（静止画背景向け）
        public bool useScreenPos;
        public float screenX = 0.5f;
        public float screenY = 0.5f;
        public float screenDepth = 6.0f;
        // 乗算カラー（"#RRGGBB"。空なら白/既定。8年前の場面は "#BFB8AD" のように彩度を落とす）
        public string tint;
        // サイズ倍率（0以下なら 1.0）
        public float scale = 1f;
        // 画面効果のフェード時間（秒。0以下なら既定）
        public float duration;
        // true のとき、画面効果（暗転・明転）の最終状態を保持する
        public bool hold;
        // 画面効果の色（"#RRGGBB"。空なら既定色）
        public string color;
    }

    // 章単位の名前付き位置アンカー上書き定義（JSON の vfxAnchors で背景差し替え・微調整に対応）
    [Serializable]
    public class StoryVfxAnchor
    {
        public string name;
        public bool useScreenPos;
        public Vector3 offset;
        public float screenX = 0.5f;
        public float screenY = 0.5f;
        public float screenDepth = 6.0f;
    }

    // 話者以外のキャラの表情も同時に変えるための指定（JSON の faces で使用）
    [Serializable]
    public class CharacterExpressionOverride
    {
        public string characterId;
        public string expression;
    }

    // ストーリーモードの台本データ（JSON）。
    // Assets/Yurube/Story/Resources/Story/<章ID>.json を読み込む。コードを変えずに台詞を足せる。
    //  ・speaker が空、または direction=true の行はト書き（小さめの字で出す／イベントだけ起こす）
    //  ・eventId を付けると、その行を表示したときに演出イベントを起こせる（例：doll_shake）
    //  ・expression / shot / se は1行ごとの表情・カメラのカット・効果音の指定（項目だけ。今は未使用）
    //    JSON に書かなければ空になるので、今までの台本はそのまま読める
    [Serializable]
    public class StoryLine
    {
        public string speaker;      // 話者ID（speakers の id）。空ならト書き（ナレーション）
        public string text;         // 本文
        public bool direction;      // ト書きにする（台詞ではなく演出の指示）
        public string eventId;      // 演出イベントID（例：doll_shake）
        public string portrait;     // 顔アイコン（空なら話者の色の丸で代用）
        // この行を出す場面（最終章用）。"room" = 控室 / "stage" = 決勝の舞台
        // エピローグではカット名（"notebook" / "roster" / "doll" / "logo"）として使う
        public string scene;
        // 表情（例：normal / serious / surprise / angry）。空なら直前を維持
        public string expression;
        // 話者以外のキャラの表情同時変更
        public List<CharacterExpressionOverride> faces = new List<CharacterExpressionOverride>();
        // ワンショットモーション（none / idle / nod / react / appeal）。空なら控えめな既定動作
        public string motion;
        // > 0 の場合、そのセリフ再生中にカメラFOVを緩やかに詰める（度数）
        public float cameraZoom;
        // > 0 の場合、テキスト枠を非表示にして指定秒数後に自動進行する（無言カット用）
        public float autoAdvanceSeconds;
        // true の場合、このカットの直前に短い暗転フェード（約0.3秒）を挟む
        public bool fadeTransition;
        // ショットID（この行を出すときのカメラのカット名）。空なら切り替えない。
        // （カットシーン用の StoryShot とは別。会話の1行ごとのカット指定）
        public string shot;
        // 効果音（この行を出した瞬間に鳴らす音の名前）。空なら鳴らさない
        public string se;
        // 演出キュー（例：tower_collapse / blackout / keep_blackout / lights_on_hammer）。空なら何もしない
        public string cue;
        // 発話者の視線先の上書き指定（例："akadaru" / "kidaru" / "old_hammer" / "camera"）。空なら自動ルールを適用
        public string lookTarget;
        // 汎用VFX演出キュー一覧（発火タイミング・遅延・位置・色・大きさをJSONで調整可能）
        public List<StoryVfxCue> vfxCues = new List<StoryVfxCue>();
        // 2択の選択肢（会話の途中に差し込む汎用ブロック）。null または options が空なら通常の行として扱う
        public StoryChoice choice;

        public bool HasChoice => choice != null && choice.options != null && choice.options.Count > 0;
    }

    // 選択肢の反応として流す1行（JsonUtility の自己参照制限を避けるため StoryLine と別型にする）
    [Serializable]
    public class StoryChoiceLine
    {
        public string speaker;
        public string text;
        public bool direction;
        public string eventId;
        public string portrait;
        public string scene;
        public string expression;
        public List<CharacterExpressionOverride> faces = new List<CharacterExpressionOverride>();
        public string motion;
        public float cameraZoom;
        public float autoAdvanceSeconds;
        public bool fadeTransition;
        public string shot;
        public string se;
        public string cue;
        public string lookTarget;
        public List<StoryVfxCue> vfxCues = new List<StoryVfxCue>();

        public StoryLine ToStoryLine()
        {
            return new StoryLine
            {
                speaker = speaker,
                text = text,
                direction = direction,
                eventId = eventId,
                portrait = portrait,
                scene = scene,
                expression = expression,
                faces = faces != null ? new List<CharacterExpressionOverride>(faces) : new List<CharacterExpressionOverride>(),
                motion = motion,
                cameraZoom = cameraZoom,
                autoAdvanceSeconds = autoAdvanceSeconds,
                fadeTransition = fadeTransition,
                shot = shot,
                se = se,
                cue = cue,
                lookTarget = lookTarget,
                vfxCues = vfxCues != null ? new List<StoryVfxCue>(vfxCues) : new List<StoryVfxCue>(),
            };
        }
    }

    // 2択の選択肢1つ分
    [Serializable]
    public class StoryChoiceOption
    {
        public string text;         // 選択肢に表示する台詞
        public string branchId;     // 分岐識別子（任意。最終章の分岐などで使う）
        public List<StoryChoiceLine> reaction = new List<StoryChoiceLine>();
    }

    // 会話中に差し込む2択データ
    [Serializable]
    public class StoryChoice
    {
        public string id;           // 選択の識別子（例：ch1_taunt）
        public string speaker;      // 選択後に表示する話者ID（空なら章の playerCharacter）
        public string shot;         // 選択後の台詞で切り替えるショットID（省略可）
        public string expression;   // 選択後の台詞で設定する表情（省略可）
        public string lookTarget;   // 選択後の台詞で向く相手ID（省略可）
        public List<StoryChoiceOption> options = new List<StoryChoiceOption>();
    }

    // 2択の選択結果で分岐する台詞ブロック（最終章のトゥルー／バッド分岐など）
    [Serializable]
    public class StoryBranch
    {
        public string id;
        public List<StoryLine> lines = new List<StoryLine>();
    }

    // 選択結果（呼び出し元へコールバック等で渡す用。セーブはしない）
    public readonly struct StoryChoiceResult
    {
        public readonly string ChoiceId;
        public readonly int OptionIndex;
        public readonly string BranchId;
        public readonly string Text;

        public StoryChoiceResult(string choiceId, int optionIndex, string branchId, string text)
        {
            ChoiceId = choiceId;
            OptionIndex = optionIndex;
            BranchId = branchId;
            Text = text;
        }
    }

    [Serializable]
    public class StorySpeaker
    {
        public string id;           // 台本で使う名前（例：akadaru）
        public string name;         // 画面に出す名前（例：あかだる）
        public string color;        // 顔アイコンと名前の色（#RRGGBB）
    }

    // 対戦中のチュートリアル1ステップ
    [Serializable]
    public class TutorialStep
    {
        public string speaker;      // 話者ID（下部の帯に出す掛け合い用）
        public string text;         // 上部の指示文（または DialogueDone 時の掛け合い）
        public string subText;      // 上部ヒントの2行目補足（空なら1行のみ表示）
        public string banner;       // 下部の帯に出す掛け合い台詞（空なら出さず、二重表示を防ぐ）
        public string hint;         // 長時間無操作時に下部の帯へ再表示するヒント（空なら text）
        // MoveAndJump / Stack / Attack / Reflect / Chain / Special / DialogueDone
        public string condition;
        public int count = 1;       // 条件の回数（1でよい）
        // DialogueDone を下部の大きい帯ではなく、上部の1行タグ（長文は句点分割）で出すか
        public bool useSmallTag;
        // このステップの間だけ動かすCPU（キャラID。空なら全員見学、"all" なら全員）
        public string cpu;
    }

    // 章の対戦設定（CPU1人分）
    [Serializable]
    public class StoryCpu
    {
        public string character;    // キャラID（例：akadaru）
        public int level = 1;       // CPUの強さ（1〜3）
        public int stocks = 1;      // その人だけストックを変えたいとき（0なら章の設定）
        // 画面の名札だけ別名にする（例：巌高校 選手A）。空ならキャラの名前
        public string displayName;
        // ストーリー用のCPUパラメータ調整倍率（1で既定値のまま。0以下も1扱い）
        public float aggressionScale = 1f;
        public float dodgeScale = 1f;
        public float thinkIntervalScale = 1f;
        public float shotIntervalScale = 1f;
        // 個別の積み木上限（0なら章設定／ゲーム既定のまま。4〜5段などでタワー化を防ぐ）
        public int maxBlocks;
        // CPUが目標にする収集段数上限（0なら CpuParams 既定のまま）
        public int collectUntil;
        // 積み木を拾いに行く積極性の倍率（1で既定値のまま）
        public float collectScoreScale = 1f;
        // 逃げ行動の強さ倍率（1で既定値のまま。下げると長引きにくい）
        public float fleeScale = 1f;
    }

    // 章の対戦ルール
    [Serializable]
    public class StoryRules
    {
        public string mode = "Stock";   // Stock / Time / Ghost
        public int stocks = 1;
        public float timeLimit;         // 0 なら時間制限なし
        public bool cpuSpecial = true;  // CPU の必殺技を使ってよいか（チュートリアルでは false 推奨）
        // 必殺技の覚醒イベントを出す章か（序章だけ true）
        public bool awakening;
        // 必殺技ゲージを最初から見せるか。見せ場まで隠す章は false（序章・第1章）
        public bool gaugeFromStart = true;
        // チュートリアル用の難易度（0 なら通常）。CPU だけに効く
        public int cpuBlockLimit;
        // チュートリアル中にCPUを凍結するか（既定 true。第1章など開始直後から全員動かす章は false）
        public bool freezeCpusDuringTutorial = true;
        // 打ち返しチュートリアル中に供給役を守る方式（"" = 保護なし / "target_player" = 他CPUの目標をプレイヤー優先）
        public string reflectSupplierProtection = "";

        public bool ProtectsReflectSupplierByTarget =>
            string.Equals(reflectSupplierProtection, "target_player", StringComparison.OrdinalIgnoreCase);
    }

    // 対戦中の「追い詰められたら撃つ」イベント（第2章以降）。
    // 章データで有効／無効・トリガー・台詞・プロンプトを変えられる。
    // 序章の覚醒イベント（rules.awakening）は「必ず使う」仕様なので、こちらとは別に扱う。
    [Serializable]
    public class StorySpecialEvent
    {
        public bool enabled;
        // lowStock: ストックが stockThreshold 以下になったら / time: timeSeconds 経過したら
        // （timeFallback が true なら、lowStock の保険として時間でも起こす）
        public string trigger = "lowStock";
        public int stockThreshold = 1;
        // 時間経過の保険（既定は無効。Inspector の StorySettings でも有効にできる）
        public bool timeFallback;
        public float timeSeconds = 90f;
        // 掛け合いのあいだ試合を止めるか
        public bool pause = true;
        // 操作プロンプト（共通ボタン表記トークンを使用）
        public string prompt = "{btn:Special}で必殺技！";
        // プロンプトを出しておく秒数。必殺技を使えば早く消える
        public float promptSeconds = 10f;
        // リトライ後に、もう一度ストック1になったときの補助（ゲージ満タン＋READY＋プロンプト）を出すか
        public bool replayAssist = true;
        // 掛け合い（初回だけ。対戦中の上部タグで再生）
        public float lineSeconds;
        public List<StoryLine> lines = new List<StoryLine>();
    }

    // カットシーンの1カット（章データで並びと長さを決める）
    [Serializable]
    public class StoryShot
    {
        // wide: 会場の全景 / runner: 走っている人 / rival: 相手
        // 最終章: room: 控室 / notebook: ノートの寄り / rivals: 相手2人
        // エピローグ: notebook: ノート / roster: 部員名簿 / doll: だるま人形 / logo: ロゴ
        public string view = "wide";
        public float seconds = 3.0f;
        // このカットのあいだに出す場所テロップ（空なら cutscene.caption のまま）
        public string caption;
    }

    // 章のカットシーン。type が空なら序章の部室ムービー（StoryMovie.PlayOpening）を使う
    [Serializable]
    public class StoryCutscene
    {
        public string type;             // "stage" = 実際のステージを撮る
        public string caption;          // 場所テロップ（例：夏 ― 地区大会 決勝）
        public string runner;           // 走るキャラID（空なら playerCharacter）
        public string rival;            // 相手のキャラID（空なら最初のCPU）
        public List<StoryShot> shots = new List<StoryShot>();
    }

    // 新聞の写真撮影設定（ゲーム内カメラ＋RenderTextureで指定キャラ・小道具を撮影する）
    [Serializable]
    public class StoryNewspaperPhotoShot
    {
        public string preset;           // プリセット名（例："kidaru_onigiri"）
        public string character;        // 撮影対象キャラID（例："kidaru" / "akadaru" 等）
        public string prop;             // 小道具ID（例："onigiri" / "old_hammer"）
        public Vector3 cameraOffset;    // 任意カメラ位置調整（0ならプリセット標準）
        public Vector3 lookOffset;      // 任意注視点調整
        public float fov;               // 画角上書き（0以下なら標準）
    }

    // 新聞の写真上に重ねる任意赤丸マーク（正規化座標：左下(0,0)〜右上(1,1)）
    [Serializable]
    public class StoryNewspaperAccentMark
    {
        public bool enabled;
        public float x = 0.5f;
        public float y = 0.5f;
        public float radius = 0.16f;    // 写真高さに対する割合（例：0.16）
    }

    // 新聞（章ごとに内容を差し替えられるテンプレートデータ）
    [Serializable]
    public class StoryNewspaper
    {
        public string header = "だるま新聞";
        public string headline;         // 見出し（\n で改行位置を手動指定できる）
        public string subhead;          // 小見出し（空なら非表示）
        public string body;             // 本文（1〜2文）
        public string image;            // 静止画スプライト差し替え（Resources パス。撮影の代わりに表示できる）
        public string art;              // 従来のコード描画フォールバック種別（例："prelude"）
        public StoryNewspaperPhotoShot photoShot; // ゲーム内撮影設定（静止画指定が無ければこちらを優先撮影）
        public StoryNewspaperAccentMark accentMark; // 写真上の任意赤丸マーク
        public string caption;          // 写真のキャプション（空なら出さない）
        // 囲み記事（columnTitle / columnBody、旧JSON互換として subHeader / subBody も読める）
        public string columnTitle;
        public string columnBody;
        public string subHeader;
        public string subBody;
        public bool isGogai;            // 赤い「号外」スタンプの有無

        public string ResolvedColumnTitle => !string.IsNullOrEmpty(columnTitle) ? columnTitle : subHeader;
        public string ResolvedColumnBody => !string.IsNullOrEmpty(columnBody) ? columnBody : subBody;
        public bool EffectiveIsGogai => isGogai || (!string.IsNullOrEmpty(header) && header.Contains("号外"));
    }

    // 対戦中に「そのキャラが脱落したとき」の台詞（他章の互換用）
    [Serializable]
    public class StoryOutLine
    {
        public string character;    // 脱落したキャラID（例：iwadaru）
        public bool triggerAlways;  // リトライ後も毎回出すか（第2章へびだる決着演出など）
        public bool climaxZoom;     // 脱落時にカメラ寄り＋スロー演出を行うか
        public bool climaxOnlyOnLastOut; // true なら最後のCPU脱落（決着の瞬間）のみクライマックス演出を出す
        public float climaxSlowScale = 0.3f;
        public float climaxSlowSeconds = 1.25f;
        public float climaxZoomDistance = 7.5f;
        public float climaxZoomFov = 25f;
        public List<StoryLine> lines = new List<StoryLine>();
    }

    // 会場会話（第2章など）のショット・立ち位置上書き定義
    [Serializable]
    public class StoryVenueShotConfig
    {
        public string id;
        public Vector3 camPos;
        public Vector3 camLook;
        public float fov = 40f;
        public bool useTwoShotPose;
    }

    // 第1章などのステージ会話用：章データ側から立ち位置・話者カメラを上書き指定する
    [Serializable]
    public class StoryStageCastOverride
    {
        public string id;
        public bool hasPose;
        public Vector3 position;
        public float yaw;
        public bool hasCamera;
        public Vector3 camPos;
        public Vector3 camLookOffset = new Vector3(0f, 1.62f, 0f);
        public float fov = 36f;
    }

    // 章1つ分
    [Serializable]
    public class StoryChapter
    {
        public string id;
        public string title;            // 章の名前（例：序章「はじまりは、おにぎり」）
        public string subtitle;         // サブタイトル（任意。空なら title から表示）
        // 未解放のあいだ伏せる名前（最終章の「？？？」）。空なら title をそのまま出す
        public string hiddenTitle;
        // 章選択の並び順（小さいほど下の段）と、解放に必要な章ID
        public int order;
        public string requiredChapter;  // 空なら最初から遊べる
        public string stageId;          // StageInfo の Id（例：DebugStage31）。空かつ CPU なしなら試合のない章
        public string sceneName = "AllStages";
        public string playerCharacter = "kidaru";
        public string playerDevice;     // 空なら ゲームパッド→キーボード の順で自動
        public string clearKey;         // 章クリアの保存キー（例：Story.Clear.prologue）
        public bool noMatch;            // 試合なしの演出のみの章なら true

        public bool HasMatch => !noMatch && !(string.IsNullOrEmpty(stageId) && (cpu == null || cpu.Count == 0));
        public StoryRules rules = new StoryRules();
        public List<StoryCpu> cpu = new List<StoryCpu>();
        public List<StorySpeaker> speakers = new List<StorySpeaker>();
        // 章ごとのVFX位置アンカー定義（3Dオフセット微調整・静止画向け正規化座標切替）
        public List<StoryVfxAnchor> vfxAnchors = new List<StoryVfxAnchor>();
        public List<StoryLine> before = new List<StoryLine>();
        public List<StoryLine> after = new List<StoryLine>();
        public List<StoryLine> defeat = new List<StoryLine>();
        // チュートリアル開始前に1回だけ出す短いルール説明（1行1ルール）
        public List<StoryLine> introRules = new List<StoryLine>();
        public List<TutorialStep> tutorial = new List<TutorialStep>();
        // チュートリアルのあと、試合を始める前の一言
        public List<StoryLine> matchStart = new List<StoryLine>();
        // 試合開始の小窓に出す一言（空なら「練習試合、開始！」）
        public string matchStartNotice;
        // 初回だけ出すイベントの台詞（打ち返し成功・いわの積み木が壁で砕けた）
        public List<StoryLine> reflectFirst = new List<StoryLine>();
        public List<StoryLine> wallBreakFirst = new List<StoryLine>();
        // 初回だけ出す連鎖の台詞（相手に当てたあと、抜けた積み木が別の積み木に当たった）
        public List<StoryLine> chainFirst = new List<StoryLine>();
        // 連鎖の詰まり防止で、一定時間たっても起きないときに出すヒント
        public List<StoryLine> chainHint = new List<StoryLine>();
        // カットシーン（type が空なら序章の部室ムービー）
        public StoryCutscene cutscene = new StoryCutscene();
        // 必殺技の覚醒イベント（初回だけ。対戦中の小窓で出す）
        public List<StoryLine> awakening = new List<StoryLine>();
        // 「追い詰められたら撃つ」必殺技イベント（第2章以降。初回だけ）
        public StorySpecialEvent specialEvent = new StorySpecialEvent();
        // 対戦中に一度だけ出す掛け合い（CPUが攻撃したときなど）
        public List<StoryLine> cpuTaunts = new List<StoryLine>();
        // CPU の掛け合いを「最初のショット」で出すか（false なら最初にダメージを与えたとき）
        public bool cpuTauntOnShot;
        // CPU の掛け合いを「最初の曲がる弾（蛇行）発射」で出すか（第2章へびだる用）
        public bool cpuTauntOnZigzagShot;
        // 初回だけ出す掛け合い（黄色い積み木を積んで増えたとき）
        public List<StoryLine> yellowExtra = new List<StoryLine>();
        // 初回だけ出す掛け合い（プレイヤーが初めて攻撃したとき）
        public List<StoryLine> playerAttackFirst = new List<StoryLine>();
        // 対戦開始（GO!の直後）に小窓で出す掛け合い（最終章。初回だけ）
        public List<StoryLine> startLines = new List<StoryLine>();
        // そのキャラが脱落したときの台詞（最終章。初回だけ・キャラごとに1回）
        public List<StoryOutLine> outLines = new List<StoryOutLine>();
        // 残り2人になったときの掛け合い（他章の互換用）。lastTwoCharacter が最後の相手のキャラID
        public string lastTwoCharacter;
        public List<StoryLine> lastTwoLines = new List<StoryLine>();
        // 対戦相手が積み木をすべて失ったときの初回掛け合い（最終章など）
        public List<StoryLine> opponentZeroStackLines = new List<StoryLine>();
        // ステージ会話（第1章など）の話者位置・カメラ上書き指定
        public List<StoryStageCastOverride> stageCast = new List<StoryStageCastOverride>();
        // 会場会話（第2章など）のカメラショット設定
        public List<StoryVenueShotConfig> venueShots = new List<StoryVenueShotConfig>();
        // 2択の branchId でジャンプする分岐先台詞ブロック一覧（最終章のエンディング分岐など）
        public List<StoryBranch> branches = new List<StoryBranch>();
        // 勝利後、会話（後）の最後のト書きに合わせて掲げる横断幕（空なら出さない）
        public string bannerText;
        public float bannerSeconds = 3.6f;
        // 勝利後の会話背景トーン（"" = 従来の章既定 / "bright" = 戦闘中に近い通常の明るさ / "sunset" = 夕方・セピア寄り / "dark" = シリアスな暗め）
        public string afterMood;
        public StoryNewspaper newspaper = new StoryNewspaper();

        public StoryBranch FindBranch(string branchId)
        {
            if (string.IsNullOrEmpty(branchId) || branches == null) return null;
            for (int i = 0; i < branches.Count; i++)
            {
                if (branches[i] != null && branches[i].id == branchId) return branches[i];
            }
            return null;
        }

        public StoryVfxAnchor FindVfxAnchor(string anchorName)
        {
            if (string.IsNullOrEmpty(anchorName) || vfxAnchors == null) return null;
            for (int i = 0; i < vfxAnchors.Count; i++)
            {
                if (vfxAnchors[i] != null && vfxAnchors[i].name == anchorName) return vfxAnchors[i];
            }
            return null;
        }

        public StoryStageCastOverride FindStageCast(string characterId)
        {
            if (string.IsNullOrEmpty(characterId) || stageCast == null) return null;
            for (int i = 0; i < stageCast.Count; i++)
            {
                if (stageCast[i] != null && stageCast[i].id == characterId) return stageCast[i];
            }
            return null;
        }
    }

    // 章データの読み込みと、話者・色の取り出し
    public static class StoryData
    {
        public const string ResourceFolder = "Story/";

        // 章IDから JSON を読む（無ければ null）
        public static StoryChapter Load(string chapterId)
        {
            if (string.IsNullOrEmpty(chapterId)) return null;
            var asset = Resources.Load<TextAsset>(ResourceFolder + chapterId);
            if (asset == null)
            {
                Debug.LogError("[Story] 台本が見つかりません: Resources/" + ResourceFolder + chapterId + ".json");
                return null;
            }
            var chapter = JsonUtility.FromJson<StoryChapter>(asset.text);
            if (chapter == null)
            {
                Debug.LogError("[Story] 台本を読めませんでした: " + chapterId);
                return null;
            }
            chapter.id = chapterId;
            return chapter;
        }

        // Resources/Story にある章を全部読む（章選択用。order の小さい順）
        public static List<StoryChapter> LoadAll()
        {
            var list = new List<StoryChapter>();
            var assets = Resources.LoadAll<TextAsset>("Story");
            if (assets != null)
            {
                foreach (var asset in assets)
                {
                    if (asset == null || string.IsNullOrEmpty(asset.text)) continue;
                    StoryChapter chapter = null;
                    try
                    {
                        chapter = JsonUtility.FromJson<StoryChapter>(asset.text);
                    }
                    catch (Exception e)
                    {
                        Debug.LogWarning("[Story] 台本を読めませんでした: " + asset.name + " / " + e.Message);
                    }
                    if (chapter == null) continue;
                    if (string.IsNullOrEmpty(chapter.id)) chapter.id = asset.name;
                    list.Add(chapter);
                }
            }
            list.Sort((a, b) =>
            {
                int byOrder = a.order.CompareTo(b.order);
                return byOrder != 0 ? byOrder : string.CompareOrdinal(a.id, b.id);
            });
            return list;
        }

        public static StorySpeaker FindSpeaker(StoryChapter chapter, string id)
        {
            if (chapter == null || string.IsNullOrEmpty(id)) return null;
            foreach (var s in chapter.speakers)
            {
                if (s != null && s.id == id) return s;
            }
            return null;
        }

        public static string SpeakerName(StoryChapter chapter, string id)
        {
            if (string.IsNullOrEmpty(id)) return "";
            string characterName = CharacterDisplayName(id);
            if (!string.IsNullOrEmpty(characterName)) return characterName;
            var s = FindSpeaker(chapter, id);
            return s != null && !string.IsNullOrEmpty(s.name) ? s.name : id;
        }

        // キャラクターデータ（SelectRoster）の表示名を参照する。見つからなければ null
        public static string CharacterDisplayName(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var settings = Yurube.Achievements.AchievementSettings.Instance;
            var roster = settings != null ? settings.Roster : null;
            if (roster == null || roster.characters == null) return null;
            foreach (var c in roster.characters)
            {
                if (c != null && c.id == id && !string.IsNullOrEmpty(c.displayName))
                    return c.displayName;
            }
            return null;
        }

        public static Color SpeakerColor(StoryChapter chapter, string id, Color fallback)
        {
            var s = FindSpeaker(chapter, id);
            if (s == null || string.IsNullOrEmpty(s.color)) return fallback;
            return ColorUtility.TryParseHtmlString(s.color, out var c) ? c : fallback;
        }

        // 話者の顔（キャラクターの立ち絵があれば使う。無ければ null）
        public static Sprite Portrait(StoryChapter chapter, string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var settings = Yurube.Achievements.AchievementSettings.Instance;
            var roster = settings != null ? settings.Roster : null;
            if (roster == null || roster.characters == null) return null;
            foreach (var c in roster.characters)
            {
                if (c != null && c.id == id) return c.portrait;
            }
            return null;
        }

        // イベントIDの実行（今は人形が揺れる演出だけ。増やすときはここに足す）
        public static event Action<string> EventPlayed;
        public static void PlayEvent(string eventId)
        {
            if (string.IsNullOrEmpty(eventId)) return;
            EventPlayed?.Invoke(eventId);
            if (eventId == "doll_shake") DollShake();
            else Debug.Log("[Story] イベント: " + eventId);
        }

        // 窓際のだるま人形を揺らす（StoryMovie 側で往復アニメーションを行う。無い場合のフォールバック）
        static void DollShake()
        {
            if (EventPlayed == null)
            {
                var doll = GameObject.Find("Doll");
                if (doll != null) doll.transform.localRotation = Quaternion.Euler(0f, 0f, 12f);
            }
            Debug.Log("[Story] だるま人形が カタ、と揺れた");
        }
    }

    // 画面に出す操作説明。ストーリー内のカットシーン・会話・実績で同じ表記を使う。
    // {btn:...} トークンを StoryButtonPrompt が現在の入力デバイス・割り当てに応じて展開する。
    public static class StoryText
    {
        public const string Advance = "{btn:Submit}：つぎへ";
        public const string Skip = "{btn:Cancel}：スキップ";
        public const string Hint = Advance + "　" + Skip;
    }
}
