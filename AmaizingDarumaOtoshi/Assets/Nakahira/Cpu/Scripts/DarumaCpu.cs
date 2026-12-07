using UnityEngine;

namespace Nakahira
{
    // CPU(コンピュータープレイヤー)。人の入力と同じ操作命令(DarumaCommand)を出してキャラクターを動かす
    // 試合では MatchPlayer と同じGameObjectに付ける(操作する体は MatchPlayer から取る)。
    // キャラクターに直接付けた場合はそのキャラクターを動かす
    //
    // 知る(CpuPerception) → 必殺技(CpuSpecial。ゲージが満タンなら撃つ) → 決める(ここ) → 状態(積む・逃げる・殴る・撃つ・攻めに行く・待つ・必殺技・牌を集める) → とっさの反応(CpuReflex。弾が来たら割り込む)
    // → 動きの部品(道をたどる・跳んで拾う)
    // 決める:ThinkInterval ごとに各状態のやりたさを比べ、一番高い状態にする
    //  ・今の状態には StateStickiness を足す(ころころ変えない)
    //  ・選んでから MinStateTime の間は変えない(UrgentScore 以上のやりたさなら変える)
    //  ・集中度(認識の疲れ。CpuContext.Load)の割合が状態のしきい値を超えていると、その状態へは移れない
    //    (今の状態が終わったときは移れる状態から選び、どれも移れなければ積む)
    // 詳しい考え方は Assets/Nakahira/Cpu/CPU設計メモ.md
    public class DarumaCpu : MonoBehaviour, IDarumaCommandSource
    {
        [SerializeField] CpuParams m_params;
        // 狙っている積み木・道・追っ手をシーンビューに表示する
        [SerializeField] bool m_drawGizmos = true;

        MatchPlayer m_player;
        DarumaCharacter m_character;
        readonly CpuContext m_context = new CpuContext();
        readonly CpuCollectState m_collect = new CpuCollectState();
        readonly CpuFleeState m_flee = new CpuFleeState();
        readonly CpuMeleeState m_melee = new CpuMeleeState();
        readonly CpuShotState m_shot = new CpuShotState();
        readonly CpuApproachState m_approach = new CpuApproachState();
        readonly CpuWaitState m_wait = new CpuWaitState();
        readonly CpuReflex m_reflex = new CpuReflex();
        readonly CpuRide m_ride = new CpuRide();
        readonly CpuGhost m_ghost = new CpuGhost();
        readonly CpuHazardGuard m_hazardGuard = new CpuHazardGuard();
        readonly CpuSpecial m_special = new CpuSpecial();
        readonly CpuBackSwing m_backSwing = new CpuBackSwing();
        readonly CpuRockBreak m_rockBreak = new CpuRockBreak();
        readonly CpuDash m_dash = new CpuDash();
        readonly CpuBlink m_blink = new CpuBlink();
        // 状態「必殺技」(撃てる所まで近づく。CpuSpecial を使うので Awake で作る)
        CpuSpecialState m_specialState;
        // 状態「牌を集める」(Stage22 の牌あつめ。必殺技を撃ちに近づきたいときはそちらを先にするので Awake で作る)
        CpuMahjongState m_mahjong;
        // 前のフレームで動かしていた幽霊(幽霊になり直したら考え直す)
        DarumaGhost m_lastGhost;
        CpuState[] m_states;
        CpuState m_current;
        float m_stateTime;
        float m_thinkTimer;
        // 前のフレームで動かしていた体と、その積み木の数(復活・1段→0段の判定用)
        DarumaCharacter m_lastSelf;
        int m_lastStackCount;

        public CpuParams Params
        {
            get => m_params;
            set => m_params = value;
        }

        // ストーリー用(Yurube): 特定の相手だけを狙う指定（通常対戦では null）
        public MatchPlayer ForcedTarget
        {
            get => m_context.ForcedTarget;
            set => m_context.ForcedTarget = value;
        }

