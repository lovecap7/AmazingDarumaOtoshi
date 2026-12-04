using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Yurube.Achievements;

namespace Yurube.Story
{
    // 試合のない章（「プロローグ：八年前の槌音」など）を再生する係。
    //  ・AllStages へ遷移せず、MenuScene 上で演出タイムライン → だるま新聞 → クリア保存 → 黒フェードで章選択へ戻る。
    //  ・プロローグ（prelude）は、ト書き無しの約30秒タイムライン＋槌を拾う短い操作パートで進行する。
    //  ・ヒットストップ・スローは Nakahira.TimeStop 経由で制御し、終了・スキップ・破棄時に必ず timeScale=1 を保証する。
    public class StoryDramaDirector : MonoBehaviour
    {
        const string MenuSceneName = "MenuScene";

        static StoryDramaDirector s_current;

        StoryChapter m_chapter;
        MainMenu m_mainMenu;
        DialogueRunner m_dialogue;
        StoryMovie m_movie;
        bool m_prevFog;
        bool m_hasPrevFog;

        // 操作パート用UI（槌の上に出すボタンアイコン＆長押しリングゲージ）
        GameObject m_pickupCanvasGo;
        RectTransform m_pickupAnchor;
        CanvasGroup m_pickupGroup;
        Image m_pickupRingFill;
        Image m_pickupBadgeBg;
        TextMeshProUGUI m_pickupLabel;
        Texture2D m_ringTex;
        Sprite m_ringSprite;

        // 章選択へ戻る黒フェード専用カバー（sortingOrder 110：章選択100より手前・白フラッシュ回避）
        GameObject m_exitFadeCanvasGo;
        Image m_exitFadeImage;

        // タイトル／メニュー用 BgmPlayer の一時停止管理（他担当の BgmPlayer.cs を触らずにプロローグ中だけ確実に止める）
        AudioSource[] m_suppressedBgmSources;
        bool m_menuBgmSuppressed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_current = null;

        public static void StartChapter(StoryChapter chapter)
        {
            if (chapter == null || s_current != null) return;

            var mainMenu = FindAnyObjectByType<MainMenu>();
            if (mainMenu != null) mainMenu.enabled = false;

            var go = new GameObject("StoryDramaDirector");
            var director = go.AddComponent<StoryDramaDirector>();
            s_current = director;
            director.m_mainMenu = mainMenu;
            director.Begin(chapter);
        }

        void Begin(StoryChapter chapter)
        {
            m_chapter = chapter;
            StorySession.Begin(chapter);
            SuppressMenuBgm();
            m_prevFog = RenderSettings.fog;
            m_hasPrevFog = true;
            RenderSettings.fog = false;

            bool isPrelude = chapter != null && (chapter.id == "prelude"
                || (chapter.cutscene != null && chapter.cutscene.type == "prelude"));
            StartCoroutine(isPrelude ? RunPreludeTimeline() : RunGeneric());
        }

        void OnDestroy()
        {
            if (s_current == this) s_current = null;
            StopAllHaptics();
            EndTimeScale();
            PreludeSfx.StopAll();
            RestoreMenuBgm();
            if (m_hasPrevFog) RenderSettings.fog = m_prevFog;
            CleanupPlaybackObjects();
            if (m_exitFadeCanvasGo != null) Destroy(m_exitFadeCanvasGo);
        }

        void SuppressMenuBgm()
        {
            if (m_menuBgmSuppressed) return;
            var bgm = FindAnyObjectByType<BgmPlayer>();
            if (bgm == null) return;
            m_suppressedBgmSources = bgm.GetComponents<AudioSource>();
            if (m_suppressedBgmSources == null) return;
            for (int i = 0; i < m_suppressedBgmSources.Length; i++)
            {
                var src = m_suppressedBgmSources[i];
                if (src == null) continue;
                src.mute = true;
                if (src.isPlaying) src.Pause();
            }
            m_menuBgmSuppressed = true;
        }

        void RestoreMenuBgm()
        {
            if (!m_menuBgmSuppressed) return;
            if (m_suppressedBgmSources != null)
            {
                for (int i = 0; i < m_suppressedBgmSources.Length; i++)
                {
                    var src = m_suppressedBgmSources[i];
                    if (src == null) continue;
                    src.mute = false;
                    src.UnPause();
                }
            }
            m_suppressedBgmSources = null;
            m_menuBgmSuppressed = false;
        }

        static void StopAllHaptics()
        {
            foreach (var pad in Gamepad.all)
            {
                if (pad != null) pad.SetMotorSpeeds(0f, 0f);
            }
        }

        static void SetHapticsPulse(float strength)
        {
            float s = Mathf.Clamp01(strength);
            foreach (var pad in Gamepad.all)
            {
                if (pad != null) pad.SetMotorSpeeds(s, s * 0.35f);
            }
        }

        void CleanupPlaybackObjects()
        {
            if (m_dialogue != null)
            {
                m_dialogue.StoryLineStarted -= OnStoryLineStarted;
                m_dialogue.StoryLineTextCompleted -= OnStoryLineTextCompleted;
                m_dialogue.DialogueSkipped -= OnDialogueSkipped;
                m_dialogue.HideAllImmediate();
                Destroy(m_dialogue.gameObject);
                m_dialogue = null;
            }
            if (m_movie != null)
            {
                m_movie.CleanupVfxAfterDialogue(clearImmediate: true);
                m_movie.Hide();
                Destroy(m_movie.gameObject);
                m_movie = null;
            }
            DestroyPickupUi();
        }

        void BeginTimeScale(float scale)
        {
            Nakahira.TimeStop.Begin(this, scale);
            if (m_movie != null) m_movie.SetPreludeMotionScale(scale);
        }

        void EndTimeScale()
        {
            Nakahira.TimeStop.End(this);
            if (m_movie != null) m_movie.SetPreludeMotionScale(1f);
        }

