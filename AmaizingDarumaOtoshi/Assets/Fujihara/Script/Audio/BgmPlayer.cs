using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// 全シーンの BGM を鳴らす係。ゲームが始まると自動で1つ作られ、シーンをまたいで残る（シーンに置く必要はない）。
//  ・シーンが変わると、そのシーンの BGM（MenuSounds の titleBgm / menuBgm / selectBgm / resultBgm）にクロスフェードで切り替える。
//    同じ種類のシーンへ移ったとき（例：メニュー ↔ メニュー）は止めずにそのまま流す
//  ・試合（DarumaMatch があるシーン）は MatchAudio が鳴らす（開始の笛と一緒に始まり、残り10秒で急ぎ、終わるとフェードアウト）。
//    ここでは流れていた BGM をフェードアウトするだけ
//  ・リザルトは、勝者のファンファーレが鳴り終わってから流す
//  ・どのシーンか分からない（テスト用のシーンなど）ときは、流れている BGM をそのまま続ける
// 実行中の切り替え（エディタと Development Build だけ）：
//   F7 / F8 … 今の画面の BGM を、BGM の候補（MenuSounds の bgmCandidates）の中で前 / 次へ切り替える
//   F9      … （エディタだけ）今流している曲を、その画面の BGM として MenuSounds に保存する
public class BgmPlayer : MonoBehaviour
{
    public enum Slot { None, Title, Menu, Select, Match, Result }

    const float Volume = 0.45f;          // MatchSounds.BgmVolume と同じ
    const float FadeTime = 0.6f;
    const float ResultDelay = 1.8f;      // 勝者のファンファーレを聞かせてから

    static BgmPlayer s_instance;
    static readonly Dictionary<Slot, AudioClip> s_picked = new Dictionary<Slot, AudioClip>();

    // 実行中に切り替えた曲（その画面）。null なら MenuSounds に入っている曲
    public static AudioClip Picked(Slot slot) => s_picked.TryGetValue(slot, out var c) ? c : null;
    // F7 / F8 で曲を切り替えたお知らせ（試合の BGM は MatchAudio がこれを聞いて差し替える）
    public static event System.Action<Slot> Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; s_picked.Clear(); Changed = null; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (s_instance != null) return;
        var go = new GameObject("BgmPlayer");
        DontDestroyOnLoad(go);
        s_instance = go.AddComponent<BgmPlayer>();
    }

    AudioSource m_a, m_b;         // 2つを交互に使ってクロスフェード
    AudioSource m_current;
    Slot m_slot = Slot.None;
    float m_startAt = -1f;        // この時刻（unscaled）になったら鳴らし始める（リザルトの待ち）
    AudioClip m_pending;
    string m_notice;
    float m_noticeUntil;

    void Awake()
    {
        m_a = MakeSource();
        m_b = MakeSource();
        SceneManager.sceneLoaded += OnSceneLoaded;
        GameSettings.AudioChanged += ApplyVolume;
        OnSceneLoaded(SceneManager.GetActiveScene(), LoadSceneMode.Single);
    }

    void OnDestroy()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
        GameSettings.AudioChanged -= ApplyVolume;
    }

    AudioSource MakeSource()
    {
        var s = gameObject.AddComponent<AudioSource>();
        s.playOnAwake = false;
        s.loop = true;
        s.spatialBlend = 0f;
        s.volume = 0f;
        return s;
    }

    // ---------------- シーンごとの曲 ----------------
    static Slot SlotOf(Scene scene)
    {
        string n = scene.name;
        if (Nakahira.DarumaMatch.Current != null && Nakahira.DarumaMatch.Current.gameObject.scene == scene) return Slot.Match;
        if (n.StartsWith("Title")) return Slot.Title;
        if (n == "MenuScene") return Slot.Menu;
        if (n == "SelectScene" || n == "MatchCheckScene" || n == "NetConnectScene") return Slot.Select;
        if (n.StartsWith("Result")) return Slot.Result;
        if (n == "AllStages" || n == "NetStages" || n == "net test" || n == "RallyScene") return Slot.Match;
        return Slot.None;
    }

    static string SlotName(Slot s)
    {
        switch (s)
        {
            case Slot.Title: return "タイトル";
            case Slot.Menu: return "メニュー";
            case Slot.Select: return "セレクト";
            case Slot.Match: return "試合";
            case Slot.Result: return "リザルト";
            default: return "-";
        }
    }

    // その画面で今鳴らす曲（切り替えた曲 → MenuSounds の曲）
    static AudioClip ClipFor(Slot slot)
    {
        var picked = Picked(slot);
        if (picked != null) return picked;
        var m = MenuSounds.Instance;
        if (m == null) return null;
        switch (slot)
        {
            case Slot.Title: return m.titleBgm;
            case Slot.Menu: return m.menuBgm;
            case Slot.Select: return m.selectBgm;
            case Slot.Result: return m.resultBgm;
            case Slot.Match: return MatchSounds.Instance.Bgm;
            default: return null;
        }
    }

    void OnSceneLoaded(Scene scene, LoadSceneMode mode)
    {
        if (mode != LoadSceneMode.Single) return;
        var slot = SlotOf(scene);
        if (slot == Slot.None) return;                 // 分からないシーン：今の曲を続ける
        if (slot == m_slot && slot != Slot.Result && slot != Slot.Match) return;   // 同じ種類の画面：止めずに続ける
        m_slot = slot;
        if (slot == Slot.Match) { FadeTo(null); return; }   // 試合の BGM は MatchAudio が鳴らす
        if (slot == Slot.Result)
        {
            // まず今の曲を止め、ファンファーレのあとで流す
            FadeTo(null);
            m_pending = ClipFor(slot);
            m_startAt = Time.unscaledTime + ResultDelay;
            return;
        }
        m_startAt = -1f;
        FadeTo(ClipFor(slot));
    }

    // 今の曲から clip へクロスフェード（null なら止める）
    void FadeTo(AudioClip clip)
    {
        if (m_current != null && m_current.clip == clip && m_current.isPlaying) return;
        var next = m_current == m_a ? m_b : m_a;
        m_fadingOut = m_current;
        m_current = clip != null ? next : null;
        if (m_current != null)
        {
            m_current.clip = clip;
            m_current.volume = 0f;
            m_current.Play();
        }
        m_fade = 0f;
    }

    AudioSource m_fadingOut;
    float m_fade = 1f;

    void Update()
    {
        if (m_startAt >= 0f && Time.unscaledTime >= m_startAt)
        {
            m_startAt = -1f;
            FadeTo(m_pending);
        }

        if (m_fade < 1f)
        {
            m_fade = Mathf.Min(1f, m_fade + Time.unscaledDeltaTime / FadeTime);
            if (m_fadingOut != null)
            {
                m_fadingOut.volume = Target * (1f - m_fade);
                if (m_fade >= 1f) { m_fadingOut.Stop(); m_fadingOut = null; }
            }
            if (m_current != null) m_current.volume = Target * m_fade;
        }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        DebugKeys();
#endif
    }

    static float Target => Volume * GameSettings.BgmVolume;

    void ApplyVolume()
    {
        if (m_current != null && m_fade >= 1f) m_current.volume = Target;
    }

    // ---------------- 実行中の切り替え（F7 / F8 / F9） ----------------
