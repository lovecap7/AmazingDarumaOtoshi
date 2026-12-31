using System.Collections.Generic;
using UnityEngine;
using Yurube;

namespace Nakahira
{
    // 危ない場所の種類(必殺技が作るものと、ステージのもの)
    public enum CpuHazardKind
    {
        Meteor,     // いわだるの隕石の予告円(入っていると即死)
        Swamp,      // へびだるの毒沼(入ると遅くなり、移動が反転する。出ようとはするが反転は直さないので、中心へ向かってしまう)
        Beam,       // あかだるのトロンのビーム(触れると1段減る。0段なら即死)
        Sword,      // だるきんぐのエクスカリバーの予定の線(詠唱が終わると線の上は即死)
        IceCrack,   // 割れる氷(Stage21)の点滅中のタイル(1秒で抜けて奈落。必殺技ではなくステージのもの。2026-11-18)
        GiantTile,  // 牌あつめの卓(Stage22)の、巨大な牌の落下予告(下敷きになると無敵でも即死。ステージのもの。2026-11-18)
        RockBlast,  // 満タンのいわだるのそばにある、落石の岩の輪(必殺技の追撃で岩が砕けると 1 段落ちる。2026-12-07。気づくかは確率)
        Aftershock, // いわだるの隕石の追撃(着地の 0.6 秒後、11m の敵を 3 段削る。0 段なら脱落。2026-12-07)
        Mirror,     // みだる(ちえだる)の分身三角形(中の敵はボタンか 6 秒で即死。形はみだるの動きで変わる。2026-12-07)
    }

    // 三角形の危ない場所(みだるの分身三角形)
    public struct CpuHazardTriangle
    {
        public Object Source;
        public CpuHazardKind Kind;
        public DarumaCharacter Owner;   // 出した人(この人と、チーム戦の味方には効かない)
        public Vector3 A;
        public Vector3 B;
        public Vector3 C;
    }

    // 円の危ない場所(隕石の予告円・毒沼)
    public struct CpuHazardCircle
    {
        public Object Source;
        public CpuHazardKind Kind;
        public DarumaCharacter Owner;   // 出した人(この人には効かない)
        public Vector3 Center;
        public float Radius;
        public float TimeToImpact;      // 隕石が落ちるまでの見込み(秒。毒沼は使わない)
    }

    // 線の危ない場所(ビームの当たり判定の箱1つ分・エクスカリバーの予定の線)
    public struct CpuHazardSegment
    {
        public Object Source;
        public CpuHazardKind Kind;
        public DarumaCharacter Owner;   // 出した人(この人と、チーム戦の味方には当たらない)
        public Vector3 A;
        public Vector3 B;
        public float HalfWidth;
    }

    // 盤面にある危ない場所(全部の CPU で共通。1フレームに1回まとめる)
    public static class CpuHazardSources
    {
        // 必殺技のコンポーネントを探し直す間隔(秒。位置は毎フレーム読む)
        const float kScanInterval = 0.1f;

        static readonly List<IwadaruSpecial> s_meteors = new List<IwadaruSpecial>();
        static readonly List<HebiPoisonSwamp> s_swamps = new List<HebiPoisonSwamp>();
        static readonly List<TronProjectile> s_beams = new List<TronProjectile>();
        static readonly List<DaruKingSpecial> s_swords = new List<DaruKingSpecial>();
        static readonly List<Nakagawa.IceFloorGimmick> s_ices = new List<Nakagawa.IceFloorGimmick>();
        static readonly List<MidaruMirrorTriangle> s_mirrors = new List<MidaruMirrorTriangle>();
        static readonly List<CpuHazardCircle> s_circles = new List<CpuHazardCircle>();
        static readonly List<CpuHazardSegment> s_segments = new List<CpuHazardSegment>();
        static readonly List<CpuHazardTriangle> s_triangles = new List<CpuHazardTriangle>();
        // 隕石が落ちてから追撃までの見込み(秒。IwadaruSpecial の m_aftershockDelay。読めないので同じ値を持つ)
        const float kAftershockDelay = 0.6f;
        // 三角形がこれより細い(面積の 2 倍。m²)うちは、中に何も入らないので危ない場所にしない
        const float kMinTriangleArea2 = 0.05f;
        static readonly List<(Vector3 a, Vector3 b, float width)> s_boxes = new List<(Vector3 a, Vector3 b, float width)>();
        static int s_frame = -1;
        static float s_nextScan;

