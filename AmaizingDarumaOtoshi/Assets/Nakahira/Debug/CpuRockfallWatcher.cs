using System.Collections.Generic;
using UnityEngine;
using Yurube;

namespace Nakahira.DebugTools
{
    // いわだるの落石と CPU の調査用(2026-12-07。CPU 設計メモ 13)
    //  ・いわだるが必殺技を撃った瞬間の、即死の範囲(4.5m)にいた敵の数・岩の連鎖で落とせる敵の数
    //  ・岩が落ちた数・ハンマーで壊された数・CPU が通りがかりに岩へ振った回数
    //  ・満タンのいわだるのそばの岩の輪(危ない岩)に、敵の CPU が入っていた時間(逃げる・それ以外)と入った回数
    //  ・岩の連鎖で落ちた段(砕けたときのログから)
    // (Unity MCP から CpuRockfallWatcher.Begin() で付ける。結果は Summary)
    public class CpuRockfallWatcher : MonoBehaviour
    {
        public static CpuRockfallWatcher Instance { get; private set; }

        public float WatchedTime { get; private set; }
        readonly List<string> m_log = new List<string>();
        public IReadOnlyList<string> Log => m_log;

        int m_activations, m_activationsKill, m_activationsChain;
        int m_rocksSpawned, m_rocksBroken, m_shatterRocks, m_shatterHits;
        float m_dangerTimeFlee, m_dangerTimeOther, m_dangerExposure;
        int m_dangerEnter;
        readonly HashSet<IwaRockfall> m_seenRocks = new HashSet<IwaRockfall>();
        readonly Dictionary<IwadaruSpecial, bool> m_wasActive = new Dictionary<IwadaruSpecial, bool>();
        readonly Dictionary<DarumaCharacter, bool> m_wasInside = new Dictionary<DarumaCharacter, bool>();

        public static CpuRockfallWatcher Begin()
        {
            if (Instance != null) Destroy(Instance.gameObject);
            var go = new GameObject("CpuRockfallWatcher");
            DontDestroyOnLoad(go);
            Instance = go.AddComponent<CpuRockfallWatcher>();
            return Instance;
        }

        public string Summary
        {
            get
            {
                int swings = 0;
                foreach (var cpu in FindObjectsByType<DarumaCpu>()) swings += cpu.RockBreakCount;
                return $"見張った時間 {WatchedTime:F0}秒 / いわだるの必殺技 {m_activations} 回(即死の範囲に敵あり {m_activationsKill}・岩の連鎖 2 人以上 {m_activationsChain})"
                    + $" / 岩 落ちた {m_rocksSpawned}・ハンマーで壊された {m_rocksBroken}・CPU が岩へ振った {swings}"
                    + $" / 必殺技で砕けた岩 {m_shatterRocks}・連鎖で段を落とした {m_shatterHits} 人"
                    + $" / 危ない岩の輪の中(CPU のべ):逃げる {m_dangerTimeFlee:F1}秒・ほか {m_dangerTimeOther:F1}秒・入った {m_dangerEnter} 回(危ない岩があった時間 {m_dangerExposure:F0}秒)";
            }
        }

        private void OnEnable() => Application.logMessageReceived += OnLog;
        private void OnDisable() => Application.logMessageReceived -= OnLog;
        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void OnLog(string message, string stack, LogType type)
        {
            if (message.Contains("落石: ハンマーで岩が壊された")) m_rocksBroken++;
            int i = message.IndexOf("落石: 岩");
            if (i >= 0)
            {
                // 「[いわだる] 落石: 岩N個が砕けた（M人の段を落とした）」
                m_shatterRocks += ParseNumberAfter(message, "落石: 岩");
                m_shatterHits += ParseNumberAfter(message, "砕けた（");
                m_log.Add(message);
            }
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
            if (match == null) return;
            float dt = Time.deltaTime;
            WatchedTime += dt;

            foreach (var rock in IwaRockfall.All)
            {
                if (rock != null && m_seenRocks.Add(rock)) m_rocksSpawned++;
            }

            var bodies = new List<(DarumaCharacter body, DarumaCpu cpu)>();
            foreach (var p in match.Players)
            {
                if (p == null || p.Character == null) continue;
                bodies.Add((p.Character, p.GetComponent<DarumaCpu>()));
            }

            // いわだるが撃った瞬間
            foreach (var (body, _) in bodies)
            {
                var iwa = body.GetComponent<IwadaruSpecial>();
                if (iwa == null) continue;
                m_wasActive.TryGetValue(iwa, out bool was);
                m_wasActive[iwa] = iwa.IsActive;
                if (!iwa.IsActive || was) continue;
                m_activations++;
                int kills = 0, chain = 0;
                Vector3 c = body.transform.position;
                foreach (var (other, _) in bodies)
                {
                    if (other == body || DarumaMatch.AreFriends(body, other)) continue;
                    if (Flat(other.transform.position, c) <= iwa.PredictRadius(0)) kills++;
                    foreach (var rock in IwaRockfall.All)
                    {
                        if (rock == null || !rock.IsSolid || rock.Owner != body) continue;
                        if (Flat(rock.transform.position, c) > iwa.AftershockRadius) continue;
                        if (Flat(other.transform.position, rock.transform.position) > IwaRockfall.BlastRadius + DarumaCharacter.kBodyRadius) continue;
                        chain++;
                        break;
                    }
                }
                if (kills > 0) m_activationsKill++;
                if (chain >= 2) m_activationsChain++;
                m_log.Add($"{WatchedTime:F1}s いわだる撃った:即死の範囲 {kills} 人・岩の連鎖 {chain} 人・岩 {IwaRockfall.CountOf(body)} 個");
            }

            // 危ない岩の輪に入っている敵の CPU
            bool anyDanger = false;
            foreach (var (body, cpu) in bodies)
            {
                if (cpu == null) continue;
                bool inside = false;
                foreach (var rock in IwaRockfall.All)
                {
                    if (!CpuRocks.IsEnemyRock(rock, body) || !CpuRocks.IsDangerous(rock)) continue;
                    anyDanger = true;
                    if (Flat(body.transform.position, rock.transform.position) <= IwaRockfall.BlastRadius + DarumaCharacter.kBodyRadius) inside = true;
                }
                m_wasInside.TryGetValue(body, out bool wasInside);
                m_wasInside[body] = inside;
                if (!inside) continue;
                if (!wasInside) m_dangerEnter++;
                if (cpu.StateName == "逃げる") m_dangerTimeFlee += dt;
                else m_dangerTimeOther += dt;
            }
            if (anyDanger) m_dangerExposure += dt;
        }

        private static float Flat(Vector3 a, Vector3 b)
        {
            a.y = 0.0f;
            b.y = 0.0f;
            return Vector3.Distance(a, b);
        }
    }
}
