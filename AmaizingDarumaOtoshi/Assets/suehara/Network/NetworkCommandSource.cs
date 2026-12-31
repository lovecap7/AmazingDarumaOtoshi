using UnityEngine;
using Nakahira;
using Unity.Netcode;

// 持ち主の端末で入力を読み、ホストへ送る。ホストでは IDarumaCommandSource として DarumaCharacter に読まれる。
// DarumaCharacter と同じ GameObject(プレハブ)に付けておくと、DarumaCharacter.Awake が自動でこれを操作の供給元にする。
// 操作はキーボードとゲームパッドの両方(NetPadKeyboardInput)。
// 必殺技ボタン・行動ボタン(だるきんぐの詠唱の確定)も一緒に送り、ホストの必殺技(Yurube.SpecialInput)が ConsumeSpecial / ConsumeAnyAction で読む
// ダッシュ(押している間)・ブリンク(2回押し)も送る(2026-12-12)。人の操作なので、ジャンプもローカルと同じくスタミナを使う(IStaminaCommandSource)
public class NetworkCommandSource : NetworkBehaviour, IDarumaCommandSource, IStaminaCommandSource
{
    // 届いたボタンを「押した」とみなすフレーム数(届いたフレームの Update で読まれなかったときのため。長いと前の押下で次の操作が出てしまう)
    // (ローカルは押したフレームだけ。操作できない間(カウントダウン・復活待ち・必殺技の途中)に押したボタンは、
    //  あとで読まれても出ないようにする。前は残っていて、試合が始まった瞬間に全員が跳んだり振ったりした)
    const int kPressFrames = 2;

    // 送るボタン(1バイトにまとめる)
    const byte kJump = 1, kSweep = 2, kShot = 4, kDash = 8, kBlink = 16, kSpecial = 32, kAnyAction = 64, kAnyActionExceptDash = 128;

    NetPadKeyboardInput m_local;    // 持ち主側の実入力
    DarumaCommand m_received;       // ホスト側:最後に届いた命令
    Vector2 m_lastSent;
    bool m_lastDash;

    // ホスト側: 届いた必殺技ボタン・行動ボタン(届いたフレーム)
    bool m_special, m_anyAction, m_anyActionExceptDash;
    int m_specialFrame, m_anyActionFrame, m_anyActionExceptDashFrame;
    // ホスト側: 届いたジャンプ・薙ぎ払い・ショット・ブリンク(m_received に入れたフレーム)
    int m_jumpFrame, m_sweepFrame, m_shotFrame, m_blinkFrame;

    // ラグの計測(クライアントだけ。エディターと Development Build): 止まっている状態からスティックを倒して、自分のキャラが動き出すまでの時間を Console に出す
    public static bool LogLag = true;
    const float kLagMoveDistance = 0.05f;   // これだけ動いたら「動き出した」とみなす(m)
    const float kLagTimeout = 1.0f;         // これを過ぎても動かなければ計り直す(壁に向かって倒したときなど)
    float m_lagStart = -1.0f;
    Vector3 m_lagFrom, m_lastBodyPos;
    bool m_wasIdle;

    public override void OnNetworkSpawn()
    {
        // 持ち主の端末だけ、実際の入力を読む部品を付ける
        // (DarumaCharacter は Awake で供給元を決め済みなので、ここで足しても取り違えない)
        if (IsOwner) m_local = gameObject.AddComponent<NetPadKeyboardInput>();
    }

    void Update()
    {
        if (!IsOwner || m_local == null) return;

        DarumaCommand c = m_local.ReadCommand();
        byte buttons = 0;
        if (c.Jump) buttons |= kJump;
        if (c.Sweep) buttons |= kSweep;
        if (c.Shot) buttons |= kShot;
        if (c.Dash) buttons |= kDash;
        if (c.Blink) buttons |= kBlink;
        if (m_local.ReadSpecialPressed()) buttons |= kSpecial;
        if (m_local.ReadAnyActionPressed()) buttons |= kAnyAction;
        if (m_local.ReadAnyActionExceptDashPressed()) buttons |= kAnyActionExceptDash;
        // 移動・ダッシュ(押している間)は変化したときだけ送る。ほかのボタンは「押したフレーム」の入力なので、押したらすぐ送る
        if (c.Move != m_lastSent || c.Dash != m_lastDash || (buttons & ~kDash) != 0)
        {
            m_lastSent = c.Move;
            m_lastDash = c.Dash;
            SubmitRpc(c.Move, buttons);
        }
        if (LogLag && !IsServer && Debug.isDebugBuild) ProbeLag(c.Move);
    }

