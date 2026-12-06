using UnityEngine;

namespace Nakahira
{
    // 状態「殴る」:近くの相手に近づいて薙ぎ払いで叩く
    //  入る  :無敵でない生存者が道の距離 MeleeEnterDistance 以内にいて、段数の差が −FleeStackGap より大きい
    //  中身  :間合いまで近づいて振る(振る間隔をあける)/相手の振りはジャンプでかわして着地後すぐ反撃/
    //          回り込む(間合いの中で相手を右側に置くように横へ動きながら振る/振られたら跳びながら相手の背中側へ回る)/
    //          すぐそばの安全な積み木は拾う/逃げた相手は少しだけ追う
    //  焦り  :集中度の割合が高いほど、ハンマーを連打する・届かない/当たらない時にも振る・意味もなく跳ぶ・かわすのが遅れる
    //  首だけ:自分が 0 段(一撃でやられる)なら、相手が背を向けている(相手のハンマーが届かない角度にいる)ときだけ殴りに行く。
    //          途中で振り向かれたら、相手の間合いの外まで離れてやめる
    //  終わる:差が開いて不利になった・相手が離れた(MeleeChaseDistance・MeleeChaseTime)・相手が幽霊/復活待ち/無敵になった
    public class CpuMeleeState : CpuState
    {
        // 相手の動きを先読みする時間(秒)
        const float kLeadTime = 0.15f;
        // 正面からこの角度(度)以内に相手がいれば振る(ハンマーは左右 110° まで届く。横へ動きながら右の相手を叩けるように)
        internal const float kSwingAngle = 100.0f;
        // 相手の振り始めから、この時間(秒)以内ならかわす(それより後に気づいても間に合わない)
        const float kDodgeWindow = 0.15f;
        // 間合いの中で向きを合わせるための、ごく小さい移動入力(止まっていると向きが変わらないため)
        const float kTurnInput = 0.05f;
        // 拾う積み木と相手の間合いの間に空ける余裕(m)
        const float kPickupSafety = 0.5f;
        // 跳んでからこの時間(秒)は、接地して見えても空中として扱う(物理が進むまで接地のままに見えるため)
        const float kJustJumpedTime = 0.2f;

        // 回り込んで目指す、相手の正面からの角度(度。相手のハンマーは正面の左右 110° までしか届かない)
        const float kBackTargetAngle = 150.0f;
        // 相手の段数が減ったのが、自分が振ってからこの時間(秒)以内なら、自分の一撃で減ったとみなす
        const float kKnockAttributionTime = 0.4f;
        // 振る前に向き直すとき、相手を正面から右へこの角度(度)に置く(ハンマーは右から振るので早く当たる)
        const float kSwingBearing = 45.0f;
        // 横へ動くとき、間合いからのずれを前後に直す強さ
        const float kStrafeRadialGain = 2.0f;
        // 横へ動く先に床があるか確かめる距離(m)
        const float kStrafeLookAhead = 0.8f;
        // 自分が首だけのとき、振り向かれたら相手の間合いからこの距離(m)だけ外まで離れてからやめる
        const float kExposedRetreatMargin = 1.0f;
        // かわすジャンプで下がるときの移動入力の大きさ(少しだけ下がる。着地後すぐ反撃できる距離に残る)
        const float kDodgeBackInput = 0.4f;
        // 跳んでから、ハンマーの当たる高さより上に上がりきるまでの時間(秒。ジャンプの上がる速さ + 物理の 1 ステップ)
        const float kJumpClearTime = 0.05f;
        // 読みジャンプ:相手の正面からこの角度(度)以内なら、一番跳びやすい
        const float kReadJumpFullAngle = 45.0f;