        // 今の状態の名前(デバッグ表示用。なければ空。幽霊のときは幽霊の動き)
        public string StateName => m_current != null ? m_current.Name : m_lastGhost != null ? "幽霊:" + GhostAction : "";
        // 幽霊のときの動き(デバッグ表示用)
        public CpuGhost.Action GhostAction => m_ghost.Current;
        // 今のとっさの反応(デバッグ表示用)
        public CpuReflex.Action ReflexAction => m_reflex.Current;
        // 今の移動床の乗り降り(デバッグ表示用)
        public CpuRide.Action RideAction => m_ride.Current;
        // 今の危ない場所からの動き(デバッグ表示用)
        public CpuHazardGuard.Action HazardAction => m_hazardGuard.Current;
        // 必殺技のゲージが満タンか・撃った回数(デバッグ表示・テスト用)
        public bool SpecialReady => m_special.IsReady;
        public int SpecialCount => m_special.ActivatedCount;
        // あおだるの暗転返しをした回数(テスト用)
        public int BlackoutCounterCount => m_special.BlackoutCounterCount;
        // 背中を見せた相手を、殴る以外の状態の最中に叩いた回数(テスト用)
        public int BackSwingCount => m_backSwing.SwingCount;
        public float LastBackSwingTime => m_backSwing.LastSwingTime;
        // 通りがかりに落石の岩へ振った回数(テスト用)
        public int RockBreakCount => m_rockBreak.SwingCount;
        // ダッシュ:走りたい場面・今走っているか / ブリンク:使った回数・使わないと決めた回数(デバッグ表示・テスト用)
        public CpuDash.Reason DashReason => m_dash.Current;
        public bool IsDashing => m_dash.Dashing;
        public int BlinkCount => m_blink.BlinkCount;
        public int BlinkSkipCount => m_blink.SkipCount;
        // 集中度(認識の疲れ)の割合(デバッグ表示用)
        public float LoadRatio => m_params != null ? m_context.LoadRatio : 0.0f;

        // 暗転返しの判断に使う「その相手と戦っている最中か」(毎フレーム作らないように持っておく)
        System.Func<MatchPlayer, bool> m_isEngagedWith;

        private void Awake()
        {
            m_specialState = new CpuSpecialState(m_special, m_melee);
            m_mahjong = new CpuMahjongState(c => m_special.IsFollowing || m_special.WantsApproach(c));
            m_states = new CpuState[] { m_collect, m_flee, m_melee, m_shot, m_approach, m_wait, m_specialState, m_mahjong };
            m_isEngagedWith = IsEngagedWith;
        }

        // その相手と戦っている最中か(殴っている・逃げている・撃っている・攻めに行っている)
        private bool IsEngagedWith(MatchPlayer player)
        {
            if (player == null || m_current == null) return false;
            if (m_current == m_melee) return m_melee.Target == player;
            if (m_current == m_shot) return m_shot.Target == player;
            if (m_current == m_approach) return m_approach.Target == player;
            if (m_current == m_specialState) return m_specialState.Target == player;
            if (m_current == m_flee)
            {
                foreach (var pursuer in m_flee.Pursuers)
                {
                    if (pursuer == player) return true;
                }
            }
            return false;
        }

