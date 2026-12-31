using System;
using UnityEngine;

namespace Nakagawa
{
    // 一回だけ噴き出す粒子の形
    public enum GimmickBurstShape
    {
        // 全方向に飛び散る
        Sphere,
        // 上半分に飛び散る
        Hemisphere,
        // 床に平らな円の縁から外へ広がる
        Ring,
        // 床に平らな四角の辺から出る(大きさは ShapeSize の X・Z)
        BoxEdge,
        // 向き(Play に渡す向きの前方)へ円錐状に飛ぶ
        Cone,
    }

    // ギミックの効果が発動したときに一回だけ出すエフェクトの設定(インスペクターから編集する)
    //  ・粒子の噴き出し + 床に広がる衝撃波の輪(任意)
    //  ・粒の見た目は Look。見た目に合わせて、閃光・土煙・破片なども重なる(GimmickFx)
    [Serializable]
    public class GimmickBurstSettings
    {
        public bool Enabled = true;
        // 粒の見た目(Auto なら Additive と Stretch から決める)
        public GimmickBurstLook Look = GimmickBurstLook.Auto;
        // 未設定なら演出用のマテリアル(Look に合わせた物)。設定すると Look は使わない
        public Material Material;
        public bool Additive = true;
        public Color ColorA = Color.white;
        public Color ColorB = Color.white;
        [Min(0)] public int Count = 16;
        public Vector2 Speed = new Vector2(1.0f, 3.0f);
        public Vector2 Size = new Vector2(0.08f, 0.2f);
        public Vector2 Lifetime = new Vector2(0.3f, 0.6f);
        // 負なら上へ昇る
        public float Gravity = 0.0f;
        public GimmickBurstShape Shape = GimmickBurstShape.Sphere;
        // 形の大きさ(球・円・円錐は X が半径。四角は X・Z が辺の長さ)
        public Vector3 ShapeSize = new Vector3(0.3f, 0.0f, 0.3f);
        [Range(0.0f, 90.0f)] public float ConeAngle = 25.0f;
        // 進む向きに引き伸ばす(勢いの線に見せる)
        public bool Stretch = false;

        [Header("衝撃波の輪")]
        public bool Shockwave = false;
        public Color ShockwaveColor = Color.white;
        public float ShockwaveRadius = 1.5f;
        public float ShockwaveTime = 0.3f;

        // 大きさなどをその場で合わせて使うための複製
        public GimmickBurstSettings Clone() => (GimmickBurstSettings)MemberwiseClone();
    }

    public static class GimmickBurst
    {
        // position に一回だけエフェクトを出す(終わったら自動で消える)
        // rotation: 円錐の向き・四角の向き。scale: 形の大きさ・速さ・衝撃波の半径に掛ける倍率
        // tint: 色に掛ける色(ワープゲートのグループの色など。null なら設定の色のまま)
        public static void Play(GimmickBurstSettings s, Vector3 position, Quaternion rotation, float scale = 1.0f, Color? tint = null)
        {
            if (s == null || !s.Enabled) return;
            // ネット対戦用(suehara): クライアントで二重に出さない / ホストで出したものをクライアントにも送る(GimmickNet)
            if (GimmickNet.Muted) return;
            if (GimmickNet.Relaying) GimmickNet.BurstSent?.Invoke(s, position, rotation, scale, tint);
            Color k = tint ?? Color.white;
            var look = s.Material != null ? GimmickBurstLook.Plain : GimmickFx.Resolve(s.Look, s.Additive, s.Stretch);
            if (s.Count > 0) PlayParticles(s, look, position, rotation, scale, k);
            if (s.Shockwave) GimmickShockwave.Create(position, s.ShockwaveColor * k, s.ShockwaveRadius * scale, s.ShockwaveTime, look == GimmickBurstLook.Plain);
        }

        public static void Play(GimmickBurstSettings s, Vector3 position, float scale = 1.0f)
        {
            Play(s, position, Quaternion.identity, scale);
        }

        static void PlayParticles(GimmickBurstSettings s, GimmickBurstLook look, Vector3 position, Quaternion rotation, float scale, Color tint)
        {
            var go = new GameObject("GimmickBurst");
            go.transform.position = position;
            float life = AddSystem(go, s, look, rotation, scale, tint);
            if (look != GimmickBurstLook.Plain) life = Mathf.Max(life, AddLayers(go.transform, s, look, rotation, scale, tint));
            foreach (var ps in go.GetComponentsInChildren<ParticleSystem>()) ps.Play(false);
            if (Application.isPlaying) UnityEngine.Object.Destroy(go, life + 0.3f);
        }