        void OnStoryLineStarted(StoryLine line)
        {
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

        //========================================
        // プロローグ「八年前の槌音」新演出タイムライン（約30秒）
        //========================================

        IEnumerator RunPreludeTimeline()
        {
            var settings = StorySettings.Instance;
            float titleSec = settings != null ? settings.PreludeTitleSeconds : 2.5f;
            float spotRevealSec = settings != null ? settings.PreludeSpotRevealSeconds : 3.0f;
            float fatherLineSec = settings != null ? settings.PreludeFatherLineSeconds : 1.5f;
            float swingHitStopSec = settings != null ? settings.PreludeSwingHitStopSeconds : 0.08f;
            float swingShake = settings != null ? settings.PreludeSwingShakeAmount : 0.28f;
            float windupSec = settings != null ? settings.PreludeWindupSeconds : 0.45f;
            float flyDurationSec = settings != null ? settings.PreludeFlyDurationSeconds : 0.82f;
            float flySlowScale = settings != null ? settings.PreludeFlySlowScale : 0.30f;
            float impactHitStopSec = settings != null ? settings.PreludeImpactHitStopSeconds : 0.10f;
            float impactSlowHoldSec = settings != null ? settings.PreludeImpactSlowHoldSeconds : 0.50f;
            float slowEaseOutSec = settings != null ? settings.PreludeSlowEaseOutSeconds : 0.40f;
            float chainDelaySec = settings != null ? settings.PreludeChainDelaySeconds : 0.12f;
            float kingDropSec = settings != null ? settings.PreludeKingDropSeconds : 0.15f;
            float aftermathSec = settings != null ? settings.PreludeAftermathSeconds : 1.20f;
            float kingCloseupPreSec = settings != null ? settings.PreludeKingCloseupPreSeconds : 0.50f;
            float debrisSleepSec = settings != null ? settings.PreludeDebrisSleepSeconds : 3.0f;
            float impactFovPunch = settings != null ? settings.PreludeImpactFovPunch : 5.0f;
            float impactShake = settings != null ? settings.PreludeImpactShakeAmount : 0.55f;
            float launchDistScale = settings != null ? settings.PreludeLaunchDistanceScale : 1.0f;
            float launchSpinScale = settings != null ? settings.PreludeLaunchSpinScale : 1.0f;
            Vector3 strikeCamPos = settings != null ? settings.PreludeStrikeCamPos : new Vector3(-4.15f, 1.32f, -2.55f);
            Vector3 strikeCamLook = settings != null ? settings.PreludeStrikeCamLook : new Vector3(0.55f, 0.72f, 0f);
            float strikeCamFov = settings != null ? settings.PreludeStrikeCamFov : 46f;
            Vector3 hitCamPos = settings != null ? settings.PreludeHitCamPos : new Vector3(0.55f, 1.12f, -3.65f);
            Vector3 hitCamLook = settings != null ? settings.PreludeHitCamLook : new Vector3(2.3f, 0.62f, 0f);
            float hitCamFov = settings != null ? settings.PreludeHitCamFov : 36f;
            Vector3 collapseCamPos = settings != null ? settings.PreludeCollapseCamPos : new Vector3(0.10f, 1.48f, -4.75f);
            Vector3 collapseCamLook = settings != null ? settings.PreludeCollapseCamLook : new Vector3(2.15f, 0.42f, 0f);
            float collapseCamFov = settings != null ? settings.PreludeCollapseCamFov : 40f;
            Vector3 kingFaceCamPos = settings != null ? settings.PreludeKingFaceCamPos : new Vector3(0.45f, 0.52f, -3.15f);
            Vector3 kingFaceCamLook = settings != null ? settings.PreludeKingFaceCamLook : new Vector3(2.15f, 0.25f, -0.15f);
            float kingFaceCamFov = settings != null ? settings.PreludeKingFaceCamFov : 35f;
            float kingLineSec = settings != null ? settings.PreludeKingLineSeconds : 1.5f;
            float blackoutSec = settings != null ? settings.PreludeBlackoutSeconds : 1.0f;
            float darkMetalDelay = settings != null ? settings.PreludeDarkMetalDelay : 0.45f;
            float darkSilenceAfter = settings != null ? settings.PreludeDarkSilenceAfterMetal : 0.8f;
            float kidLineSec = settings != null ? settings.PreludeKidLineSeconds : 1.5f;
            float lightsReturnSec = settings != null ? settings.PreludeLightsReturnSeconds : 1.5f;
            float pickupFlashSec = settings != null ? settings.PreludePickupFlashSeconds : 1.0f;
            float newspaperSec = settings != null ? settings.PreludeNewspaperSeconds : 4.0f;
            float newspaperStepSec = settings != null ? settings.PreludeNewspaperStepFadeSeconds : 0.5f;
            float exitFadeSec = settings != null ? settings.PreludeExitBlackFadeSeconds : 0.5f;
            Sprite newspaperPhoto = settings != null ? settings.PreludeNewspaperPhoto : null;

            bool isReplay = StoryProgress.IsCleared(m_chapter.id);

            m_dialogue = DialogueRunner.Create();
            m_dialogue.SetCompactBottomLayout(true);
            m_dialogue.SetDimAlpha(0.05f);

            m_movie = StoryMovie.Create(m_chapter);
            string captionText = m_chapter.cutscene != null && !string.IsNullOrEmpty(m_chapter.cutscene.caption)
                ? m_chapter.cutscene.caption
                : "八年前 - 王冠大会 決勝";
            string subTitle = !string.IsNullOrEmpty(m_chapter.subtitle) ? m_chapter.subtitle : "八年前の槌音";
            m_movie.PreparePreludeTimeline("プロローグ", subTitle, captionText);
            m_movie.SetPreludeHintVisible(true);

            // 台詞3行を JSON（before）から取得（万一欠けても安全な既定台詞を用意）
            StoryLine lineFather = FindLineBySpeaker("father", "見てろよ、息子。一撃入魂だ！", false);
            StoryLine lineKing = FindLineBySpeaker("daruking", "……ありえぬ", false);
            StoryLine lineKid = FindLineBySpeaker("akadaru_kid", "父さん！！", true);

            bool skippedToNews = false;

            // ------------------------------------------------------------
            // 0.0 - 2.5s : 完全な暗闇。遠い歓声(小)・タイトルカード演出
            // ------------------------------------------------------------
            PreludeSfx.PlayAmbientLoop(PreludeSfx.CheerLoop, 0.22f);
            m_movie.SetPreludeFadeAlpha(1f);
            m_movie.SetPreludeLights(0f, 0f, 0f, 0f);
            m_movie.SetPreludeTitleAlpha(0f, 1.08f);
            // 章選択画面で決定（A／クリック）を押した同一フレームの入力が
            // タイトル演出を即座に飛ばしてしまうのを防ぐため、1フレーム待つ
            yield return null;
            {
                float total = Mathf.Max(1.6f, titleSec);
                float leadBlank = Mathf.Min(0.22f, total * 0.10f);
                float fadeIn = Mathf.Min(0.55f, (total - leadBlank) * 0.30f);
                float fadeOut = Mathf.Min(0.55f, (total - leadBlank) * 0.28f);
                float t = 0f;
                while (t < total)
                {
                    if (MenuInput.Cancel()) { skippedToNews = true; break; }
                    // 開始直後の誤連打でタイトルが消えないよう、0.35秒以降のみ A で早送り可能
                    if (t >= 0.35f && (MenuInput.Submit() || MenuInput.AnyClick())) break;
                    t += Time.unscaledDeltaTime;

                    float alpha;
                    if (t < leadBlank)
                    {
                        alpha = 0f;
                    }
                    else if (t < leadBlank + fadeIn)
                    {
                        alpha = Mathf.Clamp01((t - leadBlank) / fadeIn);
                    }
                    else if (t > total - fadeOut)
                    {
                        alpha = Mathf.Clamp01((total - t) / fadeOut);
                    }
                    else
                    {
                        alpha = 1f;
                    }

                    // 他章のタイトルカード（序章「招待状」等）と同様、1.08 → 1.0 へ引き締まる動き
                    float cardU = Mathf.Clamp01((t - leadBlank) / Mathf.Max(0.4f, fadeIn + 0.45f));
                    float easeScale = 1f - Mathf.Pow(1f - cardU, 3f);
                    float sc = Mathf.Lerp(1.08f, 1.0f, easeScale);
                    m_movie.SetPreludeTitleAlpha(alpha, sc);
                    yield return null;
                }
                m_movie.SetPreludeTitleAlpha(0f);
            }

            // ------------------------------------------------------------
            // 2.5 - 5.5s : スポット点灯・逆光シルエット・カメラ前進・左下キャプション
            // ------------------------------------------------------------
            if (!skippedToNews)
            {
                m_movie.SetPreludeBattleState(StoryMovie.PreludeBattleState.ReadyStance);
                PreludeSfx.FadeAmbientTo(this, 0.55f, 1.0f);
                PreludeSfx.PlayBgm(PreludeSfx.LowStringsBgm, 0.55f, true);

                Vector3 camStart = new Vector3(-1.6f, 4.4f, -12.8f);
                Vector3 camEnd = new Vector3(-0.9f, 3.2f, -9.6f);
                Vector3 lookStart = new Vector3(0f, 0.55f, 0f);
                Vector3 lookEnd = new Vector3(0f, 0.45f, 0f);

                float t = 0f;
                while (t < spotRevealSec)
                {
                    if (MenuInput.Cancel()) { skippedToNews = true; break; }
                    t += Time.unscaledDeltaTime;
                    float u = Mathf.Clamp01(t / spotRevealSec);
                    float smooth = Mathf.SmoothStep(0f, 1f, u);

                    // 暗幕がすっと晴れ、逆光（backRim強め・frontFill極小）で父と王のシルエットが浮かぶ
                    float fadeA = Mathf.Clamp01(1f - t / 0.55f);
                    m_movie.SetPreludeFadeAlpha(fadeA);
                    float lightU = Mathf.Clamp01(t / 0.8f);
                    m_movie.SetPreludeMasterLight(lightU);
                    m_movie.SetPreludeLights(0.45f, 0.08f, 1.95f, 0.25f);

                    // 左下キャプション：最初0.35sでフェードイン、最後0.45sでフェードアウト（計3秒で消える）
                    float capA;
                    if (t < 0.35f) capA = Mathf.Clamp01(t / 0.35f);
                    else if (t > spotRevealSec - 0.45f) capA = Mathf.Clamp01((spotRevealSec - t) / 0.45f);
                    else capA = 1f;
                    m_movie.SetPreludeCaptionAlpha(capA);

                    m_movie.SetPreludeCamera(
                        Vector3.Lerp(camStart, camEnd, smooth),
                        Vector3.Lerp(lookStart, lookEnd, smooth),
                        Mathf.Lerp(46f, 42f, smooth));
                    yield return null;
                }
                m_movie.SetPreludeCaptionAlpha(0f);
                m_movie.SetPreludeFadeAlpha(0f);
                m_movie.SetPreludeMasterLight(1f);
            }

            // ------------------------------------------------------------
            // 5.5 - 7.0s : 父へカメラが寄る・槌を構える・台詞1（自動送り）
            // ------------------------------------------------------------
            Vector3 fatherUpPos = new Vector3(-1.65f, 2.05f, -5.6f);
            Vector3 fatherUpLook = new Vector3(-2.15f, 0.55f, 0f);
            if (!skippedToNews)
            {
                m_movie.SetPreludeBattleState(StoryMovie.PreludeBattleState.FatherSpeak);
                PreludeSfx.FadeAmbientTo(this, 0.16f, 0.35f);
                m_movie.SetPreludeLights(0.65f, 0.26f, 1.65f, 0.18f);
                // 画面下の会話帯(約18%)に被らないよう、父の足元(y=0)を画面下から約35%以上に収める
                m_movie.SetPreludeCamera(fatherUpPos, fatherUpLook, 40f);
                m_movie.SetPreludeFatherHammerPose(-0.65f);
                m_movie.SetPreludeHintVisible(false);

                yield return m_dialogue.PlayAutoLine(m_chapter, lineFather, fatherLineSec, allowSkip: true);
                if (m_dialogue.WasSkipped) skippedToNews = true;
            }

            // ------------------------------------------------------------
            // 打撃→崩壊シーケンス（t = -0.5 〜 3.5s、すべて実時間制御）
            // ------------------------------------------------------------
            if (!skippedToNews)
            {
                m_movie.SetPreludeHintVisible(true);
                m_movie.SetPreludeLights(0.78f, 0.34f, 1.80f, 0.20f);

                // [t = -0.5〜0] 父のアップから振りかぶりに合わせて少し引く＋風切り音
                m_movie.SetPreludeBattleState(StoryMovie.PreludeBattleState.FatherWindup);
                PreludeSfx.PlayOneShot(PreludeSfx.Whoosh, 0.9f);
                Vector3 windupEndPos = new Vector3(-2.35f, 1.92f, -6.05f);
                Vector3 windupEndLook = new Vector3(-2.05f, 0.62f, 0f);
                {
                    float w = 0f;
                    while (w < windupSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        w += Time.unscaledDeltaTime;
                        float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(w / windupSec));
                        m_movie.SetPreludeBattleWindup(u);
                        m_movie.SetPreludeFatherHammerPose(Mathf.Lerp(-0.65f, -1.0f, u));
                        m_movie.SetPreludeCamera(
                            Vector3.Lerp(fatherUpPos, windupEndPos, u),
                            Vector3.Lerp(fatherUpLook, windupEndLook, u),
                            Mathf.Lerp(40f, 42.5f, u));
                        yield return null;
                    }
                }

                // [t = 0] 父の斜め後ろ・低い位置の中景へカット → 打撃・火花＋輪・FOV+5度パンチ・ヒットストップ0.08s
                if (!skippedToNews)
                {
                    m_movie.SetPreludeBattleState(StoryMovie.PreludeBattleState.FatherStrike);
                    m_movie.SetPreludeBattleStrikeFollow(1f);
                    m_movie.SetPreludeCamera(strikeCamPos, strikeCamLook, strikeCamFov);
                    m_movie.SetPreludeFatherHammerPose(1.0f);
                    m_movie.ClearPreludeShotTrail();
                    m_movie.SetPreludeShotFlight(0.02f, 0f, true, true);

                    PreludeSfx.PlayOneShot(PreludeSfx.HammerHit, 1.0f);
                    m_movie.TriggerPreludeVfx("fx_parry_impact", new Vector3(-1.85f, 0.42f, 0f), 0.85f);
                    m_movie.AddPreludeFovPunch(impactFovPunch);
                    m_movie.AddPreludeCameraShake(swingShake);

                    BeginTimeScale(0f);
                    float hs = 0f;
                    while (hs < swingHitStopSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        hs += Time.unscaledDeltaTime;
                        yield return null;
                    }
                    EndTimeScale();
                }

                // [t = 0.08〜0.9] スロー0.3倍で回転＋トレイル付き飛翔。カメラは積み木を追いながらだるきんぐへ寄る
                if (!skippedToNews)
                {
                    BeginTimeScale(flySlowScale);
                    PreludeSfx.PlayOneShot(PreludeSfx.TensionDrone, 0.9f);
                    PreludeSfx.FadeAmbientTo(this, 0.06f, 0.25f);
                    PreludeSfx.FadeBgmTo(this, 0.18f, 0.25f);

                    float flyT = 0f;
                    while (flyT < flyDurationSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        flyT += Time.unscaledDeltaTime;
                        float u = Mathf.Clamp01(flyT / flyDurationSec);
                        float smooth = Mathf.SmoothStep(0f, 1f, u);
                        float spinDeg = u * 720f;
                        m_movie.SetPreludeShotFlight(u, spinDeg, true, true);

                        Vector3 shotPos = m_movie.GetPreludeShotLocalPos();
                        Vector3 followLook = Vector3.Lerp(
                            Vector3.Lerp(strikeCamLook, shotPos + new Vector3(0.45f, 0.15f, 0f), 0.72f),
                            hitCamLook,
                            smooth * smooth);
                        m_movie.SetPreludeCamera(
                            Vector3.Lerp(strikeCamPos, hitCamPos, smooth),
                            followLook,
                            Mathf.Lerp(strikeCamFov, hitCamFov, smooth));
                        yield return null;
                    }
                }

                // [t = 0.9] 命中：カメラがだるきんぐの積み木高さに合う・火花＋命中SE＋強め揺れ・ヒットストップ0.10s
                if (!skippedToNews)
                {
                    m_movie.SetPreludeBattleState(StoryMovie.PreludeBattleState.KingHitStagger);
                    m_movie.SetPreludeShotFlight(1f, 720f, false, false);
                    m_movie.SetPreludeCamera(hitCamPos, hitCamLook, hitCamFov);
                    PreludeSfx.PlayOneShot(PreludeSfx.BlockImpact, 1.0f);
                    m_movie.TriggerPreludeVfx("fx_parry_impact", new Vector3(2.15f, 0.55f, 0f), 1.15f);
                    m_movie.TriggerPreludeVfx("fx_block_collapse_s", new Vector3(2.3f, 0.65f, 0f), 1.35f);
                    m_movie.AddPreludeCameraShake(impactShake);
                    m_movie.AddPreludeFovPunch(impactFovPunch * 0.7f);

                    BeginTimeScale(0f);
                    float hs = 0f;
                    while (hs < impactHitStopSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        hs += Time.unscaledDeltaTime;
                        yield return null;
                    }
                }

                // [t = 1.0〜1.8] 上段→下段へ0.12s間隔で連鎖物理崩壊・王の頭が床へイーズイン落下・スロー0.3x→等倍イーズアウト
                float debrisAge = 0f;
                bool debrisSlept = false;
                if (!skippedToNews)
                {
                    BeginTimeScale(flySlowScale);
                    float collapseTotal = Mathf.Max(0.75f, impactSlowHoldSec + slowEaseOutSec);
                    float cElapsed = 0f;
                    bool launchedTop = false;
                    bool launchedBottom = false;
                    float kingDropStart = -1f;
                    bool kingLanded = false;

                    while (cElapsed < collapseTotal)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        float udt = Time.unscaledDeltaTime;
                        cElapsed += udt;
                        debrisAge += udt;

                        // スロー0.3倍を impactSlowHoldSec 維持したあと、slowEaseOutSec で等倍へイーズアウト
                        if (cElapsed <= impactSlowHoldSec)
                        {
                            BeginTimeScale(flySlowScale);
                        }
                        else
                        {
                            float eu = Mathf.Clamp01((cElapsed - impactSlowHoldSec) / Mathf.Max(0.05f, slowEaseOutSec));
                            float easeOut = 1f - (1f - eu) * (1f - eu);
                            float curScale = Mathf.Lerp(flySlowScale, 1.0f, easeOut);
                            if (eu >= 1f) EndTimeScale();
                            else BeginTimeScale(curScale);
                        }

                        // [0] 上段（Block_1）を命中直後に弾き飛ばす
                        if (!launchedTop)
                        {
                            launchedTop = true;
                            var cfg0 = settings != null
                                ? settings.GetKingBlockLaunch(0)
                                : new StorySettings.PreludeBlockLaunch { velocity = new Vector3(4.2f, 3.3f, 2.6f), angularVelocity = new Vector3(6.5f, 4.0f, -9.0f) };
                            Vector3 pos0 = m_movie.LaunchPreludeKingBlock(0, cfg0.velocity * launchDistScale, cfg0.angularVelocity * launchSpinScale);
                            PreludeSfx.PlayOneShot(PreludeSfx.Collapse1, 1.0f);
                            m_movie.TriggerPreludeVfx("fx_block_collapse_s", pos0, 1.15f);
                        }

                        // [1] 下段（Block_0）を chainDelaySec(0.12s) 後に連鎖発射 → 下段が抜けてから王本体（頭）を床へ落とす
                        if (!launchedBottom && cElapsed >= chainDelaySec)
                        {
                            launchedBottom = true;
                            var cfg1 = settings != null
                                ? settings.GetKingBlockLaunch(1)
                                : new StorySettings.PreludeBlockLaunch { velocity = new Vector3(2.4f, 1.35f, 0.25f), angularVelocity = new Vector3(4.5f, -3.2f, -6.5f) };
                            Vector3 pos1 = m_movie.LaunchPreludeKingBlock(1, cfg1.velocity * launchDistScale, cfg1.angularVelocity * launchSpinScale);
                            PreludeSfx.PlayOneShot(PreludeSfx.Collapse2, 1.0f);
                            m_movie.TriggerPreludeVfx("fx_block_collapse_s", pos1, 1.05f);
                            m_movie.AddPreludeCameraShake(impactShake * 0.45f);
                            kingDropStart = cElapsed + 0.06f;
                        }

                        // だるきんぐ本体（頭）が床の高さまで落ちる（イーズイン 0.15s）
                        if (kingDropStart >= 0f && cElapsed >= kingDropStart)
                        {
                            float du = Mathf.Clamp01((cElapsed - kingDropStart) / Mathf.Max(0.04f, kingDropSec));
                            m_movie.SetPreludeKingBodyDrop(du);
                            if (!kingLanded && du >= 1f)
                            {
                                kingLanded = true;
                                m_movie.TriggerPreludeKingLandSquash();
                                m_movie.TriggerPreludeVfx("fx_dust_puff_small", new Vector3(2.3f, 0.12f, 0f), 1.35f);
                                PreludeSfx.PlayOneShot(PreludeSfx.DustAftermath, 0.9f);
                            }
                        }

                        float camU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(cElapsed / collapseTotal));
                        m_movie.SetPreludeCamera(
                            Vector3.Lerp(hitCamPos, collapseCamPos, camU),
                            Vector3.Lerp(hitCamLook, collapseCamLook, camU),
                            Mathf.Lerp(hitCamFov, collapseCamFov, camU));
                        yield return null;
                    }
                    EndTimeScale();
                    m_movie.SetPreludeKingBodyDrop(1f);
                }