        readonly CpuPickupMotor m_pickup = new CpuPickupMotor();
        readonly CpuPathFollower m_route = new CpuPathFollower();
        MatchPlayer m_target;
        float m_nextSwingTime;
        float m_chaseTime;
        // 狙う相手を選び直すまでの時間(追っている途中の乗り換え)
        float m_retargetTimer;
        bool m_lastTargetSweeping;
        float m_targetSwingStart = -1.0f;
        // 最後に振った時刻と、相手の段数(自分の一撃で 1段 → 0段にしたかを見る)
        float m_lastSwingTime = -1.0f;
        int m_lastTargetStack = -1;
        // かわすジャンプをする時刻(しなければ負)と、跳んだ時刻
        float m_dodgeTime = -1.0f;
        float m_dodgeJumpTime = -1.0f;
        // かわしたあと、着地したらすぐ反撃する
        bool m_counterReady;
        // 次の1回を、横へ動きながら振るか(振るたびに StrafeChance で決め直す)
        bool m_circling;
        // 次の1回を、焦って雑に振るか(振るたびに焦りの強さで決め直す)
        // 雑に振る番は、相手が跳んでいても・自分が跳んでいても・届かなくても・向きが合わなくても振ってしまう
        bool m_sloppy;
        // かわすジャンプの最中に、相手の背中側へ回り込むか
        bool m_dodgeCircle;
        // 回り込まないときに、跳びながら動く向き(横へずれる・少し下がる。m_hasDodgeMove が false なら真上に跳ぶ)
        bool m_hasDodgeMove;
        Vector2 m_dodgeMove;
        // 読みジャンプ:前のフレームで相手のハンマーの脅威の中にいたか・跳ぶと決めた時刻(なければ負)・次に読みで跳べる時刻
        bool m_wasThreatened;
        float m_readJumpTime = -1.0f;
        float m_readJumpCooldownUntil;

        public override string Name => "殴る";
        public override CpuPathFollower Route => m_route;
        public MatchPlayer Target => m_target;

        public override float Evaluate(CpuContext c)
        {
            // 殴っている最中は、続けられる間は続けたい
            // きだるの黄金化中は、積むより攻めを選ぶ(逃げずに攻め続ける)
            float score = c.IsGolden ? c.Params.GoldenAttackScore : c.Params.MeleeScore;
            if (m_target != null && CanContinue(c, c.Perception.Find(m_target))) return score;
            return ChooseTarget(c) != null ? score : 0.0f;
        }

        public override float Threshold(CpuContext c) => c.Params.MeleeThreshold;

        public override void Enter(CpuContext c)
        {
            CpuOpponent o = ChooseTarget(c);
            m_target = o != null ? o.Player : null;
            m_chaseTime = 0.0f;
            m_retargetTimer = 0.0f;
            m_dodgeTime = -1.0f;
            m_counterReady = false;
            m_lastTargetSweeping = false;
            m_lastTargetStack = o != null ? o.StackCount : -1;
            m_dodgeCircle = false;
            m_hasDodgeMove = false;
            m_wasThreatened = false;
            m_readJumpTime = -1.0f;
            RollCircling(c);
            m_pickup.Clear();
            m_route.Clear();
        }

        public override void Exit(CpuContext c)
        {
            // 相手が間合いの外へ逃げて終わったなら覚えておく(撃つの「追い撃ち」で使う)
            CpuOpponent o = m_target != null && c.Self != null ? c.Perception.Find(m_target) : null;
            if (o != null && !o.IsGhost && o.FlatDistance > c.Self.Hammer.CharacterHitDistance)
            {
                c.FledTarget = m_target;
                c.FledTime = Time.time;
            }
            m_target = null;
            m_pickup.Clear();
            m_route.Clear();
        }

