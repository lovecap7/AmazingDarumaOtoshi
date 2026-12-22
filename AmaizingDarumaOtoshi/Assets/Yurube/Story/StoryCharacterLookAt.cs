using UnityEngine;

namespace Yurube.Story
{
    // 会話シーンでキャラクターの視線（頭部／全体向き）とワンショット会話モーションを制御する共通部品。
    //  ・目が別オブジェクトでない本編モデルに対応し、瞳は正面固定のまま頭部の向きで視線を表現する
    //  ・セリフ切替冒頭でのワンショットモーション（nod / react / appeal）完了後は微細な呼吸揺れ（idle）へ自動復帰する
    //  ・シリアス場面向けの完全静止（none）モードを備える
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(1100)]
    public class StoryCharacterLookAt : MonoBehaviour
    {
        public enum MotionMode { Idle, None }
        public enum OneShotMotion { None, Nod, React, Appeal }

        [Header("回転対象")]
        [SerializeField] Transform m_head;
        [SerializeField] Transform m_bodyRoot;
        [SerializeField] Transform m_hammerPivot;

        [Header("LookAt パラメータ")]
        [Tooltip("ターゲット切り替え時のなめらかな追従時間（秒）")]
        [SerializeField, Range(0.10f, 1.0f)] float m_smoothSeconds = 0.25f;
        [Tooltip("最大回転角速度（度/秒）")]
        [SerializeField, Range(30f, 720f)] float m_rotateSpeed = 300f;
        [Tooltip("左右の最大首振り角度（度）")]
        [SerializeField, Range(5f, 140f)] float m_maxYawAngle = 72f;
        [Tooltip("上下の最大首振り角度（度）")]
        [SerializeField, Range(0f, 45f)] float m_maxPitchAngle = 20f;
        [Tooltip("LookAt の反映ウェイト（0=基準向き固定、1=ターゲットへ完全追従）")]
        [SerializeField, Range(0f, 1f)] float m_weight = 1f;
        [Tooltip("頭を回した際に胴体もわずかに追従させる割合（0で頭のみ）")]
        [SerializeField, Range(0f, 0.85f)] float m_bodyFollowWeight = 0.18f;

        [Header("会話モーション（ワンショット＋微細待機）")]
        [SerializeField, Min(0f)] float m_idleBounceAmp = 0.005f;
        [SerializeField, Min(0f)] float m_idleTiltAngle = 0.45f;
        [SerializeField, Min(0f)] float m_speakBounceAmp = 0.020f;
        [SerializeField, Min(0f)] float m_speakTiltAngle = 2.4f;
        [SerializeField, Min(0.1f)] float m_speakMotionDuration = 0.36f;
        [SerializeField, Min(0f)] float m_nodAngle = 6.5f;
        [SerializeField, Min(0.1f)] float m_nodDuration = 0.40f;

        Transform m_target;
        Vector3 m_targetLocalOffset;
        bool m_hasTarget;
        bool m_drivenExternally;

        Vector3 m_baseLocalPos;
        Quaternion m_baseBodyLocalRot = Quaternion.identity;
        Quaternion m_hammerBaseRot = Quaternion.identity;
        float m_phase;

        float m_currentYaw;
        float m_currentPitch;
        float m_yawVelocity;
        float m_pitchVelocity;

        MotionMode m_motionMode = MotionMode.Idle;
        OneShotMotion m_activeOneShot = OneShotMotion.None;
        float m_oneShotElapsed = -1f;
        float m_oneShotDuration = 0.4f;
        float m_oneShotTiltSign = 1f;

        float m_speakElapsed = -1f;
        float m_speakTiltSign = 1f;
        float m_nodElapsed = -1f;
        float m_internalTime;
        bool m_exhausted;
        float m_exhaustedBlend;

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
            m_motionMode = MotionMode.Idle;
            m_activeOneShot = OneShotMotion.None;
            m_oneShotElapsed = -1f;
            m_exhausted = false;
            m_exhaustedBlend = 0f;
        }

        // 試合直後の疲労演出（わずかに前傾＋荒い呼吸モーション。他章では既定 false）
        public void SetExhausted(bool exhausted, bool immediate = false)
        {
            m_exhausted = exhausted;
            if (immediate) m_exhaustedBlend = exhausted ? 1f : 0f;
        }

        public void SetHammerPivot(Transform hammerPivot)
        {
            m_hammerPivot = hammerPivot;
            if (m_hammerPivot != null) m_hammerBaseRot = m_hammerPivot.localRotation;
        }

        public void ConfigureGaze(float smoothSeconds, float maxYawAngle, float bodyFollowWeight)
        {
            m_smoothSeconds = Mathf.Clamp(smoothSeconds, 0.10f, 1.0f);
            m_maxYawAngle = Mathf.Clamp(maxYawAngle, 5f, 140f);
            m_bodyFollowWeight = Mathf.Clamp(bodyFollowWeight, 0f, 0.85f);
        }

        public void SetMotionMode(MotionMode mode)
        {
            m_motionMode = mode;
            if (mode == MotionMode.None)
            {
                m_activeOneShot = OneShotMotion.None;
                m_oneShotElapsed = -1f;
                m_speakElapsed = -1f;
                m_nodElapsed = -1f;
            }
        }

        // セリフ冒頭で1回だけ再生するワンショットモーション（完了後は自動で Idle 復帰）
        public void PlayOneShot(OneShotMotion motion, float tiltSign = 1f)
        {
            m_speakElapsed = -1f;
            m_nodElapsed = -1f;
            if (motion == OneShotMotion.None)
            {
                m_activeOneShot = OneShotMotion.None;
                m_oneShotElapsed = -1f;
                return;
            }
            m_motionMode = MotionMode.Idle;
            m_activeOneShot = motion;
            m_oneShotElapsed = 0f;
            m_oneShotTiltSign = tiltSign >= 0f ? 1f : -1f;
            switch (motion)
            {
                case OneShotMotion.Nod:    m_oneShotDuration = 0.40f; break;
                case OneShotMotion.React:  m_oneShotDuration = 0.50f; break;
                case OneShotMotion.Appeal: m_oneShotDuration = 0.60f; break;
                default:                   m_oneShotDuration = 0.40f; break;
            }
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

            if (m_oneShotElapsed >= 0f && m_activeOneShot != OneShotMotion.None)
            {
                m_oneShotElapsed += dt;
                if (m_oneShotElapsed >= m_oneShotDuration)
                {
                    m_oneShotElapsed = -1f;
                    m_activeOneShot = OneShotMotion.None;
                }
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
            m_exhaustedBlend = Mathf.MoveTowards(m_exhaustedBlend, m_exhausted ? 1f : 0f, dt * 2.5f);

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
            float nodPitch = 0f;
            float backStep = 0f;
            float hammerPitch = 0f;

            if (m_activeOneShot != OneShotMotion.None && m_oneShotElapsed >= 0f && m_oneShotDuration > 0.01f)
            {
                float u = Mathf.Clamp01(m_oneShotElapsed / m_oneShotDuration);
                float bell = Mathf.Sin(u * Mathf.PI);
                switch (m_activeOneShot)
                {
                    case OneShotMotion.Nod:
                        nodPitch = m_nodAngle * bell;
                        speakTilt = 2.6f * m_oneShotTiltSign * bell;
                        speakBounce = 0.016f * bell;
                        break;
                    case OneShotMotion.React:
                        // 驚きでわずかに一歩引き、ハンマーを構え直す
                        float sharp = Mathf.Sin(Mathf.Pow(u, 0.72f) * Mathf.PI);
                        backStep = 0.14f * sharp;
                        speakBounce = 0.032f * sharp;
                        nodPitch = -5.5f * sharp;
                        hammerPitch = -22f * sharp;
                        break;
                    case OneShotMotion.Appeal:
                        // 元気に1回跳ねてハンマーを掲げる
                        speakBounce = 0.11f * bell;
                        speakTilt = 3.2f * m_oneShotTiltSign * bell;
                        nodPitch = -4.0f * bell;
                        hammerPitch = -44f * bell;
                        break;
                }
            }
            else
            {
                if (m_speakElapsed >= 0f && m_speakMotionDuration > 0.01f)
                {
                    float u = Mathf.Clamp01(m_speakElapsed / m_speakMotionDuration);
                    float wave = Mathf.Sin(u * Mathf.PI);
                    speakBounce = m_speakBounceAmp * wave;
                    speakTilt = m_speakTiltAngle * m_speakTiltSign * wave;
                }
                if (m_nodElapsed >= 0f && m_nodDuration > 0.01f)
                {
                    float u = Mathf.Clamp01(m_nodElapsed / m_nodDuration);
                    nodPitch = m_nodAngle * Mathf.Sin(u * Mathf.PI);
                }
            }

            float idleBounce = m_motionMode == MotionMode.Idle
                ? m_idleBounceAmp * Mathf.Sin(timelineTime * 1.15f + m_phase)
                : 0f;
            float idleTilt = m_motionMode == MotionMode.Idle
                ? m_idleTiltAngle * Mathf.Sin(timelineTime * 0.55f + m_phase)
                : 0f;

            // 疲労時（試合直後）：体をわずかに前傾させ、速く深い荒い呼吸モーションとハンマーの脱力を重ねる
            float breathWave = m_exhaustedBlend > 0.001f ? Mathf.Sin(timelineTime * 4.8f + m_phase) : 0f;
            float exhaustedLeanPitch = (14.5f + 3.2f * breathWave) * m_exhaustedBlend;
            float exhaustedBounce = (-0.040f + 0.030f * breathWave) * m_exhaustedBlend;
            float exhaustedHammerPitch = 28f * m_exhaustedBlend;

            Transform root = m_bodyRoot != null ? m_bodyRoot : transform;
            if (root != null)
            {
                float bodyYaw = m_currentYaw * m_bodyFollowWeight;
                Quaternion bodyRot = m_baseBodyLocalRot * Quaternion.Euler(exhaustedLeanPitch, bodyYaw, 0f);
                Vector3 localBack = bodyRot * Vector3.back * backStep;
                root.localPosition = m_baseLocalPos + localBack + Vector3.up * (idleBounce + speakBounce + exhaustedBounce);

                if (m_head != null)
                {
                    root.localRotation = bodyRot;
                    float headYaw = m_currentYaw - bodyYaw;
                    m_head.localRotation = Quaternion.Euler(m_currentPitch + nodPitch + exhaustedLeanPitch * 0.25f, headYaw, idleTilt + speakTilt);
                }
                else
                {
                    root.localRotation = m_baseBodyLocalRot * Quaternion.Euler(m_currentPitch + nodPitch + exhaustedLeanPitch, m_currentYaw, idleTilt + speakTilt);
                }
            }

            if (m_hammerPivot != null)
            {
                m_hammerPivot.localRotation = m_hammerBaseRot * Quaternion.Euler(hammerPitch + exhaustedHammerPitch, 0f, 0f);
            }
        }
    }
}
