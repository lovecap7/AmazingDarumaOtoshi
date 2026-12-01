using System.Collections.Generic;
using UnityEngine;

namespace Nakahira.DebugTools
{
    // 「何にやられたか」の調査用。被弾・脱落の原因と、盤面にある危険な弾の数を記録する
    // (Unity MCP から DamageCauseWatcher.Begin() で付ける。結果は Summary)
    [DefaultExecutionOrder(1000)]
    public class DamageCauseWatcher : MonoBehaviour
    {
        public static DamageCauseWatcher Instance { get; private set; }

        // 弾の今の飛び方(撃たれてから・打ち返されてから)の記録
        class Flight
        {
            public IDarumaAttacker owner;
            public int returns;
            public float start;
            public Vector3 dir;
            public int turns;      // 向きが急に変わった回数(壁・積み木での跳ね返り)
            public bool harmful;   // 前のステップで攻撃判定があったか
        }

        // 今処理している弾の当たり(TumikiBlock.Hit の直後に被弾・脱落の知らせが同じ呼び出しの中で来る)
        struct Pending
        {
            public DarumaCharacter victim;
            public int frame;
            public int stack;
            public int returns;
            public float age;
            public int turns;
            public bool own;          // 自分が撃った・打ち返した弾
            public bool victimStopped;
            public bool ballFrozen;   // 打ち返しのヒットストップで止まっている弾
            public bool counted;
        }

        readonly Dictionary<TumikiBlock, Flight> m_flights = new Dictionary<TumikiBlock, Flight>();
        readonly List<TumikiBlock> m_dead = new List<TumikiBlock>();
        readonly Dictionary<DarumaCharacter, float> m_lastHurt = new Dictionary<DarumaCharacter, float>();
        Pending m_pending;

        float m_time;
        float m_harmfulSum;
        int m_harmfulMax;
        // 危険な弾の数ごとの時間(秒)。0〜7 以上
        readonly float[] m_harmfulTime = new float[8];
        int m_returns, m_maxReturns;
        float m_returnInvincible;   // 打ち返しの無敵だった時間の合計(人数分)
        int m_clashes;   // 相殺の回数
        // 打ち返しの内訳(前の持ち主が自分か・近くに相手がいたか・叩き出されてすぐの弾か)
        int m_returnOwn, m_returnOwnNear, m_returnOther, m_returnOtherNear, m_returnFresh;
        // 2人が向かい合って同時に薙ぎ払っていた回数(2.5m・4m以内)
        int m_bothSwing25, m_bothSwing40;
        readonly HashSet<long> m_swingPairs = new HashSet<long>();

        int m_hits, m_hitStopped, m_hitFrozen, m_hitOwn, m_hitBounced, m_hitOld, m_hitRepeat, m_hitReturned;
        float m_ageSum;
        int m_hammerHits, m_otherDamage;
        int m_out, m_outProjectile, m_outHammer, m_outFall, m_outOther, m_outOverkill;

        public static DamageCauseWatcher Begin()
        {
            if (Instance != null) Destroy(Instance.gameObject);
            var go = new GameObject("DamageCauseWatcher");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<DamageCauseWatcher>();
            return Instance;
        }

        public float Seconds => m_time;

        public string Summary
        {
            get
            {
                float t = Mathf.Max(0.01f, m_time);
                var sb = new System.Text.StringBuilder();
                sb.AppendLine($"時間 {m_time:F0}秒 / 打ち返し {m_returns}回(最大 {m_maxReturns}回) : 自分の弾 {m_returnOwn}(4m以内に相手 {m_returnOwnNear}) / 人の弾 {m_returnOther}(4m以内に相手 {m_returnOtherNear}) / 飛び始めて0.5秒以内 {m_returnFresh}"
                    + $" / 打ち返し無敵 のべ {m_returnInvincible:F1}秒 / 相殺 {m_clashes}回 / 2人が向かい合って同時に振った 2.5m以内 {m_bothSwing25}・4m以内 {m_bothSwing40}");
                sb.Append($"危険な弾 平均 {m_harmfulSum / t:F2}発・最大 {m_harmfulMax}発 / 数ごとの時間の割合");
                for (int i = 0; i < m_harmfulTime.Length; i++) sb.Append($" {i}:{100f * m_harmfulTime[i] / t:F0}%");
                sb.AppendLine();
                sb.AppendLine($"弾の被弾 {m_hits}回(1分あたり {m_hits * 60f / t:F1}) : 発射からの平均 {(m_hits > 0 ? m_ageSum / m_hits : 0f):F2}秒"
                    + $" / 発射から2秒以上 {m_hitOld} / 跳ね返った弾 {m_hitBounced} / 自分の弾 {m_hitOwn} / 打ち返された弾 {m_hitReturned}"
                    + $" / ヒットストップ中 {m_hitStopped} / 止まっている弾 {m_hitFrozen} / 前の被弾から0.8秒以内 {m_hitRepeat}");
                sb.AppendLine($"直接殴られた {m_hammerHits}回 / そのほかの被弾(必殺技など) {m_otherDamage}回");
                sb.Append($"脱落 {m_out}回 : 弾 {m_outProjectile}(うち段が残っていたのに即死 {m_outOverkill}) / ハンマー {m_outHammer} / 落下 {m_outFall} / そのほか {m_outOther}");
                return sb.ToString();
            }
        }