        public override bool Tick(CpuContext c, ref DarumaCommand cmd)
        {
            CpuOpponent o = m_target != null ? c.Perception.Find(m_target) : null;
            if (!CanContinue(c, o)) return false;
            o = Retarget(c, o);

            // 首だけなのに相手がこちらを向いている:うかつに打ち合わず、相手の間合いの外まで離れる
            // (離れ切ったら CanContinue が false になって終わる。相手の振りはかわす)
            if (IsExposed(c, o))
            {
                UpdateDodge(c, o, ref cmd);
                Retreat(c, o, ref cmd);
                return true;
            }

            // 自分が相手を 1段 → 0段(首だけ)にした瞬間:あと一撃に夢中になる(集中度を足す)
            if (m_lastTargetStack >= 1 && o.StackCount == 0 && Time.time - m_lastSwingTime < kKnockAttributionTime)
            {
                c.AddLoad(c.Params.AttentionOnKnockToZero);
            }
            m_lastTargetStack = o.StackCount;

            CpuParams p = c.Params;
            DarumaCharacter self = c.Self;
            float reach = self.Hammer.CharacterHitDistance;
            float range = reach * p.MeleeRangeRatio;
            float dist = o.FlatDistance;

            // 追っている時間(間合いの外にいる時間)
            m_chaseTime = dist > reach ? m_chaseTime + c.DeltaTime : 0.0f;

            UpdateDodge(c, o, ref cmd);

            // 焦り:意味もなく跳んでしまう(疲れは足さない)
            float panic = Panic(c);
            if (!cmd.Jump && self.IsGrounded && Time.time - m_dodgeJumpTime >= kJustJumpedTime
                && Random.value < panic * p.PanicJumpRate * c.DeltaTime)
            {
                cmd.Jump = true;
                m_dodgeJumpTime = Time.time;
            }

            // 跳んだ直後は、物理が進むまで接地のままに見えるので、少しの間は空中として扱う
            bool justJumped = Time.time - m_dodgeJumpTime < kJustJumpedTime;
            if (cmd.Jump || !self.IsGrounded || justJumped)
            {
                // 雑に振る番なら、空中でも振ってしまう(空中で振っても当たらない)
                if (m_sloppy) TrySwing(c, o, reach, false, ref cmd);
                bool jump = cmd.Jump;
                bool sweep = cmd.Sweep;
                // かわしている最中:相手の背中側へ回り込む/すぐそばの安全な積み木の上に降りる/相手の方を向く
                if (m_dodgeCircle && MoveToBack(c, o, range, ref cmd)) { }
                else if (TryPickupNearby(c, o, ref cmd)) { }
                else if (m_hasDodgeMove) cmd.Move = m_dodgeMove;
                else Face(c, o.Position, ref cmd);
                cmd.Jump |= jump;
                cmd.Sweep |= sweep;
                return true;
            }
            m_dodgeCircle = false;
            m_hasDodgeMove = false;

            // 着地した:かわしたあとなら、空振りした相手にすぐ反撃する
            bool counter = m_counterReady;
            m_counterReady = false;

            if (TrySwing(c, o, reach, counter, ref cmd)) return true;
            // 反撃したいのに向きが合っていなければ、次のフレームで振れるよう向き直す
            if (counter && dist <= reach)
            {
                m_counterReady = true;
                Face(c, o.Position, ref cmd);
                return true;
            }

            // 振れる時なのに向きが合わず振れなかった:相手を右前に置く向きへ向き直す(右の相手にはすぐ当たる)
            if (Time.time >= m_nextSwingTime && !self.Hammer.IsBusy && dist <= reach)
            {
                Face(c, c.Position + Quaternion.AngleAxis(-kSwingBearing, Vector3.up) * (o.Position - c.Position), ref cmd);
                return true;
            }

            // 相手が振っていなければ、すぐそばの安全な積み木を拾う
            if (!o.IsSweeping && TryPickupNearby(c, o, ref cmd)) return true;

            // 回り込む:間合いの中で、相手を自分の右側に置くように横へ動き続ける(振ればすぐ当たる。相手は向き直り続ける)
            if (m_circling && dist <= reach && Strafe(c, o, range, ref cmd)) return true;

            // 間合いまで近づく(相手の動きを先読みする)。間合いの中では向きだけ合わせる
            Vector3 predicted = o.Position + o.Velocity * kLeadTime;
            if (dist > range) ApproachTo(c, predicted, ref cmd);
            else Face(c, predicted, ref cmd);
            return true;
        }

        //========================================
        // 回り込む
        //========================================

        // 次の1回を、横へ動きながら振るか・焦って雑に振るか決める
        private void RollCircling(CpuContext c)
        {
            m_circling = Random.value < c.Params.StrafeChance;
            m_sloppy = Random.value < Panic(c);
        }

        // 焦り(0〜1)。CpuContext.Panic と同じ
        private static float Panic(CpuContext c) => c.Panic;

        // 相手の正面から見た自分の角度(度。相手の右が +、左が −。相手のハンマーは右から左へ振る)
        private static float BearingFromOpponent(CpuContext c, CpuOpponent o, out Vector3 forward)
        {
            forward = o.Character.transform.forward;
            forward.y = 0.0f;
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 rel = c.Position - o.Position;
            rel.y = 0.0f;
            return Vector3.SignedAngle(forward, rel, Vector3.up);
        }

        // 回る向き:今いる側から背中へ回る。正面付近なら相手の左側(ハンマーが最後に来る側)から回る
        private static float CircleSide(float bearing)
        {
            return bearing > 5.0f ? 1.0f : -1.0f;
        }

