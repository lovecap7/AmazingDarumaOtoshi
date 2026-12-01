using System;
using System.Collections.Generic;
using UnityEngine;

namespace Nakahira
{
    // 攻撃判定のある積み木が、他の積み木にぶつかったときの振る舞い
    // 積み木ごとに差し替えられる(TumikiBlock.ImpactBehavior)。新しい振る舞いはこのインターフェースを実装して作る
    public interface ITumikiImpactBehavior
    {
        // self: ぶつかった攻撃判定のある積み木 / other: ぶつかられた積み木(崩れる途中・積まれているものは除く)
        void OnHitBlock(TumikiBlock self, TumikiBlock other);
    }

    // 既定の振る舞い: 相手を飛ばして自分は崩れる(連鎖)
    public sealed class TumikiBreakImpact : ITumikiImpactBehavior
    {
        public static readonly TumikiBreakImpact Instance = new TumikiBreakImpact();

        public void OnHitBlock(TumikiBlock self, TumikiBlock other)
        {
            self.ComputeImpact(other.transform.position, out Vector3 dir, out float speed);
            self.GetImpactHitStop(out float duration, out float timeScale, out float shake);
            // 両方がヒットストップ。相手は明けてから飛び出し、自分は残りの速度でゆっくり進みながら耐えて、明けたら割れる
            other.StartHitStop(duration, timeScale, shake);
            other.Push(dir, speed, self.Owner, self.ReturnCount);
            self.Break(self.Direction * self.Speed - dir * speed, duration, shake);
        }
    }

    // 飛んでいる積み木が当たったときの情報(TumikiBlock.Hit)
    public readonly struct TumikiHitInfo
    {
        // 当たった(飛んでいた)積み木
        public readonly TumikiBlock Block;
        // 当たった相手(TumikiBlock または DarumaCharacter)
        public readonly Component Target;
        public readonly Vector3 Point;
        // 当たったときの速さ
        public readonly float Speed;
        // 攻撃判定があったか
        public readonly bool IsHarmful;

        public TumikiHitInfo(TumikiBlock block, Component target, Vector3 point, float speed, bool isHarmful)
        {
            Block = block;
            Target = target;
            Point = point;
            Speed = speed;
            IsHarmful = isHarmful;
        }
    }

    // 積み木
    // Loose : ステージに落ちている。上に乗ると拾える
    // Stacked: プレイヤーに積まれている。当たり判定はプレイヤー側のコライダーが担当する
    // Flying : 地面を滑るように直進し、次第に減速する。壁で反射する。止まる速さを下回るとLooseに戻る
    //           ・攻撃判定あり(HarmlessSpeed以上): 他の積み木に当たると ImpactBehavior に従い(既定は連鎖)、キャラクターにダメージを与える
    //           ・攻撃判定なし(HarmlessSpeed未満): 積み木同士は弾き合い、キャラクターには跳ね返される
    [RequireComponent(typeof(Rigidbody), typeof(HitStop))]
    public class TumikiBlock : MonoBehaviour, IGimmickAffectable
    {
        public enum State { Loose, Stacked, Flying }

        // 積み木1段の高さ
        public const float kHeight = 0.5f;
        // 積み木の半径
        public const float kRadius = 0.5f;
        // 触れたまま弾かれたとき、相手に向かって進んでいるとみなす向きの一致度(cos約70°)
        const float kApproachDot = 0.35f;
        // 法線の上下成分がこれ未満の面を横向きの側面とみなす
        const float kSideSurfaceNormalY = 0.5f;
        // 側面の接触点が上面からこれ以内なら、上面の縁(継ぎ目)に触れただけとみなす
        const float kSideSurfaceTopMargin = 0.1f;
        // 落下中とみなす下向きの速さ
        const float kFallingSpeed = 0.5f;

        [SerializeField] TumikiColor m_color = TumikiColor.Red;
        // これより下に落ちたら奈落に落ちたとみなして消滅
        [SerializeField] float m_killY = -10.0f;
        // 発射直後、撃った本人などと当たらないようにする時間
        [SerializeField] float m_ignoreTime = 0.3f;
        // 減速度・攻撃判定がなくなる速さ・止まる速さ(ScriptableObjectから毎回読む)
        [SerializeField] TumikiParams m_params;

        [Header("エフェクト")]
        // 動いている間に出る煙のトレイル
        [SerializeField] ParticleSystem m_smokeTrail;
        // 攻撃判定がある(飛んでいる)間に纏う炎のオーラ
        [SerializeField] ParticleSystem m_fireAura;
        // これより速く動いているときに煙を出す
        [SerializeField] float m_smokeMinSpeed = 1.0f;

        [Header("割れる演出")]
        [SerializeField] float m_shatterDuration = 0.3f;
        [SerializeField] int m_shatterPieces = 8;
        // 破片が放射状に広がる速さ
        [SerializeField] float m_shatterSpread = 3.0f;

        Rigidbody m_rb;
        Collider m_collider;
        HitStop m_hitStop;
        bool m_isConsumed; // 連鎖で崩れて消滅済み(崩れる途中も含む)

        // 崩れる途中(ヒットストップが明けるまで、当たり判定なしで残りの速度で進む)
        bool m_isBreaking;
        Vector3 m_breakVelocity;

        // ギミックからの影響(IGimmickAffectable)
        Vector3 m_carryVelocity;      // 次のステップで上乗せする運搬速度
        Vector3 m_appliedCarry;       // 前のステップで上乗せした運搬速度
        Vector3 m_force;              // 次のステップで加える力(加速度)
        float m_carryYaw;             // 次のステップで足場ごと回る角度(度)
        float m_gravityScale = 1.0f;  // 次のステップの重力の倍率
        float m_speedScale = 1.0f;    // 次のステップの水平の速さの倍率
        bool m_isSuspended;           // 一時的に止めている(ワープの移動中など)
        Vector3 m_suspendedVelocity;  // 止めたときの物理の速度(解除すると戻す)