        public static IReadOnlyList<CpuHazardCircle> Circles => s_circles;
        public static IReadOnlyList<CpuHazardSegment> Segments => s_segments;
        public static IReadOnlyList<CpuHazardTriangle> Triangles => s_triangles;
        // テスト用:true なら追撃の輪・分身三角形を危ない場所にしない(避けないときと比べるため)
        public static bool DebugIgnoreAftershockAndMirror;

        // ドメインの再読み込みをしない設定でも、再生のたびに作り直す
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_frame = -1;
            s_nextScan = 0.0f;
            s_meteors.Clear();
            s_swamps.Clear();
            s_beams.Clear();
            s_swords.Clear();
            s_ices.Clear();
            s_mirrors.Clear();
            s_circles.Clear();
            s_segments.Clear();
            s_triangles.Clear();
            DebugIgnoreAftershockAndMirror = false;
        }

        public static void Refresh()
        {
            if (s_frame == Time.frameCount) return;
            s_frame = Time.frameCount;

            if (Time.unscaledTime >= s_nextScan)
            {
                s_nextScan = Time.unscaledTime + kScanInterval;
                s_meteors.Clear();
                s_meteors.AddRange(Object.FindObjectsByType<IwadaruSpecial>(FindObjectsInactive.Exclude));
                s_swamps.Clear();
                s_swamps.AddRange(Object.FindObjectsByType<HebiPoisonSwamp>(FindObjectsInactive.Exclude));
                s_beams.Clear();
                s_beams.AddRange(Object.FindObjectsByType<TronProjectile>(FindObjectsInactive.Exclude));
                s_swords.Clear();
                s_swords.AddRange(Object.FindObjectsByType<DaruKingSpecial>(FindObjectsInactive.Exclude));
                s_ices.Clear();
                s_ices.AddRange(Object.FindObjectsByType<Nakagawa.IceFloorGimmick>(FindObjectsInactive.Exclude));
                s_mirrors.Clear();
                s_mirrors.AddRange(Object.FindObjectsByType<MidaruMirrorTriangle>(FindObjectsInactive.Exclude));
            }

            s_circles.Clear();
            foreach (var meteor in s_meteors)
            {
                if (meteor == null) continue;
                if (meteor.IsThreatening)
                {
                    s_circles.Add(new CpuHazardCircle
                    {
                        Source = meteor,
                        Kind = CpuHazardKind.Meteor,
                        Owner = meteor.Caster,
                        Center = meteor.DebugCenter,
                        Radius = meteor.AttackRadius,
                        TimeToImpact = meteor.TimeToImpact,
                    });
                }
                // 追撃(11m・3 段):予告円が出てから、着地して追撃が出るまで(2026-12-07)
                if ((meteor.IsThreatening || meteor.AftershockPending) && !DebugIgnoreAftershockAndMirror)
                {
                    s_circles.Add(new CpuHazardCircle
                    {
                        Source = meteor,
                        Kind = CpuHazardKind.Aftershock,
                        Owner = meteor.Caster,
                        Center = meteor.DebugCenter,
                        Radius = meteor.AftershockRadius,
                        TimeToImpact = meteor.IsThreatening ? meteor.TimeToImpact + kAftershockDelay : 0.0f,
                    });
                }
            }
            foreach (var swamp in s_swamps)
            {
                if (swamp == null || !swamp.IsEffective) continue;
                s_circles.Add(new CpuHazardCircle
                {
                    Source = swamp,
                    Kind = CpuHazardKind.Swamp,
                    Owner = swamp.Owner,
                    Center = swamp.transform.position,
                    Radius = swamp.Radius,
                });
            }
            // 割れる氷の点滅中のタイル(六角形の内接円。離れておく距離で体の半径ぶん広がる)
            foreach (var ice in s_ices)
            {
                if (ice == null) continue;
                foreach (var t in ice.Tiles)
                {
                    if (t.Solid || t.Root == null || t.Points == null || t.Points.Length < 3) continue;
                    if (t.State != Nakagawa.IceFloorGimmick.TileState.Warning) continue;
                    Vector2 center = CpuIceHoles.Centroid(t.Points);
                    Vector3 top = CpuIceHoles.BaseWorldPosition(t);
                    s_circles.Add(new CpuHazardCircle
                    {
                        Source = t.Root,
                        Kind = CpuHazardKind.IceCrack,
                        Owner = null,
                        Center = new Vector3(top.x + center.x, top.y, top.z + center.y),
                        Radius = CpuIceHoles.InnerRadius(t.Points, center),
                    });
                }
            }
            // 落石の岩:床に落ちた岩にナビメッシュの切り抜きを付ける。満タンのいわだるのそばの岩は、輪を危ない場所にする(2026-12-07)
            CpuRocks.Refresh();
            foreach (var rock in IwaRockfall.All)
            {
                if (rock == null || !rock.IsSolid || !CpuRocks.IsDangerous(rock)) continue;
                s_circles.Add(new CpuHazardCircle
                {
                    Source = rock,
                    Kind = CpuHazardKind.RockBlast,
                    Owner = rock.Owner,
                    Center = rock.transform.position,
                    Radius = IwaRockfall.BlastRadius,
                });
            }

            s_segments.Clear();
            foreach (var beam in s_beams)
            {
                if (beam == null || !beam.IsHitActive) continue;
                s_boxes.Clear();
                beam.GetHitSegments(s_boxes);
                foreach (var box in s_boxes)
                {
                    s_segments.Add(new CpuHazardSegment
                    {
                        Source = beam,
                        Kind = CpuHazardKind.Beam,
                        Owner = beam.Owner,
                        A = box.a,
                        B = box.b,
                        HalfWidth = box.width * 0.5f,
                    });
                }
            }
            foreach (var sword in s_swords)
            {
                if (sword == null || !sword.IsThreatening || sword.Caster == null) continue;
                sword.GetAttackLine(out Vector3 start, out Vector3 end);
                s_segments.Add(new CpuHazardSegment
                {
                    Source = sword,
                    Kind = CpuHazardKind.Sword,
                    Owner = sword.Caster,
                    A = start,
                    B = end,
                    HalfWidth = sword.AttackWidth * 0.5f,
                });
            }
            // 巨大な牌の落下予告(上から見た長方形。長い向きの線にして、太さを短い向きの半分にする。線の両端は長方形の端まで)
            var table = CpuMahjong.Table;
            if (table != null && table.TryGetCpuPonDrop(out Vector3 ponCenter, out Vector2 ponHalf))
            {
                bool alongX = ponHalf.x >= ponHalf.y;
                Vector3 axis = alongX ? new Vector3(ponHalf.x, 0.0f, 0.0f) : new Vector3(0.0f, 0.0f, ponHalf.y);
                s_segments.Add(new CpuHazardSegment
                {
                    Source = table,
                    Kind = CpuHazardKind.GiantTile,
                    Owner = null,
                    A = ponCenter - axis,
                    B = ponCenter + axis,
                    HalfWidth = alongX ? ponHalf.y : ponHalf.x,
                });
            }

            // みだるの分身三角形(開始点・みだる・分身。2026-12-07)
            s_triangles.Clear();
            foreach (var mirror in s_mirrors)
            {
                if (mirror == null || !mirror.IsActive || mirror.Owner == null || DebugIgnoreAftershockAndMirror) continue;
                MirrorVertices(mirror, out Vector3 a, out Vector3 b, out Vector3 c);
                float area2 = Mathf.Abs((b.x - a.x) * (c.z - a.z) - (c.x - a.x) * (b.z - a.z));
                if (area2 < kMinTriangleArea2) continue;
                s_triangles.Add(new CpuHazardTriangle
                {
                    Source = mirror,
                    Kind = CpuHazardKind.Mirror,
                    Owner = mirror.Owner,
                    A = a,
                    B = b,
                    C = c,
                });
            }
        }

