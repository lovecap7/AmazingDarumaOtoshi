using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;
using Yurube.Story.Vfx;

namespace Yurube.Story
{
    // ストーリーの映像演出（ムービー）。
    //  ・ゲームのステージから遠く離れた場所に「部室」のセットを作り、専用カメラで撮って全画面に映す
    //  ・序章のオープニング（4カット＋タイトル）と、会話中の背景（ゆっくり寄る）に使う
    //  ・ゲームを止めている間も動くように、時間はすべて unscaled
    //  ・A / B でオープニングを飛ばせる
    // セットはプリミティブとランタイムで作ったテクスチャだけで組む（外部アセット不要）。
    // キャラクターの Update より後に走らせて、走るポーズが上書きされないようにする
    [DefaultExecutionOrder(1000)]
    public class StoryMovie : MonoBehaviour
    {
        // セットの場所（ゲームのステージから遠く離す）
        static readonly Vector3 SetOrigin = new Vector3(5000f, 0f, 0f);
        // 第2章の全国大会会場（鳥居の前）のセット。部室とは別の場所に作る
        static readonly Vector3 VenueOrigin = new Vector3(5200f, 0f, 0f);
        // プロローグの8年前の王冠大会 決勝会場のセット
        static readonly Vector3 ArenaOrigin = new Vector3(5400f, 0f, 0f);
        // 第4章（頂の決勝戦）の貴賓席・観客席・階段降下セット
        static readonly Vector3 Ch4FinalsOrigin = new Vector3(5600f, 0f, 0f);
        // 最終章（二つで足りる王）のエンディング演出セット（パリィ崩壊・バッド闇落ち）
        static readonly Vector3 FinalEndingOrigin = new Vector3(5800f, 0f, 0f);
        // 画面の並び（HUD 15 < ムービー 44 < 実績カード 45 < 会話 60）
        const int CanvasOrder = 44;

        StoryChapter m_chapter;

        Transform m_root;
        Camera m_camera;
        RenderTexture m_rt;
        GameObject m_screen;
        RectTransform m_canvas;
        RawImage m_view;
        CanvasGroup m_fadeGroup, m_titleGroup, m_captionGroup, m_hintGroup;
        RectTransform m_hintPlate;
        TextMeshProUGUI m_titleMain, m_titleSub, m_caption;

        [Header("会話カメラ・演出")]
        [Tooltip("S_DOLL_FAR（窓際の人形）へ寄るときのブレンド秒数")]
        [SerializeField, Min(0.05f)] float m_dollFarBlendSeconds = 0.8f;
        [Tooltip("S_EMPTY_ROOM で無人の部室を見せてから人形へ寄り始めるまでの秒数")]
        [SerializeField, Min(0f)] float m_emptyRoomHoldSeconds = 0.35f;
        [Tooltip("だるま人形がカタと小さく揺れる往復の秒数")]
        [SerializeField, Min(0.05f)] float m_dollShakeSeconds = 0.5f;
        [Tooltip("だるま人形が揺れる最大角度（度）")]
        [SerializeField, Min(0.5f)] float m_dollShakeAngle = 8f;
        [Tooltip("だるま人形が揺れるときの効果音（未設定なら鳴らさない）")]
        [SerializeField] AudioClip m_dollShakeSe;
        [Tooltip("会話シーン（部室）での各キャラクターの積み木段数（仮の見た目。初期値は3段）")]
        [SerializeField] StorySettings.MemberStackConfig[] m_roomMemberStacks = new[]
        {
            new StorySettings.MemberStackConfig { id = "kidaru", stackCount = 3 },
            new StorySettings.MemberStackConfig { id = "midaru", stackCount = 3 },
            new StorySettings.MemberStackConfig { id = "akadaru", stackCount = 3 },
            new StorySettings.MemberStackConfig { id = "aodaru", stackCount = 3 },
        };

        // ショットIDをキーに、対象の Transform 基準でカメラ位置・注視点・画角を登録する
        [System.Serializable]
        public class ShotDefinition
        {
            public string id;
            public Transform target;
            public Vector3 positionOffset;
            public Vector3 lookOffset;
            public float fov = 40f;
            public bool useTargetRotation; // true なら target の向き基準でオフセットを計算
            public bool blend;             // true ならブレンド移動（S_DOLL_FAR）
            public bool sway;              // true なら全景のゆったりした呼吸揺れ
            public int memberVisibility;   // 1: 4人を表示 / -1: 4人を非表示 / 0: 直前の状態を維持
        }

        [SerializeField] List<ShotDefinition> m_shotList = new List<ShotDefinition>();
        readonly Dictionary<string, ShotDefinition> m_shots = new Dictionary<string, ShotDefinition>();
        string m_currentShotId = "";
        float m_blendDuration;
        float m_blendFromFov = 42f;
        Coroutine m_emptyRoomRoutine;
        float m_dollShakeStart = -1f;

        Material m_wallMat, m_floorMat, m_woodMat, m_whiteMat, m_inkMat;
        Material m_skyDay, m_skySunset, m_skyNight, m_sunPatchMat;
        Transform m_skyQuad;
        Renderer m_sunPatch;
        Light m_sun, m_fill, m_doorLight, m_lowSunsetLight;
        Transform m_doll;
        Transform m_whiteboard;
        Transform m_wallPaper;
        Transform m_oldHammer;
        Transform m_onigiriPlate;
        Transform m_touchHand;
        Transform m_doorway;
        Transform m_messenger;
        Transform m_longShadow;
        Renderer m_akadaruHeadRenderer;
        bool m_akadaruDarkFace;
        Coroutine m_touchHammerRoutine;
        Coroutine m_placeHammerRoutine;
        bool m_darkMood;
        bool m_nightRoomMode;
        bool m_nightMood;
        Coroutine m_dialogueFadeRoutine;

        static readonly Vector3 OldHammerBaseLocalPos = new Vector3(0.05f, 0.90f, 1.55f);

        // 暗転告白などの演出中に BGM 音量をダッキングするフラグ（MatchAudio が参照）
        public static bool IsBgmDucked { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetMovieStaticState() => IsBgmDucked = false;

        bool IsPrologueChapter => m_chapter != null && m_chapter.id == StoryLauncher.PrologueId;
        bool IsNightRoomChapter => m_chapter != null && m_chapter.cutscene != null && m_chapter.cutscene.type == "night_room";
        bool ShouldHideDoll => IsPrologueChapter || m_nightRoomMode || m_ch4FinalMode || m_finalMode
            || (m_chapter != null && (m_chapter.id == "chapter3" || m_chapter.id == "chapter4" || m_chapter.id == StoryLauncher.FinalId));

        class Member
        {
            public Transform root, head;
            public StoryCharacterLookAt lookAt;
            public StoryFaceController face;
            public float phase;
            public Vector3 basePos;
            public Quaternion baseRot = Quaternion.identity;
        }
        readonly List<Member> m_members = new List<Member>();
        StoryCharacterLookAt m_messengerLookAt;
        string m_currentDialogueSpeaker = "";
        string m_lastDialogueSpeaker = "";
        string m_lastDialogueListener = "";

        bool m_built, m_visible, m_skipped, m_sunset;
        bool m_opening, m_advance;
        float m_time;
        Coroutine m_slowMo;   // 回想カットのスロー演出（Aで送ったら止める）

        // 直前のムービーを B でスキップしたか（章クリア済みの再プレイで、会話もまとめて飛ばすため）
        public bool WasSkipped { get; private set; }

        // 第1章以降：実際のステージを撮るカットシーン
        bool m_stageMode;
        bool m_stageConvBuilt;
        Transform m_stageConvRoot;
        string m_currentStageShotKey;
        readonly Dictionary<string, Member> m_stageMembers = new Dictionary<string, Member>();
        readonly List<GameObject> m_hiddenMatchVisuals = new List<GameObject>();
        Transform m_runner;
        Vector3 m_runnerHome, m_runnerA, m_runnerB;
        Quaternion m_runnerHomeRot;
        float m_runnerStart, m_runnerDuration;
        bool m_runnerActive;
        bool m_swingerActive;
        bool m_stageIntroCastActive;
        Transform m_swingerPivot;
        Transform m_swingerHead;
        Quaternion m_swingerHeadBaseRot = Quaternion.identity;
        Nakahira.DarumaHammer m_swingerHammer;
        Vector3 m_swingerHammerBasePos;
        Quaternion m_swingerHammerBaseRot;
        bool m_swingerHammerWasEnabled;

        // 第2章以降：全国大会会場（鳥居の前）のセットを撮るカットシーン
        bool m_venueMode;
        bool m_venueHideHebidaru;
        bool m_venueBuilt;
        bool m_venueAfterMode;
        bool m_venueHebiEntered;
        Transform m_venueRoot;
        Transform m_venueSky;
        Transform m_venueSignRoot;
        Transform m_venueOnigiri;
        Light m_venueDirLight;
        Light m_venueSunPoint;
        Light m_venueFillPoint;
        Light m_venueFrontPoint;
        Texture2D m_venueGroundTex;
        bool m_venueFogActive;
        bool m_savedFogEnabled;
        FogMode m_savedFogMode;
        Color m_savedFogColor;
        float m_savedFogStart;
        float m_savedFogEnd;
        float m_shotZoomAmount;
        float m_shotZoomDuration = 3.2f;
        readonly Dictionary<string, Member> m_venueMembers = new Dictionary<string, Member>();

        // プロローグ（八年前の槌音）：8年前の王冠大会 決勝会場
        bool m_arenaMode;
        bool m_arenaBuilt;
        Transform m_arenaRoot;
        Transform m_arenaFatherShadow, m_arenaKingShadow, m_arenaBoyShadow;
        Transform m_arenaFatherHammerPivot;
        Quaternion m_arenaFatherHammerBaseRot = Quaternion.Euler(-30f, 0f, 0f);
        Transform[] m_arenaFatherBlocks;
        Vector3[] m_arenaFatherBlockBasePos;
        Quaternion[] m_arenaFatherBlockBaseRot;
        ParticleSystem m_arenaShotSmokeTrail;
        ParticleSystem m_arenaShotFireAura;
        Transform m_arenaFatherHead;
        Vector3 m_arenaFatherHeadBasePos;
        Member m_arenaKingMember;
        Transform[] m_arenaKingBlocks;
        Rigidbody[] m_arenaKingBlockBodies;
        Collider[] m_arenaKingBlockColliders;
        Vector3[] m_arenaKingBlockBasePos;
        Quaternion[] m_arenaKingBlockBaseRot;
        Transform m_arenaKingHead;
        Vector3 m_arenaKingHeadBasePos;
        Transform m_arenaKingWeaponPivot;
        Vector3 m_arenaKingWeaponBasePos;
        Quaternion m_arenaKingWeaponBaseRot = Quaternion.Euler(-30f, 0f, 0f);
        Transform m_arenaFloorHammer;
        // プロローグ戦闘モーション状態（対峙・台詞・振りかぶり・打撃踏み込み・被弾のけぞり・呆然）
        public enum PreludeBattleState { ReadyStance, FatherSpeak, FatherWindup, FatherStrike, KingHitStagger, KingShocked }
        PreludeBattleState m_preludeBattleState = PreludeBattleState.ReadyStance;
        float m_preludeBattleStateStart;
        float m_preludeWindup01;
        float m_preludeStrikeFollow01;
        float m_preludeKingSquashTime = -1f;
        readonly List<Light> m_arenaLights = new List<Light>();
        readonly List<float> m_arenaLightBase = new List<float>();
        readonly float[] m_arenaLightTargets = { 1f, 1f, 1f, 1f };
        Material m_arenaAudienceMat;
        Color m_arenaAudienceBaseColor = new Color(0.04f, 0.04f, 0.06f);
        // プロローグ照明一括制御（StageLightController相当：シーン内ライト・Ambient・Emission・Exposureを0〜1で一括制御＆復元）
        bool m_preludeLightingCaptured;
        float m_preludeMasterLight = 1f;
        readonly List<Light> m_preludeExternalLights = new List<Light>();
        readonly List<float> m_preludeExternalLightBase = new List<float>();
        readonly List<Material> m_preludeEmissionMats = new List<Material>();
        readonly List<Color> m_preludeEmissionBase = new List<Color>();
        float m_savedAmbientIntensity;
        Color m_savedAmbientLight;
        Color m_savedAmbientSky;
        Color m_savedAmbientEquator;
        Color m_savedAmbientGround;
        float m_arenaCollapseStart = -1f;
        float m_arenaHammerRollStart = -1f;
        bool m_preludeManualCamera;
        bool m_preludeManualCollapse;
        Vector3 m_preludeCamLocalPos;
        Vector3 m_preludeCamLocalLook;
        Coroutine m_arenaFadeRoutine;
        Coroutine m_preludeBlackoutCleanupRoutine;
        bool m_preludeFadeDelegatedToVfx;

        // 最終章：控室（部室セット）と決勝の舞台を行き来する
        bool m_finalMode;
        // 第4章（頂の決勝戦）：決勝ステージ＋貴賓席／客席セット
        bool m_ch4FinalMode;
        bool m_ch4SetBuilt;
        Transform m_ch4SetRoot;
        Transform m_ch4VipDoorL, m_ch4VipDoorR;
        Transform m_ch4SkyVip, m_ch4SkyAudience, m_ch4SkyDescend;
        readonly List<Light> m_ch4Lights = new List<Light>();
        readonly List<Color> m_ch4LightDayColors = new List<Color>();
        readonly List<Member> m_ch4AudMembers = new List<Member>();
        readonly Dictionary<string, Member> m_ch4AudMemberMap = new Dictionary<string, Member>();
        Member m_ch4VipKing;
        Member m_ch4DescendKing;
        float m_ch4DescendStart = -1f;
        float m_audStandStart = -1f;

        // 最終章（トゥルー／バッド）の専用演出セット・部室追加小道具
        bool m_finalEndBuilt;
        Transform m_finalEndRoot;
        Member m_parryAkadaru, m_parryDaruking;
        Transform m_parryAkadaruHammerPivot;
        Quaternion m_parryAkadaruHammerBaseRot = Quaternion.Euler(-30f, 0f, 0f);
        Transform m_parrySword, m_parryFlash, m_parryThrone, m_parryShield;
        readonly List<Transform> m_parryDebris = new List<Transform>();
        readonly List<Vector3> m_parryDebrisBasePos = new List<Vector3>();
        readonly List<Vector3> m_parryDebrisVel = new List<Vector3>();
        float m_swordThrowStart = -1f;
        float m_parryImpactStart = -1f;
        float m_kingExitStart = -1f;
        bool m_parryShatterPlayed;

        Transform m_trueRoomPropsRoot;
        Member m_roomGuestIwadaru, m_roomGuestHebidaru;

        Transform m_badCorruptRoot, m_badCollapseRoot, m_badShadowRoot;
        Renderer m_badHeadRenderer;
        Material m_badHeadMat;
        readonly List<Transform> m_badSwirlShards = new List<Transform>();
        readonly List<Transform> m_badTowerBlocks = new List<Transform>();
        readonly List<Vector3> m_badTowerBasePos = new List<Vector3>();
        float m_badCorruptStart = -1f;
        float m_badCollapseStart = -1f;
        string m_finalScene = "";                 // "stage" / "room" / "ending"
        readonly Dictionary<string, Member> m_roomMembers = new Dictionary<string, Member>();
        // 差し替え前の古い会話用だるま（削除せず非表示で残す）
        readonly List<Member> m_legacyRoomMembers = new List<Member>();
        bool m_bannerBuilt;
        Transform m_bannerRoot, m_bannerCloth;
        TextMeshPro m_bannerText;
        float m_bannerStart = -1f, m_bannerLength = 1f, m_bannerSeconds;

        // 台本（タイトルのムービーと同じ書き方）
        System.Func<float, Vector3> m_camPos, m_camLook;
        float m_shotStart, m_shotFov = 42f;
        float m_shift, m_baseScale = 1f;
        float m_camShake, m_fovPunch, m_fovExpandPunch;

        // ポストプロセス（回想・シネマ調・操作パートの被写界深度）
        Volume m_volume;
        VolumeProfile m_profile;
        ColorAdjustments m_ca;
        Vignette m_vig;
        Bloom m_bloom;
        DepthOfField m_dof;
        bool m_memory, m_cinema;

        // カットシーン用VFX再生プレイヤー（vfx:<key> キュー連携・オンデマンド生成）
        StoryEffectPlayer m_vfxPlayer;
        public StoryEffectPlayer VfxPlayer => EnsureVfxPlayer();

        //========================================
        // 作る
        //========================================

        public static StoryMovie Create(StoryChapter chapter)
        {
            var go = new GameObject("StoryMovie");
            var movie = go.AddComponent<StoryMovie>();
            movie.m_chapter = chapter;
            movie.Build();
            return movie;
        }

        void Build()
        {
            if (m_built) return;
            m_built = true;

            var settings = StorySettings.Instance;
            if (settings != null)
            {
                m_dollFarBlendSeconds = settings.DollFarBlendSeconds;
                m_dollShakeSeconds = settings.DollShakeSeconds;
            }

            m_root = new GameObject("StoryMovieSet").transform;
            m_root.position = SetOrigin;

            BuildMaterials();
            BuildRoom();
            BuildProps();
            BuildMembers();
            RegisterRoomShots();
            BuildLights();
            BuildDust();
            BuildCamera();
            BuildPost();
            BuildScreen();
            StoryData.EventPlayed -= OnStoryEventPlayed;
            StoryData.EventPlayed += OnStoryEventPlayed;
            Hide();
        }

        void OnDestroy()
        {
            IsBgmDucked = false;
            ApplyVenueLighting(false, false);
            RestorePreludeSceneLighting();
            StoryData.EventPlayed -= OnStoryEventPlayed;
            RestoreRunner();
            CleanupStageConversationCast();
            if (m_camera != null) m_camera.targetTexture = null;
            RenderTexture.active = null;
            if (m_rt != null)
            {
                m_rt.Release();
                Destroy(m_rt);
            }
            if (m_root != null) Destroy(m_root.gameObject);
            if (m_stageConvRoot != null) Destroy(m_stageConvRoot.gameObject);
            if (m_venueRoot != null) Destroy(m_venueRoot.gameObject);
            if (m_venueGroundTex != null) Destroy(m_venueGroundTex);
            if (m_arenaRoot != null) Destroy(m_arenaRoot.gameObject);
            if (m_ch4SetRoot != null) Destroy(m_ch4SetRoot.gameObject);
            if (m_finalEndRoot != null) Destroy(m_finalEndRoot.gameObject);
            if (m_bannerRoot != null) Destroy(m_bannerRoot.gameObject);
            if (m_badHeadMat != null) Destroy(m_badHeadMat);
            if (m_camera != null) Destroy(m_camera.gameObject);
            if (m_screen != null) Destroy(m_screen);
            if (m_vfxPlayer != null) Destroy(m_vfxPlayer.gameObject);
            if (m_volume != null) Destroy(m_volume.gameObject);
            if (m_profile != null) Destroy(m_profile);
        }

        //========================================
        // テクスチャ・マテリアル
        //========================================

        static Texture2D NewTex(int w, int h)
        {
            return new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
        }

        static Texture2D GradientTexture(Color bottom, Color top, int h = 128)
        {
            var t = NewTex(4, h);
            var px = new Color[4 * h];
            for (int y = 0; y < h; y++)
            {
                var c = Color.Lerp(bottom, top, y / (float)(h - 1));
                for (int x = 0; x < 4; x++) px[y * 4 + x] = c;
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D FloorTexture()
        {
            const int s = 256;
            var t = NewTex(s, s);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float n = Mathf.PerlinNoise(x * 0.07f, y * 0.11f) * 0.05f;
                    var c = new Color(0.55f + n, 0.42f + n * 0.8f, 0.30f + n * 0.6f);
                    // 板の継ぎ目
                    if (y % 42 < 2) c *= 0.72f;
                    if ((x + (y / 42) * 61) % 170 < 2) c *= 0.82f;
                    px[y * s + x] = c;
                }
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D SkyTexture(bool sunset)
        {
            const int s = 256;
            var t = NewTex(s, s);
            var px = new Color[s * s];
            Color top = sunset ? new Color(0.28f, 0.18f, 0.42f) : new Color(0.30f, 0.55f, 0.92f);
            Color bottom = sunset ? new Color(1.0f, 0.58f, 0.28f) : new Color(0.82f, 0.92f, 1.0f);
            Color glow = sunset ? new Color(1.0f, 0.75f, 0.4f) : new Color(1.0f, 0.95f, 0.75f);
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float v = y / (float)(s - 1);
                    var c = Color.Lerp(bottom, top, Mathf.Pow(v, 0.85f));
                    // 太陽
                    float dx = (x - s * 0.72f) / (s * 0.12f);
                    float dy = (y - s * 0.38f) / (s * 0.12f);
                    float sun = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    c = Color.Lerp(c, glow, sun * 0.85f);
                    // 遠くの建物・木のシルエット（下の方）
                    float horizon = 0.16f + 0.05f * Mathf.PerlinNoise(x * 0.09f, 0.3f);
                    if (v < horizon)
                    {
                        float h = 0.3f + 0.5f * Mathf.PerlinNoise(x * 0.11f, 7.7f);
                        if (v < horizon * h) c = Color.Lerp(c, new Color(0.10f, 0.11f, 0.18f), 0.92f);
                    }
                    px[y * s + x] = c;
                }
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D SkyTextureNight()
        {
            const int s = 256;
            var t = NewTex(s, s);
            var px = new Color[s * s];
            Color top = new Color(0.025f, 0.045f, 0.12f);
            Color bottom = new Color(0.085f, 0.125f, 0.23f);
            Color moonCore = new Color(0.96f, 0.97f, 1.0f);
            Color moonHalo = new Color(0.55f, 0.68f, 0.92f);
            // 窓の縦横比 (4.4 : 2.2 = 2 : 1) を補正し、窓上で真円の月と自然な星を描く
            var starCoords = new[]
            {
                new Vector3(0.14f, 0.84f, 0.85f), new Vector3(0.24f, 0.72f, 0.65f), new Vector3(0.31f, 0.89f, 0.75f),
                new Vector3(0.41f, 0.78f, 0.90f), new Vector3(0.49f, 0.64f, 0.60f), new Vector3(0.56f, 0.86f, 0.80f),
                new Vector3(0.62f, 0.56f, 0.55f), new Vector3(0.84f, 0.83f, 0.75f), new Vector3(0.89f, 0.62f, 0.65f),
                new Vector3(0.18f, 0.55f, 0.55f), new Vector3(0.36f, 0.52f, 0.50f), new Vector3(0.79f, 0.48f, 0.55f),
            };
            for (int y = 0; y < s; y++)
            {
                for (int x = 0; x < s; x++)
                {
                    float u = x / (float)(s - 1);
                    float v = y / (float)(s - 1);
                    var c = Color.Lerp(bottom, top, Mathf.Pow(v, 0.75f));

                    // 月（横スケール 2 倍の窓で真円になるよう X 距離を 2 倍で測る）
                    float mdx = (u - 0.72f) * 2.0f;
                    float mdy = v - 0.70f;
                    float md = Mathf.Sqrt(mdx * mdx + mdy * mdy);
                    float halo = Mathf.Clamp01(1f - md / 0.24f);
                    c = Color.Lerp(c, moonHalo, halo * halo * 0.42f);
                    float disc = 1f - Mathf.SmoothStep(0.072f, 0.088f, md);
                    c = Color.Lerp(c, moonCore, disc * 0.92f);

                    // さりげない星
                    for (int si = 0; si < starCoords.Length; si++)
                    {
                        float sdx = (u - starCoords[si].x) * 2.0f;
                        float sdy = v - starCoords[si].y;
                        float sd = Mathf.Sqrt(sdx * sdx + sdy * sdy);
                        if (sd < 0.015f)
                        {
                            float sa = (1f - sd / 0.015f) * starCoords[si].z;
                            c = Color.Lerp(c, Color.white, sa * sa * 0.85f);
                        }
                    }

                    float horizon = 0.16f + 0.05f * Mathf.PerlinNoise(x * 0.09f, 0.3f);
                    if (v < horizon)
                    {
                        float h = 0.3f + 0.5f * Mathf.PerlinNoise(x * 0.11f, 7.7f);
                        if (v < horizon * h) c = Color.Lerp(c, new Color(0.02f, 0.03f, 0.06f), 0.94f);
                    }
                    px[y * s + x] = c;
                }
            }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D SoftDotTexture()
        {
            const int s = 64;
            var t = NewTex(s, s);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1f - d);
                    a *= a;
                    px[y * s + x] = new Color(1f, 1f, 1f, a);
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Texture2D VignetteTexture()
        {
            const int s = 256;
            var t = NewTex(s, s);
            var px = new Color[s * s];
            for (int y = 0; y < s; y++)
                for (int x = 0; x < s; x++)
                {
                    float dx = (x + 0.5f) / s * 2f - 1f, dy = (y + 0.5f) / s * 2f - 1f;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.45f, 1.05f, d)) * 0.72f;
                    px[y * s + x] = new Color(0f, 0f, 0f, a);
                }
            t.SetPixels(px);
            t.Apply();
            return t;
        }

        static Sprite SpriteOf(Texture2D tex)
        {
            return Sprite.Create(tex, new Rect(0f, 0f, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f);
        }

        static Material Unlit(Color c, Texture tex = null)
        {
            return TitleDressingKit.Unlit(c, tex);
        }

        void BuildMaterials()
        {
            m_wallMat = Unlit(Color.white, GradientTexture(new Color(0.78f, 0.70f, 0.58f), new Color(0.97f, 0.93f, 0.85f)));
            m_floorMat = Unlit(Color.white, FloorTexture());
            m_woodMat = ToyKit.Lit(new Color(0.52f, 0.36f, 0.22f), 0.25f);
            m_whiteMat = Unlit(new Color(0.97f, 0.97f, 0.95f));
            m_inkMat = Unlit(new Color(0.12f, 0.11f, 0.13f));

            m_skyDay = Unlit(Color.white, SkyTexture(false));
            m_skySunset = Unlit(Color.white, SkyTexture(true));
            m_skyNight = Unlit(Color.white, SkyTextureNight());
            m_sunPatchMat = TitleDressingKit.UnlitTransparent(SoftDotTexture(), new Color(1f, 0.86f, 0.6f, 0.34f));
        }

        //========================================
        // 部屋
        //========================================

        Vector3 P(float x, float y, float z) => SetOrigin + new Vector3(x, y, z);
        // 会場セット（鳥居の前）のワールド座標
        Vector3 V(float x, float y, float z) => VenueOrigin + new Vector3(x, y, z);
        // ステージを撮るときは、部室のセットではなくワールド座標をそのまま使う
        Vector3 W(float x, float y, float z) => new Vector3(x, y, z);

        Transform Box(string name, Vector3 pos, Vector3 size, Material mat, float yaw = 0f)
        {
            var t = ToyKit.Primitive(PrimitiveType.Cube, name, m_root);
            t.localPosition = pos;
            t.localScale = size;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            t.GetComponent<Renderer>().sharedMaterial = mat;
            return t;
        }

        Transform Quad(string name, Vector3 pos, Vector2 size, Material mat, float yaw = 0f, float pitch = 0f)
        {
            var t = TitleDressingKit.Quad(m_root, name, P(pos.x, pos.y, pos.z), new Vector3(size.x, size.y, 1f), mat);
            t.localPosition = pos;
            t.localRotation = Quaternion.Euler(pitch, yaw, 0f);
            return t;
        }

        void BuildRoom()
        {
            // 床・天井・壁（内側を向いた板）
            Quad("Floor", new Vector3(0f, 0f, 0f), new Vector2(12f, 10f), m_floorMat, 0f, 90f);
            Quad("Ceiling", new Vector3(0f, 5f, 0f), new Vector2(12f, 10f), m_wallMat, 0f, -90f);
            Quad("WallBack", new Vector3(0f, 2.5f, 4.9f), new Vector2(12f, 5f), m_wallMat);
            Quad("WallFront", new Vector3(0f, 2.5f, -4.95f), new Vector2(12f, 5f), m_wallMat, 180f);
            Quad("WallLeft", new Vector3(-5.9f, 2.5f, 0f), new Vector2(10f, 5f), m_wallMat, -90f);
            Quad("WallRight", new Vector3(5.9f, 2.5f, 0f), new Vector2(10f, 5f), m_wallMat, 90f);

            // 巾木
            Box("BaseBack", new Vector3(0f, 0.12f, 4.86f), new Vector3(12f, 0.24f, 0.06f), m_woodMat);
            Box("BaseFront", new Vector3(0f, 0.12f, -4.91f), new Vector3(12f, 0.24f, 0.06f), m_woodMat);
            Box("BaseLeft", new Vector3(-5.86f, 0.12f, 0f), new Vector3(0.06f, 0.24f, 10f), m_woodMat);
            Box("BaseRight", new Vector3(5.86f, 0.12f, 0f), new Vector3(0.06f, 0.24f, 10f), m_woodMat);

            // 窓（夕方の空）
            m_skyQuad = Quad("Window", new Vector3(1.9f, 2.9f, 4.86f), new Vector2(4.4f, 2.2f), m_skyDay);
            Box("WinTop", new Vector3(1.9f, 4.05f, 4.84f), new Vector3(4.7f, 0.18f, 0.08f), m_woodMat);
            Box("WinBottom", new Vector3(1.9f, 1.75f, 4.84f), new Vector3(4.7f, 0.18f, 0.08f), m_woodMat);
            Box("WinLeft", new Vector3(-0.35f, 2.9f, 4.84f), new Vector3(0.18f, 2.4f, 0.08f), m_woodMat);
            Box("WinRight", new Vector3(4.15f, 2.9f, 4.84f), new Vector3(0.18f, 2.4f, 0.08f), m_woodMat);
            Box("WinBar", new Vector3(1.9f, 2.9f, 4.83f), new Vector3(4.4f, 0.07f, 0.05f), m_woodMat);
            Box("WinSill", new Vector3(1.9f, 1.66f, 4.68f), new Vector3(4.9f, 0.12f, 0.34f), m_woodMat);
            // カーテン
            Box("CurtainL", new Vector3(-1.05f, 2.85f, 4.72f), new Vector3(0.75f, 2.5f, 0.12f), m_woodMat);
            Box("CurtainR", new Vector3(4.85f, 2.85f, 4.72f), new Vector3(0.75f, 2.5f, 0.12f), m_woodMat);

            // 床に落ちる窓の光
            var patch = Quad("SunPatch", new Vector3(1.7f, 0.02f, 2.6f), new Vector2(3.4f, 2.4f), m_sunPatchMat, 0f, 90f);
            m_sunPatch = patch.GetComponent<Renderer>();
            m_sunPatch.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void BuildProps()
        {
            // 白板（左の壁）。練習メニューを書いておく
            Box("BoardFrame", new Vector3(-5.87f, 2.55f, 0.3f), new Vector3(0.05f, 2.0f, 3.8f), m_inkMat);
            m_whiteboard = Box("Board", new Vector3(-5.83f, 2.55f, 0.3f), new Vector3(0.06f, 1.9f, 3.6f), m_whiteMat);
            // TMPの3D文字はfontSize 1 ≈ 0.1m なので、白板に読める大きさにするには3前後必要
            var boardText = TitleDressingKit.Text(m_root, PresentationSettings.DefaultFont,
                "練習メニュー\n素振り1000回\n積み上げ100段\n走り込み！",
                new Vector3(-5.79f, 2.55f, 0.3f), new Vector2(3.35f, 1.62f), 3.0f,
                new Color(0.1f, 0.11f, 0.18f), new Color(0.1f, 0.11f, 0.18f), 0.01f, 0f);
            boardText.transform.localPosition = new Vector3(-5.79f, 2.55f, 0.3f);
            boardText.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
            boardText.textWrappingMode = TextWrappingModes.Normal;
            boardText.alignment = TextAlignmentOptions.TopLeft;
            boardText.lineSpacing = 8f;

            // 部旗（奥の壁）
            Box("Banner", new Vector3(-1.5f, 3.55f, 4.84f), new Vector3(1.1f, 2.2f, 0.04f), Unlit(new Color(0.78f, 0.14f, 0.12f)));
            Box("BannerBand", new Vector3(-1.5f, 3.55f, 4.80f), new Vector3(0.3f, 1.7f, 0.04f), m_whiteMat);

            // ポスター・手前壁の掲示板（PosterB は窓と重ならないよう右の壁へ配置）
            Box("PosterA", new Vector3(-3.7f, 3.2f, 4.85f), new Vector3(1.3f, 1.8f, 0.04f), Unlit(new Color(0.95f, 0.75f, 0.2f)));
            Box("PosterB", new Vector3(5.84f, 2.75f, 3.15f), new Vector3(1.1f, 1.5f, 0.04f), Unlit(new Color(0.25f, 0.5f, 0.8f)), 90f);
            Box("FrontBoardFrame", new Vector3(-2.1f, 2.55f, -4.91f), new Vector3(2.4f, 1.5f, 0.05f), m_woodMat);
            Box("FrontBoard", new Vector3(-2.1f, 2.55f, -4.88f), new Vector3(2.2f, 1.3f, 0.04f), Unlit(new Color(0.76f, 0.59f, 0.41f)));
            Box("FrontFlyerA", new Vector3(-2.6f, 2.68f, -4.85f), new Vector3(0.72f, 0.90f, 0.02f), m_whiteMat, 4f);
            Box("FrontFlyerB", new Vector3(-1.65f, 2.48f, -4.85f), new Vector3(0.78f, 0.70f, 0.02f), Unlit(new Color(0.96f, 0.84f, 0.42f)), -5f);

            // 時計（窓枠と重ならない右上壁面へ配置）
            var clock = ToyKit.Primitive(PrimitiveType.Cylinder, "Clock", m_root);
            clock.localPosition = new Vector3(4.85f, 4.42f, 4.82f);
            clock.localRotation = Quaternion.Euler(90f, 0f, 0f);
            clock.localScale = new Vector3(0.72f, 0.04f, 0.72f);
            clock.GetComponent<Renderer>().sharedMaterial = m_inkMat;
            var face = ToyKit.Primitive(PrimitiveType.Cylinder, "ClockFace", m_root);
            face.localPosition = new Vector3(4.85f, 4.42f, 4.78f);
            face.localRotation = Quaternion.Euler(90f, 0f, 0f);
            face.localScale = new Vector3(0.58f, 0.03f, 0.58f);
            face.GetComponent<Renderer>().sharedMaterial = m_whiteMat;

            // ロッカー（右の壁）
            Box("Locker", new Vector3(5.6f, 1.5f, 1.2f), new Vector3(0.5f, 2.8f, 1.6f), Unlit(new Color(0.55f, 0.58f, 0.6f)));
            Box("LockerLine", new Vector3(5.33f, 1.5f, 1.2f), new Vector3(0.03f, 2.6f, 0.04f), m_inkMat);

            // 長机
            Box("DeskTop", new Vector3(0f, 0.78f, 1.4f), new Vector3(4.6f, 0.1f, 1.4f), m_woodMat);
            for (int i = 0; i < 2; i++)
                for (int j = 0; j < 2; j++)
                    Box("DeskLeg", new Vector3(-2.05f + i * 4.1f, 0.38f, 1.0f + j * 0.9f), new Vector3(0.12f, 0.76f, 0.12f), m_woodMat);
            // 机の上のもの
            Box("Notebook", new Vector3(-1.2f, 0.85f, 1.3f), new Vector3(0.85f, 0.03f, 0.55f), m_whiteMat, 8f);
            var cup = ToyKit.Primitive(PrimitiveType.Cylinder, "Cup", m_root);
            cup.localPosition = new Vector3(1.5f, 0.92f, 1.15f);
            cup.localScale = new Vector3(0.18f, 0.18f, 0.18f);
            cup.GetComponent<Renderer>().sharedMaterial = m_whiteMat;

            // 窓際の棚と、片目のだるま（背面を壁 z=4.9 に密着させ、脚を床まで降ろして宙浮きを解消）
            Box("Shelf", new Vector3(2.2f, 1.35f, 4.65f), new Vector3(3.0f, 0.08f, 0.50f), m_woodMat);
            Box("ShelfLow", new Vector3(2.2f, 0.52f, 4.66f), new Vector3(2.88f, 0.06f, 0.44f), m_woodMat);
            Box("ShelfBracketL", new Vector3(0.76f, 0.655f, 4.68f), new Vector3(0.10f, 1.31f, 0.44f), m_woodMat);
            Box("ShelfBracketR", new Vector3(3.64f, 0.655f, 4.68f), new Vector3(0.10f, 1.31f, 0.44f), m_woodMat);

            m_doll = new GameObject("Doll").transform;
            m_doll.SetParent(m_root, false);
            m_doll.localPosition = new Vector3(2.65f, 1.66f, 4.5f);
            var body = ToyKit.Primitive(PrimitiveType.Sphere, "Body", m_doll);
            body.localScale = new Vector3(0.6f, 0.55f, 0.55f);
            body.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.82f, 0.13f, 0.11f), 0.6f);
            var dollFace = ToyKit.Primitive(PrimitiveType.Sphere, "Face", m_doll);
            dollFace.localPosition = new Vector3(0f, 0.02f, -0.22f);
            dollFace.localScale = new Vector3(0.4f, 0.34f, 0.1f);
            dollFace.GetComponent<Renderer>().sharedMaterial = m_whiteMat;
            var eye = ToyKit.Primitive(PrimitiveType.Sphere, "Eye", m_doll);
            eye.localPosition = new Vector3(-0.1f, 0.06f, -0.29f);
            eye.localScale = new Vector3(0.07f, 0.09f, 0.04f);
            eye.GetComponent<Renderer>().sharedMaterial = m_inkMat;
            var dollBase = ToyKit.Primitive(PrimitiveType.Cylinder, "Base", m_doll);
            dollBase.localPosition = new Vector3(0f, -0.27f, 0f);
            dollBase.localScale = new Vector3(0.45f, 0.04f, 0.45f);
            dollBase.GetComponent<Renderer>().sharedMaterial = m_woodMat;

            // トロフィー
            var trophy = ToyKit.Primitive(PrimitiveType.Cylinder, "Trophy", m_root);
            trophy.localPosition = new Vector3(0.8f, 1.62f, 4.55f);
            trophy.localScale = new Vector3(0.16f, 0.12f, 0.16f);
            trophy.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.95f, 0.75f, 0.25f), 0.9f);
            var cupTop = ToyKit.Primitive(PrimitiveType.Sphere, "TrophyCup", m_root);
            cupTop.localPosition = new Vector3(0.8f, 1.82f, 4.55f);
            cupTop.localScale = new Vector3(0.28f, 0.24f, 0.28f);
            cupTop.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.95f, 0.75f, 0.25f), 0.9f);

            // 観葉植物
            var pot = ToyKit.Primitive(PrimitiveType.Cylinder, "Pot", m_root);
            pot.localPosition = new Vector3(-4.9f, 0.28f, 3.9f);
            pot.localScale = new Vector3(0.34f, 0.28f, 0.34f);
            pot.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.55f, 0.33f, 0.2f), 0.3f);
            var leafMat = ToyKit.Lit(new Color(0.25f, 0.55f, 0.3f), 0.4f);
            for (int i = 0; i < 4; i++)
            {
                var leaf = ToyKit.Primitive(PrimitiveType.Sphere, "Leaf", m_root);
                float a = i * Mathf.PI * 0.5f;
                leaf.localPosition = new Vector3(-4.9f + Mathf.Cos(a) * 0.22f, 0.8f + (i % 2) * 0.2f, 3.9f + Mathf.Sin(a) * 0.22f);
                leaf.localScale = Vector3.one * 0.42f;
                leaf.GetComponent<Renderer>().sharedMaterial = leafMat;
            }

            BuildPrologueProps();
        }

        void BuildPrologueProps()
        {
            // 壁の「全国制覇！」の殴り書きの紙（奥の壁、少し傾けて手書き感を出す）
            var paperRoot = new GameObject("WallPaper").transform;
            paperRoot.SetParent(m_root, false);
            paperRoot.localPosition = new Vector3(-3.3f, 2.7f, 4.82f);
            paperRoot.localRotation = Quaternion.Euler(0f, 0f, -2.5f);
            var paperSheet = ToyKit.Primitive(PrimitiveType.Cube, "Sheet", paperRoot);
            paperSheet.localScale = new Vector3(1.55f, 2.0f, 0.03f);
            paperSheet.GetComponent<Renderer>().sharedMaterial = Unlit(new Color(0.97f, 0.94f, 0.85f));
            var tapeMat = Unlit(new Color(0.82f, 0.72f, 0.48f));
            var tapeL = ToyKit.Primitive(PrimitiveType.Cube, "TapeL", paperRoot);
            tapeL.localPosition = new Vector3(-0.62f, 0.92f, -0.02f);
            tapeL.localScale = new Vector3(0.28f, 0.12f, 0.02f);
            tapeL.localRotation = Quaternion.Euler(0f, 0f, 22f);
            tapeL.GetComponent<Renderer>().sharedMaterial = tapeMat;
            var tapeR = ToyKit.Primitive(PrimitiveType.Cube, "TapeR", paperRoot);
            tapeR.localPosition = new Vector3(0.62f, 0.92f, -0.02f);
            tapeR.localScale = new Vector3(0.28f, 0.12f, 0.02f);
            tapeR.localRotation = Quaternion.Euler(0f, 0f, -18f);
            tapeR.GetComponent<Renderer>().sharedMaterial = tapeMat;
            var paperText = TitleDressingKit.Text(paperRoot, PresentationSettings.DefaultFont,
                "全国\n制覇！", Vector3.zero, new Vector2(1.3f, 1.7f), 5.0f,
                new Color(0.11f, 0.09f, 0.08f), new Color(0.11f, 0.09f, 0.08f), 0.04f, 0f);
            paperText.transform.localPosition = new Vector3(0f, -0.04f, -0.03f);
            paperText.transform.localRotation = Quaternion.identity;
            paperText.fontStyle = FontStyles.Bold;
            paperText.alignment = TextAlignmentOptions.Center;
            paperText.lineSpacing = -8f;
            m_wallPaper = paperRoot;

            // 机の上のおにぎり（皿付き・だるげんき登場時に映り込む位置）
            m_onigiriPlate = CreateOnigiriPlate(m_root, new Vector3(-1.05f, 0.845f, 1.25f));

            // 机の上の年季の入った古い槌（長机の上 y=0.83 付近：布巻き・傷・くすみ付き）
            var hammerRoot = new GameObject("OldHammer").transform;
            hammerRoot.SetParent(m_root, false);
            hammerRoot.localPosition = OldHammerBaseLocalPos;
            hammerRoot.localRotation = Quaternion.Euler(0f, -24f, 0f);
            var oldHandleMat = ToyKit.Lit(new Color(0.28f, 0.18f, 0.11f), 0.08f);
            var oldHeadMat = ToyKit.Lit(new Color(0.19f, 0.14f, 0.11f), 0.14f);
            var oldBandMat = ToyKit.Lit(new Color(0.10f, 0.09f, 0.09f), 0.18f);
            var clothMat = ToyKit.Lit(new Color(0.68f, 0.63f, 0.54f), 0.04f);
            var scarMat = ToyKit.Lit(new Color(0.11f, 0.07f, 0.05f), 0.05f);
            var handle = ToyKit.Primitive(PrimitiveType.Cylinder, "Handle", hammerRoot);
            handle.localPosition = new Vector3(-0.22f, -0.02f, 0f);
            handle.localRotation = Quaternion.Euler(0f, 0f, 90f);
            handle.localScale = new Vector3(0.085f, 0.42f, 0.085f);
            handle.GetComponent<Renderer>().sharedMaterial = oldHandleMat;
            for (int wi = 0; wi < 4; wi++)
            {
                var wrap = ToyKit.Primitive(PrimitiveType.Cylinder, "ClothWrap" + wi, hammerRoot);
                wrap.localPosition = new Vector3(-0.48f + wi * 0.082f, -0.02f, 0f);
                wrap.localRotation = Quaternion.Euler(0f, (wi % 2 == 0 ? 7f : -6f), 90f);
                wrap.localScale = new Vector3(0.098f, 0.046f, 0.098f);
                wrap.GetComponent<Renderer>().sharedMaterial = clothMat;
            }
            var head = ToyKit.Primitive(PrimitiveType.Cylinder, "Head", hammerRoot);
            head.localPosition = new Vector3(0.24f, 0.04f, 0f);
            head.localRotation = Quaternion.Euler(90f, 0f, 0f);
            head.localScale = new Vector3(0.24f, 0.24f, 0.24f);
            head.GetComponent<Renderer>().sharedMaterial = oldHeadMat;
            var band = ToyKit.Primitive(PrimitiveType.Cylinder, "Band", hammerRoot);
            band.localPosition = new Vector3(0.24f, 0.04f, 0f);
            band.localRotation = Quaternion.Euler(90f, 0f, 0f);
            band.localScale = new Vector3(0.252f, 0.04f, 0.252f);
            band.GetComponent<Renderer>().sharedMaterial = oldBandMat;
            for (int si = 0; si < 3; si++)
            {
                var scar = ToyKit.Primitive(PrimitiveType.Cube, "Scar" + si, hammerRoot);
                scar.localPosition = new Vector3(0.16f + si * 0.07f, 0.145f, -0.06f + si * 0.055f);
                scar.localRotation = Quaternion.Euler(14f * si, -22f + si * 15f, 18f);
                scar.localScale = new Vector3(0.11f, 0.014f, 0.024f);
                scar.GetComponent<Renderer>().sharedMaterial = scarMat;
            }
            m_oldHammer = hammerRoot;

            // あつだるが槌に添える手（普段は非表示、cue "touch_old_hammer" のあいだ槌の柄に触れる）
            var touchHand = new GameObject("AkadaruTouchHand").transform;
            touchHand.SetParent(hammerRoot, false);
            touchHand.localPosition = new Vector3(-0.34f, 0.14f, 0.06f);
            var handMesh = ToyKit.Primitive(PrimitiveType.Sphere, "Hand", touchHand);
            handMesh.localScale = new Vector3(0.16f, 0.13f, 0.16f);
            handMesh.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.86f, 0.22f, 0.18f), 0.35f);
            var cuff = ToyKit.Primitive(PrimitiveType.Cylinder, "Cuff", touchHand);
            cuff.localPosition = new Vector3(0.02f, 0.08f, 0.14f);
            cuff.localRotation = Quaternion.Euler(58f, 0f, 0f);
            cuff.localScale = new Vector3(0.12f, 0.14f, 0.12f);
            cuff.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.95f, 0.94f, 0.90f), 0.2f);
            touchHand.gameObject.SetActive(false);
            m_touchHand = touchHand;

            // 部室右側の出入口ドア枠（逆光の背景付き）
            var doorRoot = new GameObject("Doorway").transform;
            doorRoot.SetParent(m_root, false);
            doorRoot.localPosition = new Vector3(5.86f, 0f, -1.55f);
            var frameMat = m_woodMat;
            var doorGlowMat = Unlit(new Color(0.96f, 0.97f, 1.0f));
            var glowQuad = TitleDressingKit.Quad(doorRoot, "DoorBackGlow", new Vector3(0.02f, 1.55f, 0f), new Vector3(1.85f, 3.05f, 1f), doorGlowMat);
            // TitleDressingKit.Quad は world position を直接設定するため、ローカル座標を明示して原点(0,0,0)への残留を防ぐ
            glowQuad.localPosition = new Vector3(0.02f, 1.55f, 0f);
            glowQuad.localRotation = Quaternion.Euler(0f, 90f, 0f);
            var frameL = ToyKit.Primitive(PrimitiveType.Cube, "DoorFrameL", doorRoot);
            frameL.localPosition = new Vector3(-0.08f, 1.55f, -0.96f);
            frameL.localScale = new Vector3(0.18f, 3.1f, 0.14f);
            frameL.GetComponent<Renderer>().sharedMaterial = frameMat;
            var frameR = ToyKit.Primitive(PrimitiveType.Cube, "DoorFrameR", doorRoot);
            frameR.localPosition = new Vector3(-0.08f, 1.55f, 0.96f);
            frameR.localScale = new Vector3(0.18f, 3.1f, 0.14f);
            frameR.GetComponent<Renderer>().sharedMaterial = frameMat;
            var frameTop = ToyKit.Primitive(PrimitiveType.Cube, "DoorFrameTop", doorRoot);
            frameTop.localPosition = new Vector3(-0.08f, 3.08f, 0f);
            frameTop.localScale = new Vector3(0.20f, 0.16f, 2.08f);
            frameTop.GetComponent<Renderer>().sharedMaterial = frameMat;
            m_doorLight = MakePointLight("DoorBacklight", new Vector3(4.2f, 2.2f, -1.55f), new Color(0.88f, 0.93f, 1f), 9f, 7f);
            m_doorLight.enabled = false;
            m_doorway = doorRoot;

            // 協会の使者モデル（既存だるま頭・体メッシュ流用、黒マテリアル・黒帽子・胸に王冠・無地＋目・黒封筒）
            m_messenger = BuildMessengerModel();
            m_messenger.gameObject.SetActive(false);

            // 夕暮れの床に伸びるあつだるの長い影（S_EMPTY_ROOM で低い位置からの光とともに揺れる）
            var shadowRoot = new GameObject("AkadaruLongShadow").transform;
            shadowRoot.SetParent(m_root, false);
            shadowRoot.localPosition = new Vector3(0.25f, 0.018f, 0.95f);
            shadowRoot.localRotation = Quaternion.Euler(0f, -34f, 0f);
            var floorShadowMat = TitleDressingKit.UnlitTransparent(SoftDotTexture(), new Color(0.05f, 0.03f, 0.04f, 0.62f));
            var sBody = TitleDressingKit.Quad(shadowRoot, "ShadowBody", Vector3.zero, new Vector3(0.95f, 3.8f, 1f), floorShadowMat);
            sBody.localPosition = new Vector3(0f, 0f, -1.8f);
            sBody.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var sHead = TitleDressingKit.Quad(shadowRoot, "ShadowHead", Vector3.zero, new Vector3(1.05f, 1.25f, 1f), floorShadowMat);
            sHead.localPosition = new Vector3(0f, 0.002f, -3.65f);
            sHead.localRotation = Quaternion.Euler(90f, 0f, 0f);
            shadowRoot.gameObject.SetActive(false);
            m_longShadow = shadowRoot;

            if (m_doll != null && ShouldHideDoll) m_doll.gameObject.SetActive(false);
        }

        Transform BuildMessengerModel()
        {
            var blackBodyMat = ToyKit.Lit(new Color(0.055f, 0.065f, 0.085f), 0.22f);
            var hatMat = ToyKit.Lit(new Color(0.04f, 0.045f, 0.06f), 0.28f);
            var hatBandMat = ToyKit.Lit(new Color(0.45f, 0.48f, 0.56f), 0.45f);
            var maskFaceMat = ToyKit.Lit(new Color(0.16f, 0.18f, 0.22f), 0.15f);
            var eyeSlitMat = ToyKit.Lit(new Color(0.88f, 0.90f, 0.95f), 0.4f);
            var crownGoldMat = ToyKit.Lit(new Color(0.92f, 0.72f, 0.20f), 0.75f);
            var envelopeMat = ToyKit.Lit(new Color(0.07f, 0.08f, 0.12f), 0.30f);
            var sealMat = ToyKit.Lit(new Color(0.76f, 0.15f, 0.16f), 0.45f);

            var messenger = new GameObject("Messenger").transform;
            messenger.SetParent(m_root, false);
            messenger.localPosition = new Vector3(5.05f, 0f, -1.55f);
            messenger.localRotation = Quaternion.Euler(0f, -104f, 0f);

            // 既存の積み木メッシュを流用して2段の黒い体を作る（他キャラは灰色統一・使者のみ黒マテリアル）
            var gms = GameModelSettings.Current;
            Mesh bodyMesh = null;
            if (gms != null && gms.UseTsumiki && gms.tsumikiMesh != null)
            {
                bodyMesh = GameModelSettings.Fit(gms.tsumikiMesh, new Bounds(Vector3.zero, new Vector3(1f, 2f, 1f)), false, 0f);
            }
            for (int i = 0; i < 2; i++)
            {
                var tier = new GameObject("Body" + i);
                tier.transform.SetParent(messenger, false);
                tier.transform.localPosition = new Vector3(0f, Nakahira.TumikiBlock.kHeight * (i + 0.5f), 0f);
                tier.transform.localScale = new Vector3(1f, 0.25f, 1f);
                var mf = tier.AddComponent<MeshFilter>();
                var mr = tier.AddComponent<MeshRenderer>();
                if (bodyMesh != null) mf.sharedMesh = bodyMesh;
                else
                {
                    var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    mf.sharedMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                    Destroy(tmp);
                }
                mr.sharedMaterial = blackBodyMat;
            }

            // 頭：既存だるま頭メッシュを流用しつつ、無地＋目だけの顔・黒い帽子を乗せる
            var head = new GameObject("Head").transform;
            head.SetParent(messenger, false);
            head.localPosition = new Vector3(0f, Nakahira.TumikiBlock.kHeight * 2f + 0.45f, 0f);
            head.localScale = Vector3.one * 0.90f;
            var headMf = head.gameObject.AddComponent<MeshFilter>();
            var headMr = head.gameObject.AddComponent<MeshRenderer>();
            var akaData = FindCharacterData("akadaru");
            GameObject refModel = akaData != null ? akaData.ModelFor(DarumaColor.Wood) : null;
            if (gms != null && refModel != null && GameModelSettings.MeshOf(refModel, out var hMesh, out _))
            {
                var fitted = GameModelSettings.Fit(hMesh, s_unitBounds, true, gms.headYaw);
                if (fitted != null) headMf.sharedMesh = fitted;
            }
            if (headMf.sharedMesh == null)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                headMf.sharedMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tmp);
            }
            headMr.sharedMaterial = maskFaceMat;

            // 無地マスク内の目だけ（鋭い横長の目）
            for (int ei = 0; ei < 2; ei++)
            {
                var eye = ToyKit.Primitive(PrimitiveType.Cube, "Eye" + ei, head);
                eye.localPosition = new Vector3(ei == 0 ? -0.14f : 0.14f, 0.05f, 0.45f);
                eye.localScale = new Vector3(0.11f, 0.032f, 0.04f);
                eye.GetComponent<Renderer>().sharedMaterial = eyeSlitMat;
            }

            // 黒い帽子（つば＋クラウン＋銀帯）
            var hat = new GameObject("BlackHat").transform;
            hat.SetParent(head, false);
            hat.localPosition = new Vector3(0f, 0.46f, 0f);
            var brim = ToyKit.Primitive(PrimitiveType.Cylinder, "Brim", hat);
            brim.localScale = new Vector3(1.28f, 0.03f, 1.28f);
            brim.GetComponent<Renderer>().sharedMaterial = hatMat;
            var crown = ToyKit.Primitive(PrimitiveType.Cylinder, "Crown", hat);
            crown.localPosition = new Vector3(0f, 0.22f, 0f);
            crown.localScale = new Vector3(0.76f, 0.22f, 0.76f);
            crown.GetComponent<Renderer>().sharedMaterial = hatMat;
            var hatBand = ToyKit.Primitive(PrimitiveType.Cylinder, "Band", hat);
            hatBand.localPosition = new Vector3(0f, 0.08f, 0f);
            hatBand.localScale = new Vector3(0.78f, 0.04f, 0.78f);
            hatBand.GetComponent<Renderer>().sharedMaterial = hatBandMat;

            // 胸の王冠エンブレム（ゴールド）
            var emblem = new GameObject("CrownEmblem").transform;
            emblem.SetParent(messenger, false);
            emblem.localPosition = new Vector3(0f, 0.78f, 0.50f);
            var embBase = ToyKit.Primitive(PrimitiveType.Cube, "Base", emblem);
            embBase.localScale = new Vector3(0.24f, 0.05f, 0.035f);
            embBase.GetComponent<Renderer>().sharedMaterial = crownGoldMat;
            for (int ci = -1; ci <= 1; ci++)
            {
                var prong = ToyKit.Primitive(PrimitiveType.Cube, "Prong" + (ci + 1), emblem);
                prong.localPosition = new Vector3(ci * 0.085f, ci == 0 ? 0.065f : 0.05f, 0f);
                prong.localScale = new Vector3(0.045f, ci == 0 ? 0.095f : 0.075f, 0.035f);
                prong.GetComponent<Renderer>().sharedMaterial = crownGoldMat;
            }

            // 黒い手と封筒＋赤い封蝋（正面へ差し出す構図）
            var hand = ToyKit.Primitive(PrimitiveType.Sphere, "HoldHand", messenger);
            hand.localPosition = new Vector3(0.18f, 0.62f, 0.52f);
            hand.localScale = new Vector3(0.16f, 0.14f, 0.16f);
            hand.GetComponent<Renderer>().sharedMaterial = blackBodyMat;
            var env = ToyKit.Primitive(PrimitiveType.Cube, "BlackEnvelope", messenger);
            env.localPosition = new Vector3(0.02f, 0.64f, 0.66f);
            env.localRotation = Quaternion.Euler(-22f, 12f, -4f);
            env.localScale = new Vector3(0.46f, 0.30f, 0.036f);
            env.GetComponent<Renderer>().sharedMaterial = envelopeMat;
            var seal = ToyKit.Primitive(PrimitiveType.Cylinder, "WaxSeal", env);
            seal.localPosition = new Vector3(0f, 0f, 0.58f);
            seal.localRotation = Quaternion.Euler(90f, 0f, 0f);
            seal.localScale = new Vector3(0.18f, 0.42f, 0.26f);
            seal.GetComponent<Renderer>().sharedMaterial = sealMat;

            m_messengerLookAt = messenger.gameObject.AddComponent<StoryCharacterLookAt>();
            m_messengerLookAt.Initialize(messenger, head, messenger.localPosition, messenger.localRotation, 0.7f, true);

            return messenger;
        }

        //========================================
        // 部員
        //========================================

        Member AddMember(Vector3 pos, float yaw, Color color, float scale, bool happy,
                         Transform parent = null, string id = null,
                         Dictionary<string, Member> registry = null)
        {
            var m = new Member { basePos = pos, phase = m_members.Count * 1.7f };
            var root = new GameObject("Member").transform;
            root.SetParent(parent != null ? parent : m_root, false);
            root.localPosition = pos;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);

            var bodyMat = ToyKit.Lit(color, 0.4f);
            float bh = ToyKit.BlockH * scale;
            for (int i = 0; i < 2; i++)
            {
                var b = ToyKit.Primitive(PrimitiveType.Cylinder, "Body", root);
                b.localScale = new Vector3(ToyKit.BlockW * scale * 0.8f, bh * 0.49f, ToyKit.BlockD * scale * 0.8f);
                b.localPosition = new Vector3(0f, bh * (i + 0.5f), 0f);
                b.GetComponent<Renderer>().sharedMaterial = bodyMat;
            }

            var head = ToyKit.CreateHead();
            head.root.SetParent(root, false);
            head.root.localPosition = new Vector3(0f, bh * 2f + ToyKit.HeadR * scale, 0f);
            head.root.localScale = Vector3.one * scale;
            head.SetHappy(happy);

            m.root = root;
            m.head = head.root;
            m.baseRot = root.localRotation;
            var lookAt = root.gameObject.AddComponent<StoryCharacterLookAt>();
            lookAt.Initialize(root, head.root, pos, m.baseRot, m.phase, true);
            m.lookAt = lookAt;
            m_members.Add(m);
            if (!string.IsNullOrEmpty(id))
            {
                if (registry != null) registry[id] = m;
                else m_venueMembers[id] = m;
            }
            return m;
        }

        void BuildMembers()
        {
            // 差し替え前の古い会話用だるま（戻せるように削除せず非表示で残す）
            AddLegacyRoomMember(new Vector3(-1.9f, 0f, 0.05f), 14f, new Color(0.95f, 0.78f, 0.18f), 0.92f, true);
            AddLegacyRoomMember(new Vector3(1.4f, 0f, 0.35f), -14f, new Color(0.28f, 0.62f, 0.32f), 0.92f, false);
            AddLegacyRoomMember(new Vector3(-0.2f, 0f, 2.45f), 2f, new Color(0.85f, 0.22f, 0.18f), 0.95f, true);
            AddLegacyRoomMember(new Vector3(2.9f, 0f, 2.25f), -10f, new Color(0.2f, 0.42f, 0.85f), 0.95f, false);

            // 部室の4人（本編と同じ見た目のだるま・積み木・ハンマー。+Z が正面）
            if (IsPrologueChapter)
            {
                // 序章：机を挟んで奥にあつだる・ちえだる・だるクールを扇状（内向き15〜30°）、手前にだるげんき（先輩側向き）を配置
                AddGameRoomMember("kidaru", new Vector3(-0.45f, 0f, -0.35f), 14f, Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f));
                AddGameRoomMember("midaru", new Vector3(-1.95f, 0f, 2.25f), 152f, Nakahira.TumikiColor.Green, new Color(0.28f, 0.62f, 0.32f));
                AddGameRoomMember("akadaru", new Vector3(0.05f, 0f, 2.65f), 186f, Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f));
                AddGameRoomMember("aodaru", new Vector3(2.10f, 0f, 2.25f), 208f, Nakahira.TumikiColor.Blue, new Color(0.2f, 0.42f, 0.85f));
            }
            else if (IsNightRoomChapter)
            {
                // 第3章（準決勝前夜）：机を挟んで奥にあつだる1人、手前に仲間3人が向き合う対面配置。
                // 机上の「父の古い槌」を際立たせ、通常ハンマーのめり込みを防ぐため手持ちハンマーは外す。
                AddGameRoomMember("akadaru", new Vector3(0.00f, 0f, 2.75f), 180f, Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f), false);
                AddGameRoomMember("aodaru", new Vector3(-2.05f, 0f, -0.15f), 35f, Nakahira.TumikiColor.Blue, new Color(0.2f, 0.42f, 0.85f), false);
                AddGameRoomMember("midaru", new Vector3(0.05f, 0f, -0.55f), 0f, Nakahira.TumikiColor.Green, new Color(0.28f, 0.62f, 0.32f), false);
                AddGameRoomMember("kidaru", new Vector3(2.10f, 0f, -0.10f), -35f, Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f), false);
            }
            else
            {
                AddGameRoomMember("kidaru", new Vector3(-1.9f, 0f, 0.05f), 194f, Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f));
                AddGameRoomMember("midaru", new Vector3(1.4f, 0f, 0.35f), 166f, Nakahira.TumikiColor.Green, new Color(0.28f, 0.62f, 0.32f));
                AddGameRoomMember("akadaru", new Vector3(-0.2f, 0f, 2.45f), 182f, Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f));
                AddGameRoomMember("aodaru", new Vector3(2.9f, 0f, 2.25f), 170f, Nakahira.TumikiColor.Blue, new Color(0.2f, 0.42f, 0.85f));
            }
        }

        void AddLegacyRoomMember(Vector3 pos, float yaw, Color color, float scale, bool happy)
        {
            var m = AddMember(pos, yaw, color, scale, happy, m_root, null, m_roomMembers);
            m_members.Remove(m);
            m_legacyRoomMembers.Add(m);
            if (m.root != null)
            {
                m.root.name = "Member_Legacy";
                m.root.gameObject.SetActive(false);
            }
        }

        int GetMemberStackCount(string id)
        {
            var settings = StorySettings.Instance;
            if (settings != null) return settings.GetRoomMemberStackCount(id, 3);
            if (m_roomMemberStacks != null)
            {
                foreach (var c in m_roomMemberStacks)
                {
                    if (c.id == id) return Mathf.Max(0, c.stackCount);
                }
            }
            return 3;
        }

        static CharacterData FindCharacterData(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            var modelSettings = GameModelSettings.Current;
            var roster = modelSettings != null ? modelSettings.roster : null;
            if (roster == null)
            {
                var ach = Yurube.Achievements.AchievementSettings.Instance;
                roster = ach != null ? ach.Roster : null;
            }
            if (roster == null || roster.characters == null) return null;
            foreach (var c in roster.characters)
            {
                if (c != null && c.id == id) return c;
            }
            return null;
        }

        static readonly Bounds s_unitBounds = new Bounds(Vector3.zero, Vector3.one);

        // 本編のだるまの見た目（頭・積み木・ハンマー）だけを、物理・AI・操作・ゲージなしで生成する
        Member AddGameRoomMember(string id, Vector3 pos, float yaw, Nakahira.TumikiColor tumikiColor, Color fallbackColor, bool withHammer = true)
        {
            var m = AddGameVisualMember(id, pos, yaw, tumikiColor, fallbackColor, m_root, GetMemberStackCount(id), withHammer);
            m_roomMembers[id] = m;
            return m;
        }

        // ゲーム本編（GameModelSwapper）と同じ仕様・見た目の積み木1個を作る
        Transform CreateMatchStyleBlock(string name, Transform parent, Vector3 localPos, Nakahira.TumikiColor tumikiColor, Color ownerColor)
        {
            var b = new GameObject(name);
            b.transform.SetParent(parent, false);
            b.transform.localPosition = localPos;
            b.transform.localScale = new Vector3(1f, 0.25f, 1f);
            var mf = b.AddComponent<MeshFilter>();
            var mr = b.AddComponent<MeshRenderer>();

            var gms = GameModelSettings.Current;
            var cylBounds = new Bounds(Vector3.zero, new Vector3(1f, 2f, 1f));
            Mesh fittedMesh = null;
            Material blockMat = null;

            if (gms != null && gms.UseWood)
            {
                fittedMesh = GameModelSettings.Fit(gms.woodMesh, cylBounds, false, 0f);
                blockMat = gms.woodMaterial;
                if (fittedMesh != null && blockMat != null)
                {
                    mf.sharedMesh = fittedMesh;
                    mr.sharedMaterial = blockMat;
                    var mpb = new MaterialPropertyBlock();
                    mpb.SetColor("_BaseColor", gms.WoodTintFor(ownerColor));
                    mr.SetPropertyBlock(mpb, 0);
                    return b.transform;
                }
            }

            if (gms != null && gms.UseTsumiki)
            {
                fittedMesh = GameModelSettings.Fit(gms.tsumikiMesh, cylBounds, false, 0f);
                blockMat = gms.TsumikiMaterial(tumikiColor);
            }
            if (blockMat == null) blockMat = ToyKit.Lit(ownerColor, 0.4f);

            if (fittedMesh != null)
            {
                mf.sharedMesh = fittedMesh;
            }
            else
            {
                var tempCyl = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                mf.sharedMesh = tempCyl.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tempCyl);
            }
            mr.sharedMaterial = blockMat;
            return b.transform;
        }

        Member AddGameVisualMember(string id, Vector3 pos, float yaw, Nakahira.TumikiColor tumikiColor, Color fallbackColor,
                                   Transform parent, int stackCount, bool withHammer,
                                   DarumaColor darumaColor = DarumaColor.Wood, bool withHachimaki = false)
        {
            var m = new Member { basePos = pos, phase = m_members.Count * 1.7f };
            var root = new GameObject("Member_" + id).transform;
            root.SetParent(parent != null ? parent : m_root, false);
            root.localPosition = pos;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);

            var visual = new GameObject("Visual").transform;
            visual.SetParent(root, false);
            var stackRoot = new GameObject("Stack").transform;
            stackRoot.SetParent(visual, false);

            var gms = GameModelSettings.Current;
            var data = FindCharacterData(id);
            stackCount = Mathf.Max(0, stackCount);

            // 積み木（本編と同じサイズ・仕様：高さ 0.5m、幅・奥行 1.0m）
            for (int i = 0; i < stackCount; i++)
            {
                CreateMatchStyleBlock("Block_" + i, stackRoot,
                    new Vector3(0f, Nakahira.TumikiBlock.kHeight * (i + 0.5f), 0f),
                    tumikiColor, fallbackColor);
            }

            // 頭（本編の Head と同じ位置・サイズ：y = stackCount * 0.5 + 0.45, scale = 0.9）
            var head = new GameObject("Head").transform;
            head.SetParent(visual, false);
            head.localPosition = new Vector3(0f, stackCount * Nakahira.TumikiBlock.kHeight + 0.45f, 0f);
            head.localScale = Vector3.one * 0.9f;
            var headMf = head.gameObject.AddComponent<MeshFilter>();
            var headMr = head.gameObject.AddComponent<MeshRenderer>();

            bool headSwapped = false;
            GameObject modelObj = data != null ? data.ModelFor(darumaColor) : null;
            if (gms != null && modelObj != null && GameModelSettings.MeshOf(modelObj, out var headMesh, out var headMat))
            {
                var fittedHead = GameModelSettings.Fit(headMesh, s_unitBounds, true, gms.headYaw);
                if (fittedHead != null)
                {
                    headMf.sharedMesh = fittedHead;
                    headMr.sharedMaterial = headMat != null ? headMat : ToyKit.Lit(fallbackColor, 0.5f);
                    var whiteMpb = new MaterialPropertyBlock();
                    whiteMpb.SetColor("_BaseColor", Color.white);
                    headMr.SetPropertyBlock(whiteMpb, 0);
                    headSwapped = true;

                    // 装飾（マント・鉢巻など）があれば見た目だけ装着する
                    var extras = new List<GameObject>();
                    if (data.extraModels != null) extras.AddRange(data.extraModels);
                    if (withHachimaki)
                    {
                        var bandColor = darumaColor == DarumaColor.Wood ? DarumaColor.White : darumaColor;
                        var band = GameModelSettings.HachimakiFor(bandColor);
                        if (band != null) extras.Add(band);
                    }
                    if (extras.Count > 0
                        && GameModelSettings.FitTransform(headMesh, s_unitBounds, gms.headYaw, out var extraRot, out float extraScale, out var extraOffset))
                    {
                        foreach (var extra in extras)
                        {
                            if (extra == null) continue;
                            var ex = Instantiate(extra, head, false);
                            ex.name = "Extra_" + extra.name;
                            ex.transform.localRotation = extraRot;
                            ex.transform.localScale = Vector3.one * extraScale;
                            ex.transform.localPosition = extraOffset;
                            foreach (var smr in ex.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                                smr.updateWhenOffscreen = true;
                        }
                    }
                }
            }
            if (!headSwapped)
            {
                var tempSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                headMf.sharedMesh = tempSphere.GetComponent<MeshFilter>().sharedMesh;
                Destroy(tempSphere);
                headMr.sharedMaterial = ToyKit.Lit(fallbackColor, 0.5f);
            }

            // ハンマー（本編の HammerPivot と同じ位置・サイズ・weaponReach倍率）
            Transform hammerPivot = null;
            GameObject hammerSrc = withHammer
                ? (data != null ? (data.HammerFor(darumaColor) ?? GameModelSettings.HammerModel) : GameModelSettings.HammerModel)
                : null;
            if (hammerSrc != null)
            {
                var pivot = new GameObject("HammerPivot").transform;
                pivot.SetParent(root, false);
                pivot.localPosition = new Vector3(0.6f, 0.6f, 0f);
                pivot.localRotation = Quaternion.Euler(-30f, 0f, 0f);
                hammerPivot = pivot;
                var hammerModel = ToyKit.CreateHammerModel("HammerModelHead", hammerSrc);
                if (hammerModel != null)
                {
                    hammerModel.name = "HammerModel";
                    hammerModel.SetParent(pivot, false);
                    hammerModel.localRotation = Quaternion.Euler(0f, 0f, 90f);
                    float scale = 1.2f / ToyKit.HammerLength;
                    float reach = data != null ? Mathf.Max(0.5f, data.weaponReach) : 1f;
                    if (!Mathf.Approximately(reach, 1f) && GameModelSettings.MeshOf(hammerSrc, out var wMesh, out _))
                    {
                        float normalTop = GameModelSettings.MeshOf(GameModelSettings.HammerModel, out var hMesh, out _)
                            ? hMesh.bounds.max.y : ToyKit.HammerLength + 0.3f;
                        scale *= reach * normalTop / Mathf.Max(wMesh.bounds.max.y, 0.01f);
                    }
                    hammerModel.localScale = Vector3.one * scale;
                }
            }

            m.root = root;
            m.head = head;
            m.baseRot = root.localRotation;
            var lookAt = root.gameObject.AddComponent<StoryCharacterLookAt>();
            lookAt.Initialize(root, head, pos, m.baseRot, m.phase, true);
            if (hammerPivot != null) lookAt.SetHammerPivot(hammerPivot);
            m.lookAt = lookAt;
            var face = root.gameObject.AddComponent<StoryFaceController>();
            face.Initialize(id, headMr);
            m.face = face;
            if (id == "akadaru" && parent == m_root) m_akadaruHeadRenderer = headMr;
            m_members.Add(m);
            return m;
        }

        //========================================
        // 会話ショットの登録・切り替え（Transform 参照）
        //========================================

        Transform RoomMemberTransform(string id)
        {
            var m = RoomMember(id);
            return m != null ? m.root : m_root;
        }

        void RegisterShot(ShotDefinition def)
        {
            if (def == null || string.IsNullOrEmpty(def.id)) return;
            m_shots[def.id] = def;
            m_shotList.Add(def);
        }

        void RegisterRoomShots()
        {
            m_shots.Clear();
            m_shotList.Clear();

            // S_ROOM_WIDE：4人が並ぶ全景（序章は机を挟んだ対面配置を斜め前から頭上余白つきで撮る）
            RegisterShot(new ShotDefinition
            {
                id = "S_ROOM_WIDE",
                target = m_root,
                positionOffset = IsPrologueChapter ? new Vector3(3.15f, 2.42f, -2.85f) : new Vector3(0.1f, 2.15f, -5.0f),
                lookOffset = IsPrologueChapter ? new Vector3(-0.15f, 1.42f, 1.35f) : new Vector3(0f, 0.85f, 2.2f),
                fov = IsPrologueChapter ? 45f : 44f,
                sway = true,
                memberVisibility = 1,
            });

            // S_2SHOT_KIDARU：あつだる肩越しにだるげんき＆机のおにぎりを見る斜め2人ショット
            RegisterShot(new ShotDefinition
            {
                id = "S_2SHOT_KIDARU",
                target = m_root,
                positionOffset = new Vector3(1.52f, 2.38f, 4.35f),
                lookOffset = new Vector3(-0.55f, 1.46f, 0.35f),
                fov = 42f,
                memberVisibility = 1,
            });

            // S_2SHOT_AKA：だるげんき肩越しにあつだる＆先輩たちを見る斜め2人ショット
            RegisterShot(new ShotDefinition
            {
                id = "S_2SHOT_AKA",
                target = m_root,
                positionOffset = new Vector3(-1.68f, 2.38f, -1.78f),
                lookOffset = new Vector3(-0.02f, 1.56f, 2.25f),
                fov = 40f,
                memberVisibility = 1,
            });

            // S_2SHOT_MESSENGER_AKA：使者肩越しにあつだるを見る斜め2人ショット
            RegisterShot(new ShotDefinition
            {
                id = "S_2SHOT_MESSENGER_AKA",
                target = m_root,
                positionOffset = new Vector3(5.35f, 2.24f, -3.35f),
                lookOffset = new Vector3(1.15f, 1.50f, 1.85f),
                fov = 44f,
                memberVisibility = 1,
            });

            // S_WHITEBOARD：ホワイトボードのアップ（導入カットの位置をホワイトボード基準で流用）
            RegisterShot(new ShotDefinition
            {
                id = "S_WHITEBOARD",
                target = m_whiteboard != null ? m_whiteboard : m_root,
                positionOffset = new Vector3(3.43f, -0.35f, 1.5f),
                lookOffset = new Vector3(0.13f, -0.35f, 0.1f),
                fov = 38f,
                memberVisibility = 1,
            });

            // S_KIDARU：だるげんきのバストアップ（入口側。+Z 正面から撮る・上部余白を確保）
            RegisterShot(new ShotDefinition
            {
                id = "S_KIDARU",
                target = RoomMemberTransform("kidaru"),
                useTargetRotation = true,
                positionOffset = new Vector3(0f, 2.02f, 3.25f),
                lookOffset = new Vector3(0f, 1.55f, 0f),
                fov = 41f,
                memberVisibility = 1,
            });

            // S_KIDARU_ONIGIRI：だるげんきと机の上のおにぎりを同時に収めるカット
            RegisterShot(new ShotDefinition
            {
                id = "S_KIDARU_ONIGIRI",
                target = m_root,
                positionOffset = new Vector3(-0.45f, 1.82f, -3.15f),
                lookOffset = new Vector3(-1.45f, 1.28f, 0.55f),
                fov = 44f,
                memberVisibility = 1,
            });

            // S_AKA：あつだるのバストアップ（+Z 正面から撮る・上部余白を確保）
            RegisterShot(new ShotDefinition
            {
                id = "S_AKA",
                target = RoomMemberTransform("akadaru"),
                useTargetRotation = true,
                positionOffset = new Vector3(0f, 2.02f, 3.25f),
                lookOffset = new Vector3(0f, 1.55f, 0f),
                fov = 41f,
                memberVisibility = 1,
            });

            // S_AO：だるクールのバストアップ（+Z 正面から撮る・上部余白を確保）
            RegisterShot(new ShotDefinition
            {
                id = "S_AO",
                target = RoomMemberTransform("aodaru"),
                useTargetRotation = true,
                positionOffset = new Vector3(0f, 2.02f, 3.25f),
                lookOffset = new Vector3(0f, 1.55f, 0f),
                fov = 41f,
                memberVisibility = 1,
            });

            // S_MI：ちえだるのバストアップ（+Z 正面から撮る・上部余白を確保）
            RegisterShot(new ShotDefinition
            {
                id = "S_MI",
                target = RoomMemberTransform("midaru"),
                useTargetRotation = true,
                positionOffset = new Vector3(0f, 2.02f, 3.25f),
                lookOffset = new Vector3(0f, 1.55f, 0f),
                fov = 41f,
                memberVisibility = 1,
            });

            // S_WALL_PAPER：壁の「全国制覇！」の殴り書きの紙
            RegisterShot(new ShotDefinition
            {
                id = "S_WALL_PAPER",
                target = m_wallPaper != null ? m_wallPaper : m_root,
                positionOffset = new Vector3(0.15f, -0.10f, -2.85f),
                lookOffset = new Vector3(0f, -0.05f, 0f),
                fov = 38f,
                memberVisibility = 1,
            });

            // S_OLD_HAMMER：机の上の年季の入った古い槌（布巻き・傷を寄りで映す）
            RegisterShot(new ShotDefinition
            {
                id = "S_OLD_HAMMER",
                target = m_oldHammer != null ? m_oldHammer : m_root,
                positionOffset = new Vector3(-0.72f, 0.52f, -1.08f),
                lookOffset = new Vector3(-0.08f, 0.02f, 0.0f),
                fov = 31f,
                memberVisibility = 1,
            });

            // S_OLD_HAMMER_PAN：机の上の古い槌へ緩やかに横パン＋寄るシリアスショット
            RegisterShot(new ShotDefinition
            {
                id = "S_OLD_HAMMER_PAN",
                target = m_oldHammer != null ? m_oldHammer : m_root,
                positionOffset = new Vector3(-0.78f, 0.56f, -1.18f),
                lookOffset = new Vector3(-0.06f, 0.02f, 0.0f),
                fov = 31f,
                memberVisibility = 1,
            });

            // S_NIGHT_WINDOW：夜の窓と夜空を見上げるシリアスショット（表情差分未対応キャラの笑顔を隠す用）
            RegisterShot(new ShotDefinition
            {
                id = "S_NIGHT_WINDOW",
                target = m_root,
                positionOffset = new Vector3(-0.35f, 2.15f, -0.35f),
                lookOffset = new Vector3(1.85f, 2.85f, 4.86f),
                fov = 38f,
                sway = true,
                memberVisibility = 1,
            });

            // S_AKA_BACK：あつだるの背中越しに机上の古い槌・部室を望むシリアスショット
            RegisterShot(new ShotDefinition
            {
                id = "S_AKA_BACK",
                target = m_root,
                positionOffset = new Vector3(-0.85f, 2.08f, 4.05f),
                lookOffset = new Vector3(0.05f, 1.32f, 1.25f),
                fov = 40f,
                sway = true,
                memberVisibility = 1,
            });

            // ---- 第3章（準決勝前夜・夜の部室対面配置）専用ショット（すべて固定座標で遮蔽・めり込みゼロ） ----
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_WIDE",
                target = m_root,
                positionOffset = new Vector3(-3.85f, 2.48f, -1.95f),
                lookOffset = new Vector3(0.15f, 1.38f, 1.15f),
                fov = 46f,
                sway = true,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_WINDOW",
                target = m_root,
                positionOffset = new Vector3(1.65f, 2.78f, 1.15f),
                lookOffset = new Vector3(1.90f, 2.92f, 4.86f),
                fov = 38f,
                sway = true,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_HAMMER",
                target = m_root,
                positionOffset = OldHammerBaseLocalPos + new Vector3(-0.72f, 0.54f, -1.14f),
                lookOffset = OldHammerBaseLocalPos + new Vector3(-0.04f, 0.02f, 0.0f),
                fov = 30f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_AKA",
                target = m_root,
                positionOffset = new Vector3(0.45f, 2.02f, 0.35f),
                lookOffset = new Vector3(0.00f, 1.62f, 2.75f),
                fov = 39f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_AO",
                target = m_root,
                positionOffset = new Vector3(-0.65f, 2.02f, 1.75f),
                lookOffset = new Vector3(-2.05f, 1.62f, -0.15f),
                fov = 39f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_MI",
                target = m_root,
                positionOffset = new Vector3(-0.42f, 2.02f, 1.78f),
                lookOffset = new Vector3(0.05f, 1.62f, -0.55f),
                fov = 39f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_KIDARU",
                target = m_root,
                positionOffset = new Vector3(0.72f, 2.02f, 1.80f),
                lookOffset = new Vector3(2.10f, 1.62f, -0.10f),
                fov = 39f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_TEAM3",
                target = m_root,
                positionOffset = new Vector3(1.95f, 2.26f, 3.55f),
                lookOffset = new Vector3(-0.20f, 1.52f, -0.15f),
                fov = 46f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_CH3_NIGHT_AKA_BACK",
                target = m_root,
                positionOffset = new Vector3(-1.55f, 2.24f, 3.85f),
                lookOffset = new Vector3(0.25f, 1.48f, 0.05f),
                fov = 46f,
                sway = true,
                memberVisibility = 1,
            });

            // S_MESSENGER：ドア枠の逆光の中に立ち、黒い封筒を差し出す使者（手前キャラ非表示で視界を確保）
            RegisterShot(new ShotDefinition
            {
                id = "S_MESSENGER",
                target = m_messenger != null ? m_messenger : m_root,
                useTargetRotation = true,
                positionOffset = new Vector3(-0.35f, 1.48f, 2.75f),
                lookOffset = new Vector3(0.05f, 1.12f, 0.10f),
                fov = 39f,
                memberVisibility = -1,
            });

            // S_DOLL_FAR：窓際の人形（引き気味。0.8秒程度のブレンドで寄る）
            RegisterShot(new ShotDefinition
            {
                id = "S_DOLL_FAR",
                target = m_doll != null ? m_doll : m_root,
                positionOffset = new Vector3(-1.35f, 0.35f, -2.6f),
                lookOffset = new Vector3(-0.2f, -0.22f, 0f),
                fov = 36f,
                blend = true,
                memberVisibility = 0,
            });

            // S_DOLL_EYE：人形の片目のアップ（導入カットの位置を人形基準で流用）
            RegisterShot(new ShotDefinition
            {
                id = "S_DOLL_EYE",
                target = m_doll != null ? m_doll : m_root,
                positionOffset = new Vector3(0f, 0.10f, -0.95f),
                lookOffset = new Vector3(0f, -0.08f, 0f),
                fov = 28f,
                memberVisibility = 0,
            });

            // S_EMPTY_ROOM：キャラクター非表示の部室（序章では夕暮れの古い槌と床に伸びる長い影を見せる）
            RegisterShot(new ShotDefinition
            {
                id = "S_EMPTY_ROOM",
                target = m_root,
                positionOffset = new Vector3(-1.45f, 1.72f, -3.15f),
                lookOffset = new Vector3(0.08f, 0.42f, 1.05f),
                fov = 44f,
                sway = true,
                memberVisibility = -1,
            });
        }

        void SetRoomMembersVisible(bool visible)
        {
            foreach (var kv in m_roomMembers)
            {
                if (kv.Value != null && kv.Value.root != null)
                    kv.Value.root.gameObject.SetActive(visible);
            }
        }

        void EvaluateShot(ShotDefinition def, float lt, out Vector3 pos, out Vector3 look)
        {
            Transform t = def.target != null ? def.target : m_root;
            Vector3 anchor = t != null ? t.position : SetOrigin;
            // 部員の呼吸アニメでカメラ自体が上下に揺れないよう、部室直下のキャラは床の高さを基準にする
            if (m_root != null && t != null && t != m_root && t.parent == m_root && def.useTargetRotation)
                anchor.y = m_root.position.y;

            if (def.useTargetRotation && t != null)
            {
                Vector3 fwd = t.forward;
                fwd.y = 0f;
                if (fwd.sqrMagnitude < 0.0001f) fwd = Vector3.forward;
                fwd.Normalize();
                Quaternion rot = Quaternion.LookRotation(fwd, Vector3.up);
                pos = anchor + rot * def.positionOffset;
                look = anchor + rot * def.lookOffset;
            }
            else
            {
                pos = anchor + def.positionOffset;
                look = anchor + def.lookOffset;
            }

            if (def.sway)
            {
                pos += new Vector3(0.09f * Mathf.Sin(lt * 0.11f), 0f, 0.05f * Mathf.Sin(lt * 0.07f));
            }
            if (def.id == "S_OLD_HAMMER_PAN" || def.id == "S_CH3_NIGHT_HAMMER")
            {
                float panU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / 4.2f));
                pos += new Vector3(0.20f * panU, -0.05f * panU, 0.16f * panU);
            }

            // 壁の外へ出ないように部室内に収める（会場セット・ステージでは制限しない）
            if (!m_arenaMode && m_root != null && (def.target == null || def.target == m_root || def.target.IsChildOf(m_root)))
            {
                Vector3 local = pos - m_root.position;
                local.x = Mathf.Clamp(local.x, -5.4f, 5.4f);
                local.z = Mathf.Clamp(local.z, -4.65f, 4.4f);
                pos = m_root.position + local;
            }
        }

        void ApplyShotDefinition(ShotDefinition def, float blendSeconds = 0f)
        {
            if (def == null) return;
            m_currentShotId = def.id;

            if (m_ch4SetRoot != null && def.target == m_ch4SetRoot)
            {
                UseCh4SetCamera();
            }
            else if (m_finalEndRoot != null && def.target == m_finalEndRoot)
            {
                UseArenaCamera();
                if (!string.IsNullOrEmpty(def.id) && def.id.StartsWith("S_FINAL_") && m_camera != null)
                    m_camera.backgroundColor = new Color(0.24f, 0.14f, 0.16f);
            }
            else if (m_ch4FinalMode)
            {
                UseCh4SetCamera();
            }
            else if (!m_arenaMode)
            {
                if (def.memberVisibility > 0) SetRoomMembersVisible(true);
                else if (def.memberVisibility < 0) SetRoomMembersVisible(false);
                UseRoomCamera();
            }
            else
            {
                UseArenaCamera();
            }

            if (blendSeconds > 0.01f && m_camera != null && m_camPos != null && m_camLook != null)
            {
                float curLt = m_time - m_shotStart;
                Vector3 fromPos = m_camPos(curLt);
                Vector3 fromLook = m_camLook(curLt);
                m_blendFromFov = m_camera.fieldOfView;
                m_blendDuration = blendSeconds;

                SetShot(
                    lt =>
                    {
                        EvaluateShot(def, lt, out var toPos, out _);
                        float u = m_blendDuration > 0.01f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / m_blendDuration)) : 1f;
                        return Vector3.Lerp(fromPos, toPos, u);
                    },
                    lt =>
                    {
                        EvaluateShot(def, lt, out _, out var toLook);
                        float u = m_blendDuration > 0.01f ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / m_blendDuration)) : 1f;
                        return Vector3.Lerp(fromLook, toLook, u);
                    },
                    def.fov);
            }
            else
            {
                m_blendDuration = 0f;
                SetShot(
                    lt => { EvaluateShot(def, lt, out var p, out _); return p; },
                    lt => { EvaluateShot(def, lt, out _, out var l); return l; },
                    def.fov);
            }
        }

        // ショットIDでカメラを切り替える。空なら直前のショットを維持、未登録なら警告を出して維持する
        public void ApplyConversationShot(string shotId)
        {
            if (string.IsNullOrEmpty(shotId)) return;
            if (!m_shots.TryGetValue(shotId, out var def) || def == null)
            {
                Debug.LogWarning("[Story] 未登録のショットIDです: " + shotId);
                return;
            }

            StopEmptyRoomSequence();
            StopTouchOldHammer(false);

            if (!m_arenaMode && !m_ch4FinalMode && !m_finalMode)
            {
                bool showMessenger = shotId == "S_MESSENGER" || shotId == "S_2SHOT_MESSENGER_AKA";
                if (m_doll != null)
                    m_doll.gameObject.SetActive(!ShouldHideDoll);
                if (m_messenger != null)
                    m_messenger.gameObject.SetActive(showMessenger);
                if (m_doorLight != null)
                    m_doorLight.enabled = showMessenger;
                if (m_longShadow != null)
                    m_longShadow.gameObject.SetActive(IsPrologueChapter && shotId == "S_EMPTY_ROOM");
                if (m_lowSunsetLight != null)
                    m_lowSunsetLight.enabled = IsPrologueChapter && m_sunset && !m_nightMood && shotId == "S_EMPTY_ROOM";
                SetDarkMood(IsPrologueChapter && shotId == "S_OLD_HAMMER");
            }
            else if (m_doll != null && ShouldHideDoll)
            {
                m_doll.gameObject.SetActive(false);
            }

            if (shotId == "S_EMPTY_ROOM")
            {
                ApplyShotDefinition(def, 0f);
                if (!IsPrologueChapter)
                    m_emptyRoomRoutine = StartCoroutine(EmptyRoomToDollRoutine());
                return;
            }

            float blend = def.blend ? Mathf.Max(0.05f, m_dollFarBlendSeconds) : 0f;
            ApplyShotDefinition(def, blend);
        }

        // S_EMPTY_ROOM：4人を非表示にした部室を見せ、表示中に S_DOLL_FAR へ寄って人形を小さく揺らす
        IEnumerator EmptyRoomToDollRoutine()
        {
            float hold = Mathf.Max(0f, m_emptyRoomHoldSeconds);
            if (hold > 0f)
            {
                float until = m_time + hold;
                while (m_time < until) yield return null;
            }

            if (m_shots.TryGetValue("S_DOLL_FAR", out var dollFar) && dollFar != null)
            {
                float blend = Mathf.Max(0.05f, m_dollFarBlendSeconds);
                ApplyShotDefinition(dollFar, blend);
                // 人形へ寄り切るころに合わせて、カタ、と小さく揺らす
                float waitBeforeShake = blend * 0.65f;
                float shakeAt = m_time + waitBeforeShake;
                while (m_time < shakeAt) yield return null;
            }

            TriggerDollShake();
            m_emptyRoomRoutine = null;
        }

        void StopEmptyRoomSequence()
        {
            if (m_emptyRoomRoutine != null)
            {
                StopCoroutine(m_emptyRoomRoutine);
                m_emptyRoomRoutine = null;
            }
        }

        void OnStoryEventPlayed(string eventId)
        {
            if (eventId != "doll_shake") return;
            // S_EMPTY_ROOM の行では EmptyRoomToDollRoutine 内で寄りに合わせて揺らすので重複させない
            if (m_emptyRoomRoutine != null) return;
            TriggerDollShake();
        }

        public void TriggerDollShake()
        {
            m_dollShakeStart = m_time;
            if (m_dollShakeSe != null) MenuSounds.Play(m_dollShakeSe, 0.8f);
        }

        //========================================
        // 全国大会会場（鳥居の前）のセット（第2章）
        //========================================

        // 部室・鳥居前シーン共通のおにぎり皿モデルを生成する
        static Transform CreateOnigiriPlate(Transform parent, Vector3 localPos)
        {
            var onigiriRoot = new GameObject("OnigiriPlate").transform;
            onigiriRoot.SetParent(parent, false);
            onigiriRoot.localPosition = localPos;
            var plate = ToyKit.Primitive(PrimitiveType.Cylinder, "Plate", onigiriRoot);
            plate.localScale = new Vector3(0.52f, 0.022f, 0.52f);
            plate.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.96f, 0.95f, 0.92f), 0.35f);
            var plateRim = ToyKit.Primitive(PrimitiveType.Cylinder, "PlateRim", onigiriRoot);
            plateRim.localPosition = new Vector3(0f, 0.012f, 0f);
            plateRim.localScale = new Vector3(0.54f, 0.008f, 0.54f);
            plateRim.GetComponent<Renderer>().sharedMaterial = ToyKit.Lit(new Color(0.75f, 0.80f, 0.86f), 0.25f);
            var riceMat = ToyKit.Lit(new Color(0.98f, 0.97f, 0.93f), 0.10f);
            var noriMat = ToyKit.Lit(new Color(0.06f, 0.11f, 0.07f), 0.08f);
            for (int oi = 0; oi < 2; oi++)
            {
                var oni = new GameObject("Onigiri" + oi).transform;
                oni.SetParent(onigiriRoot, false);
                oni.localPosition = new Vector3(oi == 0 ? -0.10f : 0.11f, 0.08f, oi == 0 ? 0.04f : -0.05f);
                oni.localRotation = Quaternion.Euler(0f, oi == 0 ? 18f : -28f, 0f);
                var rice = ToyKit.Primitive(PrimitiveType.Sphere, "Rice", oni);
                rice.localScale = new Vector3(0.19f, 0.18f, 0.13f);
                rice.GetComponent<Renderer>().sharedMaterial = riceMat;
                var nori = ToyKit.Primitive(PrimitiveType.Cube, "Nori", oni);
                nori.localPosition = new Vector3(0f, -0.042f, 0f);
                nori.localScale = new Vector3(0.14f, 0.09f, 0.135f);
                nori.GetComponent<Renderer>().sharedMaterial = noriMat;
            }
            return onigiriRoot;
        }

        Transform VenueBox(string name, Vector3 pos, Vector3 size, Material mat, Transform parent = null)
        {
            var t = ToyKit.Primitive(PrimitiveType.Cube, name, parent != null ? parent : m_venueRoot);
            t.localPosition = pos;
            t.localScale = size;
            t.GetComponent<Renderer>().sharedMaterial = mat;
            return t;
        }

        // 石畳＋砂利調のタイル可能な床テクスチャをプロシージャル生成（接地感と影の受けを改善）
        static Texture2D CreateCobbleGravelTexture()
        {
            const int size = 256;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true)
            {
                name = "VenueCobbleGravelTex",
                wrapMode = TextureWrapMode.Repeat,
                filterMode = FilterMode.Bilinear,
            };
            var px = new Color[size * size];
            var rng = new System.Random(20261215);
            const int cols = 8;
            const int rows = 8;
            float cellW = size / (float)cols;
            float cellH = size / (float)rows;
            var stoneShade = new float[cols * rows];
            for (int i = 0; i < stoneShade.Length; i++)
                stoneShade[i] = 0.88f + (float)rng.NextDouble() * 0.20f;

            for (int y = 0; y < size; y++)
            {
                int r = Mathf.Min(rows - 1, (int)(y / cellH));
                float fy = (y - r * cellH) / cellH;
                float shiftX = (r % 2 == 0) ? 0f : cellW * 0.5f;
                for (int x = 0; x < size; x++)
                {
                    float sx = (x + shiftX) % size;
                    int c = Mathf.Min(cols - 1, (int)(sx / cellW));
                    float fx = (sx - c * cellW) / cellW;

                    bool mortar = fx < 0.06f || fx > 0.94f || fy < 0.07f || fy > 0.93f;
                    float grain = ((float)rng.NextDouble() - 0.5f) * 0.09f;
                    Color baseCol = mortar
                        ? new Color(0.42f, 0.39f, 0.34f, 1f)
                        : new Color(0.64f, 0.60f, 0.53f, 1f) * stoneShade[r * cols + c];
                    px[y * size + x] = new Color(
                        Mathf.Clamp01(baseCol.r + grain),
                        Mathf.Clamp01(baseCol.g + grain * 0.95f),
                        Mathf.Clamp01(baseCol.b + grain * 0.85f),
                        1f);
                }
            }
            tex.SetPixels(px);
            tex.Apply(true, false);
            return tex;
        }

        void BuildVenue()
        {
            if (m_venueBuilt) return;
            m_venueBuilt = true;

            m_venueRoot = new GameObject("StoryVenueSet").transform;
            m_venueRoot.position = VenueOrigin;

            // 石畳・砂利床（Lit マテリアルで影を受ける）
            m_venueGroundTex = CreateCobbleGravelTexture();
            var groundMat = ToyKit.Lit(Color.white, 0.14f);
            if (groundMat.HasProperty("_BaseMap"))
            {
                groundMat.SetTexture("_BaseMap", m_venueGroundTex);
                groundMat.SetTextureScale("_BaseMap", new Vector2(12f, 12f));
            }
            if (groundMat.HasProperty("_MainTex"))
            {
                groundMat.SetTexture("_MainTex", m_venueGroundTex);
                groundMat.SetTextureScale("_MainTex", new Vector2(12f, 12f));
            }

            var pathMat = ToyKit.Lit(new Color(0.74f, 0.70f, 0.63f), 0.16f);
            if (pathMat.HasProperty("_BaseMap"))
            {
                pathMat.SetTexture("_BaseMap", m_venueGroundTex);
                pathMat.SetTextureScale("_BaseMap", new Vector2(2.4f, 9f));
            }
            var redMat = ToyKit.Lit(new Color(0.76f, 0.14f, 0.10f), 0.28f);
            var redDarkMat = ToyKit.Lit(new Color(0.42f, 0.08f, 0.06f), 0.22f);
            var capBlackMat = ToyKit.Lit(new Color(0.14f, 0.13f, 0.14f), 0.30f);
            var stoneMat = ToyKit.Lit(new Color(0.54f, 0.52f, 0.48f), 0.16f);
            var woodLitMat = ToyKit.Lit(new Color(0.45f, 0.30f, 0.18f), 0.22f);
            var boardMat = ToyKit.Lit(new Color(0.95f, 0.93f, 0.86f), 0.10f);
            var arenaWallMat = ToyKit.Lit(new Color(0.32f, 0.34f, 0.40f), 0.14f);
            var arenaRoofMat = ToyKit.Lit(new Color(0.20f, 0.23f, 0.30f), 0.20f);
            var treeDarkMat = ToyKit.Lit(new Color(0.16f, 0.27f, 0.17f), 0.08f);
            var treeMidMat = ToyKit.Lit(new Color(0.22f, 0.35f, 0.21f), 0.08f);
            var bannerRedMat = ToyKit.Lit(new Color(0.84f, 0.20f, 0.16f), 0.12f);
            var bannerWhiteMat = ToyKit.Lit(new Color(0.94f, 0.92f, 0.86f), 0.12f);
            var bannerGoldMat = ToyKit.Lit(new Color(0.86f, 0.68f, 0.22f), 0.18f);

            // 広い石畳広場と中央参道
            VenueBox("VenueGround", new Vector3(0f, -0.10f, 4f), new Vector3(64f, 0.20f, 64f), groundMat);
            VenueBox("VenuePath", new Vector3(0f, 0.005f, 6f), new Vector3(5.6f, 0.02f, 26f), pathMat);
            VenueBox("PathCurbL", new Vector3(-2.92f, 0.04f, 6f), new Vector3(0.22f, 0.08f, 26f), stoneMat);
            VenueBox("PathCurbR", new Vector3( 2.92f, 0.04f, 6f), new Vector3(0.22f, 0.08f, 26f), stoneMat);

            // 空パネル（前後どちら向きでも背景切れが起きないよう奥＋左右も囲う）
            m_venueSky = TitleDressingKit.Quad(m_venueRoot, "VenueSky", V(0f, 11f, 34f), new Vector3(110f, 48f, 1f), m_skyDay);

            // 鳥居（奥 z=7.5：Lit＋笠木黒縁＋額束で立体感と落ち影を出す）
            const float tz = 7.5f;
            VenueBox("ToriiBaseL", new Vector3(-3.3f, 0.20f, tz), new Vector3(1.05f, 0.40f, 1.05f), stoneMat);
            VenueBox("ToriiBaseR", new Vector3( 3.3f, 0.20f, tz), new Vector3(1.05f, 0.40f, 1.05f), stoneMat);
            VenueBox("ToriiPillarL", new Vector3(-3.3f, 2.95f, tz), new Vector3(0.48f, 5.5f, 0.48f), redMat);
            VenueBox("ToriiPillarR", new Vector3( 3.3f, 2.95f, tz), new Vector3(0.48f, 5.5f, 0.48f), redMat);
            VenueBox("ToriiBeam", new Vector3(0f, 4.65f, tz), new Vector3(7.8f, 0.36f, 0.46f), redMat);
            VenueBox("ToriiTop", new Vector3(0f, 5.55f, tz), new Vector3(8.8f, 0.46f, 0.70f), redDarkMat);
            VenueBox("ToriiCap", new Vector3(0f, 5.84f, tz), new Vector3(9.3f, 0.16f, 0.80f), capBlackMat);
            VenueBox("ToriiStrut", new Vector3(0f, 5.10f, tz), new Vector3(0.32f, 0.56f, 0.36f), redMat);
            VenueBox("ToriiPlaque", new Vector3(0f, 5.10f, tz - 0.30f), new Vector3(1.15f, 0.88f, 0.10f), capBlackMat);

            // 背景遠景：Resources/Story/bg_torii_entrance が配置されていれば遠景パネルとして採用し、無ければ3D遠景プロップで埋める
            var bgTex = Resources.Load<Texture2D>("Story/bg_torii_entrance");
            if (bgTex != null)
            {
                var bgMat = Unlit(Color.white);
                if (bgMat.HasProperty("_BaseMap")) bgMat.SetTexture("_BaseMap", bgTex);
                if (bgMat.HasProperty("_MainTex")) bgMat.SetTexture("_MainTex", bgTex);
                TitleDressingKit.Quad(m_venueRoot, "VenueBgEntrance", V(0f, 7.2f, 22f), new Vector3(42f, 18f, 1f), bgMat);
            }
            else
            {
                // 大会会場シルエット（鳥居の奥に大屋根アリーナと左右スタンドを配置して地平線を隠す）
                VenueBox("ArenaMainBody", new Vector3(0f, 4.2f, 24.5f), new Vector3(26f, 8.4f, 6f), arenaWallMat);
                VenueBox("ArenaRoofLow", new Vector3(0f, 8.9f, 24.0f), new Vector3(29f, 1.3f, 7.5f), arenaRoofMat);
                VenueBox("ArenaRoofTop", new Vector3(0f, 10.2f, 24.5f), new Vector3(19f, 1.4f, 5.8f), capBlackMat);
                VenueBox("ArenaGateFrame", new Vector3(0f, 2.2f, 21.4f), new Vector3(7.4f, 4.4f, 0.4f), capBlackMat);
                VenueBox("ArenaStandL", new Vector3(-16.5f, 3.0f, 18.0f), new Vector3(11f, 6.0f, 10f), arenaWallMat);
                VenueBox("ArenaStandR", new Vector3( 16.5f, 3.0f, 18.0f), new Vector3(11f, 6.0f, 10f), arenaWallMat);
            }

            // 玉垣フェンス（参道の左右を囲み、密談横アングル・試合後アングルでも空間を締める）
            for (int side = -1; side <= 1; side += 2)
            {
                float fx = side * 6.8f;
                VenueBox("FenceRailTop_" + side, new Vector3(fx, 1.05f, 4.0f), new Vector3(0.14f, 0.14f, 24f), stoneMat);
                VenueBox("FenceRailMid_" + side, new Vector3(fx, 0.55f, 4.0f), new Vector3(0.12f, 0.12f, 24f), stoneMat);
                for (int p = -3; p <= 5; p++)
                {
                    VenueBox($"FencePost_{side}_{p}", new Vector3(fx, 0.65f, p * 2.8f), new Vector3(0.24f, 1.30f, 0.24f), stoneMat);
                }

                // 石灯籠（鳥居手前・奥）
                foreach (float lz in new[] { 4.2f, 11.2f })
                {
                    float lx = side * 4.55f;
                    VenueBox($"LanternBase_{side}_{lz}", new Vector3(lx, 0.22f, lz), new Vector3(0.70f, 0.44f, 0.70f), stoneMat);
                    VenueBox($"LanternPillar_{side}_{lz}", new Vector3(lx, 0.95f, lz), new Vector3(0.32f, 1.10f, 0.32f), stoneMat);
                    VenueBox($"LanternBox_{side}_{lz}", new Vector3(lx, 1.72f, lz), new Vector3(0.52f, 0.50f, 0.52f), boardMat);
                    VenueBox($"LanternRoof_{side}_{lz}", new Vector3(lx, 2.08f, lz), new Vector3(0.84f, 0.24f, 0.84f), stoneMat);
                }

                // 大会のぼり旗（参道沿いに紅白・金の旗を並べて全国大会の雰囲気を出す）
                float[] flagZs = { 2.0f, 9.6f, 13.8f };
                for (int fi = 0; fi < flagZs.Length; fi++)
                {
                    float bx = side * 5.65f;
                    float bz = flagZs[fi];
                    VenueBox($"FlagPole_{side}_{fi}", new Vector3(bx, 2.15f, bz), new Vector3(0.08f, 4.3f, 0.08f), woodLitMat);
                    VenueBox($"FlagArm_{side}_{fi}", new Vector3(bx - side * 0.42f, 4.15f, bz), new Vector3(0.88f, 0.06f, 0.06f), woodLitMat);
                    Material fMat = fi == 1 ? bannerGoldMat : ((fi + (side > 0 ? 1 : 0)) % 2 == 0 ? bannerRedMat : bannerWhiteMat);
                    VenueBox($"FlagCloth_{side}_{fi}", new Vector3(bx - side * 0.44f, 3.05f, bz), new Vector3(0.76f, 2.05f, 0.05f), fMat);
                }
            }

            // 木々シルエット（東西南北の外周を囲み、密談の南西向きカメラでも地平線の切れ目を隠す）
            Vector3[] treePositions =
            {
                new Vector3(-11.0f, 0f, 12.0f), new Vector3(-9.5f, 0f, 5.5f), new Vector3(-10.5f, 0f, -2.5f),
                new Vector3(-8.5f, 0f, -9.0f),  new Vector3(-3.0f, 0f, -11.5f), new Vector3(3.5f, 0f, -11.0f),
                new Vector3(10.5f, 0f, 12.5f),  new Vector3(9.5f, 0f, 5.0f),  new Vector3(10.5f, 0f, -3.5f),
                new Vector3(9.0f, 0f, -9.5f),   new Vector3(-14.0f, 0f, 16.0f), new Vector3(14.0f, 0f, 16.0f),
            };
            for (int ti = 0; ti < treePositions.Length; ti++)
            {
                var tp = treePositions[ti];
                float hScale = 0.85f + (ti % 3) * 0.28f;
                VenueBox("TreeTrunk_" + ti, new Vector3(tp.x, 1.3f * hScale, tp.z), new Vector3(0.55f, 2.6f * hScale, 0.55f), woodLitMat);
                var crown = ToyKit.Primitive(PrimitiveType.Sphere, "TreeCrown_" + ti, m_venueRoot);
                crown.localPosition = new Vector3(tp.x, 3.6f * hScale, tp.z);
                crown.localScale = new Vector3(3.6f * hScale, 3.2f * hScale, 3.6f * hScale);
                crown.GetComponent<Renderer>().sharedMaterial = (ti % 2 == 0) ? treeDarkMat : treeMidMat;
            }

            // 看板「全国制覇！ だるま落とし部」（専用親 m_venueSignRoot にまとめ、試合後 after では非表示にする）
            m_venueSignRoot = new GameObject("VenueSignRoot").transform;
            m_venueSignRoot.SetParent(m_venueRoot, false);
            const float sz = 3.6f;
            VenueBox("SignPostL", new Vector3(-2.2f, 1.2f, sz), new Vector3(0.18f, 2.4f, 0.18f), woodLitMat, m_venueSignRoot);
            VenueBox("SignPostR", new Vector3( 2.2f, 1.2f, sz), new Vector3(0.18f, 2.4f, 0.18f), woodLitMat, m_venueSignRoot);
            VenueBox("SignFrame", new Vector3(0f, 3.1f, sz + 0.07f), new Vector3(5.2f, 2.0f, 0.12f), capBlackMat, m_venueSignRoot);
            VenueBox("SignBoard", new Vector3(0f, 3.1f, sz - 0.04f), new Vector3(5.0f, 1.8f, 0.14f), boardMat, m_venueSignRoot);

            var signText = TitleDressingKit.Text(m_venueSignRoot, PresentationSettings.DefaultFont,
                "全国制覇！\nだるま落とし部", V(0f, 3.1f, sz - 0.14f), new Vector2(4.6f, 1.5f), 3.2f,
                new Color(0.12f, 0.10f, 0.09f), new Color(1f, 1f, 1f), 0.08f, 0f);
            signText.transform.localRotation = Quaternion.identity;
            signText.textWrappingMode = TextWrappingModes.Normal;
            signText.alignment = TextAlignmentOptions.Center;
            signText.lineSpacing = 6f;

            // 5人固定アンカー配置（ワープ・消失なし。後列3人は横間隔1.75mでハンマー干渉なし、主将は前列左、へびだるは対面距離約3.21m）
            AddVenueGameMember("aodaru",   new Vector3(-1.75f, 0f,  1.35f), 172f, Nakahira.TumikiColor.Blue,   new Color(0.20f, 0.42f, 0.85f));
            AddVenueGameMember("midaru",   new Vector3( 0.00f, 0f,  1.50f), 180f, Nakahira.TumikiColor.Green,  new Color(0.28f, 0.62f, 0.32f));
            AddVenueGameMember("kidaru",   new Vector3( 1.75f, 0f,  1.35f), 188f, Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f));
            AddVenueGameMember("akadaru",  new Vector3(-1.20f, 0f, -0.10f), 152f, Nakahira.TumikiColor.Red,    new Color(0.85f, 0.22f, 0.18f));
            var hebi = AddVenueGameMember("hebidaru", new Vector3(1.55f, 0f, -1.75f), -62f, Nakahira.TumikiColor.Blue, new Color(0.16f, 0.56f, 0.60f));
            if (hebi != null && hebi.root != null) hebi.root.gameObject.SetActive(false);

            // 第3章試合後のおにぎり演出用小道具（部室と同じおにぎり皿モデル。通常は非表示）
            m_venueOnigiri = CreateOnigiriPlate(m_venueRoot, new Vector3(1.38f, 1.05f, 1.25f));
            m_venueOnigiri.gameObject.SetActive(false);

            // 会場専用の斜め Directional Light（Soft Shadows で鳥居と足元の落ち影を出す。会場表示中のみ ON）
            var dirGo = new GameObject("VenueDirectionalLight");
            dirGo.transform.SetParent(m_venueRoot, false);
            dirGo.transform.localRotation = Quaternion.Euler(38f, -34f, 0f);
            m_venueDirLight = dirGo.AddComponent<Light>();
            m_venueDirLight.type = LightType.Directional;
            m_venueDirLight.color = new Color(1f, 0.96f, 0.89f);
            m_venueDirLight.intensity = 1.35f;
            m_venueDirLight.shadows = LightShadows.Soft;
            m_venueDirLight.shadowStrength = 0.62f;
            m_venueDirLight.enabled = false;

            // 補助光（キャラクターの顔が暗く落ちすぎないように補完）
            m_venueSunPoint = VenueLight("VenueSun", new Vector3(0f, 5.5f, -2f), new Color(1f, 0.92f, 0.80f), 6.5f, 24f);
            m_venueFillPoint = VenueLight("VenueFill", new Vector3(0f, 3.2f, 4.5f), new Color(0.78f, 0.86f, 1f), 4.5f, 20f);
            m_venueFrontPoint = VenueLight("VenueFront", new Vector3(0f, 2.2f, -5f), new Color(1f, 0.95f, 0.88f), 5.0f, 18f);
        }

        Light VenueLight(string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_venueRoot, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            return l;
        }

        void ApplyVenueLighting(bool active, bool sunset)
        {
            if (m_venueDirLight != null)
            {
                m_venueDirLight.enabled = active;
                if (active)
                {
                    m_venueDirLight.transform.localRotation = sunset
                        ? Quaternion.Euler(17f, -62f, 0f)
                        : Quaternion.Euler(38f, -34f, 0f);
                    m_venueDirLight.color = sunset
                        ? new Color(1f, 0.56f, 0.28f)
                        : new Color(1f, 0.96f, 0.89f);
                    m_venueDirLight.intensity = sunset ? 1.48f : 1.35f;
                }
            }
            if (m_venueSunPoint != null)
            {
                m_venueSunPoint.enabled = active;
                m_venueSunPoint.color = sunset ? new Color(1f, 0.52f, 0.26f) : new Color(1f, 0.92f, 0.80f);
                m_venueSunPoint.intensity = sunset ? 7.5f : 6.5f;
            }
            if (m_venueFillPoint != null)
            {
                m_venueFillPoint.enabled = active;
                m_venueFillPoint.color = sunset ? new Color(0.62f, 0.42f, 0.48f) : new Color(0.78f, 0.86f, 1f);
                m_venueFillPoint.intensity = sunset ? 3.5f : 4.5f;
            }
            if (m_venueFrontPoint != null)
            {
                m_venueFrontPoint.enabled = active;
                m_venueFrontPoint.color = sunset ? new Color(1f, 0.68f, 0.42f) : new Color(1f, 0.95f, 0.88f);
                m_venueFrontPoint.intensity = sunset ? 5.2f : 5.0f;
            }

            if (active)
            {
                if (!m_venueFogActive)
                {
                    m_savedFogEnabled = RenderSettings.fog;
                    m_savedFogMode = RenderSettings.fogMode;
                    m_savedFogColor = RenderSettings.fogColor;
                    m_savedFogStart = RenderSettings.fogStartDistance;
                    m_savedFogEnd = RenderSettings.fogEndDistance;
                    m_venueFogActive = true;
                }
                RenderSettings.fog = true;
                RenderSettings.fogMode = FogMode.Linear;
                RenderSettings.fogColor = sunset
                    ? new Color(0.78f, 0.48f, 0.32f)
                    : new Color(0.66f, 0.77f, 0.90f);
                RenderSettings.fogStartDistance = sunset ? 12f : 15f;
                RenderSettings.fogEndDistance = sunset ? 44f : 50f;
            }
            else if (m_venueFogActive)
            {
                RenderSettings.fog = m_savedFogEnabled;
                RenderSettings.fogMode = m_savedFogMode;
                RenderSettings.fogColor = m_savedFogColor;
                RenderSettings.fogStartDistance = m_savedFogStart;
                RenderSettings.fogEndDistance = m_savedFogEnd;
                m_venueFogActive = false;
            }
        }

        void AnimateMembers()
        {
            float dt = Time.unscaledDeltaTime;
            for (int i = 0; i < m_members.Count; i++)
            {
                var m = m_members[i];
                if (m.root == null || !m.root.gameObject.activeInHierarchy) continue;
                if (m.lookAt != null)
                {
                    m.lookAt.Evaluate(dt, m_time);
                }
                else
                {
                    m.root.localPosition = m.basePos + Vector3.up * (0.012f * Mathf.Sin(m_time * 1.7f + m.phase));
                    if (m.head != null)
                        m.head.localRotation = Quaternion.Euler(0f, 0f, 1.2f * Mathf.Sin(m_time * 0.8f + m.phase));
                }
            }
            if (m_messengerLookAt != null && m_messenger != null && m_messenger.gameObject.activeInHierarchy)
            {
                m_messengerLookAt.Evaluate(dt, m_time);
            }

            // だるま人形の小さな往復揺れ（m_dollShakeSeconds 秒で往復して止まる）
            if (m_doll != null)
            {
                if (m_dollShakeStart >= 0f)
                {
                    float duration = Mathf.Max(0.05f, m_dollShakeSeconds);
                    float elapsed = m_time - m_dollShakeStart;
                    if (elapsed < duration)
                    {
                        float u = elapsed / duration;
                        float damp = 1f - u * 0.45f;
                        float angle = Mathf.Sin(u * Mathf.PI * 2f) * m_dollShakeAngle * damp;
                        m_doll.localRotation = Quaternion.Euler(0f, 0f, angle);
                    }
                    else
                    {
                        m_doll.localRotation = Quaternion.identity;
                        m_dollShakeStart = -1f;
                    }
                }
                else
                {
                    float z = m_doll.localEulerAngles.z;
                    if (z > 180f) z -= 360f;
                    if (Mathf.Abs(z) > 0.01f)
                        m_doll.localRotation = Quaternion.Euler(0f, 0f, Mathf.MoveTowards(z, 0f, Time.unscaledDeltaTime * 16f));
                }
            }

            // 夕暮れの長い影（静かに揺れる）
            if (m_longShadow != null && m_longShadow.gameObject.activeInHierarchy)
            {
                float yaw = 22f + Mathf.Sin(m_time * 0.85f) * 2.4f;
                float scaleZ = 1f + Mathf.Sin(m_time * 0.6f) * 0.03f;
                m_longShadow.localRotation = Quaternion.Euler(0f, yaw, 0f);
                m_longShadow.localScale = new Vector3(1f, 1f, scaleZ);
            }
        }

        //========================================
        // 光・空気
        //========================================

        void BuildLights()
        {
            m_sun = MakePointLight("StorySun", new Vector3(2.4f, 3.2f, 3.6f), new Color(1f, 0.8f, 0.58f), 10f, 10f);
            m_fill = MakePointLight("StoryFill", new Vector3(0f, 3.2f, -1.6f), new Color(0.75f, 0.82f, 1f), 6f, 13f);
            MakePointLight("StoryWarm", new Vector3(0f, 1.2f, 0.4f), new Color(1f, 0.75f, 0.5f), 4f, 8f);
            // 部員が暗くならないように、カメラ側からも光を当てる
            MakePointLight("StoryFront", new Vector3(0f, 2.4f, -3.4f), new Color(1f, 0.95f, 0.88f), 12f, 14f);
            // 序章ラスト（S_EMPTY_ROOM）の夕暮れの低い太陽光（机の古い槌と長い影を照らす）
            m_lowSunsetLight = MakePointLight("LowSunsetLight", new Vector3(3.4f, 1.15f, 2.8f), new Color(1f, 0.48f, 0.22f), 11f, 11f);
            m_lowSunsetLight.shadows = LightShadows.Soft;
            m_lowSunsetLight.enabled = false;
        }

        Light MakePointLight(string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_root, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            return l;
        }

        void BuildDust()
        {
            TitleDressingKit.Drift(m_root, "StoryDust", P(0f, 2.6f, 0.6f), new Vector3(9f, 3.5f, 8f),
                SoftDotTexture(), true,
                new Color(1f, 0.9f, 0.72f, 0.5f), new Color(1f, 0.82f, 0.55f, 0.25f),
                new Vector2(0.015f, 0.045f), 10f,
                new Vector3(-0.04f, -0.01f, -0.04f), new Vector3(0.04f, 0.02f, 0.04f));
        }

        //========================================
        // カメラ・画面
        //========================================

        void BuildCamera()
        {
            var go = new GameObject("StoryMovieCamera");
            m_camera = go.AddComponent<Camera>();
            m_rt = new RenderTexture(Mathf.Max(640, Screen.width), Mathf.Max(360, Screen.height), 24) { name = "StoryMovie" };
            m_camera.targetTexture = m_rt;
            m_camera.clearFlags = CameraClearFlags.SolidColor;
            m_camera.backgroundColor = new Color(0.07f, 0.05f, 0.06f);
            m_camera.nearClipPlane = 0.05f;
            m_camera.farClipPlane = 60f;
            m_camera.fieldOfView = 42f;

            var data = go.GetComponent<UniversalAdditionalCameraData>();
            if (data == null) data = go.AddComponent<UniversalAdditionalCameraData>();
            data.renderPostProcessing = true;
        }

        // ムービーのためだけの Volume（回想のセピア・タイトルのシネマ調）。
        // 使わないときは GameObject ごと消しておくので、試合中の見た目には影響しない。
        void BuildPost()
        {
            var go = new GameObject("StoryMoviePost");
            m_volume = go.AddComponent<Volume>();
            m_volume.isGlobal = true;
            m_volume.priority = 1000f;

            m_profile = ScriptableObject.CreateInstance<VolumeProfile>();
            m_ca = m_profile.Add<ColorAdjustments>(true);
            m_vig = m_profile.Add<Vignette>(true);
            m_bloom = m_profile.Add<Bloom>(true);
            m_dof = m_profile.Add<DepthOfField>(true);

            m_ca.postExposure.overrideState = true;
            m_ca.contrast.overrideState = true;
            m_ca.saturation.overrideState = true;
            m_ca.colorFilter.overrideState = true;
            m_vig.intensity.overrideState = true;
            m_vig.color.overrideState = true;
            m_bloom.intensity.overrideState = true;

            m_dof.mode.overrideState = true;
            m_dof.mode.value = DepthOfFieldMode.Bokeh;
            m_dof.focusDistance.overrideState = true;
            m_dof.focusDistance.value = 3.0f;
            m_dof.aperture.overrideState = true;
            m_dof.aperture.value = 12f;
            m_dof.focalLength.overrideState = true;
            m_dof.focalLength.value = 50f;
            m_dof.active = false;

            m_volume.sharedProfile = m_profile;
            go.SetActive(false);
        }

        void BuildScreen()
        {
            var font = PresentationSettings.DefaultFont;
            m_canvas = ToyKit.CreateOverlayCanvas("StoryMovieScreen", CanvasOrder);
            m_screen = m_canvas.gameObject;

            // 映像
            var viewGo = new GameObject("View", typeof(RawImage));
            viewGo.transform.SetParent(m_canvas, false);
            m_view = viewGo.GetComponent<RawImage>();
            m_view.texture = m_rt;
            m_view.raycastTarget = false;
            ToyKit.Stretch(m_view.rectTransform);

            // 周辺を暗くする
            var vig = ToyKit.UIImage("Vignette", m_canvas, Color.white);
            Image vigImage = vig.GetComponent<Image>();
            vigImage.sprite = SpriteOf(VignetteTexture());
            vigImage.type = Image.Type.Simple;
            ToyKit.Stretch(vig);

            // 上下の黒帯
            var top = ToyKit.UIImage("BarTop", m_canvas, Color.black);
            top.pivot = new Vector2(0.5f, 1f);
            ToyKit.Anchor(top, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(1920f, 92f));
            var bottom = ToyKit.UIImage("BarBottom", m_canvas, Color.black);
            bottom.pivot = new Vector2(0.5f, 0f);
            ToyKit.Anchor(bottom, new Vector2(0.5f, 0f), Vector2.zero, new Vector2(1920f, 92f));

            // 場所の説明
            m_caption = ToyKit.UIText("Caption", m_canvas, font, "春 ― 七転高校 だるま落とし部", 30f, new Color(1f, 0.95f, 0.85f));
            m_caption.alignment = TextAlignmentOptions.Left;
            m_caption.outlineWidth = 0.2f;
            m_caption.outlineColor = new Color32(20, 14, 10, 255);
            m_caption.rectTransform.pivot = new Vector2(0f, 0f);
            ToyKit.Anchor(m_caption.rectTransform, new Vector2(0f, 0f), new Vector2(64f, 112f), new Vector2(1000f, 44f));
            m_captionGroup = m_caption.gameObject.AddComponent<CanvasGroup>();

            // スキップの案内（会話帯と同じ控えめな小さな白文字）
            var hintGo = new GameObject("MovieHint", typeof(RectTransform), typeof(CanvasGroup));
            hintGo.transform.SetParent(m_canvas, false);
            var hintPlate = (RectTransform)hintGo.transform;
            hintPlate.anchorMin = hintPlate.anchorMax = new Vector2(1f, 0f);
            hintPlate.pivot = new Vector2(1f, 0f);
            hintPlate.anchoredPosition = new Vector2(-40f, 14f);
            hintPlate.sizeDelta = new Vector2(460f, 34f);
            m_hintPlate = hintPlate;
            m_hintGroup = hintGo.GetComponent<CanvasGroup>();
            var hint = ToyKit.UIText("Text", hintPlate, font, "", 22f, new Color(1f, 1f, 1f, 0.80f));
            hint.outlineWidth = 0.15f;
            hint.outlineColor = new Color32(0, 0, 0, 220);
            var hintShadow = hint.gameObject.AddComponent<Shadow>();
            hintShadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
            hintShadow.effectDistance = new Vector2(1.5f, -1.5f);
            ToyKit.Stretch(hint.rectTransform);
            hint.alignment = TextAlignmentOptions.Right;
            hint.textWrappingMode = TextWrappingModes.NoWrap;
            StoryButtonPrompt.Apply(hint, StoryText.Hint, () =>
            {
                hint.ForceMeshUpdate();
                m_hintPlate.sizeDelta = new Vector2(Mathf.Clamp(hint.preferredWidth + 24f, 220f, 960f), 34f);
            });

            // タイトル（背景・空と白文字が重なって読みづらくならないよう半透明黒帯を敷く）
            var cardGo = new GameObject("TitleCard", typeof(RectTransform));
            cardGo.transform.SetParent(m_canvas, false);
            var card = (RectTransform)cardGo.transform;
            ToyKit.Anchor(card, new Vector2(0.5f, 0.5f), new Vector2(0f, 100f), new Vector2(1500f, 360f));
            m_titleGroup = cardGo.AddComponent<CanvasGroup>();

            var titleBand = ToyKit.UIImage("TitleBackdrop", card, new Color(0.02f, 0.02f, 0.04f, 0.60f));
            ToyKit.Anchor(titleBand, new Vector2(0.5f, 0.5f), new Vector2(0f, 10f), new Vector2(1920f, 280f));
            titleBand.SetAsFirstSibling();

            string title = m_chapter != null && !string.IsNullOrEmpty(m_chapter.title) ? m_chapter.title : "序章";
            int quote = title.IndexOf('「');
            m_titleMain = ToyKit.UIText("Main", card, font, quote > 0 ? title.Substring(0, quote) : title, 104f, Color.white);
            m_titleMain.fontStyle = FontStyles.Bold;
            m_titleMain.outlineWidth = 0.28f;
            m_titleMain.outlineColor = new Color32(24, 14, 8, 255);
            ToyKit.Anchor(m_titleMain.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, 60f), new Vector2(1400f, 140f));

            m_titleSub = ToyKit.UIText("Sub", card, font, quote > 0 ? title.Substring(quote).Trim('「', '」') : "", 44f, new Color(1f, 0.9f, 0.72f));
            m_titleSub.outlineWidth = 0.2f;
            m_titleSub.outlineColor = new Color32(24, 14, 8, 255);
            ToyKit.Anchor(m_titleSub.rectTransform, new Vector2(0.5f, 0.5f), new Vector2(0f, -28f), new Vector2(1400f, 70f));

            var line = ToyKit.UIImage("Line", card, new Color(1f, 0.85f, 0.55f, 0.9f));
            ToyKit.Anchor(line, new Vector2(0.5f, 0.5f), new Vector2(0f, -88f), new Vector2(300f, 3f));

            // 暗転
            var fade = ToyKit.UIImage("Fade", m_canvas, Color.black);
            ToyKit.Stretch(fade);
            m_fadeGroup = fade.gameObject.AddComponent<CanvasGroup>();
            m_fadeGroup.alpha = 1f;

            SetCaption(false);
            SetTitle(false);
            SetHint(false);
        }

        //========================================
        // 表示・再生
        //========================================

        public void Show()
        {
            m_visible = true;
            if (m_view != null) m_view.enabled = true;
            if (m_screen != null) m_screen.SetActive(true);
            if (m_camera != null) m_camera.enabled = true;
        }

        public void Hide()
        {
            IsBgmDucked = false;
            StopEmptyRoomSequence();
            m_blendDuration = 0f;
            m_dollShakeStart = -1f;
            if (m_doll != null) m_doll.localRotation = Quaternion.identity;
            if (m_messenger != null) m_messenger.gameObject.SetActive(false);
            if (m_doorLight != null) m_doorLight.enabled = false;
            if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
            if (m_lowSunsetLight != null) m_lowSunsetLight.enabled = false;
            StopTouchOldHammer(true);
            StopPlaceOldHammer(true);
            SetVenueAfterExhausted(false, immediate: true);
            if (m_venueOnigiri != null) m_venueOnigiri.gameObject.SetActive(false);
            m_darkMood = false;
            m_nightRoomMode = false;
            m_nightMood = false;
            StopDialogueFade();
            SetRoomMembersVisible(true);
            RestoreRunner();
            CleanupStageConversationCast();
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_preludeManualCamera = false;
            m_preludeManualCollapse = false;
            RestorePreludeSceneLighting();
            SetPreludeDepthOfField(false, 3f, 12f);
            m_finalScene = "";
            m_arenaCollapseStart = -1f;
            m_arenaHammerRollStart = -1f;
            if (m_arenaFadeRoutine != null) { StopCoroutine(m_arenaFadeRoutine); m_arenaFadeRoutine = null; }
            if (m_preludeBlackoutCleanupRoutine != null) { StopCoroutine(m_preludeBlackoutCleanupRoutine); m_preludeBlackoutCleanupRoutine = null; }
            m_preludeFadeDelegatedToVfx = false;
            m_bannerStart = -1f;
            ResetFinalEndingVisuals();
            if (m_vfxPlayer != null) m_vfxPlayer.StopAll(true);
            m_visible = false;
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            SetMemory(false);
            SetCinema(false);
            if (m_view != null) m_view.enabled = true;
            if (m_screen != null) m_screen.SetActive(false);
            if (m_camera != null) m_camera.enabled = false;
            // 画面に直接描いていないことを保証する（撮影用の RenderTexture はそのまま）
            RenderTexture.active = null;
        }

        // 映像は止めるが、黒い画面は残す。
        // 会話（前）のあと、ステージが見えるまでのつなぎに使う（ステージが一瞬映るのを防ぐ）。
        public void HideViewKeepBlack()
        {
            IsBgmDucked = false;
            StopEmptyRoomSequence();
            m_blendDuration = 0f;
            m_dollShakeStart = -1f;
            if (m_doll != null) m_doll.localRotation = Quaternion.identity;
            if (m_messenger != null) m_messenger.gameObject.SetActive(false);
            if (m_doorLight != null) m_doorLight.enabled = false;
            if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
            if (m_lowSunsetLight != null) m_lowSunsetLight.enabled = false;
            StopTouchOldHammer(true);
            StopPlaceOldHammer(true);
            SetVenueAfterExhausted(false, immediate: true);
            if (m_venueOnigiri != null) m_venueOnigiri.gameObject.SetActive(false);
            m_darkMood = false;
            m_nightRoomMode = false;
            m_nightMood = false;
            StopDialogueFade();
            SetRoomMembersVisible(true);
            RestoreRunner();
            CleanupStageConversationCast();
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_preludeManualCamera = false;
            m_preludeManualCollapse = false;
            RestorePreludeSceneLighting();
            SetPreludeDepthOfField(false, 3f, 12f);
            m_finalScene = "";
            m_arenaCollapseStart = -1f;
            m_arenaHammerRollStart = -1f;
            ResetFinalEndingVisuals();
            if (m_vfxPlayer != null) m_vfxPlayer.StopAll(true);
            if (m_arenaFadeRoutine != null) { StopCoroutine(m_arenaFadeRoutine); m_arenaFadeRoutine = null; }
            if (m_preludeBlackoutCleanupRoutine != null) { StopCoroutine(m_preludeBlackoutCleanupRoutine); m_preludeBlackoutCleanupRoutine = null; }
            m_preludeFadeDelegatedToVfx = false;
            m_visible = false;
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            SetMemory(false);
            SetCinema(false);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);
            if (m_camera != null) m_camera.enabled = false;
            if (m_view != null) m_view.enabled = false;
            if (m_screen != null) m_screen.SetActive(true);
            if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;
            RenderTexture.active = null;
        }

        // 黒い画面だけを残す（エピローグのあと、メニューへ移るまでステージを見せない）
        public void ShowBlackCover()
        {
            if (m_screen == null) return;
            m_screen.SetActive(true);
            if (m_view != null) m_view.enabled = false;
            if (m_camera != null) m_camera.enabled = false;
            if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;
            RenderTexture.active = null;
        }

        // 黒い画面を消して、下のステージを見せる
        public IEnumerator FadeOutBlack(float duration)
        {
            if (m_screen == null) yield break;
            m_screen.SetActive(true);
            if (m_view != null) m_view.enabled = false;
            if (m_camera != null) m_camera.enabled = false;
            yield return FadeTo(0f, duration);
            m_screen.SetActive(false);
            m_visible = false;
        }

        // 通常画面（試合ステージ等）の上を滑らかに黒暗転で覆う（勝利バナー終了→試合後会話のチラつき防止）
        public IEnumerator FadeScreenToBlack(float duration)
        {
            if (m_screen == null) yield break;
            m_screen.SetActive(true);
            if (m_view != null) m_view.enabled = false;
            if (m_camera != null) m_camera.enabled = false;
            SetCaption(false);
            SetTitle(false);
            SetHint(false);
            if (m_fadeGroup != null) m_fadeGroup.alpha = 0f;
            yield return FadeTo(1f, Mathf.Max(0.05f, duration));
            RenderTexture.active = null;
        }

        public void SetBlack()
        {
            if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;
        }

        // 会話の背景にする（sunset: 夕方の光）
        public void ShowConversation(bool sunset)
        {
            Show();
            StopEmptyRoomSequence();
            m_blendDuration = 0f;
            m_dollShakeStart = -1f;
            if (m_doll != null)
            {
                m_doll.localRotation = Quaternion.identity;
                m_doll.gameObject.SetActive(!ShouldHideDoll);
            }
            if (m_messenger != null) m_messenger.gameObject.SetActive(false);
            if (m_doorLight != null) m_doorLight.enabled = false;
            if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
            if (m_lowSunsetLight != null) m_lowSunsetLight.enabled = false;
            StopTouchOldHammer(true);
            StopPlaceOldHammer(true);
            m_darkMood = false;
            m_nightRoomMode = false;
            SetNightRoom(false);
            StopDialogueFade();
            ResetDialogueGazeState();
            SetRoomMembersVisible(true);
            m_stageMode = false;
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            SetSunset(sunset);
            SetCinema(true);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);

            // 最初の行にショットIDがあれば最初からその画にしておく（暗転明けの一瞬の画飛びを防ぐ）
            string initialShot = "S_ROOM_WIDE";
            StoryLine firstLine = null;
            var lines = m_chapter != null ? (sunset ? m_chapter.after : m_chapter.before) : null;
            if (lines != null)
            {
                foreach (var l in lines)
                {
                    if (l == null) continue;
                    firstLine = l;
                    if (!string.IsNullOrEmpty(l.shot) && m_shots.ContainsKey(l.shot)) initialShot = l.shot;
                    break;
                }
            }
            if (m_shots.ContainsKey(initialShot))
            {
                ApplyConversationShot(initialShot);
            }
            else
            {
                SetShot(
                    lt => P(0.1f + 0.09f * Mathf.Sin(lt * 0.11f), 1.85f, -4.6f + 0.05f * Mathf.Sin(lt * 0.07f)),
                    lt => P(0f, 0.55f, 2.2f),
                    42f);
            }
            if (firstLine != null)
            {
                ApplyDialogueGazeAndMotion(firstLine, snap: true);
            }
        }

        // 会話が終わったとき（B でスキップされたときも含む）に、途中のブレンドや演出を正しい終端状態に整える
        public void EndConversation(bool afterConversation)
        {
            IsBgmDucked = false;
            bool wasEmptyRoom = m_emptyRoomRoutine != null || m_currentShotId == "S_EMPTY_ROOM";
            StopEmptyRoomSequence();
            StopTouchOldHammer(true);
            StopDialogueFade();
            SetVenueAfterExhausted(false, immediate: true);
            if (m_venueOnigiri != null) m_venueOnigiri.gameObject.SetActive(false);
            ClearAllLookAt(immediate: false);
            if (m_stageMode || m_ch4FinalMode || m_finalMode) CleanupStageConversationCast();
            m_dollShakeStart = -1f;
            if (m_doll != null) m_doll.localRotation = Quaternion.identity;
            SetDarkMood(false);

            if (!IsPrologueChapter && afterConversation && wasEmptyRoom && m_shots.TryGetValue("S_DOLL_FAR", out var dollFar) && dollFar != null)
            {
                SetRoomMembersVisible(false);
                ApplyShotDefinition(dollFar, 0f);
            }
            else
            {
                m_blendDuration = 0f;
                if (!afterConversation)
                {
                    if (m_messenger != null) m_messenger.gameObject.SetActive(false);
                    if (m_doorLight != null) m_doorLight.enabled = false;
                    if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
                    if (m_lowSunsetLight != null) m_lowSunsetLight.enabled = false;
                    SetRoomMembersVisible(true);
                }
                ApplyShotNow();
            }
        }

        public IEnumerator FadeIn(float duration)
        {
            yield return FadeTo(0f, duration);
        }

        public IEnumerator FadeToBlack(float duration)
        {
            yield return FadeTo(1f, duration);
        }

        IEnumerator FadeTo(float target, float duration)
        {
            if (m_fadeGroup == null) yield break;
            float from = m_fadeGroup.alpha;
            for (float t = 0f; t < 1f; t += RealDt / Mathf.Max(0.01f, duration))
            {
                m_fadeGroup.alpha = Mathf.Lerp(from, target, Mathf.Clamp01(t));
                yield return null;
            }
            m_fadeGroup.alpha = target;
            // フェード中のAは「次のカットへ」として持ち越さない
            // （持ち越すと、フェード明けの最初のカットが一瞬で飛ばされて別の画が見える）
            m_advance = false;
        }

        //========================================
        // 台本（タイトルのムービーと同じ書き方）
        //========================================

        float RealDt => Time.unscaledDeltaTime;

        // カットのカメラ。lt（カット開始からの経過）を受け取って位置・注視点を返す
        void SetShot(System.Func<float, Vector3> pos, System.Func<float, Vector3> look, float fov)
        {
            m_camPos = pos;
            m_camLook = look;
            m_shotStart = m_time;
            m_shotFov = fov;
            m_shotZoomAmount = 0f;
            m_shotZoomDuration = 3.2f;
            // コルーチンから切り替えた直後も、次のUpdateまで前の画を残さない
            ApplyShotNow();
        }

        // いまのカットのカメラをすぐ反映する（Aでカットを送った瞬間の1フレームの残像を防ぐ）
        void ApplyShotNow()
        {
            if (m_camera == null || m_camPos == null || m_camLook == null) return;
            Vector3 pos = m_camPos(0f);
            Vector3 look = m_camLook(0f);
            Vector3 dir = look - pos;
            if (dir.sqrMagnitude <= 0.0001f) return;
            m_camera.transform.position = pos;
            m_camera.transform.rotation = Quaternion.LookRotation(dir);
            m_camera.fieldOfView = Mathf.Max(1f, m_shotFov);
        }

        // A：つぎへ（次のカットへ進む）
        IEnumerator At(float time)
        {
            float target = time + m_shift;
            while (m_time < target && !m_skipped && !m_advance) yield return null;
            if (m_advance && !m_skipped)
            {
                // Aで早く送った分を、以降のカットの時刻から差し引く。
                // 差し引かないと、飛ばした時間を次のカット（最後はタイトル前）で待ち直してしまい、
                // 「Aで飛ばしたのにタイトルが出るのが遅い／長い」ことになる。
                m_shift -= Mathf.Max(0f, target - m_time);

                // 回想のスロー中にAで送った場合、次のカットまでスローのままにしない
                if (m_slowMo != null)
                {
                    StopCoroutine(m_slowMo);
                    m_slowMo = null;
                    m_baseScale = 1f;
                }
            }
            m_advance = false;
        }

        IEnumerator Tween(float duration, System.Action<float> step)
        {
            float start = m_time;
            while (m_time < start + duration && !m_skipped && !m_advance)
            {
                step(Mathf.Clamp01((m_time - start) / duration));
                yield return null;
            }
            if (!m_skipped && !m_advance) step(1f);
            m_advance = false;
        }

        IEnumerator Hold(float seconds)
        {
            float end = m_time + seconds;
            while (m_time < end && !m_skipped && !m_advance) yield return null;
            m_advance = false;
        }

        // 台本の時計だけを遅くする（ゲームの Time.timeScale は触らない：会話中は 0 のため）
        IEnumerator SlowMo(float scale, float holdReal)
        {
            m_baseScale = scale;
            for (float t = 0f; t < holdReal; t += Time.unscaledDeltaTime)
            {
                if (!m_opening) yield break;
                yield return null;
            }
            for (float t = 0f; t < 0.3f; t += Time.unscaledDeltaTime)
            {
                m_baseScale = Mathf.Lerp(scale, 1f, t / 0.3f);
                yield return null;
            }
            m_baseScale = 1f;
        }

        // オープニング（A：つぎへ / B：スキップ）
        public IEnumerator PlayOpening()
        {
            m_time = 0f;
            m_shift = 0f;
            m_slowMo = null;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_preludeManualCamera = false;
            m_preludeManualCollapse = false;
            RestorePreludeSceneLighting();
            SetPreludeDepthOfField(false, 3f, 12f);
            m_finalScene = "";
            m_arenaCollapseStart = -1f;
            m_arenaHammerRollStart = -1f;
            if (m_arenaFadeRoutine != null) { StopCoroutine(m_arenaFadeRoutine); m_arenaFadeRoutine = null; }
            if (m_preludeBlackoutCleanupRoutine != null) { StopCoroutine(m_preludeBlackoutCleanupRoutine); m_preludeBlackoutCleanupRoutine = null; }
            m_preludeFadeDelegatedToVfx = false;
            Show();
            m_nightRoomMode = false;
            SetNightRoom(false);
            if (m_doll != null) m_doll.gameObject.SetActive(!ShouldHideDoll);
            if (m_messenger != null) m_messenger.gameObject.SetActive(false);
            if (m_doorLight != null) m_doorLight.enabled = false;
            if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
            StopPlaceOldHammer(true);
            if (m_lowSunsetLight != null) m_lowSunsetLight.enabled = false;
            StopTouchOldHammer(true);
            m_darkMood = false;
            m_fadeGroup.alpha = 1f;
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetMemory(false);
            SetCinema(false);
            ResetDialogueGazeState();
            if (IsPrologueChapter)
            {
                // 序章オープニング中は先輩3人とだるげんきが机を挟んで視線を向け合う
                ApplyPrologueOpeningGaze(snap: true);
                SetShot(lt => P(2.95f - lt * 0.22f, 2.52f - lt * 0.04f, -3.55f + lt * 0.12f), lt => P(-0.15f, 1.40f, 1.35f), 45f);
            }
            else
            {
                // フェードインの前から、最初のカットのカメラにしておく（原点の映像を見せない）
                SetShot(lt => P(0f, 2.0f - lt * 0.05f, -4.8f + lt * 0.15f), lt => P(0f, 0.65f, 2.4f), 44f);
            }
            yield return FadeTo(0f, 0.35f);
            SetCaption(true);

            // 1. 部室の全景
            yield return At(1.8f);
            if (m_skipped) { yield return FinishOpening(); yield break; }

            // 2. 壁の「全国制覇！」の殴り書きの紙と、机の上の年季の入った古い槌
            SetShot(
                lt =>
                {
                    float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / 2.2f));
                    return Vector3.Lerp(P(-3.15f, 2.60f, 1.95f), P(-0.55f, 1.68f, 0.05f), u);
                },
                lt =>
                {
                    float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / 2.2f));
                    return Vector3.Lerp(P(-3.30f, 2.68f, 4.82f), P(0.15f, 0.90f, 1.35f), u);
                },
                38f);
            yield return At(4.2f);
            if (m_skipped) { yield return FinishOpening(); yield break; }

            // 3. 部員たち（4人が映るワイドショットは最初のこの1回のみ。だるげんき頭上余白あり） → 4. 暗転 → タイトル
            SetCaption(false);
            SetCinema(true);
            if (IsPrologueChapter)
                SetShot(lt => P(3.15f - lt * 0.08f, 2.42f - lt * 0.03f, -2.85f + lt * 0.10f), lt => P(-0.15f, 1.42f, 1.35f), 45f);
            else
                SetShot(lt => P(0.1f, 1.85f - lt * 0.03f, -4.4f + lt * 0.12f), lt => P(0f, 0.5f, 2.2f), 43f);
            yield return At(6.2f);
            if (m_skipped) { yield return FinishOpening(); yield break; }

            yield return FadeTo(0.65f, 0.35f);
            var card = (RectTransform)m_titleGroup.transform;
            card.localScale = Vector3.one * 1.06f;
            SetTitle(true);
            yield return Tween(0.55f, u => card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, u));
            yield return Hold(1.1f);
            SetTitle(false);
            if (m_skipped) { yield return FinishOpening(); yield break; }

            yield return FinishOpening();
        }

        IEnumerator FinishOpening()
        {
            m_opening = false;
            if (m_slowMo != null) { StopCoroutine(m_slowMo); m_slowMo = null; }
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            SetMemory(false);
            SetCinema(false);
            m_baseScale = 1f;
            m_advance = false;
            WasSkipped = m_skipped;
            yield return FadeTo(1f, 0.35f);
            ShowConversation(false);
            yield return FadeTo(0f, 0.6f);
            m_skipped = false;
        }

        //========================================
        // 夜の部室カットシーン（第3章：準決勝前夜）
        //========================================

        public IEnumerator PlayNightRoomIntro(StoryChapter chapter)
        {
            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_nightRoomMode = true;
            m_finalScene = "";
            StopDialogueFade();

            Show();
            UseRoomCamera();
            SetNightRoom(true);
            if (m_doll != null) m_doll.gameObject.SetActive(false);
            if (m_messenger != null) m_messenger.gameObject.SetActive(false);
            if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
            // 冒頭では机上の古い槌をまだ出さない（会話1行目の「机に置く」で出現させる）
            StopPlaceOldHammer(false);
            SetRoomMembersVisible(true);
            m_darkMood = false;
            m_fadeGroup.alpha = 1f;
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetMemory(false);
            SetCinema(true);
            string caption = chapter != null && chapter.cutscene != null ? chapter.cutscene.caption : "準決勝前夜 ― 部室";
            SetCaptionText(caption);

            // カット1開始前から緩やかな横パン付き全景をセット（机を挟んであつだると仲間3人が向き合う夜の部室）
            SetShot(
                lt => P(Mathf.Lerp(-4.05f, -3.45f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / 3.0f))), 2.48f, -1.95f),
                lt => P(0.15f, 1.38f, 1.15f),
                46f);
            yield return FadeTo(0f, 0.5f);
            SetCaption(!string.IsNullOrEmpty(caption));

            var shots = chapter != null && chapter.cutscene != null ? chapter.cutscene.shots : null;
            if (shots == null || shots.Count == 0)
            {
                yield return Hold(2.6f);
                if (!m_skipped)
                {
                    SetShot(
                        lt => P(Mathf.Lerp(1.35f, 1.85f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / 2.6f))), 2.78f, Mathf.Lerp(0.95f, 1.35f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / 2.6f)))),
                        lt => P(1.90f, 2.92f, 4.86f),
                        38f);
                    yield return Hold(2.4f);
                }
            }
            else
            {
                foreach (var shot in shots)
                {
                    if (shot == null) continue;
                    string view = shot.view ?? "";
                    float dur = Mathf.Max(0.5f, shot.seconds);
                    if (view == "old_hammer" || view == "S_OLD_HAMMER")
                    {
                        StopPlaceOldHammer(true);
                        ApplyConversationShot("S_CH3_NIGHT_HAMMER");
                    }
                    else if (view == "night_window" || view == "S_NIGHT_WINDOW")
                    {
                        SetShot(
                            lt => P(Mathf.Lerp(1.35f, 1.85f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / dur))), 2.78f, Mathf.Lerp(0.95f, 1.35f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / dur)))),
                            lt => P(1.90f, 2.92f, 4.86f),
                            38f);
                    }
                    else
                    {
                        SetShot(
                            lt => P(Mathf.Lerp(-4.05f, -3.45f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / dur))), 2.48f, -1.95f),
                            lt => P(0.15f, 1.38f, 1.15f),
                            46f);
                    }
                    yield return Hold(dur);
                    if (m_skipped) break;
                }
            }

            SetCaption(false);
            if (!m_skipped)
            {
                yield return FadeTo(0.65f, 0.5f);
                var card = (RectTransform)m_titleGroup.transform;
                card.localScale = Vector3.one * 1.06f;
                SetTitle(true);
                yield return Tween(0.8f, u => card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, u));
                yield return Hold(1.4f);
                SetTitle(false);
            }

            yield return FinishNightRoomIntro();
        }

        IEnumerator FinishNightRoomIntro()
        {
            m_opening = false;
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            SetMemory(false);
            SetCinema(false);
            m_baseScale = 1f;
            m_advance = false;
            WasSkipped = m_skipped;
            yield return FadeTo(1f, 0.35f);
            ShowNightRoomConversation();
            yield return FadeTo(0f, 0.6f);
            m_skipped = false;
        }

        public void ShowNightRoomConversation()
        {
            Show();
            StopEmptyRoomSequence();
            StopDialogueFade();
            m_blendDuration = 0f;
            m_dollShakeStart = -1f;
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_nightRoomMode = true;
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            UseRoomCamera();
            SetNightRoom(true);
            if (m_doll != null) m_doll.gameObject.SetActive(false);
            if (m_messenger != null) m_messenger.gameObject.SetActive(false);
            if (m_doorLight != null) m_doorLight.enabled = false;
            if (m_longShadow != null) m_longShadow.gameObject.SetActive(false);
            if (m_lowSunsetLight != null) m_lowSunsetLight.enabled = false;
            StopTouchOldHammer(true);
            m_darkMood = false;
            SetRoomMembersVisible(true);
            foreach (var kv in m_roomMembers)
            {
                if (kv.Value != null && kv.Value.lookAt != null)
                {
                    kv.Value.lookAt.Weight = 1f;
                    kv.Value.lookAt.ConfigureGaze(0.25f, 95f, 0.45f);
                }
            }
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);
            SetCinema(true);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);

            string initialShot = "S_ROOM_WIDE";
            StoryLine firstLine = null;
            var lines = m_chapter != null ? m_chapter.before : null;
            if (lines != null)
            {
                foreach (var l in lines)
                {
                    if (l == null) continue;
                    firstLine = l;
                    if (!string.IsNullOrEmpty(l.shot) && m_shots.ContainsKey(l.shot)) initialShot = l.shot;
                    break;
                }
            }
            // 1行目が机に槌を置く演出なら、開始直前は非表示のままにして該当タイミングで置く
            bool deferHammer = firstLine != null && firstLine.cue == "place_old_hammer";
            StopPlaceOldHammer(!deferHammer);
            ApplyConversationShot(initialShot);
            if (firstLine != null) ApplyDialogueGazeAndMotion(firstLine, snap: true);
        }

        //========================================
        // 実際のステージを撮るカットシーン（第1章以降）
        //========================================

        // 章データの cutscene.shots を順に撮る。A：つぎへ／B：スキップは序章と同じ。
        public IEnumerator PlayStageIntro(StoryChapter chapter)
        {
            if (chapter == null || chapter.cutscene == null || string.IsNullOrEmpty(chapter.cutscene.type))
            {
                yield return PlayOpening();
                yield break;
            }

            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = true;
            BuildStageConversationCast();
            if (m_stageConvRoot != null)
            {
                m_stageConvRoot.position = new Vector3(0f, FindStageFloorY(), 0f);
                m_stageConvRoot.gameObject.SetActive(true);
            }
            HideMatchVisualsForStageConv();
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);
            EnterStageIntroCast();
            Show();
            m_camera.clearFlags = CameraClearFlags.Skybox;
            m_camera.farClipPlane = 120f;
            m_fadeGroup.alpha = 1f;
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetMemory(false);
            SetCinema(false);
            SetCaptionText(chapter.cutscene.caption);

            // フェードインの前から、最初のカットにしておく（原点の映像を見せない）
            SetStageWide();
            yield return FadeTo(0f, 0.5f);
            SetCaption(!string.IsNullOrEmpty(chapter.cutscene.caption));

            var shots = chapter.cutscene.shots;
            if (shots == null || shots.Count == 0)
            {
                SetStageWide();
                yield return Hold(3.0f);
                if (!m_skipped) { BeginRunner(chapter, 4.5f); SetStageRunner(); yield return Hold(4.5f); }
                if (!m_skipped) { SetStageRival(chapter); yield return Hold(3.0f); }
            }
            else
            {
                foreach (var shot in shots)
                {
                    if (shot == null) continue;
                    switch (shot.view)
                    {
                        case "runner":
                            BeginRunner(chapter, shot.seconds);
                            SetStageRunner();
                            break;
                        case "swing":
                            BeginSwinger(chapter);
                            SetStageSwinger();
                            break;
                        case "rival":
                            SetStageRival(chapter);
                            break;
                        default:
                            SetStageWide();
                            break;
                    }
                    yield return Hold(Mathf.Max(0.5f, shot.seconds));
                    if (m_skipped) break;
                }
            }

            SetCaption(false);
            if (!m_skipped)
            {
                SetCinema(true);
                yield return FadeTo(0.65f, 0.5f);
                var card = (RectTransform)m_titleGroup.transform;
                card.localScale = Vector3.one * 1.06f;
                SetTitle(true);
                yield return Tween(0.8f, u => card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, u));
                yield return Hold(1.4f);
                SetTitle(false);
            }

            yield return FinishStageIntro();
        }

        IEnumerator FinishStageIntro()
        {
            m_opening = false;
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            SetMemory(false);
            SetCinema(false);
            m_baseScale = 1f;
            m_advance = false;
            WasSkipped = m_skipped;
            yield return FadeTo(1f, 0.35f);
            // 画面が完全に黒くなってから会話用配置・視線へ切り替える（暗転前に一瞬だけカメラ目線へ切り替わるのを防ぐ）
            RestoreRunner();
            RestoreStageIntroCast();
            ShowStageConversation(false);
            yield return FadeTo(0f, 0.6f);
            m_skipped = false;
        }

        //========================================
        // 全国大会会場（鳥居の前）のカットシーン（第2章以降）
        //========================================

        public IEnumerator PlayVenueIntro(StoryChapter chapter)
        {
            BuildVenue();
            m_venueAfterMode = false;
            m_venueHideHebidaru = false;
            m_venueHebiEntered = false;
            if (m_venueSignRoot != null) m_venueSignRoot.gameObject.SetActive(true);
            ResetVenueMemberFaces();
            // カットシーンでは七転高校の4人だけを固定アンカーに配置（へびだるは登場セリフから）
            SetVenueFixedCast(hebiVisible: false, snap: true);
            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = false;
            m_venueMode = true;
            Show();
            m_camera.clearFlags = CameraClearFlags.SolidColor;
            m_camera.backgroundColor = new Color(0.62f, 0.76f, 0.92f);
            m_camera.farClipPlane = 120f;
            if (m_venueSky != null)
                m_venueSky.GetComponent<Renderer>().sharedMaterial = m_skyDay;
            ApplyVenueLighting(true, false);
            m_fadeGroup.alpha = 1f;
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetMemory(false);
            SetCinema(false);
            SetCaptionText(chapter != null && chapter.cutscene != null ? chapter.cutscene.caption : null);

            // フェードインの前から、最初のカットにしておく
            SetVenueWide();
            yield return FadeTo(0f, 0.5f);
            SetCaption(!string.IsNullOrEmpty(chapter != null && chapter.cutscene != null ? chapter.cutscene.caption : null));

            var shots = chapter != null && chapter.cutscene != null ? chapter.cutscene.shots : null;
            if (shots == null || shots.Count == 0)
            {
                SetVenueWide();
                yield return Hold(3.4f);
                if (!m_skipped) { SetVenueGroup(); yield return Hold(4.8f); }
            }
            else
            {
                foreach (var shot in shots)
                {
                    if (shot == null) continue;
                    if (shot.view == "group") SetVenueGroup();
                    else SetVenueWide();
                    yield return Hold(Mathf.Max(0.5f, shot.seconds));
                    if (m_skipped) break;
                }
            }

            SetCaption(false);
            if (!m_skipped)
            {
                SetCinema(true);
                yield return FadeTo(0.65f, 0.5f);
                var card = (RectTransform)m_titleGroup.transform;
                card.localScale = Vector3.one * 1.06f;
                SetTitle(true);
                yield return Tween(0.8f, u => card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, u));
                yield return Hold(1.4f);
                SetTitle(false);
            }

            yield return FinishVenueIntro();
        }

        IEnumerator FinishVenueIntro()
        {
            m_opening = false;
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            SetMemory(false);
            SetCinema(false);
            m_baseScale = 1f;
            m_advance = false;
            WasSkipped = m_skipped;
            yield return FadeTo(1f, 0.35f);
            ShowVenueConversation(false);
            yield return FadeTo(0f, 0.6f);
            m_skipped = false;
        }

        Member AddVenueGameMember(string id, Vector3 pos, float yaw, Nakahira.TumikiColor tumikiColor, Color fallbackColor)
        {
            var m = AddGameVisualMember(id, pos, yaw, tumikiColor, fallbackColor, m_venueRoot, GetMemberStackCount(id), true);
            if (m != null && m.lookAt != null)
            {
                // 5人固定配置の空間で座標を動かさず、約0.25秒で滑らかにY軸回転して視線を向ける
                m.lookAt.ConfigureGaze(0.25f, 115f, 0.55f);
            }
            if (!string.IsNullOrEmpty(id)) m_venueMembers[id] = m;
            return m;
        }

        // 5人固定アンカー配置（ワープ・消失なし。仲間3人は横間隔1.75mでハンマー非干渉、主将は前列左、へびだるは対面距離約3.21m）
        static readonly (string Id, Vector3 Pos, float Yaw)[] s_venueFixedAnchors = new[]
        {
            ("aodaru",   new Vector3(-1.75f, 0f,  1.35f), 172f),
            ("midaru",   new Vector3( 0.00f, 0f,  1.50f), 180f),
            ("kidaru",   new Vector3( 1.75f, 0f,  1.35f), 188f),
            ("akadaru",  new Vector3(-1.20f, 0f, -0.10f), 152f),
            ("hebidaru", new Vector3( 1.55f, 0f, -1.75f), -62f),
        };

        // 第3章試合後専用アンカー配置：あつだる（手前中央）と仲間3人（対面側・扇状・横間隔1.75m）を約4.0m離してカメラ遮蔽をゼロにする
        static readonly (string Id, Vector3 Pos, float Yaw)[] s_venueCh3AfterAnchors = new[]
        {
            ("aodaru",   new Vector3(-1.75f, 0f,  1.85f), 158f),
            ("midaru",   new Vector3( 0.00f, 0f,  2.15f), 180f),
            ("kidaru",   new Vector3( 1.75f, 0f,  1.85f), 202f),
            ("akadaru",  new Vector3( 0.00f, 0f, -1.85f),   0f),
        };

        void SetVenueAfterExhausted(bool exhausted, bool immediate = false)
        {
            if (m_venueMembers == null) return;
            foreach (var id in new[] { "aodaru", "midaru", "kidaru" })
            {
                if (m_venueMembers.TryGetValue(id, out var m) && m != null && m.lookAt != null)
                    m.lookAt.SetExhausted(exhausted, immediate);
            }
        }

        void SetVenueCh3AfterCast(bool snap)
        {
            if (m_venueRoot == null) return;
            m_venueHebiEntered = false;
            if (m_venueMembers.TryGetValue("hebidaru", out var hebi) && hebi != null && hebi.root != null)
                hebi.root.gameObject.SetActive(false);
            if (m_venueOnigiri != null) m_venueOnigiri.gameObject.SetActive(false);

            for (int i = 0; i < s_venueCh3AfterAnchors.Length; i++)
            {
                var a = s_venueCh3AfterAnchors[i];
                if (!m_venueMembers.TryGetValue(a.Id, out var m) || m == null || m.root == null) continue;
                m.root.gameObject.SetActive(true);
                SetVenueMemberHammerVisible(a.Id, true);
                m.basePos = a.Pos;
                m.baseRot = Quaternion.Euler(0f, a.Yaw, 0f);
                if (m.lookAt != null)
                {
                    m.lookAt.Weight = 1f;
                    m.lookAt.ConfigureGaze(0.25f, 105f, 0.55f);
                    m.lookAt.SetMotionMode(StoryCharacterLookAt.MotionMode.Idle);
                    m.lookAt.SetExhausted(false, immediate: true);
                    m.lookAt.SetBasePose(a.Pos, m.baseRot);
                    if (snap) m.lookAt.ClearTarget(true);
                }
                else
                {
                    m.root.localPosition = a.Pos;
                    m.root.localRotation = m.baseRot;
                }
            }
        }

        void SetVenueMemberHammerVisible(string id, bool visible)
        {
            if (m_venueMembers == null || string.IsNullOrEmpty(id)) return;
            if (!m_venueMembers.TryGetValue(id, out var m) || m == null || m.root == null) return;
            var hp = m.root.Find("HammerPivot");
            if (hp != null) hp.gameObject.SetActive(visible);
        }

        void ResetVenueMemberFaces()
        {
            foreach (var kv in m_venueMembers)
            {
                if (kv.Value != null && kv.Value.face != null) kv.Value.face.ResetToNormal();
            }
        }

        void SetVenueFixedCast(bool hebiVisible, bool snap)
        {
            if (m_venueRoot == null) return;
            bool showHebi = hebiVisible && !m_venueHideHebidaru;
            m_venueHebiEntered = showHebi;

            for (int i = 0; i < s_venueFixedAnchors.Length; i++)
            {
                var a = s_venueFixedAnchors[i];
                if (!m_venueMembers.TryGetValue(a.Id, out var m) || m == null || m.root == null) continue;
                bool active = a.Id == "hebidaru" ? showHebi : true;
                m.root.gameObject.SetActive(active);
                m.basePos = a.Pos;
                m.baseRot = Quaternion.Euler(0f, a.Yaw, 0f);
                if (m.lookAt != null)
                {
                    m.lookAt.Weight = 1f;
                    m.lookAt.ConfigureGaze(0.25f, 115f, 0.55f);
                    m.lookAt.SetMotionMode(StoryCharacterLookAt.MotionMode.Idle);
                    m.lookAt.SetBasePose(a.Pos, m.baseRot);
                    if (snap) m.lookAt.ClearTarget(true);
                }
                else
                {
                    m.root.localPosition = a.Pos;
                    m.root.localRotation = m.baseRot;
                }
            }
        }

        void SetVenueHebidaruVisible(bool visible)
        {
            if (m_venueHideHebidaru) visible = false;
            m_venueHebiEntered = visible;
            if (m_venueMembers.TryGetValue("hebidaru", out var hebi) && hebi != null && hebi.root != null)
            {
                bool wasActive = hebi.root.gameObject.activeSelf;
                hebi.root.gameObject.SetActive(visible);
                if (visible && !wasActive && hebi.lookAt != null)
                {
                    hebi.lookAt.SnapToTarget();
                }
            }
        }

        // 旧JSON互換：固定配置を維持しつつ、へびだる登場フラグのみ反映する（座標ワープ・仲間消失は行わない）
        void SetVenueCastLayout(bool twoShot, bool hideHebidaru = false)
        {
            if (twoShot && !hideHebidaru) SetVenueHebidaruVisible(true);
        }

        bool TryApplyVenueShot(string shotId, bool hideHebidaru = false)
        {
            if (string.IsNullOrEmpty(shotId) || !m_venueMode || m_venueRoot == null) return false;

            if (m_chapter != null && m_chapter.venueShots != null)
            {
                for (int i = 0; i < m_chapter.venueShots.Count; i++)
                {
                    var cfg = m_chapter.venueShots[i];
                    if (cfg == null || cfg.id != shotId) continue;
                    if (cfg.useTwoShotPose && !hideHebidaru) SetVenueHebidaruVisible(true);
                    Vector3 pos = cfg.camPos;
                    Vector3 look = cfg.camLook;
                    float fov = cfg.fov > 5f ? cfg.fov : 40f;
                    SetShot(lt => V(pos.x, pos.y, pos.z), lt => V(look.x, look.y, look.z), fov);
                    return true;
                }
            }

            switch (shotId)
            {
                // ---- 第2章 5人固定空間用カメラショット（すべて話者の顔が正面〜斜め正面で見え、手前キャラの後頭部が視界を塞がない配置） ----
                case "S_CH2_TEAM4":
                    // 鳥居・看板を背にした4人引き画
                    SetShot(lt => V(-0.15f, 2.05f, -5.80f), lt => V(-0.10f, 1.48f, 0.85f), 46f);
                    return true;
                case "S_CH2_VS_OVER_AKA":
                    // あつだる側からの切り返しでへびだるの顔を斜め正面から捉える構図（あつだる後頭部被りなし）
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(-1.85f, 2.02f, -2.15f), lt => V(1.45f, 1.58f, -1.70f), 38f);
                    return true;
                case "S_CH2_VS_OVER_HEBI":
                    // へびだる側からの切り返しであつだるを斜め正面から捉え、背景に仲間3人が映り込む構図（へびだる後頭部被りなし）
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(0.90f, 2.05f, -3.70f), lt => V(-0.55f, 1.55f, 0.45f), 43f);
                    return true;
                case "S_CH2_TEAM3_REACT":
                    // 仲間3人のリアクション構図（前列キャラが被らない位置から3人を正面に収める）
                    SetShot(lt => V(0.25f, 2.05f, -1.60f), lt => V(0.00f, 1.52f, 1.40f), 48f);
                    return true;
                case "S_CH2_CLOSE_AKA":
                    // あつだる単体バストアップ（斜め正面・へびだる非干渉、シリアス時の緩速ズームイン対応）
                    SetShot(lt => V(0.35f, 1.98f, -2.15f), lt => V(-1.20f, 1.62f, -0.10f), 34f);
                    return true;
                case "S_CH2_CLOSE_HEBI":
                    // へびだる単体バストアップ（斜め正面・あつだる非干渉、シリアス時の緩速ズームイン対応）
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(-0.80f, 1.98f, -1.15f), lt => V(1.55f, 1.62f, -1.75f), 34f);
                    return true;
                case "S_CH2_SECRET_2SHOT":
                    // 密談用の横アングル2ショット（北側の看板・仲間を背にして看板が映らない角度へ切替）
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(3.05f, 2.00f, 1.05f), lt => V(0.10f, 1.52f, -1.00f), 42f);
                    return true;
                case "S_CH2_AFTER_2SHOT":
                    // 試合後夕暮れの2ショット（看板非表示・鳥居と夕焼け空を背に2人の顔が見える構図）
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(-2.15f, 1.98f, -4.25f), lt => V(0.18f, 1.52f, -0.92f), 42f);
                    return true;
                case "S_CH2_AFTER_CLOSE_AKA":
                    SetShot(lt => V(0.25f, 1.98f, -2.20f), lt => V(-1.20f, 1.62f, -0.10f), 33f);
                    return true;
                case "S_CH2_AFTER_CLOSE_HEBI":
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(-0.75f, 1.98f, -1.10f), lt => V(1.55f, 1.62f, -1.75f), 33f);
                    return true;

                // ---- 第3章試合後（夕暮れの鳥居前・対面配置）用ショット（すべて手前キャラの後頭部遮蔽ゼロ） ----
                case "S_CH3_AFTER_GROUP":
                    // 斜め外側から仲間3人と手前右のあつだるを望む引き画
                    SetShot(lt => V(-3.65f, 2.18f, -3.85f), lt => V(0.20f, 1.48f, 1.15f), 46f);
                    return true;
                case "S_CH3_AFTER_AODARU":
                    // あつだるより前方から左のだるクールを捉える（あつだるはカメラ背後で遮蔽ゼロ）
                    SetShot(lt => V(-0.95f, 2.00f, -0.65f), lt => V(-1.75f, 1.56f, 1.85f), 38f);
                    return true;
                case "S_CH3_AFTER_MIDARU":
                    // あつだるより前方から中央のちえだるを捉える（あつだるはカメラ背後で遮蔽ゼロ）
                    SetShot(lt => V(-0.45f, 2.00f, -0.45f), lt => V(0.00f, 1.56f, 2.15f), 38f);
                    return true;
                case "S_CH3_AFTER_KIDARU":
                    // あつだるより前方から右のだるげんき＋差し出したおにぎりを余裕をもって捉える（遮蔽ゼロ）
                    SetShot(lt => V(0.68f, 1.98f, -1.00f), lt => V(1.58f, 1.52f, 1.62f), 42f);
                    return true;
                case "S_CH3_AFTER_AKA":
                    // 左斜め前からあつだる正面を捉える（食べ終えた後の決意カットのためおにぎりは引っ込める）
                    if (m_venueOnigiri != null) m_venueOnigiri.gameObject.SetActive(false);
                    SetShot(lt => V(-0.65f, 1.98f, 0.92f), lt => V(0.00f, 1.62f, -1.85f), 39f);
                    return true;
                case "S_CH3_AFTER_ONIGIRI":
                    // 左斜め前からあつだるの顔（頭頂余白つき）と胸元のおにぎり皿を両方収める（ハンマー被りゼロ）
                    SetShot(lt => V(-1.05f, 1.94f, 1.05f), lt => V(0.08f, 1.58f, -1.55f), 40f);
                    return true;

                // ---- 既存ショット互換 ----
                case "S_VENUE_GROUP":
                    SetVenueGroup();
                    return true;
                case "S_VENUE_2SHOT":
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(3.05f, 2.00f, 1.05f), lt => V(0.10f, 1.52f, -1.00f), 42f);
                    return true;
                case "S_VENUE_2SHOT_AKA":
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(0.90f, 2.05f, -3.70f), lt => V(-0.55f, 1.55f, 0.45f), 43f);
                    return true;
                case "S_VENUE_2SHOT_HEBI":
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    SetShot(lt => V(-1.85f, 2.02f, -2.15f), lt => V(1.45f, 1.58f, -1.70f), 38f);
                    return true;
                case "S_VENUE_MIDARU":
                    FocusVenueSpeaker("midaru");
                    return true;
                case "S_VENUE_AODARU":
                    FocusVenueSpeaker("aodaru");
                    return true;
                case "S_VENUE_KIDARU":
                    FocusVenueSpeaker("kidaru");
                    return true;
                case "S_VENUE_AKA":
                    FocusVenueSpeaker("akadaru");
                    return true;
                case "S_VENUE_HEBI":
                    if (!hideHebidaru) SetVenueHebidaruVisible(true);
                    FocusVenueSpeaker("hebidaru");
                    return true;
                default:
                    return false;
            }
        }

        // 会話の背景にする（5人固定空間。試合後は看板を非表示にし、夕暮れライティング＆別アングルへ切替）
        public void ShowVenueConversation(bool after, bool sunset = false, bool hideHebidaru = false)
        {
            BuildVenue();
            Show();
            StopDialogueFade();
            m_stageMode = false;
            m_finalMode = false;
            m_nightRoomMode = false;
            m_venueMode = true;
            m_venueAfterMode = after;
            m_venueHideHebidaru = hideHebidaru;
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            SetNightRoom(false);
            ResetDialogueGazeState();
            ResetVenueMemberFaces();

            // 試合後（after）は自校看板を非表示にして試合前と差別化する
            if (m_venueSignRoot != null) m_venueSignRoot.gameObject.SetActive(!after);

            m_camera.clearFlags = CameraClearFlags.SolidColor;
            m_camera.backgroundColor = sunset
                ? new Color(0.78f, 0.48f, 0.32f)
                : new Color(0.62f, 0.76f, 0.92f);
            m_camera.farClipPlane = 120f;
            if (m_venueSky != null)
                m_venueSky.GetComponent<Renderer>().sharedMaterial = sunset ? m_skySunset : m_skyDay;
            ApplyVenueLighting(true, sunset);
            SetSunset(sunset);
            SetCinema(true);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);

            // 最初の行のショット／キューを暗転明け前から適用しておく（1フレーム目の画飛びを防ぐ）
            StoryLine firstLine = null;
            var lines = m_chapter != null ? (after ? m_chapter.after : m_chapter.before) : null;
            if (lines != null)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    if (lines[i] != null) { firstLine = lines[i]; break; }
                }
            }
            bool useCh3After = after && hideHebidaru;
            if (useCh3After)
            {
                SetVenueCh3AfterCast(snap: true);
                if (firstLine != null && firstLine.cue == "ch3_after_exhausted")
                    SetVenueAfterExhausted(true, immediate: true);
            }
            else
            {
                bool hebiInitiallyVisible = !hideHebidaru && (after
                    || (firstLine != null && (firstLine.cue == "hebi_enter" || firstLine.cue == "venue_2shot"
                        || (!string.IsNullOrEmpty(firstLine.shot) && (firstLine.shot.Contains("2SHOT") || firstLine.shot.Contains("HEBI") || firstLine.shot.Contains("VS_"))))));
                SetVenueFixedCast(hebiInitiallyVisible, snap: true);
            }

            if (firstLine != null && TryApplyVenueShot(firstLine.shot, hideHebidaru))
            {
                ApplyDialogueExpressions(firstLine);
                ApplyDialogueGazeAndMotion(firstLine, snap: true);
            }
            else
            {
                if (useCh3After) TryApplyVenueShot("S_CH3_AFTER_GROUP", hideHebidaru);
                else if (after && !hideHebidaru) TryApplyVenueShot("S_CH2_AFTER_2SHOT", hideHebidaru);
                else SetVenueGroup();
                if (firstLine != null)
                {
                    ApplyDialogueExpressions(firstLine);
                    ApplyDialogueGazeAndMotion(firstLine, snap: true);
                }
            }
        }

        // 話者にカメラを寄せる（顔正面から頭部が見切れない高さで映す。見つからなければ4人の引き画）
        public void FocusVenueSpeaker(string speakerId)
        {
            if (!m_venueMode || !m_visible || m_venueRoot == null) return;
            if (string.IsNullOrEmpty(speakerId) || !m_venueMembers.TryGetValue(speakerId, out var member)
                || member == null || member.root == null || !member.root.gameObject.activeInHierarchy)
            {
                SetVenueGroup();
                return;
            }
            Transform t = member.root;
            Vector3 forward = t.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.back;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward).normalized;
            Vector3 headPos = member.head != null ? member.head.position : t.position + Vector3.up * 1.95f;
            // 本編モデルの頭中心(y=1.95)が会話帯より上のフレーム中央に来るよう正面斜めから寄る
            Vector3 camPos = t.position + forward * 3.15f + right * 0.22f + Vector3.up * 2.02f;
            Vector3 lookPos = headPos + Vector3.down * 0.42f;
            SetShot(lt => camPos, lt => lookPos, 39f);
        }

        void SetVenueWide()
        {
            SetShot(lt => V(0f, 3.2f, -11.5f), lt => V(0f, 2.5f, 3.5f), 50f);
        }

        void SetVenueGroup()
        {
            // 顔と看板が会話帯の上に収まり、頭が見切れない引き画
            SetShot(lt => V(-0.15f, 2.05f, -5.80f), lt => V(-0.10f, 1.48f, 0.85f), 46f);
        }

        //========================================
        // 最終章：控室（部室セット）→ 決勝の舞台
        //========================================

        Transform Prop(string name, Transform parent, Vector3 localPos, Vector3 size, Material mat, float yaw = 0f)
        {
            var t = ToyKit.Primitive(PrimitiveType.Cube, name, parent);
            t.localPosition = localPos;
            t.localScale = size;
            t.localRotation = Quaternion.Euler(0f, yaw, 0f);
            t.GetComponent<Renderer>().sharedMaterial = mat;
            return t;
        }

        void UseRoomCamera()
        {
            if (m_camera == null) return;
            m_camera.clearFlags = CameraClearFlags.SolidColor;
            m_camera.backgroundColor = new Color(0.09f, 0.07f, 0.08f);
            m_camera.farClipPlane = 120f;
        }

        void UseStageCamera()
        {
            if (m_camera == null) return;
            m_camera.clearFlags = CameraClearFlags.Skybox;
            m_camera.farClipPlane = 120f;
        }

        Member RoomMember(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            return m_roomMembers.TryGetValue(id, out var m) && m != null && m.root != null ? m : null;
        }

        void PlaceRoomMember(string id, Vector3 localPos, float yaw)
        {
            var m = RoomMember(id);
            if (m == null) return;
            m.basePos = localPos;
            m.root.localPosition = localPos;
            m.root.localRotation = Quaternion.Euler(0f, yaw, 0f);
        }

        void HideRoomMember(string id)
        {
            var m = RoomMember(id);
            if (m != null) m.root.gameObject.SetActive(false);
        }

        // 相手2人（いわ・へび）が待っている画
        void SetStageRivals(StoryChapter chapter)
        {
            UseStageCamera();
            string firstId = chapter != null && chapter.cutscene != null ? chapter.cutscene.rival : null;
            var cpu = chapter != null ? chapter.cpu : null;
            if (string.IsNullOrEmpty(firstId) && cpu != null && cpu.Count > 0) firstId = cpu[0].character;
            // 2人目は、章データの cpu の並びで rival の次の人（第1章の決勝なら、いわ→へび）
            string secondId = null;
            if (cpu != null && cpu.Count > 1)
            {
                for (int i = 0; i < cpu.Count; i++)
                {
                    if (cpu[i] == null || cpu[i].character != firstId) continue;
                    secondId = cpu[(i + 1) % cpu.Count].character;
                    break;
                }
            }
            var a = FindPlayer(firstId);
            var b = FindPlayer(secondId);
            if (m_stageConvRoot != null && m_stageConvRoot.gameObject.activeInHierarchy
                && !string.IsNullOrEmpty(firstId) && !string.IsNullOrEmpty(secondId)
                && m_stageMembers.TryGetValue(firstId, out var ma) && ma != null && ma.root != null
                && m_stageMembers.TryGetValue(secondId, out var mb) && mb != null && mb.root != null)
            {
                Vector3 paCast = ma.root.position;
                Vector3 pbCast = mb.root.position;
                Vector3 midCast = (paCast + pbCast) * 0.5f;
                Vector3 camPosCast = midCast + new Vector3(-3.6f, 2.35f, -3.4f);
                SetShot(lt => camPosCast, lt => midCast + Vector3.up * 1.45f, 40f);
                return;
            }
            if (a == null || a.Character == null || b == null || b.Character == null || b == a) { SetStageWide(); return; }

            Vector3 pa = a.Character.transform.position;
            Vector3 pb = b.Character.transform.position;
            Vector3 mid = (pa + pb) * 0.5f;
            Vector3 toCenter = W(0f, 0f, 0f) - mid;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude < 0.01f) toCenter = Vector3.forward;
            toCenter.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, toCenter).normalized;
            // 2人の間が離れていても、両方が入る距離にする
            float separation = Vector3.Distance(pa, pb);
            float distance = Mathf.Clamp(separation * 0.8f + 3.5f, 6f, 15f);
            Vector3 cameraPos = mid + toCenter * distance + side * (distance * 0.3f)
                + Vector3.up * (2.4f + distance * 0.12f);
            var match = Nakahira.DarumaMatch.Current;
            if (match != null && match.StageArea != null)
            {
                Vector3 clamped = match.StageArea.Clamp(cameraPos, 1.5f);
                clamped.y = cameraPos.y;
                cameraPos = clamped;
            }
            SetShot(lt => cameraPos, lt => mid + Vector3.up * 1.0f, 45f);
        }

        void ApplyFinalShot(StoryChapter chapter, StoryShot shot)
        {
            switch (shot.view)
            {
                case "faceoff":
                    SetStageFaceoff(chapter);
                    break;
                case "rivals":
                    SetStageRivals(chapter);
                    break;
                case "rival":
                    UseStageCamera();
                    SetStageRival(chapter);
                    break;
                case "runner":
                    UseStageCamera();
                    BeginRunner(chapter, shot.seconds);
                    SetStageRunner();
                    break;
                default:
                    UseStageCamera();
                    SetStageWide();
                    break;
            }
            string caption = string.IsNullOrEmpty(shot.caption)
                ? (chapter != null && chapter.cutscene != null ? chapter.cutscene.caption : null)
                : shot.caption;
            SetCaptionText(caption);
            SetCaption(!string.IsNullOrEmpty(caption));
        }

        // 王座決定戦：あつだるとだるきんぐが1対1で向かい合う画
        void SetStageFaceoff(StoryChapter chapter)
        {
            UseStageCamera();
            string playerId = chapter != null && !string.IsNullOrEmpty(chapter.playerCharacter) ? chapter.playerCharacter : "akadaru";
            string rivalId = chapter != null && chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.rival)
                ? chapter.cutscene.rival
                : (chapter != null && chapter.cpu != null && chapter.cpu.Count > 0 ? chapter.cpu[0].character : "daruking");

            Vector3 pa, pb;
            if (m_stageConvRoot != null && m_stageConvRoot.gameObject.activeInHierarchy
                && m_stageMembers.TryGetValue(playerId, out var ma) && ma != null && ma.root != null
                && m_stageMembers.TryGetValue(rivalId, out var mb) && mb != null && mb.root != null)
            {
                pa = ma.root.position;
                pb = mb.root.position;
                Vector3 midCast = (pa + pb) * 0.5f;
                Vector3 camPosCast = midCast + new Vector3(0f, 2.25f, -5.2f);
                MoveStageCamera("FACEOFF", camPosCast, midCast + Vector3.up * 1.38f, 40f, immediate: string.IsNullOrEmpty(m_currentStageShotKey));
                return;
            }

            var a = FindPlayer(playerId);
            var b = FindPlayer(rivalId);
            if (a == null || a.Character == null || b == null || b.Character == null || a == b)
            {
                SetStageWide();
                return;
            }

            pa = a.Character.transform.position;
            pb = b.Character.transform.position;
            Vector3 mid = (pa + pb) * 0.5f;
            Vector3 ab = pb - pa;
            ab.y = 0f;
            if (ab.sqrMagnitude < 0.01f) ab = Vector3.right;
            ab.Normalize();
            // 2人を結ぶ線に対して少し斜め横から捉える（両方が見栄えよく収まるアングル）
            Vector3 side = Vector3.Cross(Vector3.up, ab).normalized;
            if (side.z > 0f) side = -side;
            float separation = Vector3.Distance(pa, pb);
            float distance = Mathf.Clamp(separation * 0.85f + 3.2f, 5.5f, 14.5f);
            Vector3 cameraPos = mid + side * distance - ab * (distance * 0.16f) + Vector3.up * (2.1f + distance * 0.10f);
            var match = Nakahira.DarumaMatch.Current;
            if (match != null && match.StageArea != null)
            {
                Vector3 clamped = match.StageArea.Clamp(cameraPos, 1.2f);
                clamped.y = cameraPos.y;
                cameraPos = clamped;
            }
            SetShot(lt => cameraPos, lt => mid + Vector3.up * 1.05f, 44f);
        }

        // 王座決定戦のカットシーン（決勝の舞台全景 → 向かい合うあつだるとだるきんぐ）。A：つぎへ／B：スキップ
        public IEnumerator PlayFinalIntro(StoryChapter chapter)
        {
            BuildCh4FinalsSet();
            BuildStageConversationCast();
            if (m_stageConvRoot != null && m_stageMembers.Count > 0)
            {
                m_stageConvRoot.position = new Vector3(0f, FindStageFloorY(), 0f);
                m_stageConvRoot.gameObject.SetActive(true);
                HideMatchVisualsForStageConv();
            }
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);
            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = true;
            m_venueMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_nightRoomMode = false;
            m_finalMode = true;
            m_finalScene = "stage";
            StopDialogueFade();
            Show();
            UseStageCamera();
            SetDarkMood(false);
            SetCh4FinalsMood(false);
            m_fadeGroup.alpha = 1f;
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetMemory(false);
            SetCinema(false);
            SetStageWide();
            string defaultCaption = chapter != null && chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.caption)
                ? chapter.cutscene.caption
                : "王座決定戦";
            SetCaptionText(defaultCaption);
            yield return FadeTo(0f, 0.5f);
            SetCaption(!string.IsNullOrEmpty(defaultCaption));

            var shots = chapter != null && chapter.cutscene != null ? chapter.cutscene.shots : null;
            if (shots == null || shots.Count == 0)
            {
                UseStageCamera();
                SetStageWide();
                yield return Hold(3.0f);
                if (!m_skipped) { SetStageFaceoff(chapter); yield return Hold(3.4f); }
            }
            else
            {
                foreach (var shot in shots)
                {
                    if (shot == null) continue;
                    ApplyFinalShot(chapter, shot);
                    yield return Hold(Mathf.Max(0.5f, shot.seconds));
                    if (m_skipped) break;
                }
            }

            SetCaption(false);
            if (!m_skipped)
            {
                SetCinema(true);
                yield return FadeTo(0.65f, 0.5f);
                var card = (RectTransform)m_titleGroup.transform;
                card.localScale = Vector3.one * 1.06f;
                SetTitle(true);
                yield return Tween(0.8f, u => card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, u));
                yield return Hold(1.4f);
                SetTitle(false);
            }

            yield return FinishFinalIntro();
        }

        IEnumerator FinishFinalIntro()
        {
            m_opening = false;
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            SetMemory(false);
            SetCinema(false);
            m_baseScale = 1f;
            m_advance = false;
            WasSkipped = m_skipped;
            yield return FadeTo(1f, 0.35f);
            // 画面が完全に黒くなってから会話用配置・視線へ切り替える
            RestoreRunner();
            RestoreStageIntroCast();
            ShowFinalConversation(true, false);
            yield return FadeTo(0f, 0.6f);
            m_skipped = false;
        }

        // 最終章の会話の背景。stageSide=true で王座決定戦の舞台、false で部室セットへ切り替える
        public void ShowFinalConversation(bool stageSide, bool sunset = false)
        {
            BuildCh4FinalsSet();
            Show();
            StopDialogueFade();
            m_finalMode = true;
            m_venueMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = false;
            m_nightRoomMode = false;
            m_stageMode = stageSide;
            m_finalScene = stageSide ? "stage" : "room";
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            m_currentStageShotKey = null;
            SetDarkMood(false);
            SetNightRoom(false);
            SetCinema(true);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);
            if (m_doll != null) m_doll.gameObject.SetActive(false);

            if (stageSide)
            {
                BuildStageConversationCast();
                if (m_stageConvRoot != null)
                {
                    m_stageConvRoot.position = new Vector3(0f, FindStageFloorY(), 0f);
                    m_stageConvRoot.gameObject.SetActive(true);
                }
                HideMatchVisualsForStageConv();
                foreach (var kv in m_stageMembers)
                {
                    if (kv.Value != null && kv.Value.face != null) kv.Value.face.ResetToNormal();
                }
                ResetDialogueGazeState();
                ClearAllLookAt(immediate: true);
                UseStageCamera();
                SetCh4FinalsMood(sunset);
                SetStageFaceoff(m_chapter);
                StoryLine firstLine = null;
                var lines = m_chapter != null ? (sunset ? m_chapter.after : m_chapter.before) : null;
                if (lines != null)
                {
                    foreach (var l in lines)
                    {
                        if (l != null && !l.HasChoice) { firstLine = l; break; }
                    }
                }
                if (firstLine != null)
                {
                    ApplyDialogueExpressions(firstLine);
                    ApplyLineCameraZoom(firstLine);
                    ApplyDialogueGazeAndMotion(firstLine, snap: true);
                }
            }
            else
            {
                ResetDialogueGazeState();
                ClearAllLookAt(immediate: true);
                UseRoomCamera();
                SetSunset(sunset);
                SetRoomMembersVisible(true);
                ApplyConversationShot("S_ROOM_WIDE");
            }
        }

        // 舞台 ⇔ 部室。暗転して切り替える
        public IEnumerator SwitchFinalScene(string scene, float fade = 0.4f)
        {
            if (scene == m_finalScene) yield break;
            yield return FadeTo(1f, fade);
            if (scene == "stage") ShowFinalConversation(true);
            else ShowFinalConversation(false);
            yield return FadeTo(0f, fade + 0.15f);
        }

        // 会話の1行が始まったときのカメラ処理。
        //  ・行に shot（ショットID）が指定されていれば、そのショットへ切り替える
        //  ・会場モード（m_venueMode）中に話者ショット（S_AKA / S_AO / S_MI / S_KIDARU）が指定された場合は会場側の該当キャラへ寄せる
        //  ・cue が指定されていれば、プロローグ／通常会話ともに暗転・明転などの演出キューを実行する
        //  ・shot が空なら、第2章・最終章は従来どおり話者へ寄せ、序章・第1章は直前のショットを維持する
        public void OnDialogueLine(StoryLine line)
        {
            if (!m_visible) return;
            // 前の行の未発火な遅延ワンショットVFXは、次の行へ進んだ時点でキャンセルする
            if (m_vfxPlayer != null) m_vfxPlayer.CancelPendingDelayed();

            // プロローグ等で fx_fade が vfxCues に指定されている場合は、既存の m_fadeGroup 暗転を委譲して二重暗転を防ぐ
            if (m_arenaMode && HasFadeVfxCue(line))
            {
                m_preludeFadeDelegatedToVfx = true;
            }

            OnDialogueLineCore(line);

            if (line != null && !string.IsNullOrEmpty(line.cue))
            {
                TryDispatchVfxCue(line.cue);
            }
            if (line != null && line.vfxCues != null && line.vfxCues.Count > 0)
            {
                DispatchStructuredVfxCues(line, "start");
            }
        }

        // 行の文字送り完了時に呼ぶ（聞き手のうなずき＋vfxCues の timing="end" を発火）
        public void OnDialogueLineTextCompleted(StoryLine line)
        {
            if (!m_visible || line == null) return;
            TriggerDialogueLineCompletedMotion(line);
            if (line.vfxCues == null || line.vfxCues.Count == 0) return;
            DispatchStructuredVfxCues(line, "end");
        }

        // Bスキップ時：未発火の遅延キューと再生中エフェクトを止め、暗転が残っていれば解除する
        public void OnDialogueSkipped()
        {
            if (m_preludeBlackoutCleanupRoutine != null)
            {
                StopCoroutine(m_preludeBlackoutCleanupRoutine);
                m_preludeBlackoutCleanupRoutine = null;
            }
            if (m_vfxPlayer != null)
            {
                m_vfxPlayer.CancelPendingDelayed();
                m_vfxPlayer.ClearFadeIfActive(0.2f);
            }
        }

        // 会話終了後の後始末（未発火の遅延キャンセル＋残存暗転・パーティクルの整理）
        public void CleanupVfxAfterDialogue(bool clearImmediate = false)
        {
            if (m_preludeBlackoutCleanupRoutine != null)
            {
                StopCoroutine(m_preludeBlackoutCleanupRoutine);
                m_preludeBlackoutCleanupRoutine = null;
            }
            if (m_vfxPlayer != null)
            {
                m_vfxPlayer.StopAll(clearImmediate);
            }
            m_preludeFadeDelegatedToVfx = false;
        }

        public void SetVfxPaused(bool paused)
        {
            if (m_vfxPlayer != null) m_vfxPlayer.SetPaused(paused);
        }

        StoryEffectPlayer EnsureVfxPlayer()
        {
            if (m_vfxPlayer == null)
            {
                m_vfxPlayer = StoryEffectPlayer.Create(transform, this);
            }
            return m_vfxPlayer;
        }

        static bool HasFadeVfxCue(StoryLine line)
        {
            if (line == null || line.vfxCues == null) return false;
            for (int i = 0; i < line.vfxCues.Count; i++)
            {
                var c = line.vfxCues[i];
                if (c == null) continue;
                string act = string.IsNullOrEmpty(c.action) ? "play" : c.action.Trim().ToLowerInvariant();
                if (act == "fade_in" || act == "fade_out") return true;
                if (!string.IsNullOrEmpty(c.key) && (c.key == "fx_fade" || c.key == "vfx:fx_fade")) return true;
            }
            return false;
        }

        void DispatchStructuredVfxCues(StoryLine line, string targetTiming)
        {
            if (line == null || line.vfxCues == null) return;
            var player = EnsureVfxPlayer();
            for (int i = 0; i < line.vfxCues.Count; i++)
            {
                var c = line.vfxCues[i];
                if (c == null) continue;
                string timing = string.IsNullOrEmpty(c.timing) ? "start" : c.timing.Trim().ToLowerInvariant();
                if (timing != targetTiming) continue;
                player.ExecuteCue(c, ResolveVfxPosition);
            }
        }

        // 汎用位置解決：
        //  1) cue.useScreenPos == true → 画面正規化座標（左下0,0〜右上1,1）をカメラ前方へ投影
        //  2) 章データ vfxAnchors に同名定義があり useScreenPos == true → 正規化座標を投影（静止画差し替え用）
        //  3) 3Dセットの名前付きアンカー（king_blocks / stage_center 等）＋ offset
        Vector3 ResolveVfxPosition(StoryVfxCue cue)
        {
            if (cue == null) return ResolveCurrentVfxWorldPos();

            if (cue.useScreenPos && m_camera != null)
            {
                float depth = cue.screenDepth > 0.1f ? cue.screenDepth : 6.0f;
                return m_camera.ViewportToWorldPoint(new Vector3(cue.screenX, cue.screenY, depth));
            }

            StoryVfxAnchor chapterAnchor = m_chapter != null ? m_chapter.FindVfxAnchor(cue.anchor) : null;
            if (chapterAnchor != null && chapterAnchor.useScreenPos && m_camera != null)
            {
                float depth = chapterAnchor.screenDepth > 0.1f ? chapterAnchor.screenDepth : 6.0f;
                return m_camera.ViewportToWorldPoint(new Vector3(chapterAnchor.screenX, chapterAnchor.screenY, depth)) + cue.offset;
            }

            Vector3 basePos = ResolveNamedAnchorWorldPos(cue.anchor);
            if (chapterAnchor != null) basePos += chapterAnchor.offset;
            return basePos + cue.offset;
        }

        Vector3 ResolveNamedAnchorWorldPos(string anchorName)
        {
            if (string.IsNullOrEmpty(anchorName)) return ResolveCurrentVfxWorldPos();
            switch (anchorName.Trim())
            {
                case "king_blocks":
                    return ArenaOrigin + new Vector3(2.3f, 0.5f, 0f);
                case "stage_center":
                    return m_arenaMode
                        ? ArenaOrigin + new Vector3(-0.15f, 0.22f, 0.15f)
                        : Vector3.zero;
                case "arena_center":
                    return ArenaOrigin + new Vector3(0f, 0.5f, 0f);
                case "room_center":
                    return SetOrigin + new Vector3(0f, 1.0f, 1.2f);
                case "parry_point":
                    return FinalEndingOrigin + new Vector3(-1.25f, 1.35f, 0f);
                case "throne_pos":
                    return FinalEndingOrigin + new Vector3(2.85f, 1.25f, 0f);
                case "bad_corrupt":
                    return FinalEndingOrigin + new Vector3(40.0f, 1.05f, 0f);
                case "bad_collapse":
                    return FinalEndingOrigin + new Vector3(80.0f, 1.25f, 0f);
                case "camera_look":
                    return ResolveCurrentVfxWorldPos();
                default:
                    Debug.LogWarning($"[StoryVfx] 未定義のアンカー名 '{anchorName}' です。現在のカメラ注視点を使用します。");
                    return ResolveCurrentVfxWorldPos();
            }
        }

        // 台本の cue に含まれる vfx:<key> / vfx_stop:<key> / vfx_stop_all を再生・停止する。
        // 既存の cue（blackout / tower_collapse 等）には一切影響しない。
        void TryDispatchVfxCue(string cue)
        {
            if (string.IsNullOrEmpty(cue) || !cue.Contains("vfx")) return;
            Vector3 spawnPos = ResolveCurrentVfxWorldPos();
            EnsureVfxPlayer().TryHandleCue(cue, null, spawnPos);
        }

        Vector3 ResolveCurrentVfxWorldPos()
        {
            if (m_camLook != null)
            {
                return m_camLook(Mathf.Max(0f, m_time - m_shotStart));
            }
            if (m_camera != null)
            {
                return m_camera.transform.position + m_camera.transform.forward * 3.5f;
            }
            return SetOrigin;
        }

        void OnDialogueLineCore(StoryLine line)
        {
            if (m_ch4FinalMode)
            {
                HandleCh4DialogueLine(line);
                return;
            }
            if (m_finalMode)
            {
                HandleFinalDialogueLine(line);
                return;
            }
            if (line != null && !string.IsNullOrEmpty(line.shot))
            {
                if (m_stageMode)
                {
                    ApplyStageConversationShot(line.shot, line.speaker, immediate: false);
                }
                else if (m_venueMode)
                {
                    if (line.cue == "hebi_enter" || line.cue == "venue_2shot") SetVenueHebidaruVisible(true);
                    else if (line.cue == "hebi_hide") SetVenueHebidaruVisible(false);

                    if (!TryApplyVenueShot(line.shot, m_venueHideHebidaru))
                    {
                        if (TryResolveSpeakerFromShot(line.shot, out string shotSpeaker))
                            FocusVenueSpeaker(shotSpeaker);
                        else
                            FocusVenueSpeaker(line.speaker);
                    }
                }
                else
                {
                    ApplyConversationShot(line.shot);
                }
                ApplyLineCameraZoom(line);
                if (!m_arenaMode)
                {
                    ApplyDialogueExpressions(line);
                    ApplyDialogueGazeAndMotion(line, snap: false);
                }
                if (!string.IsNullOrEmpty(line.cue))
                {
                    if (m_arenaMode) ApplyPreludeCue(line.cue);
                    else ApplyDialogueCue(line.cue);
                }
                return;
            }
            if (!m_arenaMode)
            {
                ApplyDialogueExpressions(line);
                ApplyDialogueGazeAndMotion(line, snap: false);
            }
            ApplyLineCameraZoom(line);
            if (line != null && !string.IsNullOrEmpty(line.cue))
            {
                if (m_arenaMode) ApplyPreludeCue(line.cue);
                else ApplyDialogueCue(line.cue);
                if (m_arenaMode) return;
            }
            if (m_stageMode)
            {
                string spk = line != null && !line.direction ? line.speaker : null;
                FocusStageConversationSpeaker(spk, immediate: false);
            }
            else if (m_venueMode || m_finalMode)
            {
                FocusSpeaker(line != null ? line.speaker : null);
            }
        }

        void ApplyLineCameraZoom(StoryLine line)
        {
            if (line == null || line.cameraZoom <= 0f) return;
            m_shotZoomAmount = Mathf.Clamp(line.cameraZoom, 0f, 15f);
            m_shotZoomDuration = line.autoAdvanceSeconds > 0.05f ? line.autoAdvanceSeconds : 3.2f;
        }

        void ApplyDialogueExpressions(StoryLine line)
        {
            if (line == null) return;
            var dict = ActiveDialogueMemberDict();
            if (!string.IsNullOrEmpty(line.speaker) && !string.IsNullOrWhiteSpace(line.expression))
            {
                if (dict.TryGetValue(line.speaker, out var spk) && spk != null && spk.face != null)
                    spk.face.SetExpression(line.expression);
            }
            if (line.faces != null)
            {
                for (int i = 0; i < line.faces.Count; i++)
                {
                    var ov = line.faces[i];
                    if (ov == null || string.IsNullOrEmpty(ov.characterId) || string.IsNullOrWhiteSpace(ov.expression)) continue;
                    if (dict.TryGetValue(ov.characterId, out var mem) && mem != null && mem.face != null)
                        mem.face.SetExpression(ov.expression);
                }
            }
        }

        bool m_speakTiltToggle;

        Dictionary<string, Member> ActiveDialogueMemberDict()
        {
            if (m_stageMode || ((m_ch4FinalMode || m_finalMode) && m_finalScene == "stage" && m_stageMembers.Count > 0))
                return m_stageMembers;
            return m_venueMode ? m_venueMembers : m_roomMembers;
        }

        void ResetDialogueGazeState()
        {
            m_currentDialogueSpeaker = "";
            m_lastDialogueSpeaker = "";
            m_lastDialogueListener = "";
            m_speakTiltToggle = false;
        }

        void ClearAllLookAt(bool immediate)
        {
            foreach (var kv in m_roomMembers)
            {
                if (kv.Value != null && kv.Value.lookAt != null) kv.Value.lookAt.ClearTarget(immediate);
            }
            foreach (var kv in m_stageMembers)
            {
                if (kv.Value != null && kv.Value.lookAt != null) kv.Value.lookAt.ClearTarget(immediate);
            }
            foreach (var kv in m_venueMembers)
            {
                if (kv.Value != null && kv.Value.lookAt != null) kv.Value.lookAt.ClearTarget(immediate);
            }
            if (m_messengerLookAt != null) m_messengerLookAt.ClearTarget(immediate);
        }

        void ApplyPrologueOpeningGaze(bool snap)
        {
            var dict = m_roomMembers;
            if (!dict.TryGetValue("akadaru", out var aka) || aka == null) return;
            if (!dict.TryGetValue("kidaru", out var kidaru) || kidaru == null) return;
            Transform akaAim = aka.head != null ? aka.head : aka.root;
            Transform kidaruAim = kidaru.head != null ? kidaru.head : kidaru.root;

            foreach (var kv in dict)
            {
                var m = kv.Value;
                if (m == null || m.lookAt == null) continue;
                if (kv.Key == "kidaru") m.lookAt.SetTarget(akaAim);
                else m.lookAt.SetTarget(kidaruAim);
                if (snap) m.lookAt.SnapToTarget();
            }
        }

        bool TryResolveLookTarget(string targetId, out Transform targetTransform, out Vector3 localOffset)
        {
            targetTransform = null;
            localOffset = Vector3.zero;
            if (string.IsNullOrEmpty(targetId)) return false;

            switch (targetId)
            {
                case "old_hammer":
                    if (m_oldHammer != null)
                    {
                        targetTransform = m_oldHammer;
                        return true;
                    }
                    return false;

                case "onigiri":
                    if (m_venueMode && m_venueOnigiri != null && m_venueOnigiri.gameObject.activeInHierarchy)
                    {
                        targetTransform = m_venueOnigiri;
                        localOffset = new Vector3(0f, 0.08f, 0f);
                        return true;
                    }
                    if (m_onigiriPlate != null)
                    {
                        targetTransform = m_onigiriPlate;
                        localOffset = new Vector3(0f, 0.08f, 0f);
                        return true;
                    }
                    return false;

                case "camera":
                    if (m_camera != null)
                    {
                        targetTransform = m_camera.transform;
                        return true;
                    }
                    return false;

                case "messenger":
                    if (m_messenger != null && m_messenger.gameObject.activeInHierarchy)
                    {
                        var head = m_messenger.Find("Head");
                        targetTransform = head != null ? head : m_messenger;
                        return true;
                    }
                    return false;
            }

            var dict = ActiveDialogueMemberDict();
            if (dict.TryGetValue(targetId, out var m) && m != null && m.root != null)
            {
                targetTransform = m.head != null ? m.head : m.root;
                return true;
            }
            if (!m_venueMode && m_roomMembers.TryGetValue(targetId, out var rm) && rm != null && rm.root != null)
            {
                targetTransform = rm.head != null ? rm.head : rm.root;
                return true;
            }
            return false;
        }

        // 台詞の開始時に「聞き手全員が発話者を見る／発話者は直前の聞き手（または lookTarget）を見る」を自動適用する
        void ApplyDialogueGazeAndMotion(StoryLine line, bool snap)
        {
            if (line == null) return;
            var dict = ActiveDialogueMemberDict();
            string speaker = !string.IsNullOrEmpty(line.speaker) && !line.direction ? line.speaker : "";
            string overrideTarget = line.lookTarget;

            if (string.IsNullOrEmpty(speaker))
            {
                if (!string.IsNullOrEmpty(overrideTarget) && TryResolveLookTarget(overrideTarget, out var ot, out var oo))
                {
                    SetLookAtForAll(dict, null, null, default, ot, oo, snap);
                }
                if (!snap && !string.IsNullOrEmpty(line.motion))
                {
                    ApplySpeakerOneShotMotion(dict, "", line.motion);
                }
                return;
            }

            string speakerTargetId = overrideTarget;
            if (string.IsNullOrEmpty(speakerTargetId))
            {
                // 直前まで話していた相手（m_currentDialogueSpeaker）を最優先で向く（同じ相手が2行続けて話した直後の返答でも逸れないように）
                if (!string.IsNullOrEmpty(m_currentDialogueSpeaker) && m_currentDialogueSpeaker != speaker)
                    speakerTargetId = m_currentDialogueSpeaker;
                else if (!string.IsNullOrEmpty(m_lastDialogueSpeaker) && m_lastDialogueSpeaker != speaker)
                    speakerTargetId = m_lastDialogueSpeaker;
                else if (!string.IsNullOrEmpty(m_lastDialogueListener) && m_lastDialogueListener != speaker)
                    speakerTargetId = m_lastDialogueListener;
                else if (speaker != "akadaru" && TryResolveLookTarget("akadaru", out _, out _))
                    speakerTargetId = "akadaru";
                else if (TryResolveLookTarget("kidaru", out _, out _))
                    speakerTargetId = "kidaru";
                else if (TryResolveLookTarget("aodaru", out _, out _))
                    speakerTargetId = "aodaru";
            }

            TryResolveLookTarget(speakerTargetId, out var speakerLookTr, out var speakerLookOff);
            TryResolveLookTarget(speaker, out var listenersLookTr, out var listenersLookOff);

            SetLookAtForAll(dict, speaker, speakerLookTr, speakerLookOff, listenersLookTr, listenersLookOff, snap);

            if (!snap)
            {
                ApplySpeakerOneShotMotion(dict, speaker, line.motion);

                if (m_currentDialogueSpeaker != speaker)
                {
                    if (!string.IsNullOrEmpty(m_currentDialogueSpeaker))
                        m_lastDialogueSpeaker = m_currentDialogueSpeaker;
                    m_currentDialogueSpeaker = speaker;
                }
                if (!string.IsNullOrEmpty(speakerTargetId) && speakerTargetId != speaker)
                {
                    m_lastDialogueListener = speakerTargetId;
                }
            }
        }

        // セリフ切替冒頭で1回だけワンショットモーションを再生（完了後は微細な Idle へ自動復帰。none 時は完全静止）
        void ApplySpeakerOneShotMotion(Dictionary<string, Member> dict, string speaker, string motionTag)
        {
            string tag = string.IsNullOrWhiteSpace(motionTag) ? "" : motionTag.Trim().ToLowerInvariant();
            bool freezeAll = tag == "none";

            foreach (var kv in dict)
            {
                var m = kv.Value;
                if (m == null || m.lookAt == null || m.root == null || !m.root.gameObject.activeInHierarchy) continue;
                m.lookAt.SetMotionMode(freezeAll ? StoryCharacterLookAt.MotionMode.None : StoryCharacterLookAt.MotionMode.Idle);
            }

            if (string.IsNullOrEmpty(speaker)) return;

            StoryCharacterLookAt targetLookAt = null;
            if (speaker == "messenger" && m_messengerLookAt != null && m_messenger != null && m_messenger.gameObject.activeInHierarchy)
            {
                targetLookAt = m_messengerLookAt;
            }
            else if (dict.TryGetValue(speaker, out var spMember) && spMember != null && spMember.lookAt != null)
            {
                targetLookAt = spMember.lookAt;
            }
            if (targetLookAt == null) return;

            m_speakTiltToggle = !m_speakTiltToggle;
            float tiltSign = m_speakTiltToggle ? 1f : -1f;

            switch (tag)
            {
                case "none":
                    targetLookAt.SetMotionMode(StoryCharacterLookAt.MotionMode.None);
                    break;
                case "idle":
                    targetLookAt.SetMotionMode(StoryCharacterLookAt.MotionMode.Idle);
                    targetLookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.None);
                    break;
                case "nod":
                    targetLookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Nod, tiltSign);
                    break;
                case "react":
                    targetLookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.React, tiltSign);
                    break;
                case "appeal":
                    targetLookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Appeal, tiltSign);
                    break;
                default:
                    // 未指定時は過度な反復を抑え、話者が切り替わった瞬間のみ軽い1回の nod を行う
                    if (m_currentDialogueSpeaker != speaker)
                        targetLookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Nod, tiltSign);
                    break;
            }
        }

        void SetLookAtForAll(
            Dictionary<string, Member> dict,
            string speakerId,
            Transform speakerTarget, Vector3 speakerTargetOffset,
            Transform listenerTarget, Vector3 listenerTargetOffset,
            bool snap)
        {
            foreach (var kv in dict)
            {
                var m = kv.Value;
                if (m == null || m.lookAt == null || m.root == null || !m.root.gameObject.activeInHierarchy) continue;
                bool isSpeaker = !string.IsNullOrEmpty(speakerId) && kv.Key == speakerId;
                Transform t = isSpeaker ? speakerTarget : listenerTarget;
                Vector3 off = isSpeaker ? speakerTargetOffset : listenerTargetOffset;
                if (t != null) m.lookAt.SetTarget(t, off);
                if (snap) m.lookAt.SnapToTarget();
            }
            if (m_messengerLookAt != null && m_messenger != null && m_messenger.gameObject.activeInHierarchy)
            {
                bool isSpeaker = speakerId == "messenger";
                Transform t = isSpeaker ? speakerTarget : listenerTarget;
                Vector3 off = isSpeaker ? speakerTargetOffset : listenerTargetOffset;
                if (t != null) m_messengerLookAt.SetTarget(t, off);
                if (snap) m_messengerLookAt.SnapToTarget();
            }
        }

        // 台詞の区切りで聞き手が小さく頷く（シリアス静止や無言カット、motion 指定行では機械的な自動反復を抑止）
        void TriggerDialogueLineCompletedMotion(StoryLine line)
        {
            if (m_arenaMode) return;
            if ((m_finalMode || m_ch4FinalMode) && m_finalScene == "ending") return;
            if (line == null || line.direction || line.autoAdvanceSeconds > 0f) return;
            if (!string.IsNullOrWhiteSpace(line.motion))
            {
                string mTag = line.motion.Trim().ToLowerInvariant();
                if (mTag == "none" || mTag == "idle") return;
            }
            if (m_venueMode) return;
            string speaker = !string.IsNullOrEmpty(line.speaker) ? line.speaker : m_currentDialogueSpeaker;
            if (string.IsNullOrEmpty(speaker)) return;

            var dict = ActiveDialogueMemberDict();
            foreach (var kv in dict)
            {
                var m = kv.Value;
                if (kv.Key == speaker || m == null || m.lookAt == null || m.root == null || !m.root.gameObject.activeInHierarchy) continue;
                m.lookAt.TriggerNod();
            }
            if (speaker != "messenger" && m_messengerLookAt != null && m_messenger != null && m_messenger.gameObject.activeInHierarchy)
            {
                m_messengerLookAt.TriggerNod();
            }
        }

        static bool TryResolveSpeakerFromShot(string shotId, out string speakerId)
        {
            switch (shotId)
            {
                case "S_AKA": speakerId = "akadaru"; return true;
                case "S_AO": speakerId = "aodaru"; return true;
                case "S_MI": speakerId = "midaru"; return true;
                case "S_KIDARU": speakerId = "kidaru"; return true;
                case "S_HEBI": speakerId = "hebidaru"; return true;
                default: speakerId = null; return false;
            }
        }

        void StopDialogueFade()
        {
            if (m_dialogueFadeRoutine != null)
            {
                StopCoroutine(m_dialogueFadeRoutine);
                m_dialogueFadeRoutine = null;
            }
        }

        void ApplyDialogueCue(string cue)
        {
            switch (cue)
            {
                case "hebi_enter":
                    SetVenueHebidaruVisible(true);
                    break;

                case "hebi_hide":
                    SetVenueHebidaruVisible(false);
                    break;

                case "venue_2shot":
                    SetVenueCastLayout(true);
                    break;

                case "venue_group":
                    SetVenueCastLayout(false);
                    break;

                case "blackout":
                    IsBgmDucked = true;
                    StopDialogueFade();
                    m_dialogueFadeRoutine = StartCoroutine(FadeDialogueTo(1f, 0.45f));
                    break;

                case "keep_blackout":
                    IsBgmDucked = true;
                    StopDialogueFade();
                    if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;
                    break;

                case "lights_on":
                case "fade_in":
                case "lights_on_hammer":
                    IsBgmDucked = false;
                    StopDialogueFade();
                    m_dialogueFadeRoutine = StartCoroutine(FadeDialogueTo(0f, 0.55f));
                    break;

                case "place_old_hammer":
                    StopPlaceOldHammer(true);
                    m_placeHammerRoutine = StartCoroutine(PlaceOldHammerRoutine());
                    break;

                case "ch3_after_exhausted":
                    SetVenueAfterExhausted(true);
                    break;

                case "ch3_after_recover":
                    SetVenueAfterExhausted(false);
                    break;

                case "ch3_onigiri_show":
                    // だるげんきの疲労前傾を解除し、積み木半径(0.50m)+皿半径(0.27m)に対して十分な前方距離(0.96m)へ配置
                    if (m_venueMembers != null && m_venueMembers.TryGetValue("kidaru", out var kidaruMem) && kidaruMem != null && kidaruMem.lookAt != null)
                        kidaruMem.lookAt.SetExhausted(false, immediate: true);
                    SetVenueMemberHammerVisible("kidaru", false);
                    if (m_venueOnigiri != null)
                    {
                        m_venueOnigiri.localPosition = new Vector3(1.39f, 1.18f, 0.96f);
                        m_venueOnigiri.localRotation = Quaternion.Euler(0f, -20f, 0f);
                        m_venueOnigiri.gameObject.SetActive(true);
                    }
                    break;

                case "ch3_onigiri_eat":
                    SetVenueAfterExhausted(false);
                    SetVenueMemberHammerVisible("akadaru", false);
                    if (m_venueOnigiri != null)
                    {
                        // あつだる中心(0,0,-1.85)から前方距離0.94mを確保し積み木へのめり込みを防ぐ
                        m_venueOnigiri.localPosition = new Vector3(0.36f, 1.18f, -0.98f);
                        m_venueOnigiri.localRotation = Quaternion.Euler(0f, 12f, 0f);
                        m_venueOnigiri.gameObject.SetActive(true);
                    }
                    break;

                case "touch_old_hammer":
                    StopTouchOldHammer(false);
                    m_touchHammerRoutine = StartCoroutine(TouchOldHammerSequence());
                    break;

                case "reset_expression":
                    StopTouchOldHammer(true);
                    break;

                case "ending_evening_room":
                    StopTouchOldHammer(true);
                    ApplyConversationShot("S_EMPTY_ROOM");
                    break;
            }
        }

        void SetAkadaruFaceDark(bool dark)
        {
            m_akadaruDarkFace = dark;
            if (m_akadaruHeadRenderer == null) return;
            var mpb = new MaterialPropertyBlock();
            m_akadaruHeadRenderer.GetPropertyBlock(mpb, 0);
            mpb.SetColor("_BaseColor", dark ? new Color(0.48f, 0.44f, 0.46f) : Color.white);
            m_akadaruHeadRenderer.SetPropertyBlock(mpb, 0);
        }

        void StopPlaceOldHammer(bool visible)
        {
            if (m_placeHammerRoutine != null)
            {
                StopCoroutine(m_placeHammerRoutine);
                m_placeHammerRoutine = null;
            }
            if (m_oldHammer != null)
            {
                m_oldHammer.localPosition = OldHammerBaseLocalPos;
                m_oldHammer.gameObject.SetActive(visible);
            }
        }

        IEnumerator PlaceOldHammerRoutine()
        {
            if (m_oldHammer == null) yield break;
            m_oldHammer.gameObject.SetActive(true);
            Vector3 startPos = OldHammerBaseLocalPos + new Vector3(0f, 0.34f, -0.06f);
            m_oldHammer.localPosition = startPos;
            const float dur = 0.24f;
            float elapsed = 0f;
            while (elapsed < dur)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / dur);
                float ease = u * u * (3f - 2f * u);
                m_oldHammer.localPosition = Vector3.Lerp(startPos, OldHammerBaseLocalPos, ease);
                yield return null;
            }
            m_oldHammer.localPosition = OldHammerBaseLocalPos;
            m_placeHammerRoutine = null;
        }

        void StopTouchOldHammer(bool resetLook)
        {
            if (m_touchHammerRoutine != null)
            {
                StopCoroutine(m_touchHammerRoutine);
                m_touchHammerRoutine = null;
            }
            if (m_akadaruDarkFace) SetAkadaruFaceDark(false);
            if (m_touchHand != null) m_touchHand.gameObject.SetActive(false);
            if (resetLook && m_currentShotId != "S_OLD_HAMMER") SetDarkMood(false);
        }

        IEnumerator TouchOldHammerSequence()
        {
            SetAkadaruFaceDark(true);
            SetDarkMood(true);
            float introWait = m_time + 0.16f;
            while (m_time < introWait) yield return null;

            if (m_touchHand != null)
            {
                m_touchHand.localPosition = new Vector3(-0.34f, 0.28f, 0.06f);
                m_touchHand.gameObject.SetActive(true);
            }

            if (m_shots.TryGetValue("S_OLD_HAMMER", out var hammerShot) && hammerShot != null)
            {
                ApplyShotDefinition(hammerShot, 0.95f);
            }

            float panSec = 0.95f;
            float elapsed = 0f;
            while (elapsed < panSec)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(elapsed / panSec));
                if (m_touchHand != null)
                {
                    m_touchHand.localPosition = Vector3.Lerp(
                        new Vector3(-0.34f, 0.28f, 0.06f),
                        new Vector3(-0.34f, 0.045f, 0.04f),
                        u);
                }
                yield return null;
            }
            m_touchHammerRoutine = null;
        }

        // 序章エンディング：会話（後）の最後に夕暮れの空き部室（古い槌と長い影）を見せる
        public IEnumerator PlayEveningEndingHold(float seconds = 1.8f)
        {
            if (!m_visible) ShowConversation(true);
            StopEmptyRoomSequence();
            StopTouchOldHammer(true);
            SetSunset(true);
            SetCinema(true);
            SetDarkMood(false);
            ApplyConversationShot("S_EMPTY_ROOM");

            float elapsed = 0f;
            while (elapsed < seconds)
            {
                if (elapsed > 0.35f && (MenuInput.Cancel() || MenuInput.Submit() || MenuInput.Start()))
                    break;
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
        }

        IEnumerator FadeDialogueTo(float target, float duration)
        {
            yield return FadeTo(target, duration);
            m_dialogueFadeRoutine = null;
        }

        // 会話の話者へカメラを寄せる（章ごとの背景に合わせる）
        public void FocusSpeaker(string speakerId)
        {
            if (m_venueMode) { FocusVenueSpeaker(speakerId); return; }
            if (!m_finalMode || !m_visible) return;
            if (m_finalScene == "stage") FocusStageSpeaker(speakerId);
            else FocusRoomSpeaker(speakerId);
        }

        // 決勝の舞台：実際のキャラクターの顔が見える位置から撮る
        void FocusStageSpeaker(string speakerId)
        {
            var p = FindPlayer(speakerId);
            if (p == null || p.Character == null)
            {
                SetShot(lt => W(0f, 3.0f, -8.0f), lt => W(0f, 1.3f, 0f), 50f);
                return;
            }
            Transform t = p.Character.transform;
            Vector3 basePos = t.position;
            Vector3 forward = t.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.back;
            forward.Normalize();
            Vector3 cameraPos = basePos + forward * 3.2f + Vector3.up * 2.05f;
            // 壁の外へ出ると背景だけになるので、ステージの中へ収める。
            // 大きく動かすことになる（壁を背にしている）ときは、引きの画にする
            var match = Nakahira.DarumaMatch.Current;
            if (match != null && match.StageArea != null)
            {
                Vector3 clamped = match.StageArea.Clamp(cameraPos, 1.2f);
                clamped.y = cameraPos.y;
                if ((clamped - cameraPos).sqrMagnitude > 0.04f)
                {
                    SetShot(lt => W(0f, 3.0f, -8.0f), lt => W(0f, 1.3f, 0f), 50f);
                    return;
                }
                cameraPos = clamped;
            }
            // 会話ウィンドウ（画面下）に顔がかからないよう、少し下を注視する
            SetShot(lt => cameraPos, lt => basePos + Vector3.up * 1.10f, 40f);
        }

        // 部室：部室セットの部員の顔が見える位置から撮る
        void FocusRoomSpeaker(string speakerId)
        {
            var member = RoomMember(speakerId);
            if (member == null) { ApplyConversationShot("S_ROOM_WIDE"); return; }
            Transform t = member.root;
            Vector3 basePos = t.position;
            Vector3 forward = t.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.back;
            forward.Normalize();
            Vector3 cameraPos = basePos + forward * 2.7f + Vector3.up * 1.72f;
            // 壁の外へ出ないように、部屋の中へ収める
            Vector3 local = cameraPos - SetOrigin;
            local.x = Mathf.Clamp(local.x, -5.4f, 5.4f);
            local.z = Mathf.Clamp(local.z, -4.4f, 4.4f);
            cameraPos = SetOrigin + local;
            SetShot(lt => cameraPos, lt => basePos + Vector3.up * 1.02f, 38f);
        }

        //========================================
        // 横断幕（最終章・勝利後）
        //========================================

        void BannerBox(string name, Vector3 pos, Vector3 size, Material mat)
        {
            var t = ToyKit.Primitive(PrimitiveType.Cube, name, m_bannerRoot);
            t.localPosition = pos;
            t.localScale = size;
            t.GetComponent<Renderer>().sharedMaterial = mat;
        }

        void BuildBanner(string text)
        {
            if (m_bannerBuilt)
            {
                if (m_bannerText != null && m_bannerText.text != text) m_bannerText.text = text;
                return;
            }
            m_bannerBuilt = true;
            m_bannerRoot = new GameObject("StoryBanner").transform;

            var poleMat = ToyKit.Lit(new Color(0.45f, 0.42f, 0.4f), 0.3f);
            BannerBox("PoleL", new Vector3(-2.95f, 2.6f, 7.7f), new Vector3(0.16f, 5.2f, 0.16f), poleMat);
            BannerBox("PoleR", new Vector3(2.95f, 2.6f, 7.7f), new Vector3(0.16f, 5.2f, 0.16f), poleMat);
            BannerBox("Rod", new Vector3(0f, 5.15f, 7.7f), new Vector3(6.2f, 0.12f, 0.12f), poleMat);
            m_bannerCloth = TitleDressingKit.Quad(m_bannerRoot, "Cloth", W(0f, 4.52f, 7.66f),
                new Vector3(5.7f, 1.2f, 1f), Unlit(new Color(0.78f, 0.13f, 0.10f)));

            m_bannerText = TitleDressingKit.Text(m_bannerRoot, PresentationSettings.DefaultFont, text,
                W(0f, 4.52f, 7.60f), new Vector2(5.2f, 1.0f), 4.2f,
                new Color(1f, 0.96f, 0.86f), new Color(0.32f, 0.05f, 0.04f), 0.06f, 0f);
            m_bannerText.textWrappingMode = TextWrappingModes.Normal;
            m_bannerText.alignment = TextAlignmentOptions.Center;
            m_bannerText.lineSpacing = 4f;
        }

        // 横断幕を掲げる（上から垂れ下がる簡単な演出）。会話の最後のト書きに合わせて呼ぶ
        public void ShowBanner(string text, float seconds)
        {
            if (string.IsNullOrEmpty(text)) return;
            BuildBanner(text);
            if (m_bannerRoot != null) m_bannerRoot.gameObject.SetActive(true);
            if (m_bannerCloth != null) m_bannerCloth.localScale = new Vector3(1f, 0.04f, 1f);
            if (m_bannerText != null)
            {
                m_bannerText.text = text;
                var c = m_bannerText.color;
                c.a = 0f;
                m_bannerText.color = c;
            }
            m_bannerStart = m_time;
            m_bannerLength = 0.9f;
            m_bannerSeconds = Mathf.Max(1.5f, seconds);
            Show();
            UseStageCamera();
            SetShot(lt => W(0f, 4.4f, 1.6f), lt => W(0f, 4.75f, 7.7f), 42f);
        }

        void AnimateBanner()
        {
            if (m_bannerStart < 0f || m_bannerRoot == null) return;
            float u = Mathf.Clamp01((m_time - m_bannerStart) / m_bannerLength);
            float ease = 1f - Mathf.Pow(1f - u, 3f);
            if (m_bannerCloth != null)
                m_bannerCloth.localScale = new Vector3(1f, Mathf.Lerp(0.04f, 1f, ease), 1f);
            if (m_bannerText != null)
            {
                var c = m_bannerText.color;
                c.a = Mathf.SmoothStep(0f, 1f, ease);
                m_bannerText.color = c;
            }
            // 掲げたあとは、決めた時間だけゆっくり揺れる
            if (u >= 1f)
            {
                float elapsed = m_time - m_bannerStart;
                float sway = Mathf.Clamp01((m_bannerSeconds - elapsed) / 0.6f);
                m_bannerRoot.localRotation = Quaternion.Euler(0f, 0f, 0.5f * sway * Mathf.Sin(elapsed * 1.6f));
            }
        }

        // 第1章の会話用キャスト定義（キャラIDから立ち位置・専用カメラを引く。Stage23 のせり上がり塀 |x|>=2.85 を避けた中央フラット領域）
        readonly struct StageCastSlot
        {
            public readonly string Id;
            public readonly Vector3 Position;
            public readonly float Yaw;
            public readonly Nakahira.TumikiColor TumikiColor;
            public readonly Color FallbackColor;
            public readonly Vector3 CamPos;
            public readonly Vector3 CamLookOffset;
            public readonly float Fov;

            public StageCastSlot(string id, Vector3 pos, float yaw, Nakahira.TumikiColor tumikiColor, Color fallbackColor,
                                 Vector3 camPos, Vector3 camLookOffset, float fov)
            {
                Id = id;
                Position = pos;
                Yaw = yaw;
                TumikiColor = tumikiColor;
                FallbackColor = fallbackColor;
                CamPos = camPos;
                CamLookOffset = camLookOffset;
                Fov = fov;
            }
        }

        // 話者切替時のカメラ移動時間（短く一定の速さでテンポを崩さない）
        const float StageCameraMoveSeconds = 0.25f;

        static readonly StageCastSlot[] s_stageCastSlots = new[]
        {
            new StageCastSlot(
                "akadaru",
                new Vector3(-0.65f, 0f, 0.55f), 142f,
                Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f),
                new Vector3(0.35f, 2.20f, -2.35f), new Vector3(0f, 1.62f, 0f), 36f),
            new StageCastSlot(
                "midaru",
                new Vector3(-1.60f, 0f, 2.30f), 162f,
                Nakahira.TumikiColor.Green, new Color(0.28f, 0.62f, 0.32f),
                new Vector3(-1.80f, 2.35f, -0.65f), new Vector3(0f, 1.62f, 0f), 36f),
            new StageCastSlot(
                "aodaru",
                new Vector3(0.20f, 0f, 2.35f), 178f,
                Nakahira.TumikiColor.Blue, new Color(0.20f, 0.42f, 0.85f),
                new Vector3(0.45f, 2.35f, -0.65f), new Vector3(0f, 1.62f, 0f), 36f),
            new StageCastSlot(
                "kidaru",
                new Vector3(-2.25f, 0f, 1.05f), 150f,
                Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f),
                new Vector3(-2.60f, 2.20f, -2.00f), new Vector3(0f, 1.62f, 0f), 36f),
            new StageCastSlot(
                "iwadaru",
                new Vector3(1.95f, 0f, 0.80f), -140f,
                Nakahira.TumikiColor.Red, new Color(0.50f, 0.47f, 0.42f),
                new Vector3(0.85f, 2.20f, -2.15f), new Vector3(0f, 1.62f, 0f), 36f),
        };

        static bool TryGetStageCastSlot(string id, out StageCastSlot slot)
        {
            if (!string.IsNullOrEmpty(id))
            {
                for (int i = 0; i < s_stageCastSlots.Length; i++)
                {
                    if (s_stageCastSlots[i].Id == id)
                    {
                        slot = s_stageCastSlots[i];
                        return true;
                    }
                }
            }
            slot = default;
            return false;
        }

        // 章データ（afterMood）の指定に応じて、勝利後会話の背景の明るさ・色味を切り替える。
        // 空なら従来の章ごとの既定をそのまま維持する。
        public void ApplyAfterConversationMood(string mood)
        {
            if (string.IsNullOrEmpty(mood)) return;
            switch (mood.Trim().ToLowerInvariant())
            {
                case "bright":
                    SetDarkMood(false);
                    SetNightRoom(false);
                    SetSunset(false);
                    SetCinema(false);
                    break;
                case "sunset":
                    SetDarkMood(false);
                    SetNightRoom(false);
                    SetSunset(true);
                    SetCinema(true);
                    break;
                case "dark":
                    SetSunset(false);
                    SetDarkMood(true);
                    SetCinema(true);
                    break;
            }
        }

        // 会話の背景にする（実際のステージ中央に話者を配置し、キャラIDから話者カメラ・視線を切り替える）
        public void ShowStageConversation(bool after)
        {
            BuildStageConversationCast();
            Show();
            StopDialogueFade();
            m_stageMode = true;
            m_venueMode = false;
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_nightRoomMode = false;
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            m_currentStageShotKey = null;
            SetDarkMood(false);
            SetNightRoom(false);
            m_camera.clearFlags = CameraClearFlags.Skybox;
            m_camera.farClipPlane = 120f;
            m_sunset = after;
            SetCinema(true);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);

            if (m_stageConvRoot != null)
            {
                m_stageConvRoot.position = new Vector3(0f, FindStageFloorY(), 0f);
                m_stageConvRoot.gameObject.SetActive(true);
            }
            HideMatchVisualsForStageConv();
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);

            var lines = m_chapter != null ? (after ? m_chapter.after : m_chapter.before) : null;
            StoryLine firstLine = null;
            if (lines != null)
            {
                foreach (var l in lines)
                {
                    if (l != null && !l.HasChoice) { firstLine = l; break; }
                }
            }

            if (firstLine != null && !string.IsNullOrEmpty(firstLine.shot))
                ApplyStageConversationShot(firstLine.shot, firstLine.speaker, immediate: true);
            else if (firstLine != null && !firstLine.direction && !string.IsNullOrEmpty(firstLine.speaker))
                FocusStageConversationSpeaker(firstLine.speaker, immediate: true);
            else
                ApplyStageConversationShot("S_STAGE_WIDE", null, immediate: true);

            if (firstLine != null) ApplyDialogueGazeAndMotion(firstLine, snap: true);
        }

        static Color StageCastColorFor(string id)
        {
            switch (id)
            {
                case "kidaru": return new Color(0.95f, 0.78f, 0.18f);
                case "aodaru": return new Color(0.20f, 0.42f, 0.85f);
                case "midaru": return new Color(0.28f, 0.62f, 0.32f);
                case "iwadaru": return new Color(0.50f, 0.47f, 0.42f);
                case "hebidaru": return new Color(0.25f, 0.58f, 0.55f);
                case "daruking": return new Color(0.55f, 0.35f, 0.70f);
                default: return new Color(0.85f, 0.22f, 0.18f);
            }
        }

        static Nakahira.TumikiColor StageCastTumikiFor(string id)
        {
            switch (id)
            {
                case "kidaru": return Nakahira.TumikiColor.Yellow;
                case "aodaru": return Nakahira.TumikiColor.Blue;
                case "midaru": return Nakahira.TumikiColor.Green;
                case "hebidaru": return Nakahira.TumikiColor.Blue;
                default: return Nakahira.TumikiColor.Red;
            }
        }

        // ステージの固定床の上面 Y 座標を安全に取得する（積み木・キャラ・せり上がり壁などの動的オブジェクトを除外し宙浮きを防ぐ）
        static float FindStageFloorY()
        {
            Vector3[] probes =
            {
                new Vector3(0f, 5f, 0f),
                new Vector3(-1.8f, 5f, 0f),
                new Vector3(1.8f, 5f, 0f),
                new Vector3(0f, 5f, -1.8f),
                new Vector3(0f, 5f, 1.8f),
            };
            bool found = false;
            float bestY = 0f;
            for (int pi = 0; pi < probes.Length; pi++)
            {
                var hits = Physics.RaycastAll(probes[pi], Vector3.down, 12f, ~0, QueryTriggerInteraction.Ignore);
                if (hits == null || hits.Length == 0) continue;
                System.Array.Sort(hits, (a, b) => a.distance.CompareTo(b.distance));
                for (int hi = 0; hi < hits.Length; hi++)
                {
                    var col = hits[hi].collider;
                    if (col == null) continue;
                    // 積み木・キャラクター・幽霊・動くギミック壁などは床として採用しない
                    if (col.GetComponentInParent<Nakahira.TumikiBlock>() != null) continue;
                    if (col.GetComponentInParent<Nakahira.DarumaCharacter>() != null) continue;
                    if (col.GetComponentInParent<Nakahira.DarumaGhost>() != null) continue;
                    if (col.GetComponentInParent<Nakagawa.RisingWallGimmick>() != null) continue;
                    if (col.GetComponentInParent<Nakagawa.TumikiCannon>() != null) continue;
                    if (col.GetComponentInParent<Nakagawa.ShooterLaneGimmick>() != null) continue;
                    if (col.attachedRigidbody != null) continue;
                    if (hits[hi].normal.y < 0.7f) continue;

                    if (!found || hits[hi].point.y < bestY)
                    {
                        bestY = hits[hi].point.y;
                        found = true;
                    }
                    break;
                }
            }
            return found ? bestY : 0f;
        }

        // 第1章・第4章・最終章の会話用キャストを実ステージ中央の安全領域へ配置する（物理・AI・操作なし。会話終了時に非表示）
        void BuildStageConversationCast()
        {
            if (m_stageConvBuilt) return;
            m_stageConvBuilt = true;

            float floorY = FindStageFloorY();

            m_stageConvRoot = new GameObject("StoryStageConversationCast").transform;
            m_stageConvRoot.position = new Vector3(0f, floorY, 0f);

            var customCast = m_chapter != null ? m_chapter.stageCast : null;
            if (customCast != null && customCast.Count > 0)
            {
                for (int i = 0; i < customCast.Count; i++)
                {
                    var ov = customCast[i];
                    if (ov == null || string.IsNullOrEmpty(ov.id)) continue;
                    TryGetStageCastSlot(ov.id, out var slot);
                    Vector3 pos = ov.hasPose ? ov.position : slot.Position;
                    float yaw = ov.hasPose ? ov.yaw : slot.Yaw;
                    int stackCount = ov.id == "daruking" ? 2 : 3;
                    bool withHammer = ov.id != "daruking";
                    m_stageMembers[ov.id] = AddGameVisualMember(ov.id, pos, yaw,
                        StageCastTumikiFor(ov.id), StageCastColorFor(ov.id), m_stageConvRoot, stackCount, withHammer);
                }
            }
            else
            {
                for (int i = 0; i < s_stageCastSlots.Length; i++)
                {
                    var s = s_stageCastSlots[i];
                    m_stageMembers[s.Id] = AddGameVisualMember(s.Id, s.Position, s.Yaw,
                        s.TumikiColor, s.FallbackColor, m_stageConvRoot, 3, true);
                }
            }

            m_stageConvRoot.gameObject.SetActive(false);
        }

        // 会話キャストと試合用モデル・床上の積み木が重ならないよう、会話／カットシーン中だけ Visual を一時退避する
        void HideMatchVisualsForStageConv()
        {
            RestoreMatchVisualsForStageConv();
            var match = Nakahira.DarumaMatch.Current;
            if (match != null)
            {
                foreach (var p in match.Players)
                {
                    if (p == null || p.Character == null) continue;
                    var visual = p.Character.transform.Find("Visual");
                    if (visual != null && visual.gameObject.activeSelf)
                    {
                        visual.gameObject.SetActive(false);
                        m_hiddenMatchVisuals.Add(visual.gameObject);
                    }
                }
            }

            // ステージ初期配置の積み木（TumikiSpawner 等）がカットシーン中のキャラの足元にめり込まないよう一時非表示にする
            var blocks = FindObjectsByType<Nakahira.TumikiBlock>(FindObjectsInactive.Exclude);
            for (int i = 0; i < blocks.Length; i++)
            {
                var block = blocks[i];
                if (block == null) continue;
                var visual = block.transform.Find("Visual");
                if (visual != null && visual.gameObject.activeSelf)
                {
                    visual.gameObject.SetActive(false);
                    m_hiddenMatchVisuals.Add(visual.gameObject);
                }
            }
        }

        void RestoreMatchVisualsForStageConv()
        {
            for (int i = 0; i < m_hiddenMatchVisuals.Count; i++)
            {
                if (m_hiddenMatchVisuals[i] != null) m_hiddenMatchVisuals[i].SetActive(true);
            }
            m_hiddenMatchVisuals.Clear();
        }

        void CleanupStageConversationCast()
        {
            m_currentStageShotKey = null;
            RestoreStageIntroCast();
            if (m_stageConvRoot != null) m_stageConvRoot.gameObject.SetActive(false);
            RestoreMatchVisualsForStageConv();
        }

        // 話者切替時の短い一定速度のカメラ移動（同じ話者・ショットの連続時は動かさない）
        void MoveStageCamera(string key, Vector3 toPos, Vector3 toLook, float toFov, bool immediate)
        {
            if (!immediate && !string.IsNullOrEmpty(key) && m_currentStageShotKey == key) return;
            m_currentStageShotKey = key;

            if (!immediate && m_camera != null && m_camPos != null && m_camLook != null)
            {
                float curLt = m_time - m_shotStart;
                Vector3 fromPos = m_camPos(curLt);
                Vector3 fromLook = m_camLook(curLt);
                m_blendFromFov = m_camera.fieldOfView;
                m_blendDuration = StageCameraMoveSeconds;

                SetShot(
                    lt =>
                    {
                        float u = Mathf.Clamp01(lt / StageCameraMoveSeconds);
                        return Vector3.Lerp(fromPos, toPos, u);
                    },
                    lt =>
                    {
                        float u = Mathf.Clamp01(lt / StageCameraMoveSeconds);
                        return Vector3.Lerp(fromLook, toLook, u);
                    },
                    toFov);
            }
            else
            {
                m_blendDuration = 0f;
                SetShot(lt => toPos, lt => toLook, toFov);
            }
        }

        // 第1章の会話ショット（地の文・ト書きは南壁内側からアリーナ全体、話者ありはキャラIDごとの専用カメラへ）
        void ApplyStageConversationShot(string shotId, string speakerId, bool immediate)
        {
            Vector3 origin = m_stageConvRoot != null ? m_stageConvRoot.position : Vector3.zero;
            if (shotId == "S_STAGE_WIDE")
            {
                // Stage23 の南壁（z = -8.0）の内側からアリーナ全体と全員を見渡す
                MoveStageCamera("WIDE",
                    origin + new Vector3(0.0f, 3.65f, -6.55f),
                    origin + new Vector3(0.0f, 1.45f, 1.10f),
                    46f, immediate);
                return;
            }
            FocusStageConversationSpeaker(speakerId, immediate);
        }

        void FocusStageConversationSpeaker(string speakerId, bool immediate)
        {
            Vector3 origin = m_stageConvRoot != null ? m_stageConvRoot.position : Vector3.zero;
            if (string.IsNullOrEmpty(speakerId) || !m_stageMembers.TryGetValue(speakerId, out var member)
                || member == null || member.root == null)
            {
                ApplyStageConversationShot("S_STAGE_WIDE", null, immediate);
                return;
            }

            var ov = m_chapter != null ? m_chapter.FindStageCast(speakerId) : null;
            if (ov != null && ov.hasCamera)
            {
                Vector3 camPos = origin + ov.camPos;
                Vector3 lookPos = member.root.position + ov.camLookOffset;
                float fov = ov.fov > 5f ? ov.fov : 36f;
                MoveStageCamera("SPK:" + speakerId, camPos, lookPos, fov, immediate);
                return;
            }

            if (TryGetStageCastSlot(speakerId, out var slot))
            {
                Vector3 camPos = origin + slot.CamPos;
                Vector3 lookPos = member.root.position + slot.CamLookOffset;
                MoveStageCamera("SPK:" + speakerId, camPos, lookPos, slot.Fov, immediate);
                return;
            }

            Vector3 basePos = member.root.position;
            Vector3 headPos = member.head != null ? member.head.position : basePos + Vector3.up * 1.95f;
            Vector3 forward = member.root.forward;
            forward.y = 0f;
            if (forward.sqrMagnitude < 0.001f) forward = Vector3.back;
            forward.Normalize();

            Vector3 viewDir = (forward + Vector3.back * 0.65f).normalized;
            Vector3 fallbackCamPos = basePos + viewDir * 3.1f + Vector3.up * 2.25f;
            Vector3 fallbackLookPos = headPos + Vector3.down * 0.33f;
            MoveStageCamera("SPK:" + speakerId, fallbackCamPos, fallbackLookPos, 36f, immediate);
        }

        public void SetCaptionText(string text)
        {
            if (m_caption != null) m_caption.text = text ?? "";
        }

        static readonly (string Id, Vector3 Pos, float Yaw, string GazeId)[] s_stageIntroPoses = new[]
        {
            ("akadaru", new Vector3(-0.75f, 0f, 0.20f), 104f, "iwadaru"),
            ("aodaru",  new Vector3(-1.95f, 0f, 1.55f), 108f, "iwadaru"),
            ("midaru",  new Vector3(-2.45f, 0f, 0.20f),  95f, "iwadaru"),
            ("kidaru",  new Vector3(-2.10f, 0f,-1.25f),  80f, "akadaru"),
            ("iwadaru", new Vector3( 1.95f, 0f, 0.55f), -98f, "akadaru"),
        };

        void EnterStageIntroCast()
        {
            if (m_stageConvRoot == null) return;
            m_stageIntroCastActive = true;
            for (int i = 0; i < s_stageIntroPoses.Length; i++)
            {
                var p = s_stageIntroPoses[i];
                if (!m_stageMembers.TryGetValue(p.Id, out var m) || m == null || m.root == null) continue;
                m.basePos = p.Pos;
                m.baseRot = Quaternion.Euler(0f, p.Yaw, 0f);
                if (m.lookAt != null) m.lookAt.SetBasePose(p.Pos, m.baseRot);
                else
                {
                    m.root.localPosition = p.Pos;
                    m.root.localRotation = m.baseRot;
                }
            }
            // 対戦前のお互いを意識するよう視線を向ける
            for (int i = 0; i < s_stageIntroPoses.Length; i++)
            {
                var p = s_stageIntroPoses[i];
                if (!m_stageMembers.TryGetValue(p.Id, out var m) || m == null || m.lookAt == null) continue;
                if (m_stageMembers.TryGetValue(p.GazeId, out var target) && target != null && target.root != null)
                {
                    Vector3 aimOffset = target.head != null
                        ? target.root.InverseTransformPoint(target.head.position)
                        : new Vector3(0f, 1.65f, 0f);
                    m.lookAt.SetTarget(target.root, aimOffset);
                    m.lookAt.SnapToTarget();
                }
            }
        }

        void RestoreStageIntroCast()
        {
            if (!m_stageIntroCastActive) return;
            m_stageIntroCastActive = false;
            for (int i = 0; i < s_stageCastSlots.Length; i++)
            {
                var s = s_stageCastSlots[i];
                if (!m_stageMembers.TryGetValue(s.Id, out var m) || m == null || m.root == null) continue;
                var ov = m_chapter != null ? m_chapter.FindStageCast(s.Id) : null;
                Vector3 pos = (ov != null && ov.hasPose) ? ov.position : s.Position;
                float yaw = (ov != null && ov.hasPose) ? ov.yaw : s.Yaw;
                m.basePos = pos;
                m.baseRot = Quaternion.Euler(0f, yaw, 0f);
                if (m.lookAt != null)
                {
                    m.lookAt.ClearTarget(immediate: true);
                    m.lookAt.SetBasePose(pos, m.baseRot);
                }
                else
                {
                    m.root.localPosition = pos;
                    m.root.localRotation = m.baseRot;
                }
                var hp = m.root.Find("HammerPivot");
                if (hp != null)
                {
                    hp.localPosition = new Vector3(0.6f, 0.6f, 0f);
                    hp.localRotation = Quaternion.Euler(-30f, 0f, 0f);
                }
            }
        }

        void SetStageWide()
        {
            if (m_stageConvRoot != null && m_stageConvRoot.gameObject.activeSelf && !m_finalMode && !m_ch4FinalMode)
            {
                Vector3 origin = m_stageConvRoot.position;
                SetShot(
                    lt => Vector3.Lerp(origin + new Vector3(0f, 5.2f, -8.8f), origin + new Vector3(0f, 4.4f, -7.5f), Mathf.Clamp01(lt / 3.2f)),
                    lt => origin + new Vector3(0f, 1.25f, 0.45f),
                    48f);
                return;
            }
            // スタンドの中に入り込まないよう、競技場の内側から見下ろす
            SetShot(lt => W(0f, 15f, -8f), lt => W(0f, 1.2f, 0f), 50f);
        }

        void SetStageRunner()
        {
            Transform runner = m_runner;
            if (runner == null) { SetStageWide(); return; }
            // 走る人の顔が見えるよう、進行方向の前（北東）から斜めに撮る。全身が入る高さ・距離にする
            SetShot(lt => runner.position + new Vector3(1.8f, 2.6f, 3.0f),
                    lt => runner.position + new Vector3(0f, 1.0f, 0f), 45f);
        }

        // 黙々と素振りをするカット（第1章：あつだる）。全身と頭上余白を確保してハンマーの軌道を見せる
        void SetStageSwinger()
        {
            Transform swinger = m_runner;
            if (swinger == null) { SetStageWide(); return; }
            Vector3 target = swinger.position;
            if (m_stageConvRoot != null && m_stageConvRoot.gameObject.activeSelf && !m_finalMode && !m_ch4FinalMode)
            {
                Vector3 camFrom = target + new Vector3(1.55f, 2.30f, -3.95f);
                Vector3 camTo = target + new Vector3(1.20f, 2.15f, -3.65f);
                SetShot(
                    lt => Vector3.Lerp(camFrom, camTo, Mathf.Clamp01(lt / 4.2f)),
                    lt => target + new Vector3(0.05f, 1.18f, 0f),
                    42f);
                return;
            }
            Vector3 toCenter = W(0f, 0f, 0f) - target;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude < 0.01f) toCenter = Vector3.forward;
            toCenter.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, toCenter);
            Vector3 viewDir = (toCenter + side * 0.75f).normalized;
            Vector3 cameraPos = target + viewDir * 4.6f + Vector3.up * 2.4f;
            SetShot(lt => cameraPos, lt => target + new Vector3(0f, 0.9f, 0f), 42f);
        }

        void BeginSwinger(StoryChapter chapter)
        {
            RestoreRunner();
            string id = chapter != null && chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.runner)
                ? chapter.cutscene.runner : (chapter != null ? chapter.playerCharacter : null);

            if (m_stageConvRoot != null && m_stageConvRoot.gameObject.activeSelf
                && !string.IsNullOrEmpty(id)
                && m_stageMembers.TryGetValue(id, out var swMember)
                && swMember != null && swMember.root != null)
            {
                m_runner = swMember.root;
                m_runnerHome = swMember.basePos;
                m_runnerHomeRot = swMember.baseRot;
                m_swingerHead = swMember.head;
                if (m_swingerHead != null) m_swingerHeadBaseRot = m_swingerHead.localRotation;
                m_swingerHammer = null;
                m_swingerPivot = m_runner.Find("HammerPivot");
                if (m_swingerPivot != null)
                {
                    m_swingerHammerBasePos = m_swingerPivot.localPosition;
                    m_swingerHammerBaseRot = m_swingerPivot.localRotation;
                }
                m_runnerStart = m_time;
                m_swingerActive = true;
                return;
            }

            var player = FindPlayer(id);
            if (player == null || player.Character == null) return;

            m_runner = player.Character.transform;
            m_runnerHome = m_runner.position;
            m_runnerHomeRot = m_runner.rotation;
            // ステージ中央側へ向けてその場で素振りさせる（初期位置のままなので床の段差でも浮き沈みしない）
            Vector3 toCenter = W(0f, 0f, 0f) - m_runnerHome;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude > 0.01f) m_runner.rotation = Quaternion.LookRotation(toCenter.normalized);

            m_swingerHead = null;
            m_swingerHammer = player.Character.GetComponentInChildren<Nakahira.DarumaHammer>(true);
            m_swingerPivot = m_swingerHammer != null ? m_swingerHammer.transform : null;
            if (m_swingerHammer != null)
            {
                m_swingerHammerWasEnabled = m_swingerHammer.enabled;
                m_swingerHammerBasePos = m_swingerHammer.transform.localPosition;
                m_swingerHammerBaseRot = m_swingerHammer.transform.localRotation;
                m_swingerHammer.enabled = false;
            }
            m_runnerStart = m_time;
            m_swingerActive = true;
        }

        void SetStageRival(StoryChapter chapter)
        {
            string rivalId = chapter != null && chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.rival)
                ? chapter.cutscene.rival
                : (chapter != null && chapter.cpu != null && chapter.cpu.Count > 0 && chapter.cpu[0] != null ? chapter.cpu[0].character : null);

            if (m_stageConvRoot != null && m_stageConvRoot.gameObject.activeSelf && !m_finalMode && !m_ch4FinalMode
                && !string.IsNullOrEmpty(rivalId)
                && m_stageMembers.TryGetValue(rivalId, out var rivalMember)
                && rivalMember != null && rivalMember.root != null)
            {
                Vector3 rivalTarget = rivalMember.root.position;
                Vector3 camFrom = rivalTarget + new Vector3(-2.15f, 2.25f, -3.55f);
                Vector3 camTo = rivalTarget + new Vector3(-1.85f, 2.10f, -3.20f);
                SetShot(
                    lt => Vector3.Lerp(camFrom, camTo, Mathf.Clamp01(lt / 3.0f)),
                    lt => rivalTarget + new Vector3(0f, 1.20f, 0f),
                    40f);
                return;
            }

            var rival = FindPlayer(rivalId);
            if (rival == null || rival.Character == null) rival = FindFirstCpu();
            Vector3 target = rival != null && rival.Character != null
                ? rival.Character.transform.position
                : W(0f, 0f, 0f);
            // 相手の顔が見えるよう、相手が向いている中央側から撮る。全身が入る高さ・距離にする
            Vector3 toCenter = W(0f, 0f, 0f) - target;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude < 0.01f) toCenter = Vector3.forward;
            toCenter.Normalize();
            // 真正面だと相手のハンマーが顔を隠すので、中央側から斜め 45 度へ回す
            Vector3 side = Vector3.Cross(Vector3.up, toCenter);
            Vector3 viewDir = (toCenter + side * 0.9f).normalized;
            Vector3 cameraPos = target + viewDir * 5.5f + Vector3.up * 3.0f;
            SetShot(lt => cameraPos, lt => target + new Vector3(0f, 1.0f, 0f), 45f);
        }

        // 走る人を、実際のキャラクターで走路に出す（終わったら元の位置へ戻す）
        void BeginRunner(StoryChapter chapter, float seconds)
        {
            RestoreRunner();
            string id = chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.runner)
                ? chapter.cutscene.runner : chapter.playerCharacter;
            var player = FindPlayer(id);
            if (player == null || player.Character == null) return;

            m_runner = player.Character.transform;
            m_runnerHome = m_runner.position;
            m_runnerHomeRot = m_runner.rotation;
            m_runnerA = new Vector3(-12f, m_runnerHome.y, -5.5f);
            m_runnerB = new Vector3(12f, m_runnerHome.y, -5.5f);
            m_runner.position = m_runnerA;
            m_runner.rotation = Quaternion.LookRotation(Vector3.right);
            m_runnerStart = m_time;
            m_runnerDuration = Mathf.Max(1f, seconds);
            m_runnerActive = true;
        }

        void AnimateStage()
        {
            // カットシーン中の待機キャラにも呼吸・重心移動・ハンマーの小さな構え動きを入れ、人形のように固まらないようにする
            if (m_stageIntroCastActive && m_stageConvRoot != null && m_stageConvRoot.gameObject.activeSelf)
            {
                foreach (var kv in m_stageMembers)
                {
                    var m = kv.Value;
                    if (m == null || m.root == null) continue;
                    if (m_swingerActive && m.root == m_runner) continue;
                    float freq = kv.Key == "kidaru" ? 4.2f : (kv.Key == "iwadaru" ? 2.1f : 2.6f);
                    float ampY = kv.Key == "kidaru" ? 0.045f : 0.024f;
                    float swayRoll = kv.Key == "iwadaru" ? 3.2f : 2.2f;
                    float wave = Mathf.Sin(m_time * freq + m.phase);
                    float bob = Mathf.Abs(wave) * ampY;
                    m.root.localPosition = m.basePos + Vector3.up * bob;
                    m.root.localRotation = m.baseRot * Quaternion.Euler(
                        Mathf.Sin(m_time * (freq * 0.5f) + m.phase) * 1.5f,
                        Mathf.Cos(m_time * (freq * 0.4f) + m.phase) * 2.5f,
                        Mathf.Sin(m_time * (freq * 0.5f) + m.phase) * swayRoll);
                    var hp = m.root.Find("HammerPivot");
                    if (hp != null)
                    {
                        float heft = Mathf.Sin(m_time * (freq * 0.6f) + m.phase) * (kv.Key == "iwadaru" ? 7f : 4.5f);
                        hp.localPosition = new Vector3(0.6f, 0.6f + bob * 0.4f, 0f);
                        hp.localRotation = Quaternion.Euler(-30f + heft, 0f, 0f);
                    }
                }
            }

            if (m_swingerActive && m_runner != null)
            {
                // 1.35秒周期で「溜め・体ひねり → 踏み込み薙ぎ払い → 余韻 → 構え戻し」の全身連動素振り
                float elapsed = Mathf.Max(0f, m_time - m_runnerStart);
                const float cycle = 1.35f;
                float phase = (elapsed % cycle) / cycle;
                float yaw;
                float bodyTwist;
                float bodyLean;
                float bounceY;
                if (phase < 0.28f)
                {
                    float u = Mathf.SmoothStep(0f, 1f, phase / 0.28f);
                    yaw = Mathf.Lerp(70f, 108f, u);
                    bodyTwist = Mathf.Lerp(0f, 24f, u);
                    bodyLean = Mathf.Lerp(0f, -6f, u);
                    bounceY = -0.025f * u;
                }
                else if (phase < 0.48f)
                {
                    float u = (phase - 0.28f) / 0.20f;
                    float e = Mathf.Pow(u, 1.5f);
                    yaw = Mathf.Lerp(108f, -104f, e);
                    bodyTwist = Mathf.Lerp(24f, -30f, e);
                    bodyLean = Mathf.Lerp(-6f, 8f, e);
                    bounceY = Mathf.Sin(u * Mathf.PI) * 0.055f;
                }
                else if (phase < 0.72f)
                {
                    float u = Mathf.SmoothStep(0f, 1f, (phase - 0.48f) / 0.24f);
                    yaw = Mathf.Lerp(-104f, -85f, u);
                    bodyTwist = Mathf.Lerp(-30f, -14f, u);
                    bodyLean = Mathf.Lerp(8f, 2f, u);
                    bounceY = 0f;
                }
                else
                {
                    float u = Mathf.SmoothStep(0f, 1f, (phase - 0.72f) / 0.28f);
                    yaw = Mathf.Lerp(-85f, 70f, u);
                    bodyTwist = Mathf.Lerp(-14f, 0f, u);
                    bodyLean = Mathf.Lerp(2f, 0f, u);
                    bounceY = Mathf.Sin(u * Mathf.PI) * 0.015f;
                }

                if (m_stageIntroCastActive)
                {
                    m_runner.localPosition = m_runnerHome + Vector3.up * bounceY;
                    m_runner.localRotation = m_runnerHomeRot * Quaternion.Euler(bodyLean, bodyTwist, 0f);
                    if (m_swingerHead != null)
                        m_swingerHead.localRotation = m_swingerHeadBaseRot * Quaternion.Euler(-bodyLean * 0.5f, -bodyTwist * 0.45f, 0f);
                }

                if (m_swingerPivot != null)
                {
                    float px = m_stageIntroCastActive ? Mathf.Sin(yaw * Mathf.Deg2Rad) * 0.16f : 0f;
                    float py = m_stageIntroCastActive ? 0.55f : 0.28f;
                    float pz = m_stageIntroCastActive ? 0.26f : 0f;
                    m_swingerPivot.localPosition = new Vector3(px, py, pz);
                    m_swingerPivot.localRotation = Quaternion.Euler(0f, yaw, 0f) * Quaternion.Euler(0f, 0f, 90f);
                }
                return;
            }
            if (!m_runnerActive || m_runner == null) return;
            float cu = Mathf.Clamp01((m_time - m_runnerStart) / m_runnerDuration);
            Vector3 pos = Vector3.Lerp(m_runnerA, m_runnerB, cu);
            pos.y += Mathf.Abs(Mathf.Sin(cu * Mathf.PI * 8f)) * 0.06f;
            m_runner.position = pos;
            m_runner.rotation = Quaternion.LookRotation(Vector3.right);
            if (cu >= 1f) m_runnerActive = false;
        }

        void RestoreRunner()
        {
            if (m_swingerPivot != null)
            {
                m_swingerPivot.localPosition = m_swingerHammerBasePos;
                m_swingerPivot.localRotation = m_swingerHammerBaseRot;
                m_swingerPivot = null;
            }
            if (m_swingerHead != null)
            {
                m_swingerHead.localRotation = m_swingerHeadBaseRot;
                m_swingerHead = null;
            }
            if (m_swingerHammer != null)
            {
                m_swingerHammer.enabled = m_swingerHammerWasEnabled;
                m_swingerHammer = null;
            }
            m_swingerActive = false;
            if (m_runner != null)
            {
                if (m_stageIntroCastActive)
                {
                    m_runner.localPosition = m_runnerHome;
                    m_runner.localRotation = m_runnerHomeRot;
                }
                else
                {
                    m_runner.position = m_runnerHome;
                    m_runner.rotation = m_runnerHomeRot;
                }
            }
            m_runner = null;
            m_runnerActive = false;
        }

        static MatchPlayer FindPlayer(string characterId)
        {
            var match = Nakahira.DarumaMatch.Current;
            if (match == null || string.IsNullOrEmpty(characterId)) return null;
            foreach (var p in match.Players)
            {
                if (p != null && p.CharacterData != null && p.CharacterData.id == characterId) return p;
            }
            return null;
        }

        static MatchPlayer FindFirstCpu()
        {
            var match = Nakahira.DarumaMatch.Current;
            if (match == null) return null;
            foreach (var p in match.Players)
            {
                if (p != null && p.IsCpu) return p;
            }
            return null;
        }

        //========================================
        // ポストプロセス（回想・シネマ調）
        //========================================

        void SetMemory(bool on)
        {
            m_memory = on;
            ApplyLook();
        }

        void SetCinema(bool on)
        {
            m_cinema = on;
            ApplyLook();
        }

        void SetDarkMood(bool on)
        {
            if (m_darkMood == on) return;
            m_darkMood = on;
            ApplyLook();
        }

        void SetNightRoom(bool on)
        {
            m_nightMood = on;
            if (m_skyQuad != null)
                m_skyQuad.GetComponent<Renderer>().sharedMaterial = on ? m_skyNight : (m_sunset ? m_skySunset : m_skyDay);
            if (m_sunPatch != null) m_sunPatch.gameObject.SetActive(!on);
            if (on)
            {
                if (m_sun != null)
                {
                    m_sun.color = new Color(0.50f, 0.62f, 0.88f);
                    m_sun.intensity = 4.5f;
                }
                if (m_fill != null)
                {
                    m_fill.color = new Color(0.70f, 0.76f, 0.90f);
                    m_fill.intensity = 4.5f;
                }
            }
            else
            {
                if (m_fill != null) m_fill.color = new Color(0.75f, 0.82f, 1f);
                SetSunset(m_sunset);
            }
            if (m_cinema) ApplyLook();
        }

        void ApplyLook()
        {
            if (m_volume == null || m_ca == null) return;
            bool on = m_memory || m_cinema;
            if (m_volume.gameObject.activeSelf != on) m_volume.gameObject.SetActive(on);
            if (!on) return;

            if (m_memory)
            {
                // セピア：彩度を落として暖色の膜、周辺を暗く、光をにじませる
                m_ca.saturation.value = -55f;
                m_ca.contrast.value = -5f;
                m_ca.postExposure.value = 0.2f;
                m_ca.colorFilter.value = new Color(1f, 0.78f, 0.5f);
                m_vig.intensity.value = 0.45f;
                m_vig.color.value = new Color(0.25f, 0.15f, 0.08f);
                m_bloom.intensity.value = 0.8f;
            }
            else if (m_darkMood)
            {
                // 視線が一瞬だけ暗くなる演出（古い槌のカット）
                m_ca.saturation.value = -24f;
                m_ca.contrast.value = 10f;
                m_ca.postExposure.value = -0.35f;
                m_ca.colorFilter.value = new Color(0.84f, 0.82f, 0.88f);
                m_vig.intensity.value = 0.58f;
                m_vig.color.value = new Color(0.05f, 0.04f, 0.06f);
                m_bloom.intensity.value = 0.25f;
            }
            else if (m_nightMood)
            {
                // 夜の部室：静かで落ち着いた青みのある夜トーン
                m_ca.saturation.value = -16f;
                m_ca.contrast.value = 8f;
                m_ca.postExposure.value = -0.22f;
                m_ca.colorFilter.value = new Color(0.84f, 0.88f, 0.98f);
                m_vig.intensity.value = 0.44f;
                m_vig.color.value = new Color(0.04f, 0.05f, 0.09f);
                m_bloom.intensity.value = 0.25f;
            }
            else
            {
                // シネマ調：少しコントラストを上げて、周辺を軽く落とす
                m_ca.saturation.value = -8f;
                m_ca.contrast.value = 6f;
                m_ca.postExposure.value = 0.05f;
                m_ca.colorFilter.value = m_sunset ? new Color(1f, 0.84f, 0.68f) : Color.white;
                m_vig.intensity.value = 0.32f;
                m_vig.color.value = new Color(0.12f, 0.08f, 0.06f);
                m_bloom.intensity.value = 0.35f;
            }
        }

        void SetSunset(bool on)
        {
            m_sunset = on;
            if (m_skyQuad != null)
                m_skyQuad.GetComponent<Renderer>().sharedMaterial = on ? m_skySunset : m_skyDay;
            if (m_sun != null)
            {
                m_sun.color = on ? new Color(1f, 0.62f, 0.34f) : new Color(1f, 0.8f, 0.58f);
                m_sun.intensity = on ? 13f : 10f;
            }
            if (m_fill != null) m_fill.intensity = on ? 4f : 6f;
            if (m_sunPatch != null)
                m_sunPatch.sharedMaterial.SetColor("_BaseColor", on ? new Color(1f, 0.7f, 0.4f, 0.4f) : new Color(1f, 0.86f, 0.6f, 0.34f));
            if (m_lowSunsetLight != null)
                m_lowSunsetLight.enabled = IsPrologueChapter && on && !m_nightMood && m_currentShotId == "S_EMPTY_ROOM";
            if (m_cinema) ApplyLook();
        }

        void SetCaption(bool on)
        {
            if (m_captionGroup != null) m_captionGroup.alpha = on ? 1f : 0f;
        }

        void SetTitle(bool on)
        {
            if (m_titleGroup == null) return;
            if (on) m_titleGroup.transform.SetAsLastSibling();   // 暗転より手前に出す
            m_titleGroup.alpha = on ? 1f : 0f;
        }

        void SetHint(bool on)
        {
            if (m_hintGroup == null) return;
            m_hintGroup.gameObject.SetActive(on);
            m_hintGroup.alpha = on ? 1f : 0f;
        }

        // 右下の操作ヒントを確実に消す（GO!やメニュー移行時に残らないように）
        public void HideHint()
        {
            SetHint(false);
        }

        void Update()
        {
            if (!m_visible) return;

            // ゲームを止めていても動くように unscaled。スローはこの時計にだけ掛ける
            m_time += Time.unscaledDeltaTime * m_baseScale;

            if (m_opening)
            {
                // B：スキップ（ムービー全体）／A：つぎへ（次のカット）
                if (MenuInput.Cancel()) m_skipped = true;
                if (MenuInput.Submit() || MenuInput.Start() || MenuInput.AnyClick()) m_advance = true;
            }
            else
            {
                m_advance = false;
            }

            AnimateMembers();
            if (m_stageMode) AnimateStage();
            if (m_arenaMode) AnimateArena();
            if (m_ch4FinalMode) AnimateCh4Finals();
            if (m_finalMode) AnimateFinalEnding();
            AnimateBanner();

            if (m_camera == null || m_camPos == null) return;
            float lt = m_time - m_shotStart;
            m_camShake = Mathf.MoveTowards(m_camShake, 0f, Time.unscaledDeltaTime * 2f);
            var shake = Random.insideUnitSphere * m_camShake * 0.15f;
            var pos = m_camPos(lt) + shake;
            var look = m_camLook(lt) + shake * 0.5f;
            Vector3 dir = look - pos;
            if (dir.sqrMagnitude > 0.0001f)
            {
                m_camera.transform.position = pos;
                m_camera.transform.rotation = Quaternion.LookRotation(dir);
            }
            m_fovPunch = Mathf.MoveTowards(m_fovPunch, 0f, Time.unscaledDeltaTime * 45f);
            m_fovExpandPunch = Mathf.MoveTowards(m_fovExpandPunch, 0f, Time.unscaledDeltaTime * 28f);
            float fov = m_shotFov;
            if (m_blendDuration > 0.01f)
            {
                float u = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / m_blendDuration));
                fov = Mathf.Lerp(m_blendFromFov, m_shotFov, u);
            }
            if (m_shotZoomAmount > 0.01f)
            {
                float zu = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(lt / Mathf.Max(0.1f, m_shotZoomDuration)));
                fov -= m_shotZoomAmount * zu;
            }
            m_camera.fieldOfView = Mathf.Max(1f, fov - m_fovPunch + m_fovExpandPunch);
        }

        //========================================
        // プロローグ（八年前の槌音）：王冠大会 決勝会場
        //========================================

        Vector3 A(float x, float y, float z) => ArenaOrigin + new Vector3(x, y, z);

        Transform ArenaPrim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var t = ToyKit.Primitive(type, name, parent);
            t.localPosition = localPos;
            t.localScale = scale;
            t.localRotation = Quaternion.Euler(euler);
            t.GetComponent<Renderer>().sharedMaterial = mat;
            t.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return t;
        }

        void UseArenaCamera()
        {
            if (m_camera == null) return;
            m_camera.clearFlags = CameraClearFlags.SolidColor;
            m_camera.backgroundColor = new Color(0.025f, 0.025f, 0.04f);
            m_camera.farClipPlane = 120f;
        }

        void BuildArena()
        {
            if (m_arenaBuilt) return;
            m_arenaBuilt = true;

            m_arenaRoot = new GameObject("StoryArenaSet").transform;
            m_arenaRoot.position = ArenaOrigin;

            var darkFloorMat = ToyKit.Lit(new Color(0.28f, 0.24f, 0.20f), 0.25f);
            var towerBlockMat = ToyKit.Lit(new Color(0.36f, 0.27f, 0.19f), 0.25f);
            var towerBandMat = ToyKit.Lit(new Color(0.46f, 0.34f, 0.23f), 0.25f);
            var seatMat = ToyKit.Lit(new Color(0.12f, 0.12f, 0.16f), 0.1f);
            m_arenaAudienceBaseColor = new Color(0.04f, 0.04f, 0.06f);
            var audienceMat = Unlit(m_arenaAudienceBaseColor);
            m_arenaAudienceMat = audienceMat;
            var hammerWoodMat = ToyKit.Lit(new Color(0.45f, 0.28f, 0.15f), 0.3f);
            var hammerHeadMat = ToyKit.Lit(new Color(0.26f, 0.21f, 0.18f), 0.45f);
            Color fatherColor = new Color(0.93f, 0.27f, 0.25f);
            Color kingColor = new Color(0.55f, 0.35f, 0.70f);

            // 舞台：巨大な積み木の塔の頂上（上面 y = 0）
            ArenaPrim(PrimitiveType.Cylinder, "StageTop", m_arenaRoot, new Vector3(0f, -0.25f, 0f), new Vector3(9.6f, 0.25f, 9.6f), darkFloorMat);
            // 崩壊した積み木破片が転がるための舞台床コライダー（上面 y = 0）
            var floorColGo = new GameObject("StagePhysicsFloor");
            floorColGo.transform.SetParent(m_arenaRoot, false);
            floorColGo.transform.localPosition = new Vector3(0f, -0.5f, 0f);
            var floorBox = floorColGo.AddComponent<BoxCollider>();
            floorBox.size = new Vector3(11.5f, 1.0f, 11.5f);
            for (int tier = 0; tier < 4; tier++)
            {
                float y = -0.8f - tier * 0.9f;
                float r = 9.2f + tier * 0.6f;
                var mat = tier % 2 == 0 ? towerBlockMat : towerBandMat;
                ArenaPrim(PrimitiveType.Cylinder, "TowerTier_" + tier, m_arenaRoot, new Vector3(0f, y, 0f), new Vector3(r, 0.42f, r), mat);
            }

            // 周囲の暗い観客席段差（奥・左・右）
            for (int step = 0; step < 3; step++)
            {
                float y = 0.6f + step * 1.1f;
                float z = 8.4f + step * 1.6f;
                ArenaPrim(PrimitiveType.Cube, "StandBack_" + step, m_arenaRoot, new Vector3(0f, y, z), new Vector3(22f, 1.0f, 1.8f), seatMat);
                ArenaPrim(PrimitiveType.Cube, "StandLeft_" + step, m_arenaRoot, new Vector3(-9.2f - step * 1.5f, y, 1.5f), new Vector3(1.8f, 1.0f, 16f), seatMat);
            }

            // 客席の影（数人の観客シルエット）
            for (int i = -4; i <= 4; i++)
            {
                if (i == -3) continue;
                ArenaPrim(PrimitiveType.Sphere, "Audience_" + i, m_arenaRoot, new Vector3(i * 1.8f, 1.45f, 8.2f), new Vector3(0.75f, 0.85f, 0.75f), audienceMat);
            }

            // 客席の隅の幼きあかだる（父と同じ既存のあかだるモデル＋本編仕様の積み木＋赤鉢巻、少年サイズ）
            var boyMember = AddGameVisualMember("akadaru", new Vector3(-6.4f, 0.95f, -4.6f), 52f,
                Nakahira.TumikiColor.Red, fatherColor, m_arenaRoot, 1, false, DarumaColor.Red, true);
            boyMember.root.name = "BoySeat";
            boyMember.root.localScale = Vector3.one * 0.78f;
            m_arenaBoyShadow = boyMember.root;

            // 舞台上の父（既存のあかだるモデル＋本編仕様の積み木2段＋赤鉢巻＋ハンマー）
            var fatherMember = AddGameVisualMember("akadaru", new Vector3(-2.3f, 0f, 0f), 90f,
                Nakahira.TumikiColor.Red, fatherColor, m_arenaRoot, 2, true, DarumaColor.Red, true);
            m_arenaFatherShadow = fatherMember.root;
            m_arenaFatherHammerPivot = fatherMember.root.Find("HammerPivot");
            if (m_arenaFatherHammerPivot != null) m_arenaFatherHammerBaseRot = m_arenaFatherHammerPivot.localRotation;
            // 本編の股抜きショット準拠：最下段(Block_0)自身を撃ち出し、上段(Block_1)と頭を1段落とす
            var fBlock0 = fatherMember.root.Find("Visual/Stack/Block_0");
            var fBlock1 = fatherMember.root.Find("Visual/Stack/Block_1");
            if (fBlock0 != null)
            {
                fBlock0.SetParent(m_arenaRoot, true);
                AttachMatchTumikiEffects(fBlock0);
            }
            m_arenaFatherBlocks = new[] { fBlock0, fBlock1 };
            m_arenaFatherBlockBasePos = new[]
            {
                fBlock0 != null ? fBlock0.localPosition : new Vector3(-2.3f, 0.25f, 0f),
                fBlock1 != null ? fBlock1.localPosition : new Vector3(0f, 0.75f, 0f),
            };
            m_arenaFatherBlockBaseRot = new[]
            {
                fBlock0 != null ? fBlock0.localRotation : Quaternion.identity,
                fBlock1 != null ? fBlock1.localRotation : Quaternion.identity,
            };
            m_arenaFatherHead = fatherMember.root.Find("Visual/Head");
            m_arenaFatherHeadBasePos = m_arenaFatherHead != null ? m_arenaFatherHead.localPosition : new Vector3(0f, 1.45f, 0f);

            // 舞台上のだるきんぐ（既存のだるきんぐモデル＋マント＋剣＋本編仕様の積み木2段）
            var kingMember = AddGameVisualMember("daruking", new Vector3(2.3f, 0f, 0f), -90f,
                Nakahira.TumikiColor.Red, kingColor, m_arenaRoot, 2, true, DarumaColor.Wood, true);
            m_arenaKingMember = kingMember;
            m_arenaKingShadow = kingMember.root;
            // 連鎖崩壊の物理演出用に2段とも m_arenaRoot へ切り離し、Rigidbody＋BoxCollider を付与（初期は kinematic）
            var kBlock0 = kingMember.root.Find("Visual/Stack/Block_0");
            var kBlock1 = kingMember.root.Find("Visual/Stack/Block_1");
            if (kBlock0 != null) kBlock0.SetParent(m_arenaRoot, true);
            if (kBlock1 != null) kBlock1.SetParent(m_arenaRoot, true);
            m_arenaKingBlocks = new[] { kBlock0, kBlock1 };
            m_arenaKingBlockBodies = new Rigidbody[2];
            m_arenaKingBlockColliders = new Collider[2];
            for (int i = 0; i < 2; i++)
            {
                var kb = m_arenaKingBlocks[i];
                if (kb == null) continue;
                var box = kb.gameObject.AddComponent<BoxCollider>();
                box.size = new Vector3(1f, 2f, 1f);
                box.enabled = false;
                var rb = kb.gameObject.AddComponent<Rigidbody>();
                rb.mass = 1f;
                rb.linearDamping = 0.75f;
                rb.angularDamping = 1.1f;
                rb.useGravity = true;
                rb.isKinematic = true;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                m_arenaKingBlockColliders[i] = box;
                m_arenaKingBlockBodies[i] = rb;
            }
            // ブロック同士のランダムな引っかかりを防ぎ、毎回同じ崩れ方を再現する
            if (m_arenaKingBlockColliders[0] != null && m_arenaKingBlockColliders[1] != null)
            {
                Physics.IgnoreCollision(m_arenaKingBlockColliders[0], m_arenaKingBlockColliders[1], true);
            }
            m_arenaKingBlockBasePos = new[]
            {
                kBlock0 != null ? kBlock0.localPosition : new Vector3(2.3f, 0.25f, 0f),
                kBlock1 != null ? kBlock1.localPosition : new Vector3(2.3f, 0.75f, 0f),
            };
            m_arenaKingBlockBaseRot = new[]
            {
                kBlock0 != null ? kBlock0.localRotation : Quaternion.identity,
                kBlock1 != null ? kBlock1.localRotation : Quaternion.identity,
            };
            m_arenaKingHead = kingMember.root.Find("Visual/Head");
            m_arenaKingHeadBasePos = m_arenaKingHead != null ? m_arenaKingHead.localPosition : new Vector3(0f, 1.45f, 0f);
            m_arenaKingWeaponPivot = kingMember.root.Find("HammerPivot");
            m_arenaKingWeaponBasePos = m_arenaKingWeaponPivot != null ? m_arenaKingWeaponPivot.localPosition : new Vector3(0.6f, 0.6f, 0f);
            if (m_arenaKingWeaponPivot != null) m_arenaKingWeaponBaseRot = m_arenaKingWeaponPivot.localRotation;

            // 明転時に床を転がる一本の古い槌（あかだるの既存ハンマーモデルを使用。無ければ仮モデル）
            var floorHammer = new GameObject("FloorHammer").transform;
            floorHammer.SetParent(m_arenaRoot, false);
            floorHammer.localPosition = new Vector3(-0.15f, 0.22f, 0.15f);
            var akadaruData = FindCharacterData("akadaru");
            GameObject floorHammerSrc = akadaruData != null
                ? (akadaruData.HammerFor(DarumaColor.Red) ?? GameModelSettings.HammerModel)
                : GameModelSettings.HammerModel;
            Transform floorModel = floorHammerSrc != null ? ToyKit.CreateHammerModel("FloorHammerHead", floorHammerSrc) : null;
            if (floorModel != null)
            {
                floorModel.name = "HammerModel";
                floorModel.SetParent(floorHammer, false);
                float hScale = 1.2f / ToyKit.HammerLength;
                floorModel.localScale = Vector3.one * hScale;
                floorModel.localPosition = new Vector3(0f, 0f, -0.7f);
                floorModel.localRotation = Quaternion.Euler(0f, 0f, 90f);
            }
            else
            {
                ArenaPrim(PrimitiveType.Cylinder, "Handle", floorHammer, new Vector3(0f, 0f, -0.45f), new Vector3(0.11f, 0.55f, 0.11f), hammerWoodMat, new Vector3(90f, 0f, 0f));
                ArenaPrim(PrimitiveType.Cylinder, "Head", floorHammer, new Vector3(0f, 0f, 0.18f), new Vector3(0.40f, 0.34f, 0.40f), hammerHeadMat, new Vector3(0f, 0f, 90f));
            }
            floorHammer.gameObject.SetActive(false);
            m_arenaFloorHammer = floorHammer;

            // 会場の照明（舞台の既存モデル・木の積み木・客席隅のコントラストが出る明るさ）
            m_arenaLights.Clear();
            m_arenaLightBase.Clear();
            AddArenaLight("ArenaSpotCenter", new Vector3(0f, 6.2f, 0f), new Color(1.0f, 0.92f, 0.78f), 26f, 22f);
            AddArenaLight("ArenaFrontFill", new Vector3(0f, 3.2f, -5.5f), new Color(0.95f, 0.90f, 0.85f), 14f, 18f);
            AddArenaLight("ArenaBackRim", new Vector3(0f, 4.2f, 6.5f), new Color(0.60f, 0.70f, 0.96f), 14f, 22f);
            AddArenaLight("ArenaBoyFill", new Vector3(-5.4f, 3.6f, -3.5f), new Color(0.95f, 0.88f, 0.80f), 11f, 14f);

            RegisterArenaShots();
        }

        void AddArenaLight(string name, Vector3 localPos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_arenaRoot, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            m_arenaLights.Add(l);
            m_arenaLightBase.Add(intensity);
        }

        void RegisterArenaShots()
        {
            if (m_shots.ContainsKey("S_ARENA_FAR")) return;

            // S_ARENA_FAR：巨大な積み木の塔の舞台と2つの影・客席隅の少年を、会話UIより上の領域に収めた会場全景
            RegisterShot(new ShotDefinition
            {
                id = "S_ARENA_FAR",
                target = m_arenaRoot,
                positionOffset = new Vector3(-2.6f, 5.2f, -12.5f),
                lookOffset = new Vector3(-1.0f, -1.9f, 0f),
                fov = 46f,
                sway = true,
            });

            // S_BOY_SEAT：客席の隅の赤い帽子の少年を手前に、奥の舞台を会話UIより上に映すショット
            RegisterShot(new ShotDefinition
            {
                id = "S_BOY_SEAT",
                target = m_arenaRoot,
                positionOffset = new Vector3(-8.2f, 2.7f, -6.8f),
                lookOffset = new Vector3(-1.2f, -0.75f, 0f),
                fov = 43f,
            });

            // S_BLACKOUT：暗転中のショット（映像は暗幕で完全に隠す）
            RegisterShot(new ShotDefinition
            {
                id = "S_BLACKOUT",
                target = m_arenaRoot,
                positionOffset = new Vector3(0f, 4.0f, -10f),
                lookOffset = new Vector3(0f, 0.5f, 0f),
                fov = 44f,
            });

            // S_HAMMER_FLOOR：床に転がる古い槌を会話UIより上に大きく映し、奥の客席隅に少年の影を残すショット
            RegisterShot(new ShotDefinition
            {
                id = "S_HAMMER_FLOOR",
                target = m_arenaRoot,
                positionOffset = new Vector3(2.1f, 1.65f, 2.3f),
                lookOffset = new Vector3(-1.2f, -0.55f, -0.6f),
                fov = 42f,
            });
        }

        void ResetArenaState()
        {
            BuildArena();
            m_arenaCollapseStart = -1f;
            m_arenaHammerRollStart = -1f;
            if (m_arenaFadeRoutine != null) { StopCoroutine(m_arenaFadeRoutine); m_arenaFadeRoutine = null; }
            if (m_preludeBlackoutCleanupRoutine != null) { StopCoroutine(m_preludeBlackoutCleanupRoutine); m_preludeBlackoutCleanupRoutine = null; }
            m_preludeFadeDelegatedToVfx = false;

            if (m_arenaFatherShadow != null)
            {
                m_arenaFatherShadow.gameObject.SetActive(true);
                m_arenaFatherShadow.localPosition = new Vector3(-2.3f, 0f, 0f);
                m_arenaFatherShadow.localRotation = Quaternion.Euler(0f, 90f, 0f);
                m_arenaFatherShadow.localScale = Vector3.one;
            }
            if (m_arenaFatherHammerPivot != null) m_arenaFatherHammerPivot.localRotation = m_arenaFatherHammerBaseRot;
            if (m_arenaFatherBlocks != null)
            {
                for (int i = 0; i < m_arenaFatherBlocks.Length; i++)
                {
                    if (m_arenaFatherBlocks[i] == null) continue;
                    m_arenaFatherBlocks[i].gameObject.SetActive(true);
                    m_arenaFatherBlocks[i].localPosition = m_arenaFatherBlockBasePos[i];
                    m_arenaFatherBlocks[i].localRotation = m_arenaFatherBlockBaseRot != null && i < m_arenaFatherBlockBaseRot.Length
                        ? m_arenaFatherBlockBaseRot[i]
                        : Quaternion.identity;
                }
            }
            if (m_arenaFatherHead != null)
            {
                m_arenaFatherHead.localPosition = m_arenaFatherHeadBasePos;
                m_arenaFatherHead.localRotation = Quaternion.identity;
            }
            ClearPreludeShotTrail();
            if (m_arenaKingShadow != null)
            {
                m_arenaKingShadow.gameObject.SetActive(true);
                m_arenaKingShadow.localPosition = new Vector3(2.3f, 0f, 0f);
                m_arenaKingShadow.localRotation = Quaternion.Euler(0f, -90f, 0f);
                m_arenaKingShadow.localScale = Vector3.one;
            }
            if (m_arenaKingMember != null)
                m_arenaKingMember.basePos = new Vector3(2.3f, 0f, 0f);
            if (m_arenaBoyShadow != null) m_arenaBoyShadow.gameObject.SetActive(true);
            ResetArenaKingPhysicsBlocks();
            if (m_arenaKingHead != null)
            {
                m_arenaKingHead.localPosition = m_arenaKingHeadBasePos;
                m_arenaKingHead.localRotation = Quaternion.identity;
            }
            if (m_arenaKingWeaponPivot != null)
            {
                m_arenaKingWeaponPivot.localPosition = m_arenaKingWeaponBasePos;
                m_arenaKingWeaponPivot.localRotation = m_arenaKingWeaponBaseRot;
            }
            m_preludeBattleState = PreludeBattleState.ReadyStance;
            m_preludeBattleStateStart = 0f;
            m_preludeWindup01 = 0f;
            m_preludeStrikeFollow01 = 0f;
            m_preludeKingSquashTime = -1f;
            if (m_arenaFloorHammer != null) m_arenaFloorHammer.gameObject.SetActive(false);
            m_fovExpandPunch = 0f;
            SetArenaLightsScale(1f);
        }

        void ResetArenaKingPhysicsBlocks()
        {
            if (m_arenaKingBlocks == null) return;
            for (int i = 0; i < m_arenaKingBlocks.Length; i++)
            {
                var rb = m_arenaKingBlockBodies != null && i < m_arenaKingBlockBodies.Length ? m_arenaKingBlockBodies[i] : null;
                if (rb != null)
                {
                    if (!rb.isKinematic)
                    {
                        rb.linearVelocity = Vector3.zero;
                        rb.angularVelocity = Vector3.zero;
                    }
                    rb.isKinematic = true;
                }
                var col = m_arenaKingBlockColliders != null && i < m_arenaKingBlockColliders.Length ? m_arenaKingBlockColliders[i] : null;
                if (col != null) col.enabled = false;
                if (m_arenaKingBlocks[i] == null) continue;
                m_arenaKingBlocks[i].gameObject.SetActive(true);
                m_arenaKingBlocks[i].localPosition = m_arenaKingBlockBasePos[i];
                m_arenaKingBlocks[i].localRotation = m_arenaKingBlockBaseRot != null && i < m_arenaKingBlockBaseRot.Length
                    ? m_arenaKingBlockBaseRot[i]
                    : Quaternion.identity;
            }
        }

        void SetArenaLightsScale(float scale)
        {
            for (int i = 0; i < m_arenaLights.Count; i++)
            {
                if (m_arenaLights[i] != null) m_arenaLights[i].intensity = m_arenaLightBase[i] * scale;
            }
        }

        // プロローグ開始時のテロップ導入（A：つぎへ / B：スキップ）
        public IEnumerator PlayPreludeIntro(StoryChapter chapter)
        {
            ResetArenaState();
            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_arenaMode = true;

            Show();
            UseArenaCamera();
            m_fadeGroup.alpha = 1f;
            SetMemory(false);
            SetCinema(false);
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetCaptionText(chapter != null && chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.caption)
                ? chapter.cutscene.caption
                : "八年前 - 王冠大会 決勝");

            if (m_shots.TryGetValue("S_ARENA_FAR", out var farShot))
                ApplyShotDefinition(farShot, 0f);

            yield return FadeTo(0f, 0.6f);
            SetCaption(true);
            yield return Hold(2.8f);

            if (!m_skipped)
            {
                yield return FadeTo(0.45f, 0.35f);
                var card = (RectTransform)m_titleGroup.transform;
                card.localScale = Vector3.one * 1.05f;
                SetTitle(true);
                yield return Tween(0.7f, u => card.localScale = Vector3.one * Mathf.Lerp(1.05f, 1f, u));
                yield return Hold(1.2f);
                SetTitle(false);
                if (!m_skipped) yield return FadeTo(0f, 0.35f);
            }

            m_opening = false;
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            m_advance = false;
            WasSkipped = m_skipped;
            if (m_skipped)
            {
                m_fadeGroup.alpha = 0f;
                m_skipped = false;
            }
        }

        void ApplyPreludeCue(string cue)
        {
            switch (cue)
            {
                case "tower_collapse":
                    m_arenaCollapseStart = m_time;
                    break;

                case "venue_2shot":
                    SetVenueCastLayout(true);
                    break;

                case "venue_group":
                    SetVenueCastLayout(false);
                    break;

                case "blackout":
                case "keep_blackout":
                    if (m_arenaFadeRoutine != null) { StopCoroutine(m_arenaFadeRoutine); m_arenaFadeRoutine = null; }
                    if (m_preludeBlackoutCleanupRoutine != null) { StopCoroutine(m_preludeBlackoutCleanupRoutine); m_preludeBlackoutCleanupRoutine = null; }
                    if (m_preludeFadeDelegatedToVfx)
                    {
                        // 暗転ビジュアルは fx_fade（ScreenOverlayFx）1枚に統一し、m_fadeGroup との二重暗転を防ぐ。
                        // 暗転フェード完了後に舞台上の2つの影を退場させる（keep_blackout は即退場）。
                        if (cue == "blackout")
                            m_preludeBlackoutCleanupRoutine = StartCoroutine(CleanupArenaAfterVfxBlackout(0.38f));
                        else
                            ClearArenaStageActors();
                    }
                    else
                    {
                        SetArenaLightsScale(0f);
                        if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;
                        ClearArenaStageActors();
                    }
                    break;

                case "lights_on_hammer":
                    if (m_preludeBlackoutCleanupRoutine != null) { StopCoroutine(m_preludeBlackoutCleanupRoutine); m_preludeBlackoutCleanupRoutine = null; }
                    if (m_arenaFatherShadow != null) m_arenaFatherShadow.gameObject.SetActive(false);
                    if (m_arenaKingShadow != null) m_arenaKingShadow.gameObject.SetActive(false);
                    if (m_arenaFloorHammer != null)
                    {
                        m_arenaFloorHammer.gameObject.SetActive(true);
                        m_arenaFloorHammer.localPosition = new Vector3(-1.25f, 0.22f, -0.35f);
                        m_arenaFloorHammer.localRotation = Quaternion.Euler(8f, 18f, 0f);
                    }
                    m_arenaHammerRollStart = m_time;
                    SetArenaLightsScale(0.85f);
                    if (!m_preludeFadeDelegatedToVfx)
                    {
                        if (m_arenaFadeRoutine != null) StopCoroutine(m_arenaFadeRoutine);
                        m_arenaFadeRoutine = StartCoroutine(FadeArenaIn(0.65f));
                    }
                    else
                    {
                        if (m_fadeGroup != null) m_fadeGroup.alpha = 0f;
                    }
                    break;
            }
        }

        void ClearArenaStageActors()
        {
            SetArenaLightsScale(0f);
            // 暗転中に舞台の上で何が起きたか見えないよう、2つの影をここで退場させておく
            if (m_arenaFatherShadow != null) m_arenaFatherShadow.gameObject.SetActive(false);
            if (m_arenaKingShadow != null) m_arenaKingShadow.gameObject.SetActive(false);
            if (m_arenaFatherBlocks != null)
            {
                foreach (var b in m_arenaFatherBlocks)
                    if (b != null) b.gameObject.SetActive(false);
            }
            ClearPreludeShotTrail();
            if (m_arenaKingBlocks != null)
            {
                for (int i = 0; i < m_arenaKingBlocks.Length; i++)
                {
                    var rb = m_arenaKingBlockBodies != null && i < m_arenaKingBlockBodies.Length ? m_arenaKingBlockBodies[i] : null;
                    if (rb != null)
                    {
                        if (!rb.isKinematic)
                        {
                            rb.linearVelocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                        }
                        rb.isKinematic = true;
                    }
                    var col = m_arenaKingBlockColliders != null && i < m_arenaKingBlockColliders.Length ? m_arenaKingBlockColliders[i] : null;
                    if (col != null) col.enabled = false;
                    if (m_arenaKingBlocks[i] != null) m_arenaKingBlocks[i].gameObject.SetActive(false);
                }
            }
        }

        IEnumerator CleanupArenaAfterVfxBlackout(float delay)
        {
            float elapsed = 0f;
            while (elapsed < delay)
            {
                if (m_vfxPlayer != null && m_vfxPlayer.OverlayFx.IsPaused) { yield return null; continue; }
                elapsed += Time.unscaledDeltaTime;
                yield return null;
            }
            ClearArenaStageActors();
            m_preludeBlackoutCleanupRoutine = null;
        }

        IEnumerator FadeArenaIn(float duration)
        {
            yield return FadeTo(0f, duration);
            m_arenaFadeRoutine = null;
        }

        void AnimateArena()
        {
            // 積み木の連鎖崩壊アニメーション（手動タイムライン制御中は SetPreludeCollapseProgress 側で駆動）
            if (!m_preludeManualCollapse && m_arenaCollapseStart >= 0f)
            {
                float t = m_time - m_arenaCollapseStart;
                float p = Mathf.Clamp01(t / 0.91f);
                SetPreludeCollapseProgress(p);
                if (p >= 1f) m_arenaCollapseStart = -1f;
            }

            // 床に転がる一本の古い槌（転がりながら減速して止まる）
            if (!m_preludeManualCollapse && m_arenaHammerRollStart >= 0f && m_arenaFloorHammer != null)
            {
                float u = Mathf.Clamp01((m_time - m_arenaHammerRollStart) / 1.35f);
                ApplyArenaFloorHammerRoll(u);
                if (u >= 1f) m_arenaHammerRollStart = -1f;
            }

            // プロローグ新演出中：父・だるきんぐ・客席少年のダイナミックな戦闘／感情モーションを適用
            if (m_preludeManualCamera)
            {
                AnimatePreludeBattleActors();
            }
        }

        public void SetPreludeBattleState(PreludeBattleState state)
        {
            m_preludeBattleState = state;
            m_preludeBattleStateStart = m_time;
            if (state == PreludeBattleState.FatherWindup) m_preludeWindup01 = 0f;
            if (state == PreludeBattleState.FatherStrike) m_preludeStrikeFollow01 = 0f;
        }

        public void SetPreludeBattleWindup(float u01)
        {
            m_preludeWindup01 = Mathf.Clamp01(u01);
        }

        public void SetPreludeBattleStrikeFollow(float u01)
        {
            m_preludeStrikeFollow01 = Mathf.Clamp01(u01);
        }

        public void TriggerPreludeKingLandSquash()
        {
            m_preludeKingSquashTime = m_time;
        }

        void AnimatePreludeBattleActors()
        {
            float t = m_time;
            float st = Mathf.Max(0f, t - m_preludeBattleStateStart);

            // 1. おやだる（父）：構えの重心リズム・台詞時の振り返り・渾身の溜め＆踏み込みフォロースルー
            if (m_arenaFatherShadow != null && m_arenaFatherShadow.gameObject.activeSelf)
            {
                Vector3 fPos = new Vector3(-2.3f, 0f, 0f);
                Vector3 fEuler = new Vector3(0f, 90f, 0f);
                Vector3 fHeadEuler = Vector3.zero;
                Vector3 fScale = Vector3.one;

                switch (m_preludeBattleState)
                {
                    case PreludeBattleState.ReadyStance:
                    {
                        // 決勝戦の戦闘構え：力強い呼吸バウンド＋わずかな前後ステップ＋前傾
                        float bob = Mathf.Abs(Mathf.Sin(t * 3.2f)) * 0.055f;
                        float swayX = Mathf.Sin(t * 1.6f) * 0.08f;
                        fPos += new Vector3(swayX, bob, Mathf.Sin(t * 1.1f) * 0.04f);
                        fEuler += new Vector3(6f + Mathf.Sin(t * 3.2f) * 3f, Mathf.Sin(t * 1.4f) * 5f, Mathf.Sin(t * 1.6f) * 3f);
                        fHeadEuler = new Vector3(-4f + Mathf.Sin(t * 3.2f) * 2.5f, Mathf.Sin(t * 1.3f) * 4f, 0f);
                        if (m_arenaFatherHammerPivot != null)
                        {
                            m_arenaFatherHammerPivot.localRotation = m_arenaFatherHammerBaseRot * Quaternion.Euler(Mathf.Sin(t * 3.2f) * 6f, 0f, 0f);
                        }
                        break;
                    }
                    case PreludeBattleState.FatherSpeak:
                    {
                        // 「見てろよ、息子。」で客席の少年側へ顔を向け、「一撃入魂だ！」で王へ鋭く向き直る
                        float lookBoy = st < 0.75f
                            ? Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(st / 0.25f))
                            : 1f - Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((st - 0.75f) / 0.30f));
                        float speakBounce = Mathf.Abs(Mathf.Sin(st * 7.5f)) * 0.045f * Mathf.Clamp01(1f - st * 0.3f);
                        fPos += new Vector3(0.05f * (1f - lookBoy), speakBounce, 0f);
                        fEuler += new Vector3(4f - lookBoy * 5f, lookBoy * 28f, -lookBoy * 4f);
                        fHeadEuler = new Vector3(-3f, lookBoy * 34f, Mathf.Sin(st * 6f) * 3f);
                        break;
                    }
                    case PreludeBattleState.FatherWindup:
                    {
                        // 渾身の振りかぶり：体を後ろへ引き、腰をひねって大きく溜める
                        float u = Mathf.SmoothStep(0f, 1f, m_preludeWindup01);
                        fPos += new Vector3(-0.34f * u, -0.05f * u, -0.06f * u);
                        fEuler += new Vector3(-16f * u, -26f * u, -8f * u);
                        fHeadEuler = new Vector3(10f * u, 22f * u, 0f);
                        fScale = new Vector3(1f + 0.05f * u, 1f - 0.06f * u, 1f + 0.05f * u);
                        break;
                    }
                    case PreludeBattleState.FatherStrike:
                    case PreludeBattleState.KingHitStagger:
                    case PreludeBattleState.KingShocked:
                    {
                        // 打撃の踏み込み＆フォロースルー → じわっと戦闘構えへ戻す
                        float follow = Mathf.Clamp01(m_preludeStrikeFollow01);
                        float ease = 1f - Mathf.Pow(1f - follow, 3f);
                        float settle = m_preludeBattleState == PreludeBattleState.FatherStrike
                            ? 1f - Mathf.Clamp01((st - 0.35f) / 1.4f) * 0.45f
                            : 0.45f;
                        float lunge = Mathf.Lerp(-0.18f, 0.46f, ease) * settle;
                        float recoilBob = Mathf.Sin(Mathf.Clamp01(st / 0.25f) * Mathf.PI) * 0.07f;
                        fPos += new Vector3(lunge, recoilBob, 0.05f * settle);
                        fEuler += new Vector3(18f * settle, 28f * settle, 6f * settle);
                        fHeadEuler = new Vector3(-12f * settle, -20f * settle, 0f);
                        break;
                    }
                }

                m_arenaFatherShadow.localPosition = fPos;
                m_arenaFatherShadow.localRotation = Quaternion.Euler(fEuler);
                m_arenaFatherShadow.localScale = fScale;
                if (m_arenaFatherHead != null) m_arenaFatherHead.localRotation = Quaternion.Euler(fHeadEuler);
            }

            // 2. だるきんぐ：威厳ある戦闘構え → 警戒 → 被弾のけぞり＆着地スカッシュ → 呆然の微震
            if (m_arenaKingShadow != null && m_arenaKingShadow.gameObject.activeSelf)
            {
                Vector3 kPos = new Vector3(2.3f, 0f, 0f);
                Vector3 kEuler = new Vector3(0f, -90f, 0f);
                Vector3 kHeadEuler = Vector3.zero;
                Vector3 kScale = Vector3.one;
                Quaternion kWeaponRot = m_arenaKingWeaponBaseRot;

                switch (m_preludeBattleState)
                {
                    case PreludeBattleState.ReadyStance:
                    {
                        // 王者らしい重厚な呼吸と剣の構え
                        float bob = Mathf.Sin(t * 2.1f + 0.8f) * 0.035f;
                        float swayZ = Mathf.Sin(t * 1.2f) * 0.06f;
                        kPos += new Vector3(Mathf.Sin(t * 0.9f) * 0.04f, Mathf.Max(0f, bob), swayZ);
                        kEuler += new Vector3(-5f + Mathf.Sin(t * 2.1f) * 2.5f, Mathf.Sin(t * 1.1f) * 5f, Mathf.Sin(t * 1.2f) * 2.5f);
                        kHeadEuler = new Vector3(-6f, Mathf.Sin(t * 1.4f) * 5f, 0f);
                        kWeaponRot = m_arenaKingWeaponBaseRot * Quaternion.Euler(-10f + Mathf.Sin(t * 2.1f) * 7f, 12f, 0f);
                        break;
                    }
                    case PreludeBattleState.FatherSpeak:
                    case PreludeBattleState.FatherWindup:
                    {
                        // 父の気迫に身構えて腰を落とし、剣を前へ構える
                        float brace = m_preludeBattleState == PreludeBattleState.FatherWindup
                            ? Mathf.SmoothStep(0f, 1f, m_preludeWindup01)
                            : 0.35f;
                        kPos += new Vector3(0.08f * brace, -0.03f * brace + Mathf.Sin(t * 2.8f) * 0.02f, 0f);
                        kEuler += new Vector3(5f * brace, -6f * brace, 0f);
                        kHeadEuler = new Vector3(-2f, 4f * brace, 0f);
                        kWeaponRot = m_arenaKingWeaponBaseRot * Quaternion.Euler(-22f * brace + Mathf.Sin(t * 3f) * 4f, 18f * brace, 0f);
                        break;
                    }
                    case PreludeBattleState.FatherStrike:
                    {
                        // 飛んでくる積み木にハッとしてわずかに身を引く
                        float react = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(st / 0.55f));
                        kPos += new Vector3(0.14f * react, 0.02f * Mathf.Sin(st * 8f), 0f);
                        kEuler += new Vector3(-10f * react, 0f, 0f);
                        kHeadEuler = new Vector3(8f * react, 0f, 0f);
                        kWeaponRot = m_arenaKingWeaponBaseRot * Quaternion.Euler(-35f * react, 10f, 0f);
                        break;
                    }
                    case PreludeBattleState.KingHitStagger:
                    {
                        // 命中衝撃でのけぞり＆グラつき → 床へ着地した瞬間のスカッシュ＆息を呑む震え
                        float hitDecay = Mathf.Exp(-st * 2.2f);
                        float staggerBack = 0.22f * Mathf.Sin(Mathf.Clamp01(st / 0.45f) * Mathf.PI * 0.5f) * (0.4f + 0.6f * hitDecay);
                        float wobble = Mathf.Sin(st * 18f) * 9f * hitDecay;
                        kPos += new Vector3(staggerBack, 0f, Mathf.Sin(st * 12f) * 0.04f * hitDecay);
                        kEuler += new Vector3(-24f * hitDecay - 4f, wobble * 0.6f, wobble);
                        kHeadEuler = new Vector3(-14f * hitDecay + 6f * (1f - hitDecay), wobble * 0.8f, wobble * 0.5f);
                        kWeaponRot = m_arenaKingWeaponBaseRot * Quaternion.Euler(-55f * hitDecay + 28f * (1f - hitDecay), -18f, 14f);

                        if (m_preludeKingSquashTime >= 0f)
                        {
                            float sqT = t - m_preludeKingSquashTime;
                            if (sqT >= 0f && sqT < 0.28f)
                            {
                                float sq = Mathf.Sin((sqT / 0.28f) * Mathf.PI) * 0.16f;
                                kScale = new Vector3(1f + sq, 1f - sq * 1.1f, 1f + sq);
                            }
                        }
                        break;
                    }
                    case PreludeBattleState.KingShocked:
                    {
                        // 呆然と床に落ちた王：信じられないという微細な震え＋重い呼吸＋力なく垂れた剣
                        float tremble = Mathf.Sin(t * 24f) * 1.2f * Mathf.Clamp01(1.3f - st * 0.35f);
                        float breath = Mathf.Sin(t * 2.4f) * 0.015f;
                        float lookDown = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(st / 0.45f));
                        kPos += new Vector3(0.10f, breath, 0f);
                        kEuler += new Vector3(4f * lookDown, tremble * 0.6f, tremble * 0.4f);
                        kHeadEuler = new Vector3(10f * lookDown + Mathf.Sin(t * 2.4f) * 1.8f, tremble * 1.4f + Mathf.Sin(t * 1.3f) * 3.5f, 0f);
                        kWeaponRot = m_arenaKingWeaponBaseRot * Quaternion.Euler(34f, -12f, 16f);
                        break;
                    }
                }

                m_arenaKingShadow.localPosition = kPos;
                m_arenaKingShadow.localRotation = Quaternion.Euler(kEuler);
                m_arenaKingShadow.localScale = kScale;
                if (m_arenaKingHead != null) m_arenaKingHead.localRotation = Quaternion.Euler(kHeadEuler);
                if (m_arenaKingWeaponPivot != null) m_arenaKingWeaponPivot.localRotation = kWeaponRot;
            }

            // 3. 客席の幼きあかだる：試合を見守る小さな動き
            if (m_arenaBoyShadow != null && m_arenaBoyShadow.gameObject.activeSelf)
            {
                float boyBob = Mathf.Abs(Mathf.Sin(t * 3.6f)) * 0.03f;
                m_arenaBoyShadow.localPosition = new Vector3(-6.4f, 0.95f + boyBob, -4.6f);
            }
        }

        // 本編の股抜きショット準拠：父の最下段(Block_0)が打ち出されたあと、上段(Block_1)と頭が1段分(0.5m)落下する
        void ApplyArenaFatherDrop(float u)
        {
            float drop = Mathf.Clamp01(u);
            float ease = drop * drop;
            float dy = Nakahira.TumikiBlock.kHeight * ease;
            if (m_arenaFatherBlocks != null && m_arenaFatherBlocks.Length >= 2 && m_arenaFatherBlocks[1] != null)
            {
                m_arenaFatherBlocks[1].gameObject.SetActive(true);
                m_arenaFatherBlocks[1].localPosition = m_arenaFatherBlockBasePos[1] - Vector3.up * dy;
            }
            if (m_arenaFatherHead != null)
            {
                m_arenaFatherHead.localPosition = m_arenaFatherHeadBasePos - Vector3.up * dy;
            }
        }

        // 本編の被弾(AttackPower=1)準拠：だるきんぐの最下段(Block_0)1個だけが床を滑るように後方へ吹き飛び、
        // 残った上段(Block_1)と頭が1段分(0.5m)下に落ちて「残り1個」になる
        void ApplyArenaCollapseVisual(float u)
        {
            u = Mathf.Clamp01(u);
            if (m_arenaKingBlocks != null && m_arenaKingBlocks.Length >= 2)
            {
                Quaternion rot0 = m_arenaKingBlockBaseRot != null && m_arenaKingBlockBaseRot.Length > 0 ? m_arenaKingBlockBaseRot[0] : Quaternion.identity;
                if (m_arenaKingBlocks[0] != null)
                {
                    // 1個だけ吹き飛ぶ：最初は床を水平に高速スライドし、舞台の端（r≈4.8）を超えたら落下
                    float slideEase = 1f - Mathf.Pow(1f - u, 2.1f);
                    float dx = slideEase * 4.4f;
                    float dz = slideEase * 0.65f;
                    float fallY = u > 0.68f ? -Mathf.Pow((u - 0.68f) / 0.32f, 2f) * 2.2f : 0f;
                    m_arenaKingBlocks[0].gameObject.SetActive(u < 0.98f);
                    m_arenaKingBlocks[0].localPosition = m_arenaKingBlockBasePos[0] + new Vector3(dx, fallY, dz);
                    m_arenaKingBlocks[0].localRotation = rot0 * Quaternion.Euler(0f, u * 160f, u > 0.68f ? -(u - 0.68f) * 260f : 0f);
                }
                if (m_arenaKingBlocks[1] != null)
                {
                    // 上段の1個は消えず、1段分(0.5m)落ちて着地する
                    float dropU = Mathf.Clamp01(u / 0.24f);
                    float dy = Nakahira.TumikiBlock.kHeight * (dropU * dropU);
                    m_arenaKingBlocks[1].gameObject.SetActive(true);
                    m_arenaKingBlocks[1].localPosition = m_arenaKingBlockBasePos[1] - Vector3.up * dy;
                }
            }
            if (m_arenaKingHead != null)
            {
                float dropU = Mathf.Clamp01(u / 0.24f);
                float dy = Nakahira.TumikiBlock.kHeight * (dropU * dropU);
                m_arenaKingHead.localPosition = m_arenaKingHeadBasePos - Vector3.up * dy;
            }
        }

        void ApplyArenaFloorHammerRoll(float u)
        {
            if (m_arenaFloorHammer == null) return;
            u = Mathf.Clamp01(u);
            float ease = 1f - Mathf.Pow(1f - u, 3f);
            m_arenaFloorHammer.localPosition = Vector3.Lerp(new Vector3(-1.25f, 0.22f, -0.35f), new Vector3(-0.15f, 0.22f, 0.15f), ease);
            m_arenaFloorHammer.localRotation = Quaternion.Euler(8f, Mathf.Lerp(18f, 68f, ease), Mathf.Lerp(0f, 290f, ease));
        }

        //========================================
        // プロローグ新演出（30秒タイムライン）向け制御API
        //========================================

        public void PreparePreludeTimeline(string mainTitle, string subTitle, string caption)
        {
            ResetArenaState();
            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = false;
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_ch4FinalMode = false;
            m_arenaMode = true;
            m_preludeManualCamera = true;
            m_preludeManualCollapse = true;

            Show();
            UseArenaCamera();
            SetMemory(false);
            SetCinema(true);
            if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;

            if (m_titleMain != null) m_titleMain.text = string.IsNullOrEmpty(mainTitle) ? "プロローグ" : mainTitle;
            if (m_titleSub != null) m_titleSub.text = string.IsNullOrEmpty(subTitle) ? "八年前の槌音" : subTitle;
            if (m_titleGroup != null)
            {
                var card = (RectTransform)m_titleGroup.transform;
                card.anchoredPosition = new Vector2(0f, 10f);
                card.localScale = Vector3.one;
                m_titleGroup.transform.SetAsLastSibling();
                m_titleGroup.alpha = 0f;
            }

            SetCaptionText(string.IsNullOrEmpty(caption) ? "八年前 - 王冠大会 決勝" : caption);
            if (m_captionGroup != null) m_captionGroup.alpha = 0f;
            SetHint(false);

            // 初期状態は完全な暗闇（シーン内の全ライト・Ambient・Emission・露出を一括0）
            CapturePreludeSceneLighting();
            SetPreludeDepthOfField(false, 3f, 12f);
            SetPreludeLights(0f, 0f, 0f, 0f);
            SetPreludeMasterLight(0f);
            SetPreludeCamera(new Vector3(-1.4f, 4.6f, -12.6f), new Vector3(0f, 1.0f, 0f), 45f);
        }

        // プロローグ開始時に、シーン内の外部ライト・Ambient・Emission付きマテリアルを記録する（終了時に確実に復元）
        void CapturePreludeSceneLighting()
        {
            if (m_preludeLightingCaptured) RestorePreludeSceneLighting();

            m_preludeExternalLights.Clear();
            m_preludeExternalLightBase.Clear();
            var allLights = FindObjectsByType<Light>(FindObjectsInactive.Exclude);
            for (int i = 0; i < allLights.Length; i++)
            {
                var l = allLights[i];
                if (l == null || m_arenaLights.Contains(l)) continue;
                m_preludeExternalLights.Add(l);
                m_preludeExternalLightBase.Add(l.intensity);
            }

            m_preludeEmissionMats.Clear();
            m_preludeEmissionBase.Clear();
            if (m_arenaRoot != null)
            {
                var seen = new HashSet<Material>();
                var renderers = m_arenaRoot.GetComponentsInChildren<Renderer>(true);
                for (int i = 0; i < renderers.Length; i++)
                {
                    var mats = renderers[i].sharedMaterials;
                    if (mats == null) continue;
                    for (int m = 0; m < mats.Length; m++)
                    {
                        var mat = mats[m];
                        if (mat == null || !seen.Add(mat)) continue;
                        if (mat.HasProperty("_EmissionColor") && mat.IsKeywordEnabled("_EMISSION"))
                        {
                            m_preludeEmissionMats.Add(mat);
                            m_preludeEmissionBase.Add(mat.GetColor("_EmissionColor"));
                        }
                    }
                }
            }

            m_savedAmbientIntensity = RenderSettings.ambientIntensity;
            m_savedAmbientLight = RenderSettings.ambientLight;
            m_savedAmbientSky = RenderSettings.ambientSkyColor;
            m_savedAmbientEquator = RenderSettings.ambientEquatorColor;
            m_savedAmbientGround = RenderSettings.ambientGroundColor;
            m_preludeMasterLight = 1f;
            m_preludeLightingCaptured = true;
        }

        // 会場の全ライト・外部DirectionalLight・Emission・Unlit背景球・Ambient・露出を master01(0〜1) で一括制御
        public void SetPreludeMasterLight(float master01)
        {
            float k = Mathf.Clamp01(master01);
            m_preludeMasterLight = k;

            for (int i = 0; i < m_arenaLights.Count && i < m_arenaLightTargets.Length; i++)
            {
                if (m_arenaLights[i] != null)
                    m_arenaLights[i].intensity = m_arenaLightBase[i] * m_arenaLightTargets[i] * k;
            }
            if (m_preludeLightingCaptured)
            {
                for (int i = 0; i < m_preludeExternalLights.Count; i++)
                {
                    if (m_preludeExternalLights[i] != null)
                        m_preludeExternalLights[i].intensity = m_preludeExternalLightBase[i] * k;
                }
                for (int i = 0; i < m_preludeEmissionMats.Count; i++)
                {
                    if (m_preludeEmissionMats[i] != null)
                        m_preludeEmissionMats[i].SetColor("_EmissionColor", m_preludeEmissionBase[i] * k);
                }
                RenderSettings.ambientIntensity = m_savedAmbientIntensity * k;
                RenderSettings.ambientLight = m_savedAmbientLight * k;
                RenderSettings.ambientSkyColor = m_savedAmbientSky * k;
                RenderSettings.ambientEquatorColor = m_savedAmbientEquator * k;
                RenderSettings.ambientGroundColor = m_savedAmbientGround * k;
            }
            if (m_arenaAudienceMat != null)
            {
                m_arenaAudienceMat.SetColor("_BaseColor", m_arenaAudienceBaseColor * k);
            }
            if (m_camera != null)
            {
                m_camera.backgroundColor = Color.Lerp(Color.black, new Color(0.025f, 0.025f, 0.04f), k);
            }
            if (m_ca != null && m_volume != null && m_volume.gameObject.activeSelf)
            {
                m_ca.postExposure.value = k <= 0.001f ? -10f : Mathf.Lerp(-3.2f, 0.05f, k);
            }
        }

        // プロローグ終了・スキップ・破棄時にシーンのライト・Ambient・Emission・露出を100%復元する
        public void RestorePreludeSceneLighting()
        {
            if (m_preludeLightingCaptured)
            {
                for (int i = 0; i < m_preludeExternalLights.Count; i++)
                {
                    if (m_preludeExternalLights[i] != null)
                        m_preludeExternalLights[i].intensity = m_preludeExternalLightBase[i];
                }
                for (int i = 0; i < m_preludeEmissionMats.Count; i++)
                {
                    if (m_preludeEmissionMats[i] != null)
                        m_preludeEmissionMats[i].SetColor("_EmissionColor", m_preludeEmissionBase[i]);
                }
                RenderSettings.ambientIntensity = m_savedAmbientIntensity;
                RenderSettings.ambientLight = m_savedAmbientLight;
                RenderSettings.ambientSkyColor = m_savedAmbientSky;
                RenderSettings.ambientEquatorColor = m_savedAmbientEquator;
                RenderSettings.ambientGroundColor = m_savedAmbientGround;
                m_preludeExternalLights.Clear();
                m_preludeExternalLightBase.Clear();
                m_preludeEmissionMats.Clear();
                m_preludeEmissionBase.Clear();
                m_preludeLightingCaptured = false;
            }
            if (m_arenaAudienceMat != null)
            {
                m_arenaAudienceMat.SetColor("_BaseColor", m_arenaAudienceBaseColor);
            }
            m_preludeMasterLight = 1f;
            if (m_ca != null && m_cinema) ApplyLook();
        }

        // 操作パート用の被写界深度（槌だけにピントを合わせるぼけ連動）
        public void SetPreludeDepthOfField(bool enabled, float focusDistance, float aperture)
        {
            if (m_dof == null) return;
            m_dof.active = enabled;
            if (enabled)
            {
                m_dof.focusDistance.value = Mathf.Max(0.2f, focusDistance);
                m_dof.aperture.value = Mathf.Clamp(aperture, 0.8f, 16f);
            }
        }

        // 拾った瞬間に床の槌が画面手前・上方へ少し持ち上がる演出
        public void SetPreludeFloorHammerLift(float liftU, Vector3 cameraLocalPos, float liftMeters)
        {
            if (m_arenaFloorHammer == null) return;
            float u = Mathf.Clamp01(liftU);
            float ease = 1f - Mathf.Pow(1f - u, 3f);
            Vector3 restPos = new Vector3(-0.15f, 0.22f, 0.15f);
            Quaternion restRot = Quaternion.Euler(8f, 68f, 290f);
            Vector3 toCam = (cameraLocalPos - restPos).normalized;
            Vector3 targetPos = restPos + Vector3.up * liftMeters + toCam * (liftMeters * 0.55f);
            Quaternion targetRot = Quaternion.Euler(-16f, 52f, 268f);
            m_arenaFloorHammer.localPosition = Vector3.Lerp(restPos, targetPos, ease);
            m_arenaFloorHammer.localRotation = Quaternion.Slerp(restRot, targetRot, ease);
        }

        public void SetPreludeFadeAlpha(float alpha)
        {
            if (m_fadeGroup != null) m_fadeGroup.alpha = Mathf.Clamp01(alpha);
        }

        public void SetPreludeTitleAlpha(float alpha, float scale = 1f)
        {
            if (m_titleGroup == null) return;
            m_titleGroup.transform.SetAsLastSibling();
            m_titleGroup.alpha = Mathf.Clamp01(alpha);
            ((RectTransform)m_titleGroup.transform).localScale = Vector3.one * scale;
        }

        public void SetPreludeCaptionAlpha(float alpha)
        {
            if (m_captionGroup != null) m_captionGroup.alpha = Mathf.Clamp01(alpha);
        }

        public void SetPreludeHintVisible(bool visible)
        {
            SetHint(visible);
        }

        public void SetPreludeLights(float spotCenter, float frontFill, float backRim, float boyFill)
        {
            m_arenaLightTargets[0] = Mathf.Max(0f, spotCenter);
            m_arenaLightTargets[1] = Mathf.Max(0f, frontFill);
            m_arenaLightTargets[2] = Mathf.Max(0f, backRim);
            m_arenaLightTargets[3] = Mathf.Max(0f, boyFill);
            for (int i = 0; i < m_arenaLights.Count && i < m_arenaLightTargets.Length; i++)
            {
                if (m_arenaLights[i] != null)
                    m_arenaLights[i].intensity = m_arenaLightBase[i] * m_arenaLightTargets[i] * m_preludeMasterLight;
            }
        }

        public void SetPreludeCamera(Vector3 localPos, Vector3 localLook, float fov)
        {
            m_preludeManualCamera = true;
            m_preludeCamLocalPos = localPos;
            m_preludeCamLocalLook = localLook;
            m_shotFov = Mathf.Max(10f, fov);
            m_blendDuration = 0f;
            m_shotStart = m_time;
            m_camPos = _ => ArenaOrigin + m_preludeCamLocalPos;
            m_camLook = _ => ArenaOrigin + m_preludeCamLocalLook;
            // 即座にカメラ姿勢を同期（1フレーム目のズレを防ぐ）
            if (m_camera != null)
            {
                Vector3 pos = ArenaOrigin + m_preludeCamLocalPos;
                Vector3 look = ArenaOrigin + m_preludeCamLocalLook;
                Vector3 dir = look - pos;
                if (dir.sqrMagnitude > 0.0001f)
                {
                    m_camera.transform.position = pos;
                    m_camera.transform.rotation = Quaternion.LookRotation(dir);
                }
                m_camera.fieldOfView = Mathf.Max(1f, m_shotFov - m_fovPunch + m_fovExpandPunch);
            }
        }

        public void AddPreludeCameraShake(float amount)
        {
            m_camShake = Mathf.Max(m_camShake, Mathf.Max(0f, amount));
        }

        // 打撃瞬間などに FOV を一時的に広げて戻す（+5度パンチ感）
        public void AddPreludeFovPunch(float plusDegrees)
        {
            m_fovExpandPunch = Mathf.Max(m_fovExpandPunch, Mathf.Max(0f, plusDegrees));
        }

        public void SetPreludeMotionScale(float scale)
        {
            m_baseScale = Mathf.Max(0f, scale);
        }

        // 本編の Tumiki.prefab にある Effects（FireAura・SmokeTrail）をそのまま複製して飛翔積み木へ装着する
        void AttachMatchTumikiEffects(Transform block)
        {
            var settings = StorySettings.Instance;
            var tumikiPrefab = settings != null ? settings.PreludeTumikiPrefab : null;
            if (tumikiPrefab == null || block == null) return;
            var fxSrc = tumikiPrefab.transform.Find("Effects");
            if (fxSrc == null) return;

            var fxCopy = Instantiate(fxSrc.gameObject, block, false);
            fxCopy.name = "Effects";
            fxCopy.transform.localPosition = Vector3.zero;
            fxCopy.transform.localRotation = Quaternion.identity;
            fxCopy.transform.localScale = Vector3.one;

            var fireTr = fxCopy.transform.Find("FireAura");
            if (fireTr != null) m_arenaShotFireAura = fireTr.GetComponent<ParticleSystem>();
            var smokeTr = fxCopy.transform.Find("SmokeTrail");
            if (smokeTr != null) m_arenaShotSmokeTrail = smokeTr.GetComponent<ParticleSystem>();

            SetShotParticlesEmitting(false, clear: true);
        }

        void SetShotParticlesEmitting(bool emitting, bool clear = false)
        {
            foreach (var ps in new[] { m_arenaShotSmokeTrail, m_arenaShotFireAura })
            {
                if (ps == null) continue;
                var em = ps.emission;
                em.enabled = emitting;
                if (emitting)
                {
                    if (!ps.isPlaying) ps.Play(true);
                }
                else if (clear)
                {
                    ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
                }
            }
        }

        // 父の飛翔積み木（最下段）＋本編準拠エフェクト制御＋父の残り1段落下（父は2個→1個、水平姿勢のまま飛ぶ）
        public void SetPreludeShotFlight(float u, float spinDeg, bool visible, bool emitTrail)
        {
            Transform fBlock0 = m_arenaFatherBlocks != null && m_arenaFatherBlocks.Length > 0 ? m_arenaFatherBlocks[0] : null;
            Vector3 fStart = m_arenaFatherBlockBasePos != null && m_arenaFatherBlockBasePos.Length > 0
                ? m_arenaFatherBlockBasePos[0]
                : new Vector3(-2.3f, 0.25f, 0f);
            Quaternion fBaseRot = m_arenaFatherBlockBaseRot != null && m_arenaFatherBlockBaseRot.Length > 0
                ? m_arenaFatherBlockBaseRot[0]
                : Quaternion.identity;

            if (fBlock0 != null)
            {
                fBlock0.gameObject.SetActive(visible);
                if (visible)
                {
                    float cl = Mathf.Clamp01(u);
                    // 本編準拠：床の高さ(y=0.25)のまま水平姿勢を保って一直線に滑走する（Y軸回転のみ）
                    Vector3 target = new Vector3(1.88f, fStart.y, 0f);
                    fBlock0.localPosition = Vector3.Lerp(fStart, target, cl);
                    fBlock0.localRotation = fBaseRot * Quaternion.Euler(0f, spinDeg, 0f);
                }
            }
            SetShotParticlesEmitting(visible && emitTrail, clear: !visible);
            if (u > 0.001f)
            {
                ApplyArenaFatherDrop(Mathf.Clamp01(u / 0.35f));
            }
        }

        public void ClearPreludeShotTrail()
        {
            SetShotParticlesEmitting(false, clear: true);
        }

        public Vector3 GetPreludeShotLocalPos()
        {
            Transform fBlock0 = m_arenaFatherBlocks != null && m_arenaFatherBlocks.Length > 0 ? m_arenaFatherBlocks[0] : null;
            return fBlock0 != null ? fBlock0.localPosition : new Vector3(0f, 0.25f, 0f);
        }

        // だるきんぐの積み木を上から順に1個ずつ物理発射する（topDownIndex: 0=上段 Block_1, 1=下段 Block_0）
        public Vector3 LaunchPreludeKingBlock(int topDownIndex, Vector3 velocity, Vector3 angularVelocity)
        {
            if (m_arenaKingBlocks == null || m_arenaKingBlocks.Length == 0) return new Vector3(2.3f, 0.5f, 0f);
            int arrayIdx = (m_arenaKingBlocks.Length - 1) - Mathf.Clamp(topDownIndex, 0, m_arenaKingBlocks.Length - 1);
            var block = m_arenaKingBlocks[arrayIdx];
            if (block == null) return new Vector3(2.3f, 0.5f, 0f);

            var col = m_arenaKingBlockColliders != null && arrayIdx < m_arenaKingBlockColliders.Length ? m_arenaKingBlockColliders[arrayIdx] : null;
            var rb = m_arenaKingBlockBodies != null && arrayIdx < m_arenaKingBlockBodies.Length ? m_arenaKingBlockBodies[arrayIdx] : null;
            block.gameObject.SetActive(true);
            if (col != null) col.enabled = true;
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.linearVelocity = velocity;
                rb.angularVelocity = angularVelocity;
            }
            return block.localPosition;
        }

        // 崩壊した積み木破片を一定時間後に静止・スリープさせる（だるきんぐ本体と重ならないよう外側へ退避保証）
        public void SleepPreludeKingBlocks()
        {
            if (m_arenaKingBlockBodies == null) return;
            Vector2 kingXZ = new Vector2(2.3f, 0f);
            const float minClearDist = 1.35f;
            for (int i = 0; i < m_arenaKingBlockBodies.Length; i++)
            {
                var rb = m_arenaKingBlockBodies[i];
                if (rb == null || rb.isKinematic) continue;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
                if (m_arenaKingBlocks != null && i < m_arenaKingBlocks.Length && m_arenaKingBlocks[i] != null)
                {
                    Vector3 lp = m_arenaKingBlocks[i].localPosition;
                    Vector2 delta = new Vector2(lp.x, lp.z) - kingXZ;
                    if (delta.magnitude < minClearDist)
                    {
                        // 常に王の後ろ側（+X, +Z の奥・右脇）へ退避させ、カメラ手前（王の前面）に出ないようにする
                        Vector2 pushDir = (delta.sqrMagnitude > 0.001f && delta.x > 0f && delta.y >= -0.1f)
                            ? delta.normalized
                            : new Vector2(0.95f, 0.30f);
                        Vector2 safeXZ = kingXZ + pushDir * minClearDist;
                        m_arenaKingBlocks[i].localPosition = new Vector3(safeXZ.x, Mathf.Max(0.25f, lp.y), safeXZ.y);
                    }
                }
                rb.Sleep();
            }
        }

        // だるきんぐ本体（頭）を積み木2個分すべて失った床の高さ(y=0.45)までイーズイン落下させる
        public void SetPreludeKingBodyDrop(float normalizedDrop)
        {
            float u = Mathf.Clamp01(normalizedDrop);
            float easeIn = u * u;
            float totalDrop = Nakahira.TumikiBlock.kHeight * 2f; // 積み木2段分(1.0m)失い床に着く
            if (m_arenaKingHead != null)
            {
                m_arenaKingHead.localPosition = m_arenaKingHeadBasePos - Vector3.up * (totalDrop * easeIn);
            }
            if (m_arenaKingWeaponPivot != null)
            {
                m_arenaKingWeaponPivot.localPosition = m_arenaKingWeaponBasePos - Vector3.up * (0.28f * easeIn);
            }
        }

        // swingPhase: -1〜0 は振りかぶり（構え）、0〜1 は振り抜き
        public void SetPreludeFatherHammerPose(float swingPhase)
        {
            if (m_arenaFatherHammerPivot == null) return;
            Quaternion baseRot = m_arenaFatherHammerBaseRot;
            Quaternion cockedRot = Quaternion.Euler(-95f, -24f, 18f);
            Quaternion followRot = Quaternion.Euler(42f, 20f, -14f);
            if (swingPhase <= 0f)
            {
                float u = Mathf.Clamp01(-swingPhase);
                m_arenaFatherHammerPivot.localRotation = Quaternion.Slerp(baseRot, cockedRot, u);
            }
            else
            {
                float u = Mathf.Clamp01(swingPhase);
                m_arenaFatherHammerPivot.localRotation = Quaternion.Slerp(cockedRot, followRot, u);
            }
        }

        // progress: 0=初期(両方2段)、0〜0.28=父の最下段(Block_0)飛翔＆父が2段→1段へ落下、0.28〜1.0=王の最下段1個だけ吹き飛び＆王も2段→1段へ落下
        public void SetPreludeCollapseProgress(float progress)
        {
            float p = Mathf.Clamp01(progress);
            Transform fBlock0 = m_arenaFatherBlocks != null && m_arenaFatherBlocks.Length > 0 ? m_arenaFatherBlocks[0] : null;
            Vector3 fStart = m_arenaFatherBlockBasePos != null && m_arenaFatherBlockBasePos.Length > 0
                ? m_arenaFatherBlockBasePos[0]
                : new Vector3(-2.3f, 0.25f, 0f);

            if (p <= 0.001f)
            {
                if (fBlock0 != null)
                {
                    fBlock0.gameObject.SetActive(true);
                    fBlock0.localPosition = fStart;
                }
                ApplyArenaFatherDrop(0f);
                ApplyArenaCollapseVisual(0f);
                return;
            }
            if (p < 0.28f)
            {
                float u = Mathf.Clamp01(p / 0.28f);
                if (fBlock0 != null)
                {
                    fBlock0.gameObject.SetActive(true);
                    // 父の足元から水平にだるきんぐの最下段へ直進する（本編の股抜きショット準拠）
                    fBlock0.localPosition = Vector3.Lerp(fStart, new Vector3(1.55f, 0.25f, 0f), u);
                }
                ApplyArenaFatherDrop(Mathf.Clamp01(u / 0.55f));
                ApplyArenaCollapseVisual(0f);
            }
            else
            {
                // 命中時に飛んできた父の積み木は砕けて消滅（本編の ReceiveProjectile 準拠）
                if (fBlock0 != null && fBlock0.gameObject.activeSelf)
                    fBlock0.gameObject.SetActive(false);
                ApplyArenaFatherDrop(1f);
                float u = Mathf.Clamp01((p - 0.28f) / 0.72f);
                ApplyArenaCollapseVisual(u);
            }
        }

        public void SetPreludePostBlackoutStage(bool showFloorHammer, float rollProgress)
        {
            ClearArenaStageActors();
            if (m_arenaFloorHammer != null)
            {
                m_arenaFloorHammer.gameObject.SetActive(showFloorHammer);
                if (showFloorHammer) ApplyArenaFloorHammerRoll(rollProgress);
            }
        }

        public void TriggerPreludeVfx(string key, Vector3 arenaLocalPos, float scale = 1f)
        {
            if (string.IsNullOrEmpty(key)) return;
            var player = EnsureVfxPlayer();
            if (player == null) return;
            player.PlayAt(key, ArenaOrigin + arenaLocalPos, Quaternion.identity, null, Mathf.Max(0.1f, scale));
        }

        public Vector3 GetPreludeFloorHammerWorldPos()
        {
            if (m_arenaFloorHammer != null) return m_arenaFloorHammer.position;
            return ArenaOrigin + new Vector3(-0.15f, 0.22f, 0.15f);
        }

        public bool TryProjectPreludeWorldToViewport(Vector3 worldPos, out Vector2 viewportPos)
        {
            viewportPos = new Vector2(0.5f, 0.5f);
            if (m_camera == null) return false;
            Vector3 vp = m_camera.WorldToViewportPoint(worldPos);
            if (vp.z <= 0.01f) return false;
            viewportPos = new Vector2(vp.x, vp.y);
            return true;
        }

        //========================================
        // 第4章（頂の決勝戦）：決勝ステージ＋貴賓席／観客席セット
        //========================================

        Transform Ch4Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var t = ToyKit.Primitive(type, name, parent);
            t.localPosition = localPos;
            t.localScale = scale;
            t.localRotation = Quaternion.Euler(euler);
            t.GetComponent<Renderer>().sharedMaterial = mat;
            t.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            return t;
        }

        void UseCh4SetCamera()
        {
            if (m_camera == null) return;
            m_camera.clearFlags = CameraClearFlags.SolidColor;
            m_camera.backgroundColor = m_sunset
                ? new Color(0.28f, 0.16f, 0.14f)
                : new Color(0.18f, 0.24f, 0.36f);
            m_camera.farClipPlane = 120f;
        }

        void AddCh4Light(string name, Vector3 localPos, Color dayColor, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_ch4SetRoot, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = dayColor;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
            m_ch4Lights.Add(l);
            m_ch4LightDayColors.Add(dayColor);
        }

        void BuildCh4FinalsSet()
        {
            if (m_ch4SetBuilt) return;
            m_ch4SetBuilt = true;

            m_ch4SetRoot = new GameObject("StoryCh4FinalsSet").transform;
            m_ch4SetRoot.position = Ch4FinalsOrigin;

            var carpetMat = ToyKit.Lit(new Color(0.62f, 0.10f, 0.12f), 0.25f);
            var darkWoodMat = ToyKit.Lit(new Color(0.24f, 0.15f, 0.10f), 0.3f);
            var goldMat = ToyKit.Lit(new Color(0.88f, 0.68f, 0.22f), 0.75f);
            var stoneMat = ToyKit.Lit(new Color(0.32f, 0.30f, 0.34f), 0.25f);
            var standMat = ToyKit.Lit(new Color(0.46f, 0.44f, 0.42f), 0.2f);
            var seatMat = ToyKit.Lit(new Color(0.76f, 0.30f, 0.22f), 0.25f);
            var stageFloorMat = ToyKit.Lit(new Color(0.62f, 0.52f, 0.40f), 0.25f);

            // ---- 1. 貴賓席エリア（x = 0 付近） ----
            Ch4Prim(PrimitiveType.Cube, "VipFloor", m_ch4SetRoot, new Vector3(0f, -0.25f, 0f), new Vector3(15.0f, 0.5f, 6.2f), stoneMat);
            Ch4Prim(PrimitiveType.Cube, "VipCarpet", m_ch4SetRoot, new Vector3(0f, 0.02f, 0.1f), new Vector3(4.2f, 0.04f, 4.4f), carpetMat);
            Ch4Prim(PrimitiveType.Cube, "VipWallBack", m_ch4SetRoot, new Vector3(0f, 2.8f, 2.4f), new Vector3(16.0f, 6.2f, 0.3f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "VipWallSideL", m_ch4SetRoot, new Vector3(-6.2f, 2.8f, 0.2f), new Vector3(0.35f, 6.2f, 5.2f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "VipWallSideR", m_ch4SetRoot, new Vector3(6.2f, 2.8f, 0.2f), new Vector3(0.35f, 6.2f, 5.2f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "VipPillarL", m_ch4SetRoot, new Vector3(-3.2f, 2.6f, 2.15f), new Vector3(0.45f, 5.4f, 0.45f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "VipPillarR", m_ch4SetRoot, new Vector3(3.2f, 2.6f, 2.15f), new Vector3(0.45f, 5.4f, 0.45f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "VipPillarOuterL", m_ch4SetRoot, new Vector3(-5.8f, 2.6f, 2.15f), new Vector3(0.45f, 5.4f, 0.45f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "VipPillarOuterR", m_ch4SetRoot, new Vector3(5.8f, 2.6f, 2.15f), new Vector3(0.45f, 5.4f, 0.45f), goldMat);
            // 手すり（見下ろし感を残しつつ王の顔・胸元に被らない高さへ調整）
            Ch4Prim(PrimitiveType.Cube, "VipRailTop", m_ch4SetRoot, new Vector3(0f, 0.72f, -2.15f), new Vector3(12.6f, 0.12f, 0.16f), goldMat);
            for (int i = -4; i <= 4; i++)
                Ch4Prim(PrimitiveType.Cube, "VipRailPost_" + i, m_ch4SetRoot, new Vector3(i * 1.25f, 0.36f, -2.15f), new Vector3(0.11f, 0.72f, 0.11f), goldMat);
            // 玉座の台座と椅子（だるきんぐを一段高くして威厳を出す）
            Ch4Prim(PrimitiveType.Cube, "VipDais", m_ch4SetRoot, new Vector3(0f, 0.11f, 0.35f), new Vector3(2.8f, 0.22f, 2.1f), carpetMat);
            Ch4Prim(PrimitiveType.Cube, "ThroneBack", m_ch4SetRoot, new Vector3(0f, 1.77f, 0.85f), new Vector3(1.55f, 2.9f, 0.24f), carpetMat);
            Ch4Prim(PrimitiveType.Cube, "ThroneFrameL", m_ch4SetRoot, new Vector3(-0.82f, 1.77f, 0.82f), new Vector3(0.16f, 3.05f, 0.30f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "ThroneFrameR", m_ch4SetRoot, new Vector3(0.82f, 1.77f, 0.82f), new Vector3(0.16f, 3.05f, 0.30f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "ThroneCrown", m_ch4SetRoot, new Vector3(0f, 3.34f, 0.82f), new Vector3(1.75f, 0.22f, 0.30f), goldMat);
            // 貴賓席に座るだるきんぐ（2段積み木＋本編モデル、-Z 方向へ見下ろす）
            m_ch4VipKing = AddGameVisualMember("daruking", new Vector3(0f, 0.22f, 0.12f), 180f, Nakahira.TumikiColor.Red, new Color(0.55f, 0.35f, 0.70f), m_ch4SetRoot, 2, false);
            m_ch4SkyVip = TitleDressingKit.Quad(m_ch4SetRoot, "VipSky", Ch4FinalsOrigin + new Vector3(0f, 4.5f, 14f), new Vector3(36f, 18f, 1f), m_skyDay);

            // ---- 2. 観客席エリア（x = +30 付近） ----
            Vector3 audBase = new Vector3(30f, 0f, 0f);
            for (int step = 0; step < 3; step++)
            {
                float y = step * 0.7f;
                float z = -1.6f + step * 1.8f;
                Ch4Prim(PrimitiveType.Cube, "AudStep_" + step, m_ch4SetRoot, audBase + new Vector3(0f, y - 0.35f, z), new Vector3(11f, 0.7f, 1.8f), standMat);
                Ch4Prim(PrimitiveType.Cube, "AudBench_" + step, m_ch4SetRoot, audBase + new Vector3(0f, y + 0.14f, z + 0.45f), new Vector3(10.6f, 0.24f, 0.55f), seatMat);
            }
            Ch4Prim(PrimitiveType.Cube, "AudRail", m_ch4SetRoot, audBase + new Vector3(0f, 0.6f, -2.45f), new Vector3(11f, 0.12f, 0.12f), goldMat);
            // 客席の七転高校3人（きだる・あおだる・みだる）
            m_ch4AudMembers.Clear();
            m_ch4AudMemberMap.Clear();
            var audKidaru = AddGameVisualMember("kidaru", audBase + new Vector3(-1.7f, 0.7f, 0.15f), 186f, Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f), m_ch4SetRoot, 2, false);
            var audAodaru = AddGameVisualMember("aodaru", audBase + new Vector3(0.0f, 0.7f, 0.15f), 180f, Nakahira.TumikiColor.Blue, new Color(0.20f, 0.42f, 0.85f), m_ch4SetRoot, 2, false);
            var audMidaru = AddGameVisualMember("midaru", audBase + new Vector3(1.7f, 0.7f, 0.15f), 174f, Nakahira.TumikiColor.Green, new Color(0.28f, 0.62f, 0.32f), m_ch4SetRoot, 2, false);
            m_ch4AudMembers.Add(audKidaru);
            m_ch4AudMembers.Add(audAodaru);
            m_ch4AudMembers.Add(audMidaru);
            m_ch4AudMemberMap["kidaru"] = audKidaru;
            m_ch4AudMemberMap["aodaru"] = audAodaru;
            m_ch4AudMemberMap["midaru"] = audMidaru;
            m_ch4SkyAudience = TitleDressingKit.Quad(m_ch4SetRoot, "AudSky", Ch4FinalsOrigin + audBase + new Vector3(0f, 6.5f, 14f), new Vector3(44f, 22f, 1f), m_skyDay);

            // ---- 3. 貴賓席の扉・階段・舞台登場エリア（x = -30 付近） ----
            Vector3 descBase = new Vector3(-30f, 0f, 0f);
            // 決勝の舞台床
            Ch4Prim(PrimitiveType.Cube, "DescStageFloor", m_ch4SetRoot, descBase + new Vector3(0f, -0.25f, -1.2f), new Vector3(18f, 0.5f, 9.5f), stageFloorMat);
            // 貴賓席から舞台へ続く赤い絨毯の階段（6段）＋左右の重厚な石欄干
            for (int s = 0; s < 6; s++)
            {
                float sy = (s + 1) * 0.48f;
                float sz = 1.6f + s * 0.68f;
                Ch4Prim(PrimitiveType.Cube, "DescStair_" + s, m_ch4SetRoot, descBase + new Vector3(0f, sy - 0.24f, sz), new Vector3(3.6f, 0.48f, 0.72f), stoneMat);
                Ch4Prim(PrimitiveType.Cube, "DescStairCarpet_" + s, m_ch4SetRoot, descBase + new Vector3(0f, sy + 0.01f, sz), new Vector3(2.2f, 0.04f, 0.70f), carpetMat);
                // 階段の両脇を埋める石段手すり（宙浮き感を無くし重厚な大階段に見せる）
                Ch4Prim(PrimitiveType.Cube, "DescRailL_" + s, m_ch4SetRoot, descBase + new Vector3(-1.95f, sy * 0.5f + 0.28f, sz), new Vector3(0.32f, sy + 0.56f, 0.74f), stoneMat);
                Ch4Prim(PrimitiveType.Cube, "DescRailR_" + s, m_ch4SetRoot, descBase + new Vector3(1.95f, sy * 0.5f + 0.28f, sz), new Vector3(0.32f, sy + 0.56f, 0.74f), stoneMat);
                Ch4Prim(PrimitiveType.Cube, "DescRailCapL_" + s, m_ch4SetRoot, descBase + new Vector3(-1.95f, sy + 0.58f, sz), new Vector3(0.38f, 0.08f, 0.76f), goldMat);
                Ch4Prim(PrimitiveType.Cube, "DescRailCapR_" + s, m_ch4SetRoot, descBase + new Vector3(1.95f, sy + 0.58f, sz), new Vector3(0.38f, 0.08f, 0.76f), goldMat);
            }
            // 上段の貴賓席バルコニー・左右の支持壁・両開き扉（宙に浮いた印象を解消）
            Ch4Prim(PrimitiveType.Cube, "DescBalcony", m_ch4SetRoot, descBase + new Vector3(0f, 2.75f, 6.4f), new Vector3(16.0f, 0.5f, 3.2f), stoneMat);
            Ch4Prim(PrimitiveType.Cube, "DescBaseWallL", m_ch4SetRoot, descBase + new Vector3(-4.8f, 1.35f, 5.4f), new Vector3(6.2f, 2.8f, 1.4f), stoneMat);
            Ch4Prim(PrimitiveType.Cube, "DescBaseWallR", m_ch4SetRoot, descBase + new Vector3(4.8f, 1.35f, 5.4f), new Vector3(6.2f, 2.8f, 1.4f), stoneMat);
            Ch4Prim(PrimitiveType.Cube, "DescBalconyRailL", m_ch4SetRoot, descBase + new Vector3(-4.6f, 3.45f, 4.9f), new Vector3(5.6f, 0.14f, 0.18f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "DescBalconyRailR", m_ch4SetRoot, descBase + new Vector3(4.6f, 3.45f, 4.9f), new Vector3(5.6f, 0.14f, 0.18f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "DescWallL", m_ch4SetRoot, descBase + new Vector3(-4.6f, 4.9f, 6.8f), new Vector3(6.2f, 4.4f, 0.35f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "DescWallR", m_ch4SetRoot, descBase + new Vector3(4.6f, 4.9f, 6.8f), new Vector3(6.2f, 4.4f, 0.35f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "DescHeader", m_ch4SetRoot, descBase + new Vector3(0f, 6.45f, 6.8f), new Vector3(3.8f, 0.9f, 0.4f), goldMat);
            Ch4Prim(PrimitiveType.Cube, "DescDoorBack", m_ch4SetRoot, descBase + new Vector3(0f, 4.5f, 7.6f), new Vector3(3.6f, 3.6f, 0.2f), ToyKit.Lit(new Color(0.08f, 0.05f, 0.07f), 0.1f));
            var doorLPivot = new GameObject("VipDoorLPivot").transform;
            doorLPivot.SetParent(m_ch4SetRoot, false);
            doorLPivot.localPosition = descBase + new Vector3(-1.55f, 4.5f, 6.75f);
            Ch4Prim(PrimitiveType.Cube, "VipDoorL", doorLPivot, new Vector3(0.76f, 0f, 0f), new Vector3(1.5f, 3.0f, 0.14f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "VipDoorLTrim", doorLPivot, new Vector3(0.76f, 0f, -0.08f), new Vector3(1.25f, 2.65f, 0.04f), goldMat);
            m_ch4VipDoorL = doorLPivot;

            var doorRPivot = new GameObject("VipDoorRPivot").transform;
            doorRPivot.SetParent(m_ch4SetRoot, false);
            doorRPivot.localPosition = descBase + new Vector3(1.55f, 4.5f, 6.75f);
            Ch4Prim(PrimitiveType.Cube, "VipDoorR", doorRPivot, new Vector3(-0.76f, 0f, 0f), new Vector3(1.5f, 3.0f, 0.14f), darkWoodMat);
            Ch4Prim(PrimitiveType.Cube, "VipDoorRTrim", doorRPivot, new Vector3(-0.76f, 0f, -0.08f), new Vector3(1.25f, 2.65f, 0.04f), goldMat);
            m_ch4VipDoorR = doorRPivot;

            // 舞台へ降り立つだるきんぐ（降臨キューで上段から階段を降りてくる）
            m_ch4DescendKing = AddGameVisualMember("daruking", descBase + new Vector3(0f, 0f, -0.35f), 180f, Nakahira.TumikiColor.Red, new Color(0.55f, 0.35f, 0.70f), m_ch4SetRoot, 2, true);
            m_ch4SkyDescend = TitleDressingKit.Quad(m_ch4SetRoot, "DescSky", Ch4FinalsOrigin + descBase + new Vector3(0f, 7f, 16f), new Vector3(48f, 24f, 1f), m_skyDay);

            // ライティング（3エリアそれぞれに配置）
            m_ch4Lights.Clear();
            m_ch4LightDayColors.Clear();
            AddCh4Light("Ch4VipKey", new Vector3(-1.4f, 4.2f, -3.2f), new Color(1.0f, 0.94f, 0.82f), 18f, 18f);
            AddCh4Light("Ch4VipRim", new Vector3(1.8f, 3.4f, 1.4f), new Color(0.88f, 0.78f, 1.0f), 10f, 14f);
            AddCh4Light("Ch4AudKey", audBase + new Vector3(0f, 5.2f, -4.5f), new Color(1.0f, 0.95f, 0.86f), 20f, 22f);
            AddCh4Light("Ch4DescKey", descBase + new Vector3(0f, 5.6f, -4.2f), new Color(1.0f, 0.92f, 0.80f), 22f, 24f);
            AddCh4Light("Ch4DescTop", descBase + new Vector3(0f, 6.2f, 5.2f), new Color(0.95f, 0.86f, 0.74f), 14f, 18f);

            RegisterCh4FinalsShots();
        }

        void RegisterCh4FinalsShots()
        {
            if (m_shots.ContainsKey("S_DARUKING_VIP")) return;

            // S_DARUKING_VIP：最上段の貴賓席に座って見下ろすだるきんぐ（ローアングル・壁端切れ／手すり被りゼロ）
            RegisterShot(new ShotDefinition
            {
                id = "S_DARUKING_VIP",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(-1.05f, 1.15f, -3.75f),
                lookOffset = new Vector3(0f, 1.62f, 0.12f),
                fov = 38f,
                sway = true,
            });

            // S_AUDIENCE_MIDARU：客席のみだる（隣にあおだる・きだる）
            RegisterShot(new ShotDefinition
            {
                id = "S_AUDIENCE_MIDARU",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(31.2f, 2.35f, -3.15f),
                lookOffset = new Vector3(31.45f, 2.00f, 0.15f),
                fov = 38f,
            });

            // S_AUDIENCE_KIDARU：客席のきだる（隣にあおだる）
            RegisterShot(new ShotDefinition
            {
                id = "S_AUDIENCE_KIDARU",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(28.8f, 2.35f, -3.15f),
                lookOffset = new Vector3(28.55f, 2.00f, 0.15f),
                fov = 38f,
            });

            // S_AUDIENCE_AO：客席のあおだる（最終章の客席からの掛け合い用）
            RegisterShot(new ShotDefinition
            {
                id = "S_AUDIENCE_AO",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(30.0f, 2.35f, -3.15f),
                lookOffset = new Vector3(30.0f, 2.00f, 0.15f),
                fov = 38f,
            });

            // S_AUDIENCE_TRIO：客席のきだる・あおだる・みだる3人全員（立ち上がり演出用）
            RegisterShot(new ShotDefinition
            {
                id = "S_AUDIENCE_TRIO",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(30.0f, 2.65f, -4.75f),
                lookOffset = new Vector3(30.0f, 1.85f, 0.15f),
                fov = 44f,
            });

            // S_DARUKING_DESCEND：開いた貴賓席の扉と階段を背に、舞台へ降り立つだるきんぐ
            RegisterShot(new ShotDefinition
            {
                id = "S_DARUKING_DESCEND",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(-30.0f, 2.30f, -6.6f),
                lookOffset = new Vector3(-30.0f, 2.25f, 1.8f),
                fov = 45f,
            });

            // S_DARUKING_STAGE：舞台上のだるきんぐ（頭上余白つき正面寄り）
            RegisterShot(new ShotDefinition
            {
                id = "S_DARUKING_STAGE",
                target = m_ch4SetRoot,
                positionOffset = new Vector3(-30.0f, 1.88f, -3.75f),
                lookOffset = new Vector3(-30.0f, 1.48f, -0.35f),
                fov = 37f,
            });
        }

        void SetCh4VipDoorOpen(bool open)
        {
            if (m_ch4VipDoorL != null) m_ch4VipDoorL.localRotation = Quaternion.Euler(0f, open ? -78f : 0f, 0f);
            if (m_ch4VipDoorR != null) m_ch4VipDoorR.localRotation = Quaternion.Euler(0f, open ? 78f : 0f, 0f);
        }

        void SetCh4FinalsMood(bool sunset)
        {
            SetSunset(sunset);
            var sky = sunset ? m_skySunset : m_skyDay;
            if (m_ch4SkyVip != null) m_ch4SkyVip.GetComponent<Renderer>().sharedMaterial = sky;
            if (m_ch4SkyAudience != null) m_ch4SkyAudience.GetComponent<Renderer>().sharedMaterial = sky;
            if (m_ch4SkyDescend != null) m_ch4SkyDescend.GetComponent<Renderer>().sharedMaterial = sky;
            for (int i = 0; i < m_ch4Lights.Count && i < m_ch4LightDayColors.Count; i++)
            {
                if (m_ch4Lights[i] == null) continue;
                m_ch4Lights[i].color = sunset
                    ? Color.Lerp(m_ch4LightDayColors[i], new Color(1.0f, 0.56f, 0.30f), 0.65f)
                    : m_ch4LightDayColors[i];
            }
        }

        // 第4章のカットシーン（決勝全景 → 貴賓席のだるきんぐ → 相手2人）
        public IEnumerator PlayCh4FinalIntro(StoryChapter chapter)
        {
            BuildCh4FinalsSet();
            BuildStageConversationCast();
            if (m_stageConvRoot != null && m_stageMembers.Count > 0)
            {
                m_stageConvRoot.position = new Vector3(0f, FindStageFloorY(), 0f);
                m_stageConvRoot.gameObject.SetActive(true);
                HideMatchVisualsForStageConv();
            }
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);
            m_time = 0f;
            m_shift = 0f;
            m_skipped = false;
            WasSkipped = false;
            m_advance = false;
            m_baseScale = 1f;
            m_opening = true;
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_arenaMode = false;
            m_nightRoomMode = false;
            m_ch4FinalMode = true;
            m_finalScene = "stage";
            StopDialogueFade();

            Show();
            SetCh4FinalsMood(false);
            SetCh4VipDoorOpen(false);
            SetDarkMood(false);
            m_fadeGroup.alpha = 1f;
            SetCaption(false);
            SetTitle(false);
            SetHint(true);
            SetMemory(false);
            SetCinema(false);

            string defaultCaption = chapter != null && chapter.cutscene != null && !string.IsNullOrEmpty(chapter.cutscene.caption)
                ? chapter.cutscene.caption
                : "全国大会 決勝";
            SetCaptionText(defaultCaption);
            UseStageCamera();
            SetStageWide();
            yield return FadeTo(0f, 0.5f);
            SetCaption(!string.IsNullOrEmpty(defaultCaption));

            var shots = chapter != null && chapter.cutscene != null ? chapter.cutscene.shots : null;
            if (shots == null || shots.Count == 0)
            {
                UseStageCamera();
                SetStageWide();
                yield return Hold(3.0f);
                if (!m_skipped) { ApplyConversationShot("S_DARUKING_VIP"); yield return Hold(3.0f); }
                if (!m_skipped) { SetStageRivals(chapter); yield return Hold(3.4f); }
            }
            else
            {
                foreach (var shot in shots)
                {
                    if (shot == null) continue;
                    string caption = string.IsNullOrEmpty(shot.caption) ? defaultCaption : shot.caption;
                    SetCaptionText(caption);
                    SetCaption(!string.IsNullOrEmpty(caption));

                    switch (shot.view)
                    {
                        case "vip_daruking":
                        case "S_DARUKING_VIP":
                            ApplyConversationShot("S_DARUKING_VIP");
                            break;
                        case "rivals":
                            SetStageRivals(chapter);
                            break;
                        default:
                            UseStageCamera();
                            SetStageWide();
                            break;
                    }
                    yield return Hold(Mathf.Max(0.5f, shot.seconds));
                    if (m_skipped) break;
                }
            }

            SetCaption(false);
            if (!m_skipped)
            {
                SetCinema(true);
                yield return FadeTo(0.65f, 0.5f);
                var card = (RectTransform)m_titleGroup.transform;
                card.localScale = Vector3.one * 1.06f;
                SetTitle(true);
                yield return Tween(0.8f, u => card.localScale = Vector3.one * Mathf.Lerp(1.06f, 1f, u));
                yield return Hold(1.4f);
                SetTitle(false);
            }

            yield return FinishCh4FinalIntro();
        }

        IEnumerator FinishCh4FinalIntro()
        {
            m_opening = false;
            SetHint(false);
            SetCaption(false);
            SetTitle(false);
            SetMemory(false);
            SetCinema(false);
            m_baseScale = 1f;
            m_advance = false;
            WasSkipped = m_skipped;
            yield return FadeTo(1f, 0.35f);
            // 画面が完全に黒くなってから会話用配置・視線へ切り替える
            RestoreRunner();
            RestoreStageIntroCast();
            ShowCh4FinalConversation(false);
            yield return FadeTo(0f, 0.6f);
            m_skipped = false;
        }

        public void ShowCh4FinalConversation(bool sunset)
        {
            BuildCh4FinalsSet();
            BuildStageConversationCast();
            Show();
            StopDialogueFade();
            m_stageMode = false;
            m_venueMode = false;
            ApplyVenueLighting(false, false);
            m_finalMode = false;
            m_arenaMode = false;
            m_nightRoomMode = false;
            m_ch4FinalMode = true;
            m_finalScene = "stage";
            m_opening = false;
            m_advance = false;
            m_baseScale = 1f;
            m_currentStageShotKey = null;
            m_ch4DescendStart = -1f;
            SetDarkMood(false);
            SetCh4FinalsMood(sunset);
            SetCh4VipDoorOpen(false);
            SnapCh4DescendKingToStage();
            SetCinema(true);
            SetCaption(false);
            SetTitle(false);
            SetHint(false);

            if (m_stageConvRoot != null && m_stageMembers.Count > 0)
            {
                m_stageConvRoot.position = new Vector3(0f, FindStageFloorY(), 0f);
                m_stageConvRoot.gameObject.SetActive(true);
                HideMatchVisualsForStageConv();
            }
            foreach (var kv in m_stageMembers)
            {
                if (kv.Value != null && kv.Value.face != null) kv.Value.face.ResetToNormal();
            }
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);

            UseStageCamera();
            StoryLine firstLine = null;
            var lines = m_chapter != null ? (sunset ? m_chapter.after : m_chapter.before) : null;
            if (lines != null)
            {
                foreach (var l in lines)
                {
                    if (l != null && !l.HasChoice) { firstLine = l; break; }
                }
            }
            if (firstLine != null && string.IsNullOrEmpty(firstLine.shot) && !firstLine.direction && !string.IsNullOrEmpty(firstLine.speaker)
                && m_stageMembers.ContainsKey(firstLine.speaker))
            {
                FocusStageConversationSpeaker(firstLine.speaker, immediate: true);
            }
            else
            {
                SetShot(lt => W(0f, 4.2f, -7.2f), lt => W(0f, 1.4f, 0.3f), 46f);
            }
            if (firstLine != null)
            {
                ApplyDialogueExpressions(firstLine);
                ApplyLineCameraZoom(firstLine);
                ApplyDialogueGazeAndMotion(firstLine, snap: true);
            }
        }

        void SnapCh4DescendKingToStage()
        {
            if (m_ch4DescendKing == null) return;
            Vector3 stagePos = new Vector3(-30f, 0f, -0.35f);
            m_ch4DescendKing.basePos = stagePos;
            if (m_ch4DescendKing.lookAt != null)
                m_ch4DescendKing.lookAt.SetBasePose(stagePos, m_ch4DescendKing.baseRot);
            else if (m_ch4DescendKing.root != null)
                m_ch4DescendKing.root.localPosition = stagePos;
        }

        void AnimateCh4Finals()
        {
            if (m_ch4DescendStart < 0f) return;
            float t = m_time - m_ch4DescendStart;

            // 1. 0.0〜0.65秒：貴賓席の両開き扉が重々しく開く
            float doorU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.65f));
            float doorAng = 80f * doorU;
            if (m_ch4VipDoorL != null) m_ch4VipDoorL.localRotation = Quaternion.Euler(0f, -doorAng, 0f);
            if (m_ch4VipDoorR != null) m_ch4VipDoorR.localRotation = Quaternion.Euler(0f, doorAng, 0f);

            // 2. 0.35〜2.05秒：だるきんぐが最上段バルコニーから赤い絨毯の階段を静かに降りて舞台中央へ立つ
            if (m_ch4DescendKing != null)
            {
                float walkU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.35f) / 1.70f));
                Vector3 topPos = new Vector3(-30f, 2.95f, 5.55f);
                Vector3 botPos = new Vector3(-30f, 0f, -0.35f);
                Vector3 curPos = Vector3.Lerp(topPos, botPos, walkU);
                if (walkU > 0.01f && walkU < 0.99f)
                    curPos.y += Mathf.Abs(Mathf.Sin(walkU * Mathf.PI * 6f)) * 0.08f;
                m_ch4DescendKing.basePos = curPos;
                if (m_ch4DescendKing.lookAt != null)
                    m_ch4DescendKing.lookAt.SetBasePose(curPos, m_ch4DescendKing.baseRot);
                else if (m_ch4DescendKing.root != null)
                    m_ch4DescendKing.root.localPosition = curPos;
            }
        }

        void ApplyCh4SetMemberMotion(StoryLine line)
        {
            if (line == null || line.direction || string.IsNullOrEmpty(line.speaker)) return;
            Member target = null;
            if (m_ch4AudMemberMap.TryGetValue(line.speaker, out var audMem)) target = audMem;
            else if (line.speaker == "daruking")
                target = line.shot == "S_DARUKING_VIP" ? m_ch4VipKing : m_ch4DescendKing;
            if (target == null || target.lookAt == null) return;

            string tag = string.IsNullOrWhiteSpace(line.motion) ? "" : line.motion.Trim().ToLowerInvariant();
            switch (tag)
            {
                case "none":
                    target.lookAt.SetMotionMode(StoryCharacterLookAt.MotionMode.None);
                    break;
                case "idle":
                    target.lookAt.SetMotionMode(StoryCharacterLookAt.MotionMode.Idle);
                    target.lookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.None);
                    break;
                case "react":
                    target.lookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.React, 1f);
                    break;
                case "appeal":
                    target.lookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Appeal, 1f);
                    break;
                case "nod":
                    target.lookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Nod, 1f);
                    break;
                default:
                    target.lookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Nod, 1f);
                    break;
            }
        }

        void HandleCh4DialogueLine(StoryLine line)
        {
            if (line == null) return;

            bool startedDescend = false;
            if (!string.IsNullOrEmpty(line.cue))
            {
                if (line.cue == "daruking_descend")
                {
                    startedDescend = true;
                    SetCh4VipDoorOpen(false);
                    m_ch4DescendStart = m_time;
                    if (m_ch4DescendKing != null)
                    {
                        Vector3 topPos = new Vector3(-30f, 2.95f, 5.55f);
                        m_ch4DescendKing.basePos = topPos;
                        if (m_ch4DescendKing.lookAt != null)
                            m_ch4DescendKing.lookAt.SetBasePose(topPos, m_ch4DescendKing.baseRot);
                        else if (m_ch4DescendKing.root != null)
                            m_ch4DescendKing.root.localPosition = topPos;
                    }
                    SetCinema(true);
                    SetDarkMood(true);
                }
                else
                {
                    ApplyDialogueCue(line.cue);
                }
            }

            if (!string.IsNullOrEmpty(line.shot))
            {
                if (line.shot == "S_FINAL_WIDE")
                {
                    m_finalScene = "stage";
                    UseStageCamera();
                    MoveStageCamera("CH4_WIDE", W(0f, 4.2f, -7.2f), W(0f, 1.4f, 0.3f), 46f, immediate: false);
                }
                else
                {
                    m_finalScene = "set";
                    m_currentStageShotKey = null;
                    if (line.shot == "S_DARUKING_STAGE")
                    {
                        // 早送りされても必ず扉全開・舞台中央到達済みに確定する
                        m_ch4DescendStart = -1f;
                        SetCh4VipDoorOpen(true);
                        SnapCh4DescendKingToStage();
                    }
                    if (startedDescend && line.shot == "S_DARUKING_DESCEND")
                    {
                        UseCh4SetCamera();
                        m_currentShotId = "S_DARUKING_DESCEND";
                        m_blendDuration = 0f;
                        // 扉が開く上部から階段を降りるだるきんぐを静かに追従するカメラ
                        SetShot(
                            lt => Ch4FinalsOrigin + new Vector3(-30.0f, Mathf.Lerp(2.95f, 2.18f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((lt - 0.30f) / 1.75f))), -6.65f),
                            lt => Ch4FinalsOrigin + new Vector3(-30.0f, Mathf.Lerp(3.65f, 1.65f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((lt - 0.30f) / 1.75f))), Mathf.Lerp(5.4f, 0.25f, Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((lt - 0.30f) / 1.75f)))),
                            45f);
                    }
                    else
                    {
                        ApplyConversationShot(line.shot);
                    }
                }
                ApplyLineCameraZoom(line);
                ApplyDialogueExpressions(line);
                ApplyDialogueGazeAndMotion(line, snap: false);
                ApplyCh4SetMemberMotion(line);
                return;
            }

            m_finalScene = "stage";
            UseStageCamera();
            if (!string.IsNullOrEmpty(line.speaker) && m_stageMembers.ContainsKey(line.speaker))
                FocusStageConversationSpeaker(line.speaker, immediate: false);
            else
                FocusStageSpeaker(line.speaker);
            ApplyLineCameraZoom(line);
            ApplyDialogueExpressions(line);
            ApplyDialogueGazeAndMotion(line, snap: false);
        }

        //========================================
        // 最終章（二つで足りる王）：トゥルー／バッド専用演出セット
        //========================================

        Transform FinalPrim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat, Vector3 euler = default)
        {
            var t = ToyKit.Primitive(type, name, parent);
            t.localPosition = localPos;
            t.localScale = scale;
            t.localRotation = Quaternion.Euler(euler);
            var r = t.GetComponent<Renderer>();
            if (r != null)
            {
                r.sharedMaterial = mat;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            return t;
        }

        void BuildFinalEndingSet()
        {
            if (m_finalEndBuilt) return;
            m_finalEndBuilt = true;

            m_finalEndRoot = new GameObject("StoryFinalEndingSet").transform;
            m_finalEndRoot.position = FinalEndingOrigin;

            var stageFloorMat = ToyKit.Lit(new Color(0.60f, 0.50f, 0.38f), 0.25f);
            var carpetMat = ToyKit.Lit(new Color(0.62f, 0.10f, 0.14f), 0.25f);
            var goldMat = ToyKit.Lit(new Color(0.92f, 0.72f, 0.24f), 0.75f);
            var purpleMat = ToyKit.Lit(new Color(0.45f, 0.22f, 0.62f), 0.5f);
            var silverMat = ToyKit.Lit(new Color(0.88f, 0.90f, 0.96f), 0.85f);
            var darkStoneMat = ToyKit.Lit(new Color(0.10f, 0.10f, 0.12f), 0.2f);
            var shadowMat = Unlit(new Color(0.05f, 0.05f, 0.07f));
            var shardMat = ToyKit.Lit(new Color(0.18f, 0.16f, 0.20f), 0.25f);
            var woodMat = ToyKit.Lit(new Color(0.42f, 0.28f, 0.16f), 0.25f);
            var ironMat = ToyKit.Lit(new Color(0.22f, 0.20f, 0.22f), 0.35f);

            // ---- 1. トゥルーエンド：王の剣投擲＆打ち返し［パリィ］＆王座・盾の崩壊エリア（x = 0） ----
            FinalPrim(PrimitiveType.Cube, "ParryFloor", m_finalEndRoot, new Vector3(0f, -0.25f, 0f), new Vector3(14f, 0.5f, 9f), stageFloorMat);
            FinalPrim(PrimitiveType.Cube, "ParryCarpet", m_finalEndRoot, new Vector3(0f, 0.02f, 0f), new Vector3(11f, 0.04f, 2.8f), carpetMat);
            TitleDressingKit.Quad(m_finalEndRoot, "ParrySky", FinalEndingOrigin + new Vector3(0f, 6f, 15f), new Vector3(44f, 22f, 1f), m_skySunset);

            // あかだる（左、+X 向き）とだるきんぐ（右、-X 向き）
            m_parryAkadaru = AddGameVisualMember("akadaru", new Vector3(-2.6f, 0f, 0f), 90f, Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f), m_finalEndRoot, 3, true);
            if (m_parryAkadaru != null && m_parryAkadaru.root != null)
            {
                m_parryAkadaruHammerPivot = m_parryAkadaru.root.Find("HammerPivot");
                if (m_parryAkadaruHammerPivot != null)
                    m_parryAkadaruHammerBaseRot = m_parryAkadaruHammerPivot.localRotation;
                // パリィ振り抜きアニメを AnimateFinalEnding で直接制御するため LookAt 側のハンマー回転干渉を外す
                if (m_parryAkadaru.lookAt != null) m_parryAkadaru.lookAt.SetHammerPivot(null);
            }
            m_parryDaruking = AddGameVisualMember("daruking", new Vector3(2.4f, 0f, 0f), -90f, Nakahira.TumikiColor.Red, new Color(0.55f, 0.35f, 0.70f), m_finalEndRoot, 2, false);

            // 王座と盾（競技・権威の象徴。パリィの衝撃でこれらが砕け散る。流血・負傷は一切描かない）
            m_parryThrone = new GameObject("KingThrone").transform;
            m_parryThrone.SetParent(m_finalEndRoot, false);
            m_parryThrone.localPosition = new Vector3(3.6f, 0f, 0f);
            m_parryDebris.Clear();
            m_parryDebrisBasePos.Clear();
            m_parryDebrisVel.Clear();

            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ThroneSeat", m_parryThrone, new Vector3(0f, 0.45f, 0f), new Vector3(1.1f, 0.9f, 1.5f), carpetMat), new Vector3(1.8f, 1.4f, -1.2f));
            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ThroneBack", m_parryThrone, new Vector3(0.45f, 1.65f, 0f), new Vector3(0.24f, 2.6f, 1.55f), carpetMat), new Vector3(2.8f, 2.4f, 0.6f));
            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ThroneFrameL", m_parryThrone, new Vector3(0.42f, 1.65f, -0.82f), new Vector3(0.30f, 2.75f, 0.18f), goldMat), new Vector3(2.2f, 2.8f, -2.1f));
            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ThroneFrameR", m_parryThrone, new Vector3(0.42f, 1.65f, 0.82f), new Vector3(0.30f, 2.75f, 0.18f), goldMat), new Vector3(2.4f, 2.5f, 2.2f));
            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ThroneCrown", m_parryThrone, new Vector3(0.42f, 3.05f, 0f), new Vector3(0.32f, 0.24f, 1.85f), goldMat), new Vector3(1.9f, 3.6f, 0.2f));

            m_parryShield = new GameObject("KingShield").transform;
            m_parryShield.SetParent(m_finalEndRoot, false);
            m_parryShield.localPosition = new Vector3(1.55f, 1.15f, -0.45f);
            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ShieldTop", m_parryShield, new Vector3(0f, 0.34f, 0f), new Vector3(0.14f, 0.62f, 0.92f), purpleMat), new Vector3(1.2f, 2.9f, -1.8f));
            AddParryDebris(FinalPrim(PrimitiveType.Cube, "ShieldBottom", m_parryShield, new Vector3(0f, -0.32f, 0f), new Vector3(0.14f, 0.58f, 0.72f), goldMat), new Vector3(1.6f, 1.9f, 1.5f));
            // 崩れる積み木破片（王の2段の象徴）
            AddParryDebris(FinalPrim(PrimitiveType.Cylinder, "KingBlockBreak0", m_finalEndRoot, new Vector3(2.4f, 0.25f, 0f), new Vector3(0.95f, 0.24f, 0.95f), purpleMat), new Vector3(2.5f, 2.1f, -2.4f));
            AddParryDebris(FinalPrim(PrimitiveType.Cylinder, "KingBlockBreak1", m_finalEndRoot, new Vector3(2.4f, 0.75f, 0f), new Vector3(0.95f, 0.24f, 0.95f), goldMat), new Vector3(2.1f, 3.0f, 2.3f));

            // 投擲される王の剣（仮モデル）
            m_parrySword = new GameObject("KingThrownSword").transform;
            m_parrySword.SetParent(m_finalEndRoot, false);
            FinalPrim(PrimitiveType.Cube, "Blade", m_parrySword, new Vector3(-0.65f, 0f, 0f), new Vector3(1.35f, 0.10f, 0.20f), silverMat);
            FinalPrim(PrimitiveType.Cube, "Guard", m_parrySword, new Vector3(0.05f, 0f, 0f), new Vector3(0.12f, 0.14f, 0.56f), goldMat);
            FinalPrim(PrimitiveType.Cylinder, "Grip", m_parrySword, new Vector3(0.32f, 0f, 0f), new Vector3(0.10f, 0.24f, 0.10f), purpleMat, new Vector3(0f, 0f, 90f));
            m_parrySword.gameObject.SetActive(false);

            // パリィの閃光球
            m_parryFlash = FinalPrim(PrimitiveType.Sphere, "ParryFlash", m_finalEndRoot, new Vector3(-1.3f, 1.35f, 0f), Vector3.one * 0.1f, Unlit(new Color(1f, 0.98f, 0.85f)));
            m_parryFlash.gameObject.SetActive(false);

            AddFinalLight("ParryKey", new Vector3(-1.5f, 5.2f, -4.5f), new Color(1.0f, 0.82f, 0.58f), 22f, 24f);
            AddFinalLight("ParryRim", new Vector3(3.0f, 4.0f, 3.0f), new Color(0.82f, 0.66f, 1.0f), 14f, 18f);

            // ---- 2. トゥルーエンド：部室の飾り（壁の父の槌＋「新生王冠大会 開幕！」横断幕＋ゲスト2人） ----
            BuildTrueRoomExtras(woodMat, ironMat, goldMat);

            // ---- 3. バッドエンド：闇落ち・闘技場崩壊・黒い影エリア（x = +40 / +80 / +120） ----
            BuildBadEndingAreas(darkStoneMat, shadowMat, shardMat, woodMat, ironMat);

            RegisterFinalEndingShots();
            ResetFinalEndingVisuals();
        }

        void AddParryDebris(Transform t, Vector3 vel)
        {
            m_parryDebris.Add(t);
            m_parryDebrisBasePos.Add(t.localPosition);
            m_parryDebrisVel.Add(vel);
        }

        void AddFinalLight(string name, Vector3 localPos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(m_finalEndRoot, false);
            go.transform.localPosition = localPos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.shadows = LightShadows.None;
        }

        void BuildTrueRoomExtras(Material woodMat, Material ironMat, Material goldMat)
        {
            // 部室の壁（WallBack z=4.84 付近）に飾る父の槌と「新生王冠大会 開幕！」の横断幕
            m_trueRoomPropsRoot = new GameObject("TrueEndRoomWallProps").transform;
            m_trueRoomPropsRoot.SetParent(m_root, false);

            // 左側：父の古い槌を飾る木製額＋槌
            FinalPrim(PrimitiveType.Cube, "HammerPlaque", m_trueRoomPropsRoot, new Vector3(-3.3f, 2.75f, 4.78f), new Vector3(1.55f, 1.05f, 0.06f), woodMat);
            FinalPrim(PrimitiveType.Cube, "HammerPlaqueTrim", m_trueRoomPropsRoot, new Vector3(-3.3f, 2.75f, 4.75f), new Vector3(1.42f, 0.92f, 0.03f), Unlit(new Color(0.95f, 0.91f, 0.82f)));
            var wallHammer = new GameObject("WallFatherHammer").transform;
            wallHammer.SetParent(m_trueRoomPropsRoot, false);
            wallHammer.localPosition = new Vector3(-3.3f, 2.75f, 4.65f);
            wallHammer.localRotation = Quaternion.Euler(0f, 0f, 18f);
            FinalPrim(PrimitiveType.Cylinder, "Handle", wallHammer, new Vector3(-0.22f, 0f, 0f), new Vector3(0.08f, 0.44f, 0.08f), woodMat, new Vector3(0f, 0f, 90f));
            FinalPrim(PrimitiveType.Cylinder, "Head", wallHammer, new Vector3(0.24f, 0f, 0f), new Vector3(0.24f, 0.24f, 0.24f), ironMat, new Vector3(90f, 0f, 0f));

            // 横：横断幕「新生王冠大会 開幕！」
            FinalPrim(PrimitiveType.Cube, "TrueBannerFrame", m_trueRoomPropsRoot, new Vector3(0.25f, 3.05f, 4.78f), new Vector3(4.3f, 1.35f, 0.05f), goldMat);
            FinalPrim(PrimitiveType.Cube, "TrueBannerCloth", m_trueRoomPropsRoot, new Vector3(0.25f, 3.05f, 4.74f), new Vector3(4.12f, 1.18f, 0.04f), Unlit(new Color(0.80f, 0.14f, 0.12f)));
            var bannerText = TitleDressingKit.Text(m_trueRoomPropsRoot, PresentationSettings.DefaultFont,
                "新生王冠大会 開幕！", Vector3.zero, new Vector2(3.9f, 1.0f), 3.6f,
                new Color(1f, 0.96f, 0.84f), new Color(0.28f, 0.04f, 0.03f), 0.06f, 0f);
            bannerText.transform.localPosition = new Vector3(0.25f, 3.05f, 4.70f);
            bannerText.transform.localRotation = Quaternion.identity;
            bannerText.fontStyle = FontStyles.Bold;
            bannerText.alignment = TextAlignmentOptions.Center;

            m_trueRoomPropsRoot.gameObject.SetActive(false);

            // 部室ゲスト（いわだる・へびだる）：トゥルーエンドの部室場面だけ表示
            m_roomGuestIwadaru = AddGameVisualMember("iwadaru", new Vector3(-3.35f, 0f, 1.85f), 145f, Nakahira.TumikiColor.Red, new Color(0.50f, 0.47f, 0.42f), m_root, 3, true);
            m_roomGuestHebidaru = AddGameVisualMember("hebidaru", new Vector3(3.35f, 0f, 0.75f), -145f, Nakahira.TumikiColor.Green, new Color(0.42f, 0.75f, 0.27f), m_root, 3, true);
            m_roomMembers["iwadaru"] = m_roomGuestIwadaru;
            m_roomMembers["hebidaru"] = m_roomGuestHebidaru;
            if (m_roomGuestIwadaru.root != null) m_roomGuestIwadaru.root.gameObject.SetActive(false);
            if (m_roomGuestHebidaru.root != null) m_roomGuestHebidaru.root.gameObject.SetActive(false);
        }

        void BuildBadEndingAreas(Material darkStoneMat, Material shadowMat, Material shardMat, Material woodMat, Material ironMat)
        {
            // A. 闇落ちエリア（x = +40）：あかだるの赤い頭が黒ずんでいき、積み木の欠片が全身にまとわりつく
            Vector3 corruptBase = new Vector3(40f, 0f, 0f);
            m_badCorruptRoot = new GameObject("BadCorruptArea").transform;
            m_badCorruptRoot.SetParent(m_finalEndRoot, false);
            m_badCorruptRoot.localPosition = corruptBase;
            FinalPrim(PrimitiveType.Cube, "DarkFloor", m_badCorruptRoot, new Vector3(0f, -0.25f, 0f), new Vector3(14f, 0.5f, 14f), darkStoneMat);

            // 影の体＋赤から黒へ変色する頭
            for (int i = 0; i < 2; i++)
                FinalPrim(PrimitiveType.Cylinder, "DarkBody" + i, m_badCorruptRoot, new Vector3(0f, 0.25f + i * 0.5f, 0f), new Vector3(0.92f, 0.24f, 0.92f), shadowMat);
            m_badHeadMat = new Material(ToyKit.Lit(new Color(0.88f, 0.22f, 0.18f), 0.35f));
            var badHead = FinalPrim(PrimitiveType.Sphere, "CorruptHead", m_badCorruptRoot, new Vector3(0f, 1.48f, 0f), new Vector3(0.95f, 0.90f, 0.95f), m_badHeadMat);
            m_badHeadRenderer = badHead.GetComponent<Renderer>();
            // 父の古い槌（右手に傾けて持つシルエット）
            var badHammer = new GameObject("CorruptHammer").transform;
            badHammer.SetParent(m_badCorruptRoot, false);
            badHammer.localPosition = new Vector3(0.75f, 0.72f, -0.1f);
            badHammer.localRotation = Quaternion.Euler(0f, 0f, -24f);
            FinalPrim(PrimitiveType.Cylinder, "Handle", badHammer, new Vector3(0f, 0.35f, 0f), new Vector3(0.08f, 0.45f, 0.08f), woodMat);
            FinalPrim(PrimitiveType.Cylinder, "Head", badHammer, new Vector3(0f, 0.80f, 0f), new Vector3(0.24f, 0.24f, 0.24f), ironMat, new Vector3(0f, 0f, 90f));

            // 全身にまとわりつく積み木の欠片（16個）
            m_badSwirlShards.Clear();
            for (int i = 0; i < 16; i++)
            {
                var shard = FinalPrim(PrimitiveType.Cube, "Shard_" + i, m_badCorruptRoot, Vector3.zero, new Vector3(0.22f, 0.14f, 0.22f), shardMat);
                m_badSwirlShards.Add(shard);
            }
            AddFinalLight("BadCorruptSpot", corruptBase + new Vector3(0f, 3.8f, -2.5f), new Color(0.68f, 0.62f, 0.74f), 9f, 12f);

            // B. 闘技場崩壊エリア（x = +80）：積み木の塔が次々と崩れていく
            Vector3 collapseBase = new Vector3(80f, 0f, 0f);
            m_badCollapseRoot = new GameObject("BadCollapseArea").transform;
            m_badCollapseRoot.SetParent(m_finalEndRoot, false);
            m_badCollapseRoot.localPosition = collapseBase;
            FinalPrim(PrimitiveType.Cube, "CollapseFloor", m_badCollapseRoot, new Vector3(0f, -0.25f, 0f), new Vector3(16f, 0.5f, 14f), darkStoneMat);
            m_badTowerBlocks.Clear();
            m_badTowerBasePos.Clear();
            float[] towerXs = { -3.2f, 0f, 3.2f };
            for (int tIdx = 0; tIdx < towerXs.Length; tIdx++)
            {
                for (int h = 0; h < 5; h++)
                {
                    Vector3 bp = new Vector3(towerXs[tIdx], 0.26f + h * 0.52f, (tIdx - 1) * 0.8f);
                    var blk = FinalPrim(PrimitiveType.Cylinder, $"Tower_{tIdx}_{h}", m_badCollapseRoot, bp, new Vector3(1.1f, 0.25f, 1.1f), shardMat);
                    m_badTowerBlocks.Add(blk);
                    m_badTowerBasePos.Add(bp);
                }
            }
            AddFinalLight("BadCollapseLight", collapseBase + new Vector3(0f, 5.2f, -4.0f), new Color(0.55f, 0.52f, 0.64f), 11f, 18f);

            // C. 静寂・崩れた積み木の山に一人立つ黒い影エリア（x = +120）
            Vector3 pileBase = new Vector3(120f, 0f, 0f);
            m_badShadowRoot = new GameObject("BadShadowPileArea").transform;
            m_badShadowRoot.SetParent(m_finalEndRoot, false);
            m_badShadowRoot.localPosition = pileBase;
            FinalPrim(PrimitiveType.Cube, "PileFloor", m_badShadowRoot, new Vector3(0f, -0.25f, 0f), new Vector3(16f, 0.5f, 14f), darkStoneMat);
            // 崩れた積み木の山
            var rng = new System.Random(20261127);
            for (int i = 0; i < 18; i++)
            {
                float px = (float)(rng.NextDouble() * 5.2 - 2.6);
                float pz = (float)(rng.NextDouble() * 3.0 - 1.5);
                float py = Mathf.Max(0.22f, 1.05f - (Mathf.Abs(px) * 0.28f + Mathf.Abs(pz) * 0.22f));
                FinalPrim(PrimitiveType.Cylinder, "PileBlock_" + i, m_badShadowRoot,
                    new Vector3(px, py, pz), new Vector3(1.0f, 0.24f, 1.0f), shardMat,
                    new Vector3((float)(rng.NextDouble() * 36 - 18), (float)(rng.NextDouble() * 360), (float)(rng.NextDouble() * 36 - 18)));
            }
            // 山の上に一人立つ黒い影（あかだる自身の影＋父の古い槌）
            var loneShadow = new GameObject("LoneDarkShadow").transform;
            loneShadow.SetParent(m_badShadowRoot, false);
            loneShadow.localPosition = new Vector3(0f, 1.15f, 0f);
            for (int i = 0; i < 2; i++)
                FinalPrim(PrimitiveType.Cylinder, "Body" + i, loneShadow, new Vector3(0f, 0.25f + i * 0.5f, 0f), new Vector3(0.86f, 0.24f, 0.86f), shadowMat);
            FinalPrim(PrimitiveType.Sphere, "Head", loneShadow, new Vector3(0f, 1.44f, 0f), new Vector3(0.92f, 0.88f, 0.92f), shadowMat);
            FinalPrim(PrimitiveType.Cylinder, "ShadowHammerHandle", loneShadow, new Vector3(0.68f, 0.55f, 0f), new Vector3(0.07f, 0.55f, 0.07f), shadowMat, new Vector3(0f, 0f, -15f));
            FinalPrim(PrimitiveType.Cylinder, "ShadowHammerHead", loneShadow, new Vector3(0.82f, 0.12f, 0f), new Vector3(0.22f, 0.22f, 0.22f), shadowMat, new Vector3(90f, 0f, 0f));
            // 後ろからの淡い逆光で黒い影の輪郭だけ浮かせる
            AddFinalLight("BadShadowRim", pileBase + new Vector3(0f, 3.2f, 3.8f), new Color(0.55f, 0.56f, 0.68f), 14f, 16f);
        }

        void RegisterFinalEndingShots()
        {
            if (m_shots.ContainsKey("S_FINAL_PARRY")) return;

            RegisterShot(new ShotDefinition
            {
                id = "S_FINAL_PARRY",
                target = m_finalEndRoot,
                positionOffset = new Vector3(-0.15f, 2.35f, -6.2f),
                lookOffset = new Vector3(0.2f, 1.25f, 0f),
                fov = 42f,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_FINAL_KING_EXIT",
                target = m_finalEndRoot,
                positionOffset = new Vector3(0.4f, 2.0f, -5.0f),
                lookOffset = new Vector3(2.4f, 1.15f, 0f),
                fov = 38f,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_ROOM_TRUE_WIDE",
                target = m_root,
                positionOffset = new Vector3(0f, 2.35f, -4.1f),
                lookOffset = new Vector3(0f, 1.35f, 1.5f),
                fov = 48f,
                sway = true,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_ROOM_TRUE_IWA",
                target = m_root,
                positionOffset = new Vector3(-1.35f, 1.75f, -0.35f),
                lookOffset = new Vector3(-3.35f, 1.35f, 1.85f),
                fov = 38f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_ROOM_TRUE_HEBI",
                target = m_root,
                positionOffset = new Vector3(1.15f, 1.75f, -1.25f),
                lookOffset = new Vector3(3.35f, 1.35f, 0.75f),
                fov = 38f,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_ROOM_TRUE_WALL",
                target = m_root,
                positionOffset = new Vector3(-1.1f, 2.75f, 0.1f),
                lookOffset = new Vector3(-1.0f, 2.90f, 4.75f),
                fov = 44f,
                sway = true,
                memberVisibility = 1,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_BAD_CORRUPT",
                target = m_finalEndRoot,
                positionOffset = new Vector3(40.0f, 1.85f, -3.4f),
                lookOffset = new Vector3(40.0f, 1.25f, 0f),
                fov = 38f,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_BAD_COLLAPSE",
                target = m_finalEndRoot,
                positionOffset = new Vector3(80.0f, 3.1f, -7.2f),
                lookOffset = new Vector3(80.0f, 1.4f, 0f),
                fov = 46f,
            });
            RegisterShot(new ShotDefinition
            {
                id = "S_BAD_SHADOW_PILE",
                target = m_finalEndRoot,
                positionOffset = new Vector3(120.0f, 2.55f, -6.2f),
                lookOffset = new Vector3(120.0f, 1.65f, 0f),
                fov = 42f,
                sway = true,
            });
        }

        void ResetFinalEndingVisuals()
        {
            m_audStandStart = -1f;
            m_swordThrowStart = -1f;
            m_parryImpactStart = -1f;
            m_kingExitStart = -1f;
            m_parryShatterPlayed = false;
            m_badCorruptStart = -1f;
            m_badCollapseStart = -1f;
            if (m_trueRoomPropsRoot != null) m_trueRoomPropsRoot.gameObject.SetActive(false);
            if (m_wallPaper != null) m_wallPaper.gameObject.SetActive(true);
            if (m_roomGuestIwadaru != null && m_roomGuestIwadaru.root != null) m_roomGuestIwadaru.root.gameObject.SetActive(false);
            if (m_roomGuestHebidaru != null && m_roomGuestHebidaru.root != null) m_roomGuestHebidaru.root.gameObject.SetActive(false);
            if (m_parrySword != null) m_parrySword.gameObject.SetActive(false);
            if (m_parryFlash != null) m_parryFlash.gameObject.SetActive(false);
            if (m_parryAkadaruHammerPivot != null) m_parryAkadaruHammerPivot.localRotation = m_parryAkadaruHammerBaseRot;
            if (m_parryAkadaru != null && m_parryAkadaru.face != null) m_parryAkadaru.face.ResetToNormal();
            if (m_parryDaruking != null && m_parryDaruking.root != null)
            {
                m_parryDaruking.root.gameObject.SetActive(true);
                Vector3 kingPos = new Vector3(2.4f, 0f, 0f);
                Quaternion kingRot = Quaternion.Euler(0f, -90f, 0f);
                m_parryDaruking.basePos = kingPos;
                m_parryDaruking.baseRot = kingRot;
                if (m_parryDaruking.lookAt != null) m_parryDaruking.lookAt.SetBasePose(kingPos, kingRot);
                else
                {
                    m_parryDaruking.root.localPosition = kingPos;
                    m_parryDaruking.root.localRotation = kingRot;
                }
            }
            for (int i = 0; i < m_parryDebris.Count && i < m_parryDebrisBasePos.Count; i++)
            {
                if (m_parryDebris[i] == null) continue;
                m_parryDebris[i].gameObject.SetActive(true);
                m_parryDebris[i].localPosition = m_parryDebrisBasePos[i];
                m_parryDebris[i].localRotation = Quaternion.identity;
            }
            if (m_badHeadMat != null) m_badHeadMat.color = new Color(0.88f, 0.22f, 0.18f);
            for (int i = 0; i < m_badTowerBlocks.Count && i < m_badTowerBasePos.Count; i++)
            {
                if (m_badTowerBlocks[i] == null) continue;
                m_badTowerBlocks[i].gameObject.SetActive(true);
                m_badTowerBlocks[i].localPosition = m_badTowerBasePos[i];
                m_badTowerBlocks[i].localRotation = Quaternion.identity;
            }
            for (int i = 0; i < m_ch4AudMembers.Count; i++)
            {
                var m = m_ch4AudMembers[i];
                if (m != null && m.root != null) m.root.localPosition = m.basePos;
            }
        }

        // トゥルーエンド：暗転＋テロップ「数日後 ― 七転高校 部室」を挟んで部室へ切り替える
        public IEnumerator TransitionToTrueRoom(string captionText = "数日後 ― 七転高校 部室")
        {
            BuildFinalEndingSet();
            StopDialogueFade();
            yield return FadeTo(1f, 0.45f);

            m_finalScene = "room";
            m_stageMode = false;
            if (m_stageConvRoot != null) m_stageConvRoot.gameObject.SetActive(false);
            ResetDialogueGazeState();
            ClearAllLookAt(immediate: true);
            UseRoomCamera();
            SetDarkMood(false);
            SetNightRoom(false);
            SetSunset(false);
            if (m_doll != null) m_doll.gameObject.SetActive(false);
            if (m_wallPaper != null) m_wallPaper.gameObject.SetActive(false);
            if (m_trueRoomPropsRoot != null) m_trueRoomPropsRoot.gameObject.SetActive(true);
            SetRoomMembersVisible(true);
            if (m_roomGuestIwadaru != null && m_roomGuestIwadaru.root != null) m_roomGuestIwadaru.root.gameObject.SetActive(true);
            if (m_roomGuestHebidaru != null && m_roomGuestHebidaru.root != null) m_roomGuestHebidaru.root.gameObject.SetActive(true);
            ApplyConversationShot("S_ROOM_TRUE_WIDE");
            ApplyDialogueGazeAndMotion(new StoryLine { speaker = "akadaru", lookTarget = "midaru" }, snap: true);

            // 暗転中にテロップを静かに表示する
            SetCaptionText(captionText);
            SetCaption(true);
            yield return new WaitForSecondsRealtime(1.8f);
            SetCaption(false);

            yield return FadeTo(0f, 0.55f);
        }

        void HandleFinalDialogueLine(StoryLine line)
        {
            if (line == null) return;
            BuildCh4FinalsSet();
            BuildFinalEndingSet();

            if (!string.IsNullOrEmpty(line.cue))
                ApplyFinalCue(line.cue);

            if (!string.IsNullOrEmpty(line.shot))
            {
                if (line.shot == "S_FINAL_WIDE")
                {
                    m_finalScene = "stage";
                    m_stageMode = true;
                    UseStageCamera();
                    MoveStageCamera("FINAL_WIDE", W(0f, 4.2f, -7.2f), W(0f, 1.4f, 0.3f), 46f, immediate: false);
                    ApplyLineCameraZoom(line);
                    ApplyDialogueExpressions(line);
                    ApplyDialogueGazeAndMotion(line, snap: false);
                    return;
                }
                if (line.shot == "S_FINAL_FACEOFF")
                {
                    m_finalScene = "stage";
                    m_stageMode = true;
                    SetStageFaceoff(m_chapter);
                    ApplyLineCameraZoom(line);
                    ApplyDialogueExpressions(line);
                    ApplyDialogueGazeAndMotion(line, snap: false);
                    return;
                }
                if (line.shot.StartsWith("S_AUDIENCE_"))
                {
                    m_currentStageShotKey = null;
                    UseCh4SetCamera();
                    ApplyConversationShot(line.shot);
                    ApplyLineCameraZoom(line);
                    ApplyCh4SetMemberMotion(line);
                    return;
                }
                if (line.shot.StartsWith("S_FINAL_") || line.shot.StartsWith("S_BAD_"))
                {
                    m_finalScene = "ending";
                    m_stageMode = false;
                    m_currentStageShotKey = null;
                    UseArenaCamera();
                    if (line.shot.StartsWith("S_FINAL_"))
                        m_camera.backgroundColor = new Color(0.24f, 0.14f, 0.16f);
                    ApplyConversationShot(line.shot);
                    ApplyLineCameraZoom(line);
                    if (m_parryAkadaru != null && m_parryAkadaru.face != null)
                    {
                        if (line.speaker == "akadaru" && !string.IsNullOrWhiteSpace(line.expression))
                            m_parryAkadaru.face.SetExpression(line.expression);
                        else if (line.faces != null)
                        {
                            for (int fi = 0; fi < line.faces.Count; fi++)
                            {
                                var ov = line.faces[fi];
                                if (ov != null && ov.characterId == "akadaru" && !string.IsNullOrWhiteSpace(ov.expression))
                                    m_parryAkadaru.face.SetExpression(ov.expression);
                            }
                        }
                    }
                    return;
                }
                if (line.shot.StartsWith("S_ROOM_") || line.shot == "S_AKA" || line.shot == "S_AO" || line.shot == "S_MI" || line.shot == "S_KIDARU")
                {
                    m_finalScene = "room";
                    m_stageMode = false;
                    m_currentStageShotKey = null;
                    UseRoomCamera();
                    ApplyConversationShot(line.shot);
                    ApplyLineCameraZoom(line);
                    ApplyDialogueExpressions(line);
                    ApplyDialogueGazeAndMotion(line, snap: false);
                    return;
                }
            }

            if (m_finalScene == "room")
            {
                UseRoomCamera();
                FocusRoomSpeaker(line.speaker);
                ApplyLineCameraZoom(line);
                ApplyDialogueExpressions(line);
                ApplyDialogueGazeAndMotion(line, snap: false);
            }
            else if (m_finalScene == "stage")
            {
                UseStageCamera();
                if (!string.IsNullOrEmpty(line.speaker) && m_stageMembers.ContainsKey(line.speaker))
                    FocusStageConversationSpeaker(line.speaker, immediate: false);
                else
                    FocusStageSpeaker(line.speaker);
                ApplyLineCameraZoom(line);
                ApplyDialogueExpressions(line);
                ApplyDialogueGazeAndMotion(line, snap: false);
            }
            else if (m_finalScene == "ending")
            {
                ApplyLineCameraZoom(line);
                if (m_parryAkadaru != null && m_parryAkadaru.face != null && line.speaker == "akadaru" && !string.IsNullOrWhiteSpace(line.expression))
                    m_parryAkadaru.face.SetExpression(line.expression);
            }
        }

        void ApplyFinalCue(string cue)
        {
            switch (cue)
            {
                case "audience_stand":
                    m_audStandStart = m_time;
                    for (int ai = 0; ai < m_ch4AudMembers.Count; ai++)
                    {
                        var am = m_ch4AudMembers[ai];
                        if (am != null && am.lookAt != null)
                            am.lookAt.PlayOneShot(StoryCharacterLookAt.OneShotMotion.Appeal, ai % 2 == 0 ? 1f : -1f);
                    }
                    break;

                case "king_sword_throw":
                    ResetFinalEndingVisuals();
                    m_finalScene = "ending";
                    m_stageMode = false;
                    m_swordThrowStart = m_time;
                    if (m_parryAkadaru != null && m_parryAkadaru.face != null)
                        m_parryAkadaru.face.SetExpression("serious");
                    if (m_parrySword != null)
                    {
                        m_parrySword.gameObject.SetActive(true);
                        m_parrySword.localPosition = new Vector3(1.8f, 1.35f, 0f);
                        m_parrySword.localRotation = Quaternion.identity;
                    }
                    break;

                case "parry_shatter":
                    m_finalScene = "ending";
                    m_stageMode = false;
                    m_swordThrowStart = -1f;
                    m_parryImpactStart = m_time;
                    m_parryShatterPlayed = false;
                    m_camShake = 0.42f;
                    m_fovPunch = 6f;
                    if (m_parryAkadaru != null && m_parryAkadaru.face != null)
                        m_parryAkadaru.face.SetExpression("angry");
                    if (m_parrySword != null)
                    {
                        m_parrySword.gameObject.SetActive(true);
                        m_parrySword.localPosition = new Vector3(-1.25f, 1.35f, 0f);
                        m_parrySword.localRotation = Quaternion.Euler(0f, 180f, 0f);
                    }
                    // 巨大なベージュ仮球ではなく、本物のパリィ衝撃VFX＋単発白閃光を再生する
                    if (m_parryFlash != null) m_parryFlash.gameObject.SetActive(false);
                    EnsureVfxPlayer().PlayAt("fx_parry_impact", FinalEndingOrigin + new Vector3(-1.25f, 1.35f, 0f), Quaternion.identity, null, 1.25f);
                    EnsureVfxPlayer().Play("fx_flash");
                    // ヒットストップ（一瞬だけ時間を遅らせてパリィの手応えを作る）
                    if (m_slowMo != null) StopCoroutine(m_slowMo);
                    m_slowMo = StartCoroutine(SlowMo(0.08f, 0.14f));
                    break;

                case "king_exit":
                    m_kingExitStart = m_time;
                    break;

                case "bad_strike_blackout":
                case "bad_blackout_only":
                case "bad_ending_card":
                    StopDialogueFade();
                    m_finalScene = "ending";
                    m_stageMode = false;
                    if (m_fadeGroup != null) m_fadeGroup.alpha = 1f;
                    break;

                case "bad_corrupt_start":
                    StopDialogueFade();
                    m_finalScene = "ending";
                    m_stageMode = false;
                    m_badCorruptStart = m_time;
                    if (m_badHeadMat != null) m_badHeadMat.color = new Color(0.88f, 0.22f, 0.18f);
                    m_dialogueFadeRoutine = StartCoroutine(FadeDialogueTo(0.12f, 0.7f));
                    break;

                case "bad_arena_collapse":
                    StopDialogueFade();
                    m_finalScene = "ending";
                    m_stageMode = false;
                    m_badCollapseStart = m_time;
                    m_camShake = 0.25f;
                    m_dialogueFadeRoutine = StartCoroutine(FadeDialogueTo(0.15f, 0.45f));
                    break;

                case "bad_shadow_pile":
                    StopDialogueFade();
                    m_finalScene = "ending";
                    m_stageMode = false;
                    m_dialogueFadeRoutine = StartCoroutine(FadeDialogueTo(0.18f, 0.65f));
                    break;

                default:
                    ApplyDialogueCue(cue);
                    break;
            }
        }

        void AnimateFinalEnding()
        {
            // 1. 客席3人の立ち上がりアニメーション
            if (m_audStandStart >= 0f)
            {
                float u = Mathf.Clamp01((m_time - m_audStandStart) / 0.45f);
                float lift = Mathf.Sin(u * Mathf.PI) * 0.35f + 0.18f * u;
                for (int i = 0; i < m_ch4AudMembers.Count; i++)
                {
                    var m = m_ch4AudMembers[i];
                    if (m != null && m.root != null)
                        m.root.localPosition = m.basePos + new Vector3(0f, lift, 0f);
                }
            }

            // 2. 王の剣の投擲アニメーション＋あつだるの振りかぶり
            if (m_swordThrowStart >= 0f && m_parrySword != null)
            {
                float u = Mathf.Clamp01((m_time - m_swordThrowStart) / 0.55f);
                float ease = u * u;
                m_parrySword.localPosition = Vector3.Lerp(new Vector3(1.8f, 1.35f, 0f), new Vector3(-1.15f, 1.35f, 0f), ease);
                m_parrySword.localRotation = Quaternion.Euler(0f, 0f, u * 10f);
                if (m_parryAkadaruHammerPivot != null)
                {
                    float windU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((u - 0.15f) / 0.75f));
                    m_parryAkadaruHammerPivot.localRotation = m_parryAkadaruHammerBaseRot * Quaternion.Euler(-58f * windU, -28f * windU, 0f);
                }
            }

            // 3. パリィ打ち返し（あつだるのハンマー振り抜き） → 王座と盾・積み木が砕け散るアニメーション（流血・負傷描写なし）
            if (m_parryImpactStart >= 0f)
            {
                float t = m_time - m_parryImpactStart;
                // あつだるのハンマー豪快な振り抜き → 構え戻し
                if (m_parryAkadaruHammerPivot != null)
                {
                    if (t < 0.22f)
                    {
                        float sw = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(t / 0.14f));
                        Quaternion cocked = m_parryAkadaruHammerBaseRot * Quaternion.Euler(-58f, -28f, 0f);
                        Quaternion follow = m_parryAkadaruHammerBaseRot * Quaternion.Euler(42f, 52f, 0f);
                        m_parryAkadaruHammerPivot.localRotation = Quaternion.Slerp(cocked, follow, sw);
                    }
                    else
                    {
                        float rec = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.35f) / 0.65f));
                        Quaternion follow = m_parryAkadaruHammerBaseRot * Quaternion.Euler(42f, 52f, 0f);
                        m_parryAkadaruHammerPivot.localRotation = Quaternion.Slerp(follow, m_parryAkadaruHammerBaseRot, rec);
                    }
                }
                // 跳ね返った剣が王座と盾へ向かう（0〜0.26秒）
                if (m_parrySword != null)
                {
                    float su = Mathf.Clamp01(t / 0.26f);
                    m_parrySword.localPosition = Vector3.Lerp(new Vector3(-1.25f, 1.35f, 0f), new Vector3(2.8f, 1.45f, 0f), su);
                    m_parrySword.localRotation = Quaternion.Euler(0f, 180f, -su * 360f);
                    if (su >= 1f) m_parrySword.gameObject.SetActive(false);
                }
                // 衝突後（0.26秒〜）：王座・盾・積み木が砕け散り、王が衝撃で後ずさる（床めり込みゼロ）
                if (t >= 0.26f)
                {
                    if (!m_parryShatterPlayed)
                    {
                        m_parryShatterPlayed = true;
                        m_camShake = 0.52f;
                        PreludeSfx.Play(PreludeSfx.Shatter, this);
                        EnsureVfxPlayer().PlayAt("fx_throne_shatter", FinalEndingOrigin + new Vector3(2.85f, 1.25f, 0f), Quaternion.identity, null, 1.25f);
                    }
                    float du = Mathf.Clamp01((t - 0.26f) / 1.15f);
                    for (int i = 0; i < m_parryDebris.Count && i < m_parryDebrisBasePos.Count; i++)
                    {
                        var d = m_parryDebris[i];
                        if (d == null) continue;
                        var v = m_parryDebrisVel[i];
                        d.localPosition = m_parryDebrisBasePos[i] + new Vector3(v.x * du, v.y * du - 3.6f * du * du, v.z * du);
                        d.localRotation = Quaternion.Euler(du * 220f * (i % 2 == 0 ? 1 : -1), du * 160f, du * 190f);
                        if (du >= 1f) d.gameObject.SetActive(false);
                    }
                    if (m_kingExitStart < 0f && m_parryDaruking != null && m_parryDaruking.root != null)
                    {
                        float ku = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((t - 0.26f) / 0.55f));
                        Vector3 kPos = new Vector3(2.4f + ku * 0.55f, 0f, 0f);
                        Quaternion kRot = Quaternion.Euler(0f, -90f, -12f * ku);
                        m_parryDaruking.basePos = kPos;
                        m_parryDaruking.baseRot = kRot;
                        if (m_parryDaruking.lookAt != null) m_parryDaruking.lookAt.SetBasePose(kPos, kRot);
                        else
                        {
                            m_parryDaruking.root.localPosition = kPos;
                            m_parryDaruking.root.localRotation = kRot;
                        }
                    }
                }
            }

            // 4. 王の静かな退場（床へ沈まず、静かに背を向けて夕日の彼方へ歩み去る）
            if (m_kingExitStart >= 0f && m_parryDaruking != null && m_parryDaruking.root != null)
            {
                float tExit = m_time - m_kingExitStart;
                float turnU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(tExit / 0.55f));
                float walkU = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((tExit - 0.40f) / 1.45f));
                float yaw = Mathf.Lerp(-90f, 90f, turnU);
                float bob = walkU > 0.01f && walkU < 0.99f ? Mathf.Abs(Mathf.Sin(walkU * Mathf.PI * 5f)) * 0.06f : 0f;
                Vector3 exitPos = new Vector3(2.95f + walkU * 5.8f, bob, 0f);
                Quaternion exitRot = Quaternion.Euler(0f, yaw, Mathf.Lerp(-12f, 0f, turnU));
                m_parryDaruking.basePos = exitPos;
                m_parryDaruking.baseRot = exitRot;
                if (m_parryDaruking.lookAt != null) m_parryDaruking.lookAt.SetBasePose(exitPos, exitRot);
                else
                {
                    m_parryDaruking.root.localPosition = exitPos;
                    m_parryDaruking.root.localRotation = exitRot;
                }
                if (walkU >= 1f) m_parryDaruking.root.gameObject.SetActive(false);
            }

            // 5. バッドエンド：あかだるの赤い頭が黒ずみ、積み木の欠片がまとわりつく
            if (m_badCorruptStart >= 0f)
            {
                float t = m_time - m_badCorruptStart;
                float cu = Mathf.Clamp01(t / 2.2f);
                if (m_badHeadMat != null)
                {
                    m_badHeadMat.color = Color.Lerp(new Color(0.88f, 0.22f, 0.18f), new Color(0.08f, 0.08f, 0.10f), cu);
                }
                for (int i = 0; i < m_badSwirlShards.Count; i++)
                {
                    var s = m_badSwirlShards[i];
                    if (s == null) continue;
                    float angle = t * (1.8f + (i % 3) * 0.45f) + i * (Mathf.PI * 2f / m_badSwirlShards.Count);
                    float radius = Mathf.Lerp(2.2f, 0.62f + (i % 4) * 0.12f, cu);
                    float y = 0.25f + (i / (float)m_badSwirlShards.Count) * 1.65f + Mathf.Sin(t * 2.2f + i) * 0.10f;
                    s.localPosition = new Vector3(Mathf.Cos(angle) * radius, y, Mathf.Sin(angle) * radius);
                    s.localRotation = Quaternion.Euler(t * 90f + i * 35f, t * 70f, i * 20f);
                }
            }

            // 6. バッドエンド：闘技場の積み木が次々と崩れていく
            if (m_badCollapseStart >= 0f)
            {
                float t = m_time - m_badCollapseStart;
                for (int i = 0; i < m_badTowerBlocks.Count && i < m_badTowerBasePos.Count; i++)
                {
                    var blk = m_badTowerBlocks[i];
                    if (blk == null) continue;
                    float delay = (i / 5) * 0.28f + (i % 5) * 0.08f;
                    float u = Mathf.Clamp01((t - delay) / 0.85f);
                    if (u <= 0f) continue;
                    float dirX = (i % 2 == 0 ? 1f : -1f) * (0.9f + (i % 3) * 0.45f);
                    float dirZ = (i % 3 == 0 ? 1f : -1f) * 0.85f;
                    Vector3 basePos = m_badTowerBasePos[i];
                    float y = Mathf.Max(0.22f, basePos.y + u * 0.4f - u * u * (basePos.y + 0.6f));
                    blk.localPosition = new Vector3(basePos.x + dirX * u, y, basePos.z + dirZ * u);
                    blk.localRotation = Quaternion.Euler(u * 130f * (i % 2 == 0 ? 1 : -1), u * 60f, u * 110f);
                }
            }
        }
    }
}
