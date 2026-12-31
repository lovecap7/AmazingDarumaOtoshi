using System.Collections.Generic;
using UnityEngine;

// 必殺技カットインの短縮版（同じ試合で同じ必殺技の2回目以降）。
//  ・元の演出の中から「見せる区間」だけをつないで流す（例：構え → 途中を飛ばす → 決めの一撃）
//  ・オン／オフと長さは MatchVfxSettings の「cutInShortRepeat」「cutInShortSeconds」で変えられる
public class CutInShort
{
    // ---------------- 2回目以降かどうか ----------------
    static Nakahira.DarumaMatch s_match;
    static readonly HashSet<string> s_seen = new HashSet<string>();   // この試合で、もうフル尺を見せた必殺技

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_match = null; s_seen.Clear(); }

    // カットインを始めるたびに1回だけ呼ぶ。短縮版にするなら true（key は必殺技ごとの名前）
    public static bool Next(string key)
    {
        var match = Nakahira.DarumaMatch.Current;
        if (!ReferenceEquals(match, s_match)) { s_match = match; s_seen.Clear(); }   // 試合が変わったら、またフル尺から
        bool again = !s_seen.Add(key);
        return again && MatchVfxSettings.Current.cutInShortRepeat;
    }

    // ---------------- 技名の文字（短縮版は早く・詰めて出す） ----------------
    public const float LetterStart = 0.12f, LetterInterval = 0.055f;

    public static float Seconds => Mathf.Max(0.5f, MatchVfxSettings.Current.cutInShortSeconds);

    // ---------------- 見せる区間 ----------------
    readonly float[] m_from, m_to, m_start;   // 元の演出の時刻（from〜to）と、短縮版での始まり（全体を 1 とした割合）
    readonly float m_seconds;

    // parts は {元の始まり, 元の終わり, 短縮版での長さの比} の並び
    public CutInShort(params float[] parts)
    {
        int n = parts.Length / 3;
        m_from = new float[n];
        m_to = new float[n];
        m_start = new float[n + 1];
        m_seconds = Seconds;
        float total = 0f;
        for (int i = 0; i < n; i++) total += parts[i * 3 + 2];
        for (int i = 0; i < n; i++)
        {
            m_from[i] = parts[i * 3];
            m_to[i] = parts[i * 3 + 1];
            m_start[i + 1] = m_start[i] + parts[i * 3 + 2] / total;
        }
    }

    public float Duration => m_seconds;

    // 短縮版の時刻が、何番目の区間か
    public int PartAt(float raw)
    {
        float u = raw / m_seconds;
        for (int i = m_from.Length - 1; i > 0; i--) if (u >= m_start[i]) return i;
        return 0;
    }

    public float PartFrom(int part) => m_from[part];

    // 短縮版の時刻 → 元の演出の時刻
    public float ToScene(float raw)
    {
        int i = PartAt(raw);
        return Mathf.Lerp(m_from[i], m_to[i], (raw / m_seconds - m_start[i]) / (m_start[i + 1] - m_start[i]));
    }

    // 区間のつなぎ目の、短い白い光（0〜1）
    public float FlashAt(float raw)
    {
        int i = PartAt(raw);
        return i == 0 ? 0f : Mathf.Clamp01(1f - (raw - m_start[i] * m_seconds) / 0.08f);
    }

    // 飛ばした所で出た火花などを消す（つなぎ目で一度に全部出てしまわないように）
    public static void ClearParticles(GameObject stage)
    {
        foreach (var ps in stage.GetComponentsInChildren<ParticleSystem>(true)) ps.Clear();
    }
}