        // 間合い(range)を保ちながら、相手を自分の右側に置くように横へ動く(進む向きの右に相手がいる)
        // 自分のハンマーは右から左へ振るので、右にいる相手にはすぐ当たる(相手がかわす間がない)
        // 横に床がなければ反対向きに動く。どちらにも動けなければ false
        private bool Strafe(CpuContext c, CpuOpponent o, float range, ref DarumaCommand cmd)
        {
            Vector3 toOpponent = o.Position - c.Position;
            toOpponent.y = 0.0f;
            float dist = toOpponent.magnitude;
            if (dist < 0.01f) return false;
            toOpponent /= dist;

            // 進む向き(相手が右に来る向き)と、間合いを保つための前後の補正
            Vector3 tangent = Vector3.Cross(toOpponent, Vector3.up);
            Vector3 radial = toOpponent * Mathf.Clamp((dist - range) * kStrafeRadialGain, -1.0f, 1.0f);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Vector3 dir = (tangent + radial).normalized;
                if (CpuSensor.HasGround(c.Position + dir * kStrafeLookAhead, c.Params.GroundProbeDepth))
                {
                    cmd.Move = new Vector2(dir.x, dir.z);
                    return true;
                }
                // こちら側は床がない(奈落ぎわ):反対向きに回る
                tangent = -tangent;
            }
            return false;
        }

        // 相手の背中側(自分の間合いの距離)へまっすぐ向かう(かわすジャンプの最中に使う)
        private bool MoveToBack(CpuContext c, CpuOpponent o, float range, ref DarumaCommand cmd)
        {
            float bearing = BearingFromOpponent(c, o, out Vector3 forward);
            float side = CircleSide(bearing);
            for (int attempt = 0; attempt < 2; attempt++)
            {
                Vector3 point = o.Position + Quaternion.AngleAxis(side * kBackTargetAngle, Vector3.up) * forward * range;
                if (CpuSensor.HasGround(point, c.Params.GroundProbeDepth))
                {
                    Vector3 to = point - c.Position;
                    to.y = 0.0f;
                    if (to.sqrMagnitude > 0.0001f)
                    {
                        to.Normalize();
                        cmd.Move = new Vector2(to.x, to.z);
                    }
                    return true;
                }
                side = -side;
            }
            return false;
        }

        //========================================
        // 相手を選ぶ・続ける
        //========================================

        // 追っている途中(相手が間合いの外)なら、もっと狙いやすい相手へ乗り換える(2026-11-20。設計メモ 11)
        // 同じ相手を 2 人で追って並走しているときなど、すぐそばの相手の方が点数が MeleeRetargetMargin 以上高ければ乗り換える
        // (間合いの中で殴り合っている相手からは乗り換えない)
        private CpuOpponent Retarget(CpuContext c, CpuOpponent o)
        {
            m_retargetTimer -= c.DeltaTime;
            if (m_retargetTimer > 0.0f) return o;
            m_retargetTimer = c.Params.ThinkInterval;
            if (o.FlatDistance <= c.Self.Hammer.CharacterHitDistance) return o;

            CpuOpponent best = ChooseTarget(c, out float bestScore);
            if (best == null || best == o) return o;
            float current = CpuAttackTarget.Score(c, o, o.PathDistance) + c.Params.StateStickiness;
            if (bestScore < current + c.Params.MeleeRetargetMargin) return o;

            m_target = best.Player;
            m_chaseTime = 0.0f;
            m_lastTargetStack = best.StackCount;
            m_lastTargetSweeping = false;
            m_counterReady = false;
            m_dodgeCircle = false;
            m_hasDodgeMove = false;
            m_route.Clear();
            return best;
        }

        // 殴り合いを始められる相手のうち、攻めの点数が一番高い相手(いなければ null)
        private CpuOpponent ChooseTarget(CpuContext c) => ChooseTarget(c, out _);

