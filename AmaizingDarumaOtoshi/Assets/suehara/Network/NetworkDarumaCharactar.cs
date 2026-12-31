using System.Reflection;
using Nakahira;
using Unity.Netcode;
using UnityEngine;

// ネットワーク対応のキャラクターに付ける。
// 物理・当たり判定・ルールはホストだけで動かし、クライアントは表示専用にする。
// (クライアントでも動いたままだと、奈落判定の Eliminate → Destroy などがクライアント側で勝手に走るため)
//  ・頭(本体)の高さ: 積み木の段数をホストから受け取り、クライアントで DarumaStack と同じように頭を上下させる
//    (積み木そのものは NetworkTumiki が位置を同期する)
//  ・ハンマーの振りの見た目は NetworkHammerView が見せる
//  ・操作はキャラクターではなく1人分(NetPlayer)の NetworkCommandSource が送り、DarumaMatch がつなぐ
//  ・無敵の残り時間: ホストから受け取り、クライアントでも同じように点滅させる(必殺技の見た目も IsInvincible を読む)
//  ・必殺技ゲージ(Yurube.SpecialGauge): ホストの溜まり具合(最大に対する割合)を受け取る。クライアントでは自分で溜めない(SpecialGauge.NetDriven)
//    (2026-11-12 中平: ゲージが小数のポイント・キャラごとの最大になったので、割合を 0〜254・満タン 255 で送る形にした。末原さん了承済み)
//  ・ダッシュのスタミナ(2026-12-12): ホストの残り(0〜127)とスタミナ切れを受け取り、足元のゲージ(DashStaminaGauge)を同じように出す。
//    ブリンクの軌跡(DashBlinkEffect)も、ホストでブリンクしたらクライアントで出す
//  ・体の見た目の動き(DarumaMotion。2026-12-12): クライアントでは DarumaCharacter が止まっていて計算できないので、
//    ホストの頭のずれ・傾きと、ハンマーの支点のずれを受け取って、頭とハンマーを同じように揺らす
//    (積み木の段はホストで揺れた位置が NetworkTransform でそのまま届く)
public class NetworkDarumaCharacter : NetworkBehaviour
{
    const BindingFlags kPrivate = BindingFlags.NonPublic | BindingFlags.Instance;
    // 無敵の残り時間は、これ以上ずれたら送り直す(間はクライアントが自分で減らす)
    const float kInvincibleResend = 0.25f;
    // 必殺技ゲージの割合の送り方: 0〜kGaugeSteps(途中)、kGaugeFull(満タン)
    const int kGaugeSteps = 254;
    const byte kGaugeFull = 255;
    // スタミナの送り方: 下の7ビットが残り(0〜kStaminaSteps)、一番上のビットがスタミナ切れ
    const int kStaminaSteps = 127;
    const byte kStaminaExhausted = 128;
    // 体の見た目の動きは、これ以上変わったら送る(m・度)
    const float kPoseMoveResend = 0.003f;
    const float kPoseAngleResend = 0.3f;
    // 届いた揺れになめらかに寄せる速さ(1/秒。ホストの刻みは 60Hz なので、少しだけならす)
    const float kPoseFollow = 30.0f;

    // 体の見た目の動き(頭のずれ・傾き、ハンマーの支点のずれ。どれも体のローカル座標)
    public struct MotionPose : INetworkSerializable, System.IEquatable<MotionPose>
    {
        public Vector3 Head;
        public Quaternion Tilt;
        public Vector3 Hammer;

        public void NetworkSerialize<T>(BufferSerializer<T> s) where T : IReaderWriter
        {
            s.SerializeValue(ref Head);
            s.SerializeValue(ref Tilt);
            s.SerializeValue(ref Hammer);
        }

        public bool Equals(MotionPose o) => Head == o.Head && Tilt == o.Tilt && Hammer == o.Hammer;
    }

    // クライアント: ハンマーの支点に足す揺れ(DarumaHammer.BodyMotion。ホストから届いたずれをそのまま返す)
    sealed class ClientHammerMotion : IDarumaBodyMotion
    {
        public Vector3 Offset;
        public Vector3 GetOffset(float height) => Offset;
        public Quaternion GetTilt(float height) => Quaternion.identity;
    }

