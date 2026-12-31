using System;
using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Yurube
{
    // みだるの必殺技「分身三角形」(suehara・お試し)
    // ・発動した場所が「開始点」。発動したときに向いていた方向を軸にする
    // ・開始点から、みだると分身(幽霊。当たり判定なし)が一緒に動き出す。
    //   分身は、みだるの動きの「軸に対して横の成分」を反対にした位置にいる(軸で鏡写し)
    // ・開始点・みだる・分身の三点を結んだ三角形(二等辺三角形)が即死の範囲。発動中は地面にずっと出しておく
    // ・頂点は、開始点から見て自分・分身の位置の ReachScale 倍先まで伸びる(2026-12-31。1.5 倍)
    // ・ダッシュ以外の行動ボタンを押すと、その場で三角形の中の敵が即死する。押さないまま MaxTime 秒たっても発動する
    // ・三角形の頂点は開始点から MaxReach m までしか伸びない(それより遠くへ行っても三角形は大きくならない)
    // ・みだるがやられたら、その場で消える(発動しない)
    // 即死はホストだけ(ネット対戦のクライアントは見た目だけ。発動はホストからの知らせで出す)
    public class MidaruMirrorTriangle : MonoBehaviour
    {
        // 三角形を地面から浮かせる高さ(m)
        const float kGroundHeight = 0.06f;
        const float kLineWidth = 0.14f;
        // 発動したあと、赤く光ってから消えるまでの時間(秒)
        const float kFadeTime = 0.8f;
        static readonly Color kFillColor = new Color(0.2f, 0.95f, 0.45f, 0.22f);
        static readonly Color kLineColor = new Color(0.2f, 0.95f, 0.45f, 0.95f);
        static readonly Color kClosedColor = new Color(1.0f, 0.25f, 0.2f, 1.0f);
        static readonly Color kGhostColor = new Color(0.35f, 1.0f, 0.55f, 0.4f);
        static Material s_material;

        DarumaCharacter m_owner;
        Vector3 m_start;
        Vector3 m_axis;    // 軸(発動したときの向き)
        Vector3 m_side;    // 軸に対して右
        float m_maxReach;
        float m_scale = 1.0f;   // 三角形の大きさの倍率
        float m_maxTime;
        float m_startTime;
        int m_startFrame;
        bool m_netView;    // ネット対戦のクライアント(見た目だけ。自分では発動しない)
        bool m_closed;
        bool m_cancelled;
        float m_endedAt;
        Vector3 m_self;    // 今の三角形の頂点(みだる側)
        Vector3 m_ghost;   // 今の三角形の頂点(分身側)
        Action<int> m_onClosed;

        Mesh m_fillMesh;
        MeshRenderer m_fillRenderer;
        LineRenderer m_line;
        MaterialPropertyBlock m_block;

        // 分身の見た目(みだるの体のメッシュを、分身の位置に半透明で描く)
        struct GhostPart
        {
            public Renderer Source;
            public Mesh Mesh;          // MeshRenderer の形
            public Mesh Baked;         // SkinnedMeshRenderer は毎フレーム焼き直す
            public int SubMeshCount;
        }
        readonly List<GhostPart> m_parts = new List<GhostPart>();
        Material m_ghostMaterial;

        // 三角形を出している最中か(まだ発動していない)
        public bool IsActive => !m_closed && !m_cancelled;
        public float RemainingSeconds => IsActive ? Mathf.Max(0.0f, m_maxTime - (Time.time - m_startTime)) : 0.0f;
        public DarumaCharacter Owner => m_owner;
        public Vector3 StartPoint => m_start;
        public Vector3 Axis => m_axis;
        public float MaxReach => m_maxReach;
        public float ReachScale => m_scale;
        // 即死させた数(テスト用)
        public int KilledCount { get; private set; }
        // CPU 用: 次のフレームで発動する
        public bool CpuConfirm { get; set; }

        // onClosed: ホストで発動したときに呼ぶ(即死させた数)。ネット対戦の知らせを送るのに使う
        public static MidaruMirrorTriangle Begin(DarumaCharacter owner, Vector3 start, Vector3 axis, float maxReach, float scale, float maxTime, bool netView, Action<int> onClosed)
        {
            var go = new GameObject("MidaruMirrorTriangle");
            var t = go.AddComponent<MidaruMirrorTriangle>();
            t.m_owner = owner;
            t.m_start = start;
            axis.y = 0.0f;
            t.m_axis = axis.sqrMagnitude > 0.0001f ? axis.normalized : Vector3.forward;
            t.m_side = Vector3.Cross(Vector3.up, t.m_axis);
            t.m_maxReach = Mathf.Max(1.0f, maxReach);
            t.m_scale = Mathf.Max(0.1f, scale);
            t.m_maxTime = Mathf.Max(0.5f, maxTime);
            t.m_startTime = Time.time;
            t.m_startFrame = Time.frameCount;
            t.m_netView = netView;
            t.m_onClosed = onClosed;
            t.m_self = start;
            t.m_ghost = start;
            t.Build();
            return t;
        }

        void Build()
        {
            if (s_material == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader != null) s_material = new Material(shader);
            }
            m_block = new MaterialPropertyBlock();

            // 塗り(三角形1枚。裏からも見えるように両面)
            var fill = new GameObject("Fill");
            fill.transform.SetParent(transform, false);
            m_fillMesh = new Mesh { name = "MidaruMirrorTriangle" };
            m_fillMesh.MarkDynamic();
            fill.AddComponent<MeshFilter>().sharedMesh = m_fillMesh;
            m_fillRenderer = fill.AddComponent<MeshRenderer>();
            m_fillRenderer.sharedMaterial = s_material;
            m_fillRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_fillRenderer.receiveShadows = false;

            // ふち
            var lineGo = new GameObject("Outline");
            lineGo.transform.SetParent(transform, false);
            lineGo.transform.rotation = Quaternion.Euler(90.0f, 0.0f, 0.0f);
            m_line = lineGo.AddComponent<LineRenderer>();
            m_line.sharedMaterial = s_material;
            m_line.useWorldSpace = true;
            m_line.loop = true;
            m_line.alignment = LineAlignment.TransformZ;
            m_line.widthMultiplier = kLineWidth;
            m_line.numCornerVertices = 2;
            m_line.positionCount = 3;
            m_line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_line.receiveShadows = false;

            BuildGhost();
            UpdateShape();
            Draw(kFillColor, kLineColor, 1.0f);
        }

        // みだるの体のメッシュを集める(積み木・ハンマーの効果などは入れない)
        void BuildGhost()
        {
            if (s_material != null)
            {
                m_ghostMaterial = new Material(s_material);
                m_ghostMaterial.color = kGhostColor;
            }
            if (m_owner == null) return;
            foreach (var r in m_owner.GetComponentsInChildren<Renderer>(true))
            {
                if (r.GetComponentInParent<TumikiBlock>() != null) continue;
                if (r is SkinnedMeshRenderer skinned && skinned.sharedMesh != null)
                {
                    m_parts.Add(new GhostPart { Source = r, Baked = new Mesh(), SubMeshCount = skinned.sharedMesh.subMeshCount });
                }
                else if (r is MeshRenderer)
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf != null && mf.sharedMesh != null)
                        m_parts.Add(new GhostPart { Source = r, Mesh = mf.sharedMesh, SubMeshCount = mf.sharedMesh.subMeshCount });
                }
            }
        }

        void Update()
        {
            if (IsActive)
            {
                if (m_owner == null || !m_owner.CanBeAffected)
                {
                    Cancel();
                }
                else
                {
                    UpdateShape();
                    if (!m_netView)
                    {
                        // 発動ボタンを押したフレームと、カットイン中(時間が止まっている間)は受け付けない
                        bool accept = Time.frameCount != m_startFrame && Time.timeScale > 0.0f;
                        bool pressed = accept && (SpecialInput.WasAnyActionPressedExceptDash(m_owner) || CpuConfirm);
                        if (pressed || Time.time - m_startTime >= m_maxTime) Close();
                    }
                    else if (Time.time - m_startTime >= m_maxTime + 1.0f)
                    {
                        // クライアント: ホストからの知らせが来ないまま時間を過ぎたら、見た目だけ消す
                        Cancel();
                    }
                }
            }

            if (IsActive)
            {
                Draw(kFillColor, kLineColor, 1.0f);
                DrawGhost(1.0f);
                return;
            }

            // 発動したら赤く光り、だんだん消える。途中でやられたら、そのまま消える
            float t = Mathf.Clamp01((Time.time - m_endedAt) / kFadeTime);
            Color fill = m_closed ? new Color(kClosedColor.r, kClosedColor.g, kClosedColor.b, 0.45f) : kFillColor;
            Color line = m_closed ? kClosedColor : kLineColor;
            fill.a *= 1.0f - t;
            line.a *= 1.0f - t;
            Draw(fill, line, m_closed ? 1.0f + 0.8f * (1.0f - t) : 1.0f);
            DrawGhost(1.0f - t);
            if (t >= 1.0f) Destroy(gameObject);
        }

        // みだるの位置から、三角形の2つの頂点(みだる側・分身側)を決める
        void UpdateShape()
        {
            if (m_owner == null) return;
            Vector3 d = m_owner.transform.position - m_start;
            d.y = 0.0f;
            d = Vector3.ClampMagnitude(d * m_scale, m_maxReach);
            float forward = Vector3.Dot(d, m_axis);
            float side = Vector3.Dot(d, m_side);
            m_self = m_start + m_axis * forward + m_side * side;
            m_ghost = m_start + m_axis * forward - m_side * side;
        }

        void Draw(Color fill, Color line, float width)
        {
            float y = m_start.y + kGroundHeight;
            Vector3 a = new Vector3(m_start.x, y, m_start.z);
            Vector3 b = new Vector3(m_self.x, y, m_self.z);
            Vector3 c = new Vector3(m_ghost.x, y, m_ghost.z);

            m_fillMesh.Clear();
            m_fillMesh.vertices = new[] { a, b, c };
            m_fillMesh.colors = new[] { fill, fill, fill };
            m_fillMesh.triangles = new[] { 0, 1, 2, 0, 2, 1 };
            m_fillMesh.RecalculateBounds();

            m_line.SetPosition(0, a);
            m_line.SetPosition(1, b);
            m_line.SetPosition(2, c);
            m_line.startColor = line;
            m_line.endColor = line;
            m_line.widthMultiplier = kLineWidth * width;
        }

        // 分身を描く(みだるの体を、軸で鏡写しにした位置・向きに)
        void DrawGhost(float alpha)
        {
            if (m_owner == null || m_ghostMaterial == null || alpha <= 0.0f) return;
            Transform o = m_owner.transform;
            Vector3 f = o.forward;
            f.y = 0.0f;
            if (f.sqrMagnitude < 0.0001f) f = m_axis;
            Vector3 mirroredForward = m_axis * Vector3.Dot(f, m_axis) - m_side * Vector3.Dot(f, m_side);
            if (mirroredForward.sqrMagnitude < 0.0001f) mirroredForward = m_axis;

            // 三角形が伸びきっても、分身はみだると鏡写しの位置にいる
            Vector3 d = o.position - m_start;
            Vector3 ghostPos = m_start + m_axis * Vector3.Dot(d, m_axis) - m_side * Vector3.Dot(d, m_side) + Vector3.up * d.y;

            Matrix4x4 ownerRoot = Matrix4x4.TRS(o.position, Quaternion.LookRotation(f.normalized, Vector3.up), Vector3.one);
            Matrix4x4 ghostRoot = Matrix4x4.TRS(ghostPos, Quaternion.LookRotation(mirroredForward.normalized, Vector3.up), Vector3.one);
            Matrix4x4 toGhost = ghostRoot * ownerRoot.inverse;

            Color color = kGhostColor;
            color.a *= alpha;
            m_block.SetColor("_Color", color);

            for (int i = 0; i < m_parts.Count; i++)
            {
                var part = m_parts[i];
                if (part.Source == null || !part.Source.enabled || !part.Source.gameObject.activeInHierarchy) continue;
                Mesh mesh;
                Matrix4x4 world;
                if (part.Baked != null)
                {
                    ((SkinnedMeshRenderer)part.Source).BakeMesh(part.Baked, true);
                    mesh = part.Baked;
                    Transform t = part.Source.transform;
                    world = Matrix4x4.TRS(t.position, t.rotation, Vector3.one);
                }
                else
                {
                    mesh = part.Mesh;
                    world = part.Source.transform.localToWorldMatrix;
                }
                for (int s = 0; s < part.SubMeshCount; s++)
                {
                    Graphics.DrawMesh(mesh, toGhost * world, m_ghostMaterial, 0, null, s, m_block, false, false);
                }
            }
        }

        // ホスト: 三角形の中の敵を即死させる
        void Close()
        {
            UpdateShape();
            m_closed = true;
            m_endedAt = Time.time;
            CpuConfirm = false;
            if (!SpecialNet.IsClient) KillInside();
            Debug.Log($"[みだる] 分身三角形：発動（即死 {KilledCount} 人）");
            m_onClosed?.Invoke(KilledCount);
        }

        // ネット対戦のクライアント: ホストで発動した
        public void NetClose()
        {
            if (!IsActive) return;
            UpdateShape();
            m_closed = true;
            m_endedAt = Time.time;
        }

        void Cancel()
        {
            m_cancelled = true;
            m_endedAt = Time.time;
        }

        void KillInside()
        {
            foreach (var c in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
            {
                if (c == null || c == m_owner || !c.CanBeAffected || c.IsInvincible) continue;
                if (m_owner != null && DarumaMatch.AreFriends(m_owner, c)) continue;   // チーム戦: 味方は除く
                if (!Contains(c.transform.position)) continue;
                c.Eliminate(EliminationCause.Other, Vector3.up, c.transform.position);
                // 出した人の撃墜として数える(Fujihara)
                if (c.IsEliminated && m_owner != null) m_owner.OnDealtDamage();
                KilledCount++;
            }
        }

        // 上から見て、三角形の中か(ふちの上も中に数える)
        public bool Contains(Vector3 p)
        {
            float d1 = Side(m_start, m_self, p);
            float d2 = Side(m_self, m_ghost, p);
            float d3 = Side(m_ghost, m_start, p);
            bool hasNeg = d1 < 0.0f || d2 < 0.0f || d3 < 0.0f;
            bool hasPos = d1 > 0.0f || d2 > 0.0f || d3 > 0.0f;
            // 線になってしまっている(まっすぐ動いた)ときは、何も入らない
            if (Mathf.Abs(Side(m_start, m_self, m_ghost)) < 0.01f) return false;
            return !(hasNeg && hasPos);
        }

        static float Side(Vector3 a, Vector3 b, Vector3 p) => (b.x - a.x) * (p.z - a.z) - (p.x - a.x) * (b.z - a.z);

        // CPU 用: 敵を三角形に入れるには、みだるがどこへ行けばよいか(軸の前後・左右どちらにも対応)
        // sideHint: 今みだるがいる側(+1 = 軸の右 / -1 = 左)
        public Vector3 SuggestVertexFor(Vector3 enemy, float sideHint)
        {
            Vector3 d = enemy - m_start;
            d.y = 0.0f;
            float f = Vector3.Dot(d, m_axis);
            float l = Mathf.Abs(Vector3.Dot(d, m_side));
            float sign = Mathf.Abs(f) < 0.5f ? 1.0f : Mathf.Sign(f);
            float fe = Mathf.Max(Mathf.Abs(f), 0.5f);
            // 敵より 1m 先まで伸ばし、横は敵が中に入る幅 + 1m
            float b = fe + 1.0f;
            float a = (l + 1.0f) * b / fe;
            Vector3 v = m_axis * (b * sign) + m_side * (a * (sideHint >= 0.0f ? 1.0f : -1.0f));
            v = Vector3.ClampMagnitude(v, m_maxReach * 0.95f);
            return m_start + v / m_scale;   // 頂点は自分の位置の m_scale 倍先なので、手前でよい
        }

        // 今みだるが軸のどちら側にいるか(+1 = 右 / -1 = 左)
        public float OwnerSide()
        {
            if (m_owner == null) return 1.0f;
            float s = Vector3.Dot(m_owner.transform.position - m_start, m_side);
            return s >= 0.0f ? 1.0f : -1.0f;
        }

        void OnDestroy()
        {
            if (m_fillMesh != null) Destroy(m_fillMesh);
            if (m_ghostMaterial != null) Destroy(m_ghostMaterial);
            foreach (var part in m_parts) if (part.Baked != null) Destroy(part.Baked);
        }
    }
}
