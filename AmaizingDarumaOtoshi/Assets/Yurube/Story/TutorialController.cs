using System.Collections;
using System.Collections.Generic;
using Nakahira;
using UnityEngine;
using Yurube.Achievements;

namespace Yurube.Story
{
    // 対戦中のチュートリアル。章データ（tutorial）のステップを上から順に進める。
    //  ・各ステップの頭で試合を止め、大きいウィンドウ説明を読む（Aで次へ／Bでスキップ）
    //  ・説明のあと動かして、指定の操作をするまで次の説明には進まない
    //    操作のあいだは、画面の上に「いま何をすればいいか」を出しておく
    //  ・チュートリアルのあいだ CPU は止めて、攻撃してこないようにする（当たり判定も消す）
    //  ・最後の一言のあと CPU を動かして試合開始
    // 到達したステップは StorySession に覚えておき、リトライ時は続きから
    // 条件（condition）：MoveAndJump / Stack / Attack / DialogueDone
    public class TutorialController : MonoBehaviour
    {
        [Header("打ち返しチュートリアル調整値（StorySettings が無い場合の既定）")]
        [Tooltip("いわだるがプレイヤーへ積み木を飛ばす間隔（秒）")]
        [SerializeField, Min(1f)] float m_reflectThrowInterval = 5f;
        [Tooltip("ボタン表示つきヒントを強めに出すまでの経過秒数（秒）")]
        [SerializeField, Min(3f)] float m_reflectHintSeconds = 15f;
        [Tooltip("連続で積み木を飛ばして機会を増やし始めるまでの経過秒数（秒）")]
        [SerializeField, Min(5f)] float m_reflectRapidSeconds = 30f;
        [Tooltip("連続発射モード中の発射間隔（秒）")]
        [SerializeField, Min(0.8f)] float m_reflectRapidInterval = 2f;

        StoryChapter m_chapter;
        DialogueRunner m_dialogue;
        StoryMatchDirector m_director;
        DarumaMatch m_match;
        MatchPlayer m_player;

        DarumaCharacter m_hooked;
        bool m_moved, m_jumped, m_attacked, m_specialConsumed;
        int m_startStack;
        bool m_reflected;
        float m_reflectIdle;
        // 連鎖チュートリアル：相手に当てたあと、連鎖が起きるまでを受け付ける時間
        bool m_chained;
        float m_chainOpponentHitUntil = -1f;
        float m_lastActivityTime;
        bool m_freezeCpus = true;
        string m_forcedTargetCpuId;
        bool m_protectOtherCpusDuringReflect;
        readonly Dictionary<MatchPlayer, bool> m_cpuIdle = new Dictionary<MatchPlayer, bool>();
        readonly Dictionary<MatchPlayer, DarumaCharacter> m_cpuBodies = new Dictionary<MatchPlayer, DarumaCharacter>();

        public void Setup(StoryChapter chapter, DialogueRunner dialogue, StoryMatchDirector director, DarumaMatch match)
        {
            m_chapter = chapter;
            m_dialogue = dialogue;
            m_director = director;
            m_match = match;
            m_player = director != null ? director.Player : null;
        }

        void OnEnable()
        {
            DarumaHammer.Hit += OnHammerHit;
            TumikiBlock.Hit += OnBlockHit;
            AchievementEvents.Chain += OnChain;
            SpecialGauge.Consumed += OnSpecialConsumed;
        }

        void OnDisable()
        {
            DarumaHammer.Hit -= OnHammerHit;
            TumikiBlock.Hit -= OnBlockHit;
            AchievementEvents.Chain -= OnChain;
            SpecialGauge.Consumed -= OnSpecialConsumed;
        }

        void OnSpecialConsumed(SpecialGauge gauge)
        {
            if (m_player == null || m_player.Character == null || gauge == null) return;
            if (gauge.Character == m_player.Character) m_specialConsumed = true;
        }

        void OnDestroy()
        {
            ClearForcedTarget();
            Unhook();
        }