                // [t = 1.8〜3.0] 等倍：転がる積み木が画面端に残り、埃パーティクル＋歓声が引いていく
                if (!skippedToNews)
                {
                    PreludeSfx.FadeAmbientTo(this, 0.02f, Mathf.Max(0.4f, aftermathSec * 0.85f));
                    PreludeSfx.FadeBgmTo(this, 0.12f, Mathf.Max(0.4f, aftermathSec * 0.85f));
                    m_movie.TriggerPreludeVfx("fx_dust_puff_small", new Vector3(1.9f, 0.15f, -0.55f), 1.2f);

                    float aT = 0f;
                    while (aT < aftermathSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        float udt = Time.unscaledDeltaTime;
                        aT += udt;
                        debrisAge += udt;
                        if (!debrisSlept && debrisAge >= debrisSleepSec)
                        {
                            debrisSlept = true;
                            m_movie.SleepPreludeKingBlocks();
                        }
                        yield return null;
                    }
                }

                // [t = 3.0〜3.5] 床に落ちた王の顔アップへカット（足元に転がる積み木1個が残る・無音に近い）
                if (!skippedToNews)
                {
                    m_movie.SetPreludeBattleState(StoryMovie.PreludeBattleState.KingShocked);
                    m_movie.SleepPreludeKingBlocks();
                    m_movie.SetPreludeLights(0.58f, 0.28f, 1.55f, 0.10f);
                    m_movie.SetPreludeCamera(kingFaceCamPos, kingFaceCamLook, kingFaceCamFov);
                    m_movie.SetPreludeHintVisible(false);
                    yield return WaitSkippable(kingCloseupPreSec, () => skippedToNews = true);
                }
            }