        // 壁(ReflectWall)にめり込んだら外へ戻す
        // (ほとんど丸ごと壁に入った積み木は、物理の押し戻しでは出られずに止まってしまうため)
        static readonly Collider[] s_wallOverlaps = new Collider[16];
        // これより深くめり込んでいたら戻す(m)。壁に触れているだけ・物理のわずかな重なりは見逃す
        const float kWallOverlapTolerance = 0.1f;
        // 空いた場所を探す刻みと範囲(m)。この距離ずつ外へ広げ、輪の上も同じ間隔で調べる
        const float kFreeSearchStep = 0.1f;
        const float kFreeSearchRadius = 3.0f;
        // 空いた場所が見つからなかったとき、次に探すまでの時間(毎ステップ探して重くならないように)
        const float kFreeSearchRetryTime = 0.5f;
        float m_freeSearchCooldown;
        // 飛んでいる積み木は、この時間めり込んだままなら戻す(秒。それまでは物理の跳ね返りに任せる)
        const float kFlyingEmbedGraceTime = 0.1f;
        float m_wallEmbeddedTime;
        // テスト用: false にすると壁から戻さない(押し戻しがある・ないで比べる)
        public static bool ResolveWallOverlapEnabled = true;

        // 一時的に衝突を無視している相手
        readonly List<Collider> m_ignored = new List<Collider>();
        float m_ignoreTimer;

        // 打ち返しのヒットストップで止まっている間、近くのキャラクター・積み木と当たらないようにする
        const float kFreezeIgnoreRadius = 4.0f;
        static readonly Collider[] s_freezeOverlaps = new Collider[64];
        readonly List<Collider> m_freezeIgnored = new List<Collider>();
        bool m_returnFrozen;

        public State CurrentState
        {
            get => m_state;
            private set
            {
                if (m_state == value) return;
                m_state = value;
                StateChanged?.Invoke(this);
            }
        }
        State m_state = State.Loose;
        // 状態(落ちている・積まれている・飛んでいる)が変わった(耐久度の回復・演出など、積み木に付ける機能の拡張用)
        public event Action<TumikiBlock> StateChanged;
        public TumikiColor Color => m_color;
        public Vector3 Direction { get; private set; }
        public float Speed { get; private set; }
        // この弾を最後に撃った(打ち返した)キャラクター。連鎖した先の積み木にも引き継がれる
        public IDarumaAttacker Owner { get; private set; }
        // ハンマーで打ち返された回数(打ち返しの弾速に使う)。連鎖した先にも引き継がれる
        public int ReturnCount { get; private set; }
        // 攻撃力。生存キャラクターに当たったとき、この数だけ段が飛ぶ(足りなければ脱落)。
        // ハンマーで打ち返すたびに 1 上がる。止まる・積まれると 1 に戻る(連鎖で飛び出した積み木は 1 のまま)
        public int AttackPower { get; private set; } = 1;
        public void SetAttackPower(int power) => AttackPower = Mathf.Max(1, power);
        // 積み木共通の性能
        public TumikiParams Params => m_params;
        // 攻撃判定があるか(連鎖・ダメージが起きる速さで動いている)
        public bool IsHarmful => CurrentState == State.Flying && !m_isConsumed && Speed >= m_params.HarmlessSpeed;

        // 攻撃判定があるときに他の積み木にぶつかったときの振る舞い。積み木ごとに設定がなければ DefaultImpactBehavior を使う
        // nullを設定すると既定に戻る
        public ITumikiImpactBehavior ImpactBehavior
        {
            get => m_impactBehavior ?? DefaultImpactBehavior ?? TumikiBreakImpact.Instance;
            set => m_impactBehavior = value;
        }
        ITumikiImpactBehavior m_impactBehavior;

        // 全積み木の既定の振る舞い(デバッグでの切り替えや、ルールによる変更用)
        public static ITumikiImpactBehavior DefaultImpactBehavior { get; set; } = TumikiBreakImpact.Instance;

        // 飛んでいる積み木が他の積み木・キャラクターに当たった(カメラの揺れ・効果音など演出用。積み木側の処理の直前に呼ぶ)
        public static event Action<TumikiHitInfo> Hit;

        // 崩れたときの破片の色を外から決める(Fujihara 2026-11-20: 木の積み木の見た目用。null なら積み木の色)
        public static Func<TumikiBlock, Color> ShatterColorOverride;

        // シーン上で有効な積み木すべて(CPU が拾う積み木を探すのに使う)
        public static IReadOnlyList<TumikiBlock> All => s_all;
        static readonly List<TumikiBlock> s_all = new List<TumikiBlock>();

        // ドメインの再読み込みをしない設定でも、再生のたびに既定に戻す(前の再生で残った Hit の受け取り手も外す)
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            DefaultImpactBehavior = TumikiBreakImpact.Instance;
            Hit = null;
            ShatterColorOverride = null;   // Fujihara 2026-11-20
            s_all.Clear();
        }

        private void OnEnable()
        {
            s_all.Add(this);
        }

        private void OnDisable()
        {
            s_all.Remove(this);
        }

        private void Awake()
        {
            m_rb = GetComponent<Rigidbody>();
            m_collider = GetComponent<Collider>();
            m_hitStop = GetComponent<HitStop>();
            ApplyColor();
            if (CurrentState == State.Loose)
            {
                EnablePhysics();
            }
        }

        private void OnValidate()
        {
            ApplyColor();
        }

        private void FixedUpdate()
        {
            if (m_isBreaking)
            {
                UpdateBreaking();
                return;
            }
            // 止めている間は減速もしない(解除すると続きから飛ぶ)
            if (m_isSuspended) return;

            // 奈落に落ちた
            if (transform.position.y < m_killY)
            {
                Consume();
                return;
            }

            if (m_freeSearchCooldown > 0.0f) m_freeSearchCooldown -= Time.fixedDeltaTime;
            ResolveWallOverlap(false, false);

            // ヒットストップ中はスロー(弾かれた直後はほぼその場に留まり、明けると本来の速さで飛び出す)
            float timeScale = m_hitStop.TimeScale;
            float dt = Time.fixedDeltaTime * timeScale;

            UpdateIgnore(dt);
            UpdateReturnFreeze();
            if (CurrentState == State.Flying) UpdateFlying(dt, timeScale);
            UpdateGimmickEffects();
        }

