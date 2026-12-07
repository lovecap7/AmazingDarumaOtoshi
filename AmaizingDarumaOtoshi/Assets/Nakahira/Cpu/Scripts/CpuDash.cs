using UnityEngine;

namespace Nakahira
{
    // ダッシュ(スタミナを使って速く走る。suehara のダッシュ)を CPU が使う(2026-12-07。設計メモ 14)
    // どの場面で走りたいかは DarumaCpu が決めて渡す(逃げる・追う・攻めに行く・積み木が遠い・危ない場所から出る)。ここは走るかどうかだけ決める
    //  ・場面になったら DashChance で走るか決める(場面が変わるか DashRerollInterval 秒ごとに引き直す。人も毎回は押さない)
    //  ・スタミナが DashReserve まで減ったらやめ、DashReserve + DashResumeMargin まで戻るまで走らない(ジャンプ・ブリンクの分を残す)
    //    危ない場所から出るときは残さない(切れるまで走る)
    // 1人の CPU につき1つ
    public class CpuDash
    {
        public enum Reason { None, Flee, Chase, Collect, Hazard }

        Reason m_reason;
        bool m_want;
        float m_rerollTimer;
        bool m_saving;

        // 今走りたい場面と、走っているか(デバッグ表示・テスト用)
        public Reason Current => m_reason;
        public bool Dashing { get; private set; }

        public void Reset()
        {
            m_reason = Reason.None;
            m_want = false;
            m_rerollTimer = 0.0f;
            m_saving = false;
            Dashing = false;
        }

        public void Apply(CpuContext c, Reason reason, ref DarumaCommand cmd)
        {
            Dashing = false;
            CpuParams p = c.Params;
            DarumaCharacter self = c.Self;

            // 残す分:減ったらやめて、戻るまで待つ
            float ratio = self.StaminaRatio;
            if (p.DashReserve > 0.0f)
            {
                if (ratio <= p.DashReserve) m_saving = true;
                else if (ratio >= Mathf.Min(1.0f, p.DashReserve + p.DashResumeMargin)) m_saving = false;
            }
            else m_saving = false;

            if (reason != m_reason)
            {
                m_reason = reason;
                m_rerollTimer = 0.0f;
            }
            if (reason == Reason.None) return;

            m_rerollTimer -= c.DeltaTime;
            if (m_rerollTimer <= 0.0f)
            {
                m_rerollTimer = p.DashRerollInterval;
                m_want = Random.value < p.DashChance;
            }
            if (!m_want) return;
            if (m_saving && reason != Reason.Hazard) return;
            if (cmd.Move.sqrMagnitude < 0.25f) return;

            cmd.Dash = true;
            Dashing = true;
        }
    }
}
