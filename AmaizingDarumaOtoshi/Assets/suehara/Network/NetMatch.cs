using System;
using System.Collections;
using System.Collections.Generic;
using Nakahira;
using Unity.Netcode;
using UnityEngine;

// ネット対戦の試合をまとめる。シーンに置いた NetworkObject に付ける(NetStages の NetMatch)。
//  ・接続したら、シーンの Match(最初は非表示の DarumaMatch)に NetMatchDriver を付けて表示する
//  ・ホスト      : 接続した人ごとに NetPlayer を出す(1人分は NetMatchPlayer)。ルール・時間・試合の始まりと終わり・お知らせを配る
//  ・クライアント: 届いたルール・時間・結果・お知らせを DarumaMatch に入れる(HUD・カメラなどはいつもどおり DarumaMatch を読む)
// 試合を始めるのはホスト(NetSessionMenu の「試合を はじめる」→ StartWithLottery: 全員が選んだステージから抽選して切り替えてから StartMatch)。開始待ちの間に選んだルールは SetRules で配る。それまでは開始待ちで、自由に動ける
// 試合が終わったらローカル(MatchResultRelay)と同じく、結果を ResultData に入れて全員でリザルト画面へ移り、
// ホストの決定でこのシーンに戻る(NetSceneFlow / NetResultFlow)。シーンを読み直すので、次の試合はまた開始待ちから
// 試合が始まるときは、ローカル(試合のたびにシーンを読み直す)と同じく、ステージのギミックを最初の状態に戻す(ResetStage)
public class NetMatch : NetworkBehaviour
{
    public struct RulesData : INetworkSerializable, IEquatable<RulesData>
    {
        public byte Mode, Stocks;
        public float StockTime, TimeLength, GhostTime;
        public bool Teams;   // チーム戦(チームは NetMatchPlayer.Team)

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Mode);
            s.SerializeValue(ref Stocks);
            s.SerializeValue(ref StockTime);
            s.SerializeValue(ref TimeLength);
            s.SerializeValue(ref GhostTime);
            s.SerializeValue(ref Teams);
        }

        public bool Equals(RulesData o) => Mode == o.Mode && Stocks == o.Stocks && StockTime == o.StockTime && TimeLength == o.TimeLength && GhostTime == o.GhostTime && Teams == o.Teams;
    }

    public struct ClockData : INetworkSerializable, IEquatable<ClockData>
    {
        public bool Started;
        public float Elapsed, CountdownLeft, CountdownLength;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Started);
            s.SerializeValue(ref Elapsed);
            s.SerializeValue(ref CountdownLeft);
            s.SerializeValue(ref CountdownLength);
        }

        public bool Equals(ClockData o) => Started == o.Started && Elapsed == o.Elapsed && CountdownLeft == o.CountdownLeft && CountdownLength == o.CountdownLength;
    }

    // 届いた時間と自分で進めた時間がこれ以上ずれたら合わせる(秒)
    const float kClockSnap = 0.15f;
    // 時間を送る細かさ(秒)。間はクライアントが自分で進める
    const float kClockStep = 0.05f;
    // ギミックの時刻の始まりは、これ以上ずれたら送り直す(秒)
    const double kGimmickStartStep = 0.03;

    // シーンの Match(最初は非表示にしておく)。未設定ならシーンから探す
    [SerializeField] DarumaMatch m_match;
    // 接続した人ごとに出す1人分(NetPlayer)
    [SerializeField] NetworkObject m_playerPrefab;
    [SerializeField, Min(1)] int m_maxPlayers = 4;

    readonly NetworkVariable<RulesData> m_rules = new NetworkVariable<RulesData>();
    readonly NetworkVariable<ClockData> m_clock = new NetworkVariable<ClockData>();
    // ギミックの時刻の始まり(NetworkManager.ServerTime の秒。Nakagawa.GimmickClock.NetStartTime)。開始待ちの間は 0
    readonly NetworkVariable<double> m_gimmickStart = new NetworkVariable<double>();
    // ホスト: 接続した人ごとの1人分
    readonly Dictionary<ulong, NetMatchPlayer> m_players = new Dictionary<ulong, NetMatchPlayer>();
    // ホスト: 定員で入れなかった人(見るだけ)。だれかが抜けたら、来た順に入れる
    readonly List<ulong> m_turnedAway = new List<ulong>();
    // クライアント: 届いた時間の間を自分で進めた値
    float m_elapsed, m_countdown;
    // クライアント: 前のフレームに届いていた時間(試合が始まったのを見つける)
    bool m_lastStarted;
    float m_lastCountdown;
    // クライアント: 試合中に入ってきた(出ている人が届いたら BGM を鳴らし始める)
    bool m_joinedLate;
    // 試合が始まるまで止めておく、藤原さんの試合の表示(頭の上の名札・残り時間・結果)
    MatchDebugView m_matchView;
    // その表示の「Select：キャラクターセレクトに戻る」(ネット対戦では使えない)を消したか・いつまで探すか
    bool m_hintHidden;
    float m_hintLimit;
    // DarumaMatch.AutoReturnToSelect を止めたか(元に戻すため)
    bool m_stoppedAutoReturn;
    // 開発用のキーと表示(StopDevTools で止める)
    List<MonoBehaviour> m_devTools = new List<MonoBehaviour>();

    public static NetMatch Instance { get; private set; }
    public DarumaMatch Match => m_match;
    // ホストが試合を始めたか(false なら開始待ち)
    public bool IsStarted => m_clock.Value.Started;
    public MatchSetup.MatchRules Rules => ToRules(m_rules.Value);
    public RulesData RulesValue => m_rules.Value;
    public int PlayerCount => m_match != null ? m_match.Players.Count : 0;
    // 試合に出られる人数
    public int MaxPlayers => m_maxPlayers;
    // 開発用のキーと表示を使えるか。NetStages を直接開いて試しているとき(つなぐ画面から来ていないとき)の、試合が始まるまでの間だけ
    public static bool DevToolsAllowed => string.IsNullOrEmpty(NetConnectScreen.SceneName) && (Instance == null || !Instance.IsSpawned || !Instance.IsStarted);

    // ドメインの再読み込みをしない設定でも、再生のたびに戻す(つないだまま再生を止めたとき)
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Instance = null;
        RestoreLocalRules();
        Nakagawa.GimmickClock.NetStartTime = 0.0;
    }

    void Awake()
    {
        Instance = this;
        if (m_match == null) m_match = FindFirstObjectByType<DarumaMatch>(FindObjectsInactive.Include);
    }

    public override void OnDestroy()
    {
        if (Instance == this)
        {
            Instance = null;
            Nakagawa.GimmickClock.NetStartTime = 0.0;
        }
        // リザルト画面へ移る前に接続が切れたときも、ローカルの試合に残さない(移ったときはリザルト画面も同じ値に戻す)
        if (m_stoppedAutoReturn) DarumaMatch.AutoReturnToSelect = true;
        base.OnDestroy();
    }

    public override void OnNetworkSpawn()
    {
        if (m_match == null)
        {
            Debug.LogError("[NetMatch] DarumaMatch が見つかりません");
            return;
        }

        // リザルトのあと・切断したときに戻るシーン
        NetSceneFlow.ReturnScene = gameObject.scene.name;
        NetResultFlow.HasNetResult = false;
        m_devTools = NetSessionMenu.FindDevTools();

        // 試合中に入ってきた人は、届いている時間・ギミックの時刻から始める
        m_lastStarted = m_clock.Value.Started;
        m_lastCountdown = m_clock.Value.CountdownLeft;
        m_joinedLate = !IsServer && m_clock.Value.Started;
        Nakagawa.GimmickClock.NetStartTime = IsServer ? 0.0 : m_gimmickStart.Value;

        // DarumaMatch は Awake でこれを探すので、表示する前に付ける
        var driver = m_match.GetComponent<NetMatchDriver>();
        if (driver == null) driver = m_match.gameObject.AddComponent<NetMatchDriver>();
        driver.IsServer = IsServer;
        m_match.gameObject.SetActive(true);
        AttachMatchExtras();
        // 名札・残り時間は、部品が動き始めたときにいる人・色・ルールで1回だけ作られる。ネット対戦ではどれも開始待ちの間に変わる
        // (あとから入ってきた人の名札が出ない・チームの色にならない・時間なしでも仮のルールの残り時間が出たままになる)ので、
        // 試合が始まるまで止めておき、決まってから Update で動かす
        m_matchView = m_match.GetComponent<MatchDebugView>();
        if (m_matchView != null) m_matchView.enabled = false;

        if (IsServer)
        {
            m_rules.Value = FromRules(m_match.Rules);
            SetSetupTeams(m_match.Rules.teams);
            m_match.Started += OnStarted;
            m_match.Finished += OnFinished;
            m_match.PlayerKnocked += OnKnocked;
            m_match.PlayerKO += OnKO;
            m_match.PlayerRespawnAppearing += OnRespawnAppearing;
            m_match.PlayerReviveTraveling += OnReviveTraveling;
            m_match.PlayerRespawned += OnRespawned;
            m_match.PlayerOut += OnOut;
            m_match.Scored += OnScored;

            NetworkManager.OnClientConnectedCallback += OnClientConnected;
            NetworkManager.OnClientDisconnectCallback += OnClientDisconnected;
            if (NetworkManager.SceneManager != null) NetworkManager.SceneManager.OnLoadEventCompleted += OnAllLoaded;
            // つながったままこのシーンへ移ってきたとき(接続画面・リザルトから)、ほかの人はまだシーンを読んでいる途中。
            // いま1人分(NetPlayer)やキャラを出すと、その人の端末では読み込み中の前のシーンと一緒に消えてしまう
            // (クライアントが操作できない・ホストのキャラが見えない・カメラがホストを映さない)。
            // なので、ほかの人がいるときは、ホスト自身の分も含めて全員が読み終えてから(OnAllLoaded)まとめて出す
            if (NetworkManager.ConnectedClientsIds.Count > 1)
            {
                m_waitingForLoad = true;
                m_waitStart = Time.unscaledTime;
            }
            else SpawnConnectedPlayers();
            return;
        }

        ApplyRules(ToRules(m_rules.Value));
        m_rules.OnValueChanged += OnRulesChanged;
    }

    // ルールを試合に入れる。チーム戦かどうかは MatchSetup.Rules.teams にも入れる
    // (藤原さん・中平さんの色の決め方(DarumaMatch.ColorFor・GameModelSettings.BandColorOf・リザルトの頭)が MatchSetup.Rules.teams を読むため。2026-12-12)
    void ApplyRules(MatchSetup.MatchRules rules)
    {
        m_match.SetNetRules(rules);
        SetSetupTeams(rules.teams);
    }

    // つなぐ前のチーム戦の選択(ローカルのキャラクターセレクトの値)。ネット対戦が終わったら NetSceneFlow が戻す
    static bool? s_localTeams;

    static void SetSetupTeams(bool teams)
    {
        if (s_localTeams == null) s_localTeams = MatchSetup.Rules.teams;
        MatchSetup.Rules.teams = teams;
    }

    // ネット対戦が終わった(切断・ホストをやめた): ローカルのチーム戦の選択を、つなぐ前の値に戻す
    public static void RestoreLocalRules()
    {
        if (s_localTeams == null) return;
        MatchSetup.Rules.teams = s_localTeams.Value;
        s_localTeams = null;
    }

    // 中川さんの演出(輪郭・ハンマーの火花・復活の出現・開始の演出・王冠)は、シーンを読んだときに表示中の試合へ自動で付く。
    // この Match は接続するまで非表示なので付かない。表示したあとに、ローカルと同じものを付ける
    // (王冠・開始の演出は、ネット対戦では自分で止まる設定になっている)
    void AttachMatchExtras()
    {
        var go = m_match.gameObject;
        if (Nakagawa.PlayerOutlines.AutoAttach && go.GetComponent<Nakagawa.PlayerOutlines>() == null) go.AddComponent<Nakagawa.PlayerOutlines>();
        if (Nakagawa.HammerHitEffect.AutoAttach && go.GetComponent<Nakagawa.HammerHitEffect>() == null) go.AddComponent<Nakagawa.HammerHitEffect>();
        if (Nakagawa.RespawnAppearEffect.AutoAttach && go.GetComponent<Nakagawa.RespawnAppearEffect>() == null) go.AddComponent<Nakagawa.RespawnAppearEffect>();
        if (Nakagawa.StartCountdownCinematic.AutoAttach && go.GetComponent<Nakagawa.StartCountdownCinematic>() == null) go.AddComponent<Nakagawa.StartCountdownCinematic>();
        if (Nakagawa.MatchCrown.AutoAttach && FindAnyObjectByType<Nakagawa.MatchCrown>() == null) go.AddComponent<Nakagawa.MatchCrown>();
        // 藤原さんの試合の BGM・効果音も、シーンを読んだときに表示中の試合へ付く作りなので、ここで付ける(ホスト・クライアントとも)
        if (go.GetComponent<MatchAudio>() == null) go.AddComponent<MatchAudio>();
    }

    public override void OnNetworkDespawn()
    {
        m_rules.OnValueChanged -= OnRulesChanged;
        if (NetworkManager != null)
        {
            NetworkManager.OnClientConnectedCallback -= OnClientConnected;
            NetworkManager.OnClientDisconnectCallback -= OnClientDisconnected;
            if (NetworkManager.SceneManager != null) NetworkManager.SceneManager.OnLoadEventCompleted -= OnAllLoaded;
        }
        m_players.Clear();
        m_turnedAway.Clear();
        Nakagawa.GimmickClock.NetStartTime = 0.0;
        if (m_match == null) return;
        m_match.Started -= OnStarted;
        m_match.Finished -= OnFinished;
        m_match.PlayerKnocked -= OnKnocked;
        m_match.PlayerKO -= OnKO;
        m_match.PlayerRespawnAppearing -= OnRespawnAppearing;
        m_match.PlayerReviveTraveling -= OnReviveTraveling;
        m_match.PlayerRespawned -= OnRespawned;
        m_match.PlayerOut -= OnOut;
        m_match.Scored -= OnScored;
    }

    // ホスト: このルールで試合を始める(試合中・試合後ならやり直す)
    public void StartMatch(MatchSetup.MatchRules rules)
    {
        if (!IsServer || m_match == null) return;
        m_rules.Value = FromRules(rules);
        ApplyRules(rules);
        // 始まりはカウントダウンが終わる時刻(下の ServerUpdateClock が決める)。それまでは 0 秒のまま
        Nakagawa.GimmickClock.NetStartTime = double.MaxValue;
        ResetStage();
        m_match.BeginNetMatch();
        ServerUpdateClock();
    }

    // ステージのギミックを最初の状態に戻す(ホスト・クライアントとも、試合が始まるとき)。
    //  ・ローカルは試合のたびにシーンを読み直すので、いつも最初の状態から始まる。ネット対戦は開始待ちと同じシーンのまま始めるので、
    //    戻さないと、開始待ちの間に割れた氷・途中まで進んだ塀などが、そのまま試合に残る
    //  ・ギミックは「試合が始まった」(DarumaMatch.Started)で自分でも戻るが、つなぐ前から出ているステージのギミックは、
    //    動き始めたときに試合(接続するまで非表示)が無くて聞けていない。しまって出し直すと、そのときに聞き始める
    void ResetStage()
    {
        // 開始待ちの間に出た、積み木の生成の予告も消す
        foreach (var w in new List<Nakagawa.TumikiSpawnWarning>(Nakagawa.TumikiSpawnWarning.Active))
        {
            if (w == null) continue;
            w.gameObject.SetActive(false);
            Destroy(w.gameObject);
        }
        var switcher = FindAnyObjectByType<Nakagawa.StageSwitcher>(FindObjectsInactive.Include);
        if (switcher == null || switcher.Current == null) return;
        switcher.Current.gameObject.SetActive(false);
        switcher.ShowStage(switcher.CurrentIndex);
    }

    // ホスト: 開始待ちの間に選んでいるルールを配る(さんかした人の表示に出す。試合はまだ始めない)
    public void SetRules(MatchSetup.MatchRules rules)
    {
        if (!IsServer || m_match == null || IsStarted) return;
        m_rules.Value = FromRules(rules);
        ApplyRules(rules);
    }

    //========================================
    // ステージの抽選(ホストが試合を始めるとき)
    //========================================

    readonly NetworkVariable<bool> m_lottery = new NetworkVariable<bool>();
    MatchSetup.MatchRules m_lotteryRules;

    // 抽選から試合が始まるまでの間(ルール・キャラ・ステージを変えられない)
    public bool IsLotteryRunning => m_lottery.Value;

    // ホスト: 試合を始められるか(試合に出る人が1人以上いて、ホスト以外の出る人が全員準備完了。チーム戦なら2チーム以上に分かれている)
    public bool CanStart
    {
        get
        {
            int playing = 0;
            foreach (var p in m_players.Values)
            {
                if (p == null || !p.InMatch) continue;
                playing++;
                if (!p.IsHostPlayer && !p.IsReady) return false;
            }
            return playing > 0 && !NeedOtherTeam;
        }
    }

    // チーム戦で、試合に出る人が全員同じチーム(キャラクターセレクトと同じく、2チーム以上に分かれないと始められない)
    public bool NeedOtherTeam => m_rules.Value.Teams && TeamsInPlay() < 2;

    // チーム戦で、試合に出る人が何チームに分かれているか(ホスト・クライアントとも。NetMatchPlayer.All を見る)
    public static int TeamsInPlay()
    {
        var used = new HashSet<int>();
        foreach (var p in NetMatchPlayer.All) if (p != null && p.InMatch) used.Add(p.Team);
        return used.Count;
    }

    // ホスト: 試合に出る人のうち、まだ準備完了でない人の数(ホストを除く)
    public int NotReadyCount
    {
        get
        {
            int n = 0;
            foreach (var p in m_players.Values) if (p != null && p.InMatch && !p.IsHostPlayer && !p.IsReady) n++;
            return n;
        }
    }

    // ホスト: 全員が選んだステージ(おまかせはここで決める)から抽選し、決まったステージに切り替えてから試合を始める
    // 1人だけ・全員が同じステージ(おまかせ以外)なら、キャラクターセレクトと同じく抽選の演出は出さずに決める
    public void StartWithLottery(MatchSetup.MatchRules rules)
    {
        if (!IsServer || m_match == null || IsStarted || m_lottery.Value || !CanStart) return;
        var list = NetCharacterList.Instance;
        var switcher = FindAnyObjectByType<Nakagawa.StageSwitcher>(FindObjectsInactive.Include);

        // 選べるステージ(試合のシーンにあるもの)。なければ今のステージのまま始める
        var candidates = new List<int>();
        for (int i = 0; list != null && switcher != null && i < list.stages.Count; i++)
        {
            if (list.Stage(i) != null && switcher.IndexOf(list.Stage(i).id) >= 0) candidates.Add(i);
        }
        // 票は試合に出る人だけ(観戦の人は数えない)
        var voters = new List<NetMatchPlayer>();
        foreach (var p in m_players.Values) if (p != null && p.InMatch) voters.Add(p);
        voters.Sort((a, b) => a.Index.CompareTo(b.Index));
        if (candidates.Count == 0 || voters.Count == 0)
        {
            StartMatch(rules);
            return;
        }

        int n = voters.Count;
        var players = new byte[n];
        var stages = new byte[n];
        var hidden = new bool[n];
        for (int i = 0; i < n; i++)
        {
            int vote = voters[i].StageVote;
            hidden[i] = !candidates.Contains(vote);
            stages[i] = (byte)(hidden[i] ? candidates[UnityEngine.Random.Range(0, candidates.Count)] : vote);
            players[i] = (byte)voters[i].Index;
        }
        int winner = UnityEngine.Random.Range(0, n);
        bool same = true;
        for (int i = 0; i < n; i++) same &= !hidden[i] && stages[i] == stages[0];

        m_lottery.Value = true;
        m_lotteryRules = rules;
        if (n <= 1 || same) StartCoroutine(SwitchAndStart(stages[winner]));
        else LotteryRpc(players, stages, hidden, (byte)winner);
    }

    // 全員(ホストも)で抽選の演出を出す。ホストは終わったらステージを切り替えて試合を始める
    [Rpc(SendTo.Everyone)]
    void LotteryRpc(byte[] players, byte[] stages, bool[] hidden, byte winner)
    {
        var list = NetCharacterList.Instance;
        var cards = new List<NetStageLottery.Card>();
        for (int i = 0; i < players.Length && i < stages.Length && i < hidden.Length; i++)
        {
            var p = FindPlayer(players[i]);
            cards.Add(new NetStageLottery.Card
            {
                Label = p != null ? p.Label : $"{players[i] + 1}P",
                Color = p != null ? p.Color : Color.gray,
                Stage = list != null ? list.Stage(stages[i]) : null,
                Hidden = hidden[i],
            });
        }
        if (cards.Count == 0) return;
        int won = Mathf.Clamp(winner, 0, stages.Length - 1);
        Action done = null;
        if (IsServer) done = () => { if (this != null && IsSpawned) StartCoroutine(SwitchAndStart(stages[won])); };
        NetStageLottery.Play(cards, won, done);
    }

    // ホスト: 決まったステージに切り替え(全員のステージは NetStageSync が合わせる)、切り替え終わってから試合を始める
    IEnumerator SwitchAndStart(int stage)
    {
        var list = NetCharacterList.Instance;
        var switcher = FindAnyObjectByType<Nakagawa.StageSwitcher>(FindObjectsInactive.Include);
        var data = list != null ? list.Stage(stage) : null;
        int target = data != null && switcher != null ? switcher.IndexOf(data.id) : -1;
        if (target >= 0 && target != switcher.CurrentIndex)
        {
            switcher.SwitchTo(target);
            float limit = Time.unscaledTime + 5.0f;
            while (switcher.CurrentIndex != target && Time.unscaledTime < limit) yield return null;
            // キャラクターの出し直しが済むまで少し待つ
            yield return null;
            yield return null;
        }
        m_lottery.Value = false;
        // 抽選の間に人が抜けて、試合にならなくなった(出る人がいない・チーム戦で1チームだけ)なら、始めずに開始待ちに戻る
        bool anyone = false;
        foreach (var p in m_players.Values) if (p != null && p.InMatch) anyone = true;
        if (!anyone || NeedOtherTeam)
        {
            Debug.Log("[NetMatch] 抽選の間に人が抜けたので、試合を始めずに開始待ちに戻ります");
            yield break;
        }
        StartMatch(m_lotteryRules);
    }

    private void Update()
    {
        if (!IsSpawned || m_match == null) return;
        // 念のため: 読み終わりの知らせが来ないまま時間が過ぎたら、待たずに出す
        if (IsServer && m_waitingForLoad && Time.unscaledTime - m_waitStart > kLoadWaitLimit) SpawnConnectedPlayers();
        if (IsServer) ServerUpdateClock();
        else ClientUpdateClock();
        UpdateMatchView();
        StopDevTools();
        // 試合中に入ってきた人には「試合が始まった」が来ないので、BGM をここで鳴らし始める
        if (m_joinedLate && PlayerCount > 0)
        {
            m_joinedLate = false;
            if (!m_match.IsFinished && m_match.TryGetComponent<MatchAudio>(out var audio)) audio.StartBgmMidMatch();
        }
    }

    // 開発用のキーと表示を、試合中と、つなぐ画面から来たときは止める(ホスト・クライアントとも)。
    //  ・ローカルでは、セレクトから始めた試合(DarumaMatch.IsConfigured)なら中川さんのスクリプトが自分で止まるが、
    //    ネット対戦の試合は IsConfigured にならないので、ここで止める
    //  ・止めないと、ホストが矢印キーで動くたびに試合中のステージが切り替わる・出現位置の番号と生成エリアの床が試合中も見える。
    //    ステージの切り替えは、試合が終わったあとだとシーンを読み直してしまう
    void StopDevTools()
    {
        if (DevToolsAllowed) return;
        foreach (var b in m_devTools) if (b != null && b.enabled) NetSessionMenu.StopDevTool(b);
    }

    // 藤原さんの試合の表示(名札・残り時間・結果)を、試合が始まったら動かす
    void UpdateMatchView()
    {
        if (m_matchView == null) return;
        if (!m_matchView.enabled)
        {
            // 名札・残り時間を作らせる(試合中に入ってきた人の画面では、出ている人の分が届いてから)
            if (!IsStarted || PlayerCount == 0) return;
            m_matchView.enabled = true;
            m_hintLimit = Time.unscaledTime + 2.0f;
            return;
        }
        // 「Select：キャラクターセレクトに戻る」は、ネット対戦では使えないので消す(部品が動き始めたときに作られる)
        if (m_hintHidden || Time.unscaledTime > m_hintLimit) return;
        var hint = GameObject.Find("MatchDebugUI/Hint");
        if (hint == null) return;
        hint.SetActive(false);
        m_hintHidden = true;
    }

    //========================================
    // 接続した人
    //========================================

    void OnClientConnected(ulong clientId)
    {
        if (!IsServer || m_players.ContainsKey(clientId)) return;
        if (m_players.Count >= m_maxPlayers)
        {
            if (!m_turnedAway.Contains(clientId)) m_turnedAway.Add(clientId);
            Debug.LogWarning($"[NetMatch] 定員({m_maxPlayers}人)なので、クライアント {clientId} は見るだけになります(だれかが抜けたら入れます)");
            return;
        }
        if (m_playerPrefab == null)
        {
            Debug.LogError("[NetMatch] Player Prefab(NetPlayer)が未設定です");
            return;
        }

        NetworkObject obj = Instantiate(m_playerPrefab);
        var player = obj.GetComponent<NetMatchPlayer>();
        player.Index = FreeIndex();
        m_players[clientId] = player;
        obj.SpawnAsPlayerObject(clientId, true);
    }

    // 全員の読み込みを待っている間(接続画面・リザルトから一緒に移ってきたとき)
    bool m_waitingForLoad;
    float m_waitStart;
    // これ以上待っても読み終わらない人がいたら、待たずに出す(秒)
    const float kLoadWaitLimit = 20.0f;

    // 全員がこのシーンを読み終えた(読み込みが時間切れになった人がいても来る)
    void OnAllLoaded(string sceneName, UnityEngine.SceneManagement.LoadSceneMode mode, List<ulong> completed, List<ulong> timedOut)
    {
        if (!m_waitingForLoad || sceneName != gameObject.scene.name) return;
        SpawnConnectedPlayers();
    }

    // つながっている人(ホストも)の1人分をまとめて出す
    void SpawnConnectedPlayers()
    {
        m_waitingForLoad = false;
        foreach (var id in NetworkManager.ConnectedClientsIds) OnClientConnected(id);
    }

    // 1人分(NetPlayer)は NGO が消し、そのとき NetMatchPlayer が試合から外す
    void OnClientDisconnected(ulong clientId)
    {
        bool left = m_players.Remove(clientId);
        m_turnedAway.Remove(clientId);
        // 席が空いたら、定員で見るだけだった人を入れる
        if (left && m_turnedAway.Count > 0 && IsServer && isActiveAndEnabled && !NetworkManager.ShutdownInProgress) StartCoroutine(SeatTurnedAway());
    }

    IEnumerator SeatTurnedAway()
    {
        // 抜けた人の片付け(NetPlayer・体)が済んでから
        yield return null;
        yield return null;
        while (m_turnedAway.Count > 0 && m_players.Count < m_maxPlayers)
        {
            if (!IsSpawned || NetworkManager == null || !NetworkManager.IsListening || NetworkManager.ShutdownInProgress) yield break;
            // シーンを移っている間は出さない(移った先の NetMatch が、つながっている人をまとめて出す)
            if (m_waitingForLoad || NetSceneFlow.IsBusy) yield break;
            ulong id = m_turnedAway[0];
            m_turnedAway.RemoveAt(0);
            bool connected = false;
            foreach (var c in NetworkManager.ConnectedClientsIds) if (c == id) connected = true;
            if (connected) OnClientConnected(id);
        }
    }

    // 空いている一番小さい番号(抜けた人の番号は次に来た人が使う)
    int FreeIndex()
    {
        for (int i = 0; ; i++)
        {
            bool used = false;
            foreach (var p in m_players.Values) if (p != null && p.Index == i) used = true;
            if (!used) return i;
        }
    }

    //========================================
    // ルール・時間
    //========================================

    void OnRulesChanged(RulesData prev, RulesData next) => ApplyRules(ToRules(next));

    void ServerUpdateClock()
    {
        var c = new ClockData
        {
            Started = !m_match.IsNetWaiting,
            Elapsed = Step(m_match.Elapsed),
            CountdownLeft = Step(m_match.CountdownLeft),
            CountdownLength = m_match.CountdownLength,
        };
        if (!m_clock.Value.Equals(c)) m_clock.Value = c;

        // ギミックの時刻の始まり: いまの共有の時刻から試合の経過時間を引いたもの(カウントダウン中は、終わる予定の時刻)。
        // 撃墜のスローの間は経過時間がゆっくり進む分だけ後ろへずれるので、ギミックも全員の画面で一緒に遅くなる
        if (m_match.IsNetWaiting || m_match.IsFinished) return;
        double start = NetworkManager.ServerTime.Time + m_match.CountdownLeft - m_match.Elapsed;
        Nakagawa.GimmickClock.NetStartTime = start;
        if (Math.Abs(start - m_gimmickStart.Value) > kGimmickStartStep) m_gimmickStart.Value = start;
    }

    static float Step(float t) => Mathf.Ceil(t / kClockStep) * kClockStep;

    // 届いた時間の間は自分で進め、大きくずれたら合わせる(届くのはとびとびなので、そのまま使うとカウントダウンがカクつく)
    void ClientUpdateClock()
    {
        var c = m_clock.Value;
        float dt = Time.deltaTime;
        if (m_countdown > 0.0f) m_countdown = Mathf.Max(0.0f, m_countdown - dt);
        else if (c.Started && !m_match.IsFinished) m_elapsed += dt;
        if (Mathf.Abs(c.CountdownLeft - m_countdown) > kClockSnap) m_countdown = c.CountdownLeft;
        // 終わったあとは、ホストの最後の時刻にぴったり合わせる(前は、時間切れでも参加側だけ「0:01」のまま止まることがあった)
        if (m_match.IsFinished || Mathf.Abs(c.Elapsed - m_elapsed) > kClockSnap) m_elapsed = c.Elapsed;
        m_match.NetClientSetClock(c.Started, m_elapsed, m_countdown, c.CountdownLength);
        Nakagawa.GimmickClock.NetStartTime = m_gimmickStart.Value;

        // 試合が始まった(やり直しを含む): ホストと同じく、ギミックを最初の状態に戻す
        bool begun = c.Started && (!m_lastStarted || c.CountdownLeft > m_lastCountdown + 0.5f);
        m_lastStarted = c.Started;
        m_lastCountdown = c.CountdownLeft;
        if (begun) ResetStage();
    }

    public static RulesData FromRules(MatchSetup.MatchRules r) => new RulesData
    {
        Mode = (byte)r.mode,
        Stocks = (byte)Mathf.Clamp(r.stocks, 1, 99),
        StockTime = r.stockTimeLimit,
        TimeLength = r.timeLength,
        GhostTime = r.ghostTimeLimit,
        Teams = r.teams,
    };

    static MatchSetup.MatchRules ToRules(RulesData d) => new MatchSetup.MatchRules
    {
        mode = (MatchSetup.MatchMode)d.Mode,
        stocks = Mathf.Max(1, (int)d.Stocks),
        stockTimeLimit = d.StockTime,
        timeLength = d.TimeLength > 0.0f ? d.TimeLength : 120.0f,
        ghostTimeLimit = d.GhostTime,
        teams = d.Teams,
    };

    //========================================
    // 試合の始まり・終わり・お知らせ(ホスト → クライアント)
    //========================================

    void OnStarted() => StartedRpc();

    [Rpc(SendTo.NotServer)]
    void StartedRpc()
    {
        if (m_match != null) m_match.NetClientStarted();
    }

    void OnFinished(DarumaMatch.MatchResult result)
    {
        int n = result.Ranking.Count;
        var order = new byte[n];
        var ranks = new byte[n];
        // 積み木の色(リザルトのタワーに使う。クライアントは積み木を持っていないのでホストのものを送る)
        var counts = new byte[n];
        var colors = new List<byte>();
        for (int i = 0; i < n; i++)
        {
            var p = result.Ranking[i];
            order[i] = (byte)p.Index;
            ranks[i] = (byte)p.Rank;
            var stack = p.Stack;
            int count = stack != null ? Mathf.Min(stack.Count, byte.MaxValue) : 0;
            counts[i] = (byte)count;
            for (int b = 0; b < count; b++)
            {
                // 終わる瞬間に割れて消えた積み木があっても、数は合わせておく
                var block = stack.Get(b);
                colors.Add(block != null ? (byte)block.Color : (byte)0);
            }
        }
        FinishedRpc((byte)result.Reason, result.Winner != null ? (sbyte)result.Winner.Index : (sbyte)-1, order, ranks, counts, colors.ToArray(),
                    result.IsTeamBattle, (sbyte)result.WinnerTeam);

        // DarumaMatch が自分でシーンを読み直さないようにする(リザルト画面が元に戻す)
        StopAutoReturn();
        // 先にリザルトへ移る予約をしておく(結果を写すところで何かあっても、全員が試合のシーンに取り残されないように)
        StartCoroutine(GoToResult(FindAnyObjectByType<Nakagawa.StageSwitcher>()));
        ResultData.Capture(result, m_match.Mode);
        NetResultFlow.HasNetResult = true;
    }

    void StopAutoReturn()
    {
        DarumaMatch.AutoReturnToSelect = false;
        m_stoppedAutoReturn = true;
    }

    [Rpc(SendTo.NotServer)]
    void FinishedRpc(byte reason, sbyte winner, byte[] order, byte[] ranks, byte[] counts, byte[] colors, bool teamBattle, sbyte winnerTeam)
    {
        if (m_match == null) return;
        // チーム戦: 勝ったチーム(リザルトの「〇チーム の勝ち」)。一人ひとりのチームは NetMatchPlayer が Entry.team に入れてある
        var result = new DarumaMatch.MatchResult { Reason = (DarumaMatch.FinishReason)reason, IsTeamBattle = teamBattle, WinnerTeam = winnerTeam };
        var blockColors = new Dictionary<MatchPlayer, List<Color>>();
        int next = 0;
        for (int i = 0; i < order.Length; i++)
        {
            var list = new List<Color>();
            for (int b = 0; b < counts[i] && next < colors.Length; b++) list.Add(TumikiColorUtil.ToUnityColor((TumikiColor)colors[next++]));
            var p = FindPlayer(order[i]);
            if (p == null) continue;
            p.Rank = ranks[i];
            result.Ranking.Add(p);
            blockColors[p] = list;
            if (order[i] == winner) result.Winner = p;
        }
        m_match.NetClientFinish(result);

        // ResultData.Ranking は result.Ranking と同じ順(null は入らない)
        ResultData.Capture(result, m_match.Mode);
        for (int i = 0; i < result.Ranking.Count && i < ResultData.Ranking.Count; i++)
        {
            ResultData.Ranking[i].blockColors.Clear();
            ResultData.Ranking[i].blockColors.AddRange(blockColors[result.Ranking[i]]);
        }
        NetResultFlow.HasNetResult = true;
        StopAutoReturn();
    }

    // ホスト: 「しあい しゅうりょう！」を見せてから、全員でリザルト画面へ(MatchResultRelay と同じ待ち時間)
    // ネット対戦では MatchSettings の「リザルト(表彰)」を使わない設定でも、リザルト画面を通って戻る(その場でやり直す作りはない)
    IEnumerator GoToResult(Nakagawa.StageSwitcher switcher)
    {
        var settings = MatchSettings.Instance;
        yield return new WaitForSecondsRealtime(settings != null ? settings.resultSceneDelay : 2.0f);
        // 戻ってきたら同じステージから始める(クライアントはホストのステージに合わせる)
        if (switcher != null && switcher.Current != null && switcher.Current.Info != null) Nakagawa.StageSwitcher.RequestStage(switcher.Current.Info.Id);
        NetSceneFlow.Load(settings != null ? settings.ResultSceneFor(m_match.Mode) : "ResultTowerScene");
    }

    void OnKnocked(MatchPlayer victim, MatchPlayer attacker) => Send(DarumaMatch.NetEvent.Knocked, victim, attacker);
    void OnKO(MatchPlayer victim, MatchPlayer attacker) => Send(DarumaMatch.NetEvent.KO, victim, attacker);
    void OnRespawnAppearing(MatchPlayer p, Vector3 pos, float seconds) => Send(DarumaMatch.NetEvent.RespawnAppearing, p, null, pos, seconds);
    void OnRespawned(MatchPlayer p) => Send(DarumaMatch.NetEvent.Respawned, p, null);
    void OnOut(MatchPlayer p) => Send(DarumaMatch.NetEvent.Out, p, null);
    void OnScored(MatchPlayer p, int points, DarumaMatch.ScoreReason reason) => Send(DarumaMatch.NetEvent.Scored, p, null, default, 0.0f, points, reason);

    void Send(DarumaMatch.NetEvent e, MatchPlayer a, MatchPlayer b, Vector3 pos = default, float seconds = 0.0f, int points = 0, DarumaMatch.ScoreReason reason = default)
    {
        EventRpc((byte)e, IndexOf(a), IndexOf(b), pos, seconds, points, (byte)reason);
    }

    static sbyte IndexOf(MatchPlayer p) => p != null ? (sbyte)p.Index : (sbyte)-1;

    // 幽霊の復活で、魂が出現ポイントへ飛ぶ演出(中平さんの GhostReviveSoulEffect。ホストの画面には DarumaMatch が出す)
    void OnReviveTraveling(MatchPlayer p, Vector3 from, Vector3 pos, float seconds) => ReviveTravelRpc(from, pos, seconds);

    [Rpc(SendTo.NotServer)]
    void ReviveTravelRpc(Vector3 from, Vector3 pos, float seconds) => GhostReviveSoulEffect.Play(NetworkDarumaGhost.AppearParams, from, pos, seconds);

    [Rpc(SendTo.NotServer)]
    void EventRpc(byte e, sbyte a, sbyte b, Vector3 pos, float seconds, int points, byte reason)
    {
        if (m_match == null) return;
        var pa = FindPlayer(a);
        if (pa == null) return;
        m_match.NetClientRaise((DarumaMatch.NetEvent)e, pa, FindPlayer(b), pos, seconds, points, (DarumaMatch.ScoreReason)reason);
    }

    MatchPlayer FindPlayer(int index)
    {
        if (index < 0 || m_match == null) return null;
        foreach (var p in m_match.Players) if (p != null && p.Index == index) return p;
        return null;
    }
}
