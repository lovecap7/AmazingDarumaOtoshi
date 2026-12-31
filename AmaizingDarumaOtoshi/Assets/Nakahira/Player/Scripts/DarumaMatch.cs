using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nakahira
{
    // 試合の管理。プレイヤーの登録、キャラクター/幽霊の生成、モードのルールでの勝ち負け、結果の表示を行う
    // 始め方は2通り。どちらも同じ試合の進め方(モード・得点・復活・終わり方)で、出る人の決め方だけが違う
    //  ・セレクトから: Fujihara のセレクト画面で決めた内容(MatchSetup)があるとき。決めた人数・キャラ・入力機器で全員を出し、
    //                  結果を見せてセレクトへ戻る(ボタンを押した人の途中参加はしない)
    //  ・直接再生    : ステージのシーンをそのまま再生したとき。同じGameObjectの PlayerInputManager で、ボタンを押した人が
    //                  途中から参加する(DarumaPlayer)。ルールはインスペクターの「直接再生」で決める(既定はゴースト)。
    //                  結果を見せたら、同じシーンをやり直す
    //
    // ■ モード
    //   ストック：やられるとストックが1つ減り、少ししてから首だけで復活。0 になったら脱落。最後の1人が勝ち
    //             時間制限ありなら、時間切れでストックが一番多い人の勝ち(同じストックなら積み木が多い人)
    //   タイム　：やられても少ししてから復活。崩す +1・崩される -1・顔を飛ばす +1・相手なしで落ちる -1(MatchSetup.Rules)。
    //             時間切れで点が一番多い人の勝ち
    //   ゴースト：やられると幽霊になり、生き残っている相手を叩くと復活(出現ポイントのどれかにランダムで)。生き残りが1人になったら終わり
    //             時間制限ありなら、時間切れで生き残っている中で積み木が一番多い人の勝ち
    //   同点(同じ数)のときは引き分け。
    //
    // ■ ゲーム画面の UI(HUD)を作るとき
    //   DarumaMatch.Current から読む。値を毎フレーム読んでも、イベントで受け取ってもよい。
    //     Players            ：出ている人(番号順)。1人分の中身は MatchPlayer を参照
    //     Rules / Mode       ：モードとルール
    //     HasTimeLimit / TimeLeft / Elapsed：時間
    //     IsFinished / Result：結果(勝者・理由・順位)
    //   イベント
    //     Started                  ：試合が始まった(全員が出たあと。直接再生では、最初からいる人(ダミー)が出たあと)
    //     CountdownFinished        ：開始のカウントダウンが終わって動けるようになった(カウントダウンが無ければ来ない)
    //                                カウントダウン中は IsCountingDown / CountdownLeft で読む。操作・時間・積み木の生成は止まる
    //     PlayerJoined(人)         ：途中から参加した(直接再生)
    //     PlayerKnocked(被害, 相手)：積み木を崩された(相手が分かったときだけ)
    //     PlayerKO(被害, 相手)     ：顔を飛ばされた / 落ちた(相手は分からなければ null)
    //     PlayerReviveTraveling(人, 幽霊の位置, 出現ポイント, 秒)：幽霊が復活して魂が飛び始めた(この秒数のあとに PlayerRespawnAppearing が来る)
    //     PlayerRespawnAppearing(人, 位置, 秒)：復活の出現演出が始まった(この秒数のあとに位置へ出て PlayerRespawned が来る)
    //     PlayerRespawned(人)      ：復活した(ストック・タイムの復活、幽霊からの復活)
    //     PlayerOut(人)            ：脱落した(ストックが無くなった)
    //     Scored(人, 点, 理由)      ：点が動いた(タイム)
    //     Finished(結果)            ：試合が終わった
    //     Paused(人) / Resumed     ：ポーズした / 解いた(Pause / Resume で切り替える。IsPaused / PausedBy で読む)
    //   1人分の積み木・ストック・点数の変化は MatchPlayer のイベント(StackChanged など)でも受け取れる。
    [DefaultExecutionOrder(-50)]   // HUD などより先にプレイヤーを出す
    public class DarumaMatch : MonoBehaviour
    {
        public enum ScoreReason { Knock, Knocked, KO, SelfOut }
        public enum FinishReason { LastOneStanding, TimeUp }

        // 直接再生で出す人の種類(人・CPU・操作なしのダミー)
        public enum DirectSlotKind { Player, Cpu, Dummy }

        // 直接再生で出す 1 人分(セレクト画面で決める内容の代わり)
        [Serializable]
        public class DirectSlot
        {
            public DirectSlotKind kind = DirectSlotKind.Cpu;
            [Tooltip("空なら、上の「直接再生:キャラクター」(それも空なら MatchSettings)のキャラ")]
            public CharacterData character;
            [Tooltip("CPU の強さ(1 よわい・2 ふつう・3 つよい)")]
            [Range(1, MatchSetup.MaxCpuLevel)] public int cpuLevel = MatchSetup.MaxCpuLevel;
            [Tooltip("チーム戦のチーム(0 赤・1 青・2 緑・3 黄)。ルールのチーム戦がオンのときだけ使う")]
            [Range(0, MatchSetup.TeamCount - 1)] public int team;
        }

        public class MatchResult
        {
            public FinishReason Reason;
            public MatchPlayer Winner;                  // null = 引き分け。チーム戦では、勝ったチームの代表(順位が一番上の人)
            public int WinnerTeam = -1;                 // 勝ったチーム(0 赤 / 1 青 / 2 緑 / 3 黄)。個人戦と引き分けは -1
            public bool IsTeamBattle;                   // チーム戦の結果か
            public List<MatchPlayer> Ranking = new List<MatchPlayer>();   // 1位から順(同じ順位の人もいる。Rank を見る)
            public bool IsDraw => Winner == null;
        }

        [Header("ステージ")]
        // 出現・復活ポイント。他のキャラクターすべてから最も遠い地点が選ばれる
        [SerializeField] Transform[] m_spawnPoints;
        [SerializeField] StageArea m_stageArea;

        [Header("直接再生:キャラクター(未設定なら MatchSettings のもの)")]
        [SerializeField] DarumaCharacter m_characterPrefab;
        [SerializeField] DarumaGhost m_ghostPrefab;
        // 復活したあとの無敵時間
        [SerializeField] float m_reviveInvincibleTime = 1.5f;

        [Header("直接再生:ルール")]
        [SerializeField] MatchSetup.MatchMode m_directMode = MatchSetup.MatchMode.Ghost;
        // ストックのストック数
        [SerializeField, Min(1)] int m_directStocks = 3;
        // 時間制限(秒)。0 = なし(タイムでは 0 のとき 120 秒)
        [SerializeField, Min(0.0f)] float m_directTimeLimit = 0.0f;
        [SerializeField] int m_maxPlayers = 4;
        // チーム戦(チームは下の「出る人」の team。出る人を使わないときは、みんな個人)
        [SerializeField] bool m_directTeams = false;
        [Tooltip("タイムの点数:相手の積み木を崩した")]
        [SerializeField] int m_directKnockPoints = 1;
        [Tooltip("タイムの点数:自分の積み木を崩された")]
        [SerializeField] int m_directKnockedPoints = -1;
        [Tooltip("タイムの点数:相手の顔を飛ばした")]
        [SerializeField] int m_directHeadPoints = 1;
        [Tooltip("タイムの点数:相手なしでやられた(自分から場外に落ちた など)")]
        [SerializeField] int m_directSelfOutPoints = -1;

        [Header("直接再生:出る人(セレクトの代わり)")]
        [Tooltip("オンにすると、下の並びのとおり最初から全員を出す(下の「デバッグ」のダミー・CPU の数と、ボタンを押した人の途中参加は使わない)")]
        [SerializeField] bool m_useDirectSlots = false;
        // 上から 1 人目・2 人目…(m_maxPlayers 人まで)。人は、つながっているコントローラーを上から順に割り当てる(足りなければキーボード、それもなければ操作なし)
        [SerializeField] List<DirectSlot> m_directSlots = new List<DirectSlot>();

        [Header("直接再生:デバッグ")]
        // 開始時に置く操作なしのダミープレイヤーの数
        [SerializeField] int m_dummyCount = 1;
        // ダミーに最初から積んでおく積み木
        [SerializeField] TumikiBlock m_tumikiPrefab;
        [SerializeField] int m_dummyStartBlocks = 5;
        // 開始時に置く CPU(DarumaCpu)の数と、その考え方・腕前
        [SerializeField] int m_cpuCount = 0;
        [SerializeField] CpuParams m_cpuParams;

        [Header("表示")]
        // 試合の仮の表示(名札・残り時間・結果)を付ける
        [SerializeField] bool m_addDebugView = true;
        // 復活するとき、出る位置で光る演出(PlayerRespawnAppearing)を見せてからキャラクターを出すまでの時間(0 ならすぐ出す)
        [SerializeField, Min(0.0f)] float m_respawnAppearTime = 0.8f;
        // 幽霊が復活するとき、幽霊の位置から出現ポイントまで魂が飛ぶ時間(GhostReviveSoulEffect)。そのあと上の出現演出が始まる(0 なら飛ばない)
        [SerializeField, Min(0.0f)] float m_reviveTravelTime = 0.7f;
        // 復活したとき(ストック・タイムの復活、幽霊からの復活)に、最初から積んでおくランダムな色の積み木の数(0 なら頭だけ)(suehara)
        [SerializeField, Min(0)] int m_respawnStartBlocks = 3;

        [Header("開始のカウントダウン")]
        // カウントダウンの秒数(3 なら 3, 2, 1。0 ならすぐ始める)。シーンのフェードが明けてから数え始める
        [SerializeField, Min(0.0f)] float m_startCountdown = 3.0f;
        // 直接再生でもカウントダウンする(オフならセレクトから始めた試合だけ)
        [SerializeField] bool m_countdownInDirectPlay = false;

        public static DarumaMatch Current { get; private set; }

        // false にすると、試合が終わってもセレクトへ戻らない(自動テスト用)
        public static bool AutoReturnToSelect = true;
        // 試合中の速さ(自動テスト用。ふだんは 1)
        public static float PlaySpeed = 1f;

        const string SelectSceneName = "SelectScene";
        static readonly Color[] PlayerColors =
        {
            new Color(0.93f, 0.27f, 0.25f), new Color(0.22f, 0.55f, 0.95f), new Color(0.98f, 0.76f, 0.12f), new Color(0.30f, 0.74f, 0.35f),
            new Color(0.96f, 0.55f, 0.15f), new Color(0.40f, 0.85f, 0.85f), new Color(0.85f, 0.45f, 0.80f), new Color(0.55f, 0.45f, 0.35f),
        };
        static readonly Color CpuColor = new Color(0.55f, 0.55f, 0.58f);

        public static Color ColorFor(MatchSetup.Entry e)
        {
            // チーム戦では、チームの色(CPUもチームの色にする)
            if (MatchSetup.Rules.teams && e.team >= 0) return MatchSetup.TeamColors[e.team % MatchSetup.TeamCount];
            // CPU も入っている枠(2P・3P・4P)の色にする。灰色に戻すなら GameModelSettings の cpuUsesWhite をオン (Fujihara)
            if (e.isCpu && GameModelSettings.Current != null && GameModelSettings.Current.cpuUsesWhite) return CpuColor;
            return PlayerColors[e.playerIndex % PlayerColors.Length];
        }

        // ストック数。Entry に個別の指定があればそれを優先する（ストーリーのチュートリアル用）
        int StocksFor(MatchSetup.Entry entry) =>
            Mode != MatchSetup.MatchMode.Stock ? -1
            : Mathf.Max(1, entry != null && entry.stocks > 0 ? entry.stocks : Rules.stocks);

        // 直接再生の試合をやり直す直前(ステージをまとめたシーンで、今のステージを覚えておく等)
        public static event Action BeforeRestart;

        // ---- 読むもの ----
        // セレクト画面で決めた内容で始めた試合か(false なら直接再生)
        public bool IsConfigured { get; private set; }
        public bool IsFinished => Result != null;
        public StageArea StageArea => m_stageArea;
        // 出現・復活ポイント(デバッグ表示などで読む)
        public IReadOnlyList<Transform> SpawnPoints => m_spawnPoints ?? Array.Empty<Transform>();
        public MatchSetup.MatchRules Rules => m_rules ?? MatchSetup.Rules;
        public MatchSetup.MatchMode Mode => Rules.mode;
        public IReadOnlyList<MatchPlayer> Players => m_players;
        public bool HasTimeLimit => m_timeLimit > 0f;
        public float TimeLimit => m_timeLimit;
        public float TimeLeft => HasTimeLimit ? Mathf.Max(0f, m_timeLimit - Elapsed) : -1f;
        public float Elapsed { get; private set; }
        public MatchResult Result { get; private set; }
        // 復活の出現演出の時間
        public float RespawnAppearTime => m_respawnAppearTime;
        // 幽霊の復活で魂が出現ポイントへ飛ぶ時間(このあと復活の出現演出が始まる)
        public float ReviveTravelTime => m_reviveTravelTime;
        // 開始のカウントダウン中か(フェードが明けるのを待っている間も含む)。この間は操作・時間・積み木の生成が止まる
        public bool IsCountingDown => m_countdownLeft > 0f;
        // カウントダウンの残り(秒)と、全体の秒数
        public float CountdownLeft => Mathf.Max(0f, m_countdownLeft);
        public float CountdownLength => m_countdownLength;
        // ネット対戦用(suehara): ネット対戦の試合か(同じ GameObject に INetMatchDriver がある)
        public bool IsNetworked => m_net != null;
        // ネット対戦のクライアントか(試合を進めず、ホストから届いた内容を見せるだけ)
        public bool IsNetClient => m_net != null && !m_net.IsServer;
        // ネット対戦で、ホストが試合を始める前か。この間は時間が進まず、やられても少ししてから復活し、試合は終わらない
        public bool IsNetWaiting => m_net != null && !m_netStarted;
        // ポーズ中か(Pause / Resume で切り替える。ポーズ中は時間・操作・試合の進行が止まる)
        public bool IsPaused { get; private set; }
        // ポーズした人(分からなければ null)
        public MatchPlayer PausedBy { get; private set; }
        // いまポーズできるか(試合中で、シーンの切り替え中でない。ネット対戦では全員の時間が止まるのでポーズしない)
        public bool CanPause => !IsPaused && !IsFinished && !m_leaving && !Fader.IsBusy && m_net == null;

        // ---- お知らせ ----
        public event Action Started;
        public event Action CountdownFinished;
        public event Action<MatchPlayer> PlayerJoined;
        public event Action<MatchPlayer, MatchPlayer> PlayerKnocked;
        public event Action<MatchPlayer, MatchPlayer> PlayerKO;
        public event Action<MatchPlayer, Vector3, float> PlayerRespawnAppearing;
        // (人, 幽霊の位置, 出現ポイント, 秒): 幽霊が復活して、魂が出現ポイントへ飛び始めた(この秒数のあとに PlayerRespawnAppearing が来る)
        public event Action<MatchPlayer, Vector3, Vector3, float> PlayerReviveTraveling;
        public event Action<MatchPlayer> PlayerRespawned;
        public event Action<MatchPlayer> PlayerOut;
        public event Action<MatchPlayer, int, ScoreReason> Scored;
        public event Action<MatchResult> Finished;
        public event Action<MatchPlayer> Paused;    // ポーズした(ポーズした人。分からなければ null)
        public event Action Resumed;                // ポーズを解いた

        // 崩した / 顔を飛ばした、の記録(同じフレームの「やられた」と「当てた」を組にする)
        class Hit
        {
            public MatchPlayer victim, attacker;
            public bool head;
        }

        // 復活の出現演出中(時間が来たら pos に出す)
        class Appearing
        {
            public MatchPlayer player;
            public Vector3 pos;
            public float timeLeft;
            // 魂が出現ポイントへ飛んでいる残り(幽霊の復活。0 になったら出現演出を始める)
            public float travelLeft;
        }

        MatchSettings m_settings;
        MatchSetup.MatchRules m_rules;
        PlayerInputManager m_inputManager;
        float m_timeLimit;
        readonly List<MatchPlayer> m_players = new List<MatchPlayer>();
        readonly Dictionary<DarumaCharacter, MatchPlayer> m_owners = new Dictionary<DarumaCharacter, MatchPlayer>();
        readonly List<Hit> m_hits = new List<Hit>();
        readonly List<Appearing> m_appearing = new List<Appearing>();
        int m_outCount, m_lastOutFrame = -1;
        bool m_lastOnePending, m_timeUpFinish;
        float m_finishTime = -1f;
        bool m_leaving;
        float m_countdownLeft, m_countdownLength;
        // ネット対戦用(suehara)
        INetMatchDriver m_net;
        bool m_netStarted;

        // 味方に当てないか。オフにすると、味方にも当たる(スマブラの「チームアタック」)
        public bool m_friendlyFire = false;

        // 試合に出た体(キャラクター・幽霊)が誰のものか。体が消えたあとも、飛んでいる積み木の持ち主から調べられるよう残す
        readonly Dictionary<EntityId, MatchPlayer> m_bodyOwners = new Dictionary<EntityId, MatchPlayer>();

        private void Awake()
        {
            Current = this;
            // 定員オーバーで参加したプレイヤーは Register で弾かれて破棄される
            m_inputManager = GetComponent<PlayerInputManager>();

            // 部品・時間の設定(直接再生で MatchSettings が無くても、シーンに設定した部品で遊べるようにする)
            m_settings = MatchSettings.Instance;
            if (m_settings == null) m_settings = ScriptableObject.CreateInstance<MatchSettings>();

            // ネット対戦用(suehara): 接続した人が出るので、セレクトの内容もボタンを押した人の途中参加も使わない
            m_net = GetComponent<INetMatchDriver>();

            // セレクト画面で決めた内容があれば、その内容で試合をする(ボタンを押した人の途中参加は止める)
            IsConfigured = m_net == null && MatchSetup.Players.Count > 0;
            m_rules = IsConfigured ? MatchSetup.Rules : DirectRules();
            m_timeLimit = Rules.TimeLimit;
            // 直接再生で「出る人」を決めてあるときも、ボタンを押した人の途中参加は止める
            if ((IsConfigured || m_net != null || UsesDirectSlots) && m_inputManager != null)
            {
                m_inputManager.DisableJoining();
                m_inputManager.enabled = false;
            }
            if (m_addDebugView && GetComponent<MatchDebugView>() == null) gameObject.AddComponent<MatchDebugView>();
        }

        // 直接再生のルール(インスペクターの設定から作る)
        MatchSetup.MatchRules DirectRules()
        {
            var rules = new MatchSetup.MatchRules
            {
                mode = m_directMode,
                stocks = m_directStocks,
                stockTimeLimit = m_directTimeLimit,
                ghostTimeLimit = m_directTimeLimit,
                timeLength = m_directTimeLimit > 0.0f ? m_directTimeLimit : 120.0f,
                knockPoints = m_directKnockPoints,
                knockedPoints = m_directKnockedPoints,
                headPoints = m_directHeadPoints,
                selfOutPoints = m_directSelfOutPoints,
                teams = m_directTeams && UsesDirectSlots,
            };
            return rules;
        }

        // 直接再生で、インスペクターの「出る人」の並びで始めるか
        bool UsesDirectSlots => !IsConfigured && m_net == null && m_useDirectSlots && m_directSlots != null && m_directSlots.Count > 0;

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            // 試合の速さ・終わったときの停止を元に戻す
            if (IsConfigured || Result != null || IsPaused) Time.timeScale = 1f;
            if (IsPaused) AudioListener.pause = false;
        }

        private void Start()
        {
            // ネット対戦用(suehara): 出る人は接続してから AddNetPlayer で足す
            if (m_net != null) return;
            if (IsConfigured) StartConfigured();
            else StartDirect();
        }

        private void Update()
        {
            // ネット対戦用(suehara): クライアントは試合を進めない(時間・結果はホストから届く)
            if (IsNetClient) return;
            UpdateMatch();
        }

        private void LateUpdate()
        {
            if (IsNetClient) return;
            LateUpdateMatch();
        }

        //========================================
        // 共通(カメラ・ステージ切り替えなどから使う)
        //========================================

        // 参加している全員の、いま動かしている体(生存キャラクター・幽霊)
        public void GetBodies(List<Transform> results)
        {
            results.Clear();
            foreach (var p in m_players)
            {
                if (p != null && p.Body != null) results.Add(p.Body);
            }
        }

        // 全員の体(キャラクター・幽霊)を消す。消えるのはフレームの終わりなので、次のフレームで SpawnAllAtStart を呼ぶ
        // (ステージの切り替えなどで、全員を出し直すときに使う)
        public void ClearBodies()
        {
            foreach (var p in m_players)
            {
                if (p.Character != null)
                {
                    m_owners.Remove(p.Character);
                    Destroy(p.Character.gameObject);
                }
                if (p.Ghost != null) Destroy(p.Ghost.gameObject);
            }
            m_hits.Clear();
            // 出現演出中の人も SpawnAllAtStart で出し直す
            m_appearing.Clear();
        }

        // 全員(脱落した人を除く)を出現ポイントに出し直す
        public void SpawnAllAtStart()
        {
            for (int i = 0; i < m_players.Count; i++)
            {
                var p = m_players[i];
                if (p.State == MatchPlayer.PlayerState.Out) continue;
                SpawnMatchCharacter(p, InitialSpawnPoint(i), false);
            }
        }

        //========================================
        // 直接再生:参加
        //========================================

        // 最初からいるダミー(操作なし)を出して、試合を始める。人はボタンを押して途中から参加する(Register)
        private void StartDirect()
        {
            if (UsesDirectSlots)
            {
                StartDirectSlots();
                return;
            }
            for (int i = 0; i < m_dummyCount && m_players.Count < m_maxPlayers; i++)
            {
                var entry = new MatchSetup.Entry
                {
                    playerIndex = m_players.Count,
                    isCpu = true,
                    deviceName = "Dummy",
                    cpuNumber = m_dummyCount > 1 ? i + 1 : 0,
                };
                var p = new GameObject().AddComponent<MatchPlayer>();
                p.Setup(entry, ColorFor(entry), null, StocksFor(entry));
                p.name += "_Dummy";
                m_players.Add(p);
                SpawnMatchCharacter(p, InitialSpawnPoint(m_players.Count - 1), false);
                StackDebugBlocks(p.Character);
            }
            for (int i = 0; i < m_cpuCount && m_players.Count < m_maxPlayers; i++)
            {
                var entry = new MatchSetup.Entry
                {
                    playerIndex = m_players.Count,
                    isCpu = true,
                    deviceName = "CPU",
                    cpuNumber = m_dummyCount + m_cpuCount > 1 ? m_dummyCount + i + 1 : 0,
                };
                var go = new GameObject();
                var cpu = go.AddComponent<DarumaCpu>();
                cpu.Params = m_cpuParams;
                var p = go.AddComponent<MatchPlayer>();
                p.Setup(entry, ColorFor(entry), cpu, StocksFor(entry));
                m_players.Add(p);
                SpawnMatchCharacter(p, InitialSpawnPoint(m_players.Count - 1), false);
            }
            Time.timeScale = PlaySpeed;
            if (m_countdownInDirectPlay) BeginCountdown();
            m_specialGaugeCarry.Clear();
            Started?.Invoke();
        }

        // インスペクターの「出る人」の並びのとおり、最初から全員を出して始める(セレクトから始めた試合と同じ出し方。終わったら同じシーンをやり直す)
        //  ・人:つながっているゲームパッドを上から順に割り当てる。足りなければキーボード(1 人だけ)、それもなければ操作なし
        //  ・CPU:強さに合う CpuParams(MatchSettings)。ダミー:操作なし(最初から積み木を積んでおく)
        private void StartDirectSlots()
        {
            int cpuTotal = 0;
            foreach (var s in m_directSlots) if (s != null && s.kind != DirectSlotKind.Player) cpuTotal++;
            // 番号(playerIndex)はセレクトと同じく並びの何番目か(人も CPU も通し番号。名札は 1P・3P のようになる)
            int cpus = 0, pad = 0;
            bool keyboardUsed = false;
            var sb = new System.Text.StringBuilder("[DarumaMatch] 直接再生(出る人):");
            foreach (var s in m_directSlots)
            {
                if (s == null || m_players.Count >= m_maxPlayers) continue;
                var entry = new MatchSetup.Entry
                {
                    playerIndex = m_players.Count,
                    isCpu = s.kind != DirectSlotKind.Player,
                    cpuLevel = s.cpuLevel,
                    character = s.character,
                    team = Rules.teams ? s.team : -1,
                };
                if (s.kind == DirectSlotKind.Player)
                {
                    InputDevice device = null;
                    if (pad < Gamepad.all.Count) device = Gamepad.all[pad++];
                    else if (!keyboardUsed && Keyboard.current != null) { device = Keyboard.current; keyboardUsed = true; }
                    entry.deviceId = device != null ? device.deviceId : -1;
                    entry.deviceName = device != null ? device.displayName : "";
                }
                else
                {
                    cpus++;
                    entry.cpuNumber = cpuTotal > 1 ? cpus : 0;
                    entry.deviceName = s.kind == DirectSlotKind.Dummy ? "Dummy" : "CPU";
                }

                MatchPlayer p;
                if (s.kind == DirectSlotKind.Dummy)
                {
                    p = new GameObject().AddComponent<MatchPlayer>();
                    p.Setup(entry, ColorFor(entry), null, StocksFor(entry));
                    p.name += "_Dummy";
                }
                else p = CreatePlayer(entry);
                m_players.Add(p);
                SpawnMatchCharacter(p, InitialSpawnPoint(m_players.Count - 1), false);
                if (s.kind == DirectSlotKind.Dummy) StackDebugBlocks(p.Character);

                sb.Append("  ").Append(p.Label).Append(' ').Append(entry.character != null ? entry.character.displayName : "-")
                  .Append(" (").Append(s.kind == DirectSlotKind.Player ? (entry.deviceName != "" ? entry.deviceName : "操作なし")
                                     : s.kind == DirectSlotKind.Dummy ? "ダミー" : "CPU Lv" + entry.cpuLevel)
                  .Append(entry.team >= 0 ? " " + MatchSetup.TeamNames[entry.team % MatchSetup.TeamCount] + "チーム" : "").Append(')');
            }
            sb.Append("  ").Append(Rules.teams ? "チーム戦" : "個人戦").Append("  モード：").Append(Rules.ModeName);
            Debug.Log(sb.ToString());

            Time.timeScale = PlaySpeed;
            if (m_countdownInDirectPlay) BeginCountdown();
            m_specialGaugeCarry.Clear();
            Started?.Invoke();
        }

        // ボタンを押した人(PlayerInputManager が出した DarumaPlayer)を試合に参加させ、キャラクターを出す。参加できなければfalse
        // 参加した人も、セレクトから出た人と同じ MatchPlayer として扱う(同じ GameObject に付ける)
        public bool Register(DarumaPlayer player)
        {
            if (IsConfigured || IsFinished || m_players.Count >= m_maxPlayers) return false;

            var input = player.GetComponent<PlayerInput>();
            InputDevice device = input != null && input.devices.Count > 0 ? input.devices[0] : null;
            int humans = 0;
            foreach (var other in m_players) if (!other.IsCpu) humans++;
            var entry = new MatchSetup.Entry
            {
                playerIndex = humans,
                isCpu = false,
                deviceId = device != null ? device.deviceId : -1,
                deviceName = device != null ? device.displayName : "",
            };

            var p = player.gameObject.AddComponent<MatchPlayer>();
            p.Setup(entry, ColorFor(entry), player.GetComponent<IDarumaCommandSource>(), StocksFor(entry));
            player.OnRegistered(this, p);
            m_players.Add(p);
            SpawnMatchCharacter(p, FarthestSpawnPoint(p), false);
            Debug.Log($"[DarumaMatch] {p.Label} が参加 ({m_players.Count}/{m_maxPlayers})");
            PlayerJoined?.Invoke(p);
            return true;
        }

        private void StackDebugBlocks(DarumaCharacter character)
        {
            if (m_tumikiPrefab == null || character == null) return;
            for (int i = 0; i < m_dummyStartBlocks; i++)
            {
                TumikiBlock block = Instantiate(m_tumikiPrefab, character.transform.position, character.transform.rotation);
                block.SetColor((TumikiColor)(i % 4));
                character.Stack.AddBottom(block);
            }
        }

        // ステージの中心を向く向き
        private Quaternion FacingCenter(Vector3 pos)
        {
            Vector3 toCenter = (m_stageArea != null ? m_stageArea.transform.position : Vector3.zero) - pos;
            toCenter.y = 0.0f;
            return toCenter.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(toCenter) : Quaternion.identity;
        }

        //========================================
        // セレクトから:始める
        //========================================

        private void StartConfigured()
        {
            if (m_settings == null || m_settings.characterPrefab == null)
            {
                Debug.LogError("[DarumaMatch] Resources/MatchSettings が無いか、characterPrefab が未設定です");
                enabled = false;
                return;
            }

            // プレイヤー番号の小さい順に出す
            foreach (var e in MatchSetup.Players)
            {
                var p = CreatePlayer(e);
                m_players.Add(p);
                SpawnMatchCharacter(p, InitialSpawnPoint(m_players.Count - 1), false);
                Debug.Log($"[DarumaMatch] {p.Label} {(e.character != null ? e.character.displayName : "-")} ({(e.isCpu ? "CPU Lv" + e.cpuLevel : e.deviceName + " #" + e.deviceId)})");
            }
            Debug.Log("[DarumaMatch] " + MatchSetup.Describe());
            Time.timeScale = PlaySpeed;
            BeginCountdown();
            m_specialGaugeCarry.Clear();
            Started?.Invoke();
        }

        //========================================
        // 開始のカウントダウン(共通)
        //========================================

        // カウントダウンを始める(出ている全員の操作を止める。あとから出たキャラクターも SpawnMatchCharacter で止める)
        void BeginCountdown()
        {
            if (m_startCountdown <= 0f) return;
            m_countdownLength = m_startCountdown;
            m_countdownLeft = m_startCountdown;
            foreach (var p in m_players) if (p.Character != null) p.Character.SetCommandSource(null);
        }

        // フェードが明けてから数える。終わったら全員を動けるようにする。カウントダウン中なら true
        bool UpdateCountdown()
        {
            if (m_countdownLeft <= 0f) return false;
            if (Fader.IsBusy) return true;
            m_countdownLeft -= Time.deltaTime;
            if (m_countdownLeft > 0f) return true;

            m_countdownLeft = 0f;
            foreach (var p in m_players) if (p.Character != null) p.Character.SetCommandSource(p.CommandSource);
            CountdownFinished?.Invoke();
            return false;
        }

        MatchPlayer CreatePlayer(MatchSetup.Entry e)
        {
            GameObject go;
            IDarumaCommandSource source = null;
            var device = e.Device;
            if (e.isCpu)
            {
                go = new GameObject();
                // 強さに合う CpuParams が MatchSettings にあれば DarumaCpu、無ければ仮の CPU
                CpuParams cpuParams = m_settings.CpuParamsFor(e.cpuLevel);
                if (cpuParams != null)
                {
                    var cpu = go.AddComponent<DarumaCpu>();
                    cpu.Params = cpuParams;
                    source = cpu;
                }
                else
                {
                    var cpu = go.AddComponent<CpuDarumaInput>();
                    cpu.level = e.cpuLevel;
                    source = cpu;
                }
            }
            else if (device is Gamepad && m_settings.gamepadInputPrefab != null)
            {
                // そのコントローラーと組にして、本編と同じ操作設定(DarumaInputHandler)で動かす
                var input = PlayerInput.Instantiate(m_settings.gamepadInputPrefab, playerIndex: e.playerIndex, controlScheme: "Gamepad", pairWithDevice: device);
                go = input.gameObject;
                source = go.GetComponent<IDarumaCommandSource>();
            }
            else if (device is Keyboard)
            {
                go = new GameObject();
                source = go.AddComponent<KeyboardDarumaInput>();
            }
            else
            {
                // コントローラーが抜けているなど:操作なしで出す(人数と番号はセレクトのまま)
                Debug.LogWarning($"[DarumaMatch] {e.DisplayLabel} の入力機器({e.deviceName} #{e.deviceId})が見つからないので、操作なしで出します");
                go = new GameObject();
            }

            var p = go.AddComponent<MatchPlayer>();
            p.Setup(e, ColorFor(e), source, StocksFor(e));
            return p;
        }

        void SpawnMatchCharacter(MatchPlayer p, Vector3 pos, bool invincible)
        {
            var c = Instantiate(CharacterPrefab(p), pos, FacingCenter(pos));
            // ネット対戦用(suehara): 全員に配る
            m_net?.OnBodySpawned(c.gameObject);
            // ネット対戦用(suehara): ネット対戦(IsConfigured は false)でも、セレクトから始めた試合と同じ長さにする
            if (invincible) c.SetInvincible(IsConfigured || IsNetworked ? m_settings.respawnInvincibleTime : m_reviveInvincibleTime);

            m_owners[c] = p;
            m_bodyOwners[c.GetEntityId()] = p;
            c.Eliminated += OnMatchCharacterEliminated;
            c.DealtDamage += OnDealtDamage;
            int last = 0;
            c.Stack.Changed += () =>
            {
                // 積み木が減った:崩された(だれに崩されたかは、このあと同じフレームの DealtDamage で分かる)
                int n = c.Stack.Count;
                if (n < last) m_hits.Add(new Hit { victim = p });
                last = n;
            };
            p.SetCharacter(c);
            // カウントダウン中に出し直した(ステージの切り替えなど)キャラクターも、終わるまで動かさない
            if (IsCountingDown) c.SetCommandSource(null);
        }

        DarumaCharacter CharacterPrefab(MatchPlayer p)
        {
            var data = p.CharacterData;
            if (data != null && data.prefab != null)
            {
                var custom = data.prefab.GetComponent<DarumaCharacter>();
                if (custom != null) return custom;
            }
            // 直接再生ではシーンに設定したキャラクターを優先する
            if (!IsConfigured && m_characterPrefab != null) return m_characterPrefab;
            return m_settings.characterPrefab;
        }

        DarumaGhost GhostPrefab => !IsConfigured && m_ghostPrefab != null ? m_ghostPrefab : m_settings.ghostPrefab;

        //========================================
        // 毎フレーム(共通)
        //========================================

        void UpdateMatch()
        {
            if (IsPaused) return;
            if (Result != null) { UpdateResult(); return; }
            // カウントダウン中は時間を進めない
            if (UpdateCountdown()) return;

            // ネット対戦用(suehara): 開始待ちの間は時間を進めない
            if (!IsNetWaiting) Elapsed += Time.deltaTime;

            // 復活待ち
            foreach (var p in m_players)
            {
                if (p.State != MatchPlayer.PlayerState.Respawning || IsAppearing(p)) continue;
                p.RespawnTimeLeft -= Time.deltaTime;
                if (p.RespawnTimeLeft > 0f) continue;
                Respawn(p, FarthestSpawnPoint(p));
            }
            UpdateAppearing();

            if (HasTimeLimit && Elapsed >= m_timeLimit) Finish(FinishReason.TimeUp);
            else if (IsConfigured && AutoReturnToSelect && PressedBack()) BackToSelect();   // テスト用:途中でもセレクトへ戻れる
        }

        // 復活させる。出現演出の時間があれば、その間は出る位置で光る演出を見せてから出す
        void Respawn(MatchPlayer p, Vector3 pos)
        {
            if (m_respawnAppearTime <= 0f)
            {
                RespawnNow(p, pos);
                return;
            }
            m_appearing.Add(new Appearing { player = p, pos = pos, timeLeft = m_respawnAppearTime });
            PlayerRespawnAppearing?.Invoke(p, pos, m_respawnAppearTime);
        }

        // 幽霊の復活: 幽霊の位置(from)から魂が出現ポイント(pos)へ飛んでから、いつもの復活(出現演出)をする
        // soul: 魂の見た目(幽霊のプレハブの GhostAppearParams。null なら魂は見えないが、時間は同じだけ待つ)
        void ReviveFromGhost(MatchPlayer p, Vector3 from, Vector3 pos, GhostAppearParams soul)
        {
            if (m_reviveTravelTime <= 0f)
            {
                Respawn(p, pos);
                return;
            }
            m_appearing.Add(new Appearing { player = p, pos = pos, timeLeft = m_respawnAppearTime, travelLeft = m_reviveTravelTime });
            GhostReviveSoulEffect.Play(soul, from, pos, m_reviveTravelTime);
            PlayerReviveTraveling?.Invoke(p, from, pos, m_reviveTravelTime);
        }

        void RespawnNow(MatchPlayer p, Vector3 pos)
        {
            SpawnMatchCharacter(p, pos, true);
            StackRespawnBlocks(p.Character);
            PlayerRespawned?.Invoke(p);
        }

        // 復活したキャラクターに、ランダムな色の積み木を積んでおく(suehara)
        // ネット対戦のホストでは、ネット用の積み木を作ってすぐ配ってから積む(Yurube.SpecialNet.InstantiateBlock。2026-12-12)
        // ネット対戦のクライアントは試合を進めないので、ここには来ない(積み木はホストから届く)
        private void StackRespawnBlocks(DarumaCharacter character)
        {
            if (character == null || m_respawnStartBlocks <= 0 || IsNetClient) return;
            TumikiBlock prefab = m_tumikiPrefab;
            if (prefab == null)
            {
                var spawner = FindAnyObjectByType<Nakagawa.TumikiSpawner>();
                if (spawner != null) prefab = spawner.Prefab;
            }
            if (prefab == null) return;

            // きだるのパッシブ(黄色を積むと1個増える)は拾ったときだけ働くよう、積む間は止めておく
            var kidaru = character.GetComponent<Yurube.KidaruPassive>();
            bool kidaruWasEnabled = kidaru != null && kidaru.enabled;
            if (kidaruWasEnabled) kidaru.enabled = false;

            // だるきんぐなど、上限が少ないキャラクターは上限まで
            int count = Mathf.Min(m_respawnStartBlocks, character.Stack.MaxCount);
            for (int i = 0; i < count; i++)
            {
                TumikiBlock block;
                if (IsNetworked)
                {
                    // ネット対戦用(suehara): ネット用の積み木(Tumiki_Net)をネットワークに乗せてから積む(積んでから配ると落ちてしまう)
                    var go = Yurube.SpecialNet.InstantiateBlock(prefab.gameObject, character.transform.position, character.transform.rotation);
                    block = go != null ? go.GetComponent<TumikiBlock>() : null;
                    if (block == null) continue;
                }
                else
                {
                    block = Instantiate(prefab, character.transform.position, character.transform.rotation);
                }
                block.SetColor((TumikiColor)UnityEngine.Random.Range(0, 4));
                character.Stack.AddBottom(block);
            }

            if (kidaruWasEnabled) kidaru.enabled = true;
        }

        // 出現演出が終わった人を出す
        void UpdateAppearing()
        {
            for (int i = 0; i < m_appearing.Count;)
            {
                var a = m_appearing[i];
                if (a.travelLeft > 0f)
                {
                    // 魂が飛んでいる。着いたら出現演出を始める
                    a.travelLeft -= Time.deltaTime;
                    if (a.travelLeft > 0f) { i++; continue; }
                    a.travelLeft = 0f;
                    if (a.timeLeft > 0f)
                    {
                        PlayerRespawnAppearing?.Invoke(a.player, a.pos, a.timeLeft);
                        i++;
                        continue;
                    }
                }
                a.timeLeft -= Time.deltaTime;
                if (a.timeLeft > 0f) { i++; continue; }
                m_appearing.RemoveAt(i);
                if (a.player != null && a.player.State != MatchPlayer.PlayerState.Out) RespawnNow(a.player, a.pos);
            }
        }

        // 復活の出現演出中か(まだキャラクターは出ていない)
        public bool IsAppearing(MatchPlayer p)
        {
            foreach (var a in m_appearing) if (a.player == p) return true;
            return false;
        }

        void LateUpdateMatch()
        {
            ProcessHits();
            // 生き残りが1人になったあと、同じフレームで幽霊が復活していることがある(幽霊が生存者を倒した → 復活)。
            // 復活を優先し、フレームの最後にもう一度数えてから終わる
            if (m_lastOnePending && Result == null)
            {
                m_lastOnePending = false;
                if (CountLeft() <= 1) Finish(FinishReason.LastOneStanding);
            }
        }

        // 同じフレームの「やられた」と「当てた」を組にしてから、点数とお知らせを出す
        // (当てた側の DealtDamage は、やられた側の処理が終わってから届くので、フレームの最後にまとめて行う)
        void ProcessHits()
        {
            if (m_hits.Count == 0) return;
            var hits = m_hits.ToArray();
            m_hits.Clear();
            foreach (var h in hits)
            {
                if (h.head)
                {
                    if (h.attacker != null)
                    {
                        h.attacker.CountKO();
                        AddScore(h.attacker, Rules.headPoints, ScoreReason.KO);
                    }
                    else
                    {
                        // 相手なしでやられた(自分から場外に落ちた など)
                        h.victim.CountSelfOut();
                        AddScore(h.victim, Rules.selfOutPoints, ScoreReason.SelfOut);
                    }
                    PlayerKO?.Invoke(h.victim, h.attacker);
                }
                else if (h.attacker != null)
                {
                    // 相手が分からない減り方(自分で撃った・こぼれた等)は数えない
                    h.attacker.CountKnock();
                    h.victim.CountKnocked();
                    AddScore(h.attacker, Rules.knockPoints, ScoreReason.Knock);
                    AddScore(h.victim, Rules.knockedPoints, ScoreReason.Knocked);
                    PlayerKnocked?.Invoke(h.victim, h.attacker);
                }
            }
        }

        void AddScore(MatchPlayer p, int points, ScoreReason reason)
        {
            if (Mode != MatchSetup.MatchMode.Time || Result != null || points == 0) return;
            p.AddScore(points);
            Scored?.Invoke(p, points, reason);
        }

        //========================================
        // 当てた・やられた(共通)
        //========================================

        // ハンマー・弾・連鎖で生存者にダメージを与えた(このすぐ前に、やられた側の記録が入っている)
        void OnDealtDamage(DarumaCharacter attackerCharacter)
        {
            if (m_owners.TryGetValue(attackerCharacter, out var attacker)) Attribute(attacker);
        }

        // いちばん新しい「相手がまだ分からないやられ」を、当てた人のものにする
        void Attribute(MatchPlayer attacker)
        {
            for (int i = m_hits.Count - 1; i >= 0; i--)
            {
                var h = m_hits[i];
                if (h.attacker != null || h.victim == attacker) continue;
                h.attacker = attacker;
                return;
            }
        }

        // 脱落した順番。同じフレームでやられた人は同じ順番(相打ち)にして、順位を同じにする(最後の2人が相打ちなら引き分け)
        int NextOutOrder()
        {
            if (Time.frameCount != m_lastOutFrame)
            {
                m_lastOutFrame = Time.frameCount;
                m_outCount++;
            }
            return m_outCount;
        }

        // 首だけで叩かれた・頭に当たった・落ちた(この直後にキャラクターは消える)
        void OnMatchCharacterEliminated(DarumaCharacter c)
        {
            if (!m_owners.TryGetValue(c, out var p)) return;
            m_owners.Remove(c);
            if (Result != null) return;
            // ネット対戦用(suehara): 開始待ちの間は、モードにかかわらず少ししてから復活するだけ
            if (IsNetWaiting)
            {
                p.SetRespawning(m_settings.respawnDelay);
                return;
            }

            p.CountFall();
            m_hits.Add(new Hit { victim = p, head = true });
            Vector3 pos = c.transform.position;

            switch (Mode)
            {
                case MatchSetup.MatchMode.Ghost:
                    p.OutOrder = NextOutOrder();
                    SpawnMatchGhost(p, pos, c);
                    break;
                case MatchSetup.MatchMode.Stock:
                    p.LoseStock();
                    if (p.Stocks > 0) p.SetRespawning(m_settings.respawnDelay);
                    else
                    {
                        p.SetOut(NextOutOrder());
                        PlayerOut?.Invoke(p);
                    }
                    break;
                default:
                    p.SetRespawning(m_settings.respawnDelay);
                    break;
            }

            CheckLastOne();
        }

        // from: やられたキャラクター(魂が飛んで降ってくる演出の出どころ。null なら演出なしですぐ出る)
        void SpawnMatchGhost(MatchPlayer p, Vector3 pos, DarumaCharacter from)
        {
            if (GhostPrefab == null) { p.SetOut(p.OutOrder); return; }
            if (m_stageArea != null) pos = m_stageArea.Clamp(pos, 0.5f);
            var ghost = Instantiate(GhostPrefab, pos, Quaternion.identity);
            m_bodyOwners[ghost.GetEntityId()] = p;
            // ネット対戦用(suehara): 全員に配る
            m_net?.OnBodySpawned(ghost.gameObject);
            ghost.Init(m_stageArea);
            ghost.ReviveRequested += g =>
            {
                // 幽霊が生存者にダメージを与えた(幽霊には DealtDamage が無いので、ここで当てた人を記録する)
                Attribute(p);
                if (Result != null) return;
                // その場で復活すると、直接殴った相手(近くにいる幽霊など)にすぐ殴り返されるので、出現ポイントのどれかに出す(仮)
                // 幽霊は消え、魂が出現ポイントへ飛んでから復活する(どこに出るか目で追えるように)
                Vector3 from = g.transform.position;
                GhostAppearParams soul = g.AppearParams;
                Destroy(g.gameObject);
                ReviveFromGhost(p, from, RandomSpawnPoint(), soul);
            };
            // 魂が上へ飛んで、上から降ってきてから幽霊が出る(それまで幽霊は見えず動かない)
            if (from != null) GhostAppearEffect.Play(ghost, from);
            // ネット対戦用(suehara): 同じ演出を全員の画面で出す
            if (from != null) m_net?.OnGhostAppearing(ghost, from);
            p.SetGhost(ghost);
        }

        //========================================
        // 試合の終わり(共通)
        //========================================

        // 生き残りが1人以下になったら終わり(ストック・ゴースト)
        void CheckLastOne()
        {
            if (Mode == MatchSetup.MatchMode.Time || m_players.Count < 2) return;
            if (CountLeft() <= 1) m_lastOnePending = true;   // 最後の一撃の「当てた人」と幽霊の復活が済んでから終わる(LateUpdate)
        }

        // まだ戦っている人数(ゴースト:生存者、ストック:脱落していない人)
        int CountLeft()
        {
            var units = new HashSet<int>();
            foreach (var p in m_players)
            {
                bool inGame = Mode == MatchSetup.MatchMode.Ghost ? p.IsAlive || IsAppearing(p) : p.State != MatchPlayer.PlayerState.Out;
                if (!inGame) continue;
                // チーム戦ではチーム、個人戦では本人を1つと数える
                units.Add(Rules.teams && p.Entry.team >= 0 ? 1000 + p.Entry.team : p.Index);
            }
            return units.Count;
        }

        void Finish(FinishReason reason)
        {
            // ネット対戦用(suehara): 開始待ちの間は終わらない
            if (Result != null || IsNetWaiting) return;
            ProcessHits();   // このフレームの点数を先に入れる
            m_timeUpFinish = reason == FinishReason.TimeUp;

            foreach (var p in m_players) p.StopControl();
            Time.timeScale = 0f;   // その場で止める(セレクトへ戻るときに戻す)

            var result = new MatchResult { Reason = reason, IsTeamBattle = Rules.teams };
            result.Ranking.AddRange(m_players);
            result.Ranking.Sort((a, b) =>
            {
                int c = RankKey(b).CompareTo(RankKey(a));
                if (c != 0) return c;
                c = UnitOf(a).CompareTo(UnitOf(b));   // 同順位のときは、同じチームが並ぶようにする
                return c != 0 ? c : a.Index.CompareTo(b.Index);
            });
            for (int i = 0; i < result.Ranking.Count; i++)
            {
                var p = result.Ranking[i];
                p.Rank = i > 0 && RankKey(p) == RankKey(result.Ranking[i - 1]) ? result.Ranking[i - 1].Rank : i + 1;
            }

            // 1位の人が全員同じ単位(個人戦なら1人、チーム戦なら同じチーム)なら勝ち。別の単位が混ざっていれば引き分け
            var top = result.Ranking.FindAll(p => p.Rank == 1);
            if (top.Count > 0 && top.TrueForAll(p => UnitOf(p) == UnitOf(top[0])))
            {
                result.Winner = top[0];
                if (Rules.teams && top[0].Entry.team >= 0) result.WinnerTeam = top[0].Entry.team;
            }

            Result = result;
            m_finishTime = Time.unscaledTime;
            string winnerText = result.Winner == null ? "引き分け"
            : result.WinnerTeam >= 0 ? MatchSetup.TeamNames[result.WinnerTeam % MatchSetup.TeamCount] + "チーム の勝ち"
            : result.Winner.Label + " の勝ち";
            Debug.Log($"[DarumaMatch] 試合終了({(reason == FinishReason.TimeUp ? "時間切れ" : "最後の1人")}):{winnerText}");
            Finished?.Invoke(result);
        }

        // 順位を競う単位。チーム戦ではチーム、個人戦では本人
        int UnitOf(MatchPlayer p) => Rules.teams && p.Entry.team >= 0 ? 1000 + p.Entry.team : p.Index;

        // 同じ単位の人(個人戦では本人だけ。チーム戦では自分とチームメイト)
        IEnumerable<MatchPlayer> MembersOf(MatchPlayer p)
        {
            int unit = UnitOf(p);
            foreach (var q in m_players) if (UnitOf(q) == unit) yield return q;
        }

        // 順位の比べ方(大きいほど上)。チーム戦では、同じチームの人は同じ値になる
        double RankKey(MatchPlayer p)
        {
            bool timeUp = m_timeUpFinish;
            switch (Mode)
            {
                case MatchSetup.MatchMode.Time:
                    {
                        // チームの点数の合計
                        int sum = 0;
                        foreach (var q in MembersOf(p)) sum += q.Score;
                        return sum;
                    }
                case MatchSetup.MatchMode.Stock:
                    {
                        // チームの誰か1人でも残っていれば、そのチームは残っている
                        bool anyLeft = false;
                        int stocks = 0, blocks = 0, lastOut = 0;
                        foreach (var q in MembersOf(p))
                        {
                            if (q.State != MatchPlayer.PlayerState.Out) anyLeft = true;
                            stocks += Mathf.Max(0, q.Stocks);
                            blocks += q.StackCount;
                            lastOut = Mathf.Max(lastOut, q.OutOrder);
                        }
                        if (anyLeft) return 1000 + (timeUp ? stocks * 100 + blocks : 0);
                        return lastOut;   // 全員脱落したチームは、最後の1人が脱落した順
                    }
                default:
                    {
                        bool anyAlive = false;
                        int blocks = 0, lastOut = 0;
                        foreach (var q in MembersOf(p))
                        {
                            if (q.IsAlive || IsAppearing(q)) anyAlive = true;
                            blocks += q.StackCount;
                            lastOut = Mathf.Max(lastOut, q.OutOrder);
                        }
                        if (anyAlive) return 1000 + (timeUp ? blocks : 0);
                        return lastOut;
                    }
            }
        }

        // 結果を見せたら、セレクトから:セレクトへ戻る / 直接再生:同じシーンをやり直す
        void UpdateResult()
        {
            if (m_leaving || !AutoReturnToSelect) return;
            float t = Time.unscaledTime - m_finishTime;
            if (t > m_settings.resultTime || (t > 1f && PressedStart()))
            {
                if (IsConfigured) BackToSelect();
                else Restart();
            }
        }

        // 同じシーンを読み直して、試合をやり直す(直接再生。参加していた人はボタンを押して参加し直す)
        public void Restart()
        {
            if (m_leaving) return;
            m_leaving = true;
            BeforeRestart?.Invoke();
            Time.timeScale = 1f;
            var scene = gameObject.scene;
            if (scene.buildIndex >= 0)
            {
                UnityEngine.SceneManagement.SceneManager.LoadScene(scene.buildIndex);
                return;
            }
#if UNITY_EDITOR
            // ビルド設定に登録していないシーンはエディタからだけ読み直せる
            UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(scene.path,
                new UnityEngine.SceneManagement.LoadSceneParameters(UnityEngine.SceneManagement.LoadSceneMode.Single));
#else
            Debug.LogWarning("[DarumaMatch] ビルド設定にないシーンは読み直せません");
#endif
        }

        public void BackToSelect()
        {
            if (m_leaving) return;
            m_leaving = true;
            Time.timeScale = 1f;
            Fader.Load(SelectSceneName);
        }

        //========================================
        // ネット対戦用(suehara)。ローカルの試合では使わない
        //  ・ホスト      : 試合はここでいつもどおり進める。出る人は接続した人(AddNetPlayer)。
        //                  始め方は BeginNetMatch。それまでは開始待ち(IsNetWaiting)
        //                  試合が終わったあと(リザルトへ移る・戻る)は suehara/Network の NetMatch が受け持つ
        //  ・クライアント: 試合を進めない。ホストから届いた人・時間・結果を NetClient〜 で入れ、お知らせを出す
        //                  (HUD・カメラ・カウントダウンの表示は、いつもどおりここを読めばよい)
        //========================================

        // ネット対戦のクライアントに届けるお知らせの種類
        internal enum NetEvent : byte { Knocked, KO, RespawnAppearing, Respawned, Out, Scored }

        // 試合のルールを決める(ホストは試合を始める前に、クライアントはホストから届いたら)
        public void SetNetRules(MatchSetup.MatchRules rules)
        {
            m_rules = rules;
            m_timeLimit = rules.TimeLimit;
        }

        // ホスト: 接続した人を参加させ、キャラクターを出す
        public void AddNetPlayer(MatchPlayer p, MatchSetup.Entry entry, IDarumaCommandSource source)
        {
            if (m_net == null || m_players.Contains(p)) return;
            p.Setup(entry, ColorFor(entry), source, StocksFor(entry));
            m_players.Add(p);
            m_players.Sort((a, b) => a.Index.CompareTo(b.Index));
            SpawnMatchCharacter(p, FarthestSpawnPoint(p), false);
            Debug.Log($"[DarumaMatch] {p.Label} が接続して参加 ({m_players.Count}人)");
            PlayerJoined?.Invoke(p);
        }

        // ホスト: 切断した人を試合から外し、体を消す
        public void RemoveNetPlayer(MatchPlayer p)
        {
            if (!m_players.Remove(p)) return;
            if (p.Character != null)
            {
                m_owners.Remove(p.Character);
                Destroy(p.Character.gameObject);
            }
            if (p.Ghost != null) Destroy(p.Ghost.gameObject);
            m_appearing.RemoveAll(a => a.player == p);
            m_hits.RemoveAll(h => h.victim == p || h.attacker == p);
            Debug.Log($"[DarumaMatch] {p.Label} が切断 ({m_players.Count}人)");
            // 試合中に相手がいなくなったら、残った人の勝ちで終わる(タイムは時間まで続ける)
            if (!IsNetWaiting && Mode != MatchSetup.MatchMode.Time && m_players.Count == 1) m_lastOnePending = true;
            else CheckLastOne();
        }

        // ホスト: 開始待ちの間に、キャラを変えた人の体を出し直す(いまの場所に、いまの Entry.character のキャラで出す)
        // 積んでいた積み木は、同じ順番のまま新しい体に積み替える(積み木は体の子なので、そのままだと取り残される)
        public void NetRespawnPlayer(MatchPlayer p)
        {
            if (m_net == null || !m_net.IsServer || !IsNetWaiting || !m_players.Contains(p)) return;
            var old = p.Character;
            Vector3 pos = old != null ? old.transform.position : FarthestSpawnPoint(p);
            Quaternion rot = old != null ? old.transform.rotation : Quaternion.identity;
            var blocks = new List<TumikiBlock>();
            if (old != null)
            {
                // 上の段から順に(AddBottom で下に足していくと、元と同じ並びになる)
                // 壊れて消えた積み木が残っていても止まらないように飛ばす
                for (int i = old.Stack.Count - 1; i >= 0; i--) if (old.Stack.Get(i) != null) blocks.Add(old.Stack.Get(i));
                m_owners.Remove(old);
                foreach (var b in blocks) b.transform.SetParent(null, true);
                Destroy(old.gameObject);
            }
            if (p.Ghost != null) Destroy(p.Ghost.gameObject);
            m_appearing.RemoveAll(a => a.player == p);
            SpawnMatchCharacter(p, pos, false);
            if (p.Character != null)
            {
                // 向きも元の体にそろえる
                if (old != null) p.Character.Teleport(pos, Mathf.DeltaAngle(p.Character.transform.eulerAngles.y, rot.eulerAngles.y));
                foreach (var b in blocks) if (b != null) p.Character.Stack.AddBottom(b);
            }
            Debug.Log($"[DarumaMatch] {p.Label} のキャラを {(p.CharacterData != null ? p.CharacterData.displayName : "-")} に変えた");
        }

        // ホスト: 試合を始める(やり直す)。全員を最初の状態に戻して出現ポイントに出し直し、カウントダウンから始める
        public void BeginNetMatch()
        {
            if (m_net == null || !m_net.IsServer) return;
            Time.timeScale = 1f;
            ClearBodies();
            foreach (var block in FindObjectsByType<TumikiBlock>()) Destroy(block.gameObject);

            Result = null;
            Elapsed = 0f;
            m_outCount = 0;
            m_lastOutFrame = -1;
            m_lastOnePending = false;
            m_timeUpFinish = false;
            m_leaving = false;
            m_timeLimit = Rules.TimeLimit;
            int stocks = Mode == MatchSetup.MatchMode.Stock ? Mathf.Max(1, Rules.stocks) : -1;
            foreach (var p in m_players) p.ResetForMatch(stocks);

            m_netStarted = true;
            SpawnAllAtStart();
            BeginCountdown();
            Debug.Log($"[DarumaMatch] ネット対戦の試合開始 ({m_players.Count}人 / {Rules.ModeName})");
            m_specialGaugeCarry.Clear();
            Started?.Invoke();
        }

        // クライアント: 人が増えた・減った
        internal void NetClientAddPlayer(MatchPlayer p)
        {
            if (m_players.Contains(p)) return;
            m_players.Add(p);
            m_players.Sort((a, b) => a.Index.CompareTo(b.Index));
            PlayerJoined?.Invoke(p);
        }

        internal void NetClientRemovePlayer(MatchPlayer p) => m_players.Remove(p);

        // クライアント: 時間とカウントダウン
        internal void NetClientSetClock(bool started, float elapsed, float countdownLeft, float countdownLength)
        {
            bool wasCounting = IsCountingDown;
            m_netStarted = started;
            Elapsed = elapsed;
            m_countdownLeft = countdownLeft;
            m_countdownLength = countdownLength;
            if (wasCounting && !IsCountingDown) CountdownFinished?.Invoke();
        }

        // クライアント: 試合が始まった(やり直しを含む)
        internal void NetClientStarted()
        {
            Result = null;
            m_specialGaugeCarry.Clear();
            Started?.Invoke();
        }

        // クライアント: 試合が終わった(順位は result に入れて届く)
        internal void NetClientFinish(MatchResult result)
        {
            Result = result;
            Time.timeScale = 0f;   // ホスト・ローカルと同じく、その場で止める(シーンが変わるときに OnDestroy が戻す)
            m_finishTime = Time.unscaledTime;
            Finished?.Invoke(result);
        }

        // クライアント: ホストで出たお知らせを、同じように出す
        internal void NetClientRaise(NetEvent e, MatchPlayer a, MatchPlayer b, Vector3 pos, float seconds, int points, ScoreReason reason)
        {
            switch (e)
            {
                case NetEvent.Knocked: PlayerKnocked?.Invoke(a, b); break;
                case NetEvent.KO: PlayerKO?.Invoke(a, b); break;
                case NetEvent.RespawnAppearing: PlayerRespawnAppearing?.Invoke(a, pos, seconds); break;
                case NetEvent.Respawned: PlayerRespawned?.Invoke(a); break;
                case NetEvent.Out: PlayerOut?.Invoke(a); break;
                case NetEvent.Scored: Scored?.Invoke(a, points, reason); break;
            }
        }

        //========================================
        // ポーズ(共通)
        //========================================

        // 試合を止める(時間・物理・音・全員の操作)。by: ポーズした人(分からなければ null)。止めたら true
        public bool Pause(MatchPlayer by = null)
        {
            if (!CanPause) return false;
            IsPaused = true;
            PausedBy = by;
            Time.timeScale = 0f;
            AudioListener.pause = true;
            foreach (var p in m_players) p.StopControl();
            Paused?.Invoke(by);
            return true;
        }

        // ポーズを解く(カウントダウン中なら、操作はカウントダウンが終わってから戻る)
        public void Resume()
        {
            if (!IsPaused || m_leaving) return;
            IsPaused = false;
            PausedBy = null;
            Time.timeScale = PlaySpeed;
            AudioListener.pause = false;
            if (!IsCountingDown)
            {
                foreach (var p in m_players)
                {
                    if (p.Character != null) p.Character.SetCommandSource(p.CommandSource);
                    if (p.Ghost != null) p.Ghost.SetCommandSource(p.CommandSource);
                }
            }
            Resumed?.Invoke();
        }

        // 試合をやめて別のシーンへ移る(ポーズメニューの「タイトルに戻る」など)。ポーズ中なら止めたまま移る
        public void LeaveTo(string sceneName)
        {
            if (m_leaving) return;
            m_leaving = true;
            foreach (var p in m_players) p.StopControl();
            Time.timeScale = 1f;
            AudioListener.pause = false;
            Fader.Load(sceneName);
        }

        // その入力機器で操作している人(いなければ null)
        public MatchPlayer FindPlayer(InputDevice device)
        {
            if (device == null) return null;
            foreach (var p in m_players)
            {
                if (p != null && !p.IsCpu && p.Entry.deviceId == device.deviceId) return p;
            }
            return null;
        }

        //========================================
        // 出現ポイント(共通)
        //========================================

        // 最初は 1P から順に出現ポイント 1, 2, … に出す
        Vector3 InitialSpawnPoint(int order)
        {
            if (m_spawnPoints == null || m_spawnPoints.Length == 0) return Vector3.zero;
            return m_spawnPoints[order % m_spawnPoints.Length].position;
        }

        // 幽霊からの復活:出現ポイントからランダムに選ぶ
        Vector3 RandomSpawnPoint()
        {
            if (m_spawnPoints == null || m_spawnPoints.Length == 0) return Vector3.zero;
            return m_spawnPoints[UnityEngine.Random.Range(0, m_spawnPoints.Length)].position;
        }

        // 復活:ほかのキャラクター(生存者・幽霊・出現演出中の位置)すべてから一番遠い出現ポイント
        Vector3 FarthestSpawnPoint(MatchPlayer self)
        {
            if (m_spawnPoints == null || m_spawnPoints.Length == 0) return Vector3.zero;
            Vector3 best = m_spawnPoints[0].position;
            float bestScore = float.MinValue;
            foreach (var point in m_spawnPoints)
            {
                float nearest = float.MaxValue;
                foreach (var p in m_players)
                {
                    if (p == self || p.Body == null) continue;
                    nearest = Mathf.Min(nearest, Vector3.Distance(point.position, p.Body.position));
                }
                foreach (var a in m_appearing)
                {
                    if (a.player != self) nearest = Mathf.Min(nearest, Vector3.Distance(point.position, a.pos));
                }
                if (nearest > bestScore) { bestScore = nearest; best = point.position; }
            }
            return best;
        }

        // 体(キャラクター・幽霊)の持ち主。分からなければ null
        public MatchPlayer PlayerOf(IDarumaAttacker body)
        {
            if (body is UnityEngine.Object o && m_bodyOwners.TryGetValue(o.GetEntityId(), out var p)) return p;
            return null;
        }

        // 試合中で、攻撃する側と、される側が味方か(試合の外(ラボ)では false)。必殺技・ホーミングから使う
        public static bool AreFriends(IDarumaAttacker attacker, DarumaCharacter victim)
        {
            return Current != null && Current.IsFriendly(attacker, victim);
        }

        // 攻撃する側と、される側が味方か(チーム戦で、別の人で、同じチーム)
        public bool IsFriendly(IDarumaAttacker attacker, DarumaCharacter victim)
        {
            if (m_friendlyFire || !Rules.teams) return false;
            return AreTeammates(PlayerOf(attacker), PlayerOf(victim));
        }

        // 2 人が味方どうしか(チーム戦で、別の人で、同じチーム。味方にも当たる設定なら false)。CPU も使う
        public bool AreTeammates(MatchPlayer a, MatchPlayer b)
        {
            if (m_friendlyFire || !Rules.teams) return false;
            // 別の人で、同じチーム。チームは 1 人ずつの Entry を見る(直接再生の「出る人」は MatchSetup に入らないため。セレクトからでも同じ結果)
            return a != null && b != null && a != b && a.Entry != null && b.Entry != null
                && a.Entry.team >= 0 && a.Entry.team == b.Entry.team;
        }

        //========================================
        // 必殺技ゲージの引き継ぎ
        //========================================

        // やられた人のゲージ(溜まり具合 + おまけ)を、次に出る体まで預かる。試合が始まるたびに空にする
        readonly Dictionary<MatchPlayer, float> m_specialGaugeCarry = new Dictionary<MatchPlayer, float>();

        public void StoreSpecialGaugeCarry(MatchPlayer p, float points)
        {
            if (p != null) m_specialGaugeCarry[p] = points;
        }

        // 預かっている分を受け取る(受け取ったら消す)
        public bool TakeSpecialGaugeCarry(MatchPlayer p, out float points)
        {
            if (p != null && m_specialGaugeCarry.TryGetValue(p, out points))
            {
                m_specialGaugeCarry.Remove(p);
                return true;
            }
            points = 0.0f;
            return false;
        }

        // 預かっている分を見る(体がない間の表示用。消さない)
        public bool PeekSpecialGaugeCarry(MatchPlayer p, out float points)
        {
            points = 0.0f;
            return p != null && m_specialGaugeCarry.TryGetValue(p, out points);
        }

        //========================================
        // 入力
        //========================================

        static bool PressedStart()
        {
            if (Keyboard.current != null && (Keyboard.current.enterKey.wasPressedThisFrame || Keyboard.current.spaceKey.wasPressedThisFrame)) return true;
            foreach (var g in Gamepad.all) if (g.startButton.wasPressedThisFrame || g.buttonSouth.wasPressedThisFrame) return true;
            return false;
        }

        static bool PressedBack()
        {
            if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame) return true;
            foreach (var g in Gamepad.all) if (g.selectButton.wasPressedThisFrame) return true;
            return false;
        }
    }
}
