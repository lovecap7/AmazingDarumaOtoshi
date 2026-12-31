using System.Reflection;
using Nakahira;
using Unity.Netcode;
using UnityEngine;

// ネット対戦用の積み木。ホストだけが物理とルールを動かし、クライアントは位置の見た目だけを受け取る。
// 積まれている積み木も NetworkTransform がワールド座標で同期するので、タワーはそのまま見える。
// クライアントでは TumikiBlock を止めているので、煙・炎のエフェクトはここで切り替える。
// 炎の色(打ち返して攻撃力が上がるほど青い)・ひび(耐久度)・無敵の人に積まれているときの点滅も、ホストの値を受け取って同じように出す。
// 生成されたときのポンと出る演出(TumikiSpawnPop)はクライアントでも出し、割れて消えたら NetEffects で破片を出す。
// (積み木のプレハブ Tumiki_Net にだけ付ける。ローカル用の Tumiki.prefab には付けない)
[RequireComponent(typeof(TumikiBlock))]
[DefaultExecutionOrder(1000)]   // NetworkRigidbody の Awake のあとに動く(下の Awake)
public class NetworkTumiki : NetworkBehaviour
{
    const byte kHarmful = 1;   // 攻撃判定がある(炎)
    const byte kStacked = 2;   // 積まれている
    const byte kPopping = 4;   // ポンと出る演出の途中(生成された直後)
    const byte kFlying = 8;    // 飛んでいる(必殺技・ショットの見た目が読む。Yurube.SpecialNet)
    // 飛んでいるときの、撃った人(m_owner の人)のこと。輪郭の色(PlayerOutlines)・墨の線(InkTrailGimmick)が読む
    const byte kHasShooter = 16;     // 撃った人がいる(ギミックが撃ったものなどは、だれのものでもない)
    const byte kShooterAlive = 32;   // 撃った人の体がまだある
    const byte kShooterGhost = 64;   // 撃ったのは幽霊

    const BindingFlags kPrivate = BindingFlags.NonPublic | BindingFlags.Instance;

    readonly NetworkVariable<byte> m_color = new NetworkVariable<byte>();
    readonly NetworkVariable<byte> m_flags = new NetworkVariable<byte>();
    // 木の積み木を染める色の持ち主(何Pか。kNoOwner ならまだ誰も触っていない)。藤原さんの GameModelSwapper と同じ決まりでホストが決める(2026-12-12)
    //  積まれている間は積んでいる人、打たれて飛んでいる間は打った人。落ちて止まったら最後の人のまま
    const byte kNoOwner = 255;
    readonly NetworkVariable<byte> m_owner = new NetworkVariable<byte>(kNoOwner);
    // 打ち返した回数(攻撃力 - 1)。炎の色が変わる(TumikiBlock.UpdateFlameColor)
    readonly NetworkVariable<byte> m_returns = new NetworkVariable<byte>();
    // 耐久度(上の8ビットが最大・下の8ビットが残り)。減ると、ひびの見た目が変わる(中川さんの TumikiDurability)
    readonly NetworkVariable<ushort> m_durability = new NetworkVariable<ushort>();
    TumikiBlock m_block;
    Nakagawa.TumikiDurability m_durabilityView;
    // ホスト: m_owner に入れたときに撃った人(体が消えたあとも、同じ人が撃ったものか分かるように)
    IDarumaAttacker m_shooter;

    // クライアントのエフェクト
    ParticleSystem m_smokeTrail;
    ParticleSystem m_fireAura;
    float m_smokeMinSpeed = 1.0f;
    Vector3 m_prevPos;
    float m_speed;
    // クライアントの炎の色(元の色を覚えておいて、打ち返す前に戻ったら戻す)
    int m_shownReturns;
    bool m_flameSaved, m_flameLifetimeEnabled;
    ParticleSystem.MinMaxGradient m_flameStartColor, m_flameLifetimeColor;
    // クライアント: 積んでいる人の点滅に合わせて、いま見せているか
    bool m_visible = true;
    NetworkDarumaCharacter m_carrier;

    // 接続する前にローカルで生成された(ネットワークに乗っていない)積み木
    public bool CreatedOffline { get; private set; }