    readonly NetworkVariable<byte> m_stackCount = new NetworkVariable<byte>();
    readonly NetworkVariable<float> m_invincible = new NetworkVariable<float>();
    readonly NetworkVariable<byte> m_gauge = new NetworkVariable<byte>();
    readonly NetworkVariable<byte> m_stamina = new NetworkVariable<byte>(kStaminaSteps);
    readonly NetworkVariable<MotionPose> m_pose = new NetworkVariable<MotionPose>(new MotionPose { Tilt = Quaternion.identity });
    // 積んでいる積み木の色ごとの数(4ビットずつ。赤・青・緑・黄)。パッシブの見た目が読む(あおだるの風など。Yurube.SpecialNet.CountColor)
    readonly NetworkVariable<ushort> m_colors = new NetworkVariable<ushort>();
    static readonly TumikiColor[] kColors = { TumikiColor.Red, TumikiColor.Blue, TumikiColor.Green, TumikiColor.Yellow };

    DarumaCharacter m_character;
    DarumaStack m_stack;
    Transform m_head;
    float m_fallSpeed = 8.0f;

    Yurube.SpecialGauge m_specialGauge;
    FieldInfo m_invincibleField;
    float m_blinkInterval = 0.1f;
    float m_invincibleLeft;     // クライアント: 無敵の残り(届いた値から自分で減らす)
    bool m_blinking;
    // クライアント: 点滅のいま見えているほうか(点滅していなければいつも true)。積まれている積み木(NetworkTumiki)が合わせる
    public bool IsBlinkVisible { get; private set; } = true;

    // ホスト: 体の見た目の動き
    DarumaMotion m_motion;
    // クライアント: スタミナのゲージ・届いた値
    DashStaminaGauge m_staminaGauge;
    float m_staminaRatio = 1.0f;
    bool m_staminaExhausted;
    // クライアント: 頭とハンマーの揺れ
    ClientHammerMotion m_hammerMotion;
    Vector3 m_headRest, m_headWritten, m_headOffset;
    Quaternion m_headRotRest = Quaternion.identity, m_headRotWritten = Quaternion.identity, m_headTilt = Quaternion.identity;
    bool m_headKnown;

    public override void OnNetworkSpawn()
    {
        m_character = GetComponent<DarumaCharacter>();
        m_stack = GetComponentInChildren<DarumaStack>(true);
        m_specialGauge = GetComponent<Yurube.SpecialGauge>();
        m_invincibleField = typeof(DarumaCharacter).GetField("m_invincibleTimer", kPrivate);

        if (IsServer)
        {
            m_motion = GetComponent<DarumaMotion>();
            DarumaCharacter.AnyBlinked += OnBlinked;
            return;
        }

        // クライアントのゲージは自分で溜めず、ホストの値を受け取るだけ
        if (m_specialGauge != null) m_specialGauge.NetDriven = true;

        // ハンマーの支点の揺れは、ホストから届いたずれで動かす(DarumaMotion はクライアントでは計算しない)
        m_hammerMotion = new ClientHammerMotion();
        if (m_character != null && m_character.Hammer != null) m_character.Hammer.BodyMotion = m_hammerMotion;

        if (m_character != null)
        {
            var blink = typeof(DarumaCharacter).GetField("m_blinkInterval", kPrivate);
            if (blink != null) m_blinkInterval = Mathf.Max(0.01f, (float)blink.GetValue(m_character));
            m_character.enabled = false;
        }
        m_invincibleLeft = m_invincible.Value;
        m_invincible.OnValueChanged += (_, v) => m_invincibleLeft = v;

        // 積み木を持っていないので、DarumaStack の代わりにここで頭の高さを動かす
        if (m_stack != null)
        {
            m_head = typeof(DarumaStack).GetField("m_head", kPrivate)?.GetValue(m_stack) as Transform;
            var speed = typeof(DarumaStack).GetField("m_fallSpeed", kPrivate);
            if (speed != null) m_fallSpeed = (float)speed.GetValue(m_stack);
            m_stack.enabled = false;
        }
        // Rigidbody を動かさない設定(Kinematic)は NetworkRigidbody が行う
    }