            // ------------------------------------------------------------
            // t = 3.5〜 : 床に落ちた王の顔アップのまま台詞2「……ありえぬ」
            // ------------------------------------------------------------
            if (!skippedToNews)
            {
                m_movie.SetPreludeLights(0.58f, 0.28f, 1.55f, 0.10f);
                m_movie.SetPreludeCamera(kingFaceCamPos, kingFaceCamLook, kingFaceCamFov);
                m_movie.SetPreludeHintVisible(false);

                yield return m_dialogue.PlayAutoLine(m_chapter, lineKing, kingLineSec, allowSkip: true);
                if (m_dialogue.WasSkipped) skippedToNews = true;
            }

            // ------------------------------------------------------------
            // 照明が落ちる演出（計約1.0s：明滅 60% → フリッカー復帰 80% → 0.35s 一斉消灯＋揺れ → 完全暗闇）
            // ------------------------------------------------------------
            if (!skippedToNews)
            {
                float dropIntensity = settings != null ? settings.PreludeFlickerDropIntensity : 0.60f;
                float dropSec = settings != null ? settings.PreludeFlickerDropSeconds : 0.15f;
                float recoverIntensity = settings != null ? settings.PreludeFlickerRecoverIntensity : 0.80f;
                float recoverSec = settings != null ? settings.PreludeFlickerRecoverSeconds : 0.20f;
                float outShake = settings != null ? settings.PreludeLightsOutShakeAmount : 0.22f;
                float darkHoldSec = settings != null ? settings.PreludeLightsOutDarkHoldSeconds : 0.65f;

                m_movie.SetPreludeHintVisible(true);
                m_movie.SetPreludeFadeAlpha(0f);

                // t = 0〜0.15 : 歓声が引き、会場の全ライトが一度強く明滅（強度 1.0 → 0.60）
                PreludeSfx.FadeAmbientTo(this, 0f, dropSec);
                {
                    float t = 0f;
                    while (t < dropSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        t += Time.unscaledDeltaTime;
                        float u = Mathf.Clamp01(t / dropSec);
                        m_movie.SetPreludeMasterLight(Mathf.Lerp(1f, dropIntensity, u));
                        yield return null;
                    }
                }

                // t = 0.15〜0.35 : 強度が 0.80 まで戻る（フリッカー）＋会場のどよめきが小さく入る
                if (!skippedToNews)
                {
                    PreludeSfx.PlayAmbientLoop(PreludeSfx.Murmur, 0.22f);
                    float t = 0f;
                    while (t < recoverSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        t += Time.unscaledDeltaTime;
                        float u = Mathf.Clamp01(t / recoverSec);
                        m_movie.SetPreludeMasterLight(Mathf.Lerp(dropIntensity, recoverIntensity, u));
                        yield return null;
                    }
                }

                // t = 0.35 : 全ライト・Emission・Ambient・露出が一斉に0へ。バチンSE・BGMと歓声即カット・0.15s小揺れ
                if (!skippedToNews)
                {
                    PreludeSfx.StopBgm();
                    PreludeSfx.StopAmbientNow();
                    PreludeSfx.PlayOneShot(PreludeSfx.LightsOff, 1.0f);
                    // 消灯後の小音量どよめきを残す
                    PreludeSfx.PlayAmbientLoop(PreludeSfx.Murmur, 0.15f);

                    m_movie.SetPreludeMasterLight(0f);
                    m_movie.SetPreludeLights(0f, 0f, 0f, 0f);
                    m_movie.AddPreludeCameraShake(outShake);

                    // t = 0.35〜1.0 : 完全な暗闇（0.15秒の揺れのあとに舞台アクターを退場させる）
                    float t = 0f;
                    bool clearedStage = false;
                    while (t < darkHoldSec)
                    {
                        if (MenuInput.Cancel()) { skippedToNews = true; break; }
                        t += Time.unscaledDeltaTime;
                        if (!clearedStage && t >= 0.16f)
                        {
                            clearedStage = true;
                            m_movie.SetPreludeFadeAlpha(1f);
                            m_movie.SetPreludePostBlackoutStage(showFloorHammer: true, rollProgress: 1f);
                        }
                        yield return null;
                    }
                    if (!clearedStage)
                    {
                        m_movie.SetPreludeFadeAlpha(1f);
                        m_movie.SetPreludePostBlackoutStage(showFloorHammer: true, rollProgress: 1f);
                    }
                }
            }