        // 分身三角形の今の頂点(MidaruMirrorTriangle.UpdateShape と同じ計算。開始点・みだる側・分身側)
        private static void MirrorVertices(MidaruMirrorTriangle mirror, out Vector3 start, out Vector3 self, out Vector3 ghost)
        {
            start = mirror.StartPoint;
            Vector3 axis = mirror.Axis;
            Vector3 side = Vector3.Cross(Vector3.up, axis);
            Vector3 d = mirror.Owner.transform.position - start;
            d.y = 0.0f;
            d = Vector3.ClampMagnitude(d * mirror.ReachScale, mirror.MaxReach);   // 三角形の大きさの倍率(suehara 2026-12-31)
            float forward = Vector3.Dot(d, axis);
            float lateral = Vector3.Dot(d, side);
            self = start + axis * forward + side * lateral;
            ghost = start + axis * forward - side * lateral;
        }
    }

    // CPU 1人が知っている危ない場所。出てから HazardReaction 秒たって気づいたものだけ
    // 自分が出した隕石・毒沼は自分には効かないので含めない(自分のビームは自分にも当たるので含める)
    public class CpuHazards
    {
        // 高さがこれ(m)以上ずれている危ない場所は、別の段の床にあるとみなして気にしない
        const float kMaxHeightGap = 2.5f;

        readonly Dictionary<Object, float> m_firstSeen = new Dictionary<Object, float>();
        readonly List<Object> m_stale = new List<Object>();
        readonly HashSet<Object> m_present = new HashSet<Object>();
        readonly List<CpuHazardCircle> m_circles = new List<CpuHazardCircle>();
        readonly List<CpuHazardSegment> m_segments = new List<CpuHazardSegment>();
        readonly List<CpuHazardTriangle> m_triangles = new List<CpuHazardTriangle>();
        CpuContext m_context;

        public IReadOnlyList<CpuHazardCircle> Circles => m_circles;
        public IReadOnlyList<CpuHazardSegment> Segments => m_segments;
        public IReadOnlyList<CpuHazardTriangle> Triangles => m_triangles;
        public bool Any => m_circles.Count > 0 || m_segments.Count > 0 || m_triangles.Count > 0;

        // チーム戦で、味方が出した危ない場所か(必殺技は味方には効かない)
        private static bool IsAllyHazard(CpuContext c, DarumaCharacter owner)
        {
            return owner != null && DarumaMatch.AreFriends(owner, c.Self);
        }

        public void Update(CpuContext c)
        {
            m_context = c;
            CpuHazardSources.Refresh();
            float now = Time.time;
            float reaction = c.Params.HazardReaction;
            float selfY = c.Position.y;
            float golden = c.SpecialInvincibleRemaining;
            m_present.Clear();
            m_circles.Clear();
            m_segments.Clear();
            m_triangles.Clear();

            foreach (var h in CpuHazardSources.Circles)
            {
                if (h.Owner == c.Self || IsAllyHazard(c, h.Owner)) continue;   // 自分・チーム戦の味方の必殺技は効かない
                if (!Notice(h.Source, now, reaction)) continue;
                if (Mathf.Abs(h.Center.y - selfY) > kMaxHeightGap) continue;
                // 必殺技で無敵の間(きだるの黄金化・いわだるの隕石)は、落ちるまでに無敵が切れない隕石・追撃は気にしない(毒沼は無敵でも効くので避ける)
                if ((h.Kind == CpuHazardKind.Meteor || h.Kind == CpuHazardKind.Aftershock) && golden > h.TimeToImpact + c.Params.GoldenHazardMargin) continue;
                // 落石の岩の輪:無敵なら岩が砕けても段は落ちない。気づくかは確率で、気づかなければうっかり近づく
                if (h.Kind == CpuHazardKind.RockBlast)
                {
                    if (golden > c.Params.GoldenHazardMargin) continue;
                    if (!NoticeRock(c, h.Source, now)) continue;
                }
                m_circles.Add(h);
            }
            foreach (var h in CpuHazardSources.Segments)
            {
                if (h.Owner == c.Self || IsAllyHazard(c, h.Owner)) continue;   // 自分・チーム戦の味方の必殺技は効かない(トロンのビームも自分には当たらない)
                if (!Notice(h.Source, now, reaction)) continue;
                if (Mathf.Abs(Mathf.Min(h.A.y, h.B.y) - selfY) > kMaxHeightGap) continue;
                // 必殺技で無敵の間は、ビーム・エクスカリバーを気にしない(無敵で防げる。切れそうになったら避け始める)
                // (巨大な牌の下敷きは無敵でも即死するので、無敵の間も避ける)
                if (h.Kind != CpuHazardKind.GiantTile && golden > c.Params.GoldenHazardMargin) continue;
                m_segments.Add(h);
            }
            foreach (var h in CpuHazardSources.Triangles)
            {
                if (h.Owner == c.Self || IsAllyHazard(c, h.Owner)) continue;   // みだる本人・チーム戦の味方には効かない
                if (!Notice(h.Source, now, reaction)) continue;
                // 分身三角形は高さを見ずに即死させるので、別の段にいても避ける。無敵の間は気にしない(無敵の敵は即死しない)
                if (golden > c.Params.GoldenHazardMargin) continue;
                m_triangles.Add(h);
            }

            // 消えた危ない場所を忘れる(また出たら気づき直す)
            m_stale.Clear();
            foreach (var pair in m_firstSeen)
            {
                if (pair.Key == null || !m_present.Contains(pair.Key)) m_stale.Add(pair.Key);
            }
            foreach (var key in m_stale)
            {
                m_firstSeen.Remove(key);
                m_rockNotice.Remove(key);
            }
        }

        // 落石の岩の輪に気づいたか(気づく遅れ HazardReaction のあとに呼ぶ)。
        // 確率 = RockNoticeChance × 余裕(1 − 集中度の割合)。逃げている間は × RockNoticeFleeFactor(逃げるのに夢中)。
        // 気づかなければ kRockRenoticeInterval 秒ごとに引き直す。危なくなくなった(満タンでなくなった等)ら忘れて、また危なくなったら引き直す
        private bool NoticeRock(CpuContext c, Object source, float now)
        {
            if (!m_rockNotice.TryGetValue(source, out var state)) state = (false, now);
            if (!state.noticed && now >= state.next)
            {
                float chance = c.Params.RockNoticeChance * c.Alertness;
                if (c.IsFleeing) chance *= c.Params.RockNoticeFleeFactor;
                state = (Random.value < chance, now + kRockRenoticeInterval);
            }
            m_rockNotice[source] = state;
            return state.noticed;
        }

        // 落石の岩の輪に気づかなかったとき、引き直すまでの間隔(秒)
        const float kRockRenoticeInterval = 1.0f;
        // 落石の岩ごとの、気づいたか・次に引き直す時刻
        readonly Dictionary<Object, (bool noticed, float next)> m_rockNotice = new Dictionary<Object, (bool noticed, float next)>();

        public void Clear()
        {
            m_rockNotice.Clear();
            m_firstSeen.Clear();
            m_circles.Clear();
            m_segments.Clear();
            m_triangles.Clear();
        }

        // 初めて見えた時刻を覚え、気づくまでの遅れがたったら true
        private bool Notice(Object source, float now, float reaction)
        {
            m_present.Add(source);
            if (!m_firstSeen.TryGetValue(source, out float first))
            {
                first = now;
                m_firstSeen.Add(source, first);
            }
            return now - first >= reaction;
        }

        // 危ない場所から離れておく距離(m)。体の半径 + HazardMargin(隕石・エクスカリバーはさらに余裕を足す)
        public float Clearance(CpuHazardKind kind)
        {
            CpuParams p = m_context != null ? m_context.Params : null;
            float margin = DarumaCharacter.kBodyRadius + (p != null ? p.HazardMargin : 0.0f);
            if (p != null && kind == CpuHazardKind.Meteor) margin += p.MeteorMargin;
            if (p != null && kind == CpuHazardKind.Sword) margin += p.SwordMargin;
            return margin;
        }

        // 入っていると即死する危ない場所か(移動床の乗り降り中でも出る)
        public static bool IsLethal(CpuHazardKind kind)
        {
            return kind == CpuHazardKind.Meteor || kind == CpuHazardKind.Sword || kind == CpuHazardKind.IceCrack || kind == CpuHazardKind.GiantTile
                || kind == CpuHazardKind.Mirror;
        }

        // 点 p が危ない場所の中(離れておく距離 + extra を含む)か
        public bool IsInside(Vector3 p, float extra = 0.0f)
        {
            return TryGetOutward(p, extra, out _, out _);
        }

        // 点 p を含む危ない場所があれば、その外へ向かう向き(水平・正規化)を返す。複数あれば一番深く入っているもの
        // (即死の場所を先にする。隕石の予告円と、それを囲む追撃の輪の両方にいれば、隕石を返す。2026-12-07)
        public bool TryGetOutward(Vector3 p, float extra, out Vector3 outward, out CpuHazardKind kind)
        {
            outward = Vector3.zero;
            kind = CpuHazardKind.Meteor;
            float bestDepth = 0.0f;
            bool bestLethal = false;
            bool found = false;
            foreach (var h in m_circles)
            {
                Vector3 d = p - h.Center;
                d.y = 0.0f;
                float dist = d.magnitude;
                float depth = h.Radius + Clearance(h.Kind) + extra - dist;
                if (!Better(depth, h.Kind, bestDepth, bestLethal, found)) continue;
                bestDepth = depth;
                bestLethal = IsLethal(h.Kind);
                found = true;
                kind = h.Kind;
                outward = dist > 0.01f ? d / dist : Vector3.forward;
            }
            foreach (var h in m_segments)
            {
                Vector3 closest = ClosestOnSegment(p, h.A, h.B);
                Vector3 d = p - closest;
                d.y = 0.0f;
                float dist = d.magnitude;
                float depth = h.HalfWidth + Clearance(h.Kind) + extra - dist;
                if (!Better(depth, h.Kind, bestDepth, bestLethal, found)) continue;
                bestDepth = depth;
                bestLethal = IsLethal(h.Kind);
                found = true;
                kind = h.Kind;
                if (dist > 0.01f)
                {
                    outward = d / dist;
                }
                else
                {
                    // 線の真上:線の向きに垂直な向き
                    Vector3 along = h.B - h.A;
                    along.y = 0.0f;
                    outward = along.sqrMagnitude > 0.0001f ? Vector3.Cross(Vector3.up, along.normalized) : Vector3.forward;
                }
            }
            foreach (var h in m_triangles)
            {
                // 中にいれば、一番近い辺までの距離だけ深い。外なら離れた分だけ浅い。向きは一番近い辺から外へ
                bool inside = TriangleContains(h, p);
                Vector3 closest = ClosestOnTriangleEdge(h, p, out Vector3 edgeNormal);
                Vector3 d = p - closest;
                d.y = 0.0f;
                float dist = d.magnitude;
                float depth = Clearance(h.Kind) + extra + (inside ? dist : -dist);
                if (!Better(depth, h.Kind, bestDepth, bestLethal, found)) continue;
                bestDepth = depth;
                bestLethal = IsLethal(h.Kind);
                found = true;
                kind = h.Kind;
                outward = inside || dist <= 0.01f ? edgeNormal : d / dist;
            }
            return found;
        }

        // 今までで一番の危ない場所より、こちらを選ぶか(深さが 0 より大きいものだけ。即死のものを先にし、同じなら深い方)
        private static bool Better(float depth, CpuHazardKind kind, float bestDepth, bool bestLethal, bool found)
        {
            if (depth <= 0.0f) return false;
            if (!found) return true;
            bool lethal = IsLethal(kind);
            if (lethal != bestLethal) return lethal;
            return depth > bestDepth;
        }

        // 上から見て、三角形の中か(ふちの上も中)
        private static bool TriangleContains(in CpuHazardTriangle h, Vector3 p)
        {
            float d1 = Cross(h.A, h.B, p);
            float d2 = Cross(h.B, h.C, p);
            float d3 = Cross(h.C, h.A, p);
            bool hasNeg = d1 < 0.0f || d2 < 0.0f || d3 < 0.0f;
            bool hasPos = d1 > 0.0f || d2 > 0.0f || d3 > 0.0f;
            return !(hasNeg && hasPos);
        }

        // 三角形の辺の上で p に一番近い点と、その辺の外向きの向き(水平・正規化)
        private static Vector3 ClosestOnTriangleEdge(in CpuHazardTriangle h, Vector3 p, out Vector3 normal)
        {
            Vector3 center = (h.A + h.B + h.C) / 3.0f;
            Vector3 best = h.A;
            float bestDist = float.MaxValue;
            normal = Vector3.forward;
            for (int i = 0; i < 3; i++)
            {
                Vector3 a = i == 0 ? h.A : i == 1 ? h.B : h.C;
                Vector3 b = i == 0 ? h.B : i == 1 ? h.C : h.A;
                Vector3 q = ClosestOnSegment(p, a, b);
                float dist = CpuContext.FlatDistance(p, q);
                if (dist >= bestDist) continue;
                bestDist = dist;
                best = q;
                Vector3 along = b - a;
                along.y = 0.0f;
                Vector3 n = along.sqrMagnitude > 0.0001f ? Vector3.Cross(Vector3.up, along.normalized) : Vector3.forward;
                Vector3 toCenter = center - q;
                toCenter.y = 0.0f;
                normal = Vector3.Dot(n, toCenter) > 0.0f ? -n : n;
            }
            return best;
        }

        // 線分 a-b(道の1区間など)が危ない場所を通るか
        // 自分が今その中にいる危ない場所は数えない(出るのは CpuHazardGuard が行う)
        public bool SegmentCrosses(Vector3 a, Vector3 b)
        {
            Vector3 self = m_context != null ? m_context.Position : a;
            foreach (var h in m_circles)
            {
                float limit = h.Radius + Clearance(h.Kind);
                if (CpuContext.FlatDistance(self, h.Center) < limit) continue;
                if (FlatDistanceToSegment(h.Center, a, b) < limit) return true;
            }
            foreach (var h in m_segments)
            {
                float limit = h.HalfWidth + Clearance(h.Kind);
                if (FlatDistanceToSegment(self, h.A, h.B) < limit) continue;
                if (FlatSegmentDistance(a, b, h.A, h.B) < limit) return true;
            }
            foreach (var h in m_triangles)
            {
                float limit = Clearance(h.Kind);
                if (TriangleContains(h, self) || FlatDistanceToTriangle(h, self) < limit) continue;
                if (TriangleContains(h, a) || TriangleContains(h, b)) return true;
                if (FlatSegmentDistance(a, b, h.A, h.B) < limit || FlatSegmentDistance(a, b, h.B, h.C) < limit
                    || FlatSegmentDistance(a, b, h.C, h.A) < limit) return true;
            }
            return false;
        }

        private static float FlatDistanceToTriangle(in CpuHazardTriangle h, Vector3 p)
        {
            return Mathf.Min(FlatDistanceToSegment(p, h.A, h.B), Mathf.Min(FlatDistanceToSegment(p, h.B, h.C), FlatDistanceToSegment(p, h.C, h.A)));
        }

        public void DrawGizmos()
        {
            Gizmos.color = new Color(1.0f, 0.3f, 0.0f);
            foreach (var h in m_circles)
            {
                const int kSteps = 32;
                float r = h.Radius + Clearance(h.Kind);
                Vector3 prev = h.Center + new Vector3(r, 0.1f, 0.0f);
                for (int i = 1; i <= kSteps; i++)
                {
                    float a = i * Mathf.PI * 2.0f / kSteps;
                    Vector3 next = h.Center + new Vector3(Mathf.Cos(a) * r, 0.1f, Mathf.Sin(a) * r);
                    Gizmos.DrawLine(prev, next);
                    prev = next;
                }
            }
            foreach (var h in m_segments) Gizmos.DrawLine(h.A, h.B);
            foreach (var h in m_triangles)
            {
                Gizmos.DrawLine(h.A, h.B);
                Gizmos.DrawLine(h.B, h.C);
                Gizmos.DrawLine(h.C, h.A);
            }
        }

        //========================================
        // 水平の距離の計算
        //========================================

        private static Vector3 ClosestOnSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            Vector3 ab = b - a;
            ab.y = 0.0f;
            Vector3 ap = p - a;
            ap.y = 0.0f;
            float t = ab.sqrMagnitude > 0.0001f ? Mathf.Clamp01(Vector3.Dot(ap, ab) / ab.sqrMagnitude) : 0.0f;
            return a + (b - a) * t;
        }

        // 点 p から線分 a-b までの水平の距離
        public static float FlatDistanceToSegment(Vector3 p, Vector3 a, Vector3 b)
        {
            return CpuContext.FlatDistance(p, ClosestOnSegment(p, a, b));
        }

        // 2つの線分の水平の距離(交わっていれば 0)
        public static float FlatSegmentDistance(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            if (FlatIntersect(a, b, c, d)) return 0.0f;
            return Mathf.Min(
                Mathf.Min(FlatDistanceToSegment(a, c, d), FlatDistanceToSegment(b, c, d)),
                Mathf.Min(FlatDistanceToSegment(c, a, b), FlatDistanceToSegment(d, a, b)));
        }

        private static bool FlatIntersect(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            float d1 = Cross(c, d, a);
            float d2 = Cross(c, d, b);
            float d3 = Cross(a, b, c);
            float d4 = Cross(a, b, d);
            return ((d1 > 0.0f && d2 < 0.0f) || (d1 < 0.0f && d2 > 0.0f))
                && ((d3 > 0.0f && d4 < 0.0f) || (d3 < 0.0f && d4 > 0.0f));
        }

        // 線 o→e に対して p が左右どちらにあるか(水平)
        private static float Cross(Vector3 o, Vector3 e, Vector3 p)
        {
            return (e.x - o.x) * (p.z - o.z) - (e.z - o.z) * (p.x - o.x);
        }
    }
}
