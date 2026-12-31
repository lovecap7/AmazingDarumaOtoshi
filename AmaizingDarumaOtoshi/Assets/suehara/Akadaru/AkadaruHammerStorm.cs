using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Yurube
{
    // あかだるの必殺技(ハンマーの嵐。suehara)。あおだるの「六腕」をもとにしたもの
    // ・あかだるのハンマーのモデルを大きくした浮遊ハンマーを、体の周りで回す
    // ・ハンマー1本ずつにカプセルの当たり判定があり、触れた敵は通常の薙ぎ払いと同じく最下段を崩される(首だけなら脱落)
    // ・当たった積み木(落ちている・飛んでいる。自分の弾も)はすべて外へ弾き飛ばす。ハンマーとハンマーの間はすり抜ける
    // ・同じ敵は HitInterval 秒に1回だけ殴る
    // 強化版(積み木10段・レベル最大で発動。2026-12-23):
    // ・外側の輪を体から離して本数を増やす。空いた内側に、外側と同じ大きさのハンマーの輪を作り、逆向きに回す
    //   (外側の輪は、内側のハンマーが届く所より外に置いて、内側と重ならないようにする)
    // ・同じ敵を殴る間隔(HitInterval)はなし。ハンマー1本ずつが、敵を通り過ぎるたびに1回殴る
    // 当たり判定はホストだけ(ネット対戦のクライアントは見た目だけ)
    public class AkadaruHammerStorm : MonoBehaviour
    {
        const float kIntroTime = 0.25f;
        const float kOutroTime = 0.35f;
        // 同じ積み木を続けて弾かない間隔(秒。同じ一瞬に何本ものハンマーが当たって何度も弾かないように)
        const float kBlockRepeatGuard = 0.15f;
        // 頭(先端)を狙う高さ(m)。落ちている積み木の中心くらい
        const float kTipHeight = 0.35f;
        // 当たり判定を柄のどこから始めるか(ハンマーの長さに対する割合。体のすぐそばは判定なし)
        const float kHitStartRatio = 0.15f;
        // 柄を軸に頭をひねる角度(度)
        const float kHeadRoll = 90.0f;
        // 当たり判定の大きさ(大きくする前の、手持ちのハンマーでの値。m)
        //  柄の太さ(半径) / 頭(柄に直角な樽)の長さの半分と太さ(半径)
        const float kHandleRadius = 0.1f;
        const float kHeadHalfLength = 0.3f;
        const float kHeadRadius = 0.22f;
        // 1回の物理更新でハンマーの頭がこれ以上動くときは、途中の位置でも当たりを調べる(m。速く回してもすり抜けないように)
        const float kMaxSubstepMove = 0.2f;

        // 通常版の浮遊ハンマーの並び(衛星のように、等間隔に並んだまま全部が同じ向き・同じ速さで回る)
        const int kHammerCount = 5;
        // 支点が回る半径と高さ(m)
        const float kOrbitRadius = 1.05f;
        const float kPivotHeight = 0.68f;

        static readonly Color kTrailStart = new Color(1.0f, 0.55f, 0.25f, 0.9f);
        static readonly Color kTrailEnd = new Color(0.9f, 0.1f, 0.05f, 0.0f);

        // ハンマーの輪(層)ひとつ分の設定
        public struct Ring
        {
            public int count;           // 本数
            public float orbitRadius;   // 支点が回る半径(m)
            public float scale;         // 手持ちのハンマーに対する大きさ
            public float orbitSpeed;    // 回る速さ(度/秒。上から見て時計回りが正)
            public float phase;         // 最初の角度のずれ(度)
        }

        // ハンマー1本分(どの輪か・輪の中で何本目か)
        struct Hammer
        {
            public int ring;
            public int index;
            public float armLength;     // 支点から頭の中心までの長さ(大きくした後)
        }

        DarumaCharacter m_character;
        float m_duration;
        float m_hitInterval;    // 0 なら「1本ずつ、通り過ぎるたびに1回」
        float m_knockSpeed;
        float m_start;
        Material m_trailMaterial;
        Ring[] m_rings;
        readonly List<Hammer> m_hammers = new List<Hammer>(16);

        readonly List<Transform> m_pivots = new List<Transform>(16);
        readonly Collider[] m_overlaps = new Collider[64];
        readonly Dictionary<DarumaCharacter, float> m_lastCharacterHit = new Dictionary<DarumaCharacter, float>();
        readonly Dictionary<TumikiBlock, float> m_lastBlockHit = new Dictionary<TumikiBlock, float>();
        // 間隔なしのとき: 前の物理更新で触れていた(ハンマー, 敵)と、今の物理更新で触れている(ハンマー, 敵)
        HashSet<(int, DarumaCharacter)> m_prevTouch = new HashSet<(int, DarumaCharacter)>();
        HashSet<(int, DarumaCharacter)> m_curTouch = new HashSet<(int, DarumaCharacter)>();

        public bool IsBoosted { get; private set; }
        // ラボの当たり判定表示用: h 本目(子の StormHammer{h})のハンマーの大きさ(手持ちのハンマーに対する倍率)
        public float ScaleOf(int h) => h >= 0 && h < m_hammers.Count ? m_rings[m_hammers[h].ring].scale : 1.0f;

        // 回るハンマーが届く距離(体の中心から水平に。CPU の撃ちどころ用)
        public static float ReachFor(DarumaCharacter character, float scale) => ReachFor(character, scale, kOrbitRadius);

        public static float ReachFor(DarumaCharacter character, float scale, float orbitRadius)
        {
            float arm = character != null && character.Hammer != null ? character.Hammer.ArmLength : 1.2f;
            return orbitRadius + arm * scale + kHeadRadius * scale;
        }

        // 通常版の輪(今までと同じ: 半径 1.05m に5本)
        public static Ring[] NormalRings(float scale, float orbitSpeed) => new[]
        {
            new Ring { count = kHammerCount, orbitRadius = kOrbitRadius, scale = scale, orbitSpeed = orbitSpeed, phase = 0.0f },
        };

        public void Initialize(DarumaCharacter character, float duration, float hitInterval, float knockSpeed, float scale, float orbitSpeed)
        {
            Initialize(character, duration, hitInterval, knockSpeed, NormalRings(scale, orbitSpeed), false);
        }

        // rings: 外側・内側などの輪。hitInterval が 0 なら、ハンマー1本ずつが通り過ぎるたびに1回殴る
        public void Initialize(DarumaCharacter character, float duration, float hitInterval, float knockSpeed, Ring[] rings, bool boosted)
        {
            m_character = character;
            m_duration = Mathf.Max(0.1f, duration);
            m_hitInterval = Mathf.Max(0.0f, hitInterval);
            m_knockSpeed = Mathf.Max(1.0f, knockSpeed);
            m_rings = rings;
            IsBoosted = boosted;
            m_start = Time.time;

            float arm = character.Hammer != null ? character.Hammer.ArmLength : 1.2f;
            for (int r = 0; r < rings.Length; r++)
            {
                rings[r].scale = Mathf.Max(0.1f, rings[r].scale);
                for (int i = 0; i < rings[r].count; i++)
                    m_hammers.Add(new Hammer { ring = r, index = i, armLength = arm * rings[r].scale });
            }

            transform.position = character.transform.position;
            transform.rotation = Quaternion.identity;

            var shader = Shader.Find("Sprites/Default");
            if (shader != null) m_trailMaterial = new Material(shader);
            BuildHammers();
        }

        // 手持ちのハンマーの見た目(モデル)を複製して、大きくした浮遊ハンマーを作る
        void BuildHammers()
        {
            Transform source = m_character.Hammer != null ? m_character.Hammer.transform : null;
            if (source == null) return;

            for (int h = 0; h < m_hammers.Count; h++)
            {
                float scale = m_rings[m_hammers[h].ring].scale;
                var pivot = new GameObject($"StormHammer{h}").transform;
                pivot.SetParent(transform, false);
                pivot.localScale = Vector3.one * 0.01f;

                for (int c = 0; c < source.childCount; c++)
                {
                    Transform part = source.GetChild(c);
                    var clone = Instantiate(part.gameObject, pivot, false);
                    clone.name = part.name;
                    clone.transform.localPosition = part.localPosition * scale;
                    clone.transform.localRotation = part.localRotation;
                    clone.transform.localScale = part.localScale * scale;
                    // 見た目だけにする(物理で物を押したり、ほかの判定に拾われたりしないように)
                    foreach (var col in clone.GetComponentsInChildren<Collider>(true)) Destroy(col);
                    foreach (var rb in clone.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
                    // 無敵の点滅中に複製すると、表示が消えたまま写されるので必ず表示する
                    foreach (var r in clone.GetComponentsInChildren<Renderer>(true)) r.enabled = true;
                }

                if (m_trailMaterial != null)
                {
                    var trailObject = new GameObject("Trail");
                    trailObject.transform.SetParent(pivot, false);
                    trailObject.transform.localPosition = new Vector3(0.0f, 0.0f, m_hammers[h].armLength / scale);
                    var trail = trailObject.AddComponent<TrailRenderer>();
                    trail.sharedMaterial = m_trailMaterial;
                    trail.time = 0.25f;
                    trail.minVertexDistance = 0.05f;
                    trail.startWidth = 0.6f * Mathf.Min(1.0f, scale / 2.0f);
                    trail.endWidth = 0.0f;
                    trail.startColor = kTrailStart;
                    trail.endColor = kTrailEnd;
                    trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    trail.receiveShadows = false;
                }

                m_pivots.Add(pivot);
            }
        }

        float Elapsed => Time.time - m_start;
        float Total => kIntroTime + m_duration + kOutroTime;

        // h 本目のハンマーの、体の中心から見た支点の位置と向き(大きさは appear)
        void Pose(int h, float t, float appear, out Vector3 localPivot, out Quaternion localRotation)
        {
            Hammer hammer = m_hammers[h];
            Ring ring = m_rings[hammer.ring];
            float yaw = ring.phase + 360.0f * hammer.index / Mathf.Max(1, ring.count) + ring.orbitSpeed * t;
            float rad = yaw * Mathf.Deg2Rad;
            float radius = ring.orbitRadius * (0.35f + 0.65f * Mathf.Clamp01(appear));
            float height = kPivotHeight;
            localPivot = new Vector3(Mathf.Sin(rad) * radius, height, Mathf.Cos(rad) * radius);
            // 外向きに伸ばし、頭が積み木の高さを通るよう少し下へ傾ける
            float drop = Mathf.Clamp((height - kTipHeight) / Mathf.Max(0.01f, hammer.armLength), -1.0f, 1.0f);
            float pitch = Mathf.Asin(drop) * Mathf.Rad2Deg;
            // 柄を軸に頭をひねり、叩く面を回る向きにそろえる(通常の薙ぎ払いと同じ。逆回りの輪は反対にひねる)
            float roll = ring.orbitSpeed >= 0.0f ? kHeadRoll : -kHeadRoll;
            localRotation = Quaternion.Euler(0.0f, yaw, 0.0f) * Quaternion.Euler(pitch, 0.0f, 0.0f) * Quaternion.Euler(0.0f, 0.0f, roll);
        }

        // 0=出ていない, 1=出ている
        float Appear(float t)
        {
            if (t < kIntroTime)
            {
                float u = t / kIntroTime;
                return Mathf.Clamp(EaseOutBack(u), 0.0f, 1.15f);
            }
            if (t < kIntroTime + m_duration) return 1.0f;
            float v = Mathf.Clamp01((t - kIntroTime - m_duration) / kOutroTime);
            return 1.0f - v * v;
        }

        static float EaseOutBack(float t)
        {
            const float c1 = 1.70158f;
            const float c3 = c1 + 1.0f;
            float x = t - 1.0f;
            return 1.0f + c3 * x * x * x + c1 * x * x;
        }

        void Update()
        {
            if (m_character == null || Elapsed >= Total)
            {
                Destroy(gameObject);
                return;
            }

            transform.position = m_character.transform.position;
            float t = Elapsed;
            float appear = Appear(t);
            for (int i = 0; i < m_pivots.Count; i++)
            {
                Pose(i, t, appear, out Vector3 p, out Quaternion r);
                m_pivots[i].localPosition = p;
                m_pivots[i].localRotation = r;
                m_pivots[i].localScale = Vector3.one * Mathf.Max(0.01f, appear);
            }
        }

        void FixedUpdate()
        {
            if (m_character == null || !m_character.CanBeAffected) return;
            // ネット対戦用(suehara): 当たり判定はホストだけ
            if (SpecialNet.IsClient) return;

            float t = Elapsed;
            // 消え始めたら当たらない
            if (t > kIntroTime + m_duration) return;
            Vector3 center = m_character.Rigidbody != null ? m_character.Rigidbody.position : m_character.transform.position;

            // 前の物理更新からの間に頭が大きく動いたときは、途中の位置でも調べる(速く回っても弾や敵をすり抜けないように)
            float dt = Time.fixedDeltaTime;
            float headMove = 0.0f;
            foreach (var h in m_hammers)
            {
                Ring ring = m_rings[h.ring];
                headMove = Mathf.Max(headMove, Mathf.Abs(ring.orbitSpeed) * Mathf.Deg2Rad * (ring.orbitRadius + h.armLength) * dt);
            }
            int steps = Mathf.Clamp(Mathf.CeilToInt(headMove / kMaxSubstepMove), 1, 8);

            m_curTouch.Clear();
            for (int s = 1; s <= steps; s++)
            {
                float ts = Mathf.Max(0.0f, t - dt * (1.0f - (float)s / steps));
                float appear = Mathf.Max(0.01f, Appear(ts));
                for (int i = 0; i < m_hammers.Count; i++) HitHammer(i, ts, appear, center);
            }
            // 今触れているものを、次の物理更新の「前に触れていたもの」にする
            var swap = m_prevTouch;
            m_prevTouch = m_curTouch;
            m_curTouch = swap;
        }

        // h 本目のハンマーの当たり判定(柄と、柄に直角な頭の2つのカプセル)
        void HitHammer(int h, float t, float appear, Vector3 center)
        {
            Pose(h, t, appear, out Vector3 localPivot, out Quaternion localRotation);
            Vector3 pivot = center + localPivot;
            Vector3 dir = localRotation * Vector3.forward;
            // 頭は手持ちのハンマーでは縦(Y)向き。ひねったあとの向きがそのまま頭の向きになる
            Vector3 headAxis = localRotation * Vector3.up;
            float size = m_rings[m_hammers[h].ring].scale * appear;
            float arm = m_hammers[h].armLength * appear;
            Vector3 head = pivot + dir * arm;

            Overlap(h, pivot + dir * (arm * kHitStartRatio), head, kHandleRadius * size, center, dir);
            Vector3 half = headAxis * (kHeadHalfLength * size);
            Overlap(h, head - half, head + half, kHeadRadius * size, center, dir);
        }

        void Overlap(int h, Vector3 from, Vector3 to, float radius, Vector3 center, Vector3 dir)
        {
            int count = Physics.OverlapCapsuleNonAlloc(from, to, radius, m_overlaps, ~0, QueryTriggerInteraction.Ignore);
            for (int k = 0; k < count; k++) HitCollider(h, m_overlaps[k], center, dir);
        }

        void HitCollider(int h, Collider col, Vector3 center, Vector3 hammerDir)
        {
            if (col == null) return;
            var block = col.GetComponentInParent<TumikiBlock>();
            if (block != null && block.CurrentState != TumikiBlock.State.Stacked)
            {
                HitBlock(block, center, hammerDir);
                return;
            }
            // 積まれている積み木はその持ち主のキャラクターとして扱う
            var other = col.GetComponentInParent<DarumaCharacter>();
            if (other != null) HitCharacter(h, other, center, hammerDir);
        }

        Vector3 Outward(Vector3 center, Vector3 target, Vector3 fallback)
        {
            Vector3 d = target - center;
            d.y = 0.0f;
            if (d.sqrMagnitude < 0.0001f) d = new Vector3(fallback.x, 0.0f, fallback.z);
            return d.sqrMagnitude > 0.0001f ? d.normalized : Vector3.forward;
        }

        void HitBlock(TumikiBlock block, Vector3 center, Vector3 hammerDir)
        {
            // 落ちている積み木も飛んでいる弾も、持ち主(自分の弾も)・向きに関係なく、当たったものはすべてはじく
            bool flying = block.CurrentState == TumikiBlock.State.Flying;
            if (m_lastBlockHit.TryGetValue(block, out float last) && Time.time - last < kBlockRepeatGuard) return;
            m_lastBlockHit[block] = Time.time;

            // 飛んでくる弾は、今の速さより遅くはしない
            float speed = flying ? Mathf.Max(block.Speed, m_knockSpeed) : SweepLaunchSpeed;
            Vector3 dir = Outward(center, block.transform.position, hammerDir);
            block.Launch(dir, speed, m_character);
            DarumaHammer.RaiseHit(new HammerHitInfo(m_character.Hammer, m_character, block, block.transform.position, false, 0));
        }

        void HitCharacter(int h, DarumaCharacter other, Vector3 center, Vector3 hammerDir)
        {
            if (other == m_character || other.IsEliminated) return;
            DarumaMatch match = DarumaMatch.Current;
            if (match != null && match.IsFriendly(m_character, other)) return;
            if (m_hitInterval > 0.0f)
            {
                if (m_lastCharacterHit.TryGetValue(other, out float last) && Time.time - last < m_hitInterval) return;
                m_lastCharacterHit[other] = Time.time;
            }
            else
            {
                // 間隔なし: このハンマーがこの敵に触れ始めたときだけ殴る(触れている間に何度も殴らない)
                var key = (h, other);
                bool touching = m_curTouch.Contains(key) || m_prevTouch.Contains(key);
                m_curTouch.Add(key);
                if (touching) return;
            }

            Vector3 dir = Outward(center, other.transform.position, hammerDir);
            Vector3 point = other.transform.position + Vector3.up * 0.25f;
            bool damaged = other.KnockBottom(dir, SweepLaunchSpeed, m_character, out _);
            if (damaged)
            {
                m_character.OnDealtDamage();
                other.StartHitStop(0.08f, 0.1f, 0.1f);
            }
            DarumaHammer.RaiseHit(new HammerHitInfo(m_character.Hammer, m_character, other, point, damaged, 0));
        }

        float SweepLaunchSpeed => m_character.Hammer != null && m_character.Hammer.Params != null
            ? m_character.Hammer.Params.SweepLaunchSpeed
            : 30.0f;

        void OnDestroy()
        {
            if (m_trailMaterial != null) Destroy(m_trailMaterial);
        }
    }
}