        private CpuOpponent ChooseTarget(CpuContext c, out float bestScore)
        {
            CpuOpponent best = null;
            bestScore = float.MinValue;
            foreach (var o in c.Perception.Opponents)
            {
                if (!CpuAttackTarget.IsAllowed(c, o.Player)) continue; // ストーリー用(Yurube)
                if (o.IsGhost || o.IsInvincible) continue;
                if (o.PathDistance > c.Params.MeleeEnterDistance) continue;
                // 黄金化中・自分の毒沼で反転している敵には、不利でも殴りかかる
                if (o.StackDiff <= -c.Params.FleeStackGap && !c.IsGolden && !c.IsTrapped(o) && !c.IgnoresStackGap) continue;   // だるきんぐの 2 段は段数を見ない
                if (IsExposed(c, o)) continue;   // 首だけのときは、背を向けている相手だけ
                if (InHazard(c, o)) continue;    // 危ない場所の中・向こう側の相手には行かない
                float score = CpuAttackTarget.Score(c, o, o.PathDistance);
                if (o.Player == m_target) score += c.Params.StateStickiness;
                if (score > bestScore)
                {
                    bestScore = score;
                    best = o;
                }
            }
            return best;
        }

        private bool CanContinue(CpuContext c, CpuOpponent o)
        {
            if (o == null || o.IsGhost || o.IsInvincible || o.Character == null) return false;
            if (!CpuAttackTarget.IsAllowed(c, o.Player)) return false; // ストーリー用(Yurube)
            CpuParams p = c.Params;
            if (o.StackDiff <= -p.FleeStackGap && !c.IsGolden && !c.IsTrapped(o) && !c.IgnoresStackGap) return false;  // 不利になった(逃げる。黄金化中・反転中の敵・だるきんぐの 2 段なら続ける)
            if (o.PathDistance > p.MeleeChaseDistance) return false;          // 離れた
            if (InHazard(c, o)) return false;                                 // 危ない場所の中・向こう側へ行った
            // 首だけで振り向かれた:相手の間合いの外まで離れたら終わる
            if (IsExposed(c, o) && o.FlatDistance > o.SweepHitDistance + kExposedRetreatMargin) return false;
            return m_chaseTime <= p.MeleeChaseTime;                           // 追っても間合いに入れない
        }

        // 相手が危ない場所(隕石の予告円・毒沼・ビーム・エクスカリバー)の中にいる、または相手との間をビームなどが横切っている
        // (毒沼はへびだるについて動くので、へびだるとは殴り合わず、沼の外から撃つ)
        private static bool InHazard(CpuContext c, CpuOpponent o)
        {
            if (!c.Hazards.Any) return false;
            return c.Hazards.IsInside(o.Position) || c.Hazards.SegmentCrosses(c.Position, o.Position);
        }

        // 自分が首だけ(0 段。一撃でやられる)で、相手がこちらを向いている(相手のハンマーが届く角度にいる)
        private static bool IsExposed(CpuContext c, CpuOpponent o)
        {
            return c.StackCount == 0 && !c.IsGolden && !IsBehind(c, o);   // 黄金化中は無敵なので気にしない
        }

        // 自分が相手の背中側(相手の薙ぎ払いが届かない角度)にいるか
        // ハンマーは正面から右 SweepStartYaw → 左 SweepEndYaw まで振る。自分の体の太さの分だけ広めに見る
        internal static bool IsBehind(CpuContext c, CpuOpponent o)
        {
            float bearing = BearingFromOpponent(c, o, out _);
            DarumaHammer hammer = o.Character.Hammer;
            float dist = Mathf.Max(o.FlatDistance, 0.01f);
            float margin = Mathf.Atan2(DarumaCharacter.kBodyRadius, dist) * Mathf.Rad2Deg;
            float right = Mathf.Max(hammer.SweepStartYaw, hammer.SweepEndYaw) + margin;
            float left = Mathf.Min(hammer.SweepStartYaw, hammer.SweepEndYaw) - margin;
            return bearing > right || bearing < left;
        }