        private void UpdateFlying(float dt, float timeScale)
        {
            // 次第に減速し(HarmlessSpeedを下回ると攻撃判定がなくなる)、ほぼ止まったら落ちている積み木に戻る
            // 速い積み木ほど強く減速する
            Speed = Mathf.Max(0.0f, Speed - m_params.DecelerationAt(Speed) * dt);
            if (Speed < m_params.StopSpeed)
            {
                SetLoose();
                return;
            }

            // 水平に直進する(Y方向は重力に任せる)
            Vector3 v = Direction * (Speed * timeScale);
            v.y = m_rb.linearVelocity.y;
            // 床から落ちている間は重力を強めて、空中に長く滞空しないようにする
            if (v.y < -kFallingSpeed && m_params.FallGravityScale > 1.0f)
            {
                v.y += Physics.gravity.y * (m_params.FallGravityScale - 1.0f) * dt;
            }
            m_rb.linearVelocity = v;
        }

        // ギミックからの影響を反映する。運搬は溜め込まない(要求をやめるとすぐ止まる)
        private void UpdateGimmickEffects()
        {
            Vector3 carry = m_carryVelocity;
            Vector3 force = m_force;
            float yaw = m_carryYaw;
            float gravityScale = m_gravityScale;
            float speedScale = m_speedScale;
            m_carryVelocity = Vector3.zero;
            m_force = Vector3.zero;
            m_carryYaw = 0.0f;
            m_gravityScale = 1.0f;
            m_speedScale = 1.0f;

            if (!CanBeAffected || m_rb.isKinematic)
            {
                m_appliedCarry = Vector3.zero;
                return;
            }

            // 足場ごと回る: 向きを回す(進む方向も下で同じだけ回す)
            Quaternion turn = Quaternion.Euler(0.0f, yaw, 0.0f);
            if (yaw != 0.0f) m_rb.rotation = turn * m_rb.rotation;

            if (CurrentState == State.Flying)
            {
                // 足場の回転・力は進む向き・速さそのものを変える(弾道が曲がり、速さに応じて攻撃判定も変わる)
                if (yaw != 0.0f || force != Vector3.zero)
                {
                    float dt = Time.fixedDeltaTime * m_hitStop.TimeScale;
                    Vector3 h = turn * Direction * Speed + new Vector3(force.x, 0.0f, force.z) * dt;
                    Speed = h.magnitude;
                    if (Speed > 0.0001f) Direction = h / Speed;
                    Vector3 fv = Direction * (Speed * m_hitStop.TimeScale);
                    fv.y = m_rb.linearVelocity.y + force.y * dt;
                    m_rb.linearVelocity = fv;
                }

                // 飛んでいる間は水平速度が毎ステップ上書きされるので、前のステップの分を取り除くのは上下方向だけ
                Vector3 v = m_rb.linearVelocity;
                v.y -= m_appliedCarry.y;
                m_rb.linearVelocity = v + carry;
                m_appliedCarry = carry;
            }
            else
            {
                // 落ちている積み木は床との摩擦で速度が削られるので、位置で運ぶ
                // (飛んでいる途中で止まった場合は、上乗せしていた速度を取り除く)
                if (m_appliedCarry != Vector3.zero) m_rb.linearVelocity -= m_appliedCarry;
                m_appliedCarry = Vector3.zero;
                // 滑っている場合は、進む方向も向きと同じだけ回す
                if (yaw != 0.0f)
                {
                    Vector3 v = m_rb.linearVelocity;
                    Vector3 h = turn * new Vector3(v.x, 0.0f, v.z);
                    m_rb.linearVelocity = new Vector3(h.x, v.y, h.z);
                }
                m_rb.position += carry * Time.fixedDeltaTime;
                // 力は物理に任せる(床との摩擦より強ければ動き出し、慣性が残る)
                if (force != Vector3.zero) m_rb.AddForce(force, ForceMode.Acceleration);
            }

            if (gravityScale < 1.0f && m_rb.useGravity)
            {
                m_rb.AddForce(Physics.gravity * (gravityScale - 1.0f), ForceMode.Acceleration);
            }

            if (speedScale != 1.0f) ApplySpeedScale(speedScale);
        }

        // 水平の速さを倍率で変える。落ちている積み木が速くなって動き出したら、弾と同じ仕組みで飛ばす(攻撃判定と最後の持ち主を引き継ぐ)
        private void ApplySpeedScale(float scale)
        {
            if (CurrentState == State.Flying)
            {
                SetHorizontalVelocity(Direction * (Speed * scale));
                return;
            }
            Vector3 v = m_rb.linearVelocity;
            Vector3 h = new Vector3(v.x, 0.0f, v.z) * scale;
            if (scale > 1.0f && h.magnitude >= m_params.StopSpeed)
            {
                Push(h, h.magnitude, Owner, ReturnCount);
                return;
            }
            m_rb.linearVelocity = new Vector3(h.x, v.y, h.z);
        }

        private void Update()
        {
            UpdateEffects();
        }

        // 煙: 動いている間 / 炎: 攻撃判定がある(飛んでいる)間
        private void UpdateEffects()
        {
            bool moving = false;
            if (m_isBreaking)
            {
                moving = m_breakVelocity.magnitude * m_hitStop.TimeScale > m_smokeMinSpeed;
            }
            else if (CurrentState != State.Stacked)
            {
                Vector3 v = m_rb.linearVelocity;
                v.y = 0.0f;
                moving = v.magnitude > m_smokeMinSpeed;
            }
            SetEmission(m_smokeTrail, moving);
            SetEmission(m_fireAura, IsHarmful);
            UpdateFlameColor();
        }

        // 攻撃力が上がるほど、炎を赤から青へ変える(打ち返す前は元の炎のまま)
        int m_flameReturns;
        bool m_flameSaved;
        ParticleSystem.MinMaxGradient m_flameStartColor;
        ParticleSystem.MinMaxGradient m_flameLifetimeColor;
        bool m_flameLifetimeEnabled;
        Gradient m_flameBuffer;