        private void OnEnable()
        {
            TumikiBlock.Hit += OnBlockHit;
            DarumaHammer.Hit += OnHammerHit;
            DarumaHammer.Clashed += OnClashed;
            DarumaCharacter.AnyDamaged += OnDamaged;
            DarumaCharacter.AnyEliminated += OnEliminated;
        }

        private void OnDisable()
        {
            TumikiBlock.Hit -= OnBlockHit;
            DarumaHammer.Hit -= OnHammerHit;
            DarumaHammer.Clashed -= OnClashed;
            DarumaCharacter.AnyDamaged -= OnDamaged;
            DarumaCharacter.AnyEliminated -= OnEliminated;
        }

        private void FixedUpdate()
        {
            var match = DarumaMatch.Current;
            if (match == null || match.IsCountingDown || match.IsFinished) return;
            m_time += Time.fixedDeltaTime;
            CountBothSwing();
            CountReturnInvincible();

            int harmful = 0;
            foreach (var b in TumikiBlock.All)
            {
                if (b == null) continue;
                if (b.IsHarmful) harmful++;
                if (b.CurrentState != TumikiBlock.State.Flying)
                {
                    m_flights.Remove(b);
                    continue;
                }
                Track(b);
            }
            m_harmfulSum += harmful * Time.fixedDeltaTime;
            m_harmfulMax = Mathf.Max(m_harmfulMax, harmful);
            m_harmfulTime[Mathf.Min(harmful, m_harmfulTime.Length - 1)] += Time.fixedDeltaTime;

            m_dead.Clear();
            foreach (var b in m_flights.Keys) if (b == null) m_dead.Add(b);
            foreach (var b in m_dead) m_flights.Remove(b);
        }

        private Flight Track(TumikiBlock b)
        {
            if (!m_flights.TryGetValue(b, out var f) || f.owner != b.Owner || f.returns != b.ReturnCount)
            {
                f = new Flight { owner = b.Owner, returns = b.ReturnCount, start = m_time, dir = b.Direction, harmful = b.IsHarmful };
                m_flights[b] = f;
                return f;
            }
            // ホーミング(1ステップ約5°)より急に曲がったら跳ね返り
            if (Vector3.Angle(f.dir, b.Direction) > 12.0f) f.turns++;
            f.dir = b.Direction;
            f.harmful = b.IsHarmful;
            return f;
        }

        static readonly System.Reflection.FieldInfo s_returnInvincible = typeof(DarumaCharacter).GetField("m_returnInvincibleTimer", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);

        private void CountReturnInvincible()
        {
            foreach (var p in DarumaMatch.Current.Players)
            {
                if (p == null || p.Character == null) continue;
                if ((float)s_returnInvincible.GetValue(p.Character) > 0.0f) m_returnInvincible += Time.fixedDeltaTime;
            }
        }

        private void OnClashed(HammerClashInfo info) => m_clashes++;

        private static bool EnemyNear(Component me, float distance)
        {
            var match = DarumaMatch.Current;
            if (match == null) return false;
            foreach (var p in match.Players)
            {
                if (p == null || p.Character == null || p.Character == me) continue;
                Vector3 d = p.Character.transform.position - me.transform.position;
                d.y = 0.0f;
                if (d.magnitude <= distance) return true;
            }
            return false;
        }

        private void CountReturn(HammerHitInfo info)
        {
            var block = info.Target as TumikiBlock;
            var me = info.Owner as Component;
            if (block == null || me == null || !m_flights.TryGetValue(block, out var f)) return;
            bool near = EnemyNear(me, 4.0f);
            if (ReferenceEquals(f.owner, info.Owner)) { m_returnOwn++; if (near) m_returnOwnNear++; }
            else { m_returnOther++; if (near) m_returnOtherNear++; }
            if (m_time - f.start <= 0.5f) m_returnFresh++;
        }