        public DarumaCommand ReadCommand()
        {
            var cmd = new DarumaCommand();
            DarumaCharacter self = FindCharacter();
            if (self == null || m_params == null)
            {
                ChangeState(null);
                m_lastSelf = null;
                // 幽霊のときは幽霊の頭(CpuGhost)で動かす
                DarumaGhost ghost = m_player != null ? m_player.Ghost : null;
                if (ghost == null || m_params == null)
                {
                    m_lastGhost = null;
                    return cmd;
                }
                if (ghost != m_lastGhost)
                {
                    m_ghost.Reset();
                    m_lastGhost = ghost;
                }
                return m_ghost.Tick(ghost, m_player, m_params, Time.deltaTime);
            }
            m_lastGhost = null;

            float dt = Time.deltaTime;
            m_context.Begin(self, m_player, m_params, dt);

            // 復活などで体が変わったら、状態を最初から選び直す(疲れも消える)
            if (self != m_lastSelf)
            {
                ChangeState(null);
                m_lastSelf = self;
                m_lastStackCount = self.Stack.Count;
                m_context.ResetLoad();
                m_reflex.Reset();
                m_hazardGuard.Reset();
                m_dash.Reset();
                m_blink.Reset();
                m_context.Hazards.Clear();
            }

            m_context.DecayLoad();
            m_context.IsFleeing = m_current == m_flee;
            m_context.Perception.Update(m_context);
            m_context.Hazards.Update(m_context);

            int stack = self.Stack.Count;
            // 攻撃を受けた(自分の股抜きショットで減った分は除く):焦って疲れる
            if (stack < m_lastStackCount && !self.Hammer.IsShooting) m_context.AddLoad(m_params.AttentionOnHit);
            // 1段 → 0段になった瞬間は、逃げるかどうかをすぐに判断する
            bool becameZero = m_lastStackCount >= 1 && stack == 0;
            m_lastStackCount = stack;

            // 必殺技:ゲージが満タンで、キャラごとの発動条件を満たしたら撃つ(CpuSpecial。あおだるの暗転返しもここ)
            m_special.Apply(m_context, m_isEngagedWith, m_current);

            m_stateTime += dt;
            m_thinkTimer -= dt;
            if (m_current == null || becameZero || m_thinkTimer <= 0.0f)
            {
                m_thinkTimer = m_params.ThinkInterval;
                m_flee.ZeroStackCheck = becameZero;
                Decide(becameZero);
                m_flee.ZeroStackCheck = false;
            }

            if (m_current != null && !m_current.Tick(m_context, ref cmd))
            {
                // 状態が終わった(逃げ切ったなど):その時点の盤面で選び直す
                ChangeState(null);
                Decide(true);
                cmd = new DarumaCommand();
                if (m_current != null) m_current.Tick(m_context, ref cmd);
            }

            // 必殺技を撃つ向きへ向き直っている最中(あかだる)は、状態の動きを置き換える
            m_special.OverrideAim(ref cmd);
            // 背中を見せた相手を叩く:どの状態の最中でも、届く所に背を向けた相手がいれば振る(殴るの最中・必殺技の向き直り中は除く)
            if (m_current != m_melee && !m_special.IsAiming) m_backSwing.Apply(m_context, ref cmd);
            // 通りがかりに敵のいわだるの落石の岩を壊す:戦っていないとき(積む・待つ・攻めに行く・逃げる)だけ。寄り道はしない
            if ((m_current == m_collect || m_current == m_wait || m_current == m_approach || m_current == m_flee) && !m_special.IsAiming)
                m_rockBreak.Apply(m_context, ref cmd);
            // チーム戦:歩いているとき、近くの味方から離れる向きへずらす(積むの最中は、積み木へ跳ぶ狙いを崩さないよう除く)
            if (m_current != m_collect) CpuAllySpacing.Apply(m_context, ref cmd);
            // 移動床の乗り降り:乗り場で待つ・乗っている間は移動を置き換える
            m_ride.Apply(m_context, m_current != null ? m_current.Route : null, ref cmd);
            // 危ない場所(隕石の予告円・ビーム・エクスカリバー)から出る・入らない(乗り降り中は隕石から出るだけ)
            m_hazardGuard.Apply(m_context, m_ride.Current != CpuRide.Action.None, ref cmd);
            // 縁で踏ん張る:風などで縁の外へ流されていたら押し返す(移動床の乗り降り中は除く)
            if (m_ride.Current == CpuRide.Action.None) CpuEdgeGuard.Apply(m_context, ref cmd);

            // とっさの反応:飛んでくる弾に、どの状態の最中でも割り込む
            m_reflex.Apply(m_context, ref cmd);
            // 牌あつめの卓(Stage22)のツモ:ふたが開いている間、卓の上にいれば中央と逆へ歩いて吸い込みに逆らう(移動だけ置き換える)
            //  (その前の、ふたの縁が点滅している間は、ふたの上から降りる・乗らない)
            CpuMahjong.ApplyLidWarning(m_context, ref cmd);
            CpuMahjong.ApplyResistFlow(m_context, ref cmd);

            // ダッシュ・ブリンク(2026-12-07。設計メモ 14):動きが全部決まってから、走るか・瞬間移動するかだけ足す
            m_dash.Apply(m_context, ChooseDashReason(), ref cmd);
            m_blink.Apply(m_context, m_hazardGuard, ref cmd);
            return cmd;
        }