        private void UpdateFlameColor()
        {
            if (m_fireAura == null || m_params == null) return;
            int returns = AttackPower - 1;
            if (returns == m_flameReturns) return;
            m_flameReturns = returns;

            var main = m_fireAura.main;
            var lifetime = m_fireAura.colorOverLifetime;
            if (!m_flameSaved)
            {
                m_flameStartColor = main.startColor;
                m_flameLifetimeColor = lifetime.color;
                m_flameLifetimeEnabled = lifetime.enabled;
                m_flameSaved = true;
            }
            if (m_flameBuffer == null) m_flameBuffer = new Gradient();
            Gradient g = m_params.FlameFor(returns, m_flameBuffer);
            if (g == null)
            {
                main.startColor = m_flameStartColor;
                lifetime.color = m_flameLifetimeColor;
                lifetime.enabled = m_flameLifetimeEnabled;
                return;
            }
            // 元の炎は粒ごとに少し黄色みを付けているので、色を変えるときは白にして、消えるまでの色だけで決める
            main.startColor = UnityEngine.Color.white;
            lifetime.enabled = true;
            lifetime.color = new ParticleSystem.MinMaxGradient(g);
        }

        private static void SetEmission(ParticleSystem ps, bool enabled)
        {
            if (ps == null) return;
            var emission = ps.emission;
            if (emission.enabled != enabled) emission.enabled = enabled;
        }

        // 消えるときに、出ている煙・炎がその場で消えないよう切り離して自然に消えるまで残す
        private void DetachEffects()
        {
            foreach (var ps in new[] { m_smokeTrail, m_fireAura })
            {
                if (ps == null) continue;
                ps.transform.SetParent(null, true);
                ps.Stop(true, ParticleSystemStopBehavior.StopEmitting);
                Destroy(ps.gameObject, ps.main.startLifetime.constantMax + 0.1f);
            }
            m_smokeTrail = null;
            m_fireAura = null;
        }

        // 手ごたえ: この積み木だけスローになり、見た目が震える
        public void StartHitStop(float duration, float timeScale, float shake)
        {
            m_hitStop.Begin(duration, timeScale, shake);
        }
        // ヒットストップ中か
        public bool IsInHitStop => m_hitStop != null && m_hitStop.IsActive;

        // 打ち返しのヒットストップで止まっているか(その間は誰にも当たらず、打つ・拾う・飛ばし直すこともできない。壁では跳ね返る)
        public bool IsReturnFrozen => m_returnFrozen && CurrentState == State.Flying && !m_isConsumed && IsInHitStop;

        // 打ち返された(ハンマーから、ヒットストップを始めたあとに呼ぶ)
        public void BeginReturnFreeze()
        {
            m_returnFrozen = true;
            UpdateReturnFreeze();
        }

        // 止まっている間は、近くのキャラクター・積み木との衝突を切る(触れて押したり、相手の弾を止めたりしないように)
        private void UpdateReturnFreeze()
        {
            if (!m_returnFrozen) return;
            if (!IsReturnFrozen)
            {
                EndReturnFreeze();
                return;
            }
            int count = Physics.OverlapSphereNonAlloc(transform.position, kFreezeIgnoreRadius, s_freezeOverlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider col = s_freezeOverlaps[i];
                if (col == m_collider) continue;
                if (col.GetComponentInParent<TumikiBlock>() == null && col.GetComponentInParent<DarumaCharacter>() == null) continue;
                Physics.IgnoreCollision(m_collider, col, true);
                if (!m_freezeIgnored.Contains(col)) m_freezeIgnored.Add(col);
            }
        }

        // 衝突を戻す(打ち返した本人など、別に当たらないようにしている相手は除く)
        private void EndReturnFreeze()
        {
            m_returnFrozen = false;
            foreach (var col in m_freezeIgnored)
            {
                if (col != null && !m_ignored.Contains(col)) Physics.IgnoreCollision(m_collider, col, false);
            }
            m_freezeIgnored.Clear();
        }

        // 飛んでいる速度を、今のヒットストップの倍率にすぐ合わせる(高さ方向はそのまま)
        // Launch は全速の速度を入れるので、そのままだと弾いたステップだけ全速で進んでしまう(ハンマーから離れて止まって見える)
        public void SyncFlyingVelocity()
        {
            if (CurrentState != State.Flying || m_rb.isKinematic) return;
            Vector3 v = Direction * (Speed * m_hitStop.TimeScale);
            v.y = m_rb.linearVelocity.y;
            m_rb.linearVelocity = v;
        }

        public void SetColor(TumikiColor color)
        {
            m_color = color;
            ApplyColor();
        }

        // プレイヤーに積まれる
        public void SetStacked(Transform parent)
        {
            RestoreIgnore();
            EndReturnFreeze();
            CurrentState = State.Stacked;
            if (!m_rb.isKinematic)
            {
                m_rb.linearVelocity = Vector3.zero;
            }
            m_rb.isKinematic = true;
            m_rb.interpolation = RigidbodyInterpolation.None;
            m_collider.enabled = false;
            transform.SetParent(parent, true);
            transform.localRotation = Quaternion.identity;
            AttackPower = 1;
        }

        // ステージに落ちている状態にする
        public void SetLoose()
        {
            CurrentState = State.Loose;
            AttackPower = 1;
            EnablePhysics();
        }

        // ぶつかられて押し出される。速さに応じて攻撃判定の有無が決まる。ほとんど動かないなら落ちている積み木のまま
        public void Push(Vector3 dir, float speed, IDarumaAttacker owner, int returnCount, DarumaCharacter alsoIgnore = null)
        {
            if (m_isConsumed || IsReturnFrozen) return;

            if (speed >= m_params.StopSpeed)
            {
                Launch(dir, speed, owner, alsoIgnore, returnCount);
                return;
            }

            SetLoose();
            if (alsoIgnore != null) IgnoreTemporarily(alsoIgnore.Body);
        }

        //========================================
        // ギミックからの影響(IGimmickAffectable)
        //========================================