    // クライアント: スティックを倒した時刻と、自分のキャラが動き出した時刻の差を出す
    void ProbeLag(Vector2 move)
    {
        var mp = GetComponent<MatchPlayer>();
        var body = mp != null && mp.Character != null ? mp.Character.transform : null;
        if (body == null)
        {
            m_lagStart = -1.0f;
            return;
        }
        Vector3 pos = body.position;
        Vector3 step = pos - m_lastBodyPos;
        step.y = 0.0f;
        m_lastBodyPos = pos;

        if (m_lagStart < 0.0f)
        {
            // スティックを離していて、キャラも止まっていたところから倒したときだけ計る
            if (m_wasIdle && move.sqrMagnitude > 0.25f && step.sqrMagnitude < 0.0001f)
            {
                m_lagStart = Time.realtimeSinceStartup;
                m_lagFrom = pos;
            }
        }
        else
        {
            Vector3 d = pos - m_lagFrom;
            d.y = 0.0f;
            float elapsed = Time.realtimeSinceStartup - m_lagStart;
            if (d.magnitude >= kLagMoveDistance)
            {
                Debug.Log($"[ラグ計測] スティックを倒してから自分のキャラが動き出すまで {elapsed * 1000.0f:0} ms" +
                          $"(往復 {NetworkManager.NetworkConfig.NetworkTransport.GetCurrentRtt(NetworkManager.ServerClientId)} ms)");
                m_lagStart = -1.0f;
            }
            else if (elapsed > kLagTimeout) m_lagStart = -1.0f;
        }
        m_wasIdle = move.sqrMagnitude < 0.01f;
    }

    [Rpc(SendTo.Server)]
    void SubmitRpc(Vector2 move, byte buttons)
    {
        m_received.Move = move;
        // ダッシュは押している間の状態なので、そのまま入れる
        m_received.Dash = (buttons & kDash) != 0;
        // ボタンは読まれるまで溜めておく(取りこぼし防止。kPressFrames を過ぎたら捨てる)
        Press(ref m_received.Jump, ref m_jumpFrame, buttons, kJump);
        Press(ref m_received.Sweep, ref m_sweepFrame, buttons, kSweep);
        Press(ref m_received.Shot, ref m_shotFrame, buttons, kShot);
        Press(ref m_received.Blink, ref m_blinkFrame, buttons, kBlink);
        if ((buttons & kSpecial) != 0)
        {
            m_special = true;
            m_specialFrame = Time.frameCount;
        }
        if ((buttons & kAnyAction) != 0)
        {
            m_anyAction = true;
            m_anyActionFrame = Time.frameCount;
        }
        if ((buttons & kAnyActionExceptDash) != 0)
        {
            m_anyActionExceptDash = true;
            m_anyActionExceptDashFrame = Time.frameCount;
        }
    }

    static void Press(ref bool flag, ref int frame, byte buttons, byte button)
    {
        if ((buttons & button) == 0) return;
        flag = true;
        frame = Time.frameCount;
    }

    // ホストの DarumaCharacter が毎フレーム読む。ボタンは1回読んだら消す(ダッシュは押している間なので残す)
    public DarumaCommand ReadCommand()
    {
        DarumaCommand c = m_received;
        c.Jump = Consume(ref m_received.Jump, m_jumpFrame);
        c.Sweep = Consume(ref m_received.Sweep, m_sweepFrame);
        c.Shot = Consume(ref m_received.Shot, m_shotFrame);
        c.Blink = Consume(ref m_received.Blink, m_blinkFrame);
        return c;
    }

    // ホスト: 必殺技ボタンが押されたか(読んだら消える。届いてから kPressFrames を過ぎたものは押していないことにする)
    public bool ConsumeSpecial() => Consume(ref m_special, m_specialFrame);

    // ホスト: 何かの行動ボタンが押されたか
    public bool ConsumeAnyAction() => Consume(ref m_anyAction, m_anyActionFrame);

    // ホスト: ダッシュ以外の行動ボタンが押されたか(みだるの分身三角形)
    public bool ConsumeAnyActionExceptDash() => Consume(ref m_anyActionExceptDash, m_anyActionExceptDashFrame);

    static bool Consume(ref bool flag, int frame)
    {
        if (!flag) return false;
        flag = false;
        return Time.frameCount - frame <= kPressFrames;
    }
}
