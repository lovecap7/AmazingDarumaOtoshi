using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Nakagawa
{
    // 回転台。地面に埋め込んだ円形のターンテーブルが、時計回り/反時計回りに一定速度で回り続ける
    // 動かないRigidbody(キネマティック)で回すので、プレイヤーや積み木が乗っても速度は変わらない
    // 上に乗っているもの(円の中で、表面から一定の高さまで)には、台の回転分の動きと向きの回転を加える
    // (積み木は向きと一緒に進む方向も回る。プレイヤーは向き・移動方向とも入力のまま)
    // 台には当たり判定を付けない(床の上に置く前提。縁に引っかかって積み木が縁に沿って滑るのを防ぐ)
    // このTransformの位置が台の表面の中心
    [DefaultExecutionOrder(-10)]
    [RequireComponent(typeof(Rigidbody))]
    public class TurntableGimmick : MonoBehaviour
    {
        public enum Direction { Clockwise, CounterClockwise }

        [SerializeField] Direction m_direction = Direction.Clockwise;
        // 回転の速さ(度/秒)
        [SerializeField] float m_speed = 45.0f;
        [SerializeField] float m_radius = 3.0f;
        // 表面からこの高さまでにいるものを乗っているとみなす
        [SerializeField] float m_rideHeight = 0.6f;

        [Header("見た目")]
        // 台の本体(半径に合わせて大きさを変える。中心から下に伸びる)
        [SerializeField] Transform m_disc;
        [SerializeField] float m_thickness = 0.5f;
        // 表面からの出っ張り(床との重なりのちらつき防止)
        [SerializeField] float m_surfaceOffset = 0.02f;
        // 表面の線(回っているのが分かるように。長さを直径に合わせる)
        [SerializeField] Transform[] m_lines;
        // 線ごとにずらす高さ(m)
        const float kLineStep = 0.004f;
        // 乗った瞬間に足元から出る小さな粉
        [SerializeField] GimmickBurstSettings m_rideEffect = new GimmickBurstSettings
        {
            Additive = false, ColorA = new Color(0.86f, 0.82f, 0.74f, 0.6f), ColorB = new Color(0.72f, 0.68f, 0.6f, 0.5f),
            Count = 6, Speed = new Vector2(0.6f, 1.5f), Size = new Vector2(0.06f, 0.12f), Lifetime = new Vector2(0.25f, 0.45f),
            Shape = GimmickBurstShape.Ring, ShapeSize = new Vector3(0.35f, 0, 0),
        };
        // この時間(秒)より長く台から離れていたら、次に乗ったときにまた粉を出す
        const float kRideForget = 0.5f;
        readonly Dictionary<IGimmickAffectable, float> m_lastRide = new Dictionary<IGimmickAffectable, float>();
        readonly List<IGimmickAffectable> m_forget = new List<IGimmickAffectable>();

        Rigidbody m_rb;
        Quaternion m_baseRotation;
        float m_angle;
        // 回り始めてからの時間(ネット対戦ではホストとそろえる。GimmickClock)
        float m_time;
        readonly List<IGimmickAffectable> m_targets = new List<IGimmickAffectable>();

        public float Radius => m_radius;
        // 上から見て時計回りが正(UnityのY軸回転と同じ)
        float SignedSpeed => m_direction == Direction.Clockwise ? m_speed : -m_speed;
        // 1回転の時間(止まっていれば 0)
        float Period => m_speed > 0.0f ? 360.0f / m_speed : 0.0f;

        private void Awake()
        {
            m_rb = GetComponent<Rigidbody>();
            m_rb.isKinematic = true;
            m_rb.interpolation = RigidbodyInterpolation.Interpolate;
            m_baseRotation = transform.rotation;
            ApplyShape();
        }

        // ネット対戦用(suehara): 有効になったとき、ホストと共有する時刻の向きにすぐ合わせる(試合が始まるときの出し直し・ステージの切り替え・途中参加)。
        // 合わせないと、カウントダウンが終わった瞬間に一度に回って見える。ローカルでは何もしない
        private void OnEnable()
        {
            if (!GimmickClock.TryGetSharedTime(out _)) return;
            m_time = GimmickClock.StartTime(0.0f, Period);
            m_angle = Mathf.Repeat(SignedSpeed * m_time, 360.0f);
            Quaternion rotation = m_baseRotation * Quaternion.Euler(0.0f, m_angle, 0.0f);
            m_rb.rotation = rotation;
            transform.rotation = rotation;
        }

        private void OnValidate()
        {
            m_radius = Mathf.Max(0.1f, m_radius);
            m_speed = Mathf.Max(0.0f, m_speed);
            ApplyShape();
        }

        private void FixedUpdate()
        {
            if (GimmickClock.IsHeld) return;
            float dt = Time.fixedDeltaTime;
            float delta = SignedSpeed * dt;
            // 角度は時間から決める(ネット対戦でホストとずれていたら、時計を合わせたときに一度に回る)
            m_time = GimmickClock.Step(m_time, dt, 0.0f, Period);
            if (Period > 0.0f) m_time = Mathf.Repeat(m_time, Period);
            m_angle = Mathf.Repeat(SignedSpeed * m_time, 360.0f);
            m_rb.MoveRotation(m_baseRotation * Quaternion.Euler(0.0f, m_angle, 0.0f));
            // 乗っているものは、時計を合わせて一度に回った分ではなく、ふだんの1ステップ分だけ運ぶ
            Carry(delta, dt);
        }

        // 乗っているものを、このステップで台が回る分だけ動かす(中心からの距離は変わらない)
        private void Carry(float deltaAngle, float dt)
        {
            Vector3 center = m_rb.position;
            Vector3 half = new Vector3(m_radius, m_rideHeight * 0.5f, m_radius);
            GimmickUtil.OverlapBox(center + Vector3.up * (m_rideHeight * 0.5f), half, Quaternion.identity, m_targets);

            Quaternion step = Quaternion.Euler(0.0f, deltaAngle, 0.0f);
            foreach (var target in m_targets)
            {
                Vector3 offset = target.Rigidbody.position - center;
                offset.y = 0.0f;
                if (offset.sqrMagnitude > m_radius * m_radius) continue;
                target.AddCarryVelocity((step * offset - offset) / dt);
                target.AddCarryRotation(deltaAngle);

                if (!m_lastRide.ContainsKey(target))
                {
                    using var relay = GimmickNet.Relay();
                    Vector3 p = target.Rigidbody.position;
                    GimmickBurst.Play(m_rideEffect, new Vector3(p.x, center.y + 0.06f, p.z));
                }
                m_lastRide[target] = Time.time;
            }

            // しばらく乗っていない相手を忘れる
            m_forget.Clear();
            foreach (var kv in m_lastRide) if (Time.time - kv.Value > kRideForget) m_forget.Add(kv.Key);
            foreach (var key in m_forget) m_lastRide.Remove(key);
        }

        // 半径・厚さに合わせて見た目と当たり判定の大きさを変える(エディタから設定を変えたときにも呼ぶ)
        public void ApplyShape()
        {
            float diameter = m_radius * 2.0f;
            if (m_disc != null)
            {
                // Unityの円柱は高さ2なので、Yは厚さの半分
                m_disc.localScale = new Vector3(diameter, m_thickness * 0.5f, diameter);
                m_disc.localPosition = new Vector3(0.0f, m_surfaceOffset - m_thickness * 0.5f, 0.0f);
            }
            if (m_lines == null) return;
            for (int i = 0; i < m_lines.Length; i++)
            {
                var line = m_lines[i];
                if (line == null) continue;
                Vector3 s = line.localScale;
                line.localScale = new Vector3(diameter * 0.92f, s.y, s.z);
                Vector3 p = line.localPosition;
                // 交差する線どうしの面が同じ高さだとちらつくので、線ごとに少しずつ高さをずらす
                line.localPosition = new Vector3(p.x, m_surfaceOffset + s.y * 0.5f + i * kLineStep, p.z);
            }
        }

        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1.0f, 0.6f, 0.2f, 0.8f);
            Gizmos.DrawWireCube(transform.position + Vector3.up * (m_rideHeight * 0.5f),
                new Vector3(m_radius * 2.0f, m_rideHeight, m_radius * 2.0f));
        }
    }
}
