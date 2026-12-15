using System.Collections;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Nakahira.DebugTools
{
    // 相殺(ハンマーのかち合い)の紹介動画を撮るための台本(2026-12-15。Unity MCP から動かす)
    // AllStages の Stage04(栞の橋)で 2 人の試合を始めてから ClashVideoDirector.Begin(積み木のプレハブ, 字幕のフォント) で付ける。
    // キャラを ScriptedCommandSource で動かし、カメラ・字幕も台本どおりに切り替える。終わると Done が true になる
    // (録画は Unity Recorder で外から始める・止める。試合のカメラ MatchCamera は撮っている間だけ止める)
    public class ClashVideoDirector : MonoBehaviour
    {
        public static ClashVideoDirector Instance { get; private set; }

        public bool Done { get; private set; }
        public string Log => m_log.ToString();

        TumikiBlock m_tumikiPrefab;
        TMP_FontAsset m_font;
        DarumaCharacter m_a;
        DarumaCharacter m_b;
        ScriptedCommandSource m_inputA;
        ScriptedCommandSource m_inputB;
        Camera m_camera;
        Behaviour m_matchCamera;
        TextMeshProUGUI m_caption;
        TextMeshProUGUI m_subCaption;
        Image m_captionBack;
        readonly System.Text.StringBuilder m_log = new System.Text.StringBuilder();

        // カメラ(試合と同じ見下ろしの向き。寄り・角度だけ変える)
        Vector3 m_camTarget;
        float m_camDistance = 25.0f;
        float m_camPitch = 40.0f;
        float m_camFov = 25.0f;

        public static ClashVideoDirector Begin(TumikiBlock tumikiPrefab, TMP_FontAsset font)
        {
            if (Instance != null) Destroy(Instance.gameObject);
            var go = new GameObject("ClashVideoDirector");
            Instance = go.AddComponent<ClashVideoDirector>();
            Instance.m_tumikiPrefab = tumikiPrefab;
            Instance.m_font = font;
            return Instance;
        }

        private void Start()
        {
            StartCoroutine(Run());
        }

        private void LateUpdate()
        {
            if (m_camera == null) return;
            Quaternion rot = Quaternion.Euler(m_camPitch, 0.0f, 0.0f);
            m_camera.transform.SetPositionAndRotation(m_camTarget - rot * Vector3.forward * m_camDistance, rot);
            m_camera.fieldOfView = m_camFov;
        }

        private IEnumerator Run()
        {
            DarumaMatch match = DarumaMatch.Current;
            while (match == null || match.IsCountingDown || match.Players.Count < 2 || match.Players[0].Character == null || match.Players[1].Character == null)
            {
                yield return null;
                match = DarumaMatch.Current;
            }
            m_a = match.Players[0].Character;
            m_b = match.Players[1].Character;
            foreach (var p in match.Players)
            {
                var cpu = p.GetComponent<DarumaCpu>();
                if (cpu != null) cpu.enabled = false;
            }
            m_inputA = ScriptedCommandSource.Attach(m_a);
            m_inputB = ScriptedCommandSource.Attach(m_b);
            var spawner = FindAnyObjectByType<Nakagawa.TumikiSpawner>();
            if (spawner != null) spawner.enabled = false;

            m_camera = Camera.main;
            m_matchCamera = m_camera.GetComponent<Nakagawa.MatchCamera>();
            if (m_matchCamera != null) m_matchCamera.enabled = false;
            BuildCaption();
            DarumaHammer.Clashed += OnClashed;

            // ---- タイトル ----
            Setup(new Vector3(-1.1f, 0, 0.5f), 90, new Vector3(1.1f, 0, 0.5f), -90);
            Cam(new Vector3(0, 0, 0.5f), 26.0f, 40.0f);
            Caption("ハンマーの「相殺」", "2人が向き合って同時に薙ぎ払うと、かち合って仕切り直しになる");
            yield return Wait(3.0f);

            // ---- 1.  同時に振ると相殺(引き) ----
            Caption("1.  向き合って同時に振ると相殺", "0.1秒止まって、2人とも 2.5m 下がる（その間は操作できない）");
            for (int i = 0; i < 2; i++)
            {
                Setup(new Vector3(-1.1f, 0, 0.5f), 90, new Vector3(1.1f, 0, 0.5f), -90);
                yield return Wait(0.8f);
                m_inputA.Sweep();
                m_inputB.Sweep();
                yield return Wait(1.8f);
            }

            // ---- 寄り ----
            Cam(new Vector3(0, 0.5f, 0.5f), 14.0f, 35.0f);
            Caption("1.  向き合って同時に振ると相殺", "寄りで見ると");
            for (int i = 0; i < 2; i++)
            {
                Setup(new Vector3(-1.1f, 0, 0.5f), 90, new Vector3(1.1f, 0, 0.5f), -90);
                yield return Wait(0.8f);
                m_inputA.Sweep();
                m_inputB.Sweep();
                yield return Wait(1.8f);
            }

            // 少し遅れて振っても相殺になる
            Caption("1.  向き合って同時に振ると相殺", "相手より少し遅れて振っても、相手のハンマーが届く前なら相殺になる");
            Setup(new Vector3(-1.1f, 0, 0.5f), 90, new Vector3(1.1f, 0, 0.5f), -90);
            yield return Wait(0.8f);
            m_inputA.Sweep();
            yield return Wait(0.12f);
            m_inputB.Sweep();
            yield return Wait(2.0f);

            // ---- もっと寄ってスロー ----
            Cam(new Vector3(0, 0.4f, 0.5f), 12.0f, 32.0f);
            Caption("1.  向き合って同時に振ると相殺", "スロー（1/4 の速さ）");
            Setup(new Vector3(-1.1f, 0, 0.5f), 90, new Vector3(1.1f, 0, 0.5f), -90);
            yield return Wait(0.6f);
            Time.timeScale = 0.25f;
            m_inputA.Sweep();
            m_inputB.Sweep();
            yield return Wait(1.6f);
            Time.timeScale = 1.0f;
            yield return Wait(0.6f);

            // ---- 2.  奈落の際 ----
            Cam(new Vector3(-6.6f, 0.0f, -8.0f), 15.0f, 48.0f);
            Caption("2.  奈落の際で相殺しても落ちない", "ノックバックは足場の端の手前で止まる（右の青い方の後ろは奈落）");
            for (int i = 0; i < 2; i++)
            {
                Setup(new Vector3(-9.2f, 0, -8.0f), 90, new Vector3(-7.0f, 0, -8.0f), -90);
                yield return Wait(1.0f);
                m_inputA.Sweep();
                m_inputB.Sweep();
                yield return Wait(2.2f);
                m_log.AppendLine($"edge {i}: B x={m_b.transform.position.x:F2} y={m_b.transform.position.y:F2}");
            }

            // ---- 3.  背後から ----
            Cam(new Vector3(-9.0f, 0.3f, 8.0f), 15.0f, 38.0f);
            Caption("3.  背後から殴ると相殺にならない", "相手が前を向いて振っていても、背中に当たればふつうに積み木が飛ぶ");
            for (int i = 0; i < 2; i++)
            {
                Setup(new Vector3(-11.2f, 0, 8.0f), 90, new Vector3(-9.0f, 0, 8.0f), 90);
                yield return Wait(1.0f);
                int before = m_b.Stack.Count;
                m_inputB.Sweep();
                m_inputA.Sweep();
                yield return Wait(2.2f);
                m_log.AppendLine($"back {i}: B stack {before} -> {m_b.Stack.Count}");
            }

            // ---- おわり ----
            Setup(new Vector3(-1.1f, 0, 0.5f), 90, new Vector3(1.1f, 0, 0.5f), -90);
            Cam(new Vector3(0, 0, 0.5f), 26.0f, 40.0f);
            Caption("相殺のまとめ", "向き合って同時に振る → 相殺／奈落には落ちない／背後からは相殺にならない");
            yield return Wait(3.0f);

            DarumaHammer.Clashed -= OnClashed;
            Done = true;
        }

        private void OnDestroy()
        {
            DarumaHammer.Clashed -= OnClashed;
            Time.timeScale = 1.0f;
        }

        private void OnClashed(HammerClashInfo info)
        {
            m_log.AppendLine($"clash t={Time.time:F2} at {info.Point}");
        }

        // 実時間ではなくゲームの時間で待つ(録画は一定のフレームレートで進むので、ゲームの時間が動画の時間になる)
        private static IEnumerator Wait(float seconds)
        {
            float end = Time.time + seconds;
            while (Time.time < end) yield return null;
        }

        // 2 人を置き直す(向きは度。+X 向きが 90)。積み木を 3 段にそろえ、落ちている積み木を消す
        private void Setup(Vector3 posA, float yawA, Vector3 posB, float yawB)
        {
            Place(m_a, posA, yawA);
            Place(m_b, posB, yawB);
            var loose = new List<TumikiBlock>();
            foreach (var block in TumikiBlock.All)
            {
                if (block != null && block.CurrentState != TumikiBlock.State.Stacked) loose.Add(block);
            }
            foreach (var block in loose) Destroy(block.gameObject);
        }

        private void Place(DarumaCharacter c, Vector3 pos, float yaw)
        {
            c.Teleport(pos, Mathf.DeltaAngle(c.transform.eulerAngles.y, yaw));
            c.Rigidbody.linearVelocity = Vector3.zero;
            while (c.Stack.Count < 3 && m_tumikiPrefab != null)
            {
                TumikiBlock block = Instantiate(m_tumikiPrefab, c.transform.position, c.transform.rotation);
                block.SetColor((TumikiColor)(c.Stack.Count % 4));
                c.Stack.AddBottom(block);
            }
        }

        private void Cam(Vector3 target, float distance, float pitch, float fov = 25.0f)
        {
            m_camTarget = target;
            m_camDistance = distance;
            m_camPitch = pitch;
            m_camFov = fov;
        }

        private void Caption(string title, string sub)
        {
            m_caption.text = title;
            m_subCaption.text = sub;
        }

        private void BuildCaption()
        {
            var canvasGo = new GameObject("ClashVideoCaption");
            canvasGo.transform.SetParent(transform, false);
            var canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.matchWidthOrHeight = 1.0f;

            var back = new GameObject("Back").AddComponent<Image>();
            back.transform.SetParent(canvasGo.transform, false);
            back.color = new Color(0.0f, 0.0f, 0.0f, 0.55f);
            var br = back.rectTransform;
            br.anchorMin = new Vector2(0.0f, 1.0f);
            br.anchorMax = new Vector2(1.0f, 1.0f);
            br.pivot = new Vector2(0.5f, 1.0f);
            br.sizeDelta = new Vector2(0.0f, 150.0f);
            br.anchoredPosition = Vector2.zero;
            m_captionBack = back;

            m_caption = MakeText(canvasGo.transform, 64, new Vector2(0, -18), 80);
            m_subCaption = MakeText(canvasGo.transform, 36, new Vector2(0, -98), 46);
        }

        private TextMeshProUGUI MakeText(Transform parent, float size, Vector2 pos, float height)
        {
            var t = new GameObject("Text").AddComponent<TextMeshProUGUI>();
            t.transform.SetParent(parent, false);
            if (m_font != null) t.font = m_font;
            t.fontSize = size;
            t.color = Color.white;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            var r = t.rectTransform;
            r.anchorMin = new Vector2(0.0f, 1.0f);
            r.anchorMax = new Vector2(1.0f, 1.0f);
            r.pivot = new Vector2(0.5f, 1.0f);
            r.sizeDelta = new Vector2(-80.0f, height);
            r.anchoredPosition = pos;
            return t;
        }
    }
}