        public Rigidbody Rigidbody => m_rb;
        // 積まれている間はキャラクターがまとめて影響を受ける
        public bool CanBeAffected => CurrentState != State.Stacked && !m_isConsumed && !m_isBreaking && !m_isSuspended;

        public void AddCarryVelocity(Vector3 velocity)
        {
            m_carryVelocity += velocity;
        }

        public void AddCarryRotation(float yawDegrees)
        {
            m_carryYaw += yawDegrees;
        }

        public void AddForce(Vector3 acceleration)
        {
            m_force += acceleration;
        }

        // 水平方向は弾と同じ仕組みで押し出す(速ければ攻撃判定を持ち、最後の持ち主を引き継ぐ)
        public void AddKnockback(Vector3 velocity)
        {
            if (!CanBeAffected) return;
            Vector3 h = new Vector3(velocity.x, 0.0f, velocity.z);
            Push(h, h.magnitude, Owner, ReturnCount);
            if (velocity.y > 0.0f && !m_rb.isKinematic)
            {
                Vector3 v = m_rb.linearVelocity;
                v.y = Mathf.Max(v.y, velocity.y);
                m_rb.linearVelocity = v;
            }
        }

        public void RequestGravityScale(float scale)
        {
            m_gravityScale = Mathf.Min(m_gravityScale, scale);
        }

        public void RequestSpeedScale(float scale)
        {
            m_speedScale *= Mathf.Max(0.0f, scale);
        }

        // 状態(飛んでいる・攻撃判定・持ち主)はそのまま
        public void Teleport(Vector3 position, float yawDegrees)
        {
            if (CurrentState == State.Stacked || m_isConsumed || m_isBreaking) return;
            m_rb.position = position;
            transform.position = position;
            if (yawDegrees == 0.0f) return;

            Quaternion turn = Quaternion.Euler(0.0f, yawDegrees, 0.0f);
            m_rb.rotation = turn * m_rb.rotation;
            transform.rotation = m_rb.rotation;
            if (CurrentState == State.Flying) Direction = turn * Direction;
            if (m_isSuspended) m_suspendedVelocity = turn * m_suspendedVelocity;
            else if (!m_rb.isKinematic) m_rb.linearVelocity = turn * m_rb.linearVelocity;
        }

        // 止めている間は動かない物として扱い(当たり判定なし)、解除すると止めたときの続きから動く
        public void SetSuspended(bool suspended)
        {
            if (m_isSuspended == suspended || m_isConsumed || CurrentState == State.Stacked) return;
            m_isSuspended = suspended;
            if (suspended)
            {
                m_suspendedVelocity = m_rb.isKinematic ? Vector3.zero : m_rb.linearVelocity;
                if (!m_rb.isKinematic) m_rb.linearVelocity = Vector3.zero;
                m_collider.enabled = false;
                m_rb.isKinematic = true;
                return;
            }
            m_rb.isKinematic = false;
            m_collider.enabled = true;
            Vector3 v = m_suspendedVelocity;
            if (CurrentState == State.Flying)
            {
                Vector3 h = Direction * (Speed * m_hitStop.TimeScale);
                v = new Vector3(h.x, v.y, h.z);
            }
            m_rb.linearVelocity = v;
        }

        // 水平方向の今の速度(落ちている積み木は物理の速度)
        public Vector3 HorizontalVelocity
        {
            get
            {
                if (CurrentState == State.Flying) return Direction * Speed;
                Vector3 v = m_rb.linearVelocity;
                v.y = 0.0f;
                return v;
            }
        }

        // seconds 秒後の位置の予想(CPU が動いている積み木を狙うのに使う)
        // 飛んでいる積み木は減速して止まるところまで進める。壁での反射・ギミック・ヒットストップは考えない
        public Vector3 PredictPosition(float seconds)
        {
            Vector3 pos = transform.position;
            if (CurrentState != State.Flying || m_isBreaking || seconds <= 0.0f) return pos;

            return pos + Direction * m_params.TravelDistance(Speed, seconds);
        }

        // 攻撃判定のない積み木同士が弾き合う(同じ重さの弾性衝突。どちらも壊れない)
        private void BounceWith(TumikiBlock other)
        {
            Vector3 n = other.transform.position - transform.position;
            n.y = 0.0f;
            if (n.sqrMagnitude < 0.0001f) return;
            n.Normalize();

            Vector3 v1 = HorizontalVelocity;
            // 落ちている積み木は止まっていたとみなす(衝突の通知時点では物理が既に少し押してしまっているため)
            Vector3 v2 = other.CurrentState == State.Flying ? other.HorizontalVelocity : Vector3.zero;
            // 近づいているときだけ(両方の積み木から通知が来ても1回だけ弾き合う)
            float approach = Vector3.Dot(v1 - v2, n);
            if (approach <= 0.0f) return;

            RaiseHit(other, (transform.position + other.transform.position) * 0.5f, v1.magnitude);
            SetHorizontalVelocity(v1 - n * approach);
            Vector3 v2After = v2 + n * approach;
            other.Push(v2After, v2After.magnitude, Owner, 0);
        }

        // 攻撃判定のない積み木がキャラクターに当たったら、キャラクターを押さずに壁のように跳ね返る。跳ね返ったらtrue
        private bool ReflectFrom(Vector3 targetPos)
        {
            Vector3 normal = transform.position - targetPos;
            normal.y = 0.0f;
            if (normal.sqrMagnitude < 0.0001f) return false;
            normal.Normalize();
            if (Vector3.Dot(Direction, normal) < 0.0f)
            {
                Direction = Vector3.Reflect(Direction, normal).normalized;
                SetHorizontalVelocity(Direction * Speed);
                return true;
            }
            return false;
        }

        // 飛んでいる積み木の水平速度を変える(遅すぎれば止まって落ちている積み木に戻る)。振る舞いの差し替え用
        public void SetFlyingVelocity(Vector3 v)
        {
            if (CurrentState != State.Flying || m_isConsumed) return;
            SetHorizontalVelocity(v);
        }