        void ClearForcedTarget()
        {
            if (!string.IsNullOrEmpty(m_forcedTargetCpuId) && m_director != null)
            {
                m_director.SetCpuForcedTarget(m_forcedTargetCpuId, null);
                if (m_protectOtherCpusDuringReflect)
                    m_director.SetOtherCpusForcedTarget(m_forcedTargetCpuId, null);
            }
            m_forcedTargetCpuId = null;
            m_protectOtherCpusDuringReflect = false;
        }

        // プレイヤーが飛んできた積み木を打ち返した
        void OnHammerHit(HammerHitInfo info)
        {
            if (info.ReturnCount <= 0) return;
            if (m_player == null || m_player.Character == null) return;
            if (!ReferenceEquals(info.Owner, m_player.Character)) return;
            if (!m_reflected) Debug.Log("[Story] 打ち返し成功（チュートリアル）");
            m_reflected = true;
        }

        // プレイヤーの弾が相手（CPU）に当たった
        void OnBlockHit(TumikiHitInfo info)
        {
            if (!info.IsHarmful) return;
            if (m_player == null || m_player.Character == null) return;
            if (!ReferenceEquals(info.Block.Owner, m_player.Character)) return;
            if (!(info.Target is DarumaCharacter target) || target == m_player.Character) return;
            m_chainOpponentHitUntil = Time.unscaledTime + 1.2f;
        }

        // 相手に当てたあと、抜けた積み木が別の積み木に当たって連鎖した
        void OnChain(int length)
        {
            if (Time.unscaledTime <= m_chainOpponentHitUntil) m_chained = true;
        }

