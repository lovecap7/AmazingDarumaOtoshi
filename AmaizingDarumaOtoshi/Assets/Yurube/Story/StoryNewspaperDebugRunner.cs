#if UNITY_EDITOR
using System;
using System.Collections;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Yurube.Story
{
    // だるま新聞を会話シーン・チュートリアル無しで即プレビューする開発用デバッグランナー（Editor専用・製品版除外）。
    //  ・F9 キーで上部の簡易デバッグバーを開閉
    //  ・プレビュー表示中は ←/→（または F7/F8）で全7章の新聞を連続切替
    //  ・Editor 側メニュー「Yurube/ストーリー/だるま新聞 プレビュー」からも直接呼び出し可能
    public class StoryNewspaperDebugRunner : MonoBehaviour
    {
        public const string PendingChapterPrefKey = "Yurube.Story.PendingNewspaperPreview";

        public struct ChapterEntry
        {
            public readonly string Id;
            public readonly string Label;
            public ChapterEntry(string id, string label) { Id = id; Label = label; }
        }

        public static readonly ChapterEntry[] Chapters =
        {
            new ChapterEntry("prelude",  "プロローグ"),
            new ChapterEntry("prologue", "序章"),
            new ChapterEntry("chapter1", "第1章"),
            new ChapterEntry("chapter2", "第2章"),
            new ChapterEntry("chapter3", "第3章"),
            new ChapterEntry("chapter4", "第4章"),
            new ChapterEntry("final",    "最終章"),
        };

        static StoryNewspaperDebugRunner s_instance;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => s_instance = null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void AutoInstall()
        {
            if (s_instance != null) return;
            EnsureInstance();
            string pending = EditorPrefs.GetString(PendingChapterPrefKey, "");
            if (!string.IsNullOrEmpty(pending))
            {
                EditorPrefs.DeleteKey(PendingChapterPrefKey);
                s_instance.StartCoroutine(s_instance.OpenDelayed(pending));
            }
        }

        static StoryNewspaperDebugRunner EnsureInstance()
        {
            if (s_instance != null) return s_instance;
            var go = new GameObject("StoryNewspaperDebugRunner");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<StoryNewspaperDebugRunner>();
            return s_instance;
        }

        public static bool IsPreviewing => s_instance != null && s_instance.m_previewing;
        public static string CurrentChapterId => s_instance != null ? s_instance.m_currentId : "";

        public static void ShowChapter(string chapterId)
        {
            if (!Application.isPlaying) return;
            EnsureInstance().OpenChapterInternal(chapterId);
        }

        public static void ClosePreview()
        {
            if (s_instance == null) return;
            s_instance.ClosePreviewInternal(hideBarToo: false);
        }

        bool m_barVisible;
        bool m_previewing;
        int m_currentIndex = 1; // 既定：序章
        string m_currentId = "prologue";
        string m_statusMessage = "";
        Coroutine m_routine;
        DialogueRunner m_runner;

        bool m_savedEnv;
        bool m_savedPauseSuppress;
        bool m_savedSpecialSuspended;
        bool m_savedMainMenuWasEnabled;
        MainMenu m_savedMainMenu;

        GUIStyle m_barBgStyle;
        GUIStyle m_btnStyle;
        GUIStyle m_btnActiveStyle;
        GUIStyle m_labelStyle;

        void OnDestroy()
        {
            ClosePreviewInternal(hideBarToo: true);
            if (s_instance == this) s_instance = null;
        }

        IEnumerator OpenDelayed(string chapterId)
        {
            yield return null;
            OpenChapterInternal(chapterId);
        }

        void Update()
        {
            var kb = Keyboard.current;
            if (kb == null) return;

            if (kb.f9Key.wasPressedThisFrame)
            {
                if (m_previewing)
                {
                    ClosePreviewInternal(hideBarToo: true);
                }
                else
                {
                    m_barVisible = !m_barVisible;
                    if (m_barVisible && !m_previewing)
                        m_statusMessage = "章ボタンで新聞を即表示";
                }
                return;
            }

            if (m_previewing)
            {
                if (kb.leftArrowKey.wasPressedThisFrame || kb.f7Key.wasPressedThisFrame)
                {
                    StepChapter(-1);
                }
                else if (kb.rightArrowKey.wasPressedThisFrame || kb.f8Key.wasPressedThisFrame)
                {
                    StepChapter(+1);
                }
                else if (kb.f5Key.wasPressedThisFrame)
                {
                    OpenChapterInternal(m_currentId);
                }
            }
        }

        void StepChapter(int delta)
        {
            int next = (m_currentIndex + delta + Chapters.Length) % Chapters.Length;
            OpenChapterInternal(Chapters[next].Id);
        }

        void OpenChapterInternal(string chapterId)
        {
            int idx = FindChapterIndex(chapterId);
            if (idx < 0) idx = 1;
            m_currentIndex = idx;
            m_currentId = Chapters[idx].Id;
            m_barVisible = true;

            StopRoutineAndRunner();

            var chapter = LoadChapterFresh(m_currentId);
            if (chapter == null || chapter.newspaper == null || string.IsNullOrEmpty(chapter.newspaper.headline))
            {
                m_statusMessage = "新聞データなし: " + m_currentId;
                Debug.LogWarning("[StoryDebug] 新聞データが見つかりませんでした: " + m_currentId);
                return;
            }

            m_statusMessage = Chapters[idx].Label + "（" + m_currentId + "）表示中";
            m_routine = StartCoroutine(RunPreviewRoutine(chapter.newspaper));
        }

        IEnumerator RunPreviewRoutine(StoryNewspaper paper)
        {
            m_previewing = true;
            EnterPreviewEnvironment();

            m_runner = DialogueRunner.Create();
            var canvas = m_runner.GetComponentInChildren<Canvas>(true);
            if (canvas != null) canvas.sortingOrder = 120;

            yield return m_runner.PlayNewspaper(paper);

            if (m_runner != null)
            {
                Destroy(m_runner.gameObject);
                m_runner = null;
            }
            m_previewing = false;
            m_routine = null;
            ExitPreviewEnvironment();
        }

        void ClosePreviewInternal(bool hideBarToo)
        {
            StopRoutineAndRunner();
            ExitPreviewEnvironment();
            m_previewing = false;
            if (hideBarToo) m_barVisible = false;
        }

        void StopRoutineAndRunner()
        {
            if (m_routine != null)
            {
                StopCoroutine(m_routine);
                m_routine = null;
            }
            if (m_runner != null)
            {
                m_runner.HideAllImmediate();
                Destroy(m_runner.gameObject);
                m_runner = null;
            }
        }

        void EnterPreviewEnvironment()
        {
            if (m_savedEnv) return;
            m_savedEnv = true;
            m_savedPauseSuppress = Nakagawa.PauseMenu.SuppressForStory;
            m_savedSpecialSuspended = SpecialInput.Suspended;
            m_savedMainMenu = FindAnyObjectByType<MainMenu>();
            m_savedMainMenuWasEnabled = m_savedMainMenu != null && m_savedMainMenu.enabled;

            Nakagawa.PauseMenu.SuppressForStory = true;
            SpecialInput.Suspended = true;
            if (m_savedMainMenu != null) m_savedMainMenu.enabled = false;
        }

        void ExitPreviewEnvironment()
        {
            if (!m_savedEnv) return;
            m_savedEnv = false;
            Nakagawa.PauseMenu.SuppressForStory = m_savedPauseSuppress;
            SpecialInput.Suspended = m_savedSpecialSuspended;
            if (m_savedMainMenu != null && m_savedMainMenuWasEnabled)
                m_savedMainMenu.enabled = true;
            m_savedMainMenu = null;
        }

        static int FindChapterIndex(string id)
        {
            for (int i = 0; i < Chapters.Length; i++)
            {
                if (string.Equals(Chapters[i].Id, id, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        // Editor 上で JSON を書き換えてすぐ試せるよう、まずディスク直読みを試みる
        static StoryChapter LoadChapterFresh(string chapterId)
        {
            string diskPath = Path.Combine(Application.dataPath, "Yurube/Story/Resources/Story", chapterId + ".json");
            if (File.Exists(diskPath))
            {
                try
                {
                    string json = File.ReadAllText(diskPath);
                    var ch = JsonUtility.FromJson<StoryChapter>(json);
                    if (ch != null)
                    {
                        if (string.IsNullOrEmpty(ch.id)) ch.id = chapterId;
                        return ch;
                    }
                }
                catch (Exception e)
                {
                    Debug.LogWarning("[StoryDebug] JSON読込失敗（Resourcesへフォールバック）: " + e.Message);
                }
            }
            return StoryData.Load(chapterId);
        }

        void EnsureGuiStyles()
        {
            if (m_barBgStyle != null) return;
            m_barBgStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(8, 8, 4, 4),
            };
            m_btnStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fixedHeight = 26,
                padding = new RectOffset(8, 8, 2, 2),
            };
            m_btnActiveStyle = new GUIStyle(m_btnStyle);
            m_btnActiveStyle.normal.textColor = new Color(1f, 0.86f, 0.30f);
            m_btnActiveStyle.fontStyle = FontStyle.Bold;
            m_labelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
            };
            m_labelStyle.normal.textColor = new Color(0.92f, 0.92f, 0.90f);
        }

        void OnGUI()
        {
            if (!m_barVisible) return;
            EnsureGuiStyles();

            const float h = 38f;
            GUILayout.BeginArea(new Rect(8f, 6f, Screen.width - 16f, h), m_barBgStyle);
            GUILayout.BeginHorizontal();

            GUILayout.Label("新聞デバッグ [F9]", m_labelStyle, GUILayout.Width(115f), GUILayout.Height(26f));

            for (int i = 0; i < Chapters.Length; i++)
            {
                bool active = m_previewing && i == m_currentIndex;
                if (GUILayout.Button(Chapters[i].Label, active ? m_btnActiveStyle : m_btnStyle, GUILayout.ExpandWidth(false)))
                {
                    OpenChapterInternal(Chapters[i].Id);
                }
            }

            GUILayout.Space(8f);
            if (GUILayout.Button("◀ 前 [←]", m_btnStyle, GUILayout.ExpandWidth(false))) StepChapter(-1);
            if (GUILayout.Button("▶ 次 [→]", m_btnStyle, GUILayout.ExpandWidth(false))) StepChapter(+1);
            if (GUILayout.Button("再読込 [F5]", m_btnStyle, GUILayout.ExpandWidth(false))) OpenChapterInternal(m_currentId);
            if (m_previewing && GUILayout.Button("新聞を閉じる", m_btnStyle, GUILayout.ExpandWidth(false)))
                ClosePreviewInternal(hideBarToo: false);
            if (GUILayout.Button("×", m_btnStyle, GUILayout.Width(28f)))
                ClosePreviewInternal(hideBarToo: true);

            GUILayout.FlexibleSpace();
            if (!string.IsNullOrEmpty(m_statusMessage))
                GUILayout.Label(m_statusMessage, m_labelStyle, GUILayout.Height(26f));

            GUILayout.EndHorizontal();
            GUILayout.EndArea();
        }
    }
}
#endif
