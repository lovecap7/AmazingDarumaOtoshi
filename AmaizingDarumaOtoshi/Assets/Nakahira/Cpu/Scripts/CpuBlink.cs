using System.Collections.Generic;
using UnityEngine;
using Yurube;

namespace Nakahira
{
    // ブリンク(ダッシュ 2 回押しの瞬間移動。suehara のダッシュ)を CPU が使う(2026-12-07。設計メモ 14)
    // 人に使われると嫌なので弱めにする:
    //  ・即死の必殺技(いわだるの隕石・だるきんぐのエクスカリバー)の中から出ている最中だけ
    //  ・出始めてから BlinkDelay 秒たってから考える(とっさには出ない)
    //  ・走っても(スタミナがあればダッシュ込み)間に合わず、ブリンク(BlinkDistance)なら間に合うときだけ
    //  ・そのときに BlinkChance で使うか決める。必殺技 1 回につき 1 回だけ(外れたら走って出る)
    // 向きは CpuHazardGuard が決めた出る向き(移動の向き)。1人の CPU につき1つ
    public class CpuBlink
    {
        // 走って出る見込みの余裕(見込みの距離にこれを掛けて比べる。ぎりぎりなら使う)
        const float kRunSafety = 0.85f;
        // カットインの間(時間が止まる)の、斬るまでの見込み(秒)
        const float kSwordCutInGuess = 0.5f;
        // 詠唱が終わってから斬るまでの見込み(秒)
        const float kSwordAfterCharge = 1.0f;

        float m_escapeTime;
        readonly HashSet<Object> m_decided = new HashSet<Object>();

        // 使った回数・使わないと決めた回数(テスト用)
        public int BlinkCount { get; private set; }
        public int SkipCount { get; private set; }

        public void Reset()
        {
            m_escapeTime = 0.0f;
            m_decided.Clear();
        }

        public void Apply(CpuContext c, CpuHazardGuard guard, ref DarumaCommand cmd)
        {
            if (guard.Current != CpuHazardGuard.Action.Escape)
            {
                m_escapeTime = 0.0f;
                return;
            }
            m_escapeTime += c.DeltaTime;
            if (m_escapeTime < c.Params.BlinkDelay) return;
            if (!FindLethal(c, out Object source, out float time)) return;
            if (m_decided.Contains(source)) return;

            DarumaCharacter self = c.Self;
            DashParams dash = DashParams.Instance;
            float distance = guard.EscapeDistance;
            if (distance <= 0.0f) return;
            float speed = self.MoveSpeed * (self.StaminaRatio > 0.05f ? dash.SpeedMultiplier : 1.0f);
            float run = speed * time;
            if (distance <= run * kRunSafety) return;            // 走れば間に合う
            if (distance > run + dash.BlinkDistance) return;     // ブリンクでも間に合わない(走るだけ)
            if (self.StaminaRatio < dash.BlinkCostRatio) return; // スタミナが足りない

            m_decided.Add(source);
            if (Random.value < c.Params.BlinkChance)
            {
                cmd.Blink = true;
                BlinkCount++;
            }
            else SkipCount++;
        }

        // 今中にいる即死の必殺技のうち、一番早く来るもの(source と来るまでの秒)
        private static bool FindLethal(CpuContext c, out Object source, out float time)
        {
            source = null;
            time = float.MaxValue;
            Vector3 pos = c.Position;
            CpuHazards hazards = c.Hazards;
            foreach (var h in hazards.Circles)
            {
                if (h.Kind != CpuHazardKind.Meteor) continue;
                if (CpuContext.FlatDistance(pos, h.Center) > h.Radius + hazards.Clearance(h.Kind)) continue;
                if (h.TimeToImpact >= time) continue;
                time = h.TimeToImpact;
                source = h.Source;
            }
            foreach (var h in hazards.Segments)
            {
                if (h.Kind != CpuHazardKind.Sword) continue;
                if (CpuHazards.FlatDistanceToSegment(pos, h.A, h.B) > h.HalfWidth + hazards.Clearance(h.Kind)) continue;
                var sword = h.Source as DaruKingSpecial;
                if (sword == null) continue;
                float t = SwordTime(sword);
                if (t >= time) continue;
                time = t;
                source = h.Source;
            }
            return source != null;
        }

        // エクスカリバーが斬るまでの見込み(秒)
        private static float SwordTime(DaruKingSpecial sword)
        {
            if (sword.IsCharging) return sword.ChargeRemaining + kSwordAfterCharge;
            float t = sword.PhaseRemaining;
            return t > 0.0f ? t : kSwordCutInGuess;
        }
    }
}