        private void SetHorizontalVelocity(Vector3 v)
        {
            v.y = 0.0f;
            float speed = v.magnitude;
            if (speed < m_params.StopSpeed)
            {
                SetLoose();
                return;
            }
            Direction = v / speed;
            Speed = speed;
            Vector3 rv = Direction * (Speed * m_hitStop.TimeScale);
            rv.y = m_rb.linearVelocity.y;
            m_rb.linearVelocity = rv;
        }

        // 弾として飛ばす
        // alsoIgnore: 撃った本人以外に一時的に当たらないようにしたい相手(弾き出された元のキャラクター等)
        public void Launch(Vector3 dir, float speed, IDarumaAttacker owner, DarumaCharacter alsoIgnore = null, int returnCount = 0)
        {
            // 打ち返しのヒットストップで止まっている間は、必殺技・ギミックでも飛ばし直せない
            if (m_isConsumed || IsReturnFrozen) return;

            dir.y = 0.0f;
            if (dir.sqrMagnitude < 0.0001f)
            {
                dir = Direction.sqrMagnitude > 0.0001f ? Direction : Vector3.forward;
            }

            EnablePhysics();
            CurrentState = State.Flying;
            Direction = dir.normalized;
            Speed = speed;
            Owner = owner;
            ReturnCount = returnCount;

            RestoreIgnore();
            EndReturnFreeze();
            if (DarumaAttackerUtil.IsAlive(owner)) IgnoreTemporarily(owner.Body);
            if (alsoIgnore != null) IgnoreTemporarily(alsoIgnore.Body);

            m_rb.linearVelocity = Direction * Speed;
        }

        private void OnCollisionEnter(Collision collision)
        {
            HandleContact(collision, false);
        }

        // 壁・積み木・キャラクターに触れたまま弾かれた場合はEnterが来ないので、Stayでも処理する
        private void OnCollisionStay(Collision collision)
        {
            HandleContact(collision, true);
        }

        // requireApproach: 相手に向かって進んでいるときだけ連鎖・被弾させる
        // (Stayでは、横を並んで滑っているだけの相手まで当たり扱いにしないため)
        private void HandleContact(Collision collision, bool requireApproach)
        {
            if (CurrentState != State.Flying || m_isConsumed) return;

            // 壁で反射
            if (TryReflect(collision)) return;

            // 打ち返しのヒットストップで止まっている間は、キャラクターにも積み木にも当たらない
            if (IsReturnFrozen) return;

            // 他の積み木に当たった
            var other = collision.collider.GetComponentInParent<TumikiBlock>();
            if (other != null && other != this)
            {
                if (other.IsReturnFrozen) return;
                if (other.m_isConsumed || other.CurrentState == State.Stacked) return;

                if (!IsHarmful)
                {
                    // 攻撃判定のある相手なら、相手側の連鎖の処理に任せる
                    if (!other.IsHarmful) BounceWith(other);
                    return;
                }

                // 攻撃判定あり: 振る舞い(既定は相手を飛ばして自分は崩れる連鎖)に任せる
                if (requireApproach && !IsApproaching(other.transform.position)) return;
                RaiseHit(other, ContactPoint(collision), Speed);
                ImpactBehavior.OnHitBlock(this, other);
                return;
            }

            // 生存キャラクター(のタワー・頭)に当たった
            var character = collision.collider.GetComponentInParent<DarumaCharacter>();
            if (character != null)
            {
                // 空中で落下中のキャラクターに触れたら(踏まれたら)被弾ではなく拾われる
                if (character.TryPickupFromAbove(this)) return;

                Vector3 hitPos = character.transform.position;
                hitPos.y = transform.position.y;

                // 攻撃判定なし: キャラクターを押さずに跳ね返る
                // 自分の撃った弾(連鎖で飛んだものも含む)は自分には当たらず、同じように跳ね返る(自爆なし)(Fujihara)
                bool ownShot = ReferenceEquals(Owner, character) && DarumaAttackerUtil.IsAlive(Owner);
                if (!IsHarmful || ownShot)
                {
                    float before = Speed;
                    if (ReflectFrom(hitPos))
                    {
                        if (ownShot) Hit?.Invoke(new TumikiHitInfo(this, character, ContactPoint(collision), before, false));   // 攻撃判定なしとして知らせる
                        else RaiseHit(character, ContactPoint(collision), before);
                    }
                    return;
                }

                if (requireApproach && !IsApproaching(hitPos)) return;
                // 相手がハンマーを振っている最中で、このまま振れば打ち返せていたなら、体には当てずに打ち返される
                // (打ち返しが成功しているのに、相手の段が1つ抜けないように)
                if (character.Hammer != null && character.Hammer.TryReturnBeforeBodyHit(this)) return;
                RaiseHit(character, ContactPoint(collision), Speed);

                // キャラクターは動かない相手として、ぶつかった方向の成分を失った残りの速度で割れる
                ComputeImpact(hitPos, out Vector3 dir, out float speed);
                Vector3 remaining = Direction * Speed - dir * speed;
                GetImpactHitStop(out float duration, out _, out float shake);

                // ダメージを受けたキャラクターと抜けた段のヒットストップはキャラクター側で行う
                bool consume = character.ReceiveProjectile(this, collision.GetContact(0).point, out bool damaged);
                // 弾の持ち主に手柄を通知(幽霊なら復活する)
                if (damaged && DarumaAttackerUtil.IsAlive(Owner)) Owner.OnDealtDamage();
                if (consume) Break(remaining, duration, shake);
            }
        }

        // 当たったことを通知する(IsHarmful はこの時点の状態)
        private void RaiseHit(Component target, Vector3 point, float speed)
        {
            Hit?.Invoke(new TumikiHitInfo(this, target, point, speed, IsHarmful));
        }

        private Vector3 ContactPoint(Collision collision)
        {
            return collision.contactCount > 0 ? collision.GetContact(0).point : transform.position;
        }

        // 今の速さでぶつかったときのヒットストップ(速いほど長く強い)
        public void GetImpactHitStop(out float duration, out float timeScale, out float shake)
        {
            m_params.GetImpactHitStop(Speed, out duration, out shake);
            timeScale = m_params.ImpactTimeScale;
        }

