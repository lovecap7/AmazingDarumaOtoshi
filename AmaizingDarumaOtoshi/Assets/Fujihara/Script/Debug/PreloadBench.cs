using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using Nakahira;
using UnityEngine;
using UnityEngine.SceneManagement;

// 一時的な計測用（あとで消す）。起動引数 -preloadBench <出力ファイル> のときだけ動く
public class PreloadBench : MonoBehaviour
{
    const BindingFlags F = BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public;
    string m_out, m_phase = "boot";
    readonly StringBuilder m_log = new StringBuilder();
    readonly Dictionary<string, float> m_worst = new Dictionary<string, float>();
    readonly List<string> m_order = new List<string>();
    long m_last; float m_phaseAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Boot()
    {
#if UNITY_EDITOR
        string file = UnityEditor.SessionState.GetString("PreloadBench", "");
        if (file == "") return;
        if (file.Contains("off")) s_restore = true;
        if (s_restore) MatchSettings.Instance.preloadAssets = false;
        UnityEditor.SessionState.EraseString("PreloadBench");
        var bench = new GameObject("PreloadBench");
        DontDestroyOnLoad(bench);
        bench.AddComponent<PreloadBench>().m_out = file;
#else
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-preloadBench");
        if (i < 0 || i + 1 >= args.Length) return;
        if (args[i + 1].Contains("off")) MatchSettings.Instance.preloadAssets = false;
        var go = new GameObject("PreloadBench");
        DontDestroyOnLoad(go);
        go.AddComponent<PreloadBench>().m_out = args[i + 1];
#endif
    }

