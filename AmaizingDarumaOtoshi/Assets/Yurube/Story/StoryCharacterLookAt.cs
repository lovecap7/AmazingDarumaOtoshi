using UnityEngine;

namespace Yurube.Story
{
    // 会話シーンでキャラクターの視線（頭部／全体向き）と会話中の小さな動きを制御する共通部品。
    //  ・目が別オブジェクトでない本編モデルに対応し、瞳は正面固定のまま頭部の向きで視線を表現する
    //  ・発話時の小さな弾み／傾き、聞き手の区切りでのうなずき、待機時の呼吸揺れを合成する
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1100)]
    public class StoryCharacterLookAt : MonoBehaviour
    {
        [Header("回転対象")]
        [SerializeField] Transform m_head;
        [SerializeField] Transform m_bodyRoot;

        [Header("LookAt パラメータ")]
        [Tooltip("ターゲット切り替え時のなめらかな追従時間（秒）")]
        [SerializeField, Range(0.15f, 1.0f)] float m_smoothSeconds = 0.38f;
        [Tooltip("最大回転角速度（度/秒）")]
        [SerializeField, Range(30f, 720f)] float m_rotateSpeed = 260f;
        [Tooltip("左右の最大首振り角度（度）")]
        [SerializeField, Range(5f, 120f)] float m_maxYawAngle = 72f;
        [Tooltip("上下の最大首振り角度（度）")]
        [SerializeField, Range(0f, 45f)] float m_maxPitchAngle = 20f;
        [Tooltip("LookAt の反映ウェイト（0=基準向き固定、1=ターゲットへ完全追従）")]
        [SerializeField, Range(0f, 1f)] float m_weight = 1f;
        [Tooltip("頭を回した際に胴体もわずかに追従させる割合（0で頭のみ）")]
        [SerializeField, Range(0f, 0.6f)] float m_bodyFollowWeight = 0.14f;

        [Header("会話モーション")]
        [SerializeField, Min(0f)] float m_idleBounceAmp = 0.012f;
        [SerializeField, Min(0f)] float m_idleTiltAngle = 1.2f;
        [SerializeField, Min(0f)] float m_speakBounceAmp = 0.042f;
        [SerializeField, Min(0f)] float m_speakTiltAngle = 4.2f;
        [SerializeField, Min(0.1f)] float m_speakMotionDuration = 0.42f;
        [SerializeField, Min(0f)] float m_nodAngle = 7.5f;
        [SerializeField, Min(0.1f)] float m_nodDuration = 0.32f;

        Transform m_target;
        Vector3 m_targetLocalOffset;
        bool m_hasTarget;
        bool m_drivenExternally;

        Vector3 m_baseLocalPos;
        Quaternion m_baseBodyLocalRot = Quaternion.identity;
        float m_phase;

        float m_currentYaw;
        float m_currentPitch;
        float m_yawVelocity;
        float m_pitchVelocity;

        float m_speakElapsed = -1f;
        float m_speakTiltSign = 1f;
        float m_nodElapsed = -1f;
        float m_internalTime;

        // 他キャラがこのキャラを見るときの顔基準座標
        public Vector3 AimWorldPosition
        {
            get
            {
                if (m_head != null) return m_head.position;
                Transform root = m_bodyRoot != null ? m_bodyRoot : transform;
                return root.position + Vector3.up * 1.65f;
            }
        }

        public float Weight
        {
            get => m_weight;
            set => m_weight = Mathf.Clamp01(value);
        }

        public void Initialize(Transform bodyRoot, Transform head, Vector3 baseLocalPos, Quaternion baseBodyLocalRot, float phase, bool drivenExternally)
        {
            m_bodyRoot = bodyRoot != null ? bodyRoot : transform;
            m_head = head;
            m_baseLocalPos = baseLocalPos;
            m_baseBodyLocalRot = baseBodyLocalRot;
            m_phase = phase;
            m_drivenExternally = drivenExternally;
            m_currentYaw = 0f;
            m_currentPitch = 0f;
            m_yawVelocity = 0f;
            m_pitchVelocity = 0f;
            m_speakElapsed = -1f;
            m_nodElapsed = -1f;
        }

        public void SetBasePose(Vector3 baseLocalPos, Quaternion baseBodyLocalRot)
        {
            m_baseLocalPos = baseLocalPos;
            m_baseBodyLocalRot = baseBodyLocalRot;
            if (m_bodyRoot != null)
            {
                m_bodyRoot.localPosition = baseLocalPos;
                m_bodyRoot.localRotation = baseBodyLocalRot;
            }
        }

        public void SetTarget(Transform target, Vector3 localOffset = default)
        {
            m_target = target;
            m_targetLocalOffset = localOffset;
            m_hasTarget = target != null;
        }

        public void ClearTarget(bool immediate = false)
        {
            m_target = null;
            m_targetLocalOffset = Vector3.zero;
            m_hasTarget = false;
            if (immediate)
            {
                m_currentYaw = 0f;
                m_currentPitch = 0f;
                m_yawVelocity = 0f;
                m_pitchVelocity = 0f;
                ApplyPose(0f);
            }
        }

        // フェード明け直前に即座に指定ターゲットへ向ける
        public void SnapToTarget()
        {
            ComputeDesiredAngles(out float desiredYaw, out float desiredPitch);
            m_currentYaw = desiredYaw;
            m_currentPitch = desiredPitch;
            m_yawVelocity = 0f;
            m_pitchVelocity = 0f;
            ApplyPose(0f);
        }

        // 発話開始時の小さな弾み＋軽い首傾げ
        public void TriggerSpeakMotion(float tiltSign = 1f)
        {
            m_speakElapsed = 0f;
            m_speakTiltSign = tiltSign >= 0f ? 1f : -1f;
        }

        // 聞き手が台詞の区切りで行う小さな頷き
        public void TriggerNod()
        {
            m_nodElapsed = 0f;
        }

        void LateUpdate()
        {
            if (m_drivenExternally) return;
            float dt = Time.unscaledDeltaTime;
            m_internalTime += dt;
            Evaluate(dt, m_internalTime);
        }

        public void Evaluate(float unscaledDt, float timelineTime)
        {
            float dt = Mathf.Clamp(unscaledDt, 0f, 0.1f);
            ComputeDesiredAngles(out float desiredYaw, out float desiredPitch);

            float smooth = Mathf.Max(0.05f, m_smoothSeconds);
            if (dt > 0f)
            {
                m_currentYaw = Mathf.SmoothDampAngle(m_currentYaw, desiredYaw, ref m_yawVelocity, smooth, m_rotateSpeed, dt);
                m_currentPitch = Mathf.SmoothDampAngle(m_currentPitch, desiredPitch, ref m_pitchVelocity, smooth, m_rotateSpeed, dt);
            }

            if (m_speakElapsed >= 0f)
            {
                m_speakElapsed += dt;
                if (m_speakElapsed >= m_speakMotionDuration) m_speakElapsed = -1f;
            }
            if (m_nodElapsed >= 0f)
            {
                m_nodElapsed += dt;
                if (m_nodElapsed >= m_nodDuration) m_nodElapsed = -1f;
            }

            ApplyPose(timelineTime);
        }

        void ComputeDesiredAngles(out float desiredYaw, out float desiredPitch)
        {
            desiredYaw = 0f;
            desiredPitch = 0f;
            if (!m_hasTarget || m_target == null || m_weight <= 0.001f) return;

            Transform pivot = m_head != null ? m_head : (m_bodyRoot != null ? m_bodyRoot : transform);
            if (pivot == null) return;

            Vector3 worldTarget = m_target.TransformPoint(m_targetLocalOffset);
            Vector3 worldDir = worldTarget - pivot.position;
            if (worldDir.sqrMagnitude < 0.0001f) return;

            // 基準向き（胴体のベース回転）を軸に首のヨー・ピッチを算出する
            Transform bodyParent = m_bodyRoot != null ? m_bodyRoot.parent : null;
            Quaternion refWorldRot = bodyParent != null
                ? bodyParent.rotation * m_baseBodyLocalRot
                : m_baseBodyLocalRot;

            Vector3 localDir = Quaternion.Inverse(refWorldRot) * worldDir.normalized;
            float horiz = Mathf.Sqrt(localDir.x * localDir.x + localDir.z * localDir.z);
            float yaw = Mathf.Atan2(localDir.x, localDir.z) * Mathf.Rad2Deg;
            float pitch = -Mathf.Atan2(localDir.y, Mathf.Max(0.0001f, horiz)) * Mathf.Rad2Deg;

            desiredYaw = Mathf.Clamp(yaw, -m_maxYawAngle, m_maxYawAngle) * m_weight;
            desiredPitch = Mathf.Clamp(pitch, -m_maxPitchAngle, m_maxPitchAngle) * m_weight;
        }

        void ApplyPose(float timelineTime)
        {
            float speakBounce = 0f;
            float speakTilt = 0f;
            if (m_speakElapsed >= 0f && m_speakMotionDuration > 0.01f)
            {
                float u = Mathf.Clamp01(m_speakElapsed / m_speakMotionDuration);
                float wave = Mathf.Sin(u * Mathf.PI);
                speakBounce = m_speakBounceAmp * wave;
                speakTilt = m_speakTiltAngle * m_speakTiltSign * Mathf.Sin(u * Mathf.PI);
            }

            float nodPitch = 0f;
            if (m_nodElapsed >= 0f && m_nodDuration > 0.01f)
            {
                float u = Mathf.Clamp01(m_nodElapsed / m_nodDuration);
                nodPitch = m_nodAngle * Mathf.Sin(u * Mathf.PI);
            }

            float idleBounce = m_idleBounceAmp * Mathf.Sin(timelineTime * 1.7f + m_phase);
            float idleTilt = m_idleTiltAngle * Mathf.Sin(timelineTime * 0.8f + m_phase);

            Transform root = m_bodyRoot != null ? m_bodyRoot : transform;
            if (root != null)
            {
                root.localPosition = m_baseLocalPos + Vector3.up * (idleBounce + speakBounce);

                if (m_head != null)
                {
                    float bodyYaw = m_currentYaw * m_bodyFollowWeight;
                    root.localRotation = m_baseBodyLocalRot * Quaternion.Euler(0f, bodyYaw, 0f);
                    float headYaw = m_currentYaw - bodyYaw;
                    m_head.localRotation = Quaternion.Euler(m_currentPitch + nodPitch, headYaw, idleTilt + speakTilt);
                }
                else
                {
                    root.localRotation = m_baseBodyLocalRot * Quaternion.Euler(m_currentPitch + nodPitch, m_currentYaw, idleTilt + speakTilt);
                }
            }
        }
    }
}