        // 進行方向と相手への向きのなす角が約70°以内なら「相手に向かって進んでいる」
        private bool IsApproaching(Vector3 targetPos)
        {
            Vector3 to = targetPos - transform.position;
            to.y = 0.0f;
            if (to.sqrMagnitude < 0.0001f) return true;
            return Vector3.Dot(Direction, to.normalized) > kApproachDot;
        }

        // 壁(ReflectWall)・床の側面なら、そちらに向かって進んでいるときだけ反射する。反射の対象ならtrue
        // (反射後は壁から離れる向きになるので、接触が続いても何度も反射しない)
        private bool TryReflect(Collision collision)
        {
            if (!IsReflectSurface(this, collision)) return false;

            Vector3 normal = collision.GetContact(0).normal;
            normal.y = 0.0f;
            if (normal.sqrMagnitude > 0.0001f && Vector3.Dot(Direction, normal) < 0.0f)
            {
                Direction = Vector3.Reflect(Direction, normal.normalized).normalized;
            }
            return true;
        }

        // 反射する面か: 壁と同じように反射させる物(ITumikiReflector。壁・扇風機など)、または動かない当たり判定(床など)の横向きの側面
        // 床から落ちた積み木が床の側面に当たったとき、壁と同じように跳ね返して空中で張り付かないようにする
        // (それ以外のRigidbodyを持つギミックは、それぞれの処理に任せる)
        // 当たった物が ITumikiReflectFilter を持っていれば、その判定に任せる(移動床・せり上がり塀など)
        private static bool IsReflectSurface(TumikiBlock block, Collision collision)
        {
            Collider col = collision.collider;
            var filter = col.GetComponentInParent<ITumikiReflectFilter>();
            if (filter != null) return collision.contactCount > 0 && filter.ShouldReflect(block, col, collision.GetContact(0));
            if (col.GetComponentInParent<ITumikiReflector>() != null) return true;
            if (col.attachedRigidbody != null) return false;
            if (collision.contactCount == 0) return false;
            ContactPoint contact = collision.GetContact(0);
            if (Mathf.Abs(contact.normal.y) >= kSideSurfaceNormalY) return false;
            // 上面の高さで触れただけ(床の上を滑っていて、接している床どうしの継ぎ目に引っかかった)なら床として扱う
            if (contact.point.y > col.bounds.max.y - kSideSurfaceTopMargin) return false;
            return col.GetComponentInParent<TumikiBlock>() == null && col.GetComponentInParent<DarumaCharacter>() == null;
        }

        // 崩れる: すぐには消えず、当たり判定を消して残りの速度でゆっくり進みながら震え、
        // ヒットストップが明けたら割れて飛び散りながら消える
        public void Break(Vector3 velocity, float hitStopDuration, float shake)
        {
            if (m_isConsumed) return;
            m_isConsumed = true;

            RestoreIgnore();
            EndReturnFreeze();
            m_collider.enabled = false;
            if (!m_rb.isKinematic) m_rb.linearVelocity = Vector3.zero;
            m_rb.isKinematic = true;

            m_isBreaking = true;
            m_breakVelocity = velocity;
            m_hitStop.Begin(hitStopDuration, m_params.ImpactTimeScale, shake);
        }

        private void UpdateBreaking()
        {
            m_rb.MovePosition(m_rb.position + m_breakVelocity * (Time.fixedDeltaTime * m_hitStop.TimeScale));
            if (m_hitStop.IsActive) return;

            var r = GetComponentInChildren<Renderer>();
            if (r != null)
            {
                // 見た目の色(Fujihara 2026-11-20): 木の積み木を持ち主の色に染めているときは、破片もその色にする(未設定なら今までどおり)
                Color shatterColor = ShatterColorOverride != null ? ShatterColorOverride(this) : TumikiColorUtil.ToUnityColor(m_color);
                TumikiShatter.Spawn(transform.position, transform.rotation, m_breakVelocity,
                    r.sharedMaterial, shatterColor,
                    m_shatterDuration, m_shatterPieces, m_shatterSpread);
            }
            DetachEffects();
            Destroy(gameObject);
        }

        // ビリヤードのように、ぶつかった相手は中心同士を結ぶ方向へ、自分の速度のその方向の成分で飛ぶ
        // (正面衝突ならほぼ全速度、かすっただけなら遅く横へ)
        public void ComputeImpact(Vector3 targetPos, out Vector3 dir, out float speed)
        {
            dir = targetPos - transform.position;
            dir.y = 0.0f;
            if (dir.sqrMagnitude < 0.0001f) dir = Direction;
            dir.Normalize();
            speed = Speed * Mathf.Max(0.0f, Vector3.Dot(Direction, dir));
        }

        // 崩れて消滅する
        public void Consume()
        {
            if (m_isConsumed) return;
            m_isConsumed = true;
            RestoreIgnore();
            DetachEffects();
            Destroy(gameObject);
        }