    public override void OnNetworkDespawn()
    {
        DarumaCharacter.AnyBlinked -= OnBlinked;
        if (m_staminaGauge != null) Destroy(m_staminaGauge.gameObject);
    }

    public override void OnDestroy()
    {
        DarumaCharacter.AnyBlinked -= OnBlinked;
        base.OnDestroy();
    }

    // ホスト: このキャラクターがブリンクしたら、クライアントにも軌跡を出す
    void OnBlinked(DarumaCharacter character, Vector3 from, Vector3 to)
    {
        if (!IsSpawned || character != m_character) return;
        float height = m_character.Body is CapsuleCollider capsule ? capsule.height : 1.0f;
        BlinkRpc(from, to, height);
    }

    [Rpc(SendTo.NotServer)]
    void BlinkRpc(Vector3 from, Vector3 to, float height)
    {
        DashBlinkEffect.Play(from, to, height);
    }

    private void Update()
    {
        if (!IsSpawned || IsServer) return;
        ClientUpdateInvincible();
        ClientUpdateGauge();
        ClientUpdateStamina();
    }

    // クライアント: スタミナの値を読み、初めて減ったときに足元のゲージを作る(DarumaCharacter.UpdateDash と同じ)
    void ClientUpdateStamina()
    {
        byte v = m_stamina.Value;
        m_staminaRatio = Mathf.Clamp01((v & kStaminaSteps) / (float)kStaminaSteps);
        m_staminaExhausted = (v & kStaminaExhausted) != 0;
        if (m_staminaGauge == null && m_character != null && m_staminaRatio < 1.0f)
            m_staminaGauge = DashStaminaGauge.Create(m_character, () => m_staminaRatio, () => m_staminaExhausted);
    }

    private void LateUpdate()
    {
        if (!IsSpawned) return;
        if (IsServer)
        {
            ServerSend();
            return;
        }
        ClientLateUpdate();
    }

    void ServerSend()
    {
        if (m_stack != null && m_stackCount.Value != (byte)m_stack.Count) m_stackCount.Value = (byte)m_stack.Count;

        if (m_character != null && m_invincibleField != null)
        {
            float left = Mathf.Max(0.0f, (float)m_invincibleField.GetValue(m_character));
            float sent = m_invincible.Value;
            // 始まり・終わりはすぐ、間は大きくずれたときだけ送る
            if ((left > 0.0f) != (sent > 0.0f) || Mathf.Abs(left - sent) > kInvincibleResend) m_invincible.Value = left;
        }

        if (m_specialGauge != null)
        {
            byte gauge = m_specialGauge.IsFull ? kGaugeFull
                : (byte)Mathf.Min(kGaugeSteps, Mathf.FloorToInt(m_specialGauge.Normalized * kGaugeSteps));
            if (m_gauge.Value != gauge) m_gauge.Value = gauge;
        }

        if (m_stack != null)
        {
            int packed = 0;
            for (int i = 0; i < kColors.Length; i++) packed |= Mathf.Min(m_stack.CountColor(kColors[i]), 15) << (i * 4);
            if (m_colors.Value != (ushort)packed) m_colors.Value = (ushort)packed;
        }

        // ダッシュのスタミナ
        if (m_character != null)
        {
            int stamina = Mathf.Clamp(Mathf.RoundToInt(m_character.StaminaRatio * kStaminaSteps), 0, kStaminaSteps);
            if (m_character.IsStaminaExhausted) stamina |= kStaminaExhausted;
            if (m_stamina.Value != (byte)stamina) m_stamina.Value = (byte)stamina;
        }

        // 体の見た目の動き(頭の高さでのずれ・傾き、ハンマーの支点の高さでのずれ)
        if (m_motion != null && m_stack != null)
        {
            float headY = m_stack.Count * TumikiBlock.kHeight + m_stack.HeadRadius;
            var hammer = m_character != null ? m_character.Hammer : null;
            float hammerY = hammer != null ? hammer.transform.localPosition.y : headY;
            var pose = new MotionPose { Head = m_motion.GetOffset(headY), Tilt = m_motion.GetTilt(headY), Hammer = m_motion.GetOffset(hammerY) };
            var sent = m_pose.Value;
            if ((pose.Head - sent.Head).sqrMagnitude > kPoseMoveResend * kPoseMoveResend
                || (pose.Hammer - sent.Hammer).sqrMagnitude > kPoseMoveResend * kPoseMoveResend
                || Quaternion.Angle(pose.Tilt, sent.Tilt) > kPoseAngleResend
                || (pose.Head == Vector3.zero) != (sent.Head == Vector3.zero))
            {
                m_pose.Value = pose;
            }
        }
    }

