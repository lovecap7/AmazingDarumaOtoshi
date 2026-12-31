using UnityEngine;

namespace Nakagawa
{
    // 背景の物をゆらゆら動かす(見た目だけ。観客が跳ねる・船が波に揺れる など)
    public class BackdropBob : MonoBehaviour
    {
        [Tooltip("上下に動く幅(m)")]
        [SerializeField] float m_height = 0.3f;
        [Tooltip("傾く角度(度)")]
        [SerializeField] float m_tilt = 0.0f;
        [Tooltip("1秒あたりの往復の回数")]
        [SerializeField] float m_frequency = 0.5f;
        [Tooltip("動きのずれ(0〜1)")]
        [SerializeField] float m_phase = 0.0f;
        [Tooltip("跳ねる動き(下で止まり、上へだけ動く)")]
        [SerializeField] bool m_jump = false;

        Vector3 m_basePosition;
        Quaternion m_baseRotation;

        public void Set(float height, float tilt, float frequency, float phase, bool jump)
        {
            m_height = height;
            m_tilt = tilt;
            m_frequency = frequency;
            m_phase = phase;
            m_jump = jump;
        }

        private void Awake()
        {
            m_basePosition = transform.localPosition;
            m_baseRotation = transform.localRotation;
        }

        private void Update()
        {
            float a = (Time.time * m_frequency + m_phase) * Mathf.PI * 2;
            float y = m_jump ? Mathf.Abs(Mathf.Sin(a * 0.5f)) : Mathf.Sin(a);
            transform.localPosition = m_basePosition + Vector3.up * (y * m_height);
            if (m_tilt > 0.0f)
                transform.localRotation = m_baseRotation * Quaternion.Euler(Mathf.Sin(a * 0.7f + 1.0f) * m_tilt, 0, Mathf.Sin(a) * m_tilt);
        }
    }
}
