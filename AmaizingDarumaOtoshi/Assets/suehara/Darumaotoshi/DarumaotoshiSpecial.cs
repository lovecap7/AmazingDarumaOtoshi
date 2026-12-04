using Nakahira;
using UnityEngine;

namespace Yurube
{
    // だるまおとしの必殺技(2026-12-04 suehara。仮)
    // ・発動すると、効果時間のあいだ移動速度が上がる
    // ・速くなっている間は足もとに残像の線(TrailRenderer)を引く
    // 速さを掛けるのはホストだけ(ネット対戦のクライアントはカットインと線だけ)
    [DefaultExecutionOrder(-100)]   // DarumaCharacter の FixedUpdate より先に速度の倍率を渡す
    [RequireComponent(typeof(DarumaCharacter))]
    public class DarumaotoshiSpecial : MonoBehaviour, ISpecialAbility, INetSpecial
    {
        [Header("必殺技(仮)")]
        [Tooltip("技名(カットインに出す)")]
        [SerializeField] string m_specialName = "だるま疾走";
        [Tooltip("効果時間(秒)")]
        [SerializeField] float m_duration = 6.0f;
        [Tooltip("移動速度の倍率")]
        [SerializeField] float m_speedMultiplier = 1.6f;
        [SerializeField] Color m_cutInColor = new Color(0.97f, 0.82f, 0.24f);
        [Tooltip("発動をConsoleに出す(テスト用)")]
        [SerializeField] bool m_logSpecial = true;

        const int kNetActivate = 0;
        static Material s_trailMaterial;

        DarumaCharacter m_character;
        SpecialGauge m_gauge;
        TrailRenderer m_trail;
        float m_activeUntil;

        public bool IsActive => Time.time < m_activeUntil;
        public float RemainingSeconds => Mathf.Max(0.0f, m_activeUntil - Time.time);
        public float SpeedMultiplier => m_speedMultiplier;

        void Awake()
        {
            m_character = GetComponent<DarumaCharacter>();
            m_gauge = GetComponent<SpecialGauge>();
            if (m_gauge == null) m_gauge = gameObject.AddComponent<SpecialGauge>();
        }

        void Update()
        {
            if (m_trail != null) m_trail.emitting = IsActive;
            if (m_gauge == null || !IsLocalHuman()) return;
            if (SpecialInput.WasPressed(m_character)) TryActivate();
        }

        void FixedUpdate()
        {
            if (!IsActive || m_character == null || !m_character.CanBeAffected) return;
            if (SpecialNet.IsClient) return;
            m_character.RequestSpeedScale(Mathf.Max(1.0f, m_speedMultiplier));
        }

        // CPU のだるまおとしが、人間のキー入力で必殺技を出さないようにする
        bool IsLocalHuman()
        {
            if (DarumaMatch.Current == null) return true;   // ラボ
            foreach (var p in DarumaMatch.Current.Players)
                if (p.Character == m_character) return !p.IsCpu;
            return false;
        }

        // ラボ・CPU からも呼べる。発動できたら true
        public bool TryActivate()
        {
            if (m_gauge == null || !m_gauge.IsFull) return false;
            if (m_character == null || !m_character.CanBeAffected) return false;
            if (IsActive) return false;   // 効いている間は重ねがけしない

            m_gauge.Consume();
            SpecialNet.Send(m_character, this, kNetActivate, new[] { m_duration });
            Play(m_duration);
            if (m_logSpecial) Debug.Log($"[だるまおとし] 必殺技『{m_specialName}』発動: 移動速度 ×{m_speedMultiplier:0.0} {m_duration:F1}秒", this);
            return true;
        }

        void Play(float duration)
        {
            m_activeUntil = Time.time + duration;
            int blocks = m_character.Stack != null ? m_character.Stack.Count : 0;
            SpecialCutIn.Show(m_specialName, m_cutInColor, null, m_character, null, blocks);
            EnsureTrail();
            if (m_trail != null)
            {
                m_trail.Clear();
                m_trail.emitting = true;
            }
        }

        public void NetReceive(int ev, float[] v, TumikiBlock[] blocks)
        {
            if (ev == kNetActivate && v.Length >= 1 && !IsActive) Play(v[0]);
        }

        void EnsureTrail()
        {
            if (m_trail != null) return;
            if (s_trailMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                s_trailMaterial = new Material(shader);
            }
            var go = new GameObject("DarumaotoshiTrail");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = Vector3.up * 0.3f;
            m_trail = go.AddComponent<TrailRenderer>();
            m_trail.sharedMaterial = s_trailMaterial;
            m_trail.time = 0.35f;
            m_trail.minVertexDistance = 0.1f;
            m_trail.widthCurve = new AnimationCurve(new Keyframe(0.0f, 0.7f), new Keyframe(1.0f, 0.0f));
            var c = m_cutInColor;
            m_trail.startColor = new Color(c.r, c.g, c.b, 0.7f);
            m_trail.endColor = new Color(c.r, c.g, c.b, 0.0f);
            m_trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_trail.receiveShadows = false;
            m_trail.emitting = false;
        }

        // 試合中だけ、画面左下にゲージを出す(ラボはラボUI側で表示する)
        void OnGUI()
        {
            SpecialGaugeHUD.Draw(m_gauge, m_character, IsActive ? $"SPEED UP {RemainingSeconds:F1}s" : null);
        }
    }
}