    // クライアント: ホストから届いている積み木(TumikiBlock を止めているので TumikiBlock.All に入らない。
    // 藤原さんの GameModelSwapper が木のモデルに差し替えるのに使う。2026-12-12)
    static readonly System.Collections.Generic.List<TumikiBlock> s_clientBlocks = new System.Collections.Generic.List<TumikiBlock>();
    public static System.Collections.Generic.IReadOnlyList<TumikiBlock> ClientBlocks => s_clientBlocks;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_clientBlocks.Clear();

    // ホスト: NetworkRigidbody は Awake で物理を止める(Spawn するまで Kinematic)。
    // そのままだと、Instantiate のすぐあとに付けた勢い(linearVelocity・Launch。サンドバッグの破裂・麻雀の補充・ビリヤードの噴水など)が消えて、
    // その場に落ちるだけになる(ローカルの Tumiki.prefab では消えない)ので、ホストでは止めずにおく。Spawn したあとも物理はホストが動かす
    private void Awake()
    {
        var nm = NetworkManager.Singleton;
        if (nm == null || !nm.IsListening || !nm.IsServer) return;
        var rb = GetComponent<Rigidbody>();
        if (rb != null && rb.isKinematic) rb.isKinematic = false;
    }

    // 生成エリア・大砲は普通に Instantiate するだけなので、ホストでは最初のフレームに自分で Spawn する
    // (位置・色・発射の指定が済んだあとに配られる)
    private void Start()
    {
        var nm = NetworkManager.Singleton;
        var no = GetComponent<NetworkObject>();
        if (nm == null || !nm.IsListening) { CreatedOffline = true; return; }
        if (nm.IsServer && !no.IsSpawned) no.Spawn(true);
        // クライアントで作られた(ホストから届いたのではない)積み木は、ホストにないので触れない。見えないように消す
        else if (!nm.IsServer && !no.IsSpawned)
        {
            Debug.LogWarning($"[NetworkTumiki] クライアントで作られた積み木を消しました: {name} {transform.position}");
            Destroy(gameObject);
        }
    }

    // ヒットストップ・ワープの瞬間移動をクライアントにも出す(ホストで見張る)
    NetHitStopWatch m_hitStopWatch;
    NetTeleportWatch m_teleportWatch;

    public override void OnNetworkSpawn()
    {
        m_block = GetComponent<TumikiBlock>();
        m_durabilityView = GetComponent<Nakagawa.TumikiDurability>();
        if (IsServer)
        {
            m_color.Value = (byte)m_block.Color;
            ServerUpdateState();
            m_hitStopWatch = new NetHitStopWatch(GetComponent<HitStop>());
            m_teleportWatch = new NetTeleportWatch(this);
            return;
        }

        // クライアントは見るだけ。ゲームのルール(奈落判定・減速・当たり)はホストが決める
        m_block.enabled = false;
        if (!s_clientBlocks.Contains(m_block)) s_clientBlocks.Add(m_block);
        ApplyColor(m_color.Value);
        m_color.OnValueChanged += (_, c) => ApplyColor(c);
        if ((m_flags.Value & kPopping) != 0 && GetComponent<Nakagawa.TumikiSpawnPop>() == null) gameObject.AddComponent<Nakagawa.TumikiSpawnPop>();

        var t = typeof(TumikiBlock);
        m_smokeTrail = t.GetField("m_smokeTrail", kPrivate)?.GetValue(m_block) as ParticleSystem;
        m_fireAura = t.GetField("m_fireAura", kPrivate)?.GetValue(m_block) as ParticleSystem;
        var min = t.GetField("m_smokeMinSpeed", kPrivate);
        if (min != null) m_smokeMinSpeed = (float)min.GetValue(m_block);
        m_prevPos = transform.position;
        ApplyDurability();
        m_durability.OnValueChanged += (_, _) => ApplyDurability();
        UpdateClientEffects();
    }

    // ホスト: 割れて消えた(TumikiBlock.Break のあと)なら、クライアントに破片を出してもらう
    public override void OnNetworkDespawn()
    {
        s_clientBlocks.Remove(m_block);
        // 破棄の途中で TumikiBlock が先に消えていることがあるので、Unity の null 判定ではなく参照の有無で見る(値は読める)
        if (!IsServer || ReferenceEquals(m_block, null) || !Read<bool>("m_isBreaking")) return;
        // 破片の色はホストと同じ決め方(木の積み木を持ち主の色に染めているときはその色。TumikiBlock.ShatterColorOverride)
        Color color = TumikiBlock.ShatterColorOverride != null ? TumikiBlock.ShatterColorOverride(m_block) : TumikiColorUtil.ToUnityColor(m_block.Color);
        NetEffects.SendShatter(transform.position, transform.rotation, Read<Vector3>("m_breakVelocity"), color,
            Read<float>("m_shatterDuration"), Read<int>("m_shatterPieces"), Read<float>("m_shatterSpread"));
    }

