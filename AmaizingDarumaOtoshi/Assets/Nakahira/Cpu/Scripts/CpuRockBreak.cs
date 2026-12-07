using System.Collections.Generic;
using UnityEngine;
using Yurube;

namespace Nakahira
{
    // 通りがかりに、敵のいわだるの落石の岩を壊す(2026-12-07。設計メモ 13)
    // 積む・待つ・攻めに行く・逃げるの最中だけ(戦っている最中はしない。呼ぶ側の DarumaCpu が決める)。
    // 寄り道はせず、向きも動きも変えずに、ハンマーが届く所(正面から左右 kSwingAngle 以内)に岩があれば振るだけ(背中叩きと同じ作り)。
    // 振るかどうかは岩ごとに 1 回だけ RockBreakChance で決める(外れた岩は振らない。CPU は人より非効率な方がよいので、執拗に壊さない)
    public class CpuRockBreak
    {
        // 届く距離から引く余裕(m)
        const float kReachSlack = 0.1f;

        readonly HashSet<IwaRockfall> m_decided = new HashSet<IwaRockfall>();
        readonly List<IwaRockfall> m_forget = new List<IwaRockfall>();

        // 振った回数(テスト用)
        public int SwingCount { get; private set; }

        public void Apply(CpuContext c, ref DarumaCommand cmd)
        {
            ForgetGone();
            if (cmd.Sweep || cmd.Shot) return;
            DarumaCharacter self = c.Self;
            if (self.Hammer.IsBusy || !self.IsGrounded) return;

            IwaRockfall rock = FindRock(c);
            if (rock == null || !m_decided.Add(rock)) return;
            if (Random.value >= c.Params.RockBreakChance) return;
            cmd.Sweep = true;
            SwingCount++;
        }

        // ハンマーが届く所にある、まだ振るか決めていない敵の岩(一番近いもの)
        private IwaRockfall FindRock(CpuContext c)
        {
            float reach = c.Self.Hammer.CharacterHitDistance - kReachSlack;
            Vector3 forward = c.Self.transform.forward;
            forward.y = 0.0f;
            IwaRockfall best = null;
            float bestDistance = float.MaxValue;
            foreach (var rock in IwaRockfall.All)
            {
                if (m_decided.Contains(rock) || !CpuRocks.IsEnemyRock(rock, c.Self)) continue;
                Vector3 to = rock.transform.position - c.Position;
                if (Mathf.Abs(to.y) > 1.0f) continue;
                to.y = 0.0f;
                float d = to.magnitude;
                if (d > reach || d >= bestDistance) continue;
                if (Vector3.Angle(forward, to) > CpuMeleeState.kSwingAngle) continue;
                best = rock;
                bestDistance = d;
            }
            return best;
        }

        // なくなった岩を忘れる
        private void ForgetGone()
        {
            if (m_decided.Count == 0) return;
            m_forget.Clear();
            foreach (var rock in m_decided)
            {
                if (rock == null) m_forget.Add(rock);
            }
            foreach (var rock in m_forget) m_decided.Remove(rock);
        }
    }
}
