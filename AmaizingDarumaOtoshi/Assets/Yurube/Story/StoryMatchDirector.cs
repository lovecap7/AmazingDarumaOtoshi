using System.Collections;
using System.Collections.Generic;
using Nakagawa;
using Nakahira;
using UnityEngine;
using UnityEngine.SceneManagement;
using Yurube;
using Yurube.Achievements;

namespace Yurube.Story
{
    // ストーリーの試合を進行する係。ストーリーの試合シーンに自動で付く（シーンに置く必要はない）。
    //  ・会話（前）→ チュートリアル → 勝敗で分岐
    //  ・会話中は試合を止める（DarumaMatch.Pause）。ただしポーズ画面は出さない（PauseMenu.SuppressForStory）
    //  ・勝利：リザルト → 実績カード → 会話（後）→ だるま新聞 → 章クリア保存 → メニューへ
    //  ・敗北：1行の台詞 → 同じシーンを読み直して再開（会話（前）は出さない・チュートリアルは続きから）
    //  ・序章：チュートリアルのあと、ストック1か一定時間で必殺技の覚醒イベントを1回だけ出す
    // 試合のルール自体は変えない（上に重ねるレイヤー）。実績の解除判定はふつうに動く。
    [DefaultExecutionOrder(-50)]
    public class StoryMatchDirector : MonoBehaviour
    {
        const string MenuSceneName = "MenuScene";

        [Header("序章ゲージチュートリアル")]
        [Tooltip("手順1（積んだ説明）のあと、時間経過の説明を出すまでの秒数（仮の初期値は15秒）")]
        [SerializeField, Min(1f)] float m_gaugeTimeHintSeconds = 15f;

        DarumaMatch m_match;
        DialogueRunner m_dialogue;
        StoryMovie m_movie;
        TutorialController m_tutorial;
        MatchPlayer m_player;
        StoryChapter m_chapter;

        bool m_finishedHandled;
        bool m_leavingForRetry;
        bool m_koRunning;
        bool m_matchRunning;
        bool m_awakeningRunning;
        bool m_lastStandRunning;
        bool m_lastStandHandled;
        bool m_stageMode;
        bool m_venueMode;
        bool m_finalMode;
        bool m_ch4FinalMode;
        bool m_nightRoomMode;
        float m_matchStartTime;
        float m_nextIncomingCheck;
        bool m_incomingBlock;
        // いま出している小窓の台詞の世代。新しいイベントが来たら、前の台詞の続きは打ち切る
        int m_smallGen;
        // プレイヤーの弾が相手に当たってから、連鎖が起きるまでを受け付ける時間
        float m_chainOpponentHitUntil = -1f;

        // ストーリー用のCPUパラメータ複製（元アセットを汚さず、Destroy時に解放）
        readonly List<CpuParams> m_runtimeCpuParams = new List<CpuParams>();
        // 特定の相手脱落時クライマックス演出（スロー＋カメラ寄り＋1行字幕）
        readonly object m_climaxTimeToken = new object();
        readonly Dictionary<MatchPlayer, Vector3> m_lastKnownPos = new Dictionary<MatchPlayer, Vector3>();
        readonly Dictionary<MatchPlayer, Vector3> m_lastEliminationPos = new Dictionary<MatchPlayer, Vector3>();
        readonly Dictionary<DarumaCharacter, MatchPlayer> m_knownBodyOwners = new Dictionary<DarumaCharacter, MatchPlayer>();
        bool m_climaxPlaying;
        MatchCamera m_climaxCam;
        Vector3 m_climaxCamPos;
        float m_climaxCamFov;
        float m_climaxCamWeight;
        float m_climaxBaseFixedDeltaTime = 0.02f;
        bool m_climaxChangedFixedDt;
        EliminationCinematic m_disabledCinematicDuringClimax;

        // 序章の必殺技ゲージチュートリアル（手順0〜4）
        bool m_gaugeHooked;
        bool m_gaugeStackHintDone;
        bool m_gaugeHitHintDone;
        bool m_gaugeTimeHintDone;
        bool m_gaugeFullTriggered;
        float m_gaugeStackHintAt = -1f;

        readonly HashSet<DarumaCharacter> m_hookedTauntBodies = new HashSet<DarumaCharacter>();
        DarumaCharacter m_hookedPlayerBody;
        DarumaCharacter m_hookedZeroStackBody;
        int m_opponentPrevStack;
        string m_finalEndingBranch;
        bool m_darukingUnlockBannerShown;

        bool IsPrologueGaugeTutorial => m_chapter != null && m_chapter.rules != null && m_chapter.rules.awakening;
        float GaugeTimeHintSeconds
        {
            get
            {
                var s = StorySettings.Instance;
                return s != null ? s.GaugeTimeHintSeconds : Mathf.Max(1f, m_gaugeTimeHintSeconds);
            }
        }

        // ストーリーの選択肢が選ばれたときに受け取る（最終章のエンディング分岐などで使用。第1章では保存せず保持のみ）
        public StoryChoiceResult? LastChoiceResult { get; private set; }
        public event System.Action<StoryChoiceResult> ChoiceSelected;
        // チュートリアルから使う
        public MatchPlayer Player => m_player;
        public DarumaMatch Match => m_match;

        // 覚醒イベントの保険の秒数（StorySettings が無ければ90秒）
        static float AwakeningSeconds => StorySettings.Instance != null ? StorySettings.Instance.AwakeningSeconds : 90f;

        // チュートリアルCPUの積み木の上限（Inspector の StorySettings が優先。0 なら章データ）
        int CpuBlockLimit
        {
            get
            {
                var settings = StorySettings.Instance;
                if (settings != null && settings.OverrideCpuBlockLimit > 0) return settings.OverrideCpuBlockLimit;
                if (settings != null && settings.TutorialCpuBlockLimit > 0) return settings.TutorialCpuBlockLimit;
                return m_chapter != null && m_chapter.rules != null ? m_chapter.rules.cpuBlockLimit : 0;
            }
        }

        // ストーリーの試合シーンが読み込まれたら、自動で付ける
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Init()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        static void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            if (!StorySession.IsRunning) return;
            var match = DarumaMatch.Current;
            if (match == null || match.gameObject.scene != scene) return;
            if (match.GetComponent<StoryMatchDirector>() == null) match.gameObject.AddComponent<StoryMatchDirector>();
        }