    T Read<T>(string field)
    {
        var f = typeof(TumikiBlock).GetField(field, kPrivate);
        return f != null ? (T)f.GetValue(m_block) : default;
    }

    byte ReadFlags()
    {
        byte b = 0;
        if (m_block.IsHarmful) b |= kHarmful;
        if (m_block.CurrentState == TumikiBlock.State.Stacked) b |= kStacked;
        if (GetComponent<Nakagawa.TumikiSpawnPop>() != null) b |= kPopping;
        if (m_block.CurrentState == TumikiBlock.State.Flying)
        {
            b |= kFlying;
            var shooter = m_block.Owner;
            if (shooter != null && ReferenceEquals(shooter, m_shooter))
            {
                b |= kHasShooter;
                if (DarumaAttackerUtil.IsAlive(shooter)) b |= kShooterAlive;
                if (shooter is DarumaGhost) b |= kShooterGhost;
            }
        }
        return b;
    }

    // ホスト: いまの持ち主(GameModelSwapper.UpdateWoods と同じ: 積まれていれば積んでいる人、飛んでいれば打った人)。いなければ kNoOwner
    byte ReadOwner()
    {
        MatchPlayer p = null;
        if (m_block.CurrentState == TumikiBlock.State.Stacked) p = MatchVfx.PlayerOf(m_block.GetComponentInParent<DarumaCharacter>());
        else if (m_block.CurrentState == TumikiBlock.State.Flying && m_block.Owner != null) p = MatchVfx.PlayerOf(m_block.Owner as Component);
        return p != null ? (byte)Mathf.Clamp(p.Index, 0, kNoOwner - 1) : kNoOwner;
    }

    // クライアント: 木の積み木を染める色の持ち主(ホストから届いた何P。まだ誰も触っていなければ null)
    public MatchPlayer OwnerPlayer
    {
        get
        {
            var match = DarumaMatch.Current;
            if (match == null || m_owner.Value == kNoOwner) return null;
            foreach (var p in match.Players) if (p != null && p.Index == m_owner.Value) return p;
            return null;
        }
    }

    // クライアント: 飛んでいるか・見た目の速さ(TumikiBlock を止めているので、届いた状態と動きから答える)
    public bool IsFlying => (m_flags.Value & kFlying) != 0;
    public bool IsStacked => (m_flags.Value & kStacked) != 0;
    public bool IsHarmful => (m_flags.Value & kHarmful) != 0;
    public float Speed => m_speed;
    // クライアント: 飛んでいる積み木を撃った人が何Pか(ギミックが撃ったものなど、だれのものでもなければ -1)・その体がまだあるか・幽霊か
    public int ShooterIndex => (m_flags.Value & kHasShooter) != 0 && m_owner.Value != kNoOwner ? m_owner.Value : -1;
    public bool IsShooterAlive => (m_flags.Value & kShooterAlive) != 0;
    public bool IsShooterGhost => (m_flags.Value & kShooterGhost) != 0;

    void ApplyColor(byte c)
    {
        if (m_block != null) m_block.SetColor((TumikiColor)c);
    }

    private void Update()
    {
        if (!IsSpawned || m_block == null) return;
        if (IsServer)
        {
            // 生成エリアは Spawn 後に SetColor するので、ホストは色・状態の変化を拾って配る
            if (m_color.Value != (byte)m_block.Color) m_color.Value = (byte)m_block.Color;
            ServerUpdateState();
            return;
        }
        UpdateClientEffects();
        UpdateFlameColor();
        UpdateVisible();
    }