    IEnumerator Start()
    {
        Application.runInBackground = true;
#if UNITY_EDITOR
        UnityEditorInternal.ProfilerDriver.profileEditor = false;
        UnityEditorInternal.ProfilerDriver.enabled = true;
#endif
        Application.logMessageReceived += (m, s, t) => { if (t == LogType.Exception || t == LogType.Error) m_log.AppendLine("ERR " + m + " | " + s.Split('\n')[0]); };
        m_last = System.Diagnostics.Stopwatch.GetTimestamp();
        yield return Guard(Run());
        Write("done");
#if UNITY_EDITOR
        UnityEditorInternal.ProfilerDriver.enabled = false;
#endif
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    // 例外で止まっても結果を書き出す
    IEnumerator Guard(IEnumerator e)
    {
        var stack = new Stack<IEnumerator>();
        stack.Push(e);
        while (stack.Count > 0)
        {
            object cur;
            try { if (!stack.Peek().MoveNext()) { stack.Pop(); continue; } cur = stack.Peek().Current; }
            catch (Exception ex) { m_log.AppendLine("EX " + ex); yield break; }
            if (cur is IEnumerator inner) stack.Push(inner); else yield return cur;
        }
    }

    static bool s_restore;
    void OnDestroy() { if (s_restore) MatchSettings.Instance.preloadAssets = true; s_restore = false; }

    void Update()
    {
        QualitySettings.vSyncCount = 0;
        Application.targetFrameRate = 200;
        long now = System.Diagnostics.Stopwatch.GetTimestamp();
        float ms = (now - m_last) * 1000f / System.Diagnostics.Stopwatch.Frequency;
        m_last = now;
        if (!m_worst.ContainsKey(m_phase)) { m_worst[m_phase] = 0f; m_order.Add(m_phase); m_phaseAt = Time.realtimeSinceStartup; }
        m_worst[m_phase] = Mathf.Max(m_worst[m_phase], ms);
        if (ms > 30f) Explain();
        if (ms > 25f) m_log.AppendLine($"{Time.realtimeSinceStartup:F2}s {m_phase} (+{Time.realtimeSinceStartup - m_phaseAt:F2}s) {ms:F0}ms{(Fader.IsBusy ? " (隠れている間)" : "")}");
    }

#if UNITY_EDITOR
    // 直前のフレームで重かった処理を、いちばん重い枝をたどって書く
    void Explain()
    {
        int frame = UnityEditorInternal.ProfilerDriver.lastFrameIndex;
        for (int f = frame; f > frame - 6 && f >= 0; f--)
        {
            using (var v = UnityEditorInternal.ProfilerDriver.GetHierarchyFrameDataView(f, 0, UnityEditor.Profiling.HierarchyFrameDataView.ViewModes.MergeSamplesWithTheSameName, UnityEditor.Profiling.HierarchyFrameDataView.columnTotalTime, false))
            {
                if (v == null || !v.valid || v.frameTimeMs < 30f) continue;
                var s = new StringBuilder($"    [{v.frameTimeMs:F0}ms] ");
                Walk(v, v.GetRootItemID(), 0, s);
                m_log.AppendLine(s.ToString());
                return;
            }
        }
    }

    static void Walk(UnityEditor.Profiling.HierarchyFrameDataView v, int id, int depth, StringBuilder s)
    {
        if (depth > 14) return;
        var kids = new List<int>();
        v.GetItemChildren(id, kids);
        kids.Sort((a, b) => v.GetItemColumnDataAsFloat(b, UnityEditor.Profiling.HierarchyFrameDataView.columnTotalTime).CompareTo(v.GetItemColumnDataAsFloat(a, UnityEditor.Profiling.HierarchyFrameDataView.columnTotalTime)));
        int shown = 0;
        foreach (var k in kids)
        {
            float ms = v.GetItemColumnDataAsFloat(k, UnityEditor.Profiling.HierarchyFrameDataView.columnTotalTime);
            if (ms < v.frameTimeMs * 0.12f || shown++ >= 3) break;
            s.Append($" > {v.GetItemName(k)}({ms:F0})");
            Walk(v, k, depth + 1, s);
        }
    }
#else
    void Explain() { }
#endif

    void Write(string end)
    {
        var s = new StringBuilder("== 場面ごとの一番重いフレーム ==\n");
        foreach (var k in m_order) s.AppendLine($"{m_worst[k],7:F0}ms  {k}");
        s.AppendLine("== 25ms を超えたフレーム ==").Append(m_log).AppendLine(end);
        File.WriteAllText(m_out, s.ToString());
    }

    static IEnumerator Real(float t) { for (float e = 0f; e < t; e += Time.unscaledDeltaTime) yield return null; }

    IEnumerator GoTo(string scene)
    {
        m_phase = "遷移→" + scene;
        while (Fader.IsBusy) yield return null;
        Fader.Load(scene);
        float limit = Time.realtimeSinceStartup + 60f;
        while ((SceneManager.GetActiveScene().name != scene || Fader.IsBusy) && Time.realtimeSinceStartup < limit) yield return null;
        Write("途中");
    }

    IEnumerator Run()
    {
        m_phase = "起動";
        yield return Real(1f);
        while (Fader.IsBusy) yield return null;
        m_log.AppendLine($"タイトルが見えるまで {Time.realtimeSinceStartup:F1}s");
        m_phase = "タイトル";
        yield return Real(3f);

        if (m_out.Contains("quick"))
        {
            var r = GameModelSettings.Current.roster;
            yield return Match(r, new[] { "akadaru", "daruking", "iwadaru", "midaru" }, "Stage18", true);
            m_phase = "リザルト";
            float until = Time.realtimeSinceStartup + 20f;
            while (SceneManager.GetActiveScene().name != "ResultTowerScene" && Time.realtimeSinceStartup < until) yield return null;
            yield return Real(9f);
            yield break;
        }
        yield return GoTo("SelectScene");
        var sel = FindAnyObjectByType<MatchSelect>();
        var roster = GameModelSettings.Current.roster;
        yield return Real(0.5f);
        var tiles = (IList)typeof(MatchSelect).GetField("stageTiles", F).GetValue(sel);
        var phase = typeof(MatchSelect).GetField("phase", F);
        for (int round = 1; round <= 2; round++)
        {
            for (int i = 0; i < tiles.Count; i++)
            {
                m_phase = $"セレクト プレビュー{i} {round}回目";
                phase.SetValue(sel, Enum.Parse(phase.FieldType, "Stage"));
                typeof(MatchSelect).GetMethod("ShowPreview", F).Invoke(sel, new[] { tiles[i] });
                yield return Real(0.35f);
            }
        }
        yield return Match(roster, new[] { "akadaru", "aodaru", "midaru", "iwadaru" }, "Stage23", false);
        yield return Match(roster, new[] { "hebidaru", "darumaotoshi", "kidaru", "daruking" }, "Stage18", true);
        m_phase = "リザルト";
        float limit = Time.realtimeSinceStartup + 30f;
        while (SceneManager.GetActiveScene().name != "ResultTowerScene" && Time.realtimeSinceStartup < limit) yield return null;
        yield return Real(9f);
    }

    IEnumerator Match(SelectRoster roster, string[] ids, string stage, bool finish)
    {
        var list = new List<MatchSetup.Entry>();
        for (int i = 0; i < 4; i++)
            list.Add(new MatchSetup.Entry { playerIndex = i, deviceId = -1, deviceName = "None", character = roster.characters.Find(c => c.id == ids[i]) });
        MatchSetup.Set(list, roster.stages.Find(s => s.id == stage));
        Nakagawa.StageSwitcher.RequestStage(stage);
        yield return GoTo("AllStages");
        var m = DarumaMatch.Current;
        m_phase = "試合開始 " + stage;
        yield return Real(5f);
        for (int round = 1; round <= 1; round++)
        {
            for (int i = 0; i < 4; i++)
            {
                var c = m.Players[i].Character;
                if (c == null) { m_log.AppendLine(ids[i] + " 体が無い"); continue; }
                var gauge = c.GetComponent<Yurube.SpecialGauge>();
                var ab = c.GetComponent<Yurube.ISpecialAbility>();
                if (gauge == null || ab == null) { m_log.AppendLine(ids[i] + " 必殺技が無い"); continue; }
                m_phase = $"必殺技 {ids[i]} {round}回目";
                Write("途中");
                gauge.Fill();
                yield return null;
                bool ok = ab.TryActivate();
                if (!ok) m_log.AppendLine($"{ids[i]} {round}回目 発動できず");
                yield return Real(0.5f);
                float limit = Time.realtimeSinceStartup + 9f;
                while (Yurube.SpecialInput.IsAnyCutInPlaying && Time.realtimeSinceStartup < limit) yield return null;
                yield return Real(2.5f);
            }
            m_phase = $"撃墜 {stage} {round}回目";
            var victim = m.Players[round].Character;
            if (victim != null)
            {
                var p = new Vector3(0f, -30f, 30f);
                victim.transform.position = p;
                if (victim.Rigidbody != null) victim.Rigidbody.position = p;
            }
            yield return Real(5f);
            Write("途中");
        }
        if (finish)
        {
            typeof(MatchPlayer).GetProperty("Stocks", F).GetSetMethod(true).Invoke(m.Players[0], new object[] { 9 });
            typeof(DarumaMatch).GetMethod("Finish", F).Invoke(m, new object[] { DarumaMatch.FinishReason.TimeUp });
        }
        else Time.timeScale = 1f;
    }
}