#if UNITY_EDITOR || DEVELOPMENT_BUILD
    void DebugKeys()
    {
        var k = Keyboard.current;
        if (k == null || m_slot == Slot.None) return;
        int step = k.f8Key.wasPressedThisFrame ? 1 : k.f7Key.wasPressedThisFrame ? -1 : 0;
        if (step != 0) Cycle(step);
#if UNITY_EDITOR
        if (k.f9Key.wasPressedThisFrame) Save();
#endif
    }

    // その画面の候補：いま入っている曲（試合は仮の合成 BGM も）＋ BGM の候補
    List<AudioClip> Candidates(Slot slot)
    {
        var list = new List<AudioClip>();
        var m = MenuSounds.Instance;
        void Add(AudioClip c) { if (c != null && !list.Contains(c)) list.Add(c); }
        if (slot == Slot.Match) { Add(m != null ? m.matchBgm : null); Add(SoundSynth.Bgm); }
        if (m != null)
        {
            Add(m.titleBgm); Add(m.menuBgm); Add(m.selectBgm); Add(m.matchBgm); Add(m.resultBgm);
            foreach (var c in m.bgmCandidates) Add(c);
        }
        return list;
    }

    void Cycle(int step)
    {
        var list = Candidates(m_slot);
        if (list.Count == 0) { Notice("BGM の候補がありません（MenuSounds の BGM 候補に入れてください）"); return; }
        var now = ClipFor(m_slot);
        int i = list.IndexOf(now);
        i = ((i < 0 ? 0 : i + step) % list.Count + list.Count) % list.Count;
        var clip = list[i];
        s_picked[m_slot] = clip;
        if (m_slot == Slot.Match) Changed?.Invoke(m_slot);   // 試合は MatchAudio が差し替える
        else { m_startAt = -1f; FadeTo(clip); }
        Notice($"BGM［{SlotName(m_slot)}］ {i + 1}/{list.Count}　{clip.name}");
    }

#if UNITY_EDITOR
    void Save()
    {
        var m = MenuSounds.Instance;
        var clip = ClipFor(m_slot);
        if (m == null || clip == null) return;
        if (clip == SoundSynth.Bgm) clip = null;   // 仮の合成 BGM は「空欄」として保存
        UnityEditor.Undo.RecordObject(m, "BGM を保存");
        switch (m_slot)
        {
            case Slot.Title: m.titleBgm = clip; break;
            case Slot.Menu: m.menuBgm = clip; break;
            case Slot.Select: m.selectBgm = clip; break;
            case Slot.Match: m.matchBgm = clip; break;
            case Slot.Result: m.resultBgm = clip; break;
        }
        UnityEditor.EditorUtility.SetDirty(m);
        UnityEditor.AssetDatabase.SaveAssetIfDirty(m);
        Notice($"BGM［{SlotName(m_slot)}］を「{(clip != null ? clip.name : "仮の合成 BGM")}」に保存しました");
    }
#endif

    void Notice(string text)
    {
        m_notice = text;
        m_noticeUntil = Time.unscaledTime + 3f;
        Debug.Log("[BGM] " + text);
    }

    GUIStyle m_style;

    void OnGUI()
    {
        if (Time.unscaledTime > m_noticeUntil || string.IsNullOrEmpty(m_notice)) return;
        if (m_style == null) m_style = new GUIStyle(GUI.skin.box) { fontSize = 22, alignment = TextAnchor.MiddleLeft, wordWrap = false };
        GUI.depth = -3000;
        string help = "F7 / F8：前 / 次の曲" +
#if UNITY_EDITOR
                      "　F9：この画面の BGM に保存";
#else
                      "";
#endif
        var size = m_style.CalcSize(new GUIContent(m_notice));
        float w = Mathf.Max(size.x, m_style.CalcSize(new GUIContent(help)).x) + 30f;
        GUI.Box(new Rect(Screen.width - w - 20f, 20f, w, 80f), m_notice + "\n" + help, m_style);
    }
#endif
}
