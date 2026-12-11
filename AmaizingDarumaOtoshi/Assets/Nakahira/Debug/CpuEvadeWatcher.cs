using System.Collections.Generic;
using UnityEngine;
using Yurube;

namespace Nakahira.DebugTools
{
    // みだるの分身三角形・いわだるの隕石の追撃を、相手の CPU がよけられているかの調査用(2026-12-07。CPU 設計メモ 15)
    //  ・分身三角形:発動した回数・即死した人数(ログから)・三角形が出ている間に敵の CPU が中にいた時間
    //  ・追撃:出た回数・当たった人数(ログから)
    //  ・Refill なら、みだる・いわだるのゲージを、必殺技が終わって RefillDelay 秒たつたびに満タンにする(回数を稼ぐ)
    // (Unity MCP から CpuEvadeWatcher.Begin() で付ける。結果は Summary)
    public class CpuEvadeWatcher : MonoBehaviour
    {
        public static CpuEvadeWatcher Instance { get; private set; }

        public bool Refill = true;
        public float RefillDelay = 3.0f;
        // true なら、満タンのみだるに分身三角形を出させる(CpuSpecial.Disabled と一緒に使う。押さずに 6 秒で閉じる三角形になる)
        public bool ForceMirror;

        public float WatchedTime { get; private set; }
        int m_mirrorCloses, m_mirrorKills, m_aftershocks, m_aftershockHits;
        float m_mirrorTime, m_insideTime;
        readonly Dictionary<SpecialGauge, float> m_idleSince = new Dictionary<SpecialGauge, float>();
        readonly List<string> m_log = new List<string>();
        public IReadOnlyList<string> Log => m_log;

        public static CpuEvadeWatcher Begin()
        {
            if (Instance != null) Destroy(Instance.gameObject);
            var go = new GameObject("CpuEvadeWatcher");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CpuEvadeWatcher>();
            return Instance;
        }

        public string Summary => $"見張った時間 {WatchedTime:F0}秒 / 分身三角形 発動 {m_mirrorCloses} 回・即死 {m_mirrorKills} 人・出ていた時間 {m_mirrorTime:F1}秒・敵の CPU が中にいた時間(のべ){m_insideTime:F1}秒"
            + $" / 追撃 {m_aftershocks} 回・当たった {m_aftershockHits} 人"
            + $" / エクスカリバー 撃った {m_kingStrikes} 回・当たった {m_kingHits} 人"
            + $" / CPU が押した:エクスカリバー {m_kingPresses} 回(押した瞬間に線にいた {m_kingPressInside} 人)・分身三角形 {m_mirrorPresses} 回(押した瞬間に中にいた {m_mirrorPressInside} 人)"
            + $" / 欲張った:エクスカリバー {m_kingGreedy} 回・分身三角形 {m_mirrorGreedy} 回";

        // 必殺技の確定を人並みにした調査用(2026-12-11。CPU 設計メモ 16。CpuSpecial.LogDecisions = true で数える)
        int m_kingStrikes, m_kingHits, m_kingPresses, m_kingPressInside, m_mirrorPresses, m_mirrorPressInside, m_kingGreedy, m_mirrorGreedy;
        int m_kingStrikeFrame = -1, m_elimFrame = -1, m_elimInFrame;

        private void OnEnable()
        {
            Application.logMessageReceived += OnLog;
            DarumaCharacter.AnyEliminated += OnEliminated;
        }
        private void OnDisable()
        {
            Application.logMessageReceived -= OnLog;
            DarumaCharacter.AnyEliminated -= OnEliminated;
        }

        // エクスカリバーが当たった数:撃ったフレームにやられた人数(当たりと撃ったログはどちらが先でも数える)
        private void OnEliminated(DarumaCharacter c)
        {
            if (m_elimFrame != Time.frameCount)
            {
                m_elimFrame = Time.frameCount;
                m_elimInFrame = 0;
            }
            m_elimInFrame++;
            if (m_kingStrikeFrame == Time.frameCount) m_kingHits++;
        }
        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (message.Contains("分身三角形：発動"))
            {
                m_mirrorCloses++;
                m_mirrorKills += ParseNumberAfter(message, "即死 ");
                m_log.Add($"{WatchedTime:F1}s {message}");
            }
            else if (message.Contains("[いわだる] 追撃:"))
            {
                m_aftershocks++;
                m_aftershockHits += ParseNumberAfter(message, "追撃: ");
                m_log.Add($"{WatchedTime:F1}s {message}");
            }
            else if (message.Contains("エクスカリバー発射"))
            {
                m_kingStrikes++;
                m_kingStrikeFrame = Time.frameCount;
                if (m_elimFrame == Time.frameCount) m_kingHits += m_elimInFrame;
            }
            else if (message.Contains("エクスカリバー確定(押した瞬間"))
            {
                m_kingPresses++;
                m_kingPressInside += ParseNumberAfter(message, "いた敵 ");
                m_log.Add($"{WatchedTime:F1}s {message}");
            }
            else if (message.Contains("分身三角形:押した"))
            {
                m_mirrorPresses++;
                m_mirrorPressInside += ParseNumberAfter(message, "いた敵 ");
                m_log.Add($"{WatchedTime:F1}s {message}");
            }
            else if (message.Contains("エクスカリバー:欲張って")) m_kingGreedy++;
            else if (message.Contains("分身三角形:欲張って")) m_mirrorGreedy++;
        }

        private static int ParseNumberAfter(string s, string key)
        {
            int i = s.IndexOf(key);
            if (i < 0) return 0;
            i += key.Length;
            int n = 0;
            while (i < s.Length && char.IsDigit(s[i])) n = n * 10 + (s[i++] - '0');
            return n;
        }

        private void Update()
        {
            var match = DarumaMatch.Current;
            if (match == null || Time.deltaTime <= 0.0f) return;
            float dt = Time.deltaTime;
            WatchedTime += dt;

            foreach (var mirror in FindObjectsByType<MidaruMirrorTriangle>())
            {
                if (mirror == null || !mirror.IsActive) continue;
                m_mirrorTime += dt;
                foreach (var p in match.Players)
                {
                    var body = p != null ? p.Character : null;
                    if (body == null || body == mirror.Owner || p.GetComponent<DarumaCpu>() == null) continue;
                    if (DarumaMatch.AreFriends(body, mirror.Owner)) continue;
                    if (mirror.Contains(body.transform.position)) m_insideTime += dt;
                }
            }

            if (!Refill) return;
            foreach (var p in match.Players)
            {
                var body = p != null ? p.Character : null;
                if (body == null) continue;
                var ability = body.GetComponent<ISpecialAbility>();
                if (!(ability is MidaruSpecial) && !(ability is IwadaruSpecial) && !(ability is DaruKingSpecial)) continue;
                var gauge = body.GetComponent<SpecialGauge>();
                if (gauge == null) continue;
                if (ForceMirror && gauge.IsFull && ability is MidaruSpecial && !ability.IsActive) ability.TryActivate();
                if (gauge.IsFull || ability.IsActive)
                {
                    m_idleSince.Remove(gauge);
                    continue;
                }
                if (!m_idleSince.TryGetValue(gauge, out float since))
                {
                    m_idleSince[gauge] = WatchedTime;
                    continue;
                }
                if (WatchedTime - since >= RefillDelay)
                {
                    gauge.Fill();
                    m_idleSince.Remove(gauge);
                }
            }
        }
    }
}