            // ------------------------------------------------------------
            // 完全な暗闇（鋭い金属音1発 → 約0.8秒の無音）
            // ------------------------------------------------------------
            if (!skippedToNews)
            {
                yield return WaitSkippable(darkMetalDelay, () => skippedToNews = true);
                if (!skippedToNews)
                {
                    PreludeSfx.StopAmbientNow();
                    PreludeSfx.PlayOneShot(PreludeSfx.MetalHit, 1.0f);
                    yield return WaitSkippable(darkSilenceAfter, () => skippedToNews = true);
                }
            }

            // ------------------------------------------------------------
            // 暗闇のまま・少年の叫びSE・幼きあかだる「父さん！！」（0.12s以内フェード＋スケール強調）
            // ------------------------------------------------------------
            if (!skippedToNews)
            {
                m_movie.SetPreludeHintVisible(false);
                PreludeSfx.PlayOneShot(PreludeSfx.BoyScream, 1.0f);
                yield return m_dialogue.PlayAutoLine(m_chapter, lineKid, kidLineSec,
                    allowSkip: true, maxFadeInSeconds: 0.12f, emphasisPop: true);
                if (m_dialogue.WasSkipped) skippedToNews = true;
            }

            // ------------------------------------------------------------
            // 明かり復帰＋操作パート＋拾った瞬間の演出（t=0から同時にカメラが寄り、t=0.8sでプロンプト表示）
            // ------------------------------------------------------------
            Vector3 pickupCamStart = new Vector3(2.25f, 1.75f, 2.45f);
            Vector3 pickupCamEnd = new Vector3(0.78f, 0.90f, 0.96f);
            Vector3 hammerLocalLook = new Vector3(-0.15f, 0.12f, 0.15f);

            if (!skippedToNews)
            {
                yield return RunHammerRevealAndPickupSequence(
                    pickupCamStart, pickupCamEnd, hammerLocalLook,
                    lightsReturnSec, isReplay, () => skippedToNews = true);
            }

            // Bスキップ・終了時の確実な後始末（timeScale・振動・DoF・ビネット・閃光・ライト）
            StopAllHaptics();
            EndTimeScale();
            DestroyPickupUi();
            m_movie.SetPreludeDepthOfField(false, 3f, 12f);
            m_movie.ClearPreludeShotTrail();
            m_movie.SleepPreludeKingBlocks();
            if (skippedToNews)
            {
                PreludeSfx.StopAll();
                m_movie.CleanupVfxAfterDialogue(clearImmediate: true);
                m_movie.SetPreludeTitleAlpha(0f);
                m_movie.SetPreludeCaptionAlpha(0f);
                m_movie.SetPreludeFadeAlpha(1f);
            }
            else
            {
                PreludeSfx.StopBgm();
                PreludeSfx.StopAmbientNow();
                if (m_movie.VfxPlayer != null) m_movie.VfxPlayer.OverlayFx.StopAll();
            }
            m_movie.RestorePreludeSceneLighting();
            m_movie.SetPreludeHintVisible(false);
            m_movie.HideViewKeepBlack();

            // ------------------------------------------------------------
            // 25.0 - 29.0s : だるま新聞（号外）スライドイン＋0.5sずつ段階フェード
            // ------------------------------------------------------------
            yield return m_dialogue.PlayPreludeNewspaper(
                m_chapter.newspaper,
                newspaperPhoto,
                newspaperSec,
                newspaperStepSec,
                onSlideInSe: () => PreludeSfx.PlayOneShot(PreludeSfx.PaperRustle, 0.95f),
                keepVisibleOnEnd: true);

            // ------------------------------------------------------------
            // 29.0 - 30.0s : 余韻を切り、黒フェード0.5秒で章選択へ（白フラッシュ廃止）
            // ------------------------------------------------------------
            PreludeSfx.StopAll();

            AchievementManager.ReportStoryCleared(m_chapter.id);
            string newlyUnlocked = StoryProgress.MarkCleared(m_chapter.id);
            if (!string.IsNullOrEmpty(newlyUnlocked))
                StorySession.PendingUnlockChapterId = newlyUnlocked;