        // 2人とも薙ぎ払いの最中に、お互いの正面110°以内にいたら 1 回(どちらかが振り終わるまで数え直さない)
        private void CountBothSwing()
        {
            var match = DarumaMatch.Current;
            var players = match.Players;
            for (int i = 0; i < players.Count; i++)
            {
                for (int j = i + 1; j < players.Count; j++)
                {
                    long key = i * 100 + j;
                    var a = players[i] != null ? players[i].Character : null;
                    var b = players[j] != null ? players[j].Character : null;
                    bool both = a != null && b != null && a.Hammer.IsSweeping && b.Hammer.IsSweeping;
                    if (!both) { m_swingPairs.Remove(key); continue; }
                    Vector3 d = b.transform.position - a.transform.position;
                    d.y = 0.0f;
                    if (d.magnitude > 4.0f || Vector3.Angle(a.transform.forward, d) > 110.0f || Vector3.Angle(b.transform.forward, -d) > 110.0f) continue;
                    if (!m_swingPairs.Add(key)) continue;
                    m_bothSwing40++;
                    if (d.magnitude <= 2.5f) m_bothSwing25++;
                }
            }
        }

        private static bool IsStopped(DarumaCharacter c) => c != null && c.LocalTimeScale < 1.0f;

        private void OnBlockHit(TumikiHitInfo info)
        {
            var victim = info.Target as DarumaCharacter;
            if (victim == null || !info.IsHarmful || info.Block == null || victim.IsInvincible) return;
            var f = Track(info.Block);
            m_pending = new Pending
            {
                victim = victim,
                frame = Time.frameCount,
                stack = victim.Stack.Count,
                returns = info.Block.ReturnCount,
                age = m_time - f.start,
                turns = f.turns,
                own = ReferenceEquals(info.Block.Owner, victim),
                victimStopped = IsStopped(victim),
                ballFrozen = info.Block.ReturnCount > 0 && info.Block.IsInHitStop,
            };
        }

        // 今処理している弾の当たりで、この人が傷ついたなら 1 回だけ数える
        private bool CountProjectile(DarumaCharacter c)
        {
            if (m_pending.victim != c || m_pending.frame != Time.frameCount) return false;
            if (m_pending.counted) return true;
            m_pending.counted = true;
            m_hits++;
            m_ageSum += m_pending.age;
            if (m_pending.age >= 2.0f) m_hitOld++;
            if (m_pending.turns > 0) m_hitBounced++;
            if (m_pending.own) m_hitOwn++;
            if (m_pending.returns > 0) m_hitReturned++;
            if (m_pending.victimStopped) m_hitStopped++;
            if (m_pending.ballFrozen) m_hitFrozen++;
            if (m_lastHurt.TryGetValue(c, out float last) && m_time - last <= 0.8f) m_hitRepeat++;
            return true;
        }

        private void OnDamaged(DarumaCharacter c)
        {
            if (!CountProjectile(c)) m_otherDamage++;
            m_lastHurt[c] = m_time;
        }

        private void OnHammerHit(HammerHitInfo info)
        {
            if (info.ReturnCount > 0)
            {
                m_returns++;
                CountReturn(info);
                m_maxReturns = Mathf.Max(m_maxReturns, info.ReturnCount);
            }
            // 自分の弾の打ち返しは ReturnCount が 0 で来る(攻撃判定のある自分の弾だったときだけ数える)
            else if (info.Target is TumikiBlock own && m_flights.TryGetValue(own, out var f) && f.harmful && ReferenceEquals(f.owner, info.Owner)) CountReturn(info);
            if (!info.Damaged) return;
            m_hammerHits++;
            var c = info.Target as DarumaCharacter;
            if (c != null && !c.IsEliminated) m_otherDamage--;   // OnDamaged で数えた分を移す
        }

        private void OnEliminated(DarumaCharacter c)
        {
            m_out++;
            switch (c.EliminationCause)
            {
                case EliminationCause.Projectile:
                    if (CountProjectile(c))
                    {
                        m_outProjectile++;
                        if (m_pending.stack > 0) m_outOverkill++;
                    }
                    else m_outOther++;
                    break;
                case EliminationCause.Hammer: m_outHammer++; break;
                case EliminationCause.Fall: m_outFall++; break;
                default: m_outOther++; break;
            }
            m_lastHurt.Remove(c);
        }
    }
}