        // 相手から離れる(後ろに床がなければ横へ)
        private static void Retreat(CpuContext c, CpuOpponent o, ref DarumaCommand cmd)
        {
            Vector3 away = c.Position - o.Position;
            away.y = 0.0f;
            if (away.sqrMagnitude < 0.0001f) away = -c.Self.transform.forward;
            away.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, away);
            Vector3[] dirs = { away, (away + side).normalized, (away - side).normalized, side, -side };
            foreach (var dir in dirs)
            {
                if (!CpuSensor.HasGround(c.Position + dir * kStrafeLookAhead, c.Params.GroundProbeDepth)) continue;
                bool jump = cmd.Jump;
                cmd.Move = new Vector2(dir.x, dir.z);
                cmd.Jump = jump;
                return;
            }
        }

        //========================================
        // 振る・かわす
        //========================================

        private bool TrySwing(CpuContext c, CpuOpponent o, float reach, bool counter, ref DarumaCommand cmd)
        {
            CpuParams p = c.Params;
            if (c.Self.Hammer.IsBusy) return false;
            if (!counter && Time.time < m_nextSwingTime) return false;
            // 落ち着いていれば、相手が跳んでいる間(当たらない)は振らない。焦って雑に振る番なら振ってしまう
            if (o.IsAirborne && !m_sloppy) return false;

            // 相手の少し先の位置が、間合いの中・正面にあるか(雑に振る番は、届かなくても・向きが合わなくても振る)
            Vector3 predicted = o.Position + o.Velocity * kLeadTime;
            Vector3 to = predicted - c.Position;
            to.y = 0.0f;
            float panic = Panic(c);
            float reachLimit = reach - 0.1f + (m_sloppy ? panic * p.PanicReachSlack : 0.0f);
            if (to.magnitude > reachLimit) return false;
            Vector3 forward = c.Self.transform.forward;
            forward.y = 0.0f;
            if (!m_sloppy && Vector3.Angle(forward, to) > kSwingAngle) return false;

            cmd.Sweep = true;
            m_lastSwingTime = Time.time;
            Face(c, predicted, ref cmd);
            // 振る間隔:焦っているほど短く(連打)
            float calm = Random.Range(p.SwingIntervalMin, p.SwingIntervalMax);
            float mash = Random.Range(0.0f, p.PanicSwingInterval);
            m_nextSwingTime = Time.time + c.Self.Hammer.SweepDuration + Mathf.Lerp(calm, mash, panic);
            // 次の1回を回り込むか・雑に振るか決め直す
            RollCircling(c);
            return true;
        }

        // 相手が振り始め、自分が相手の間合いにいたら、反応の遅れのあとにジャンプでかわす
        private void UpdateDodge(CpuContext c, CpuOpponent o, ref DarumaCommand cmd)
        {
            bool startedSwing = o.IsSweeping && !m_lastTargetSweeping;
            m_lastTargetSweeping = o.IsSweeping;
            // きだるの黄金化中(無敵)は、相手の振りをかわさずに殴り続ける(読みジャンプもしない)
            if (c.IsGolden)
            {
                m_dodgeTime = -1.0f;
                m_readJumpTime = -1.0f;
                return;
            }
            if (startedSwing)
            {
                m_targetSwingStart = Time.time;
                bool inReach = o.FlatDistance <= o.SweepHitDistance;
                // 疲れているほど(集中度の割合が高いほど)気づけない
                if (inReach && c.Self.IsGrounded && Random.value < c.Params.DodgeChance * c.Alertness)
                {
                    // 焦っているほど、跳ぶのが遅れる(間に合わないこともある)
                    float jitter = Random.Range(0.0f, c.Params.PanicDodgeJitter) * Panic(c);
                    m_dodgeTime = Time.time + c.Params.DodgeReaction + jitter;
                }
            }

            // 跳んでいる最中に相手が振った(読みジャンプが当たった):着地したらすぐ反撃する
            if (startedSwing && (!c.Self.IsGrounded || Time.time - m_dodgeJumpTime < kJustJumpedTime)) m_counterReady = true;

            UpdateReadJump(c, o, ref cmd);

            if (m_dodgeTime < 0.0f || Time.time < m_dodgeTime) return;
            // 相手が振り終わってから・ハンマーがもう自分の所を通り過ぎてからでは跳ばない(当たってから跳ぶと間抜けに見える)
            if (Time.time - m_targetSwingStart > kDodgeWindow + c.Params.DodgeReaction + c.Params.PanicDodgeJitter
                || !c.Self.IsGrounded || !o.IsSweeping || !CanStillDodge(c, o))
            {
                m_dodgeTime = -1.0f;
                return;
            }
            m_dodgeTime = -1.0f;
            m_counterReady = true;
            c.AddLoad(c.Params.AttentionOnDodge);
            Jump(c, o, ref cmd);
        }

        // かわすジャンプ・読みジャンプ:跳んで、跳びながら相手の背中側へ回り込むか、横へずれる・少し下がる
        private void Jump(CpuContext c, CpuOpponent o, ref DarumaCommand cmd)
        {
            cmd.Jump = true;
            m_dodgeJumpTime = Time.time;
            m_dodgeCircle = Random.value < c.Params.CircleChance;
            m_hasDodgeMove = !m_dodgeCircle && CpuDodgeMove.Roll(c) && PickDodgeMove(c, o, out m_dodgeMove);
            if (m_hasDodgeMove) cmd.Move = m_dodgeMove;
        }

        // 相手のハンマーが、まだ自分の所(相手から見た角度)を通っていないか(今跳べば、当たる高さより上に上がりきれるか)
        private static bool CanStillDodge(CpuContext c, CpuOpponent o)
        {
            if (o.Character == null) return true;
            DarumaHammer hammer = o.Character.Hammer;
            Vector3 local = o.Character.transform.InverseTransformPoint(c.Position);
            float bearing = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            float start = hammer.SweepStartYaw;
            float end = hammer.SweepEndYaw;
            // ハンマーが届かない角度(背中側)なら、跳ぶ必要がない
            if (bearing > start || bearing < end) return false;
            // 出だしがゆっくりの振り方・切り返し(左から右)も含めて、ハンマーがそこを通る時間
            float hitTime = hammer.CurrentSweepTimeAtYaw(bearing);
            float left = (hitTime - hammer.ActionTime) / o.Character.LocalTimeScale;
            return left > kJumpClearTime;
        }

        // 読みジャンプ:相手が間合いにいてこちらを向き、いつでも振れるとき、振られる前に先に跳ぶ(見てからでは間に合わないので)
        //  ・相手が間合いに入った瞬間は ReadJumpOnEnterChance で、少し間を置いて跳ぶ(入ってすぐ振ってくるのを読む)
        //  ・間合いにいる間は、1秒あたり ReadJumpRate で跳ぶ(相手の正面にいるほど跳びやすい)
        //  読みが外れると着地のすきを殴られる(人は「跳ばせてから着地を殴る」で崩せる)
        private void UpdateReadJump(CpuContext c, CpuOpponent o, ref DarumaCommand cmd)
        {
            CpuParams p = c.Params;
            bool threatened = IsThreatened(c, o, out float facing);
            bool entered = threatened && !m_wasThreatened;
            m_wasThreatened = threatened;
            if (!threatened)
            {
                m_readJumpTime = -1.0f;
                return;
            }
            if (cmd.Jump || !c.Self.IsGrounded || Time.time - m_dodgeJumpTime < kJustJumpedTime) return;
            if (Time.time < m_readJumpCooldownUntil || m_dodgeTime >= 0.0f) return;

            if (entered && Random.value < p.ReadJumpOnEnterChance * c.Alertness)
            {
                m_readJumpTime = Time.time + Random.Range(p.ReadJumpDelayMin, Mathf.Max(p.ReadJumpDelayMin, p.ReadJumpDelayMax));
            }
            bool scheduled = m_readJumpTime >= 0.0f && Time.time >= m_readJumpTime;
            bool guess = Random.value < p.ReadJumpRate * facing * c.Alertness * c.DeltaTime;
            if (!scheduled && !guess) return;

            m_readJumpTime = -1.0f;
            m_readJumpCooldownUntil = Time.time + p.ReadJumpCooldown;
            Jump(c, o, ref cmd);
        }

        // 相手のハンマーがいつ来てもおかしくないか:間合いの中・相手が地上でいつでも振れる・自分が相手のハンマーの届く角度にいる
        // facing:相手の正面にいるほど 1(届く角度の端で 0)
        private static bool IsThreatened(CpuContext c, CpuOpponent o, out float facing)
        {
            facing = 0.0f;
            if (o.Character == null || o.IsAirborne || o.Character.Hammer.IsBusy) return false;
            if (o.FlatDistance > o.SweepHitDistance) return false;
            DarumaHammer hammer = o.Character.Hammer;
            Vector3 local = o.Character.transform.InverseTransformPoint(c.Position);
            float bearing = Mathf.Abs(Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg);
            float limit = Mathf.Max(hammer.SweepStartYaw, -hammer.SweepEndYaw);
            if (bearing > limit) return false;
            facing = 1.0f - Mathf.Clamp01((bearing - kReadJumpFullAngle) / Mathf.Max(1.0f, limit - kReadJumpFullAngle));
            return true;
        }

        // かわすジャンプで動く向き:相手の横へずれる(左右はその都度選ぶ)か、少し下がる。どちらを先に試すかもその都度選ぶ
        private static bool PickDodgeMove(CpuContext c, CpuOpponent o, out Vector2 move)
        {
            Vector3 away = c.Position - o.Position;
            away.y = 0.0f;
            if (away.sqrMagnitude < 0.0001f) away = -c.Self.transform.forward;
            Vector3 side = Vector3.Cross(Vector3.up, away) * (Random.value < 0.5f ? 1.0f : -1.0f);
            Vector2 sideMove = CpuDodgeMove.ToMove(side, 1.0f);
            Vector2 backMove = CpuDodgeMove.ToMove(away, kDodgeBackInput);
            if (Random.value < 0.5f) return CpuDodgeMove.TryPick(c, out move, sideMove, -sideMove, backMove);
            return CpuDodgeMove.TryPick(c, out move, backMove, sideMove, -sideMove);
        }

        //========================================
        // 動き
        //========================================

        // すぐそば(MeleePickupRadius)で、相手の間合いの外にある積み木を拾う
        private bool TryPickupNearby(CpuContext c, CpuOpponent o, ref DarumaCommand cmd)
        {
            if (c.StackCount >= c.CollectUntil) return false;
            if (m_pickup.Target != null && !IsSafeNearby(c, o, m_pickup.Target)) m_pickup.Clear();
            if (m_pickup.Target == null)
            {
                TumikiBlock best = null;
                float bestDist = c.Params.MeleePickupRadius;
                foreach (var block in TumikiBlock.All)
                {
                    if (!IsSafeNearby(c, o, block)) continue;
                    float d = CpuContext.FlatDistance(c.Position, block.transform.position);
                    if (d < bestDist)
                    {
                        bestDist = d;
                        best = block;
                    }
                }
                if (best == null) return false;
                m_pickup.SetTarget(best, c.Params);
            }
            bool jump = cmd.Jump;
            bool running = m_pickup.Tick(c, ref cmd) == CpuPickupMotor.Status.Running;
            cmd.Jump |= jump;   // かわすジャンプは消さない
            if (!running) m_pickup.Clear();
            return running;
        }

        private bool IsSafeNearby(CpuContext c, CpuOpponent o, TumikiBlock block)
        {
            if (!CpuBlockSearch.IsCollectable(block) || c.IsGivenUp(block)) return false;
            Vector3 bp = block.transform.position;
            if (CpuContext.FlatDistance(c.Position, bp) > c.Params.MeleePickupRadius) return false;
            if (!CpuBlockSearch.CanReachHeight(c.Self, bp)) return false;
            if (!CpuSensor.HasGround(bp, c.Params.GroundProbeDepth)) return false;
            return CpuContext.FlatDistance(o.Position, bp) > o.SweepHitDistance + kPickupSafety;
        }

        private void ApproachTo(CpuContext c, Vector3 destination, ref DarumaCommand cmd)
        {
            Vector3 pos = c.Position;
            m_route.MoveDestination(destination);
            m_route.Update(pos, c.Params, c.DeltaTime, out _);
            m_route.IsOnFinalLeg(pos, out Vector3 next);
            CpuPathFollower.Walk(pos, next, c.Self.MoveSpeed, c.Params, ref cmd);
        }

        // 相手の方を向く(止まっていると向きが変わらないので、ごく小さく動く)
        private static void Face(CpuContext c, Vector3 target, ref DarumaCommand cmd)
        {
            Vector3 to = target - c.Position;
            to.y = 0.0f;
            if (to.sqrMagnitude < 0.0001f) return;
            to.Normalize();
            cmd.Move = new Vector2(to.x, to.z) * kTurnInput;
        }

        public override void DrawGizmos(CpuContext c)
        {
            CpuOpponent o = m_target != null ? c.Perception.Find(m_target) : null;
            if (o == null) return;
            Gizmos.color = new Color(1.0f, 0.5f, 0.0f);
            Gizmos.DrawLine(c.Position + Vector3.up, o.Position + Vector3.up);
            Gizmos.DrawWireSphere(c.Position, c.Self.Hammer.CharacterHitDistance);
            if (m_pickup.Target != null) m_pickup.DrawGizmos(c.Self);
        }
    }
}