            StorySession.End();
            yield return ReturnToChapterSelectWithBlackFade(exitFadeSec);
        }

        //========================================
        // 明かり復帰＋操作パート（t=0でカメラ寄り開始、t=0.8sでプロンプト表示、長押し連動、拾う瞬間演出）
        //========================================

        IEnumerator RunHammerRevealAndPickupSequence(Vector3 camStart, Vector3 camEnd, Vector3 hammerLook,
                                                     float lightsReturnSec, bool isReplay, System.Action onSkipped)
        {
            var settings = StorySettings.Instance;
            float holdTarget = isReplay
                ? (settings != null ? settings.PreludeReplayPickupHoldSeconds : 0.3f)
                : (settings != null ? settings.PreludePickupHoldSeconds : 0.6f);
            bool replayAuto = isReplay && settings != null && settings.PreludeReplayAutoPickup;
            float idleBlinkSec = settings != null ? settings.PreludePickupIdleBlinkSeconds : 8.0f;
            float idleAutoSec = settings != null ? settings.PreludePickupAutoCompleteSeconds : 20.0f;
            float pickupHitStopSec = settings != null ? settings.PreludePickupHitStopSeconds : 0.1f;
            float baseVignette = settings != null ? settings.PreludePickupBaseVignette : 0.24f;
            float maxVignette = settings != null ? settings.PreludePickupMaxVignette : 0.72f;
            float baseApproachSpeed = settings != null ? settings.PreludePickupApproachSpeed : 0.36f;
            float minSpeedFactor = settings != null ? settings.PreludePickupMinSpeedFactor : 0.35f;

            float promptDelaySec = settings != null ? settings.PreludePickupPromptDelaySeconds : 0.80f;
            float promptFadeSec = settings != null ? settings.PreludePickupPromptFadeSeconds : 0.20f;
            float inputIgnoreSec = settings != null ? settings.PreludePickupInputIgnoreSeconds : 0.30f;
            float releaseReturnSec = settings != null ? settings.PreludePickupReleaseReturnSeconds : 0.30f;
            float holdCamForwardRatio = settings != null ? settings.PreludePickupHoldCameraForwardRatio : 0.10f;
            float dofLightAperture = settings != null ? settings.PreludePickupDofLightAperture : 9.0f;
            float dofStrongAperture = settings != null ? settings.PreludePickupDofStrongAperture : 1.6f;
            float hbStartInterval = settings != null ? settings.PreludePickupHeartbeatStartInterval : 1.0f;
            float hbEndInterval = settings != null ? settings.PreludePickupHeartbeatEndInterval : 0.5f;
            bool enableHaptics = settings == null || settings.PreludePickupEnableHaptics;
            float hapticsMin = settings != null ? settings.PreludePickupHapticsMin : 0.08f;
            float hapticsMax = settings != null ? settings.PreludePickupHapticsMax : 0.42f;
            float whiteFlashAlpha = settings != null ? settings.PreludePickupWhiteFlashAlpha : 0.80f;
            float whiteFlashSec = settings != null ? settings.PreludePickupWhiteFlashSeconds : 0.30f;
            float camDipMeters = settings != null ? settings.PreludePickupCameraDipMeters : 0.05f;
            float camDipReturnSec = settings != null ? settings.PreludePickupCameraDipReturnSeconds : 0.15f;
            float hammerLiftMeters = settings != null ? settings.PreludePickupHammerLiftMeters : 0.28f;
            float vigClearSec = settings != null ? settings.PreludePickupVignetteClearSeconds : 0.30f;
            float blackFadeDelaySec = settings != null ? settings.PreludePickupBlackFadeDelaySeconds : 0.50f;
            float blackFadeSec = settings != null ? settings.PreludePickupBlackFadeSeconds : 0.30f;

            m_movie.SetPreludeHintVisible(true);
            PreludeSfx.PlayAmbientLoop(PreludeSfx.QuietAmbient, 0.50f);
            m_movie.SetPreludePostBlackoutStage(showFloorHammer: true, rollProgress: 0.78f);
            m_movie.SetPreludeLights(0.85f, 0.22f, 0.35f, 0.18f);
            m_movie.SetPreludeMasterLight(0f);
            m_movie.SetPreludeCamera(camStart, hammerLook, 42f);
            m_movie.TriggerPreludeVfx("fx_dust_puff_small", new Vector3(-0.15f, 0.25f, 0.15f), 1.0f);

            BuildPickupUi();
            var overlay = m_movie.VfxPlayer != null ? m_movie.VfxPlayer.OverlayFx : null;

            float revealElapsed = 0f;
            float approach = 0f;
            float holdProgress = 0f;
            float promptShownElapsed = 0f;
            float idleTime = 0f;
            float hbTimer = 0f;
            bool promptVisible = false;
            bool inputUnlocked = false;
            bool waitingFreshPress = true;
            bool pickedUp = false;
            Vector3 finalCamPos = camEnd;
            float finalFov = 35f;

            while (!pickedUp)
            {
                if (MenuInput.Cancel())
                {
                    StopAllHaptics();
                    m_movie.SetPreludeDepthOfField(false, 3f, 12f);
                    DestroyPickupUi();
                    if (overlay != null) overlay.StopAll();
                    onSkipped?.Invoke();
                    yield break;
                }

                float dt = Time.unscaledDeltaTime;
                revealElapsed += dt;

                // t = 0〜1.5s : 明かりがゆっくり戻ると同時に、待たずにカメラが槌へ寄り始める
                float lightU = Mathf.Clamp01(revealElapsed / Mathf.Max(0.2f, lightsReturnSec));
                float lightSmooth = Mathf.SmoothStep(0f, 1f, lightU);
                m_movie.SetPreludePostBlackoutStage(true, Mathf.Lerp(0.78f, 1f, lightSmooth));
                m_movie.SetPreludeMasterLight(lightSmooth);
                m_movie.SetPreludeFadeAlpha(1f - lightSmooth);

                bool forward = IsForwardInputHeld();
                bool rawHoldPressed = IsPickupHoldInputHeld();

                // 槌へ向かってゆっくり寄り続ける（近づくほど減速して重さを演出）
                float speedFactor = Mathf.Lerp(1f, minSpeedFactor, approach);
                float moveRate = forward ? baseApproachSpeed * 1.45f : baseApproachSpeed * 0.58f;
                approach = Mathf.Clamp01(approach + dt * moveRate * speedFactor);
                float smoothApproach = Mathf.SmoothStep(0f, 1f, approach);

                // t = 0.8s で「A 長押しで拾う」プロンプトを 0.2s でフェードイン＋入力受付開始
                if (!promptVisible && revealElapsed >= promptDelaySec)
                {
                    promptVisible = true;
                    promptShownElapsed = 0f;
                    idleTime = 0f;
                    // プロンプト表示時に既に押されていたら、一度離してから新規押下のみ受け付ける
                    waitingFreshPress = true;
                    inputUnlocked = false;
                }

                bool effectiveHold = false;
                if (promptVisible)
                {
                    promptShownElapsed += dt;

                    // 4-4 入力ガード：表示から 0.3s 間は無視し、さらに一度ボタンが離されてからの新規押下のみ許可
                    if (promptShownElapsed >= inputIgnoreSec)
                    {
                        if (!rawHoldPressed)
                        {
                            inputUnlocked = true;
                            waitingFreshPress = false;
                        }
                        else if (inputUnlocked && !waitingFreshPress)
                        {
                            effectiveHold = true;
                        }
                    }

                    if (forward || effectiveHold) idleTime = 0f;
                    else idleTime += dt;

                    bool autoFill = (replayAuto && promptShownElapsed >= inputIgnoreSec) || idleTime >= idleAutoSec;
                    if (autoFill || effectiveHold)
                    {
                        float fillDur = autoFill ? Mathf.Min(0.35f, holdTarget) : Mathf.Max(0.05f, holdTarget);
                        holdProgress = Mathf.Clamp01(holdProgress + dt / fillDur);
                    }
                    else
                    {
                        // ボタンを途中で離したら約 0.3 秒かけて 0 に戻る（連動演出も同じ速度で戻る）
                        holdProgress = Mathf.MoveTowards(holdProgress, 0f, dt / Mathf.Max(0.05f, releaseReturnSec));
                    }

                    if (holdProgress >= 1f)
                    {
                        pickedUp = true;
                    }
                }

                // 4-2 長押し進行度 0→1 に連動する手触り（ビネット・DoF・カメラ前進10%・心臓音・振動）
                float linkU = settings != null ? settings.EvaluatePickupLinkCurve(holdProgress) : Mathf.SmoothStep(0f, 1f, holdProgress);

                Vector3 baseCamPos = Vector3.Lerp(camStart, camEnd, smoothApproach);
                Vector3 camPos = Vector3.Lerp(baseCamPos, hammerLook, holdCamForwardRatio * linkU);
                float fov = Mathf.Lerp(42f, 35f, smoothApproach) - linkU * 1.5f;
                finalCamPos = camPos;
                finalFov = fov;
                m_movie.SetPreludeCamera(camPos, hammerLook, fov);

                // ビネット（弱 → 強）
                float curVignette = Mathf.Lerp(baseVignette * lightSmooth, maxVignette, linkU);
                if (overlay != null)
                {
                    overlay.SetVignetteDirect(curVignette, new Color(0.02f, 0.02f, 0.03f, 1f));
                }

                // 被写界深度（軽 → 強：槌の距離にピントを合わせる）
                float distToHammer = Vector3.Distance(camPos, hammerLook);
                float aperture = Mathf.Lerp(dofLightAperture, dofStrongAperture, linkU);
                m_movie.SetPreludeDepthOfField(lightSmooth > 0.25f, distToHammer, aperture);

                // 心臓音のような低音SE（長押し中は間隔 1.0s → 0.5s へ速まる）
                if (holdProgress > 0.02f)
                {
                    float hbInterval = Mathf.Lerp(hbStartInterval, hbEndInterval, linkU);
                    hbTimer += dt;
                    if (hbTimer >= hbInterval)
                    {
                        hbTimer = 0f;
                        PreludeSfx.PlayOneShot(PreludeSfx.Heartbeat, 0.35f + 0.25f * linkU);
                    }
                }
                else
                {
                    hbTimer = hbStartInterval * 0.7f; // 押し始めにすぐ1発目が鳴るようプリチャージ
                }

                // コントローラ振動（弱い連続パルスから進行に応じて少しずつ強く。対応機器のみ・OFF設定あり）
                if (enableHaptics && holdProgress > 0.02f)
                {
                    float pulse = 0.65f + 0.35f * Mathf.Sin(Time.unscaledTime * Mathf.Lerp(10f, 22f, linkU));
                    float strength = Mathf.Lerp(hapticsMin, hapticsMax, linkU) * pulse;
                    SetHapticsPulse(strength);
                }
                else
                {
                    StopAllHaptics();
                }

                float promptFadeRate = 1f / Mathf.Max(0.05f, promptFadeSec);
                UpdatePickupUi(promptVisible, holdProgress, promptVisible && idleTime >= idleBlinkSec, promptFadeRate);
                yield return null;
            }

            // ------------------------------------------------------------
            // 4-3 拾った瞬間の演出（完了の瞬間を t=0）
            //  t=0〜0.1 : ヒットストップ 0.1s、カメラ5cm沈み込み(0.15sで戻る)、槌持ち上がり、拾うSE、ビネット解除(0.3s)
            //  t=0.1〜0.4 : 白閃光（0.8→0、0.3s）
            //  t=0.5〜0.8 : 黒フェード（0.3s）で新聞シーンへ
            // ------------------------------------------------------------
            StopAllHaptics();
            DestroyPickupUi();
            PreludeSfx.PlayOneShot(PreludeSfx.PickupHammer, 1.0f);
            PreludeSfx.FadeAmbientTo(this, 0f, 0.45f);
            m_movie.AddPreludeCameraShake(0.16f);

            BeginTimeScale(0f);
            float doneT = 0f;
            float totalDoneSec = Mathf.Max(0.8f, blackFadeDelaySec + blackFadeSec);
            bool hitStopEnded = false;

            while (doneT < totalDoneSec)
            {
                if (MenuInput.Cancel())
                {
                    EndTimeScale();
                    m_movie.SetPreludeDepthOfField(false, 3f, 12f);
                    if (overlay != null) overlay.StopAll();
                    onSkipped?.Invoke();
                    yield break;
                }

                doneT += Time.unscaledDeltaTime;

                if (!hitStopEnded && doneT >= pickupHitStopSec)
                {
                    hitStopEnded = true;
                    EndTimeScale();
                }

                // カメラの小さな沈み込み（下方向 5cm、0.15秒で戻る）
                float dipPhase = Mathf.Clamp01(doneT / Mathf.Max(0.05f, camDipReturnSec));
                float dipOffset = -camDipMeters * Mathf.Sin(dipPhase * Mathf.PI);
                Vector3 curCam = finalCamPos + new Vector3(0f, dipOffset, 0f);
                m_movie.SetPreludeCamera(curCam, hammerLook, finalFov);

                // 槌が画面手前・上方へ少し持ち上がる
                float liftU = Mathf.Clamp01(doneT / 0.25f);
                m_movie.SetPreludeFloorHammerLift(liftU, finalCamPos, hammerLiftMeters);

                // ビネット＆DoFを 0.3s で解除
                float clearU = Mathf.Clamp01(doneT / Mathf.Max(0.05f, vigClearSec));
                if (overlay != null)
                {
                    overlay.SetVignetteDirect(Mathf.Lerp(maxVignette, 0f, clearU), new Color(0.02f, 0.02f, 0.03f, 1f));
                }
                if (clearU >= 1f)
                {
                    m_movie.SetPreludeDepthOfField(false, 3f, 12f);
                }
                else
                {
                    m_movie.SetPreludeDepthOfField(true, Vector3.Distance(curCam, hammerLook), Mathf.Lerp(dofStrongAperture, 14f, clearU));
                }

                // t=0.1〜0.4 : 白閃光（0.8 → 0、0.3s）
                if (overlay != null)
                {
                    if (doneT >= pickupHitStopSec && doneT <= pickupHitStopSec + whiteFlashSec)
                    {
                        float fu = Mathf.Clamp01((doneT - pickupHitStopSec) / Mathf.Max(0.05f, whiteFlashSec));
                        overlay.SetFlashDirect(Mathf.Lerp(whiteFlashAlpha, 0f, fu), Color.white);
                    }
                    else
                    {
                        overlay.SetFlashDirect(0f);
                    }
                }

                // t=0.5〜0.8 : 黒フェード（0.3s）で新聞シーンへ
                if (doneT >= blackFadeDelaySec)
                {
                    float bu = Mathf.Clamp01((doneT - blackFadeDelaySec) / Mathf.Max(0.05f, blackFadeSec));
                    m_movie.SetPreludeFadeAlpha(bu);
                }

                yield return null;
            }

            EndTimeScale();
            m_movie.SetPreludeDepthOfField(false, 3f, 12f);
            if (overlay != null) overlay.StopAll();
            m_movie.SetPreludeFadeAlpha(1f);
        }

        //========================================
        // 槌の上の操作アイコン＆長押しリングゲージ UI
        //========================================

        void BuildPickupUi()
        {
            DestroyPickupUi();

            var root = ToyKit.CreateOverlayCanvas("PreludePickupUi", 62);
            m_pickupCanvasGo = root.gameObject;

            var anchorGo = new GameObject("PickupPrompt", typeof(RectTransform), typeof(CanvasGroup));
            anchorGo.transform.SetParent(root, false);
            m_pickupAnchor = (RectTransform)anchorGo.transform;
            m_pickupAnchor.anchorMin = m_pickupAnchor.anchorMax = new Vector2(0.5f, 0.5f);
            m_pickupAnchor.sizeDelta = new Vector2(360f, 180f);
            m_pickupGroup = anchorGo.GetComponent<CanvasGroup>();
            m_pickupGroup.alpha = 0f;

            m_ringSprite = CreateRingSprite(128, 0.72f, 0.96f);

            // 背景リング（暗い縁）
            var ringBg = ToyKit.UIImage("RingBg", m_pickupAnchor, new Color(0.06f, 0.05f, 0.05f, 0.78f), m_ringSprite);
            ToyKit.Anchor(ringBg, new Vector2(0.5f, 0.5f), new Vector2(0f, 22f), new Vector2(104f, 104f));

            // 充填リング（長押しで満ちる）
            var ringFill = ToyKit.UIImage("RingFill", m_pickupAnchor, new Color(1.0f, 0.84f, 0.32f, 1f), m_ringSprite);
            ToyKit.Anchor(ringFill, new Vector2(0.5f, 0.5f), new Vector2(0f, 22f), new Vector2(104f, 104f));
            m_pickupRingFill = ringFill.GetComponent<Image>();
            m_pickupRingFill.type = Image.Type.Filled;
            m_pickupRingFill.fillMethod = Image.FillMethod.Radial360;
            m_pickupRingFill.fillOrigin = (int)Image.Origin360.Top;
            m_pickupRingFill.fillClockwise = true;
            m_pickupRingFill.fillAmount = 0f;

            // 中央のボタンバッジ（A）
            var badge = ToyKit.UIRounded("ButtonBadge", m_pickupAnchor, new Color(0.14f, 0.11f, 0.10f, 0.92f), 999f);
            ToyKit.Anchor(badge, new Vector2(0.5f, 0.5f), new Vector2(0f, 22f), new Vector2(64f, 64f));
            badge.gameObject.AddComponent<Outline>().effectColor = new Color(1f, 0.92f, 0.75f, 0.9f);
            m_pickupBadgeBg = badge.GetComponent<Image>();

            var font = PresentationSettings.DefaultFont;
            var btnText = ToyKit.UIText("Key", badge, font, "", 34f, Color.white);
            btnText.fontStyle = FontStyles.Bold;
            btnText.enableAutoSizing = true;
            btnText.fontSizeMin = 12f;
            btnText.fontSizeMax = 38f;
            ToyKit.Stretch(btnText.rectTransform);
            StoryButtonPrompt.Apply(btnText, "{btn:PickupHold}");

            // 操作説明ラベル
            var labelPlate = ToyKit.UIRounded("LabelPlate", m_pickupAnchor, new Color(0.05f, 0.04f, 0.04f, 0.82f), 14f);
            ToyKit.Anchor(labelPlate, new Vector2(0.5f, 0.5f), new Vector2(0f, -54f), new Vector2(280f, 44f));
            m_pickupLabel = ToyKit.UIText("Label", labelPlate, font, "", 26f, Color.white);
            m_pickupLabel.fontStyle = FontStyles.Bold;
            ToyKit.Stretch(m_pickupLabel.rectTransform);
            StoryButtonPrompt.Apply(m_pickupLabel, "{btn:PickupHold} 長押しで拾う");
        }

        void UpdatePickupUi(bool visible, float holdProgress, bool blink, float fadeRate = 5f)
        {
            if (m_pickupAnchor == null || m_pickupGroup == null) return;

            float targetAlpha = visible ? 1f : 0f;
            if (visible && blink)
            {
                float pulse = 0.55f + 0.45f * Mathf.Sin(Time.unscaledTime * 7.5f);
                targetAlpha = pulse;
                float s = 1f + 0.08f * Mathf.Sin(Time.unscaledTime * 7.5f);
                m_pickupAnchor.localScale = Vector3.one * s;
            }
            else
            {
                m_pickupAnchor.localScale = Vector3.one * (1f + holdProgress * 0.08f);
            }

            m_pickupGroup.alpha = Mathf.MoveTowards(m_pickupGroup.alpha, targetAlpha, Time.unscaledDeltaTime * Mathf.Max(1f, fadeRate));
            if (m_pickupRingFill != null) m_pickupRingFill.fillAmount = Mathf.Clamp01(holdProgress);
            if (m_pickupBadgeBg != null)
            {
                m_pickupBadgeBg.color = holdProgress > 0.02f
                    ? new Color(0.78f, 0.22f, 0.16f, 0.96f)
                    : new Color(0.14f, 0.11f, 0.10f, 0.92f);
            }

            // 槌の真上にアイコンを投影配置する
            Vector3 hammerPos = m_movie != null ? m_movie.GetPreludeFloorHammerWorldPos() : Vector3.zero;
            if (m_movie != null && m_movie.TryProjectPreludeWorldToViewport(hammerPos + Vector3.up * 0.48f, out var vp))
            {
                float x = (Mathf.Clamp(vp.x, 0.18f, 0.82f) - 0.5f) * 1920f;
                float y = (Mathf.Clamp(vp.y, 0.24f, 0.78f) - 0.5f) * 1080f + 56f;
                m_pickupAnchor.anchoredPosition = new Vector2(x, y);
            }
        }

        void DestroyPickupUi()
        {
            if (m_pickupCanvasGo != null)
            {
                Destroy(m_pickupCanvasGo);
                m_pickupCanvasGo = null;
            }
            m_pickupAnchor = null;
            m_pickupGroup = null;
            m_pickupRingFill = null;
            m_pickupBadgeBg = null;
            m_pickupLabel = null;
            if (m_ringSprite != null) { Destroy(m_ringSprite); m_ringSprite = null; }
            if (m_ringTex != null) { Destroy(m_ringTex); m_ringTex = null; }
        }

        Sprite CreateRingSprite(int size, float innerRadius, float outerRadius)
        {
            m_ringTex = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
                name = "PreludePickupRing"
            };
            var px = new Color[size * size];
            float feather = 2.5f / size;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float nx = (x + 0.5f) / size * 2f - 1f;
                    float ny = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(nx * nx + ny * ny);
                    float aIn = Mathf.SmoothStep(0f, 1f, (r - innerRadius) / feather);
                    float aOut = 1f - Mathf.SmoothStep(0f, 1f, (r - outerRadius) / feather);
                    float a = Mathf.Clamp01(aIn * aOut);
                    px[y * size + x] = new Color(1f, 1f, 1f, a);
                }
            }
            m_ringTex.SetPixels(px);
            m_ringTex.Apply();
            return Sprite.Create(m_ringTex, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
        }

        //========================================
        // 黒フェード0.5秒で章選択へ戻る（白フラッシュ廃止）
        //========================================

        IEnumerator ReturnToChapterSelectWithBlackFade(float fadeSeconds)
        {
            float dur = Mathf.Max(0.1f, fadeSeconds);
            var root = ToyKit.CreateOverlayCanvas("PreludeExitBlackFade", 110);
            m_exitFadeCanvasGo = root.gameObject;
            var imgRect = ToyKit.UIImage("Black", root, new Color(0f, 0f, 0f, 0f));
            ToyKit.Stretch(imgRect);
            m_exitFadeImage = imgRect.GetComponent<Image>();

            // 1. 新聞の上から0.5秒で完全な黒へフェードイン
            float t = 0f;
            while (t < dur)
            {
                t += Time.unscaledDeltaTime;
                float a = Mathf.Clamp01(t / dur);
                m_exitFadeImage.color = new Color(0f, 0f, 0f, a);
                yield return null;
            }
            m_exitFadeImage.color = Color.black;

            // 2. プロローグ用の映像・会話UIを破棄し、MenuScene上のまま章選択を開く（白フェードする Fader.Load は使わない）
            CleanupPlaybackObjects();
            if (m_hasPrevFog)
            {
                RenderSettings.fog = m_prevFog;
                m_hasPrevFog = false;
            }

            if (m_mainMenu == null) m_mainMenu = FindAnyObjectByType<MainMenu>();
            StoryChapterSelect.Open(m_mainMenu);
            RestoreMenuBgm();
            yield return null;

            // 3. 章選択画面の上から黒カバーをすっと開ける
            float revealSec = 0.25f;
            t = 0f;
            while (t < revealSec)
            {
                t += Time.unscaledDeltaTime;
                float a = 1f - Mathf.Clamp01(t / revealSec);
                m_exitFadeImage.color = new Color(0f, 0f, 0f, a);
                yield return null;
            }

            Destroy(gameObject);
        }

        //========================================
        // 補助（入力・待機・台詞取得）
        //========================================

        IEnumerator WaitSkippable(float seconds, System.Action onSkipped)
        {
            float t = 0f;
            while (t < seconds)
            {
                if (MenuInput.Cancel())
                {
                    onSkipped?.Invoke();
                    yield break;
                }
                t += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        StoryLine FindLineBySpeaker(string speakerId, string fallbackText, bool hidePortrait)
        {
            if (m_chapter != null && m_chapter.before != null)
            {
                for (int i = 0; i < m_chapter.before.Count; i++)
                {
                    var line = m_chapter.before[i];
                    if (line != null && line.speaker == speakerId && !line.direction)
                        return line;
                }
            }
            return new StoryLine
            {
                speaker = speakerId,
                text = fallbackText,
                portrait = hidePortrait ? "none" : "",
            };
        }

        static bool IsPickupHoldInputHeld()
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.enterKey.isPressed || kb.numpadEnterKey.isPressed || kb.spaceKey.isPressed || kb.zKey.isPressed))
                return true;
            var mouse = Mouse.current;
            if (mouse != null && mouse.leftButton.isPressed)
                return true;
            foreach (var pad in Gamepad.all)
            {
                if (pad != null && pad.buttonSouth.isPressed)
                    return true;
            }
            return false;
        }

        static bool IsForwardInputHeld()
        {
            var kb = Keyboard.current;
            if (kb != null && (kb.wKey.isPressed || kb.upArrowKey.isPressed))
                return true;
            foreach (var pad in Gamepad.all)
            {
                if (pad != null && (pad.dpad.up.isPressed || pad.leftStick.y.ReadValue() > 0.25f))
                    return true;
            }
            return false;
        }

        //========================================
        // 汎用：プロローグ以外の試合無し章向け（既存挙動を維持）
        //========================================

        IEnumerator RunGeneric()
        {
            m_dialogue = DialogueRunner.Create();
            m_dialogue.StoryLineStarted += OnStoryLineStarted;
            m_dialogue.StoryLineTextCompleted += OnStoryLineTextCompleted;
            m_dialogue.DialogueSkipped += OnDialogueSkipped;

            m_movie = StoryMovie.Create(m_chapter);
            m_movie.SetBlack();
            m_movie.Show();

            yield return m_movie.PlayPreludeIntro(m_chapter);

            bool skipBefore = StoryProgress.IsCleared(m_chapter.id) && m_movie.WasSkipped;
            if (!skipBefore && m_chapter.before != null && m_chapter.before.Count > 0)
            {
                m_dialogue.SetCompactBottomLayout(true);
                m_dialogue.SetDimAlpha(0.05f);
                yield return m_dialogue.PlayBig(m_chapter, m_chapter.before);
            }

            PreludeSfx.StopAll();
            m_dialogue.SetDimAlpha(0.55f);
            if (m_dialogue.WasSkipped)
            {
                m_movie.CleanupVfxAfterDialogue(clearImmediate: true);
            }
            yield return m_movie.FadeToBlack(0.35f);
            m_movie.HideViewKeepBlack();

            yield return m_dialogue.PlayNewspaper(m_chapter.newspaper);

            AchievementManager.ReportStoryCleared(m_chapter.id);
            string newlyUnlocked = StoryProgress.MarkCleared(m_chapter.id);
            if (!string.IsNullOrEmpty(newlyUnlocked))
                StorySession.PendingUnlockChapterId = newlyUnlocked;

            m_dialogue.HideHint();
            m_movie.HideHint();
            m_movie.ShowBlackCover();

            StorySession.End();
            StorySession.ReturnToChapterSelect = true;
            Fader.Load(MenuSceneName);
        }
    }
}