    // クライアント: ホストのキャラクターが積んでいるその色の積み木の数
    public int ColorCount(TumikiColor color)
    {
        int i = System.Array.IndexOf(kColors, color);
        return i < 0 ? 0 : (m_colors.Value >> (i * 4)) & 15;
    }

    // DarumaCharacter.UpdateInvincible と同じ: 残り時間を減らし、その間は点滅する
    void ClientUpdateInvincible()
    {
        if (m_character == null) return;
        if (m_invincibleLeft <= 0.0f)
        {
            if (m_blinking)
            {
                // 終わったら表示を戻す
                m_blinking = false;
                IsBlinkVisible = true;
                m_character.SetInvincible(0.0f);
                foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = true;
            }
            return;
        }
        m_invincibleLeft = Mathf.Max(0.0f, m_invincibleLeft - Time.deltaTime);
        m_character.SetInvincible(m_invincibleLeft);
        m_blinking = true;
        bool visible = m_invincibleLeft <= 0.0f || Mathf.FloorToInt(m_invincibleLeft / m_blinkInterval) % 2 == 0;
        IsBlinkVisible = visible;
        foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = visible;
    }

    void ClientUpdateGauge()
    {
        if (m_specialGauge == null) return;
        byte v = m_gauge.Value;
        m_specialGauge.NetSetNormalized(v >= kGaugeFull ? 1.0f : (float)v / kGaugeSteps);
    }

    // DarumaStack.LateUpdate の頭の部分と同じ動き(本来の位置を段数へ寄せ、ホストから届いた揺れ・傾きを足して置く)
    void ClientLateUpdate()
    {
        if (m_stack == null) return;
        // 名札・HUD が読むタワーの高さ(DarumaStack.Height)も、届いた段数で出す
        m_stack.NetCount = m_stackCount.Value;

        // 届いた揺れになめらかに寄せる(ハンマーの支点も同じ)
        var pose = m_pose.Value;
        float k = 1.0f - Mathf.Exp(-kPoseFollow * Time.deltaTime);
        m_headOffset = Vector3.Lerp(m_headOffset, pose.Head, k);
        m_headTilt = Quaternion.Slerp(m_headTilt, pose.Tilt.normalized, k);
        if (m_hammerMotion != null) m_hammerMotion.Offset = Vector3.Lerp(m_hammerMotion.Offset, pose.Hammer, k);

        if (m_head == null) return;
        Vector3 target = new Vector3(0.0f, m_stackCount.Value * TumikiBlock.kHeight + m_stack.HeadRadius, 0.0f);
        // 外から位置・回転を変えられていたら(頭のモデルの差し替えなど)、そこを本来の位置・回転として続ける
        Vector3 current = m_head.localPosition;
        if (!m_headKnown || current != m_headWritten) m_headRest = current - (m_headKnown ? m_headOffset : Vector3.zero);
        Quaternion currentRotation = m_head.localRotation;
        if (!m_headKnown || currentRotation != m_headRotWritten) m_headRotRest = Quaternion.Inverse(m_headKnown ? m_headTilt : Quaternion.identity) * currentRotation;
        m_headKnown = true;

        m_headRest = Vector3.MoveTowards(m_headRest, target, m_fallSpeed * Time.deltaTime);
        m_head.localPosition = m_headRest + m_headOffset;
        m_head.localRotation = m_headTilt * m_headRotRest;
        m_headWritten = m_head.localPosition;
        m_headRotWritten = m_head.localRotation;
    }
}