    // ホスト: 持ち主・状態・打ち返した回数・耐久度を配る
    void ServerUpdateState()
    {
        byte owner = ReadOwner();
        if (owner != kNoOwner)
        {
            if (m_owner.Value != owner) m_owner.Value = owner;
            m_shooter = m_block.CurrentState == TumikiBlock.State.Flying ? m_block.Owner : null;
        }
        byte flags = ReadFlags();
        if (m_flags.Value != flags) m_flags.Value = flags;
        byte returns = (byte)Mathf.Clamp(m_block.AttackPower - 1, 0, 255);
        if (m_returns.Value != returns) m_returns.Value = returns;
        if (m_durabilityView != null)
        {
            ushort durability = (ushort)((Mathf.Clamp(m_durabilityView.Max, 0, 255) << 8) | Mathf.Clamp(m_durabilityView.Current, 0, 255));
            if (m_durability.Value != durability) m_durability.Value = durability;
        }
    }

    // クライアント: 届いた耐久度を中川さんの部品に入れる(ひびの見た目は部品が自分で描く)
    void ApplyDurability()
    {
        if (m_durabilityView == null) return;
        int max = m_durability.Value >> 8, current = m_durability.Value & 255;
        m_durabilityView.SetMax(max, true);
        if (current < max) m_durabilityView.Damage(max - current);
    }

    // クライアント: 炎の色(TumikiBlock.UpdateFlameColor と同じ。打ち返すほど赤 → 青)
    void UpdateFlameColor()
    {
        int returns = m_returns.Value;
        if (returns == m_shownReturns || m_fireAura == null || m_block.Params == null) return;
        m_shownReturns = returns;

        var main = m_fireAura.main;
        var lifetime = m_fireAura.colorOverLifetime;
        if (!m_flameSaved)
        {
            m_flameStartColor = main.startColor;
            m_flameLifetimeColor = lifetime.color;
            m_flameLifetimeEnabled = lifetime.enabled;
            m_flameSaved = true;
        }
        Gradient g = m_block.Params.FlameFor(returns, new Gradient());
        if (g == null)
        {
            main.startColor = m_flameStartColor;
            lifetime.color = m_flameLifetimeColor;
            lifetime.enabled = m_flameLifetimeEnabled;
            return;
        }
        main.startColor = Color.white;
        lifetime.enabled = true;
        lifetime.color = new ParticleSystem.MinMaxGradient(g);
    }

    // クライアント: 無敵の人に積まれている間は、体と一緒に点滅する(ホスト・ローカルでは積み木が体の子なので、体と一緒に点滅する)
    void UpdateVisible()
    {
        bool visible = true;
        if (IsStacked)
        {
            var p = OwnerPlayer;
            var c = p != null ? p.Character : null;
            if (c == null) m_carrier = null;
            else if (m_carrier == null || m_carrier.gameObject != c.gameObject) m_carrier = c.GetComponent<NetworkDarumaCharacter>();
            visible = m_carrier == null || m_carrier.IsBlinkVisible;
        }
        if (m_visible == visible) return;
        m_visible = visible;
        foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = visible;
    }

    private void LateUpdate()
    {
        if (!IsSpawned || !IsServer) return;
        if (m_hitStopWatch != null && m_hitStopWatch.Poll(out float duration, out float scale, out float shake)) HitStopRpc(duration, scale, shake);
        m_teleportWatch?.Update();
    }

    [Rpc(SendTo.NotServer)]
    void HitStopRpc(float duration, float timeScale, float shake)
    {
        var hitStop = GetComponent<HitStop>();
        if (hitStop != null) hitStop.Begin(duration, timeScale, shake);
    }

    // 煙: 動いている間 / 炎: 攻撃判定がある間(TumikiBlock.UpdateEffects と同じ決まり)
    void UpdateClientEffects()
    {
        float dt = Time.deltaTime;
        if (dt > 0.0f)
        {
            Vector3 d = transform.position - m_prevPos;
            d.y = 0.0f;
            // 届く位置はとびとびなので、速さはならして使う
            m_speed = Mathf.Lerp(m_speed, d.magnitude / dt, 0.3f);
        }
        m_prevPos = transform.position;

        bool stacked = (m_flags.Value & kStacked) != 0;
        SetEmission(m_smokeTrail, !stacked && m_speed > m_smokeMinSpeed);
        SetEmission(m_fireAura, (m_flags.Value & kHarmful) != 0);
    }

    static void SetEmission(ParticleSystem ps, bool enabled)
    {
        if (ps == null) return;
        var emission = ps.emission;
        if (emission.enabled != enabled) emission.enabled = enabled;
    }
}
