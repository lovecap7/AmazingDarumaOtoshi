using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Yurube
{
    // だるまおとしの必殺技「だるま疾走」(2026-12-11 suehara)
    //  1. 発動すると、一番近いステージ端へ移動する
    //  2. 端で止まり、スティックで向きを狙ってハンマー(または必殺技)ボタンで発射。反対側のステージ端まで高速で突っ切る
    //  3. 突っ切っている間に触れた敵は、ハンマーで殴られたときと同じく最下段を1段落とされる(首だけなら脱落)。1回の突進で同じ敵には1回だけ
    //  4. 効果時間のあいだは、端から何度でも突進できる。効果時間中は無敵(体を物理から外して動かす)
    // ステージ端 = その向きで、同じ高さの足場がある一番遠い所。移動・突進は壁・段差・穴があっても止まらず一直線に進む(2026-12-17)
    // 進む先に障害物があるときは、すり抜けずにその上を乗り越えて進む。穴の上は高さを保って飛び越える(2026-12-23。狙いの線も同じ道筋)
    // CPU は端に着いたら一番近い敵の方へ自動で撃つ
    // 動きと当たり判定はホストだけ。ネット対戦のクライアントには、技の区切り(狙い始めた・突進した・終わった)をホストから知らせて、
    // カットイン・狙いの線・突進の演出(藤原さんの DarumaotoshiDashVfx が状態を読む)を同じように出す(2026-12-29)。体の位置と向きは NetworkTransform で届く
    [RequireComponent(typeof(DarumaCharacter))]
    public class DarumaotoshiSpecial : MonoBehaviour, ISpecialAbility, INetSpecial
    {
        [Header("必殺技")]
        [Tooltip("技名(カットインに出す)")]
        [SerializeField] string m_specialName = "だるま疾走";
        [Tooltip("効果時間(秒)。この間、端から何度でも突進できる")]
        [SerializeField] float m_duration = 6.0f;
        [Tooltip("最初に一番近い端へ移動する速さ(m/秒)")]
        [SerializeField] float m_toEdgeSpeed = 75.0f;   // 2026-12-17 25 → 50(2倍)、12-23 50 → 75
        [Tooltip("突進の速さ(m/秒)")]
        [SerializeField] float m_dashSpeed = 90.0f;     // 2026-12-17 30 → 60(2倍)、12-23 60 → 90
        [Tooltip("突進の当たり判定の半径(m。体の中心から)")]
        [SerializeField] float m_hitRadius = 2.2f;      // 2026-12-17 1.0 → 1.8、12-23 1.8 → 2.2
        [Tooltip("足場の端から残す幅(m)")]
        [SerializeField] float m_edgeMargin = 0.6f;
        [Tooltip("CPU: 端に着いてから撃つまでの時間(秒)")]
        [SerializeField] float m_cpuAimDelay = 0.1f;    // 2026-12-17 0.35 → 0.1
        [SerializeField] Color m_color = new Color(0.97f, 0.82f, 0.24f);
        [Tooltip("発動・命中をConsoleに出す(テスト用)")]
        [SerializeField] bool m_logSpecial = true;

        enum State { Idle, ToEdge, Aim, Dash }

        // ネット対戦の知らせの番号(ホスト → クライアント)。発動のほかは、そのときの体の位置と残りの効果時間も送る
        const int kNetActivate = 0;        // 発動した
        const int kNetAim = 1;             // 端に着いて、狙い始めた
        const int kNetDash = 2;            // 突進を始めた
        const int kNetEnd = 3;             // 終わった
        const float kStep = 0.3f;          // 端を探すときの刻み(m)
        const float kMaxDistance = 80.0f;  // 端を探す最大の距離(m)
        const float kStepUp = 0.6f;        // 同じ高さの足場とみなす上の幅(m)
        const float kStepDown = 1.2f;      // 同じ高さの足場とみなす下の幅(m)
        const float kMinDash = 1.5f;       // これより短い突進は撃てない(外向きに狙ったとき)
        const float kVerticalRange = 2.5f; // 上下にこれ以上離れた敵には当たらない(m)
        const int kSearchDirections = 24;
        static Material s_lineMaterial;
        static readonly RaycastHit[] s_hits = new RaycastHit[32];

        DarumaCharacter m_character;
        SpecialGauge m_gauge;
        TrailRenderer m_trail;
        LineRenderer m_aimLine;

        State m_state = State.Idle;
        float m_endTime;
        float m_aimTime;
        int m_dashCount;
        Vector3 m_inward;                 // 端から内側への向き(狙いが無いときの向き)
        Vector3 m_dashDir;
        readonly List<Vector3> m_path = new List<Vector3>();
        readonly List<Vector3> m_aimPath = new List<Vector3>();
        int m_pathIndex;
        // 人: 移動中・突進中に押された発射ボタン(端に着いたらすぐ撃つ。2026-12-17)
        bool m_fireBuffered;
        readonly HashSet<DarumaCharacter> m_hitThisDash = new HashSet<DarumaCharacter>();

        public bool IsActive => m_state != State.Idle;
        public float RemainingSeconds => IsActive ? Mathf.Max(0.0f, m_endTime - Time.time) : 0.0f;
        public bool IsAiming => m_state == State.Aim;
        public bool IsDashing => m_state == State.Dash;

        void Awake()
        {
            m_character = GetComponent<DarumaCharacter>();
            m_gauge = GetComponent<SpecialGauge>();
            if (m_gauge == null) m_gauge = gameObject.AddComponent<SpecialGauge>();
        }

        void Update()
        {
            if (m_state == State.Idle)
            {
                if (m_trail != null) m_trail.emitting = false;
                if (m_gauge != null && IsLocalHuman() && SpecialInput.WasPressed(m_character)) TryActivate();
                return;
            }
            if (m_character == null || m_character.IsEliminated)
            {
                Finish();
                return;
            }
            if (SpecialNet.IsClient)
            {
                UpdateClient();   // クライアントは体を動かさない(位置はホストから届く)。届いた区切りで見た目だけ進める
                return;
            }

            float dt = Time.deltaTime;
            switch (m_state)
            {
                case State.ToEdge:
                    BufferFire();
                    if (MoveAlongPath(m_toEdgeSpeed * dt, false)) BeginAim();
                    break;
                case State.Aim:
                    UpdateAim(dt);
                    break;
                case State.Dash:
                    BufferFire();
                    if (MoveAlongPath(m_dashSpeed * dt, true))
                    {
                        if (Time.time >= m_endTime) Finish();
                        else BeginAim();
                    }
                    break;
            }
        }

        // 人: 移動中・突進中に発射ボタンが押されたら覚えておく(端に着いた瞬間に撃てるように。止まって押し直す間をなくす)
        void BufferFire()
        {
            if (IsCpu()) return;
            var source = m_character.CommandSource;
            if (source != null)
            {
                DarumaCommand cmd = source.ReadCommand();
                if (cmd.Sweep || cmd.Shot) m_fireBuffered = true;
            }
            if (SpecialInput.WasPressed(m_character)) m_fireBuffered = true;
        }

        bool IsLocalHuman()
        {
            if (DarumaMatch.Current == null) return true;   // ラボ
            foreach (var p in DarumaMatch.Current.Players)
                if (p.Character == m_character) return !p.IsCpu;
            return false;
        }

        bool IsCpu()
        {
            if (DarumaMatch.Current == null) return false;
            foreach (var p in DarumaMatch.Current.Players)
                if (p.Character == m_character) return p.IsCpu;
            return false;
        }

        //========================================
        // 発動
        //========================================

        // ラボ・CPU からも呼べる。発動できたら true
        public bool TryActivate()
        {
            if (m_state != State.Idle) return false;
            if (m_gauge == null || !m_gauge.IsFull) return false;
            if (m_character == null || !m_character.CanBeAffected) return false;
            if (m_character.IsSpecialLocked) return false;
            if (m_character.Hammer != null && m_character.Hammer.IsBusy) return false;

            // 足場の上にいないと撃てない(空中なら真下の足場を探す)
            if (!FindGround(m_character.transform.position, 8.0f, out Vector3 ground)) return false;
            if (!FindNearestEdge(ground, m_path)) return false;
            OverObstacles(m_path);

            m_gauge.Consume();
            SpecialNet.Send(m_character, this, kNetActivate, new[] { m_duration });
            Play(m_duration);

            // 体を物理から外して、自分で動かす(当たり判定なし = 無敵。落ちて脱落もしない)
            m_character.SetSuspended(true);
            m_character.SetInvincible(m_duration + 1.0f);
            m_pathIndex = 0;
            m_dashCount = 0;
            m_fireBuffered = false;
            m_state = State.ToEdge;
            Vector3 last = m_path[m_path.Count - 1];
            Vector3 inward = ground - last;   // (道筋を障害物の上に上げても、最後の点は端のまま)
            inward.y = 0.0f;
            m_inward = inward.sqrMagnitude > 0.01f ? inward.normalized : -m_character.transform.forward;

            if (m_logSpecial) Debug.Log($"[だるまおとし] 必殺技『{m_specialName}』発動: {m_duration:F1}秒 (端まで {PathLength(m_path):F1}m)", this);
            return true;
        }

        // カットイン・残像の線(ホストとクライアントで同じ)。cutIn: カットインを出すか(クライアントが途中から見始めたときは出さない)
        void Play(float duration, bool cutIn = true)
        {
            m_endTime = Time.time + duration;
            int blocks = m_character.Stack != null ? m_character.Stack.Count : 0;
            if (cutIn) SpecialCutIn.Show(m_specialName, m_color, null, m_character, null, blocks);
            EnsureVisuals();
            if (m_trail != null)
            {
                m_trail.Clear();
                m_trail.emitting = true;
            }
            // クライアントも端への移動から始める(ホストは TryActivate がこのあと入れる)
            if (SpecialNet.IsClient) m_state = State.ToEdge;
        }

        //========================================
        // ネット対戦(2026-12-29)
        //========================================

        // ホスト: 技の区切りを、そのときの体の位置・残りの効果時間といっしょにクライアントへ知らせる(通信していなければ何もしない)
        void SendStep(int ev)
        {
            Vector3 p = m_character.transform.position;
            SpecialNet.Send(m_character, this, ev, new[] { p.x, p.y, p.z, Mathf.Max(0.0f, m_endTime - Time.time) });
        }

        // クライアント: 届いた区切り。体の位置はなめらかにつなぐぶん少し遅れて映るので、体がその場所に着いてから切り替える
        // (突進は速く、2フレームずれただけで 3m ほど手前で止まったように見えてしまうため)
        struct NetStep
        {
            public int ev;
            public Vector3 pos;
            public float time;      // 届いた時刻(実時間)
        }
        const float kNetReach = 0.8f;      // ここまで近づいたら着いたとみなす(m)
        const float kNetStepWait = 0.2f;   // 着いたと分からなくても、届いてからこれだけたったら切り替える(秒)
        const float kNetEndGrace = 3.0f;   // 効果時間がこれだけ過ぎても終わりが届かなければ、自分で終わらせる(秒)
        readonly Queue<NetStep> m_netSteps = new Queue<NetStep>();
        float m_netStepDist = float.MaxValue;   // 先頭の区切りの場所までの、前のフレームの距離

        public void NetReceive(int ev, float[] v, TumikiBlock[] blocks)
        {
            if (ev == kNetActivate)
            {
                if (v.Length < 1) return;
                if (m_state != State.Idle) Finish();   // 前の技の終わりを待っている途中でも、新しい発動を優先する
                Play(v[0]);
                return;
            }
            if (v.Length < 4) return;
            if (ev != kNetEnd)
            {
                // 残り時間は区切りごとにホストに合わせ直す。カットインで時間が止まる長さは端末ごとに違うことがあり
                // (最初の1回だけ重いなど)、自分で数えるだけだと、ホストではまだ続いているのに終わったことにしてしまう
                if (m_state != State.Idle) m_endTime = Time.time + v[3];
                else Play(v[3], false);   // 発動を知らない(途中から見始めた人など): カットインなしで、ここから出す
            }
            else if (m_state == State.Idle) return;
            m_netSteps.Enqueue(new NetStep { ev = ev, pos = new Vector3(v[0], v[1], v[2]), time = Time.unscaledTime });
        }

        void UpdateClient()
        {
            // 1フレームに1つずつ進める(端に着いてすぐ次の突進をしたときも、着いた・飛び出したの両方の演出が出るように)
            if (m_netSteps.Count > 0)
            {
                NetStep step = m_netSteps.Peek();
                // 突進は端にいるときに始まるので待たない。ほかは体がその場所に着くのを待つ
                if (step.ev == kNetDash || Reached(step))
                {
                    m_netSteps.Dequeue();
                    m_netStepDist = float.MaxValue;
                    if (step.ev == kNetAim) BeginAim();
                    else if (step.ev == kNetDash) EnterDash();
                    else if (step.ev == kNetEnd) Finish();
                    if (m_state == State.Idle) return;
                }
            }
            if (Time.time >= m_endTime + kNetEndGrace)
            {
                Finish();
                return;
            }
            // 狙いの線: ホストが体を狙いの向きへ向けているので、届いた向きから同じ道筋を調べて引く
            if (m_state == State.Aim) ShowAim(m_character.transform.position, m_character.transform.forward);
        }

        // 体がその区切りの場所に着いたか(近づいていたのに離れ始めたら、着いて通り過ぎたとみなす)
        bool Reached(NetStep step)
        {
            Vector3 d = m_character.transform.position - step.pos;
            d.y = 0.0f;
            float dist = d.magnitude;
            bool passed = dist > m_netStepDist + 0.05f;
            m_netStepDist = dist;
            return dist <= kNetReach || passed || Time.unscaledTime - step.time >= kNetStepWait;
        }

        //========================================
        // 狙う(端で止まっている)
        //========================================

        void BeginAim()
        {
            // スティックを倒していないとき(と CPU の撃ち直し)の向き: ここから一番長く走れる向き(2026-12-17。
            // 発動した所と端の位置から求めると、端の近くで発動したときに外向きになり、撃てなくなることがあった)
            if (!SpecialNet.IsClient) m_inward = LongestDirection(m_character.transform.position, m_inward);
            m_state = State.Aim;
            m_aimTime = 0.0f;
            m_hitThisDash.Clear();
            if (m_aimLine != null) m_aimLine.enabled = true;
            SendStep(kNetAim);
        }

        // start から dir への道筋を調べて m_aimPath に入れ、狙いの線を引く。戻り値: 道筋の長さ(kMinDash より短ければ撃てない)
        float ShowAim(Vector3 start, Vector3 dir)
        {
            TraceToEdge(start, dir, m_aimPath);
            float length = PathLength(m_aimPath);
            if (length >= kMinDash) OverObstacles(m_aimPath);
            DrawAim(m_aimPath, length >= kMinDash);
            return length;
        }

        void UpdateAim(float dt)
        {
            m_aimTime += dt;
            if (Time.time >= m_endTime)
            {
                Finish();
                return;
            }

            bool cpu = IsCpu();
            Vector3 dir = m_inward;
            bool fire = false;
            if (cpu)
            {
                dir = CpuAimDirection();
                fire = m_aimTime >= m_cpuAimDelay;
            }
            else
            {
                // 体を止めている間はキャラが操作を読まないので、ここで読む
                var source = m_character.CommandSource;
                if (source != null)
                {
                    DarumaCommand cmd = source.ReadCommand();
                    Vector3 move = new Vector3(cmd.Move.x, 0.0f, cmd.Move.y);
                    if (move.sqrMagnitude > 0.09f) dir = move.normalized;
                    fire = cmd.Sweep || cmd.Shot;
                }
                if (SpecialInput.WasPressed(m_character)) fire = true;
                if (m_fireBuffered) fire = true;   // 突進中に押してあった
            }

            Vector3 start = m_character.transform.position;
            float length = ShowAim(start, dir);
            FaceTo(dir);

            if (!fire) return;
            m_fireBuffered = false;
            if (length < kMinDash)
            {
                // 外向きに狙ったときは撃てない(押してあったボタンも捨てる)。CPU は内側へ撃ち直す
                if (!cpu) return;
                TraceToEdge(start, m_inward, m_aimPath);
                if (PathLength(m_aimPath) < kMinDash) return;
                OverObstacles(m_aimPath);
                dir = m_inward;
            }
            BeginDash(dir);
        }

        // CPU: 一番近い敵の方(撃っても短すぎるなら内側)
        Vector3 CpuAimDirection()
        {
            Vector3 self = m_character.transform.position;
            Vector3 best = m_inward;
            float bestSqr = float.MaxValue;
            DarumaMatch match = DarumaMatch.Current;
            foreach (var other in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
            {
                if (other == null || other == m_character || other.IsEliminated) continue;
                if (match != null && match.IsFriendly(m_character, other)) continue;
                Vector3 d = other.transform.position - self;
                d.y = 0.0f;
                if (d.sqrMagnitude < 0.01f || d.sqrMagnitude >= bestSqr) continue;
                bestSqr = d.sqrMagnitude;
                best = d.normalized;
            }
            return best;
        }

        //========================================
        // 突進
        //========================================

        void BeginDash(Vector3 dir)
        {
            m_path.Clear();
            m_path.AddRange(m_aimPath);
            m_pathIndex = 0;
            m_dashDir = dir;
            m_dashCount++;
            m_hitThisDash.Clear();
            EnterDash();
            // 端から端までの時間より効果時間が短くても、走り切るまで無敵を延ばす
            float travel = PathLength(m_path) / Mathf.Max(1.0f, m_dashSpeed);
            m_character.SetInvincible(Mathf.Max(m_endTime - Time.time, travel) + 1.0f);
            SendStep(kNetDash);
        }

        // 突進中の状態にする(ホストとクライアントで同じ)
        void EnterDash()
        {
            m_state = State.Dash;
            if (m_aimLine != null) m_aimLine.enabled = false;
        }

        // 道筋に沿って distance だけ進む。端に着いたら true。hit: 通った線上の敵に当てるか
        bool MoveAlongPath(float distance, bool hit)
        {
            Vector3 pos = m_character.transform.position;
            while (distance > 0.0f && m_pathIndex < m_path.Count)
            {
                Vector3 target = m_path[m_pathIndex];
                Vector3 to = target - pos;
                float len = to.magnitude;
                if (len <= distance)
                {
                    if (hit) HitAlong(pos, target);
                    pos = target;
                    distance -= len;
                    m_pathIndex++;
                }
                else
                {
                    Vector3 next = pos + to / len * distance;
                    if (hit) HitAlong(pos, next);
                    Vector3 flat = to;
                    flat.y = 0.0f;
                    if (flat.sqrMagnitude > 0.0001f) FaceTo(flat.normalized);
                    pos = next;
                    distance = 0.0f;
                }
            }
            m_character.Teleport(pos, 0.0f);
            return m_pathIndex >= m_path.Count;
        }

        // 線分 a→b の近くにいる敵に1回ずつ当てる(ハンマーで殴られたときと同じく最下段を1段)
        void HitAlong(Vector3 a, Vector3 b)
        {
            DarumaMatch match = DarumaMatch.Current;
            float reach = m_hitRadius + DarumaCharacter.kBodyRadius;
            float launchSpeed = m_character.Hammer != null && m_character.Hammer.Params != null ? m_character.Hammer.Params.SweepLaunchSpeed : 30.0f;
            foreach (var other in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
            {
                if (other == null || other == m_character || other.IsEliminated) continue;
                if (m_hitThisDash.Contains(other)) continue;
                if (match != null && match.IsFriendly(m_character, other)) continue;
                Vector3 p = other.transform.position;
                if (Mathf.Abs(p.y - b.y) > kVerticalRange) continue;
                if (DistanceToSegmentXZ(p, a, b) > reach) continue;

                m_hitThisDash.Add(other);
                Vector3 dir = m_dashDir;
                bool damaged = other.KnockBottom(dir, launchSpeed, m_character, out TumikiBlock knocked);
                // 突進で抜いた段が弾になって誰かに当たっても、パッシブ(2段抜きのスタック)には数えない
                if (knocked != null) MarkUltBlock(knocked);
                if (damaged)
                {
                    m_character.OnDealtDamage();
                    other.StartHitStop(0.08f, 0.1f, 0.1f);
                }
                Vector3 point = p + Vector3.up * 0.25f;
                DarumaHammer.RaiseHit(new HammerHitInfo(m_character.Hammer, m_character, other, point, damaged, 0));
                if (m_logSpecial) Debug.Log($"[だるまおとし] 突進{m_dashCount}回目: {other.name} に命中 (段を落とした={damaged})", this);
            }
        }

        // 突進で抜いた段(弾になって飛んでいる間)。パッシブはこの弾の命中を数えない
        const float kUltBlockSeconds = 3.0f;
        static readonly Dictionary<TumikiBlock, float> s_ultBlocks = new Dictionary<TumikiBlock, float>();
        static readonly List<TumikiBlock> s_ultBlockDead = new List<TumikiBlock>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_ultBlocks.Clear();

        static void MarkUltBlock(TumikiBlock block)
        {
            // 古くなったもの・消えたものを捨ててから足す
            s_ultBlockDead.Clear();
            foreach (var pair in s_ultBlocks)
                if (pair.Key == null || Time.time - pair.Value > kUltBlockSeconds) s_ultBlockDead.Add(pair.Key);
            foreach (var b in s_ultBlockDead) s_ultBlocks.Remove(b);
            s_ultBlocks[block] = Time.time;
        }

        // その積み木は、だるまおとしの必殺技の突進で抜かれて飛んでいるものか
        public static bool IsUltBlock(TumikiBlock block) =>
            block != null && s_ultBlocks.TryGetValue(block, out float t) && Time.time - t <= kUltBlockSeconds;

        static float DistanceToSegmentXZ(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector2 pp = new Vector2(p.x, p.z), aa = new Vector2(a.x, a.z), bb = new Vector2(b.x, b.z);
            Vector2 ab = bb - aa;
            float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector2.Dot(pp - aa, ab) / ab.sqrMagnitude) : 0.0f;
            return Vector2.Distance(pp, aa + ab * t);
        }

        void FaceTo(Vector3 dir)
        {
            if (dir.sqrMagnitude < 0.0001f) return;
            Quaternion rot = Quaternion.LookRotation(dir, Vector3.up);
            m_character.transform.rotation = rot;
            if (m_character.Rigidbody != null) m_character.Rigidbody.rotation = rot;
        }

        //========================================
        // 終わり
        //========================================

        // notify: ネット対戦のクライアントに終わりを知らせるか(部品が消えるときは知らせない)
        void Finish(bool notify = true)
        {
            bool wasActive = m_state != State.Idle;
            m_state = State.Idle;
            m_netSteps.Clear();
            m_netStepDist = float.MaxValue;
            if (m_aimLine != null) m_aimLine.enabled = false;
            if (m_trail != null) m_trail.emitting = false;
            if (!wasActive || m_character == null || SpecialNet.IsClient) return;
            if (notify) SendStep(kNetEnd);
            m_character.SetSuspended(false);
            if (m_character.Rigidbody != null && !m_character.Rigidbody.isKinematic) m_character.Rigidbody.linearVelocity = Vector3.zero;
            m_character.SetInvincible(0.5f);
            if (m_logSpecial) Debug.Log($"[だるまおとし] 必殺技おわり (突進 {m_dashCount}回)", this);
        }

        void OnDisable() => Finish(false);

        //========================================
        // ステージ端を探す
        //========================================

        // start から一番長く走れる向き(どの向きにも走れなければ fallback)
        Vector3 LongestDirection(Vector3 start, Vector3 fallback)
        {
            var tmp = new List<Vector3>();
            float best = kMinDash;
            Vector3 bestDir = fallback;
            for (int i = 0; i < kSearchDirections; i++)
            {
                float a = 2.0f * Mathf.PI * i / kSearchDirections;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0.0f, Mathf.Sin(a));
                TraceToEdge(start, dir, tmp);
                float len = PathLength(tmp);
                if (len <= best) continue;
                best = len;
                bestDir = dir;
            }
            return bestDir;
        }

        // 一番近い端までの道筋
        bool FindNearestEdge(Vector3 start, List<Vector3> path)
        {
            var tmp = new List<Vector3>();
            float best = float.MaxValue;
            path.Clear();
            for (int i = 0; i < kSearchDirections; i++)
            {
                float a = 2.0f * Mathf.PI * i / kSearchDirections;
                Vector3 dir = new Vector3(Mathf.Cos(a), 0.0f, Mathf.Sin(a));
                TraceToEdge(start, dir, tmp);
                float len = PathLength(tmp);
                if (len >= best) continue;
                best = len;
                path.Clear();
                path.AddRange(tmp);
            }
            return path.Count > 0;
        }

        // start から dir へ、まっすぐ反対側のステージ端まで進む道筋。path[0] = start、path[1] = 行き先
        // 地形はすべて貫通する(2026-12-17): 壁・段差・穴があっても止まらず、その向きで
        // 「start と同じ高さの足場」がある一番遠い所(端から m_edgeMargin 残す)まで、高さを変えずに一直線に進む
        void TraceToEdge(Vector3 start, Vector3 dir, List<Vector3> path)
        {
            path.Clear();
            path.Add(start);
            dir.y = 0.0f;
            if (dir.sqrMagnitude < 0.0001f) return;
            dir.Normalize();
            // まず、真下と進む向きの少し先に足場がある所を、手前から順に集める
            s_candidates.Clear();
            int steps = Mathf.CeilToInt(kMaxDistance / kStep);
            for (int i = 1; i <= steps; i++)
            {
                Vector3 next = start + dir * (kStep * i);
                if (!GroundNear(next, start.y, out float y)) continue;
                if (!GroundNear(next + dir * m_edgeMargin, start.y, out _)) continue;
                s_candidates.Add(new Vector3(next.x, y, next.z));
            }
            // 遠い方から、立っても安全な所(まわりにも足場があり、体が壁・地形に重ならない)を探す
            // (必殺技が終わって体が物理に戻ったとき、足場のふちから落ちたり、壁の中から押し出されたりしないように)
            for (int i = s_candidates.Count - 1; i >= 0; i--)
            {
                if (!IsSafeSpot(s_candidates[i], start.y)) continue;
                path.Add(s_candidates[i]);
                return;
            }
        }

        static readonly List<Vector3> s_candidates = new List<Vector3>();
        static readonly Collider[] s_overlaps = new Collider[16];
        const float kBodyHeight = 1.2f;   // 重なりを調べる体の高さ(m)

        // pos に立っても安全か: まわり(m_edgeMargin)の8方向にも同じ高さの足場があり、体が壁・地形に重ならない
        bool IsSafeSpot(Vector3 pos, float refY)
        {
            for (int k = 0; k < 8; k++)
            {
                float a = k * Mathf.PI * 0.25f;
                Vector3 around = pos + new Vector3(Mathf.Cos(a), 0.0f, Mathf.Sin(a)) * m_edgeMargin;
                if (!GroundNear(around, refY, out _)) return false;
            }
            float r = DarumaCharacter.kBodyRadius;
            Vector3 bottom = pos + Vector3.up * (r + 0.05f);
            Vector3 top = pos + Vector3.up * Mathf.Max(r + 0.05f, kBodyHeight - r);
            int count = Physics.OverlapCapsuleNonAlloc(bottom, top, r, s_overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
                if (!IsIgnored(s_overlaps[i])) return false;
            return true;
        }

        //========================================
        // 障害物の上を通る道筋(2026-12-23)
        //========================================

        const float kMaxClimb = 6.0f;   // これより高い障害物は乗り越えない(すり抜ける)(m)
        const float kRampSlope = 1.2f;  // 上り下りの傾き(横に1m進むあいだに上がる高さ。m)
        const float kClearance = 0.05f; // 障害物の上面から浮かせる高さ(m)
        const float kObstacleMin = 0.15f; // 足場からこれより高い面を障害物とみなす(m)
        static float[] s_heights = new float[512];
        static readonly List<Vector3> s_surface = new List<Vector3>();

        // path(start → 行き先の2点)を、間にある障害物の上を通る道筋に置き換える
        // 障害物の手前から坂のように上り、上面を通って、向こう側で下りる。穴の上は高さを保つ
        void OverObstacles(List<Vector3> path)
        {
            if (path.Count != 2) return;
            Vector3 a = path[0], b = path[1];
            Vector3 flat = b - a;
            flat.y = 0.0f;
            float dist = flat.magnitude;
            int n = Mathf.Max(1, Mathf.CeilToInt(dist / kStep));
            if (s_heights.Length < n + 1) s_heights = new float[Mathf.NextPowerOfTwo(n + 1)];
            float step = dist / n;

            // 1. 各点の真下の上面の高さ(体の太さぶんの球で調べる。下の足場より低くはしない)
            bool any = false;
            for (int i = 0; i <= n; i++)
            {
                float t = (float)i / n;
                Vector3 p = Vector3.Lerp(a, b, t);
                float h = TopSurface(p, p.y);
                s_heights[i] = h;
                if (h > p.y + 0.02f) any = true;
            }
            if (!any) return;   // 障害物なし: 一直線のまま

            // 2. 障害物の手前・向こうを坂にする(前から・後ろからの2回で、各点を「近くの高い所 − 距離×傾き」以上にする)
            float drop = step * kRampSlope;
            for (int i = 1; i <= n; i++) s_heights[i] = Mathf.Max(s_heights[i], s_heights[i - 1] - drop);
            for (int i = n - 1; i >= 0; i--) s_heights[i] = Mathf.Max(s_heights[i], s_heights[i + 1] - drop);
            // 始まりと行き先は、今の足元の高さのまま(坂は2点目から)
            s_heights[0] = a.y;
            s_heights[n] = b.y;

            // 3. 点にして、傾きが変わる所だけ残す
            s_surface.Clear();
            for (int i = 0; i <= n; i++)
            {
                Vector3 p = Vector3.Lerp(a, b, (float)i / n);
                p.y = s_heights[i];
                if (i > 0 && i < n)
                {
                    float before = s_heights[i] - s_heights[i - 1];
                    float after = s_heights[i + 1] - s_heights[i];
                    if (Mathf.Abs(after - before) < 0.005f) continue;
                }
                s_surface.Add(p);
            }
            path.Clear();
            path.AddRange(s_surface);
        }

        // pos の真上から見た、一番上の面の高さ(baseY より上、baseY + kMaxClimb まで。なければ baseY)
        float TopSurface(Vector3 pos, float baseY)
        {
            float r = DarumaCharacter.kBodyRadius * 0.8f;
            Vector3 origin = new Vector3(pos.x, baseY + kMaxClimb + r, pos.z);
            int count = Physics.SphereCastNonAlloc(origin, r, Vector3.down, s_hits, kMaxClimb + r, ~0, QueryTriggerInteraction.Ignore);
            float best = baseY;
            for (int i = 0; i < count; i++)
            {
                var col = s_hits[i].collider;
                // キャラ・積み木と見えない壁のほかは、壊せる物・動く物も乗り越える
                if (col == null || IsInvisibleWall(col)) continue;
                if (col.GetComponentInParent<DarumaCharacter>() != null || col.GetComponentInParent<TumikiBlock>() != null) continue;
                if (s_hits[i].distance <= 0.0f) continue;   // 球が始めから重なっている(kMaxClimb より高い物)
                if (s_hits[i].point.y < baseY + kObstacleMin) continue;   // 足場そのもの・小さな段差
                float y = s_hits[i].point.y + kClearance;
                if (y > best) best = y;
            }
            return best;
        }

        // ステージの外側を囲む見えない壁(乗り越えない)
        static bool IsInvisibleWall(Collider col) => col.name.Contains("InvWall");

        static float PathLength(List<Vector3> path)
        {
            float len = 0.0f;
            for (int i = 1; i < path.Count; i++) len += Vector3.Distance(path[i - 1], path[i]);
            return len;
        }

        // pos の真下(refY の近く)に足場があるか。y: 足場の高さ
        bool GroundNear(Vector3 pos, float refY, out float y)
        {
            y = refY;
            Vector3 origin = new Vector3(pos.x, refY + kStepUp + 0.4f, pos.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, s_hits, kStepUp + 0.4f + kStepDown, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                if (IsIgnored(s_hits[i].collider)) continue;
                if (s_hits[i].point.y > best) best = s_hits[i].point.y;
            }
            if (float.IsNegativeInfinity(best)) return false;
            if (best - refY > kStepUp) return false;   // 高い段差 = 壁
            y = best;
            return true;
        }

        bool FindGround(Vector3 pos, float depth, out Vector3 ground)
        {
            ground = pos;
            int count = Physics.RaycastNonAlloc(pos + Vector3.up * 0.5f, Vector3.down, s_hits, depth, ~0, QueryTriggerInteraction.Ignore);
            float best = float.NegativeInfinity;
            for (int i = 0; i < count; i++)
            {
                if (IsIgnored(s_hits[i].collider)) continue;
                if (s_hits[i].point.y > best) best = s_hits[i].point.y;
            }
            if (float.IsNegativeInfinity(best)) return false;
            ground = new Vector3(pos.x, best, pos.z);
            return true;
        }

        // 足場・壁に数えない物(キャラクター・積み木・動く物・ハンマーで壊せる物)
        bool IsIgnored(Collider col)
        {
            if (col == null) return true;
            if (col.GetComponentInParent<DarumaCharacter>() != null) return true;
            if (col.GetComponentInParent<TumikiBlock>() != null) return true;
            if (col.GetComponentInParent<IHammerBreakable>() != null) return true;
            var rb = col.attachedRigidbody;
            return rb != null && !rb.isKinematic;
        }

        //========================================
        // 見た目
        //========================================

        void EnsureVisuals()
        {
            if (s_lineMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                s_lineMaterial = new Material(shader);
            }
            if (m_trail == null)
            {
                var go = new GameObject("DarumaotoshiTrail");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = Vector3.up * 0.4f;
                m_trail = go.AddComponent<TrailRenderer>();
                m_trail.sharedMaterial = s_lineMaterial;
                m_trail.time = 0.3f;
                m_trail.minVertexDistance = 0.1f;
                m_trail.widthCurve = new AnimationCurve(new Keyframe(0.0f, 1.2f), new Keyframe(1.0f, 0.0f));
                m_trail.startColor = new Color(m_color.r, m_color.g, m_color.b, 0.8f);
                m_trail.endColor = new Color(m_color.r, m_color.g, m_color.b, 0.0f);
                m_trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_trail.receiveShadows = false;
                m_trail.emitting = false;
            }
            if (m_aimLine == null)
            {
                var go = new GameObject("DarumaotoshiAim");
                m_aimLine = go.AddComponent<LineRenderer>();
                m_aimLine.sharedMaterial = s_lineMaterial;
                m_aimLine.useWorldSpace = true;
                m_aimLine.widthMultiplier = 0.25f;
                m_aimLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                m_aimLine.receiveShadows = false;
                m_aimLine.enabled = false;
            }
        }

        // 狙っている道筋を地面に線で出す(撃てない向きは赤)
        void DrawAim(List<Vector3> path, bool ok)
        {
            if (m_aimLine == null) return;
            m_aimLine.enabled = true;
            m_aimLine.positionCount = path.Count;
            for (int i = 0; i < path.Count; i++) m_aimLine.SetPosition(i, path[i] + Vector3.up * 0.08f);
            float pulse = 0.6f + 0.4f * Mathf.Sin(Time.time * 12.0f);
            Color c = ok ? m_color : new Color(1.0f, 0.25f, 0.2f);
            m_aimLine.startColor = new Color(c.r, c.g, c.b, 0.9f * pulse);
            m_aimLine.endColor = new Color(c.r, c.g, c.b, 0.25f);
        }

        void OnDestroy()
        {
            if (m_aimLine != null) Destroy(m_aimLine.gameObject);
        }

        // 試合中だけ、画面左下にゲージを出す(ラボはラボUI側で表示する)
        void OnGUI()
        {
            string status = null;
            if (m_state == State.Aim) status = $"AIM {RemainingSeconds:F1}s";
            else if (m_state != State.Idle) status = $"DASH {RemainingSeconds:F1}s";
            SpecialGaugeHUD.Draw(m_gauge, m_character, status);
        }
    }
}
