using UnityEngine;

namespace Nakagawa
{
    // 部室の背景(ClubroomReal)の窓の外で、素振り・走り込みをする部員を動かす(見た目だけ)
    // 動きは、タイトルの部室(TitleClubRoomDressing の UpdateMembers)と同じ
    public class ClubroomMembers : MonoBehaviour
    {
        [SerializeField] Transform m_swinger;
        [SerializeField] Transform m_swingerHead;
        [SerializeField] Transform m_hammerPivot;
        [SerializeField] Transform m_runner;
        [Tooltip("走り込みの往復の幅(m)")]
        [SerializeField] float m_runSpan = 26.0f;
        [Tooltip("走り込みの速さ(m/秒)")]
        [SerializeField] float m_runSpeed = 7.0f;

        Vector3 m_swingerBase, m_runnerBase;

        public void Set(Transform swinger, Transform swingerHead, Transform hammerPivot, Transform runner)
        {
            m_swinger = swinger;
            m_swingerHead = swingerHead;
            m_hammerPivot = hammerPivot;
            m_runner = runner;
        }

        private void Awake()
        {
            if (m_swinger != null) m_swingerBase = m_swinger.localPosition;
            if (m_runner != null) m_runnerBase = m_runner.localPosition;
        }

        private void Update()
        {
            float t = Time.time;
            if (m_swinger != null && m_hammerPivot != null)
            {
                float c = Mathf.Repeat(t, 1.3f);
                float yaw = c < 0.18f
                    ? Mathf.Lerp(110.0f, -80.0f, Mathf.SmoothStep(0, 1, c / 0.18f))
                    : Mathf.Lerp(-80.0f, 110.0f, Mathf.SmoothStep(0, 1, (c - 0.18f) / 1.12f));
                m_hammerPivot.localRotation = Quaternion.Euler(0, yaw, 0);
                m_swinger.localPosition = m_swingerBase + Vector3.up * (c < 0.25f ? Mathf.Sin(c / 0.25f * Mathf.PI) * 0.4f : 0.0f);
                if (m_swingerHead != null) m_swingerHead.localRotation = Quaternion.Euler(0, 180.0f + yaw * 0.15f, 0);
            }
            if (m_runner != null)
            {
                float p = Mathf.PingPong(t * m_runSpeed, m_runSpan);
                bool right = Mathf.Repeat(t * m_runSpeed, m_runSpan * 2) < m_runSpan;
                m_runner.localPosition = m_runnerBase + new Vector3(p - m_runSpan * 0.5f, Mathf.Abs(Mathf.Sin(t * 9.0f)) * 0.8f, 0);
                m_runner.localRotation = Quaternion.Euler(0, right ? 90 : -90, Mathf.Sin(t * 9.0f) * 4.0f);
            }
        }
    }
}
