using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Yurube
{
    // いわだるのパッシブ「落石」(レベルの能力。2026-12-04 suehara)
    // ・Lv2 から、いわだるが敵の段を落とすたびに(ハンマー・撃った積み木)、敵のそばに岩が落ちてきて床に残る
    //   岩は動かない障害物(キャラクターは通れない。飛んでいる積み木は壁と同じように跳ね返る)
    //   レベルが上がるほど長く残り、同時に置ける数も増える(多すぎたら古い岩から崩れる)
    // ・いわだるの必殺技が届いた岩は砕けて飛び散り、岩のまわりの敵の段を1段落とす
    //   本当たり(着地)の範囲の岩は着地の瞬間に、その外で追撃の範囲の岩は追撃のときに砕ける。
    //   それぞれ1人1段まで(本当たりの連鎖と追撃の連鎖の両方に入った敵は、合わせて2段)
    // ・岩のまわりに、必殺技で砕けたときに段を落とす範囲の輪を出す(ふだんはうすく。
    //   いわだるが必殺技を撃って、追撃が届く岩は、追撃が出るまで明るく点滅する)
    // ・ほかの人(敵)のハンマーの薙ぎ払いで壊せる(壊れるだけで、まわりに当たりはしない)。いわだる本人・味方のハンマーでは壊れない
    // 岩を置く・砕けた岩で段を落とすのはホストだけ(DarumaLevel と同じ)。
    // ネット対戦のクライアントには、ホストで置いた・沈んだ・砕けた岩を番号で知らせて、同じ岩を見た目だけ出す(2026-12-12。SpecialNet.SendKey)
    public class IwaRockfall : MonoBehaviour, IHammerBreakable
    {
        // ネット対戦の出来事(SpecialNet.SendKey の名前と番号)
        const string kNetKey = "IwaRockfall";
        const int kNetSpawn = 0, kNetSink = 1, kNetBurst = 2;
        // ホストが岩ごとに付ける番号(クライアントの同じ岩を見つけるのに使う。0 はネット対戦でない)
        static int s_nextId;
        int m_netId;
        // 範囲の輪
        const int kRingSegments = 48;
        static readonly Color kRingIdleColor = new Color(1.0f, 0.62f, 0.2f, 0.28f);
        static readonly Color kRingArmedColor = new Color(1.0f, 0.45f, 0.1f, 0.95f);
        static Material s_ringMaterial;
        LineRenderer m_ring;
        float m_ringRadius;
        // 岩の当たり判定の半径・高さ(m)
        const float kRadius = 0.5f;
        const float kHeight = 0.9f;
        // 敵からどれだけ離して落とすか(m。いわだるから見て敵の向こう側)
        const float kSpawnDistance = 1.4f;
        // 落ちてくる高さ(m)と時間(秒)
        const float kDropHeight = 4.0f;
        const float kDropTime = 0.25f;
        // 消えるとき、床に沈んでいく時間(秒)
        const float kSinkTime = 0.4f;
        // 段差の上下で別の階にいる相手には当てない(m)
        const float kVerticalRange = 3.0f;
        // 試合のカメラ(上から)でも目立つよう、明るめの岩の色
        static readonly Color kRockColor = new Color(0.66f, 0.60f, 0.52f, 1.0f);

        static readonly List<IwaRockfall> s_all = new List<IwaRockfall>();
        static Material s_material;

        DarumaCharacter m_owner;
        DarumaMatch m_match;
        float m_lifetime;
        float m_age;
        float m_sinkAge = -1.0f;
        Transform m_visual;
        Collider m_collider;
        Vector3 m_visualScale;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_all.Clear();
            s_material = null;
            s_ringMaterial = null;
            s_nextId = 0;
        }

        // ネット対戦用(suehara): クライアントで、ホストの岩の出来事を受け取る
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void RegisterNet()
        {
            SpecialNet.Register(kNetKey, (owner, ev, v, blocks) =>
            {
                if (v.Length < 1) return;
                int id = Mathf.RoundToInt(v[0]);
                IwaRockfall rock = null;
                foreach (var r in s_all) if (r != null && r.m_netId == id) { rock = r; break; }
                switch (ev)
                {
                    case kNetSpawn:
                        if (rock != null || owner == null || v.Length < 5) return;
                        rock = Create(owner, new Vector3(v[1], v[2], v[3]), v[4]);
                        rock.m_netId = id;
                        break;
                    case kNetSink:
                        if (rock != null) rock.BeginSink();
                        break;
                    case kNetBurst:
                        if (rock != null) rock.Burst();
                        break;
                }
            });
        }

        // ホスト: この岩の出来事をクライアントへ送る(持ち主がいないときは送れない。クライアントは自分の残り時間で消える)
        void SendNet(int ev, params float[] extra)
        {
            if (SpecialNet.IsClient || m_netId == 0 || m_owner == null) return;
            var values = new float[1 + extra.Length];
            values[0] = m_netId;
            for (int i = 0; i < extra.Length; i++) values[i + 1] = extra[i];
            SpecialNet.SendKey(m_owner, kNetKey, ev, values);
        }

        // ---- ハンマーで壊せる(IHammerBreakable) ----
        public float HammerRadius => kRadius;

        public void OnHammerHit(DarumaHammer hammer, IDarumaAttacker owner)
        {
            var attacker = owner as DarumaCharacter;
            if (attacker == null || IsSinking || !IsLanded) return;
            // いわだる本人・味方のハンマーでは壊れない(自分の仕込みを自分で崩さないように)
            if (attacker == m_owner) return;
            if (m_owner != null && DarumaMatch.AreFriends(m_owner, attacker)) return;
            Debug.Log("[いわだる] 落石: ハンマーで岩が壊された");
            Burst();
        }

        public DarumaCharacter Owner => m_owner;
        bool IsLanded => m_age >= kDropTime;
        bool IsSinking => m_sinkAge >= 0.0f;

        // ---- CPU 用の読み取り口(中平追加 2026-12-07。動きには関係しない) ----
        // 今ある岩(落ちてくる途中・沈んでいる途中も含む)
        public static IReadOnlyList<IwaRockfall> All => s_all;
        // 床に落ちていて、まだ沈み始めていない(通れない・ハンマーで壊せる・必殺技で砕ける)
        public bool IsSolid => IsLanded && !IsSinking;
        // 当たり判定の半径(m)
        public static float BodyRadius => kRadius;
        // 必殺技で砕けたときに段を落とす範囲(岩からの半径 m)
        public static float BlastRadius => LevelParams.Instance.perkRockBlastRadius;

        // その人の、今残っている岩の数
        public static int CountOf(DarumaCharacter owner)
        {
            int n = 0;
            foreach (var r in s_all) if (r != null && r.m_owner == owner && !r.IsSinking) n++;
            return n;
        }

        // 敵 victim のそばに岩を落とす。置けなかったら null
        // lifetime: 残る時間(秒)  maxCount: 同時に置ける数(超えたら古い岩から崩す)
        public static IwaRockfall Spawn(DarumaCharacter owner, DarumaCharacter victim, float lifetime, int maxCount)
        {
            if (owner == null || victim == null) return null;

            Vector3 dir = victim.transform.position - owner.transform.position;
            dir.y = 0.0f;
            dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : victim.transform.forward;

            // 敵の向こう側 → 横 → 反対側の順に、置ける所を探す
            Vector3[] tries =
            {
                dir,
                Quaternion.Euler(0.0f, 60.0f, 0.0f) * dir,
                Quaternion.Euler(0.0f, -60.0f, 0.0f) * dir,
                Quaternion.Euler(0.0f, 120.0f, 0.0f) * dir,
                Quaternion.Euler(0.0f, -120.0f, 0.0f) * dir,
            };
            foreach (var d in tries)
            {
                Vector3 candidate = victim.transform.position + d * kSpawnDistance;
                if (!TryGetGround(candidate, out Vector3 ground)) continue;
                if (IsBlocked(ground)) continue;

                // 多すぎたら古い岩から崩す
                while (CountOf(owner) >= Mathf.Max(1, maxCount))
                {
                    IwaRockfall oldest = null;
                    foreach (var r in s_all)
                        if (r != null && r.m_owner == owner && !r.IsSinking && (oldest == null || r.m_age > oldest.m_age)) oldest = r;
                    if (oldest == null) break;
                    oldest.BeginSink();
                }
                return Create(owner, ground, lifetime);
            }
            return null;
        }

        // いわだるの必殺技の追撃: center から range 以内にある owner の岩を砕き、
        // 岩から blastRadius 以内の敵の段を1段落とす。段を落とした人数を返す
        public static int Shatter(DarumaCharacter owner, Vector3 center, float range, float blastRadius)
        {
            if (owner == null) return 0;
            var hitOnce = new HashSet<DarumaCharacter>();
            var rocks = new List<IwaRockfall>();
            foreach (var r in s_all)
            {
                if (r == null || r.m_owner != owner || r.IsSinking) continue;
                Vector3 d = r.transform.position - center;
                d.y = 0.0f;
                if (d.magnitude <= range) rocks.Add(r);
            }

            int hits = 0;
            float launchSpeed = owner.Hammer != null && owner.Hammer.Params != null ? owner.Hammer.Params.SweepLaunchSpeed : 30.0f;
            foreach (var rock in rocks)
            {
                Vector3 pos = rock.transform.position;
                rock.Burst();
                if (SpecialNet.IsClient) continue;

                foreach (var other in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
                {
                    if (other == null || other == owner || other.IsEliminated || other.IsInvincible) continue;
                    if (hitOnce.Contains(other)) continue;
                    if (DarumaMatch.AreFriends(owner, other)) continue;   // チーム戦: 味方には当たらない
                    Vector3 d = other.transform.position - pos;
                    if (Mathf.Abs(d.y) > kVerticalRange) continue;
                    d.y = 0.0f;
                    if (d.magnitude > blastRadius + DarumaCharacter.kBodyRadius) continue;

                    Vector3 dir = d.sqrMagnitude > 0.0001f ? d.normalized : owner.transform.forward;
                    if (!other.KnockBottom(dir, launchSpeed, owner, out _)) continue;
                    hitOnce.Add(other);
                    owner.OnDealtDamage();
                    other.StartHitStop(0.08f, 0.1f, 0.1f);
                    hits++;
                }
            }
            if (rocks.Count > 0) Debug.Log($"[いわだる] 落石: 岩{rocks.Count}個が砕けた（{hits}人の段を落とした）");
            return hits;
        }

        static IwaRockfall Create(DarumaCharacter owner, Vector3 ground, float lifetime)
        {
            var go = new GameObject("IwaRockfall");
            go.transform.position = ground;
            go.transform.rotation = Quaternion.Euler(0.0f, Random.Range(0.0f, 360.0f), 0.0f);
            var rock = go.AddComponent<IwaRockfall>();
            rock.m_owner = owner;
            rock.m_match = DarumaMatch.Current;
            rock.m_lifetime = Mathf.Max(1.0f, lifetime);

            // 当たり判定(動かない。Rigidbody を付けないので、飛んでいる積み木は壁と同じように跳ね返る)
            var capsule = go.AddComponent<CapsuleCollider>();
            capsule.radius = kRadius;
            capsule.height = kHeight;
            capsule.center = new Vector3(0.0f, kHeight * 0.5f, 0.0f);
            capsule.enabled = false;   // 落ちてくるまでは当たらない
            rock.m_collider = capsule;

            // 見た目(必殺技の岩片と同じ形の岩)
            var visual = new GameObject("Rock");
            visual.transform.SetParent(go.transform, false);
            visual.AddComponent<MeshFilter>().sharedMesh = IwaCraterEffect.GetRockMesh(Random.Range(0, 6));
            var renderer = visual.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = GetMaterial();
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
            rock.m_visual = visual.transform;
            rock.m_visualScale = new Vector3(kRadius * 2.3f, kHeight * 1.5f, kRadius * 2.3f) * Random.Range(0.95f, 1.1f);
            visual.transform.localScale = rock.m_visualScale;
            visual.transform.localRotation = Quaternion.Euler(Random.Range(-10.0f, 10.0f), Random.Range(0.0f, 360.0f), Random.Range(-10.0f, 10.0f));
            rock.ApplyVisual();
            rock.BuildRing(LevelParams.Instance.perkRockBlastRadius);

            s_all.Add(rock);
            // ネット対戦用(suehara): ホストは番号を付けて、クライアントにも同じ岩を置く(クライアントの岩は届いた番号を入れる)
            if (!SpecialNet.IsClient)
            {
                rock.m_netId = ++s_nextId;
                rock.SendNet(kNetSpawn, ground.x, ground.y, ground.z, rock.m_lifetime);
            }
            return rock;
        }

        // 必殺技で砕けたときに段を落とす範囲の輪(床に寝かせる)
        void BuildRing(float radius)
        {
            if (s_ringMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                s_ringMaterial = new Material(shader) { name = "IwaRockfallRing" };
            }
            m_ringRadius = radius;
            var go = new GameObject("BlastRange");
            go.transform.SetParent(transform, false);
            go.transform.position = transform.position + Vector3.up * 0.06f;
            go.transform.rotation = Quaternion.Euler(90.0f, 0.0f, 0.0f);   // LineRenderer の面の向き = Transform の Z
            m_ring = go.AddComponent<LineRenderer>();
            m_ring.sharedMaterial = s_ringMaterial;
            m_ring.useWorldSpace = false;
            m_ring.loop = true;
            m_ring.positionCount = kRingSegments;
            m_ring.alignment = LineAlignment.TransformZ;
            m_ring.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_ring.receiveShadows = false;
            for (int i = 0; i < kRingSegments; i++)
            {
                float a = 2.0f * Mathf.PI * i / kRingSegments;
                // 寝かせたローカルでは x と y が地面の向き
                m_ring.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0.0f));
            }
            m_ring.enabled = false;   // 落ちてきてから出す
        }

        // いわだるの必殺技が撃たれていて、追撃がこの岩に届くか(届くなら、追撃が出たら砕ける)
        bool IsArmed()
        {
            if (m_owner == null) return false;
            var special = m_owner.GetComponent<IwadaruSpecial>();
            if (special == null || !(special.IsThreatening || special.AftershockPending)) return false;
            Vector3 d = transform.position - special.DebugCenter;
            d.y = 0.0f;
            return d.magnitude <= special.AftershockRadius;
        }

        void UpdateRing()
        {
            if (m_ring == null) return;
            bool show = IsLanded && !IsSinking;
            m_ring.enabled = show;
            if (!show) return;

            Color c;
            float width;
            if (IsArmed())
            {
                // 砕ける岩: 明るく点滅させる
                float beat = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 14.0f);
                c = kRingArmedColor;
                c.a *= 0.6f + 0.4f * beat;
                width = 0.12f + 0.06f * beat;
            }
            else
            {
                c = kRingIdleColor;
                // 消える前の2秒はだんだんうすく
                c.a *= Mathf.Clamp01((m_lifetime - m_age) / 2.0f);
                width = 0.06f;
            }
            m_ring.startColor = c;
            m_ring.endColor = c;
            m_ring.widthMultiplier = width;
        }

        static Material GetMaterial()
        {
            if (s_material != null) return s_material;
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            s_material = new Material(shader) { name = "IwaRockfall" };
            if (s_material.HasProperty("_BaseColor")) s_material.SetColor("_BaseColor", kRockColor);
            if (s_material.HasProperty("_Color")) s_material.SetColor("_Color", kRockColor);
            if (s_material.HasProperty("_Smoothness")) s_material.SetFloat("_Smoothness", 0.1f);
            return s_material;
        }

        // その場所の床(キャラクター・積み木・岩は除く)。床が無ければ false
        static bool TryGetGround(Vector3 at, out Vector3 ground)
        {
            ground = at;
            Vector3 origin = new Vector3(at.x, at.y + 3.0f, at.z);
            float best = float.MaxValue;
            bool found = false;
            foreach (var hit in Physics.RaycastAll(origin, Vector3.down, 6.0f, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.collider == null || hit.normal.y < 0.7f) continue;
                if (hit.collider.GetComponentInParent<DarumaCharacter>() != null) continue;
                if (hit.collider.GetComponentInParent<TumikiBlock>() != null) continue;
                if (hit.collider.GetComponentInParent<IwaRockfall>() != null) continue;
                if (hit.distance >= best) continue;
                best = hit.distance;
                ground = hit.point;
                found = true;
            }
            // 足元より高すぎる所(壁の上など)には置かない
            return found && Mathf.Abs(ground.y - at.y) < 1.0f;
        }

        // 置くとキャラクター・壁・ほかの岩に重なるか
        static bool IsBlocked(Vector3 ground)
        {
            // 落ちてくる途中の岩(まだ当たり判定が無い)とも重ねない
            foreach (var r in s_all)
            {
                if (r == null || r.IsSinking) continue;
                Vector3 d = r.transform.position - ground;
                d.y = 0.0f;
                if (d.magnitude < kRadius * 2.0f) return true;
            }
            // 床そのものには触れない高さで調べる(球の下端が床から 0.15m 上)
            Vector3 center = ground + Vector3.up * (kRadius + 0.15f);
            foreach (var col in Physics.OverlapSphere(center, kRadius, ~0, QueryTriggerInteraction.Ignore))
            {
                if (col.GetComponentInParent<TumikiBlock>() != null) continue;   // 落ちている積み木は押しのけられるので気にしない
                return true;   // キャラクター・壁・ほかの岩など
            }
            return false;
        }

        void Update()
        {
            // 試合が変わったら(やり直し・次の試合)消す
            if (m_match != DarumaMatch.Current) { Destroy(gameObject); return; }

            m_age += Time.deltaTime;
            if (!IsSinking)
            {
                if (IsLanded && !m_collider.enabled) Land();
                if (m_age >= m_lifetime) BeginSink();
            }
            else
            {
                m_sinkAge += Time.deltaTime;
                if (m_sinkAge >= kSinkTime) { Destroy(gameObject); return; }
            }
            ApplyVisual();
            UpdateRing();
        }

        void Land()
        {
            m_collider.enabled = true;
            IwaDustEffect.Spawn(transform.position, kRadius * 2.0f);
        }

        void ApplyVisual()
        {
            if (m_visual == null) return;
            float y;
            if (!IsLanded)
            {
                float t = Mathf.Clamp01(m_age / kDropTime);
                y = kDropHeight * (1.0f - t * t);   // だんだん速く落ちる
            }
            else if (IsSinking)
            {
                y = -kHeight * Mathf.Clamp01(m_sinkAge / kSinkTime);
            }
            else
            {
                y = 0.0f;
            }
            m_visual.localPosition = new Vector3(0.0f, y - 0.05f, 0.0f);
        }

        void BeginSink()
        {
            if (IsSinking) return;
            m_sinkAge = 0.0f;
            if (m_collider != null) m_collider.enabled = false;
            SendNet(kNetSink);   // ネット対戦用(suehara)
        }

        // 砕けて飛び散る(必殺技の追撃が届いた)
        void Burst()
        {
            SendNet(kNetBurst);   // ネット対戦用(suehara)
            if (m_collider != null) m_collider.enabled = false;
            Vector3 pos = transform.position;
            IwaDustEffect.Spawn(pos, kRadius * 3.0f);
            for (int i = 0; i < 6; i++)
            {
                var piece = new GameObject("IwaRockfallPiece");
                piece.transform.position = pos + Vector3.up * (0.3f + Random.value * 0.4f) + Random.insideUnitSphere * 0.3f;
                piece.transform.rotation = Random.rotation;
                var mesh = IwaCraterEffect.GetRockMesh(Random.Range(0, 6));
                piece.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = piece.AddComponent<MeshRenderer>();
                r.sharedMaterial = GetMaterial();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                var body = piece.AddComponent<Rigidbody>();
                body.mass = 0.5f;
                Vector3 outward = Random.insideUnitCircle.normalized;
                body.linearVelocity = new Vector3(outward.x, 0.0f, outward.y) * Random.Range(3.0f, 6.0f) + Vector3.up * Random.Range(5.0f, 9.0f);
                body.angularVelocity = Random.insideUnitSphere * 15.0f;
                float size = Random.Range(0.18f, 0.35f);
                piece.AddComponent<IwaDebrisPiece>().Begin(mesh, Vector3.one * size, Random.Range(1.2f, 1.8f), 0.5f, false);
            }
            Destroy(gameObject);
        }

        void OnDestroy()
        {
            s_all.Remove(this);
        }
    }
}