        private void EnablePhysics()
        {
            transform.SetParent(null, true);
            // 積まれている間にジャンプの見た目で傾いていた分を戻す(向き(水平の回転)はそのまま)
            // 回転は固定するので、傾いたまま外れると傾いた積み木がずっと残ってしまう
            Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 1e-6f) forward = Vector3.ProjectOnPlane(transform.up, Vector3.up);
            Quaternion upright = forward.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(forward, Vector3.up) : Quaternion.identity;
            transform.rotation = upright;
            m_rb.rotation = upright;
            m_collider.enabled = true;
            m_rb.isKinematic = false;
            m_rb.useGravity = true;
            m_rb.interpolation = RigidbodyInterpolation.Interpolate;
            m_rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            // 倒れないように回転は固定(上に乗れるように常に立てておく)
            m_rb.constraints = RigidbodyConstraints.FreezeRotation;
            // 無敵点滅中に外れた場合でも見えるようにする
            foreach (var r in GetComponentsInChildren<Renderer>()) r.enabled = true;
            // 崩れて物理に戻った瞬間に壁の中なら、物理が動く前に外へ出す
            // (直前に Transform で置き直していることがあるので、Rigidbody ではなく Transform の位置で調べる)
            m_freeSearchCooldown = 0.0f;
            ResolveWallOverlap(true);
        }

        //========================================
        // 壁にめり込まないようにする
        //========================================

        // 壁にめり込んでいたら、一番近い空いた場所へすぐ移す(速さ・飛ぶ向きはそのまま)
        // ステージの範囲内にいるときは範囲内の場所だけを探す(外壁の外側へ抜けないように)
        // useTransform: Rigidbody ではなく Transform の位置で調べる
        // immediate: false なら、飛んでいる積み木はしばらく物理の跳ね返りに任せる
        //   (速い弾は壁に一瞬入ってから跳ね返る。そこで移すと当たった判定が消えて跳ね返らず、壁に沿って滑ってしまうため)
        private void ResolveWallOverlap(bool useTransform = false, bool immediate = true)
        {
            if (!ResolveWallOverlapEnabled) return;
            if (CurrentState == State.Stacked || m_isConsumed || m_isBreaking || m_isSuspended) { m_wallEmbeddedTime = 0.0f; return; }
            if (m_rb.isKinematic || !m_collider.enabled || m_freeSearchCooldown > 0.0f) return;

            Vector3 pos = useTransform ? transform.position : m_rb.position;
            Quaternion rot = useTransform ? transform.rotation : m_rb.rotation;
            if (WallPenetration(pos, rot) <= kWallOverlapTolerance)
            {
                m_wallEmbeddedTime = 0.0f;
                return;
            }
            if (!immediate && CurrentState == State.Flying)
            {
                m_wallEmbeddedTime += Time.fixedDeltaTime;
                if (m_wallEmbeddedTime < kFlyingEmbedGraceTime) return;
            }
            m_wallEmbeddedTime = 0.0f;

            StageArea area = DarumaMatch.Current != null ? DarumaMatch.Current.StageArea : null;
            if (area != null && !IsInArea(area, pos)) area = null;

            for (float d = kFreeSearchStep; d <= kFreeSearchRadius + 0.0001f; d += kFreeSearchStep)
            {
                int count = Mathf.Max(8, Mathf.CeilToInt(2.0f * Mathf.PI * d / kFreeSearchStep));
                for (int i = 0; i < count; i++)
                {
                    float a = 2.0f * Mathf.PI * i / count;
                    Vector3 p = pos + new Vector3(Mathf.Cos(a), 0.0f, Mathf.Sin(a)) * d;
                    if (area != null && !IsInArea(area, p)) continue;
                    if (WallPenetration(p, rot) > 0.0f) continue;
                    m_rb.position = p;
                    transform.position = p;
                    return;
                }
            }
            m_freeSearchCooldown = kFreeSearchRetryTime;
        }

        // 積み木が丸ごとステージの範囲内にあるか
        private static bool IsInArea(StageArea area, Vector3 pos)
        {
            Vector3 c = area.Clamp(pos, kRadius);
            return Mathf.Abs(c.x - pos.x) < 0.001f && Mathf.Abs(c.z - pos.z) < 0.001f;
        }

        // pos・rot に置いたとき、壁(ReflectWall)にめり込む一番深い距離(めり込まなければ 0)
        private float WallPenetration(Vector3 pos, Quaternion rot)
        {
            Vector3 half = new Vector3(kRadius, kHeight * 0.5f, kRadius);
            int count = Physics.OverlapBoxNonAlloc(pos, half, s_wallOverlaps, rot, ~0, QueryTriggerInteraction.Ignore);
            float deepest = 0.0f;
            for (int i = 0; i < count; i++)
            {
                Collider wall = s_wallOverlaps[i];
                if (wall == m_collider || wall.GetComponentInParent<ReflectWall>() == null) continue;
                if (Physics.ComputePenetration(m_collider, pos, rot, wall, wall.transform.position, wall.transform.rotation, out _, out float dist))
                {
                    deepest = Mathf.Max(deepest, dist);
                }
            }
            return deepest;
        }

        private void IgnoreTemporarily(Collider col)
        {
            if (col == null) return;
            Physics.IgnoreCollision(m_collider, col, true);
            m_ignored.Add(col);
            m_ignoreTimer = m_ignoreTime;
        }

        // この当たり判定とは今当たらないようにしているか(撃った本人・打ち返した本人など)
        public bool IsIgnoring(Collider col) => col != null && m_ignored.Contains(col);

        // 攻撃判定がなくなるまでの残り時間の予想(秒)。減速だけを考える(攻撃判定がなければ 0)
        public float HarmfulTimeLeft
        {
            get
            {
                if (!IsHarmful) return 0.0f;
                return m_params.TimeToSpeed(Speed, m_params.HarmlessSpeed);
            }
        }

        // 今当たらないようにしている相手(撃った本人など)に、さらに長く当たらないようにする
        public void ExtendIgnore(float time)
        {
            m_ignoreTimer = Mathf.Max(m_ignoreTimer, time);
        }

        // 指定した相手と time 秒以上当たらないようにする(壁際で出してキャラクターと重なった積み木など)
        // 当たらない時間は他の相手と共通。Launch / 積まれる / 崩れると元に戻る
        public void IgnoreFor(Collider col, float time)
        {
            if (col == null || m_isConsumed) return;
            if (!m_ignored.Contains(col)) IgnoreTemporarily(col);
            ExtendIgnore(time);
        }

        private void UpdateIgnore(float dt)
        {
            if (m_ignored.Count == 0) return;
            m_ignoreTimer -= dt;
            if (m_ignoreTimer <= 0.0f)
            {
                RestoreIgnore();
            }
        }

        private void RestoreIgnore()
        {
            foreach (var col in m_ignored)
            {
                if (col != null) Physics.IgnoreCollision(m_collider, col, false);
            }
            m_ignored.Clear();
        }

        private void ApplyColor()
        {
            var r = GetComponentInChildren<Renderer>();
            if (r == null) return;
            var mpb = new MaterialPropertyBlock();
            r.GetPropertyBlock(mpb);
            mpb.SetColor("_BaseColor", TumikiColorUtil.ToUnityColor(m_color));
            r.SetPropertyBlock(mpb);
        }
    }
}
