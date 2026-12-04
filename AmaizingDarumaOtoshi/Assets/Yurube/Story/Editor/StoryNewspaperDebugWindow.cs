#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

namespace Yurube.Story
{
    // だるま新聞を会話シーン・チュートリアルなしで即確認するための Unity エディタウィンドウ。
    // メニュー「Yurube/ストーリー/だるま新聞 プレビュー」から開ける。製品版ビルドには含まれない。
    public class StoryNewspaperDebugWindow : EditorWindow
    {
        [MenuItem("Yurube/ストーリー/だるま新聞 プレビューウィンドウ")]
        static void OpenWindow()
        {
            var win = GetWindow<StoryNewspaperDebugWindow>("だるま新聞 プレビュー");
            win.minSize = new Vector2(340f, 360f);
            win.Show();
        }

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/序章（おにぎり）")]
        static void QuickShowPrologue() => TriggerChapter("prologue");

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/プロローグ（古い槌）")]
        static void QuickShowPrelude() => TriggerChapter("prelude");

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/第1章")]
        static void QuickShowChapter1() => TriggerChapter("chapter1");

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/第2章")]
        static void QuickShowChapter2() => TriggerChapter("chapter2");

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/第3章")]
        static void QuickShowChapter3() => TriggerChapter("chapter3");

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/第4章")]
        static void QuickShowChapter4() => TriggerChapter("chapter4");

        [MenuItem("Yurube/ストーリー/新聞をすぐ見る/最終章")]
        static void QuickShowFinal() => TriggerChapter("final");

        static void TriggerChapter(string chapterId)
        {
            if (EditorApplication.isPlaying)
            {
                StoryNewspaperDebugRunner.ShowChapter(chapterId);
            }
            else
            {
                EditorPrefs.SetString(StoryNewspaperDebugRunner.PendingChapterPrefKey, chapterId);
                EditorApplication.isPlaying = true;
            }
        }

        void OnGUI()
        {
            EditorGUILayout.Space(6);
            EditorGUILayout.LabelField("だるま新聞 クイックプレビュー", EditorStyles.boldLabel);
            EditorGUILayout.HelpBox(
                "会話・チュートリアルを飛ばして、各章の「だるま新聞」だけを即表示します。\n" +
                "停止中に押すと自動で Play モードに入り表示します。\n" +
                "ゲーム再生中は F9 キーで画面上部バー開閉、←/→ で章切替、F5 で JSON 再読込ができます。",
                MessageType.Info);

            EditorGUILayout.Space(6);
            var chapters = StoryNewspaperDebugRunner.Chapters;
            for (int i = 0; i < chapters.Length; i++)
            {
                var c = chapters[i];
                bool isCurrent = Application.isPlaying
                    && StoryNewspaperDebugRunner.IsPreviewing
                    && StoryNewspaperDebugRunner.CurrentChapterId == c.Id;

                var prevBg = GUI.backgroundColor;
                if (isCurrent) GUI.backgroundColor = new Color(1f, 0.86f, 0.40f);
                if (GUILayout.Button(c.Label + "  (" + c.Id + ".json)", GUILayout.Height(30f)))
                {
                    TriggerChapter(c.Id);
                }
                GUI.backgroundColor = prevBg;
            }

            EditorGUILayout.Space(10);
            using (new EditorGUI.DisabledScope(!Application.isPlaying || !StoryNewspaperDebugRunner.IsPreviewing))
            {
                EditorGUILayout.BeginHorizontal();
                if (GUILayout.Button("最新の JSON で再表示", GUILayout.Height(28f)))
                {
                    StoryNewspaperDebugRunner.ShowChapter(StoryNewspaperDebugRunner.CurrentChapterId);
                }
                if (GUILayout.Button("新聞を閉じる", GUILayout.Height(28f)))
                {
                    StoryNewspaperDebugRunner.ClosePreview();
                }
                EditorGUILayout.EndHorizontal();
            }
        }
    }
}
#endif