        static List<string> SplitSentencesForTag(string text)
        {
            var result = new List<string>();
            if (string.IsNullOrWhiteSpace(text)) return result;
            string s = text.Trim();
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '。' && i + 1 < s.Length)
                {
                    string part = s.Substring(start, i - start + 1).Trim();
                    if (!string.IsNullOrEmpty(part)) result.Add(part);
                    start = i + 1;
                }
            }
            if (start < s.Length)
            {
                string tail = s.Substring(start).Trim();
                if (!string.IsNullOrEmpty(tail)) result.Add(tail);
            }
            if (result.Count == 0) result.Add(s);
            return result;
        }

        void Hook()
        {
            var character = m_player != null ? m_player.Character : null;
            if (character == m_hooked) return;
            Unhook();
            m_hooked = character;
            if (m_hooked != null) m_hooked.CommandReceived += OnCommand;
        }

        void Unhook()
        {
            if (m_hooked != null) m_hooked.CommandReceived -= OnCommand;
            m_hooked = null;
        }

        void OnCommand(Nakahira.DarumaCommand command)
        {
            if (command.Move.sqrMagnitude > 0.04f || command.Jump || command.Sweep || command.Shot || command.Dash)
            {
                m_lastActivityTime = Time.unscaledTime;
            }
            if (command.Jump) m_jumped = true;
            if (command.Sweep || command.Shot) m_attacked = true;
        }

        public IEnumerator Run()
        {
            if (m_chapter == null || m_player == null || m_director == null) yield break;

            var steps = m_chapter.tutorial;
            int stepCount = steps != null ? steps.Count : 0;
            // 章設定（freezeCpusDuringTutorial）が false の章（第1章）は、開始直後から全CPUを通常AIで動かす
            m_freezeCpus = m_chapter.rules == null || m_chapter.rules.freezeCpusDuringTutorial;
            // 最終章のようにチュートリアルの無い章も、開始直後から CPU を動かしておく
            bool cpusIdle = stepCount > 0 && m_freezeCpus;
            if (cpusIdle)
            {
                SetCpusIdle(true);   // チュートリアルのあいだ CPU は見学（動かない・当たらない）
                LevelHud.Suppress = true; // チュートリアル中は Lv / LEVEL UP! 表示を抑える
            }

            try
            {
                // 開始のカウントダウンが終わるまで待つ（会話のあと）
                while (m_match != null && m_match.IsCountingDown) yield return null;
                yield return new WaitForSecondsRealtime(0.4f);

                // 開始前の基本ルール説明（1回だけ、短く3行・1メッセージ1ルール）
                if (!StorySession.MatchStartPlayed && m_chapter.introRules != null && m_chapter.introRules.Count > 0)
                {
                    string rulesKey = m_chapter.id + ".introRules";
                    if (!StorySession.HasEvent(rulesKey))
                    {
                        StorySession.MarkEvent(rulesKey);
                        m_director.SetStoryPaused(true);
                        yield return m_dialogue.PlayBig(m_chapter, m_chapter.introRules);
                        m_director.SetStoryPaused(false);
                        yield return new WaitForSecondsRealtime(0.2f);
                    }
                }

                // 章データに「開始！」の文言がある章は、GO! の直後に出す
                // （序章など文言のない章は、これまでどおりチュートリアルの後に「練習試合、開始！」を出す）
                bool noticeShownAtStart = false;
                if (!StorySession.MatchStartPlayed && !string.IsNullOrEmpty(m_chapter.matchStartNotice))
                {
                    yield return m_dialogue.PlaySmall("", m_chapter.matchStartNotice, m_chapter);
                    noticeShownAtStart = true;
                }

                // 対戦開始直後の掛け合い（最終章）。初回だけ
                yield return PlayStartLines();

                for (int i = StorySession.TutorialStep; i < stepCount; i++)
                {
                    var step = steps[i];
                    if (step == null) { StorySession.TutorialStep = i + 1; continue; }
                    string condition = string.IsNullOrEmpty(step.condition) ? "DialogueDone" : step.condition;

                    if (condition == "DialogueDone")
                    {
                        if (step.useSmallTag)
                        {
                            var sentences = SplitSentencesForTag(step.text);
                            for (int sIdx = 0; sIdx < sentences.Count; sIdx++)
                            {
                                yield return m_dialogue.PlaySmall(step.speaker, sentences[sIdx], m_chapter);
                            }
                            StorySession.TutorialStep = i + 1;
                            yield return new WaitForSecondsRealtime(0.15f);
                            continue;
                        }
                        m_director.SetStoryPaused(true);
                        var line = new StoryLine { speaker = step.speaker, text = step.text };
                        yield return m_dialogue.PlayBig(m_chapter, new List<StoryLine> { line });
                        m_director.SetStoryPaused(false);
                        StorySession.TutorialStep = i + 1;
                        yield return new WaitForSecondsRealtime(0.25f);
                        continue;
                    }

                    // CPU凍結を使う章だけ、このステップで動かすCPUを切り替える
                    if (m_freezeCpus) SetCpusForStep(step);
                    if (condition == "Reflect")
                        Debug.Log("[Story] 打ち返しチュートリアル開始（いわだるの積み木を待つ）");

                    // 補助：積む・攻撃のステップで詰まらないように積み木を確保する
                    if (condition == "Stack") m_director.SpawnTutorialBlocksNearPlayer(2);
                    else if (condition == "Attack") m_director.EnsurePlayerHasBlock("攻撃チュートリアルの補助");

                    // 上部指示文（キャラ名タグなし）＋ 掛け合い（下部の半透明帯、別文言のみ）で二重表示を防ぐ
                    if (condition == "Special")
                    {
                        yield return RunSpecialStep(step);
                    }
                    else
                    {
                        string objText = string.IsNullOrEmpty(step.subText)
                            ? step.text
                            : (step.text + "\n" + step.subText);
                        m_dialogue.ShowObjective(m_chapter, "", objText);
                        if (!string.IsNullOrEmpty(step.banner))
                        {
                            m_dialogue.StartCoroutine(m_dialogue.PlaySmall(step.speaker, step.banner, m_chapter, 3.2f));
                        }
                        yield return WaitCondition(step, condition, Mathf.Max(1, step.count));
                    }

                    // 操作をやり終えてから「済み」にする（途中で負けたら、このステップからやり直す）
                    StorySession.TutorialStep = i + 1;
                    m_dialogue.HideObjective();
                    m_dialogue.HideGaugeHint();
                    m_dialogue.CloseSmallWindow();
                    if (m_freezeCpus) SetCpusIdle(true);
                    yield return new WaitForSecondsRealtime(0.2f);
                }

                // 締めの一言 → CPU を動かして試合開始（リトライでは繰り返さない）
                if (!StorySession.MatchStartPlayed)
                {
                    StorySession.MatchStartPlayed = true;
                    var startLines = m_chapter.matchStart;
                    if (startLines != null && startLines.Count > 0)
                    {
                        m_director.SetStoryPaused(true);
                        yield return m_dialogue.PlayBig(m_chapter, startLines);
                    }
                    if (cpusIdle) SetCpusIdle(false);
                    LevelHud.Suppress = false;
                    m_director.SetStoryPaused(false);

                    if (!noticeShownAtStart)
                    {
                        string notice = string.IsNullOrEmpty(m_chapter.matchStartNotice)
                            ? "練習試合、開始！"
                            : m_chapter.matchStartNotice;
                        m_dialogue.StartCoroutine(m_dialogue.PlaySmall("", notice, m_chapter));
                    }
                }
                else
                {
                    // リトライ：前回すでに試合前の一言は見ている
                    if (cpusIdle) SetCpusIdle(false);
                    LevelHud.Suppress = false;
                    m_director.SetStoryPaused(false);
                }
            }
            finally
            {
                ClearForcedTarget();
                LevelHud.Suppress = false;
                if (m_dialogue != null) m_dialogue.HideGaugeHint();
            }
        }

        // 第4ステップ：必殺技ゲージの説明 → 満タンになる流れ → 発動達成
        IEnumerator RunSpecialStep(TutorialStep step)
        {
            SpecialGaugeHUD.Visible = true;
            SpecialInput.StoryLocked = false;
            m_specialConsumed = false;

            // ゲージ付近に主な入手手段を1回表示
            m_dialogue.ShowGaugeHint(m_player,
                "飛来積み木に乗る・打ち返す・ハンマーで殴る・積み木を拾う と溜まります");
            m_dialogue.ShowObjective(m_chapter, "", "ゲージを溜めて、満タン（READY!）にしよう");
            if (!string.IsNullOrEmpty(step.banner))
            {
                m_dialogue.StartCoroutine(m_dialogue.PlaySmall(step.speaker, step.banner, m_chapter, 3.0f));
            }

            m_director.SpawnTutorialBlocksNearPlayer(2);
            float prevScale = SpecialGauge.StoryGainScale;
            SpecialGauge.StoryGainScale = 3.5f;

            bool readyShown = false;
            float stepStart = Time.unscaledTime;
            float idleSince = Time.unscaledTime;
            m_lastActivityTime = Time.unscaledTime;

            try
            {
                while (!m_specialConsumed)
                {
                    if (m_freezeCpus) ApplyCpuStates();
                    Hook();
                    var character = m_player != null ? m_player.Character : null;
                    var gauge = character != null ? character.GetComponent<SpecialGauge>() : null;
                    if (gauge != null)
                    {
                        if (!gauge.IsFull)
                        {
                            // 自然に満タンまで上がっていく流れを見せる（移動・拾得で加速、遅くても滑らかに溜める）
                            float sinceStart = Time.unscaledTime - stepStart;
                            float autoRate = sinceStart > 2.0f ? 22f : 10f;
                            gauge.Add(autoRate * Time.unscaledDeltaTime, SpecialGauge.GainReason.Other);
                        }

                        if (gauge.IsFull && !readyShown)
                        {
                            readyShown = true;
                            m_dialogue.HideGaugeHint();
                            string promptText = !string.IsNullOrEmpty(step.text)
                                ? step.text
                                : "ゲージが満タンになったら{btn:Special}で必殺技";
                            m_dialogue.ShowObjective(m_chapter, "", promptText);
                            idleSince = Time.unscaledTime;
                            m_lastActivityTime = Time.unscaledTime;
                        }
                    }

                    // 満タン後・無操作が長く続く場合のみヒントを再表示（タイムアウトで勝手に進めない）
                    if (readyShown)
                    {
                        float idle = Time.unscaledTime - Mathf.Max(idleSince, m_lastActivityTime);
                        if (idle >= 14f)
                        {
                            m_dialogue.SetObjectiveEmphasis(true);
                            string hint = !string.IsNullOrEmpty(step.hint) ? step.hint : "ゲージが満タンです！{btn:Special}で必殺技を出してみましょう。";
                            string spk = string.IsNullOrEmpty(step.speaker) ? "midaru" : step.speaker;
                            m_dialogue.StartCoroutine(m_dialogue.PlaySmall(spk, hint, m_chapter, 3.0f));
                            idleSince = Time.unscaledTime;
                        }
                    }

                    yield return null;
                }

                // 紅蓮乱舞カットインが終わるまで待ってから次へ進む
                StorySession.AwakeningDone = true;
                m_dialogue.HideObjective();
                m_dialogue.HideGaugeHint();
                while (SpecialCutIn.IsPlaying) yield return null;
                yield return new WaitForSecondsRealtime(0.25f);
            }
            finally
            {
                SpecialGauge.StoryGainScale = prevScale < 0f ? -1f : 1.0f;
                m_dialogue.HideGaugeHint();
            }
        }

        // 対戦開始（GO!）の直後に、小窓で出す掛け合い（最終章。初回だけ）
        IEnumerator PlayStartLines()
        {
            if (m_chapter.startLines == null || m_chapter.startLines.Count == 0) yield break;
            string key = m_chapter.id + ".startLines";
            if (StorySession.HasEvent(key)) yield break;
            StorySession.MarkEvent(key);
            foreach (var line in m_chapter.startLines)
            {
                if (line == null) continue;
                yield return m_dialogue.PlaySmall(line.speaker, line.text, m_chapter);
            }
        }

        // ========================================
        // CPU を見学にする／戻す
        // ========================================

        void SetCpusForStep(TutorialStep step)
        {
            string who = step != null ? step.cpu : null;
            if (string.IsNullOrEmpty(who))
            {
                SetCpusIdle(true);
                return;
            }
            if (m_match == null) return;
            foreach (var p in m_match.Players)
            {
                if (p == null || !p.IsCpu) continue;
                bool active = who == "all" || (p.CharacterData != null && p.CharacterData.id == who);
                SetCpuIdle(p, !active);
            }
        }

        void SetCpusIdle(bool idle)
        {
            if (m_match == null) return;
            foreach (var p in m_match.Players)
            {
                if (p == null || !p.IsCpu) continue;
                SetCpuIdle(p, idle);
            }
        }

        void SetCpuIdle(MatchPlayer p, bool idle)
        {
            bool changed = !m_cpuIdle.TryGetValue(p, out bool was) || was != idle;
            m_cpuIdle[p] = idle;
            if (changed) m_cpuBodies.Remove(p);
            ApplyCpuState(p);
        }

        // 体が作り直された（復活した）ときも、いまの見学／稼働の状態を掛け直す
        void ApplyCpuState(MatchPlayer p)
        {
            if (p == null || !p.IsCpu) return;
            bool idle = m_cpuIdle.TryGetValue(p, out bool value) && value;
            if (p.Character != null && m_cpuBodies.TryGetValue(p, out var body) && body == p.Character) return;

            // 操作の供給元（DarumaCpu など）を止める
            if (p.CommandSource is MonoBehaviour behaviour) behaviour.enabled = !idle;
            if (p.Character == null) return;

            m_cpuBodies[p] = p.Character;
            if (idle)
            {
                p.Character.SetCommandSource(null);
                p.Character.SetSuspended(true);   // 当たり判定も消えるので、攻撃が当たらない
            }
            else
            {
                p.Character.SetSuspended(false);
                p.Character.SetCommandSource(p.CommandSource);
            }
        }

        void ApplyCpuStates()
        {
            if (m_match == null) return;
            foreach (var p in m_match.Players) ApplyCpuState(p);
        }

        IEnumerator WaitCondition(TutorialStep step, string condition, int count)
        {
            m_moved = false;
            m_jumped = false;
            m_attacked = false;
            m_reflected = false;
            m_reflectIdle = 0f;
            m_chained = false;
            m_chainOpponentHitUntil = -1f;
            m_startStack = m_player != null ? m_player.StackCount : 0;
            var settings = StorySettings.Instance;
            float throwInterval = settings != null ? settings.ReflectThrowInterval : Mathf.Max(1f, m_reflectThrowInterval);
            float reflectHintSeconds = settings != null ? settings.ReflectHintSeconds : Mathf.Max(3f, m_reflectHintSeconds);
            float reflectRapidSeconds = settings != null ? settings.ReflectRapidSeconds : Mathf.Max(5f, m_reflectRapidSeconds);
            float reflectRapidInterval = settings != null ? settings.ReflectRapidInterval : Mathf.Max(0.8f, m_reflectRapidInterval);
            float chainHintSeconds = settings != null ? settings.ChainHintSeconds : 30f;
            float chainAssistSeconds = settings != null ? settings.ChainAssistSeconds : 45f;
            float chainStart = Time.unscaledTime;
            bool chainHintShown = false;
            bool chainAssistDone = false;
            float reflectElapsed = 0f;
            float reflectNextCheckBlocks = 0f;
            float reflectUnavailableTime = 0f;
            bool reflectHintShown = false;
            bool reflectRapidShown = false;
            // 最初の機会は開始から概ね10秒以内（目安3秒前後）に作る
            float firstThrowDelay = Mathf.Min(throwInterval, 3.0f);
            bool reflectFirstShotDone = false;
            string reflectThrowerId = step != null && !string.IsNullOrEmpty(step.cpu) && step.cpu != "all" ? step.cpu : "iwadaru";
            bool protectSupplier = m_chapter != null && m_chapter.rules != null && m_chapter.rules.ProtectsReflectSupplierByTarget;
            if (condition == "Reflect" && m_director != null)
            {
                m_forcedTargetCpuId = reflectThrowerId;
                m_protectOtherCpusDuringReflect = protectSupplier;
                m_director.SetCpuForcedTarget(reflectThrowerId, m_player);
                if (protectSupplier)
                    m_director.SetOtherCpusForcedTarget(reflectThrowerId, m_player);
            }
            float idleAnchor = Time.unscaledTime;
            m_lastActivityTime = Time.unscaledTime;
            int prevStack = m_player != null ? m_player.StackCount : 0;

            try
            {
            while (true)
            {
                if (m_freezeCpus) ApplyCpuStates();
                Hook();
                var character = m_player != null ? m_player.Character : null;
                if (character == null) { yield return null; continue; }

                int curStack = m_player != null ? m_player.StackCount : 0;
                if (curStack != prevStack)
                {
                    prevStack = curStack;
                    m_lastActivityTime = Time.unscaledTime;
                }

                // 無操作が長く続く場合のみヒントを再表示（タイムアウトで勝手に進めない）
                if (condition != "Reflect" && condition != "Chain")
                {
                    float idle = Time.unscaledTime - Mathf.Max(idleAnchor, m_lastActivityTime);
                    if (idle >= 16f)
                    {
                        m_dialogue.SetObjectiveEmphasis(true);
                        string hintText = step != null && !string.IsNullOrEmpty(step.hint)
                            ? step.hint
                            : (step != null ? step.text : "");
                        string spk = step != null && !string.IsNullOrEmpty(step.speaker) ? step.speaker : "midaru";
                        if (!string.IsNullOrEmpty(hintText))
                            m_dialogue.StartCoroutine(m_dialogue.PlaySmall(spk, hintText, m_chapter, 3.0f));
                        if (condition == "Stack") m_director.SpawnTutorialBlocksNearPlayer(1);
                        idleAnchor = Time.unscaledTime;
                    }
                }

                switch (condition)
                {
                    case "MoveAndJump":
                        if (character.HorizontalVelocity.magnitude > 2f) m_moved = true;
                        if (m_moved && m_jumped) yield break;
                        break;

                    case "Stack":
                        if (m_player.StackCount >= m_startStack + count) yield break;
                        break;

                    case "Attack":
                        if (m_attacked) yield break;
                        break;

                    case "Reflect":
                        if (m_reflected) yield break;
                        bool paused = m_match != null && m_match.IsPaused;
                        if (!paused)
                        {
                            float dt = Time.unscaledDeltaTime;
                            reflectElapsed += dt;

                            // 積み木切れ時にいわだるが拾い直せるよう、一定間隔で周囲の積み木を補う
                            if (m_director != null && reflectElapsed >= reflectNextCheckBlocks)
                            {
                                m_director.EnsureReflectThrowerHasBlocks(reflectThrowerId);
                                reflectNextCheckBlocks = reflectElapsed + 2.0f;
                            }

                            // 15秒経過でボタン表示つきのヒントを指示バーへ強調表示（字幕には重複出ししない）
                            if (!reflectHintShown && reflectElapsed >= reflectHintSeconds)
                            {
                                reflectHintShown = true;
                                if (m_dialogue != null)
                                {
                                    string strongObj = step != null && !string.IsNullOrEmpty(step.hint)
                                        ? step.hint
                                        : "{btn:Sweep} をタイミングよく押して、飛んでくる積み木を打ち返そう！";
                                    m_dialogue.ShowObjective(m_chapter, "", strongObj);
                                    m_dialogue.SetObjectiveEmphasis(true);
                                }
                            }

                            // 30秒経過で連続発射モードへ移行し、打ち返しの機会を増やす
                            bool rapidMode = reflectElapsed >= reflectRapidSeconds;
                            if (rapidMode && !reflectRapidShown)
                            {
                                reflectRapidShown = true;
                                if (m_dialogue != null)
                                {
                                    m_dialogue.SetObjectiveEmphasis(true);
                                    string spk = step != null && !string.IsNullOrEmpty(step.speaker) ? step.speaker : "midaru";
                                    m_dialogue.StartCoroutine(m_dialogue.PlaySmall(spk, "積み木が続けて来ます！ {btn:Sweep} で打ち返してください！", m_chapter, 3.5f));
                                }
                                Debug.Log("[Story] 打ち返しチュートリアル：連続発射モードへ移行");
                            }

                            bool incoming = m_director != null && m_director.HasIncomingBlockToPlayer();
                            float currentInterval = rapidMode
                                ? reflectRapidInterval
                                : (reflectFirstShotDone ? throwInterval : firstThrowDelay);
                            if (incoming && !rapidMode)
                            {
                                m_reflectIdle = 0f;
                                reflectFirstShotDone = true;
                            }
                            else
                            {
                                m_reflectIdle += dt;
                            }

                            if (m_reflectIdle >= currentInterval)
                            {
                                bool allowFallback = !protectSupplier && reflectUnavailableTime >= 4.0f;
                                bool fired = m_director != null && m_director.FireReflectAssist(reflectThrowerId, allowFallback);
                                if (fired)
                                {
                                    m_reflectIdle = 0f;
                                    reflectUnavailableTime = 0f;
                                    reflectFirstShotDone = true;
                                }
                                else
                                {
                                    // いわだるが復活待ちの間は待ちつつ、長引いた場合のみ保険を使う
                                    reflectUnavailableTime += dt;
                                }
                            }
                        }
                        break;

                    case "Chain":
                        if (m_chained) yield break;
                        // 30秒で操作バナーを強調し、さらに45秒で連鎖しやすい位置に積み木を出す
                        float elapsed = Time.unscaledTime - chainStart;
                        if (!chainHintShown && elapsed >= chainHintSeconds)
                        {
                            chainHintShown = true;
                            if (m_dialogue != null) m_dialogue.SetObjectiveEmphasis(true);
                            if (m_director != null) m_director.NotifyChainHint();
                        }
                        if (!chainAssistDone && elapsed >= chainHintSeconds + chainAssistSeconds)
                        {
                            chainAssistDone = true;
                            if (m_director != null) m_director.SpawnChainAssist();
                        }
                        break;

                    default:
                        yield break;
                }
                yield return null;
            }
            }
            finally
            {
                if (condition == "Reflect") ClearForcedTarget();
            }
        }
    }
}
