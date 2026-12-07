using System.Collections.Generic;
using UnityEngine;

namespace Nakahira.DebugTools
{
    // CPU のスタミナ・ダッシュ・ブリンクの調査用(2026-12-07。CPU 設計メモ 14)
    //  ・殴り合い(状態「殴る」に入ってから出るまで)ごとに、ジャンプの回数と、スタミナがジャンプ 1 回分より少なくなった(跳べない)ことがあったか
    //  ・走りたい場面ごとの、走っていた時間(CPU のべ)
    //  ・ブリンクを使った回数・使わないと決めた回数
    // (Unity MCP から CpuStaminaWatcher.Begin() で付ける。結果は Summary)
    public class CpuStaminaWatcher : MonoBehaviour
    {
        public static CpuStaminaWatcher Instance { get; private set; }

        class Track
        {
            public DarumaCharacter Body;
            public int LastJumpCount;
            public bool InMelee;
            public int MeleeJumps;
            public bool MeleeEmpty;
            public float MinRatio = 1.0f;
        }

        readonly Dictionary<DarumaCpu, Track> m_tracks = new Dictionary<DarumaCpu, Track>();
        readonly Dictionary<CpuDash.Reason, float> m_dashTime = new Dictionary<CpuDash.Reason, float>();
        readonly Dictionary<CpuDash.Reason, float> m_reasonTime = new Dictionary<CpuDash.Reason, float>();
        public float WatchedTime { get; private set; }
        public int Jumps { get; private set; }
        public int Melees { get; private set; }
        public int MeleesEmpty { get; private set; }
        public int MeleeJumps { get; private set; }
        public float EmptyTime { get; private set; }
        readonly List<string> m_log = new List<string>();
        public IReadOnlyList<string> Log => m_log;

        public static CpuStaminaWatcher Begin()
        {
            if (Instance != null) Destroy(Instance.gameObject);
            var go = new GameObject("CpuStaminaWatcher");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CpuStaminaWatcher>();
            return Instance;
        }

        public string Summary
        {
            get
            {
                int blinks = 0, skips = 0;
                foreach (var cpu in m_tracks.Keys)
                {
                    if (cpu == null) continue;
                    blinks += cpu.BlinkCount;
                    skips += cpu.BlinkSkipCount;
                }
                var sb = new System.Text.StringBuilder();
                sb.Append($"見張った時間 {WatchedTime:F0}秒 / ジャンプ {Jumps} 回 / 殴り合い {Melees} 回(終わったもの)・そのうちスタミナが跳べないほど減った {MeleesEmpty} 回・殴り合い中のジャンプ {MeleeJumps} 回");
                sb.Append($" / 跳べないほど減っていた時間(CPU のべ){EmptyTime:F1}秒 / ブリンク 使った {blinks}・使わないと決めた {skips}");
                sb.Append(" / 走った時間÷走りたい場面の時間:");
                foreach (var pair in m_reasonTime)
                {
                    m_dashTime.TryGetValue(pair.Key, out float d);
                    sb.Append($" {pair.Key} {d:F1}/{pair.Value:F1}秒");
                }
                return sb.ToString();
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            var match = DarumaMatch.Current;
            if (match == null || Time.deltaTime <= 0.0f) return;
            float dt = Time.deltaTime;
            WatchedTime += dt;
            DashParams param = DashParams.Instance;

            foreach (var p in match.Players)
            {
                var cpu = p != null ? p.GetComponent<DarumaCpu>() : null;
                if (cpu == null) continue;
                if (!m_tracks.TryGetValue(cpu, out var t))
                {
                    t = new Track();
                    m_tracks.Add(cpu, t);
                }
                var body = p.Character;
                if (body != t.Body)
                {
                    t.Body = body;
                    t.LastJumpCount = body != null ? body.JumpCount : 0;
                    EndMelee(cpu, t);
                }
                if (body == null) continue;

                bool melee = cpu.StateName == "殴る";
                if (melee && !t.InMelee)
                {
                    t.InMelee = true;
                    t.MeleeJumps = 0;
                    t.MeleeEmpty = false;
                    t.MinRatio = body.StaminaRatio;
                }
                else if (!melee && t.InMelee) EndMelee(cpu, t);

                int jumps = body.JumpCount - t.LastJumpCount;
                t.LastJumpCount = body.JumpCount;
                Jumps += jumps;
                if (t.InMelee)
                {
                    MeleeJumps += jumps;
                    t.MeleeJumps += jumps;
                }

                float cost = param.JumpCostRatio / Mathf.Max(0.01f, body.StaminaEfficiency);
                bool empty = body.StaminaRatio + 0.0001f < cost;
                if (empty) EmptyTime += dt;
                if (t.InMelee)
                {
                    t.MinRatio = Mathf.Min(t.MinRatio, body.StaminaRatio);
                    if (empty) t.MeleeEmpty = true;
                }

                var reason = cpu.DashReason;
                if (reason != CpuDash.Reason.None)
                {
                    m_reasonTime.TryGetValue(reason, out float r);
                    m_reasonTime[reason] = r + dt;
                    if (body.IsDashing)
                    {
                        m_dashTime.TryGetValue(reason, out float d);
                        m_dashTime[reason] = d + dt;
                    }
                }
            }
        }

        private void EndMelee(DarumaCpu cpu, Track t)
        {
            if (!t.InMelee) return;
            t.InMelee = false;
            Melees++;
            if (t.MeleeEmpty) MeleesEmpty++;
            m_log.Add($"{WatchedTime:F1}s {cpu.name} 殴り合い:ジャンプ {t.MeleeJumps} 回・跳べないほど減った {(t.MeleeEmpty ? "あり" : "なし")}・一番減ったとき {t.MinRatio:0.00}");
        }
    }
}