        // 主役の粒のほかに重ねる物。数は少なく、大きな発動(衝撃波のある設定)ほど厚くする
        static float AddLayers(Transform root, GimmickBurstSettings s, GimmickBurstLook look, Quaternion rotation, float scale, Color tint)
        {
            float life = 0.0f;
            float reach = s.ShockwaveRadius * scale;
            bool bright = look == GimmickBurstLook.Spark || look == GimmickBurstLook.Glow;

            // 中心の一瞬の閃光
            if (s.Shockwave && bright)
            {
                var flash = NewLayer(root, "Flash");
                var main = flash.main;
                float size = Mathf.Clamp(reach * 1.15f, 0.6f, 4.0f);
                main.startLifetime = 0.16f;
                main.startSpeed = 0.0f;
                main.startSize = size;
                main.startColor = GimmickPalette.WithAlpha(s.ShockwaveColor * tint, 0.5f);
                main.maxParticles = 1;
                var emission = flash.emission;
                emission.rateOverTime = 0.0f;
                emission.SetBursts(new[] { new ParticleSystem.Burst(0.0f, (short)1) });
                var shape = flash.shape;
                shape.enabled = false;
                var fade = flash.colorOverLifetime;
                fade.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0.0f), new GradientColorKey(Color.white, 1.0f) },
                    new[] { new GradientAlphaKey(1.0f, 0.0f), new GradientAlphaKey(0.0f, 1.0f) });
                fade.color = g;
                // 床で切れて見えないよう、床と平行に寝かせる
                var renderer = flash.GetComponent<ParticleSystemRenderer>();
                renderer.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
                renderer.sharedMaterial = GimmickFx.GlowMaterial;
                life = 0.16f;
            }

            switch (look)
            {
                // 重い物が落ちた・はじけた煙には、細かい破片を混ぜる
                case GimmickBurstLook.Smoke when s.Shockwave:
                    life = Mathf.Max(life, Extra(root, s, GimmickBurstLook.Debris, s.Count / 2, 0.45f, 1.1f, 0.72f, 1.0f, rotation, scale, tint));
                    break;
                // 崩れた破片には土煙を足す
                case GimmickBurstLook.Debris:
                    life = Mathf.Max(life, Extra(root, s, GimmickBurstLook.Smoke, s.Count / 3, 0.9f, 0.5f, 1.3f, 0.6f, rotation, scale, tint));
                    break;
                // 氷のかけらには、冷気ときらめきを足す
                case GimmickBurstLook.Ice:
                    life = Mathf.Max(life, Extra(root, s, GimmickBurstLook.Smoke, Mathf.Max(3, s.Count / 4), 1.5f, 0.35f, 1.0f, 0.35f, rotation, scale, tint));
                    life = Mathf.Max(life, Extra(root, s, GimmickBurstLook.Glow, s.Count / 3, 0.7f, 0.8f, 1.0f, 0.9f, rotation, scale, tint));
                    break;
            }
            return life;
        }

        // 元の設定から、数・大きさ・速さ・明るさ・不透明度を変えた層を足す
        static float Extra(Transform root, GimmickBurstSettings s, GimmickBurstLook look, int count, float size, float speed, float shade, float alpha,
            Quaternion rotation, float scale, Color tint)
        {
            if (count <= 0) return 0.0f;
            var layer = s.Clone();
            layer.Count = count;
            layer.Size *= size;
            layer.Speed *= speed;
            layer.ColorA = Shade(s.ColorA, shade, alpha);
            layer.ColorB = Shade(s.ColorB, shade, alpha);
            var go = new GameObject(look.ToString());
            go.transform.SetParent(root, false);
            return AddSystem(go, layer, look, rotation, scale, tint);
        }

        static Color Shade(Color c, float shade, float alpha)
        {
            return new Color(Mathf.Min(1.0f, c.r * shade), Mathf.Min(1.0f, c.g * shade), Mathf.Min(1.0f, c.b * shade), c.a * alpha);
        }

        static ParticleSystem NewLayer(Transform root, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            return NewSystem(go);
        }

        static ParticleSystem NewSystem(GameObject go)
        {
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.1f;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            return ps;
        }

        // 設定どおりに噴き出す粒子を go に付ける。粒が消えるまでの時間を返す
        static float AddSystem(GameObject go, GimmickBurstSettings s, GimmickBurstLook look, Quaternion rotation, float scale, Color tint)
        {
            // 半球・円は床に平らに(上向きに)する
            bool flat = s.Shape == GimmickBurstShape.Hemisphere || s.Shape == GimmickBurstShape.Ring;
            go.transform.rotation = flat ? rotation * Quaternion.Euler(-90.0f, 0.0f, 0.0f) : rotation;

            var ps = NewSystem(go);
            var main = ps.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(s.Lifetime.x, s.Lifetime.y);
            main.startSpeed = new ParticleSystem.MinMaxCurve(s.Speed.x * scale, s.Speed.y * scale);
            main.startSize = new ParticleSystem.MinMaxCurve(s.Size.x, s.Size.y);
            main.startColor = look == GimmickBurstLook.Paper
                ? GimmickFx.PaperColors(s.ColorA * tint, s.ColorB * tint)
                : new ParticleSystem.MinMaxGradient(s.ColorA * tint, s.ColorB * tint);
            main.gravityModifier = s.Gravity;
            main.maxParticles = Mathf.Max(1, s.Count);

            var emission = ps.emission;
            emission.rateOverTime = 0.0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0.0f, (short)Mathf.Min(s.Count, short.MaxValue)) });

            var shape = ps.shape;
            shape.radius = Mathf.Max(0.001f, s.ShapeSize.x * scale);
            switch (s.Shape)
            {
                case GimmickBurstShape.Sphere: shape.shapeType = ParticleSystemShapeType.Sphere; break;
                case GimmickBurstShape.Hemisphere: shape.shapeType = ParticleSystemShapeType.Hemisphere; break;
                case GimmickBurstShape.Ring:
                    shape.shapeType = ParticleSystemShapeType.Circle;
                    shape.radiusThickness = 0.0f;
                    break;
                case GimmickBurstShape.BoxEdge:
                    // 箱の粒子は形の前方(Z)へ飛ぶので、前方が上を向くように寝かせる(X・Z の四角の辺から上へ噴き出す)
                    shape.shapeType = ParticleSystemShapeType.BoxEdge;
                    shape.rotation = new Vector3(-90.0f, 0.0f, 0.0f);
                    shape.scale = new Vector3(s.ShapeSize.x * scale, s.ShapeSize.z * scale, Mathf.Max(0.01f, s.ShapeSize.y * scale));
                    shape.randomDirectionAmount = 0.35f;
                    break;
                default:
                    shape.shapeType = ParticleSystemShapeType.Cone;
                    shape.angle = s.ConeAngle;
                    break;
            }

            if (look != GimmickBurstLook.Plain)
            {
                GimmickFx.ApplyLook(ps, look);
                return ps.main.startLifetime.constantMax;
            }

            // 現れてから透明になって消える
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Color.white, 0.0f), new GradientColorKey(Color.white, 1.0f) },
                new[] { new GradientAlphaKey(1.0f, 0.0f), new GradientAlphaKey(0.8f, 0.5f), new GradientAlphaKey(0.0f, 1.0f) });
            col.color = gradient;

            var size = ps.sizeOverLifetime;
            size.enabled = true;
            size.size = new ParticleSystem.MinMaxCurve(1.0f, AnimationCurve.Linear(0.0f, 1.0f, 1.0f, 0.2f));

            var renderer = go.GetComponent<ParticleSystemRenderer>();
            renderer.sharedMaterial = s.Material != null ? s.Material : s.Additive ? EffectMeshes.AdditiveMaterial : EffectMeshes.AlphaMaterial;
            if (s.Stretch)
            {
                renderer.renderMode = ParticleSystemRenderMode.Stretch;
                renderer.velocityScale = 0.08f;
                renderer.lengthScale = 2.0f;
            }
            return s.Lifetime.y;
        }
    }

    // 床に平らに広がって消える光の輪(GimmickBurst の衝撃波)
    //  広がるほど細くなり、内側に尾を引く。plain なら以前からの単純な輪
    public class GimmickShockwave : MonoBehaviour
    {
        const int kSegments = 72;
        const int kRows = 5;
        static int[] s_triangles;

        Renderer m_renderer;
        Color m_color;
        float m_radius;
        float m_duration;
        float m_time;
        // 太さが変わる輪(plain でないとき)
        Mesh m_mesh;
        Vector3[] m_vertices;
        float m_phase;

        public static GimmickShockwave Create(Vector3 position, Color color, float radius, float duration, bool plain = true)
        {
            var go = new GameObject("GimmickShockwave");
            go.transform.position = position + Vector3.up * 0.03f;
            var w = go.AddComponent<GimmickShockwave>();
            w.m_color = color;
            w.m_radius = Mathf.Max(0.05f, radius);
            w.m_duration = Mathf.Max(0.02f, plain ? duration : duration * 1.2f);
            w.m_renderer = EffectMeshes.Create("Ring", go.transform, plain ? EffectMeshes.Ring : w.BuildMesh(), true);
            w.Apply();
            return w;
        }

        private void Update()
        {
            m_time += Time.deltaTime;
            if (m_time >= m_duration)
            {
                Destroy(gameObject);
                return;
            }
            Apply();
        }

        private void OnDestroy()
        {
            if (m_mesh == null) return;
            if (Application.isPlaying) Destroy(m_mesh);
            else DestroyImmediate(m_mesh);
        }

        // 帯の濃さは作るときに決める(向きによって少しむらを付ける)。形は Apply で毎フレーム変える
        private Mesh BuildMesh()
        {
            m_phase = UnityEngine.Random.Range(0.0f, Mathf.PI * 2.0f);
            m_vertices = new Vector3[kRows * kSegments];
            var colors = new Color[m_vertices.Length];
            float[] alphas = { 0.0f, 0.10f, 0.42f, 1.0f, 0.0f };
            for (int r = 0; r < kRows; r++)
            {
                for (int i = 0; i < kSegments; i++)
                {
                    float a = i * Mathf.PI * 2.0f / kSegments;
                    float streak = 0.75f + 0.25f * Mathf.Sin(a * 9.0f + m_phase) * Mathf.Sin(a * 4.0f - m_phase);
                    colors[r * kSegments + i] = new Color(1.0f, 1.0f, 1.0f, alphas[r] * streak);
                }
            }
            s_triangles ??= GimmickFx.BandTriangles(kRows, kSegments);
            m_mesh = new Mesh { name = "GimmickShockwave", hideFlags = HideFlags.DontSave };
            m_mesh.MarkDynamic();
            m_mesh.vertices = m_vertices;
            m_mesh.colors = colors;
            m_mesh.triangles = s_triangles;
            return m_mesh;
        }

        // 素早く広がり、広がるにつれて薄くなる
        private void Apply()
        {
            float t = Mathf.Clamp01(m_time / m_duration);
            float ease = 1.0f - (1.0f - t) * (1.0f - t);
            float r = m_radius * Mathf.Lerp(0.15f, 1.0f, ease);
            if (m_mesh == null)
            {
                m_renderer.transform.localScale = new Vector3(r, 1.0f, r);
                EffectMeshes.SetColor(m_renderer, GimmickPalette.WithAlpha(m_color, m_color.a * (1.0f - t)));
                return;
            }

            // 内側の端 → 外側の端。広がるほど帯が細くなる
            float width = Mathf.Min(r * 0.5f, m_radius * Mathf.Lerp(0.28f, 0.10f, ease));
            float line = Mathf.Min(width * 0.3f, 0.12f);
            for (int row = 0; row < kRows; row++)
            {
                float k = row == 0 ? r - width : row == 1 ? r - width * 0.55f : row == 2 ? r - line : row == 3 ? r - line * 0.45f : r;
                for (int i = 0; i < kSegments; i++)
                {
                    float a = i * Mathf.PI * 2.0f / kSegments;
                    m_vertices[row * kSegments + i] = new Vector3(Mathf.Cos(a) * k, 0.0f, Mathf.Sin(a) * k);
                }
            }
            m_mesh.vertices = m_vertices;
            m_mesh.RecalculateBounds();
            EffectMeshes.SetColor(m_renderer, GimmickPalette.WithAlpha(m_color, m_color.a * (1.0f - t * t)));
        }
    }
}