        // 走りたい場面(逃げる・追う・攻めに行く・積み木が遠い・危ない場所から出る)
        private CpuDash.Reason ChooseDashReason()
        {
            if (m_hazardGuard.Current == CpuHazardGuard.Action.Escape) return CpuDash.Reason.Hazard;
            // 乗り降り・とっさの反応・必殺技の向き直りの最中は走らない(狙いが狂う)
            if (m_ride.Current != CpuRide.Action.None || m_reflex.Current != CpuReflex.Action.None || m_special.IsAiming) return CpuDash.Reason.None;
            if (m_current == m_flee) return CpuDash.Reason.Flee;
            MatchPlayer target = null;
            if (m_current == m_approach) target = m_approach.Target;
            else if (m_current == m_melee) target = m_melee.Target;
            else if (m_current == m_specialState) target = m_specialState.Target;
            if (target != null)
            {
                CpuOpponent o = m_context.Perception.Find(target);
                return o != null && o.PathDistance > m_params.DashChaseDistance ? CpuDash.Reason.Chase : CpuDash.Reason.None;
            }
            if (m_current == m_collect)
            {
                CpuPathFollower route = m_collect.Route;
                if (route != null && CpuContext.FlatDistance(m_context.Position, route.Destination) > m_params.DashCollectDistance) return CpuDash.Reason.Collect;
            }
            return CpuDash.Reason.None;
        }

        // 各状態のやりたさを比べて、一番高い状態にする。force なら最低継続時間を待たない
        private void Decide(bool force)
        {
            m_context.ForgetExpiredGiveUps();

            CpuState best = m_current;
            float bestScore = m_current != null ? m_current.Evaluate(m_context) + m_params.StateStickiness : float.MinValue;
            float loadRatio = m_context.LoadRatio;
            foreach (var state in m_states)
            {
                if (state == m_current) continue;
                // 疲れていて(集中度の割合がしきい値を超えていて)気が回らない状態へは移れない
                if (loadRatio > state.Threshold(m_context)) continue;
                float score = state.Evaluate(m_context);
                if (score > bestScore)
                {
                    best = state;
                    bestScore = score;
                }
            }
            // 何も選べない(今の状態が終わって、ほかはどれも移れない)ときは積む
            if (best == null) best = m_collect;
            if (best == m_current) return;

            // 選んだばかりの状態は少し続ける(急ぐ理由があれば切り替える)
            if (m_current != null && !force && m_stateTime < m_params.MinStateTime && bestScore < m_params.UrgentScore) return;
            ChangeState(best);
        }

        private void ChangeState(CpuState next)
        {
            if (next == m_current) return;
            if (m_current != null) m_current.Exit(m_context);
            m_current = next;
            m_stateTime = 0.0f;
            if (m_current != null) m_current.Enter(m_context);
        }

        private DarumaCharacter FindCharacter()
        {
            // MatchPlayer はこのコンポーネントより後に付くので、使うときに取る
            if (m_player == null) m_player = GetComponent<MatchPlayer>();
            if (m_player != null) return m_player.Character;
            if (m_character == null) m_character = GetComponent<DarumaCharacter>();
            return m_character;
        }

        private void OnDrawGizmos()
        {
            if (!m_drawGizmos || !Application.isPlaying) return;
            if (m_lastGhost != null) m_ghost.DrawGizmos(m_lastGhost);
            if (m_current == null || m_lastSelf == null) return;
            m_current.DrawGizmos(m_context);
            m_context.Hazards.DrawGizmos();
            CpuMovingFloors.DrawGizmos();
            CpuWarpGates.DrawGizmos();
        }
    }
}