        // ドメインの再読み込みをしない設定でも、前の再生のフラグが残らないようにする
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            PauseMenu.SuppressForStory = false;
            PauseMenu.StoryMode = false;
            SpecialInput.Suspended = false;
            SpecialInput.StoryLocked = false;
            SpecialGaugeHUD.Suppressed = false;
            SpecialGaugeHUD.Visible = true;
            CpuSpecial.Disabled = false;
            DarumaMatch.AutoReturnToSelect = true;
            AchievementManager.StoryMode = false;
            MatchSetup.StoryNames = false;
        }

        void Start()
        {
            m_match = DarumaMatch.Current;
            m_chapter = StorySession.Chapter;
            if (m_match == null || m_chapter == null) { enabled = false; return; }
            m_venueMode = m_chapter.cutscene != null && m_chapter.cutscene.type == "venue";
            m_stageMode = m_chapter.cutscene != null && m_chapter.cutscene.type == "stage";
            m_finalMode = m_chapter.cutscene != null && m_chapter.cutscene.type == "final";
            m_ch4FinalMode = m_chapter.cutscene != null && m_chapter.cutscene.type == "ch4_final";
            m_nightRoomMode = m_chapter.cutscene != null && m_chapter.cutscene.type == "night_room";
            m_chainOpponentHitUntil = -1f;

            // ストーリー対戦中は過度な白飛び・強い色ずれを抑え、キャラと積み木が見分けやすい強度に調整する
            RallyVfx.StoryScreenEffectScale = 0.28f;
            KillExplosionVfx.StoryScreenEffectScale = 0.25f;

            PauseMenu.StoryMode = true;
            AchievementManager.StoryMode = true;
            MatchSetup.StoryNames = true;

            // 章の設定で CPU の必殺技を止められる（チュートリアルでは止める）
            if (m_chapter.rules != null && !m_chapter.rules.cpuSpecial) CpuSpecial.Disabled = true;
            SpecialGaugeHUD.Suppressed = false;
            // ゲージを見せる章は最初から見せる（第1章は見せ場まで隠す）
            bool gaugeFromStart = m_chapter.rules == null || m_chapter.rules.gaugeFromStart;
            SpecialGaugeHUD.Visible = gaugeFromStart || StorySession.AwakeningDone;
            // 序章では操作チュートリアル中はゲージを溜めず、練習試合開始後に溜める。満タンになるまで撃てない
            SpecialGauge.StoryGainScale = IsPrologueGaugeTutorial ? 0.0f : -1.0f;
            SpecialInput.StoryLocked = (IsPrologueGaugeTutorial || !gaugeFromStart) && !StorySession.AwakeningDone;

            m_dialogue = DialogueRunner.Create();
            m_dialogue.StoryLineStarted += OnStoryLineStarted;
            m_dialogue.StoryLineTextCompleted += OnStoryLineTextCompleted;
            m_dialogue.DialogueSkipped += OnDialogueSkipped;
            m_dialogue.ChoiceSelected += OnDialogueChoiceSelected;
            m_movie = StoryMovie.Create(m_chapter);
            // シーンが明けた瞬間にチュートリアルステージが見えないよう、黒いムービー画面で覆っておく
            m_movie.SetBlack();
            m_movie.Show();
            SpecialGaugeHUD.Suppressed = true;
            m_match.Finished += OnFinished;
            m_match.PlayerKO += OnPlayerKO;
            m_match.PlayerRespawned += OnPlayerRespawned;
            m_match.PlayerOut += OnPlayerOut;
            DarumaCharacter.AnyEliminated += OnAnyCharacterEliminated;
            HookYellowExtra();
            HookReflectEvents();
            HookChainEvents();
            StartCoroutine(RunStory());
        }

        void OnDestroy()
        {
            if (m_match != null)
            {
                m_match.Finished -= OnFinished;
                m_match.PlayerKO -= OnPlayerKO;
                m_match.PlayerRespawned -= OnPlayerRespawned;
                m_match.PlayerOut -= OnPlayerOut;
            }
            KidaruPassive.ExtraAdded -= OnYellowExtra;
            DarumaCharacter.AnyPickedUp -= OnStoryBlockPickedUp;
            DarumaCharacter.AnyEliminated -= OnAnyCharacterEliminated;
            UnhookPlayerFirstAttack();
            UnhookOpponentZeroStack();
            m_hookedTauntBodies.Clear();
            DarumaHammer.Hit -= OnHammerHit;
            DarumaHammer.ShotFired -= OnCpuShot;
            TumikiZigzag.AnyStarted -= OnZigzagShotStarted;
            IwaBlock.WallBroken -= OnIwaWallBroken;
            TumikiBlock.Hit -= OnBlockHitForChain;
            AchievementEvents.Chain -= OnChainForStory;
            UnhookPrologueGauge();
            TimeStop.End(m_climaxTimeToken);
            if (m_climaxChangedFixedDt)
            {
                Time.fixedDeltaTime = m_climaxBaseFixedDeltaTime;
                m_climaxChangedFixedDt = false;
            }
            if (m_climaxCam != null) m_climaxCam.ClearOverride();
            if (m_disabledCinematicDuringClimax != null) m_disabledCinematicDuringClimax.enabled = true;
            m_disabledCinematicDuringClimax = null;
            m_climaxPlaying = false;
            for (int i = 0; i < m_runtimeCpuParams.Count; i++)
            {
                if (m_runtimeCpuParams[i] != null) Destroy(m_runtimeCpuParams[i]);
            }
            m_runtimeCpuParams.Clear();
            RallyVfx.StoryScreenEffectScale = 1f;
            KillExplosionVfx.StoryScreenEffectScale = 1f;
            SpecialGauge.StoryGainScale = -1.0f;
            if (m_dialogue != null)
            {
                m_dialogue.StoryLineStarted -= OnStoryLineStarted;
                m_dialogue.StoryLineTextCompleted -= OnStoryLineTextCompleted;
                m_dialogue.DialogueSkipped -= OnDialogueSkipped;
                m_dialogue.ChoiceSelected -= OnDialogueChoiceSelected;
            }
            if (m_movie != null) Destroy(m_movie.gameObject);
            PreludeSfx.StopAll();

            // ポーズメニューからタイトルへ戻った等：ストーリーを中断し、次の試合に影響を残さない
            if (!m_leavingForRetry && StorySession.IsRunning)
            {
                StorySession.End();
                DarumaMatch.AutoReturnToSelect = true;
                StoryLauncher.RestoreDefaultFadeImmediate();
            }

            PauseMenu.SuppressForStory = false;
            PauseMenu.StoryMode = false;
            SpecialInput.Suspended = false;
            SpecialInput.StoryLocked = false;
            SpecialGaugeHUD.Suppressed = false;
            SpecialGaugeHUD.Visible = true;
            CpuSpecial.Disabled = false;
            LevelHud.Suppress = false;
            AchievementManager.StoryMode = false;
            // リトライ中は、次のシーンの Awake より前に名前表示を消さない
            // （消すと HUD が「1P」「CPU」で作られてしまう）
            if (!StorySession.IsRunning) MatchSetup.StoryNames = false;
            Time.timeScale = 1f;
            AudioListener.pause = false;
        }

        void Update()
        {
            TrackPlayerPositions();
            if (m_player == null || m_player.Character == null || m_finishedHandled) return;
            if (m_match != null && m_match.IsFinished) return;
            // 会話中（止めている間）は出さない。閉じたあとに改めて判定する
            if (m_dialogue != null && (m_dialogue.IsShowing || (m_match != null && m_match.IsPaused))) return;

            if (IsPrologueGaugeTutorial)
                UpdatePrologueGaugeTimeHint();
            else
                TryStartAwakening();
            TryStartSpecialEvent();
        }

        //========================================
        // 必殺技の覚醒イベント
        //========================================

        void TryStartAwakening()
        {
            if (!m_matchRunning || m_awakeningRunning) return;
            if (m_chapter == null || m_chapter.rules == null || !m_chapter.rules.awakening) return;
            if (StorySession.AwakeningDone || m_koRunning) return;

            bool lowStock = m_player.Stocks == 1;
            bool timeout = Time.unscaledTime - m_matchStartTime >= AwakeningSeconds;
            if (!lowStock && !timeout) return;
            StartCoroutine(Awakening());
        }

        IEnumerator Awakening()
        {
            m_awakeningRunning = true;
            SetStoryPaused(true);

            var gauge = m_player != null && m_player.Character != null
                ? m_player.Character.GetComponent<SpecialGauge>() : null;
            if (gauge != null) gauge.Fill();
            // ゲージを見せて、撃てる状態にする
            SpecialGaugeHUD.Visible = true;
            SpecialInput.StoryLocked = false;

            // 短い間を置いてから掛け合い（試合は止まっている）
            yield return new WaitForSecondsRealtime(0.45f);
            if (m_chapter.awakening != null)
            {
                foreach (var line in m_chapter.awakening)
                {
                    if (line == null) continue;
                    yield return m_dialogue.PlaySmall(line.speaker, line.text, m_chapter, 2.6f);
                }
            }

            // ここからは動かして、必殺技を実際に1回使ってもらう
            SetStoryPaused(false);
            string speaker = m_chapter != null && !string.IsNullOrEmpty(m_chapter.playerCharacter)
                ? m_chapter.playerCharacter
                : "akadaru";
            m_dialogue.ShowObjective(m_chapter, speaker, "{btn:Special}で必殺技！");

            bool used = false;
            System.Action<SpecialGauge> onConsumed = g =>
            {
                if (g == gauge) used = true;
            };
            SpecialGauge.Consumed += onConsumed;
            try
            {
                while (!used && !m_finishedHandled)
                {
                    if (m_player == null || m_player.Character == null) break;
                    yield return null;
                }
            }
            finally
            {
                SpecialGauge.Consumed -= onConsumed;
            }

            m_dialogue.HideObjective();
            if (used)
            {
                StorySession.AwakeningDone = true;
                Debug.Log("[Story] 必殺技の覚醒イベント完了");
            }
            m_awakeningRunning = false;
        }

        //========================================
        // 「追い詰められたら撃つ」必殺技イベント（第2章以降）
        //========================================

        void TryStartSpecialEvent()
        {
            var ev = m_chapter != null ? m_chapter.specialEvent : null;
            if (ev == null || !ev.enabled || m_finishedHandled || m_lastStandRunning || m_lastStandHandled) return;
            if (!m_matchRunning || m_koRunning) return;
            if (m_player == null || m_player.Character == null) return;

            var settings = StorySettings.Instance;
            int threshold = Mathf.Max(1, ev.stockThreshold);
            bool timeTrigger = ev.trigger == "time";
            bool lowStock = !timeTrigger && m_player.Stocks <= threshold;
            bool fallback = ev.timeFallback || (settings != null && settings.SpecialFallbackEnabled);
            float fallbackSeconds = ev.timeSeconds > 0f
                ? ev.timeSeconds
                : settings != null ? settings.SpecialFallbackSeconds : 90f;
            bool timeout = (timeTrigger || fallback)
                && Time.unscaledTime - m_matchStartTime >= Mathf.Max(1f, fallbackSeconds);
            if (!lowStock && !timeout) return;

            StartCoroutine(SpecialEvent(ev));
        }

        IEnumerator SpecialEvent(StorySpecialEvent ev)
        {
            m_lastStandRunning = true;
            m_lastStandHandled = true;
            bool replay = StorySession.LastStandPlayed;
            var settings = StorySettings.Instance;

            if (replay && !(ev.replayAssist && (settings == null || settings.SpecialReplayAssist)))
            {
                m_lastStandRunning = false;
                yield break;
            }

            // あかだるの必殺技は積み木1個以上が必要。ストック1直後は0個のことが多いので補助する
            EnsurePlayerHasBlock("必殺技イベントの補助");

            var gauge = m_player != null && m_player.Character != null
                ? m_player.Character.GetComponent<SpecialGauge>() : null;
            if (gauge != null) gauge.Fill();
            SpecialGaugeHUD.Visible = true;
            SpecialInput.StoryLocked = false;

            // 初回だけ、掛け合いがある場合は試合を止めて再生（約3秒ずつ）。リトライや台詞なし設定は補助だけ
            bool hasLines = ev.lines != null && ev.lines.Count > 0;
            if (!replay && hasLines)
            {
                if (ev.pause) SetStoryPaused(true);
                yield return new WaitForSecondsRealtime(0.35f);
                foreach (var line in ev.lines)
                {
                    if (line == null) continue;
                    yield return m_dialogue.PlaySmall(line.speaker, line.text, m_chapter, ev.lineSeconds > 0f ? ev.lineSeconds : -1f);
                }
                if (ev.pause) SetStoryPaused(false);
            }

            float promptSeconds = ev.promptSeconds > 0f
                ? ev.promptSeconds
                : settings != null ? settings.SpecialPromptSeconds : 10f;
            string prompt = string.IsNullOrEmpty(ev.prompt) ? "{btn:Special}で必殺技！" : ev.prompt;
            m_dialogue.ShowObjective(m_chapter, "", prompt);

            bool used = false;
            System.Action<SpecialGauge> onConsumed = g =>
            {
                if (g == gauge) used = true;
            };
            SpecialGauge.Consumed += onConsumed;
            try
            {
                float until = Time.unscaledTime + Mathf.Max(1f, promptSeconds);
                while (!used && !m_finishedHandled && Time.unscaledTime < until)
                {
                    yield return null;
                }
            }
            finally
            {
                SpecialGauge.Consumed -= onConsumed;
            }

            m_dialogue.HideObjective();
            if (!replay) StorySession.LastStandPlayed = true;
            Debug.Log(replay || !hasLines
                ? "[Story] 必殺技イベント（補助のみ）: ゲージ満タン＋プロンプト" + (used ? "（使用）" : "（時間切れ）")
                : "[Story] 必殺技イベント: ストック1で掛け合い→プロンプト" + (used ? "（使用）" : "（時間切れ）"));
            m_lastStandRunning = false;
        }

        // 必殺技・連鎖・チュートリアルの補助用。積み木が0個なら1個渡す
        public void EnsurePlayerHasBlock(string reason)
        {
            if (m_player == null || m_player.Character == null || m_player.Character.Stack == null) return;
            if (m_player.Character.Stack.Count > 0) return;

            Vector3 pos = m_player.Character.transform.position;
            TumikiBlock block = FindLooseBlock(pos);
            if (block == null) block = CreateAssistBlock(pos + m_player.Character.transform.forward * 1.2f);
            if (block == null) return;
            m_player.Character.Stack.AddBottom(block);
            Debug.Log("[Story] " + reason + "：積み木を1個渡しました");
        }

        // チュートリアル用：プレイヤー付近に落ちている積み木が少なければ周囲に補充する
        public void SpawnTutorialBlocksNearPlayer(int desiredCount)
        {
            if (m_player == null || m_player.Character == null || desiredCount <= 0) return;
            Vector3 center = m_player.Character.transform.position;
            int nearby = 0;
            var blocks = UnityEngine.Object.FindObjectsByType<TumikiBlock>();
            foreach (var b in blocks)
            {
                if (b == null || b.CurrentState != TumikiBlock.State.Loose) continue;
                Vector3 d = b.transform.position - center;
                d.y = 0f;
                if (d.sqrMagnitude <= 36f) nearby++;
            }

            Vector3 forward = m_player.Character.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);

            for (int i = nearby; i < desiredCount; i++)
            {
                float side = (i % 2 == 0 ? 1f : -1f) * (1.5f + 0.6f * i);
                Vector3 candidate = center + forward * 2.4f + right * side;
                SpawnAssistBlock(candidate);
            }
        }

        // 「あっ、ぼくの積み木、増えました！」：黄色の追加分が積まれたとき（チュートリアル後・初回だけ）
        void HookYellowExtra()
        {
            if (m_chapter == null || m_chapter.yellowExtra == null || m_chapter.yellowExtra.Count == 0) return;
            KidaruPassive.ExtraAdded += OnYellowExtra;
            DarumaCharacter.AnyPickedUp += OnStoryBlockPickedUp;
        }

        bool IsCharacterId(DarumaCharacter character, string characterId)
        {
            if (character == null || m_match == null || string.IsNullOrEmpty(characterId)) return false;
            foreach (var p in m_match.Players)
            {
                if (p != null && p.Character == character && p.CharacterData != null && p.CharacterData.id == characterId)
                    return true;
            }
            return false;
        }

        void OnYellowExtra(DarumaCharacter character)
        {
            if (m_finishedHandled || StorySession.YellowExtraPlayed) return;
            if (!m_matchRunning || m_awakeningRunning || m_dialogue == null || m_dialogue.IsShowing) return;
            if (!IsCharacterId(character, "kidaru")) return;
            if (m_match != null && m_match.IsPaused) return;

            StorySession.YellowExtraPlayed = true;
            StartCoroutine(PlayLines(m_chapter.yellowExtra));
        }

        // DarumaLevel 移行後は KidaruPassive が止まっているため、序章の演出用に初回だけ黄色い積み木を1個増やして掛け合いを出す
        void OnStoryBlockPickedUp(TumikiPickupInfo info)
        {
            if (DarumaLevel.LegacyPassives) return;
            if (m_finishedHandled || StorySession.YellowExtraPlayed) return;
            if (!m_matchRunning || m_awakeningRunning || m_dialogue == null || m_dialogue.IsShowing) return;
            if (m_match != null && m_match.IsPaused) return;
            if (!info.StackGrew || info.Block == null || info.Block.Color != TumikiColor.Yellow) return;
            if (!IsCharacterId(info.Character, "kidaru")) return;

            var stack = info.Character.Stack;
            if (stack != null && stack.Count < stack.MaxCount)
            {
                var extra = CreateAssistBlock(info.Character.transform.position);
                if (extra != null)
                {
                    extra.SetColor(TumikiColor.Yellow);
                    var overflow = stack.AddBottom(extra);
                    if (overflow != null) Destroy(overflow.gameObject);
                }
            }

            StorySession.YellowExtraPlayed = true;
            StartCoroutine(PlayLines(m_chapter.yellowExtra));
        }

        //========================================
        // 止める・動かす
        //========================================

        // ストーリーの会話用に試合を止める／動かす。
        // DarumaMatch.Pause はポーズ画面も開くので、会話中は PauseMenu に「出さない」と伝える。
        public void SetStoryPaused(bool paused)
        {
            if (m_match == null) return;
            if (paused)
            {
                if (m_match.IsPaused) return;
                if (!m_match.CanPause) return;
                PauseMenu.SuppressForStory = true;
                SpecialInput.Suspended = true;
                if (!m_match.Pause())
                {
                    PauseMenu.SuppressForStory = false;
                    SpecialInput.Suspended = false;
                }
            }
            else
            {
                if (m_match.IsPaused) m_match.Resume();
                PauseMenu.SuppressForStory = false;
                SpecialInput.Suspended = false;
            }
        }

        // 会話中はカウントダウンの数字を隠す（会話の後ろに残らないように）
        void SetCountdownHidden(bool hidden)
        {
            if (m_match == null) return;
            var view = m_match.GetComponent<StartCountdownView>();
            if (view != null) view.SetHidden(hidden);
        }

        //========================================
        // 進行
        //========================================

        // ストーリーのカットシーン用。無敵の点滅などで体のRendererが切れていても、
        // カットシーンのあいだは全員の見た目を出しておく（ハンマーだけになるのを防ぐ）
        void EnsureStoryBodiesVisible()
        {
            if (m_match == null) return;
            foreach (var p in m_match.Players)
            {
                if (p == null || p.Character == null) continue;
                if (!p.Character.gameObject.activeSelf) p.Character.gameObject.SetActive(true);
                // 体の見た目（Visual / Head）が非アクティブになっていても戻す
                var visual = p.Character.transform.Find("Visual");
                if (visual != null && !visual.gameObject.activeSelf) visual.gameObject.SetActive(true);
                var stack = p.Character.transform.Find("Visual/Stack");
                if (stack != null && !stack.gameObject.activeSelf) stack.gameObject.SetActive(true);
                var head = p.Character.Stack != null ? p.Character.Stack.Head : null;
                if (head == null) head = p.Character.transform.Find("Visual/Stack/Head");
                if (head != null && !head.gameObject.activeSelf) head.gameObject.SetActive(true);
                var renderers = p.Character.GetComponentsInChildren<Renderer>(true);
                foreach (var r in renderers)
                {
                    if (r != null) r.enabled = true;
                }
                Debug.Log($"[Story] カットシーン表示: {p.Label} Head={(head != null)} Renderers={renderers.Length}");
            }
        }

        IEnumerator RunStory()
        {
            // 試合の準備（プレイヤーが出るまで待つ）
            while (m_match != null && m_player == null)
            {
                foreach (var p in m_match.Players)
                {
                    if (p != null && !p.IsCpu) { m_player = p; break; }
                }
                yield return null;
            }

            // HUD・カウントダウン・ポーズ画面が作られるのを待つ
            yield return null;

            HookTaunts();
            HookPlayerFirstAttack();
            HookOpponentZeroStack();
            ApplyCpuBlockLimit(CpuBlockLimit);
            ApplyChapterCpuTuning();

            // 会話（前）：フェーダーが明けて、止められるようになってから
            if (!StorySession.IntroPlayed)
            {
                while (m_match == null || !m_match.CanPause) yield return null;
                SetCountdownHidden(true);
                SetStoryPaused(true);
                // 背景をムービーにして、カットシーン → 会話
                m_dialogue.SetDimAlpha(0.3f);
                // ムービー中は OnGUI のゲージが映像の上に出てしまうので止める
                SpecialGaugeHUD.Suppressed = true;
                // カットシーンで体が消えないよう、出ている全員の見た目を有効にしておく
                EnsureStoryBodiesVisible();
                if (m_stageMode) yield return m_movie.PlayStageIntro(m_chapter);
                else if (m_venueMode) yield return m_movie.PlayVenueIntro(m_chapter);
                else if (m_finalMode) yield return m_movie.PlayFinalIntro(m_chapter);
                else if (m_ch4FinalMode) yield return m_movie.PlayCh4FinalIntro(m_chapter);
                else if (m_nightRoomMode) yield return m_movie.PlayNightRoomIntro(m_chapter);
                else yield return m_movie.PlayOpening();
                // 章クリア済みの再プレイで B を押したら、カットシーンだけでなく会話（前）も飛ばす
                bool skipBefore = StoryProgress.IsCleared(m_chapter.id) && m_movie.WasSkipped;
                if (!skipBefore)
                {
                    yield return m_dialogue.PlayBig(m_chapter, m_chapter.before, null, null, OnBeforeDialogueLine);
                    m_movie.EndConversation(false);
                }
                StorySession.MarkIntroPlayed();
                m_dialogue.SetDimAlpha(0.62f);
                bool isPrologue = m_chapter.id == StoryLauncher.PrologueId;
                yield return m_movie.FadeToBlack(isPrologue ? 0.30f : 0.4f);
                // ここで映像画面を消すと、黒幕も一緒に消えてステージが一瞬映る。
                // 黒い画面だけ残し、序章なら短い試合タイトルカードを出してからフェードでステージを見せる
                m_movie.HideViewKeepBlack();
                // GO! の瞬間に会話の操作ヒントが残らないようにする
                m_dialogue.HideHint();
                m_movie.HideHint();
                if (isPrologue && !skipBefore)
                {
                    yield return m_dialogue.PlayMatchCard("七転高校 練習試合", m_chapter.subtitle, 1.5f);
                }
                else
                {
                    yield return new WaitForSecondsRealtime(1.45f);
                }
                yield return m_movie.FadeOutBlack(0.30f);
                SpecialGaugeHUD.Suppressed = false;
                SetCountdownHidden(false);
                SetStoryPaused(false);
            }
            else
            {
                // リトライ：オープニングは出さない。黒いムービー画面だけ片づける
                m_movie.Hide();
                SpecialGaugeHUD.Suppressed = false;
            }

            // チュートリアル（到達したステップから）
            if (m_match == null) yield break;
            m_tutorial = gameObject.AddComponent<TutorialController>();
            m_tutorial.Setup(m_chapter, m_dialogue, this, m_match);
            yield return m_tutorial.Run();

            // ここから試合開始。覚醒イベントの保険の秒数はここから数える
            m_matchRunning = true;
            m_matchStartTime = Time.unscaledTime;

            if (IsPrologueGaugeTutorial)
            {
                SpecialGauge.StoryGainScale = 1.0f;
                if (!StorySession.AwakeningDone)
                    StartCoroutine(StartPrologueGaugeTutorial());
            }
        }

        //========================================
        // 序章：必殺技ゲージのチュートリアル（手順0〜4）
        //========================================

        void HookPrologueGauge()
        {
            if (m_gaugeHooked) return;
            m_gaugeHooked = true;
            SpecialGauge.Gained += OnPrologueGaugeGained;
        }

        void UnhookPrologueGauge()
        {
            if (!m_gaugeHooked) return;
            m_gaugeHooked = false;
            SpecialGauge.Gained -= OnPrologueGaugeGained;
        }

        IEnumerator StartPrologueGaugeTutorial()
        {
            HookPrologueGauge();
            yield break;
        }

        void OnPrologueGaugeGained(SpecialGauge gauge, float added, SpecialGauge.GainReason reason)
        {
            if (m_finishedHandled || !m_matchRunning || StorySession.AwakeningDone) return;
            if (gauge == null || m_player == null || gauge.Character != m_player.Character) return;

            // 手順4（満タン）は、手順1〜3の途中でも最優先で実行する
            if (gauge.IsFull && !m_gaugeFullTriggered)
            {
                m_gaugeFullTriggered = true;
                StartCoroutine(PrologueFullSpecialPrompt(gauge));
                return;
            }

            if (m_gaugeFullTriggered || m_awakeningRunning) return;

            // 手順1：積み木を積んだとき
            if (!m_gaugeStackHintDone && reason == SpecialGauge.GainReason.StackBlock)
            {
                m_gaugeStackHintDone = true;
                m_gaugeStackHintAt = Time.unscaledTime;
                if (m_dialogue != null)
                {
                    m_dialogue.StartCoroutine(m_dialogue.PlaySmall("midaru", "積むと10pt入ります。100ptで必殺技です。", m_chapter, 3.2f));
                }
                return;
            }

            // 手順2：ハンマーで直接殴ってダメージを与えたとき
            if (!m_gaugeHitHintDone && reason == SpecialGauge.GainReason.DirectHit)
            {
                m_gaugeHitHintDone = true;
                if (m_dialogue != null)
                {
                    m_dialogue.StartCoroutine(m_dialogue.PlaySmall("midaru", "ハンマーで直接殴ると15pt。……データ通りです。", m_chapter, 3.2f));
                }
            }
        }

        // 手順3：手順1のあと一定時間（既定15秒）が経ったら時間経過の説明を出す
        void UpdatePrologueGaugeTimeHint()
        {
            if (!m_matchRunning || StorySession.AwakeningDone) return;
            if (m_gaugeTimeHintDone || m_gaugeFullTriggered || m_awakeningRunning) return;
            if (!m_gaugeStackHintDone || m_gaugeStackHintAt < 0f) return;
            if (Time.unscaledTime - m_gaugeStackHintAt < GaugeTimeHintSeconds) return;

            m_gaugeTimeHintDone = true;
            if (m_dialogue != null)
            {
                m_dialogue.StartCoroutine(m_dialogue.PlaySmall("midaru", "近くに敵がいる間や、動いている間も少しずつ溜まります。戦うこと自体が、溜める行為です。", m_chapter, 3.8f));
            }
        }

        // 手順4：満タンになった瞬間にゲームを止め、[Y]で必殺技を発動させる
        IEnumerator PrologueFullSpecialPrompt(SpecialGauge gauge)
        {
            m_awakeningRunning = true;
            UnhookPrologueGauge();

            SetStoryPaused(true);
            if (m_dialogue != null)
            {
                m_dialogue.CloseSmallWindow();
                m_dialogue.ShowObjective(m_chapter, "midaru", "{btn:Special}で必殺技！");
            }
            SpecialInput.StoryLocked = false;

            // 同じフレームの押下で暴発しないよう 1 フレーム待つ
            yield return null;

            while (!m_finishedHandled)
            {
                if (m_player == null || m_player.Character == null) break;
                if (SpecialInput.WasPressedIgnoringPause(m_player.Character))
                {
                    SetStoryPaused(false);
                    var ch = m_player.Character;
                    var special = ch.GetComponent<ISpecialAbility>();
                    if (special is AkadaruSpecial ak && !ak.UsesHammerStorm && ch.Stack != null && ch.Stack.Count == 0)
                    {
                        EnsurePlayerHasBlock("序章必殺技チュートリアルの補助");
                    }

                    bool activated = special != null && special.TryActivate();
                    // ハンマー振り中に満タン→停止した場合、解除直後の数フレームは IsBusy が残るため完了まで待って発動する
                    float retryUntil = Time.unscaledTime + 0.6f;
                    while (!activated && !m_finishedHandled && Time.unscaledTime < retryUntil)
                    {
                        yield return null;
                        if (m_player == null || m_player.Character == null) break;
                        ch = m_player.Character;
                        special = ch.GetComponent<ISpecialAbility>();
                        if (special is AkadaruSpecial akRetry && !akRetry.UsesHammerStorm && ch.Stack != null && ch.Stack.Count == 0)
                        {
                            EnsurePlayerHasBlock("序章必殺技チュートリアルの補助");
                        }
                        activated = special != null && special.TryActivate();
                    }

                    if (activated)
                    {
                        StorySession.AwakeningDone = true;
                        Debug.Log("[Story] 序章ゲージチュートリアル完了（必殺技発動）");
                    }
                    break;
                }
                yield return null;
            }

            if (m_dialogue != null)
            {
                m_dialogue.HideObjective();
            }
            if (!m_finishedHandled && m_match != null && m_match.IsPaused) SetStoryPaused(false);
            m_awakeningRunning = false;
        }

        void TrackPlayerPositions()
        {
            if (m_match == null) return;
            foreach (var p in m_match.Players)
            {
                if (p == null || p.Character == null) continue;
                m_knownBodyOwners[p.Character] = p;
                m_lastKnownPos[p] = p.Character.transform.position;
            }
        }

        // 脱落して MatchPlayer.Character が null になる前に、対象本人の実座標を保存する
        void OnAnyCharacterEliminated(DarumaCharacter c)
        {
            if (c == null) return;
            MatchPlayer owner = null;
            if (!m_knownBodyOwners.TryGetValue(c, out owner) && m_match != null)
                owner = m_match.PlayerOf(c);
            if (owner == null) return;
            Vector3 pos = c.EliminationPosition != Vector3.zero ? c.EliminationPosition : c.transform.position;
            m_lastEliminationPos[owner] = pos;
            m_lastKnownPos[owner] = pos;
        }

        StoryCpu FindCpuConfig(MatchPlayer p)
        {
            if (p == null || !p.IsCpu || p.Entry == null || m_chapter == null || m_chapter.cpu == null) return null;
            int cfgIndex = p.Entry.playerIndex - 1;
            if (cfgIndex < 0 || cfgIndex >= m_chapter.cpu.Count) return null;
            var cfg = m_chapter.cpu[cfgIndex];
            if (cfg == null) return null;
            if (p.CharacterData != null && !string.IsNullOrEmpty(cfg.character) && p.CharacterData.id != cfg.character) return null;
            return cfg;
        }

        // 章・キャラ単位の積み木の上限を適用する（個別 maxBlocks を優先し、無指定なら章の limit。0 なら無制限）
        public void ApplyCpuBlockLimit(int limit)
        {
            if (m_match == null) return;
            foreach (var p in m_match.Players)
            {
                if (p == null || !p.IsCpu || p.Character == null || p.Character.Stack == null) continue;
                var cfg = FindCpuConfig(p);
                int effective = (cfg != null && cfg.maxBlocks > 0) ? cfg.maxBlocks : limit;
                if (effective > 0) p.Character.Stack.SetMaxCount(effective);
            }
        }

        // 復活で体が作り直されたら、CPUの上限・掛け合いフック・プレイヤー攻撃フックをかけ直す
        void OnPlayerRespawned(MatchPlayer p)
        {
            if (p == null) return;
            if (!p.IsCpu)
            {
                HookPlayerFirstAttack();
                return;
            }
            ApplyCpuBlockLimit(CpuBlockLimit);
            HookCpuTaunt(p);
            HookOpponentZeroStack();
        }

        // 対戦相手（最終章のだるきんぐ等）が積み木をすべて失ったときの初回掛け合いを監視する
        void HookOpponentZeroStack()
        {
            if (m_chapter == null || m_chapter.opponentZeroStackLines == null || m_chapter.opponentZeroStackLines.Count == 0) return;
            if (m_match == null) return;
            string targetId = m_chapter.cpu != null && m_chapter.cpu.Count > 0 ? m_chapter.cpu[0].character : null;
            MatchPlayer target = !string.IsNullOrEmpty(targetId) ? FindCpu(targetId) : null;
            var body = target != null ? target.Character : null;
            if (body == null || body.Stack == null || body == m_hookedZeroStackBody) return;

            UnhookOpponentZeroStack();
            m_hookedZeroStackBody = body;
            m_opponentPrevStack = body.Stack.Count;
            body.Stack.Changed += OnOpponentStackChanged;
        }

        void UnhookOpponentZeroStack()
        {
            if (m_hookedZeroStackBody != null && m_hookedZeroStackBody.Stack != null)
                m_hookedZeroStackBody.Stack.Changed -= OnOpponentStackChanged;
            m_hookedZeroStackBody = null;
            m_opponentPrevStack = 0;
        }

        void OnOpponentStackChanged()
        {
            if (m_hookedZeroStackBody == null || m_hookedZeroStackBody.Stack == null) return;
            int current = m_hookedZeroStackBody.Stack.Count;
            bool droppedToZero = m_opponentPrevStack > 0 && current == 0;
            m_opponentPrevStack = current;

            if (!droppedToZero || m_finishedHandled || !m_matchRunning) return;
            if (m_chapter == null || m_chapter.opponentZeroStackLines == null || m_chapter.opponentZeroStackLines.Count == 0) return;
            string key = m_chapter.id + ".opponentZeroStack";
            if (StorySession.HasEvent(key)) return;
            StorySession.MarkEvent(key);
            StartCoroutine(PlayLines(m_chapter.opponentZeroStackLines));
        }

        void HookPlayerFirstAttack()
        {
            if (m_chapter == null || m_chapter.playerAttackFirst == null || m_chapter.playerAttackFirst.Count == 0) return;
            var body = m_player != null ? m_player.Character : null;
            if (body == null || body == m_hookedPlayerBody) return;
            UnhookPlayerFirstAttack();
            m_hookedPlayerBody = body;
            m_hookedPlayerBody.CommandReceived += OnPlayerCommandForFirstAttack;
        }

        void UnhookPlayerFirstAttack()
        {
            if (m_hookedPlayerBody != null)
            {
                m_hookedPlayerBody.CommandReceived -= OnPlayerCommandForFirstAttack;
                m_hookedPlayerBody = null;
            }
        }

        void OnPlayerCommandForFirstAttack(DarumaCommand command)
        {
            if (m_finishedHandled || !m_matchRunning || m_awakeningRunning || m_koRunning) return;
            if (m_chapter == null || m_chapter.playerAttackFirst == null || m_chapter.playerAttackFirst.Count == 0) return;
            if (m_dialogue == null || m_dialogue.IsShowing) return;
            if (m_match != null && m_match.IsPaused) return;
            if (m_player == null || m_player.Character == null || m_player.Character.MovementOnly) return;

            bool attacked = command.Sweep
                || (command.Shot && m_player.Character.Stack != null && m_player.Character.Stack.Count > 0 && m_player.Character.CanStartShot);
            if (!attacked) return;

            string key = m_chapter.id + ".playerAttackFirst";
            if (StorySession.HasEvent(key)) return;
            StorySession.MarkEvent(key);
            StartCoroutine(PlayLines(m_chapter.playerAttackFirst));
        }

        void HookTaunts()
        {
            if (m_match == null || m_chapter.cpuTaunts == null) return;
            foreach (var p in m_match.Players)
            {
                HookCpuTaunt(p);
            }
            // 第2章のへびだるのように「攻撃したとき」で出したい章は、ショットでも拾う
            if (m_chapter.cpuTauntOnZigzagShot) TumikiZigzag.AnyStarted += OnZigzagShotStarted;
            else if (m_chapter.cpuTauntOnShot) DarumaHammer.ShotFired += OnCpuShot;
        }

        // 章データ（cpu[].aggressionScale / dodgeScale / collectUntil 等）をランタイム複製 CpuParams に反映（CPU AIロジック本体は変更しない）
        void ApplyChapterCpuTuning()
        {
            if (m_match == null || m_chapter == null || m_chapter.cpu == null) return;
            foreach (var p in m_match.Players)
            {
                var cfg = FindCpuConfig(p);
                if (cfg == null) continue;

                var cpu = p.CommandSource as DarumaCpu;
                if (cpu == null || cpu.Params == null) continue;

                float agg = cfg.aggressionScale > 0f ? cfg.aggressionScale : 1f;
                float dodge = cfg.dodgeScale > 0f ? cfg.dodgeScale : 1f;
                float think = cfg.thinkIntervalScale > 0f ? cfg.thinkIntervalScale : 1f;
                float shot = cfg.shotIntervalScale > 0f ? cfg.shotIntervalScale : 1f;
                float collectScale = cfg.collectScoreScale > 0f ? cfg.collectScoreScale : 1f;
                float fleeScale = cfg.fleeScale > 0f ? cfg.fleeScale : 1f;
                bool hasCollectUntil = cfg.collectUntil > 0;
                if (Mathf.Approximately(agg, 1f) && Mathf.Approximately(dodge, 1f)
                    && Mathf.Approximately(think, 1f) && Mathf.Approximately(shot, 1f)
                    && Mathf.Approximately(collectScale, 1f) && Mathf.Approximately(fleeScale, 1f)
                    && !hasCollectUntil)
                    continue;

                var clone = Instantiate(cpu.Params);
                clone.name = cpu.Params.name + "_Story_" + cfg.character;
                m_runtimeCpuParams.Add(clone);

                if (!Mathf.Approximately(agg, 1f))
                {
                    clone.MeleeScore = Mathf.Clamp01(clone.MeleeScore * agg);
                    clone.ShotScore = Mathf.Clamp01(clone.ShotScore * agg);
                    clone.NearFightScore = Mathf.Clamp01(clone.NearFightScore * agg);
                    clone.RivalFightScore = Mathf.Clamp01(clone.RivalFightScore * agg);
                    clone.WaitScore = Mathf.Clamp(clone.WaitScore / Mathf.Max(0.25f, agg), 0.05f, 1f);
                }
                if (!Mathf.Approximately(dodge, 1f))
                {
                    clone.DodgeChance = Mathf.Clamp01(clone.DodgeChance * dodge);
                    clone.DodgeMoveChance = Mathf.Clamp01(clone.DodgeMoveChance * dodge);
                    clone.ReadJumpRate = Mathf.Max(0f, clone.ReadJumpRate * dodge);
                    clone.ReadJumpOnEnterChance = Mathf.Clamp01(clone.ReadJumpOnEnterChance * dodge);
                }
                if (!Mathf.Approximately(think, 1f))
                {
                    clone.ThinkInterval = Mathf.Max(0.05f, clone.ThinkInterval * think);
                }
                if (!Mathf.Approximately(shot, 1f))
                {
                    clone.ShotIntervalMin = Mathf.Max(0.15f, clone.ShotIntervalMin * shot);
                    clone.ShotIntervalMax = Mathf.Max(clone.ShotIntervalMin, clone.ShotIntervalMax * shot);
                }
                if (hasCollectUntil)
                {
                    clone.CollectUntil = Mathf.Clamp(cfg.collectUntil, 1, 10);
                    clone.PlayfulStack = Mathf.Clamp(Mathf.Min(clone.PlayfulStack, clone.CollectUntil), 1, 10);
                }
                if (!Mathf.Approximately(collectScale, 1f))
                {
                    clone.CollectScore = Mathf.Clamp01(clone.CollectScore * collectScale);
                    clone.PlayfulCollectScore = Mathf.Clamp01(clone.PlayfulCollectScore * collectScale);
                }
                if (!Mathf.Approximately(fleeScale, 1f))
                {
                    clone.StackThreatUrgency = Mathf.Clamp01(clone.StackThreatUrgency * fleeScale);
                    clone.FleeEnterDistance = Mathf.Max(1.0f, clone.FleeEnterDistance * fleeScale);
                    clone.FleeExitDistance = Mathf.Max(clone.FleeEnterDistance + 1.0f, clone.FleeExitDistance * fleeScale);
                }
                cpu.Params = clone;
            }
        }

        void HookCpuTaunt(MatchPlayer p)
        {
            if (m_chapter == null || m_chapter.cpuTaunts == null) return;
            if (p == null || !p.IsCpu || p.Character == null) return;
            var character = p.Character;
            if (!m_hookedTauntBodies.Add(character)) return;
            character.DealtDamage += attacker => OnCpuAttack(character, attacker);
        }

        // CPU が攻撃したときの掛け合い（同じ台詞は一度だけ・数秒で自動的に閉じる）
        void OnCpuAttack(DarumaCharacter cpu, DarumaCharacter attacker)
        {
            if (m_finishedHandled || attacker != cpu) return;
            if (m_match == null || m_player == null || m_player.Character == null) return;
            if (attacker == m_player.Character) return;

            // どの CPU かは、キャラクターの持ち主から話者IDを決める
            string speaker = null;
            foreach (var p in m_match.Players)
            {
                if (p != null && p.Character == cpu && p.CharacterData != null) { speaker = p.CharacterData.id; break; }
            }
            PlayCpuTaunt(speaker);
        }

        // CPU が股抜きショットを撃った（初回だけ台詞）
        void OnCpuShot(HammerHitInfo info)
        {
            if (m_finishedHandled || m_match == null) return;
            if (!(info.Owner is DarumaCharacter character)) return;
            var player = m_match.PlayerOf(character);
            if (player == null || !player.IsCpu || player.CharacterData == null) return;
            PlayCpuTaunt(player.CharacterData.id);
        }

        // CPU が曲がる弾（TumikiZigzag）を撃った（実際に曲がる弾を発射した直後に1回だけ）
        void OnZigzagShotStarted(TumikiZigzag zig, DarumaCharacter shooter, TumikiBlock block)
        {
            if (m_finishedHandled || m_match == null || shooter == null) return;
            var player = m_match.PlayerOf(shooter);
            if (player == null || !player.IsCpu || player.CharacterData == null) return;
            PlayCpuTaunt(player.CharacterData.id);
        }

        void PlayCpuTaunt(string speaker)
        {
            if (m_chapter == null || m_dialogue == null || string.IsNullOrEmpty(speaker)) return;
            // 同じ掛け合いは一度だけ（リトライでも繰り返さない）
            string eventKey = m_chapter.id + ".taunt." + speaker;
            if (StorySession.HasEvent(eventKey)) return;

            foreach (var line in m_chapter.cpuTaunts)
            {
                if (line == null || line.speaker != speaker) continue;
                StorySession.MarkEvent(eventKey);
                StartCoroutine(PlayLines(new List<StoryLine> { line }));
                break;
            }
        }

        //========================================
        // 初回だけの掛け合い（第1章）
        //========================================

        void HookReflectEvents()
        {
            DarumaHammer.Hit += OnHammerHit;
            IwaBlock.WallBroken += OnIwaWallBroken;
        }

        // プレイヤーが飛んできた積み木を打ち返した（初回だけ台詞）
        void OnHammerHit(HammerHitInfo info)
        {
            if (m_finishedHandled || info.ReturnCount <= 0) return;
            if (m_player == null || m_player.Character == null) return;
            if (!ReferenceEquals(info.Owner, m_player.Character)) return;
            NotifyReflectSuccess();
        }

        public void NotifyReflectSuccess()
        {
            if (m_chapter == null || m_dialogue == null) return;
            string key = m_chapter.id + ".reflect";
            if (StorySession.HasEvent(key)) return;
            StorySession.MarkEvent(key);
            if (m_chapter.reflectFirst != null && m_chapter.reflectFirst.Count > 0)
                StartCoroutine(PlayLines(m_chapter.reflectFirst));
        }

        // いわだるの積み木が壁で砕けた（初回だけ台詞）
        void OnIwaWallBroken(IDarumaAttacker owner)
        {
            if (m_finishedHandled || m_chapter == null) return;
            var iwa = FindCpu("iwadaru");
            if (iwa == null || iwa.Character == null || !ReferenceEquals(owner, iwa.Character)) return;

            string key = m_chapter.id + ".wall";
            if (StorySession.HasEvent(key)) return;
            StorySession.MarkEvent(key);
            if (m_chapter.wallBreakFirst != null && m_chapter.wallBreakFirst.Count > 0)
                StartCoroutine(PlayLines(m_chapter.wallBreakFirst));
        }

        MatchPlayer FindCpu(string characterId)
        {
            if (m_match == null || string.IsNullOrEmpty(characterId)) return null;
            foreach (var p in m_match.Players)
            {
                if (p != null && p.IsCpu && p.CharacterData != null && p.CharacterData.id == characterId) return p;
            }
            return null;
        }

        //========================================
        // 連鎖（第2章）
        //========================================

        void HookChainEvents()
        {
            TumikiBlock.Hit += OnBlockHitForChain;
            AchievementEvents.Chain += OnChainForStory;
        }

        StoryLine m_preAppliedFadeLine;

        void OnStoryLineStarted(StoryLine line)
        {
            if (line != null && ReferenceEquals(line, m_preAppliedFadeLine))
            {
                m_preAppliedFadeLine = null;
                return;
            }
            // 会話の1行ごとにショットIDの切り替えや話者へのカメラ寄せ、演出効果音の再生を行う
            if (m_movie != null) m_movie.OnDialogueLine(line);
            if (line != null && !string.IsNullOrEmpty(line.se)) PreludeSfx.Play(line.se, this);
        }

        void OnStoryLineTextCompleted(StoryLine line)
        {
            if (m_movie != null) m_movie.OnDialogueLineTextCompleted(line);
        }

        void OnDialogueSkipped()
        {
            if (m_movie != null) m_movie.OnDialogueSkipped();
        }

        void OnDialogueChoiceSelected(StoryChoiceResult result)
        {
            LastChoiceResult = result;
            ChoiceSelected?.Invoke(result);
        }

        // プレイヤーの弾が相手（CPU）に当たった。このあと抜けた積み木が連鎖すれば「相手の積み木を崩した」
        void OnBlockHitForChain(TumikiHitInfo info)
        {
            if (m_finishedHandled || !info.IsHarmful) return;
            if (m_player == null || m_player.Character == null) return;
            if (!ReferenceEquals(info.Block.Owner, m_player.Character)) return;
            if (!(info.Target is DarumaCharacter target) || target == m_player.Character) return;
            m_chainOpponentHitUntil = Time.unscaledTime + 1.2f;
        }

        void OnChainForStory(int length)
        {
            if (m_finishedHandled || m_chapter == null || m_player == null || m_player.Character == null) return;
            if (Time.unscaledTime > m_chainOpponentHitUntil) return;
            m_chainOpponentHitUntil = -1f;

            if (m_dialogue != null)
            {
                string toast = length >= 2 ? $"連鎖！ ×{length}" : "連鎖！";
                m_dialogue.ShowChainToast(toast, 1.0f);
            }

            string key = m_chapter.id + ".chainFirst";
            if (StorySession.HasEvent(key)) return;
            StorySession.MarkEvent(key);
            if (m_chapter.chainFirst != null && m_chapter.chainFirst.Count > 0)
                StartCoroutine(PlayLines(m_chapter.chainFirst));
        }

        // 連鎖が起きないときのヒント（TutorialController から呼ぶ）
        public void NotifyChainHint()
        {
            if (m_chapter == null || m_dialogue == null) return;
            string key = m_chapter.id + ".chainHint";
            if (StorySession.HasEvent(key)) return;
            StorySession.MarkEvent(key);
            if (m_chapter.chainHint != null && m_chapter.chainHint.Count > 0)
                StartCoroutine(PlayLines(m_chapter.chainHint));
            else
                StartCoroutine(PlayLines(new List<StoryLine>
                {
                    new StoryLine { speaker = "midaru", text = "相手の積み木が積み上がっているところを狙おう" }
                }));
        }

        // 連鎖が起きにくいとき、相手の奥に積み木を2個出して「当てる→連鎖」を作りやすくする
        public void SpawnChainAssist()
        {
            if (m_finishedHandled || m_player == null || m_player.Character == null) return;
            MatchPlayer target = FindCpu("hebidaru");
            if (target == null || target.Character == null)
            {
                foreach (var p in m_match.Players)
                {
                    if (p != null && p.IsCpu && p.Character != null) { target = p; break; }
                }
            }
            if (target == null || target.Character == null) return;
            EnsureCpuHasBlock(target);
            EnsurePlayerHasBlock("連鎖の補助");

            Vector3 from = m_player.Character.transform.position;
            Vector3 to = target.Character.transform.position;
            Vector3 dir = to - from;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = m_player.Character.transform.forward;
            dir.Normalize();

            float distance = Vector3.Distance(from, to);
            float near = Mathf.Clamp(distance * 0.35f, 1.1f, 1.8f);
            float far = Mathf.Clamp(distance * 0.65f, 2.0f, 2.8f);
            if (distance < 3.0f) { near = Mathf.Max(0.8f, distance * 0.3f); far = Mathf.Max(1.4f, distance * 0.55f); }

            // 相手の奥（プレイヤーから見て向こう側）に、手前→奥の順で2個置く。
            // 相手に当てて抜けた積み木が、そのまま奥の2個へ連鎖する
            Vector3 pA = to + dir * near;
            Vector3 pB = to + dir * far;
            SpawnAssistBlock(pA);
            SpawnAssistBlock(pB);
            Debug.Log("[Story] 連鎖の補助：相手の奥に積み木を2個出しました", this);
        }

        // 相手に積み木が無いと「抜けた1個」が発生しないので、1個だけ足しておく
        void EnsureCpuHasBlock(MatchPlayer cpu)
        {
            if (cpu == null || cpu.Character == null || cpu.Character.Stack == null) return;
            if (cpu.Character.Stack.Count > 0) return;
            TumikiBlock block = CreateAssistBlock(cpu.Character.transform.position + Vector3.up * 0.5f);
            if (block == null) block = FindLooseBlock(cpu.Character.transform.position);
            if (block != null) cpu.Character.Stack.AddBottom(block);
        }

        void SpawnAssistBlock(Vector3 pos)
        {
            // 床の上に置く（穴の上なら相手の位置に寄せる）
            if (Physics.Raycast(pos + Vector3.up * 3f, Vector3.down, out RaycastHit hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                pos.y = hit.point.y + TumikiBlock.kHeight * 0.5f + 0.02f;
            TumikiBlock block = CreateAssistBlock(pos);
            if (block == null) block = FindLooseBlock(pos);
            if (block == null) return;
            block.transform.position = pos;
            block.SetLoose();
        }

        static TumikiBlock CreateAssistBlock(Vector3 pos)
        {
            var spawner = UnityEngine.Object.FindAnyObjectByType<TumikiSpawner>();
            if (spawner == null || spawner.Prefab == null) return null;
            var block = Instantiate(spawner.Prefab, pos, Quaternion.identity);
            block.SetColor(TumikiColor.Red);
            return block;
        }

        // プレイヤーへ向かっている攻撃判定のある積み木があるか（0.1秒ごとに数える）
        public bool HasIncomingBlockToPlayer()
        {
            if (Time.unscaledTime < m_nextIncomingCheck) return m_incomingBlock;
            m_nextIncomingCheck = Time.unscaledTime + 0.1f;
            m_incomingBlock = ScanIncomingBlock();
            return m_incomingBlock;
        }

        bool ScanIncomingBlock()
        {
            if (m_player == null || m_player.Character == null) return true;   // 判定できないときは補助しない
            Vector3 playerPos = m_player.Character.transform.position;
            var blocks = UnityEngine.Object.FindObjectsByType<TumikiBlock>();
            foreach (var block in blocks)
            {
                if (block == null || block.CurrentState != TumikiBlock.State.Flying) continue;
                if (!block.IsHarmful) continue;
                if (ReferenceEquals(block.Owner, m_player.Character)) continue;

                Vector3 to = playerPos - block.transform.position;
                to.y = 0f;
                float distance = to.magnitude;
                if (distance < 0.5f || distance > 25f) continue;
                if (Vector3.Dot(block.Direction, to / distance) > 0.35f) return true;
            }
            return false;
        }

        // 指定CPUのターゲットを固定する／解除する（第1章の打ち返しチュートリアル用）
        public void SetCpuForcedTarget(string cpuCharacterId, MatchPlayer target)
        {
            var cpuPlayer = FindCpu(cpuCharacterId);
            if (cpuPlayer == null) return;
            var cpu = cpuPlayer.CommandSource as DarumaCpu;
            if (cpu == null) cpu = cpuPlayer.GetComponent<DarumaCpu>();
            if (cpu != null) cpu.ForcedTarget = target;
        }

        // 指定以外の全CPUのターゲットを固定する／解除する（供給役を守る B案：他CPUの攻撃目標をプレイヤー優先にする）
        public void SetOtherCpusForcedTarget(string excludeCharacterId, MatchPlayer target)
        {
            if (m_match == null) return;
            foreach (var p in m_match.Players)
            {
                if (p == null || !p.IsCpu || p.CharacterData == null) continue;
                if (!string.IsNullOrEmpty(excludeCharacterId) && p.CharacterData.id == excludeCharacterId) continue;
                var cpu = p.CommandSource as DarumaCpu;
                if (cpu == null) cpu = p.GetComponent<DarumaCpu>();
                if (cpu != null) cpu.ForcedTarget = target;
            }
        }

        // 打ち返しチュートリアル中、指定CPUが積み木を使い切ったときに拾い直せるよう周囲へ補充する
        public void EnsureReflectThrowerHasBlocks(string cpuCharacterId)
        {
            var cpu = FindCpu(cpuCharacterId);
            if (cpu == null || cpu.Character == null || cpu.Character.Stack == null) return;
            if (cpu.Character.Stack.Count > 0) return;

            Vector3 center = cpu.Character.transform.position;
            int nearby = 0;
            var blocks = UnityEngine.Object.FindObjectsByType<TumikiBlock>();
            foreach (var b in blocks)
            {
                if (b == null || b.CurrentState != TumikiBlock.State.Loose) continue;
                Vector3 d = b.transform.position - center;
                d.y = 0f;
                if (d.sqrMagnitude <= 25f) nearby++;
            }
            if (nearby > 0) return;

            Vector3 forward = cpu.Character.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            SpawnAssistBlock(center + forward * 1.6f);
        }

        // いわだるの積み木（無ければ拾い直し／補充）を、いわだるの前からプレイヤーへ飛ばす。
        // 積み木の生成・発射は既存の仕組み（DarumaStack.AddBottom / RemoveAt / TumikiBlock.Launch）をそのまま使う。
        public bool FireReflectAssist(string cpuCharacterId = "iwadaru", bool allowNeutralFallback = false)
        {
            if (m_player == null || m_player.Character == null) return false;
            var thrower = FindCpu(string.IsNullOrEmpty(cpuCharacterId) ? "iwadaru" : cpuCharacterId);
            if (thrower == null || thrower.Character == null)
            {
                // 保護ありの章では、供給役不在時の他CPU／中立代替発射を行わない
                if (m_chapter != null && m_chapter.rules != null && m_chapter.rules.ProtectsReflectSupplierByTarget)
                    return false;
                bool isOut = thrower == null || thrower.State == MatchPlayer.PlayerState.Out;
                if (isOut || allowNeutralFallback)
                    return FireNeutralAssist();
                return false;
            }

            Vector3 from = thrower.Character.transform.position;
            Vector3 to = m_player.Character.transform.position;
            Vector3 dir = to - from;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = thrower.Character.transform.forward;
            dir.Normalize();

            // いわだるをプレイヤー側へ向けてから飛ばす
            thrower.Character.transform.rotation = Quaternion.LookRotation(dir);

            TumikiBlock block = null;
            if (thrower.Character.Stack != null && thrower.Character.Stack.Count > 0)
            {
                block = thrower.Character.Stack.RemoveAt(0);
            }
            else
            {
                // 積み木を使い切っていたら、落ちている積み木（無ければ補充）を拾い直して飛ばす
                TumikiBlock loose = FindLooseBlock(from);
                if (loose == null) loose = CreateAssistBlock(from + dir * 1.0f);
                if (loose != null && thrower.Character.Stack != null)
                {
                    thrower.Character.Stack.AddBottom(loose);
                    block = thrower.Character.Stack.Count > 0 ? thrower.Character.Stack.RemoveAt(0) : loose;
                }
                else
                {
                    block = loose;
                }
            }
            if (block == null) return false;

            Vector3 pos = from + dir * (DarumaCharacter.kBodyRadius + TumikiBlock.kRadius + 0.2f)
                + Vector3.up * (TumikiBlock.kHeight * 0.5f);
            block.transform.position = pos;
            block.transform.rotation = Quaternion.LookRotation(dir);
            block.Launch(dir, AssistSpeed, thrower.Character);
            Debug.Log("[Story] 打ち返しの補助：いわだるの積み木をプレイヤーへ飛ばしました", this);
            return true;
        }

        // いわだるが落ちている（完全脱落・復活待ちが長引いた）ときの保険。積み木を player の前方から飛ばす
        bool FireNeutralAssist()
        {
            if (m_player == null || m_player.Character == null) return false;
            Vector3 playerPos = m_player.Character.transform.position;
            Vector3 forward = m_player.Character.transform.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 from = playerPos + forward * 8f;
            var block = FindLooseBlock(from);
            if (block == null) block = CreateAssistBlock(from);
            if (block == null) return false;
            Vector3 dir = playerPos - from;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = -forward;
            dir.Normalize();
            block.transform.position = from + Vector3.up * (TumikiBlock.kHeight * 0.5f);
            block.transform.rotation = Quaternion.LookRotation(dir);
            block.Launch(dir, AssistSpeed, null);
            Debug.Log("[Story] 打ち返しの補助（いわだる不在）：積み木をプレイヤーへ飛ばしました", this);
            return true;
        }

        float AssistSpeed
        {
            get
            {
                var settings = StorySettings.Instance;
                return settings != null ? settings.ReflectAssistSpeed : 18f;
            }
        }

        static TumikiBlock FindLooseBlock(Vector3 near)
        {
            var blocks = UnityEngine.Object.FindObjectsByType<TumikiBlock>();
            TumikiBlock best = null;
            float bestDistance = float.MaxValue;
            foreach (var block in blocks)
            {
                if (block == null || block.CurrentState != TumikiBlock.State.Loose) continue;
                float distance = (block.transform.position - near).sqrMagnitude;
                if (distance < bestDistance) { bestDistance = distance; best = block; }
            }
            return best;
        }

        // 出しかけの小窓の台詞を止める（試合終了・敗北のときに、台詞が残らないように）
        void StopEventLines()
        {
            m_smallGen++;
            if (m_dialogue != null) m_dialogue.CloseSmallWindow();
        }

        IEnumerator PlayLines(List<StoryLine> lines)
        {
            if (lines == null || lines.Count == 0) yield break;
            // 新しいイベント（脱落など）が来たら、前の台詞の続きは出さない
            int gen = ++m_smallGen;
            foreach (var line in lines)
            {
                if (line == null) continue;
                if (gen != m_smallGen) yield break;
                yield return m_dialogue.PlaySmall(line.speaker, line.text, m_chapter);
            }
        }

        //========================================
        // やられたとき
        //========================================

        // ストックが残っているときは、赤い閃光と「やられた！」を出して少し止める
        void OnPlayerKO(MatchPlayer victim, MatchPlayer attacker)
        {
            if (m_finishedHandled || victim == null || victim != m_player) return;
            if (m_player.Stocks <= 0) return;   // 最後のストックは敗北の演出で扱う
            if (m_koRunning) return;
            StartCoroutine(KoRoutine());
        }

        IEnumerator KoRoutine()
        {
            m_koRunning = true;
            SetStoryPaused(true);
            yield return m_dialogue.PlayKoFlash("やられた！", $"のこり {Mathf.Max(0, m_player.Stocks)} ストック");
            SetStoryPaused(false);
            m_koRunning = false;
        }

        // プレイヤーが脱落した（4人戦ではCPU同士の試合が続いてしまうので、ここでストーリーの敗北にする）
        void OnPlayerOut(MatchPlayer player)
        {
            if (m_finishedHandled || player == null) return;
            if (player != m_player)
            {
                // CPU の脱落（最終章）。試合は続くので、台詞だけ出す
                OnCpuOut(player);
                return;
            }
            m_finishedHandled = true;
            // その場で試合を止めて、敗北の台詞 → リトライへ
            StopEventLines();
            UnhookPrologueGauge();
            if (m_dialogue != null)
            {
                m_dialogue.HideObjective();
            }
            SetStoryPaused(true);
            // 試合は止めるが、敗北の台詞の音は鳴らす
            AudioListener.pause = false;
            SpecialGaugeHUD.Suppressed = true;
            SpecialInput.StoryLocked = true;
            StartCoroutine(Defeat());
        }

        // CPU が脱落した（最終章・第2章など）。そのキャラの台詞・脱落クライマックスと、残り2人になったときの掛け合い
        void OnCpuOut(MatchPlayer player)
        {
            if (m_chapter == null || m_dialogue == null || player == null || player.CharacterData == null) return;
            string id = player.CharacterData.id;
            var lines = new List<StoryLine>();
            StoryOutLine matchedEntry = null;

            string key = m_chapter.id + ".out." + id;
            if (m_chapter.outLines != null)
            {
                foreach (var entry in m_chapter.outLines)
                {
                    if (entry == null || entry.character != id) continue;
                    if (!entry.triggerAlways && StorySession.HasEvent(key)) break;
                    StorySession.MarkEvent(key);
                    matchedEntry = entry;
                    if (entry.lines != null) lines.AddRange(entry.lines);
                    break;
                }
            }

            // 残りが「操作キャラ＋決勝の相手」の2人になったときだけ、2人きりの掛け合いを出す
            // （だるきんぐが先に落ちたときは残り2人でも出さない）
            string lastKey = m_chapter.id + ".lastTwo";
            bool hasLastTwo = m_chapter.lastTwoLines != null && m_chapter.lastTwoLines.Count > 0;
            if (hasLastTwo && !StorySession.HasEvent(lastKey) && IsLastTwoLeft())
            {
                StorySession.MarkEvent(lastKey);
                lines.AddRange(m_chapter.lastTwoLines);
            }

            bool isLastCpuOut = CountRemainingAliveCpus() == 0;
            bool shouldClimax = matchedEntry != null && matchedEntry.climaxZoom
                && (!matchedEntry.climaxOnlyOnLastOut || isLastCpuOut);

            if (shouldClimax)
            {
                // MatchPlayer.SetOut で player.Character はすでに null 化されるため、AnyEliminated／毎フレーム追跡した実座標を使う
                Vector3 rawPos;
                if (m_lastEliminationPos.TryGetValue(player, out rawPos))
                {
                    // 消滅直前の確定座標を使用
                }
                else if (m_lastKnownPos.TryGetValue(player, out rawPos))
                {
                    // 直前フレームの生存座標を使用
                }
                else if (player.Character != null)
                {
                    rawPos = player.Character.EliminationPosition != Vector3.zero
                        ? player.Character.EliminationPosition
                        : player.Character.transform.position;
                }
                else
                {
                    rawPos = Vector3.zero;
                }
                Vector3 focus = rawPos + Vector3.up * 0.8f;
                // 決着の瞬間は消滅した空の床だけにならないよう、勝者（プレイヤー）側へフォーカスを寄せて決着の姿を収める
                if (matchedEntry.climaxOnlyOnLastOut && m_player != null && m_player.Character != null)
                {
                    Vector3 winnerPos = m_player.Character.transform.position + Vector3.up * 1.0f;
                    Vector3 toElim = focus - winnerPos;
                    toElim.y = 0f;
                    if (toElim.magnitude > 7.0f) toElim = toElim.normalized * 7.0f;
                    focus = winnerPos + toElim * 0.35f;
                }
                StartCoroutine(PlayCpuOutClimax(matchedEntry, focus, lines));
                return;
            }

            if (lines.Count > 0)
            {
                Debug.Log("[Story] 脱落の掛け合い: " + id + "（" + lines.Count + "行）");
                StartCoroutine(PlayLines(lines));
            }
        }

        IEnumerator PlayCpuOutClimax(StoryOutLine entry, Vector3 focus, List<StoryLine> lines)
        {
            m_climaxPlaying = true;
            float slowScale = Mathf.Clamp(entry.climaxSlowScale > 0f ? entry.climaxSlowScale : 0.3f, 0.05f, 1f);
            float slowSeconds = Mathf.Clamp(entry.climaxSlowSeconds > 0f ? entry.climaxSlowSeconds : 1.25f, 0.4f, 3.0f);
            float zoomDist = entry.climaxZoomDistance > 0.5f ? entry.climaxZoomDistance : 7.5f;
            float zoomFov = entry.climaxZoomFov > 5f ? entry.climaxZoomFov : 25f;

            var camObj = Camera.main;
            m_climaxCam = camObj != null ? camObj.GetComponent<MatchCamera>() : null;
            if (m_climaxCam != null)
            {
                var cin = m_climaxCam.GetComponent<EliminationCinematic>();
                if (cin != null && cin.enabled)
                {
                    // 先に EliminationCinematic を止めてから TimeStop を開始する（Stop() による timeScale 巻き戻しを防ぐ）
                    cin.enabled = false;
                    m_disabledCinematicDuringClimax = cin;
                }
                m_climaxCamPos = focus - m_climaxCam.BaseRotation * Vector3.forward * zoomDist;
                m_climaxCamFov = zoomFov;
                m_climaxCamWeight = 0.25f;
                m_climaxCam.SetOverride(m_climaxCamPos, m_climaxCamFov, m_climaxCamWeight);
            }

            if (!m_climaxChangedFixedDt)
            {
                m_climaxBaseFixedDeltaTime = Time.fixedDeltaTime > 0f ? Time.fixedDeltaTime : 0.02f;
                m_climaxChangedFixedDt = true;
            }
            TimeStop.Begin(m_climaxTimeToken, slowScale);
            Time.fixedDeltaTime = m_climaxBaseFixedDeltaTime * slowScale;
            if (lines != null && lines.Count > 0)
                StartCoroutine(PlayLines(lines));

            float inTime = 0.14f;
            float outTime = 0.30f;
            float holdTime = Mathf.Max(0.4f, slowSeconds);
            float elapsed = 0f;
            bool timeRestored = false;
            while (elapsed < holdTime + outTime)
            {
                elapsed += Time.unscaledDeltaTime;
                if (elapsed < inTime)
                    m_climaxCamWeight = Mathf.Lerp(0.25f, 1f, Mathf.SmoothStep(0f, 1f, elapsed / inTime));
                else if (elapsed < holdTime)
                    m_climaxCamWeight = 1f;
                else
                    m_climaxCamWeight = Mathf.SmoothStep(1f, 0f, (elapsed - holdTime) / outTime);

                if (elapsed >= holdTime && !timeRestored)
                {
                    timeRestored = true;
                    if (m_climaxChangedFixedDt)
                    {
                        Time.fixedDeltaTime = m_climaxBaseFixedDeltaTime;
                        m_climaxChangedFixedDt = false;
                    }
                    TimeStop.End(m_climaxTimeToken);
                }

                yield return null;
            }

            if (m_climaxChangedFixedDt)
            {
                Time.fixedDeltaTime = m_climaxBaseFixedDeltaTime;
                m_climaxChangedFixedDt = false;
            }
            TimeStop.End(m_climaxTimeToken);
            m_climaxCamWeight = 0f;
            if (m_climaxCam != null) m_climaxCam.ClearOverride();
            if (m_disabledCinematicDuringClimax != null)
            {
                m_disabledCinematicDuringClimax.enabled = true;
                m_disabledCinematicDuringClimax = null;
            }
            m_climaxPlaying = false;
        }

        void LateUpdate()
        {
            if (m_climaxPlaying && m_climaxCam != null && m_climaxCamWeight > 0.001f)
            {
                m_climaxCam.SetOverride(m_climaxCamPos, m_climaxCamFov, m_climaxCamWeight);
            }
        }

        // まだ脱落していない CPU の人数を返す（OnPlayerOut 時点で対象 CPU はすでに Out 済み）
        int CountRemainingAliveCpus()
        {
            if (m_match == null || m_match.Players == null) return 0;
            int alive = 0;
            foreach (var p in m_match.Players)
            {
                if (p == null || !p.IsCpu) continue;
                if (p.State != MatchPlayer.PlayerState.Out) alive++;
            }
            return alive;
        }

        // 試合終了後の会話・新聞へ移る前に、裏のステージギミック（せり上がり壁のゴトゴト音等）を止めて音漏れを防ぐ
        void SilenceStageGimmicksAfterMatch()
        {
            bool disabledAnyWall = false;
            foreach (var wall in UnityEngine.Object.FindObjectsByType<RisingWallGimmick>())
            {
                if (wall != null && wall.gameObject.activeSelf)
                {
                    // 試合後会話（第4章・最終章などの実ステージ会話）にせり上がった壁が映り込まないよう、
                    // 音停止（OnDisable）とあわせてオブジェクトごと非表示にする
                    wall.gameObject.SetActive(false);
                    disabledAnyWall = true;
                }
            }
            if (disabledAnyWall)
            {
                // RisingWallGimmick.OnDisable で UnregisterMoving した直後に床インデックスを即再構築し、
                // FloorSeamFilter.OnContactModify の範囲外アクセスを防ぐ
                FloorSeamFilter.MarkDirty();
                FloorSeamFilter.UpdateFloors();
            }
            foreach (var cannon in UnityEngine.Object.FindObjectsByType<TumikiCannon>())
            {
                if (cannon != null) cannon.enabled = false;
            }
            foreach (var shooter in UnityEngine.Object.FindObjectsByType<ShooterLaneGimmick>())
            {
                if (shooter != null) shooter.enabled = false;
            }
            foreach (var src in UnityEngine.Object.FindObjectsByType<AudioSource>())
            {
                if (src == null) continue;
                string n = src.gameObject.name;
                if (n == "GimmickLoopSound" || n == "GimmickSound")
                {
                    src.Stop();
                    src.volume = 0f;
                }
            }
        }

        // 残っているのが自分と lastTwoCharacter だけか
        bool IsLastTwoLeft()
        {
            if (m_match == null || m_player == null || m_chapter == null) return false;
            if (m_player.State == MatchPlayer.PlayerState.Out) return false;

            MatchPlayer other = null;
            int alive = 0;
            foreach (var p in m_match.Players)
            {
                if (p == null || p.State == MatchPlayer.PlayerState.Out) continue;
                alive++;
                if (p != m_player) other = p;
            }
            if (alive != 2 || other == null || other.CharacterData == null) return false;

            string id = !string.IsNullOrEmpty(m_chapter.lastTwoCharacter)
                ? m_chapter.lastTwoCharacter
                : (m_chapter.cpu != null && m_chapter.cpu.Count > 0 ? m_chapter.cpu[0].character : null);
            return !string.IsNullOrEmpty(id) && other.CharacterData.id == id;
        }

        //========================================
        // 勝敗
        //========================================

        DarumaMatch.MatchResult m_lastResult;

        void OnFinished(DarumaMatch.MatchResult result)
        {
            if (m_finishedHandled) return;
            m_finishedHandled = true;
            m_lastResult = result;
            // 出しかけの小窓の台詞は止める（ただし脱落クライマックス進行中はクライマックス側で見せる）
            if (!m_climaxPlaying) StopEventLines();
            UnhookPrologueGauge();
            bool won = result != null && result.Winner != null && !result.Winner.IsCpu;

            // 念のため：会話用に止めていたら解く
            if (m_match != null && m_match.IsPaused)
            {
                PauseMenu.SuppressForStory = false;
                SpecialInput.Suspended = false;
                m_match.Resume();
            }
            // ストーリー勝利時は最後の一撃をスローで見せるため一時的にスロー倍率にする（脱落クライマックス中ならそちらを優先）
            if (!m_climaxPlaying) Time.timeScale = won ? 0.22f : 1f;
            // 試合が終わったらゲージとひらがなデバッグ終了表示は出さない
            SpecialGaugeHUD.Suppressed = true;
            SpecialInput.StoryLocked = true;
            LevelHud.Suppress = true;
            var debugView = m_match != null ? m_match.GetComponent<MatchDebugView>() : null;
            if (debugView != null) debugView.SetResultVisible(false);
            if (m_dialogue != null)
            {
                m_dialogue.HideObjective();
                m_dialogue.HideGaugeHint();
            }
            StartCoroutine(won ? Victory() : Defeat());
        }

        IEnumerator Victory()
        {
            if (m_climaxPlaying)
            {
                while (m_climaxPlaying) yield return null;
                Time.timeScale = 1f;
            }
            else
            {
                // 1. 最後の一撃をスローで見せる（約0.8秒）
                float slowDur = 0.8f;
                float elapsed = 0f;
                while (elapsed < slowDur)
                {
                    elapsed += Time.unscaledDeltaTime;
                    Time.timeScale = Mathf.Lerp(0.24f, 0.12f, Mathf.Clamp01(elapsed / slowDur));
                    yield return null;
                }
                Time.timeScale = 1f;
            }
            StopEventLines();

            // 2. 勝者名を大きく出す短い演出（約1.4秒）
            var winner = m_lastResult != null ? m_lastResult.Winner : m_player;
            string winnerName = winner != null && winner.CharacterData != null && !string.IsNullOrEmpty(winner.CharacterData.displayName)
                ? winner.CharacterData.displayName
                : StoryData.SpeakerName(m_chapter, m_chapter != null ? m_chapter.playerCharacter : "akadaru");
            Color winnerColor = winner != null ? winner.Color : ToyKit.Palette[0];
            if (m_dialogue != null)
            {
                // バナー表示のまま裏側を黒暗転で覆ってからバナーを消し、通常ステージのチラつきをゼロにする
                yield return m_dialogue.PlayVictoryBanner(winnerName, winnerColor, 1.35f, keepVisibleAtEnd: true);
                if (m_movie != null) yield return m_movie.FadeScreenToBlack(0.32f);
                yield return m_dialogue.FadeOutVictoryBanner(0.20f);
            }
            else
            {
                yield return new WaitForSecondsRealtime(1.35f);
                if (m_movie != null) yield return m_movie.FadeScreenToBlack(0.32f);
            }

            // 会話（後）：部室（第1章以降はステージ）のムービーを背景に（実績進捗は会話後にまとめて出す）
            // 試合終了後に裏で動き続けるステージギミック（せり上がり壁の予兆音など）を確実に止めて会話への音漏れを防ぐ
            SilenceStageGimmicksAfterMatch();
            // LevelHud.Suppress は true のまま維持し、頭上 Lv 表示の映り込みを防ぐ（OnDestroy で必ず解除）
            m_dialogue.SetDimAlpha(0.3f);
            m_movie.SetBlack();
            if (m_finalMode) m_movie.ShowFinalConversation(true, true);
            else if (m_ch4FinalMode) m_movie.ShowCh4FinalConversation(true);
            else if (m_stageMode) m_movie.ShowStageConversation(true);
            else if (m_venueMode) m_movie.ShowVenueConversation(true, sunset: true);
            else if (m_nightRoomMode) m_movie.ShowVenueConversation(true, sunset: true, hideHebidaru: true);
            else m_movie.ShowConversation(true);
            m_movie.ApplyAfterConversationMood(m_chapter.afterMood);
            bool isPrologueAfter = m_chapter.id == StoryLauncher.PrologueId;
            yield return m_movie.FadeIn(isPrologueAfter ? 0.32f : 0.6f);
            m_finalEndingBranch = null;
            m_darukingUnlockBannerShown = false;
            yield return m_dialogue.PlayBig(m_chapter, m_chapter.after, OnAfterLine, OnAfterChoice, OnBeforeAfterLine);
            PreludeSfx.StopAll();
            if (isPrologueAfter && !m_dialogue.WasSkipped)
            {
                yield return m_movie.PlayEveningEndingHold(1.8f);
            }
            m_movie.EndConversation(true);

            bool isFinalChapter = m_chapter.id == StoryLauncher.FinalId;
            if (isFinalChapter)
            {
                bool isTrueEnd = m_finalEndingBranch == "true_end";
                if (isTrueEnd)
                {
                    // トゥルーエンド：初回のみだるきんぐ解放＆通知（会話中にBスキップされた場合も漏らさない）
                    if (!m_darukingUnlockBannerShown && StoryProgress.UnlockDaruKing())
                    {
                        m_darukingUnlockBannerShown = true;
                        yield return m_dialogue.PlayUnlockBanner("だるきんぐが使えるようになった！", 3.0f);
                    }

                    // だるま新聞（白フラッシュを避け、暗転してから表示）
                    yield return m_movie.FadeToBlack(0.28f);
                    m_movie.HideViewKeepBlack();
                    yield return m_dialogue.PlayNewspaper(m_chapter.newspaper);

                    // クリア保存 → トゥルーエンド限定で実績 story_chapter3 解除
                    string newlyUnlockedFinal = StoryProgress.MarkCleared(m_chapter.id);
                    if (!string.IsNullOrEmpty(newlyUnlockedFinal))
                        StorySession.PendingUnlockChapterId = newlyUnlockedFinal;
                    AchievementManager.ReportStoryCleared(m_chapter.id);
                    yield return PlayPendingAchievementsAfterDialogue();
                }
                else
                {
                    // バッドエンド：だるま新聞・キャラ解放・story_chapter3 解除は行わず、章クリアのみ保存する
                    string newlyUnlockedBad = StoryProgress.MarkCleared(m_chapter.id);
                    if (!string.IsNullOrEmpty(newlyUnlockedBad))
                        StorySession.PendingUnlockChapterId = newlyUnlockedBad;
                    yield return PlayPendingAchievementsAfterDialogue();
                }
            }
            else
            {
                // 横断幕が掲げられたのを少し見せる
                if (!string.IsNullOrEmpty(m_chapter.bannerText)) yield return new WaitForSecondsRealtime(1.4f);

                // だるま新聞（白フラッシュを避け、暗転してから表示）
                yield return m_movie.FadeToBlack(0.28f);
                m_movie.HideViewKeepBlack();
                yield return m_dialogue.PlayNewspaper(m_chapter.newspaper);

                // 新聞まで見終わったら、章クリアの実績とセーブを記録する
                AchievementManager.ReportStoryCleared(m_chapter.id);
                string newlyUnlocked = StoryProgress.MarkCleared(m_chapter.id);
                if (!string.IsNullOrEmpty(newlyUnlocked))
                    StorySession.PendingUnlockChapterId = newlyUnlocked;
                yield return PlayPendingAchievementsAfterDialogue();
            }

            // メニューへ切り替わるまで映像画面（黒）を残す（HUD付きの対戦画面を一瞬見せない）
            m_dialogue.HideHint();
            m_movie.HideHint();
            if (m_finalMode || m_ch4FinalMode) m_movie.ShowBlackCover();
            else m_movie.SetBlack();

            StorySession.End();
            StorySession.ReturnToChapterSelect = true;
            DarumaMatch.AutoReturnToSelect = true;
            m_leavingForRetry = true;
            StoryLauncher.BeginStorySceneFade();
            StoryLauncher.RestoreDefaultFadeAfterLoad();
            Fader.Load(MenuSceneName);
        }

        // 会話・新聞のあとに実績ダイアログを出す（別の実績解除通知が再生中なら完了を待って重なりを防ぐ）
        IEnumerator PlayPendingAchievementsAfterDialogue()
        {
            while (AchievementNotification.IsShowing) yield return null;
            if (AchievementManager.PendingCount <= 0) yield break;
            var clearCanvas = ToyKit.CreateOverlayCanvas("StoryClearAchievements", 45);
            var clearPresenter = AchievementResultPresenter.Create(clearCanvas, PresentationSettings.DefaultFont);
            yield return clearPresenter.Play();
            if (clearCanvas != null) Destroy(clearCanvas.gameObject);
        }

        // 最終章の2択決定時：エンディング到達を即座に保存する
        void OnAfterChoice(StoryChoiceResult result)
        {
            if (m_chapter == null || m_chapter.id != StoryLauncher.FinalId) return;
            if (result.ChoiceId != "final_ending_choice") return;
            m_finalEndingBranch = result.BranchId;
            bool isTrue = result.BranchId == "true_end";
            StoryProgress.MarkEndingReached(isTrue);
        }

        // 会話行の直前に挟む短い暗転フェード（fadeTransition == true 時）
        IEnumerator OnBeforeDialogueLine(StoryLine line)
        {
            if (line == null || !line.fadeTransition || m_movie == null) yield break;
            if (m_dialogue != null) m_dialogue.SetBigVisible(false);
            yield return m_movie.FadeToBlack(0.15f);
            m_preAppliedFadeLine = line;
            m_movie.OnDialogueLine(line);
            if (!string.IsNullOrEmpty(line.se)) PreludeSfx.Play(line.se, this);
            // FadeOutBlack はムービー画面自体を閉じて下の試合ステージを見せる処理なので、
            // 会話中の場面転換ではムービーを維持したまま黒幕だけを明ける FadeIn を使う
            yield return m_movie.FadeIn(0.15f);
        }

        // 勝利後会話で、行表示前に挟む暗転フェードおよび最終章の場面転換演出
        IEnumerator OnBeforeAfterLine(StoryLine line)
        {
            if (line != null && line.fadeTransition)
                yield return OnBeforeDialogueLine(line);

            if (!m_finalMode || line == null || string.IsNullOrEmpty(line.cue)) yield break;

            if (line.cue == "switch_to_room_true")
            {
                m_dialogue.SetBigVisible(false);
                yield return m_movie.TransitionToTrueRoom("数日後 ― 七転高校 部室");
                m_dialogue.SetBigVisible(true);
            }
            else if (line.cue == "bad_ending_card")
            {
                m_dialogue.SetBigVisible(false);
                m_movie.OnDialogueLine(new StoryLine { cue = "bad_blackout_only" });
                // エンドロールの代替：黒背景白文字の表示（3.0秒）→ 暗転と槌を引きずる音（2.2秒）
                yield return m_dialogue.PlayDarkMessageCard("アメイジングだるま落としは、終わった", 3.0f, PreludeSfx.HammerDrag, 2.2f);
                m_dialogue.SetBigVisible(true);
            }
        }

        // 会話（後）の行表示時：横断幕や、最終章トゥルーエンドの初回だるきんぐ解放バナーを出す
        void OnAfterLine(int index, StoryLine line)
        {
            if (m_chapter == null) return;
            if (m_finalMode && line != null && line.cue == "unlock_daruking")
            {
                if (!m_darukingUnlockBannerShown && StoryProgress.UnlockDaruKing())
                {
                    m_darukingUnlockBannerShown = true;
                    m_dialogue.ShowUnlockBanner("だるきんぐが使えるようになった！", 3.2f);
                }
                return;
            }
            if (string.IsNullOrEmpty(m_chapter.bannerText)) return;
            if (m_chapter.after == null || m_chapter.after.Count == 0) return;
            if (index != m_chapter.after.Count - 1) return;
            m_movie.ShowBanner(m_chapter.bannerText, m_chapter.bannerSeconds);
        }

        IEnumerator Defeat()
        {
            SilenceStageGimmicksAfterMatch();
            // 最後のストックを落としたときも、ひと目で分かるように赤い閃光を出す
            yield return m_dialogue.PlayKoFlash("やられた…", "");

            // 1行だけ台詞を出して、同じシーンを読み直す
            yield return m_dialogue.PlayBig(m_chapter, m_chapter.defeat);
            StorySession.CountRetry();

            DarumaMatch.AutoReturnToSelect = false;
            m_leavingForRetry = true;
            // 次のシーンの Awake 前に、名前表示（1P/CPU ではなく だるま名）を戻しておく
            MatchSetup.StoryNames = true;
            Nakagawa.StageSwitcher.RequestStage(m_chapter.stageId);
            StoryLauncher.BeginStorySceneFade();
            Fader.Load(SceneManager.GetActiveScene().name);
        }
    }
}
