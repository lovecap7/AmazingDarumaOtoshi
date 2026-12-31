using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // ステージセレクトで選べるステージの、ギミックの見た目をステージに合わせて作り込む(共通ギミック編)
    //  ・変えるのは見た目だけ。当たり判定・スクリプトの数値・動きには触らない(せり上がり塀は対象外)
    //  ・共通のプレハブは変えず、シーン(AllStages)に置いてある物だけを変える。ほかのステージの見た目は変わらない
    //  ・足した見た目は、ギミックの下の「GimmickLook」にまとめる。元の見た目は描画だけを切って残す
    //  ・何度実行しても同じ結果になる。ステージや背景を作り直したあとは、もう一度メニューから実行する
    //  ・メッシュは Meshes/<id>_GimmickLook.asset、テクスチャとマテリアルは Backdrops の Stage_Gim_〜
    // 専用ギミック(ビリヤードなど)は StageBuilder.GimmickLooks.Tables.cs、プレビュー用の文字は StageBuilder.PreviewText.cs
    public static partial class StageBuilder
    {
        const string kGimmickLookName = "GimmickLook";

        [MenuItem("Nakagawa/Stages/ギミックの見た目を整える(セレクトの全ステージ)")]
        public static void DressAllGimmickLooks()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("再生中は実行できません"); return; }
            var done = new List<string>();
            foreach (var root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (root.TryGetComponent<StageEntry>(out var entry) && DressGimmickLook(entry)) done.Add(root.name);
            }
            if (done.Count == 0) Debug.LogError("[StageBuilder] 対象のステージが開いているシーンにありません(AllStages を開いてください)");
            else Debug.Log($"[StageBuilder] ギミックの見た目を整えました: {string.Join(", ", done)}。シーンを保存してください");
        }

        // entry のギミックの見た目を整える。対象のステージでなければ false
        static bool DressGimmickLook(StageEntry entry)
        {
            Action<LookKit> dress;
            switch (entry.name)
            {
                case "DebugStage21": dress = LookHarborGimmicks; break;
                case "DebugStage22": dress = LookSchoolyardGimmicks; break;
                case "Stage18": dress = LookMonjaGimmicks; break;
                case "Stage19": dress = LookBilliardGimmicks; break;
                case "Stage20": dress = LookRouletteGimmicks; break;
                case "Stage21": dress = LookIceGimmicks; break;
                case "Stage22": dress = LookMahjongGimmicks; break;
                case "Stage23": dress = null; break;
                case "Stage24": dress = LookSandbagGimmicks; break;
                case "Stage25": dress = LookInkGimmicks; break;
                case "Stage26": dress = LookHanabiGimmicks; break;
                default: return false;
            }
            if (dress != null)
            {
                var kit = new LookKit(entry);
                dress(kit);
                kit.Save();
            }
            DressGimmickEffects(entry);
            // セレクト画面のプレビューでは文字の部品が消えるので、代わりの絵を用意する
            BuildPreviewTexts(entry);
            EditorSceneManager.MarkSceneDirty(entry.gameObject.scene);
            return true;
        }

        //========================================
        // 部品を作る道具
        //========================================

        // 1ステージ分の見た目の部品。大きさはすべて m(ギミックの拡大率は打ち消す)
        sealed class LookKit
        {
            public readonly StageEntry Entry;
            readonly MeshAssetStore m_store;
            readonly Dictionary<string, Mesh> m_meshes = new Dictionary<string, Mesh>();

            public LookKit(StageEntry entry)
            {
                Entry = entry;
                m_store = new MeshAssetStore($"{kMeshDir}/{entry.name}_GimmickLook.asset");
            }

            public void Save() => m_store.Save();

            public Transform Root => Entry.transform;

            // 同じ名前のメッシュは1つだけ作って使い回す
            public Mesh Mesh(string name, Func<Mesh> build)
            {
                if (m_meshes.TryGetValue(name, out var mesh)) return mesh;
                mesh = build();
                mesh.name = "Look_" + name;
                mesh.RecalculateBounds();
                mesh.RecalculateTangents();
                m_store.Add(mesh);
                return m_meshes[name] = mesh;
            }

            // 前に足した見た目を消して、新しい入れ物を作る。入れ物の中は、親の拡大率によらず m で組める
            public Transform Container(Transform parent)
            {
                var old = parent.Find(kGimmickLookName);
                if (old != null) Object.DestroyImmediate(old.gameObject);
                var t = new GameObject(kGimmickLookName).transform;
                t.SetParent(parent, false);
                Vector3 s = parent.lossyScale;
                t.localScale = new Vector3(1.0f / s.x, 1.0f / s.y, 1.0f / s.z);
                return t;
            }

            public MeshRenderer Part(Transform parent, string name, Mesh mesh, Material mat, Vector3 pos = default, Quaternion? rot = null)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.transform.localPosition = pos;
                go.transform.localRotation = rot ?? Quaternion.identity;
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                return r;
            }

            // 元の見た目の描画を切る(物は残す)
            public void Hide(Transform root, params string[] names)
            {
                foreach (var r in root.GetComponentsInChildren<MeshRenderer>(true))
                {
                    if (Array.IndexOf(names, r.name) < 0 || IsLookPart(r.transform)) continue;
                    r.enabled = false;
                    Record(r);
                }
            }

            // スクリプトが色や大きさを変える物(参照されている Renderer)は、その物のメッシュとマテリアルだけを差し替える
            // mesh は origin(ギミックの足元)からの m で作った形。拡大率の分は、ここで割っておく
            public void Swap(Renderer target, Transform origin, string name, Func<Mesh> build, Material mat)
            {
                Matrix4x4 m = target.transform.worldToLocalMatrix * Matrix4x4.TRS(origin.position, origin.rotation, Vector3.one);
                var filter = target.GetComponent<MeshFilter>();
                filter.sharedMesh = Mesh(name, () =>
                {
                    var mesh = build();
                    Bake(mesh, m);
                    return mesh;
                });
                target.sharedMaterial = mat;
                target.enabled = true;
                Record(filter);
                Record(target);
            }
        }

        static bool IsLookPart(Transform t)
        {
            for (; t != null; t = t.parent) if (t.name == kGimmickLookName) return true;
            return false;
        }

        static void Record(Object o)
        {
            EditorUtility.SetDirty(o);
            PrefabUtility.RecordPrefabInstancePropertyModifications(o);
        }

        // 頂点と法線に行列を掛ける
        static void Bake(Mesh mesh, Matrix4x4 m)
        {
            var vertices = mesh.vertices;
            var normals = mesh.normals;
            Matrix4x4 n = m.inverse.transpose;
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = m.MultiplyPoint3x4(vertices[i]);
                normals[i] = n.MultiplyVector(normals[i]).normalized;
            }
            mesh.vertices = vertices;
            mesh.normals = normals;
        }

        // いくつかのメッシュを1つにまとめる
        static Mesh Merge(params (Mesh mesh, Matrix4x4 at)[] parts)
        {
            var list = new List<CombineInstance>();
            int count = 0;
            foreach (var (mesh, at) in parts)
            {
                list.Add(new CombineInstance { mesh = mesh, transform = at });
                count += mesh.vertexCount;
            }
            var merged = new Mesh();
            if (count > 65000) merged.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            merged.CombineMeshes(list.ToArray(), true, true);
            foreach (var (mesh, _) in parts) if (mesh != null) Object.DestroyImmediate(mesh);
            return merged;
        }

        static Matrix4x4 At(float x, float y, float z) => Matrix4x4.Translate(new Vector3(x, y, z));
        static Matrix4x4 At(Vector3 p, Quaternion r) => Matrix4x4.TRS(p, r, Vector3.one);

        // 回転体。xy は (半径, 高さ) を交互に並べる。下の中心 → 外 → 上の中心の順
        static Mesh Lathe(int segments, params float[] xy)
        {
            var p = new Vector2[xy.Length / 2];
            for (int i = 0; i < p.Length; i++) p[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
            return BackdropBuilder.NewLathe(p, segments);
        }

        // だ円の弧の点(角度は外向きが 0、上が 90)
        static List<Vector2> Arc(float cx, float cy, float rx, float ry, float from, float to, int count)
        {
            var list = new List<Vector2>();
            for (int i = 0; i <= count; i++)
            {
                float a = Mathf.Lerp(from, to, (float)i / count) * Mathf.Deg2Rad;
                list.Add(new Vector2(cx + Mathf.Cos(a) * rx, cy + Mathf.Sin(a) * ry));
            }
            return list;
        }

        static Mesh Torus(float radius, float tube, int segments = 48, int sides = 14)
            => BackdropBuilder.NewLathe(Arc(radius, 0, tube, tube, -180, 180, sides).ToArray(), segments);

        static Mesh Ball(float rx, float ry, int segments = 28, int rings = 14)
            => BackdropBuilder.NewLathe(Arc(0, 0, rx, ry, -90, 90, rings).ToArray(), segments);

        // 点の列に沿った管(向きは隣の点から引き継ぐので、縦の線でもねじれない)。端は丸く閉じる
        static Mesh Tube(List<Vector3> path, float radius, int sides, bool closed = false)
        {
            var points = new List<Vector3>(path);
            if (closed) points.Add(path[0]);
            int n = points.Count;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();
            Vector3 side = Vector3.zero;
            float length = 0.0f;
            for (int i = 0; i < n; i++)
            {
                Vector3 before = i > 0 ? points[i - 1] : closed ? points[n - 2] : points[0];
                Vector3 after = i < n - 1 ? points[i + 1] : closed ? points[1] : points[n - 1];
                Vector3 t = (after - before).normalized;
                if (i == 0) side = Vector3.Cross(Mathf.Abs(t.y) > 0.9f ? Vector3.right : Vector3.up, t).normalized;
                else side = Vector3.ProjectOnPlane(side, t).normalized;
                Vector3 up = Vector3.Cross(t, side);
                if (i > 0) length += Vector3.Distance(points[i], points[i - 1]);
                for (int j = 0; j <= sides; j++)
                {
                    float a = j * Mathf.PI * 2 / sides;
                    Vector3 normal = side * Mathf.Cos(a) + up * Mathf.Sin(a);
                    verts.Add(points[i] + normal * radius);
                    normals.Add(normal);
                    uvs.Add(new Vector2((float)j / sides, length));
                }
            }
            int ring = sides + 1;
            for (int i = 0; i < n - 1; i++)
            {
                for (int j = 0; j < sides; j++)
                {
                    int a = i * ring + j, b = a + ring;
                    tris.AddRange(new[] { a, a + 1, b, a + 1, b + 1, b });
                }
            }
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetUVs(0, uvs);
            mesh.SetTriangles(tris, 0);
            if (closed) return mesh;
            return Merge((mesh, Matrix4x4.identity), (Ball(radius, radius, sides, 6), Matrix4x4.Translate(points[0])), (Ball(radius, radius, sides, 6), Matrix4x4.Translate(points[n - 1])));
        }

        static Mesh Box(float x, float y, float z, float radius) => BackdropBuilder.NewRoundedBox(new Vector3(x, y, z), radius, 3, 1.0f);

        // 真上から絵を貼る(半径 radius が絵の端)。mirror: 裏返しに貼る(回る向きが逆の台用)
        static Mesh TopUv(Mesh mesh, float radius, bool mirror = false)
        {
            var vertices = mesh.vertices;
            var uvs = new Vector2[vertices.Length];
            for (int i = 0; i < vertices.Length; i++)
            {
                float u = vertices[i].x / (radius * 2) + 0.5f;
                uvs[i] = new Vector2(mirror ? 1 - u : u, vertices[i].z / (radius * 2) + 0.5f);
            }
            mesh.uv = uvs;
            return mesh;
        }

        // 縦の UV を高さ(m)で決める
        static Mesh HeightUv(Mesh mesh, float bottom, float top)
        {
            var vertices = mesh.vertices;
            var uvs = mesh.uv;
            for (int i = 0; i < uvs.Length; i++) uvs[i].y = Mathf.InverseLerp(bottom, top, vertices[i].y);
            mesh.uv = uvs;
            return mesh;
        }

        static Texture2D LookTexture(string name, int size, Func<float, float, Color> pixel, bool repeat = true) => BackdropBuilder.StageTexture("Gim_" + name, size, pixel, repeat);
        static Material LookMaterial(string name, Color tint, float smoothness, float metallic = 0.0f, Texture2D tex = null, Vector2? tiling = null)
            => BackdropBuilder.StageMaterial("Gim_" + name, tint, smoothness, metallic, tex, tiling);

        static float Noise(float u, float v, int period, int seed) => BackdropBuilder.NoiseFbm(u * period, v * period, period, seed);
        // edge の前後 soft の幅で 0 から 1 になる(絵の輪郭をなめらかにする)
        static float Soft(float value, float edge, float soft) => Mathf.SmoothStep(0, 1, (value - edge) / soft + 0.5f);

        // シーンにあるギミック(見えない壁の複製は除く)
        static List<T> GimmicksOf<T>(LookKit kit) where T : Component
        {
            var list = new List<T>();
            foreach (var g in kit.Root.GetComponentsInChildren<T>(true)) if (g.name != "InvWall") list.Add(g);
            return list;
        }

        static T Reference<T>(Object owner, string property) where T : Object => new SerializedObject(owner).FindProperty(property).objectReferenceValue as T;

        static void SetColor(Object owner, params (string property, Color color)[] values)
        {
            var so = new SerializedObject(owner);
            foreach (var (property, color) in values) so.FindProperty(property).colorValue = color;
            so.ApplyModifiedPropertiesWithoutUndo();
            Record(owner);
        }

        // バンパーがはじいたときのエフェクト(粒の見た目・色・数・重さ)をステージに合わせる
        static void SetHitEffect(BumperGimmick bumper, GimmickBurstLook look, Color a, Color b, int count, Vector2 size, float gravity)
        {
            var so = new SerializedObject(bumper);
            var e = so.FindProperty("m_hitEffect");
            e.FindPropertyRelative("Look").intValue = (int)look;
            e.FindPropertyRelative("Additive").boolValue = false;
            e.FindPropertyRelative("ColorA").colorValue = a;
            e.FindPropertyRelative("ColorB").colorValue = b;
            e.FindPropertyRelative("Count").intValue = count;
            e.FindPropertyRelative("Size").vector2Value = size;
            e.FindPropertyRelative("Gravity").floatValue = gravity;
            so.ApplyModifiedPropertiesWithoutUndo();
            Record(bumper);
        }

        // ギミックのエフェクトをステージに合わせる(メッシュやマテリアルは作り直さない)
        [MenuItem("Nakagawa/Stages/ギミックのエフェクトを整える(セレクトの全ステージ)")]
        public static void DressAllGimmickEffects()
        {
            if (EditorApplication.isPlaying) { Debug.LogWarning("再生中は実行できません"); return; }
            var scene = SceneManager.GetActiveScene();
            foreach (var root in scene.GetRootGameObjects())
            {
                if (root.TryGetComponent<StageEntry>(out var entry)) DressGimmickEffects(entry);
            }
            EditorSceneManager.MarkSceneDirty(scene);
            Debug.Log("[StageBuilder] ギミックのエフェクトを整えました。シーンを保存してください");
        }

        static void DressGimmickEffects(StageEntry entry)
        {
            foreach (var bumper in entry.GetComponentsInChildren<BumperGimmick>(true))
            {
                switch (entry.name)
                {
                    // 浮き輪・水ヨーヨー: 水しぶき
                    case "DebugStage21":
                    case "Stage26":
                        SetHitEffect(bumper, GimmickBurstLook.Droplet, new Color(0.86f, 0.94f, 0.97f, 0.95f), new Color(0.62f, 0.78f, 0.86f, 0.9f), 16, new Vector2(0.07f, 0.16f), 1.5f);
                        break;
                    // 焼きもち: もち粉が舞う
                    case "Stage18":
                        SetHitEffect(bumper, GimmickBurstLook.Smoke, new Color(0.98f, 0.96f, 0.91f, 0.8f), new Color(0.92f, 0.87f, 0.77f, 0.7f), 9, new Vector2(0.06f, 0.13f), 0);
                        break;
                }
            }
        }

        //========================================
        // DebugStage21 波打つ防波堤: バンパー = 係船柱に掛けた浮き輪
        //========================================

        static void LookHarborGimmicks(LookKit kit)
        {
            // 白い浮き輪に、くすんだ赤の帯を4本(帯は u の 1/8, 3/8, 5/8, 7/8)
            var ringTex = LookTexture("LifeRing", 512, (u, v) =>
            {
                float band = Mathf.Abs(BackdropBuilder.Fract(u * 4) - 0.5f);
                float n = Noise(u, v, 8, 2101);
                Color white = Color.Lerp(new Color(0.80f, 0.79f, 0.74f), new Color(0.91f, 0.90f, 0.86f), n);
                Color red = Color.Lerp(new Color(0.58f, 0.21f, 0.17f), new Color(0.68f, 0.27f, 0.21f), n);
                Color c = Color.Lerp(red, white, Soft(band, 0.17f, 0.012f));
                // 帯の縫い目
                if (Mathf.Abs(band - 0.195f) < 0.006f && BackdropBuilder.Fract(v * 34) < 0.6f) c *= 0.72f;
                return c;
            });
            var ring = LookMaterial("LifeRing", Color.white, 0.45f, 0, ringTex);
            var rope = LookMaterial("HarborRope", new Color(0.62f, 0.55f, 0.42f), 0.1f);
            var iron = LookMaterial("BollardIron", new Color(0.23f, 0.25f, 0.28f), 0.5f, 0.35f);
            var cap = LookMaterial("BollardCap", new Color(0.78f, 0.76f, 0.70f), 0.4f);

            foreach (var bumper in GimmicksOf<BumperGimmick>(kit))
            {
                var visual = Reference<Transform>(bumper, "m_visual");
                var disc = Reference<Renderer>(bumper, "m_renderer");
                kit.Hide(visual, "Ring", "Top");
                kit.Swap(disc, bumper.transform, "LifeRing", () => Merge((BackdropBuilder.NewLathe(Arc(0.64f, 0.31f, 0.31f, 0.29f, -180, 180, 20).ToArray(), 72), Matrix4x4.identity)), ring);
                // はじいた瞬間は、白い浮き輪でも分かるよう少し明るくする
                SetColor(bumper, ("m_flashColor", new Color(1.7f, 1.7f, 1.6f)));

                var look = kit.Container(visual);
                kit.Part(look, "Rope", kit.Mesh("LifeRingRope", () =>
                {
                    var path = new List<Vector3>();
                    for (int i = 0; i < 96; i++)
                    {
                        float a = i * Mathf.PI * 2 / 96, sag = Mathf.Abs(Mathf.Cos(a * 2));
                        float r = 0.955f + sag * 0.06f;
                        path.Add(new Vector3(Mathf.Cos(a) * r, 0.31f - sag * 0.12f, Mathf.Sin(a) * r));
                    }
                    return Tube(path, 0.026f, 8, true);
                }), rope);
                // 係船柱: 台座とボルト、くびれた柱、きのこ形の頭
                kit.Part(look, "Bollard", kit.Mesh("Bollard", () =>
                {
                    var parts = new List<(Mesh, Matrix4x4)>
                    {
                        (Lathe(36, 0, 0.0f, 0.36f, 0.0f, 0.36f, 0.0f, 0.36f, 0.05f, 0.34f, 0.07f, 0.23f, 0.09f, 0.19f, 0.16f, 0.18f, 0.40f, 0.22f, 0.50f, 0.31f, 0.54f, 0.33f, 0.58f, 0.31f, 0.62f), Matrix4x4.identity),
                    };
                    return Merge(parts.ToArray());
                }), iron);
                kit.Part(look, "BollardCap", kit.Mesh("BollardCap", () => Lathe(36, 0.32f, 0.60f, 0.325f, 0.62f, 0.30f, 0.655f, 0.2f, 0.685f, 0, 0.70f)), cap);
            }
        }

        //========================================
        // Stage18 もんじゃの鉄板: バンパー = のりを巻いた焼きもち / 回転台 = お好み焼き / 扇風機 = 店の卓上扇風機
        //========================================

        static void LookMonjaGimmicks(LookKit kit)
        {
            LookMochi(kit);
            LookOkonomiyaki(kit);
            LookDeskFan(kit);
        }

        static void LookMochi(LookKit kit)
        {
            var mochiTex = LookTexture("Mochi", 512, (u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1, r = Mathf.Sqrt(x * x + y * y);
                float n = Noise(u, v, 5, 2111), fine = Noise(u, v, 24, 2112);
                Color c = Color.Lerp(new Color(0.86f, 0.80f, 0.68f), new Color(0.95f, 0.92f, 0.84f), n);
                // ふちと、ところどころの焼き色
                float toast = Mathf.Clamp01((r - 0.62f) * 1.6f) * 0.55f + Mathf.Clamp01((n - 0.52f) * 3.5f) * 0.55f;
                c = Color.Lerp(c, new Color(0.66f, 0.43f, 0.22f), Mathf.Clamp01(toast) * 0.8f);
                // 焼き網の跡
                float net = Mathf.Min(Mathf.Abs(BackdropBuilder.Fract((x + y) * 2.1f) - 0.5f), Mathf.Abs(BackdropBuilder.Fract((x - y) * 2.1f) - 0.5f));
                c = Color.Lerp(new Color(0.42f, 0.25f, 0.13f), c, Mathf.Max(Soft(net, 0.035f, 0.05f), 1 - Mathf.Clamp01(fine * 1.5f)));
                // 巻いたのり
                float nori = 1 - Soft(Mathf.Abs(x), 0.33f + (fine - 0.5f) * 0.02f, 0.012f);
                return Color.Lerp(c, Color.Lerp(new Color(0.07f, 0.10f, 0.07f), new Color(0.14f, 0.18f, 0.12f), fine), nori);
            }, false);
            var mochi = LookMaterial("Mochi", Color.white, 0.42f, 0, mochiTex);
            var crust = LookMaterial("MonjaCrust", new Color(0.60f, 0.41f, 0.21f), 0.35f);

            foreach (var bumper in GimmicksOf<BumperGimmick>(kit))
            {
                var visual = Reference<Transform>(bumper, "m_visual");
                var disc = Reference<Renderer>(bumper, "m_renderer");
                kit.Hide(visual, "Ring", "Top");
                kit.Swap(disc, bumper.transform, "Mochi", () =>
                {
                    var p = new List<Vector2> { new Vector2(0, 0.02f), new Vector2(0.78f, 0.02f) };
                    p.AddRange(Arc(0.62f, 0.29f, 0.35f, 0.27f, -60, 78, 14));
                    p.Add(new Vector2(0.4f, 0.605f));
                    p.Add(new Vector2(0, 0.63f));
                    return TopUv(BackdropBuilder.NewLathe(p.ToArray(), 56), 0.97f);
                }, mochi);
                SetColor(bumper, ("m_flashColor", new Color(1.6f, 1.55f, 1.4f)));

                // もちの下に広がった、もんじゃのおこげ
                var look = kit.Container(visual);
                kit.Part(look, "Crust", kit.Mesh("MonjaCrust", () => Blob(1.06f, 0.10f, 0.035f, 2113)), crust);
            }
        }

        // ふちがでこぼこの、平たい生地
        static Mesh Blob(float radius, float rough, float height, int seed)
        {
            var mesh = Lathe(72, 0, 0, radius, 0, radius, height * 0.6f, radius - 0.04f, height, 0, height);
            var vertices = mesh.vertices;
            for (int i = 0; i < vertices.Length; i++)
            {
                float a = (Mathf.Atan2(vertices[i].z, vertices[i].x) / (Mathf.PI * 2) + 1) % 1.0f;
                float k = 1 + (BackdropBuilder.NoiseFbm(a * 12, 0.5f, 12, seed) - 0.5f) * 2 * rough;
                vertices[i] = new Vector3(vertices[i].x * k, vertices[i].y, vertices[i].z * k);
            }
            mesh.vertices = vertices;
            return mesh;
        }

        // 回転台の円盤に絵を貼る。絵は時計回りの台に合わせて描き、反時計回りの台では裏返す
        static void DressTurntable(LookKit kit, TurntableGimmick table, string name, Material mat)
        {
            kit.Hide(table.transform, "Line1", "Line2");
            var disc = Reference<Transform>(table, "m_disc").GetComponent<Renderer>();
            bool mirror = new SerializedObject(table).FindProperty("m_direction").enumValueIndex != 0;
            float r = table.Radius;
            // 表面の高さはスクリプトの設定(床から 0.02m)のまま
            kit.Swap(disc, table.transform, mirror ? name + "_CCW" : name, () => TopUv(Lathe(96, 0, -0.45f, r, -0.45f, r, -0.45f, r, 0.0f, r - 0.02f, 0.02f, r - 0.02f, 0.02f, 0, 0.02f), r, mirror), mat);
        }

        static void LookOkonomiyaki(LookKit kit)
        {
            var tex = LookTexture("OkonomiyakiDisc", 1024, (u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1, r = Mathf.Sqrt(x * x + y * y);
                float a = Mathf.Atan2(y, x) / (Mathf.PI * 2);
                float n = Noise(u, v, 6, 2121), mid = Noise(u, v, 18, 2122), fine = Noise(u, v, 60, 2123);
                // 生地のふち → ソース
                Color dough = Color.Lerp(new Color(0.50f, 0.32f, 0.16f), new Color(0.74f, 0.55f, 0.31f), mid);
                dough = Color.Lerp(dough, new Color(0.36f, 0.21f, 0.10f), Mathf.Clamp01((r - 0.94f) * 14));
                Color sauce = Color.Lerp(new Color(0.21f, 0.11f, 0.065f), new Color(0.33f, 0.18f, 0.10f), n * 0.6f + mid * 0.4f);
                Color c = Color.Lerp(sauce, dough, Soft(r, 0.86f + (mid - 0.5f) * 0.10f, 0.03f));
                // マヨネーズ: 中心から外へ、回る向きと逆に流れる渦(6本)。回っていることが分かる印
                float arm = BackdropBuilder.Fract(a * 6 - r * 1.15f + (n - 0.5f) * 0.10f) - 0.5f;
                float width = Mathf.Abs(arm) / 6 * Mathf.PI * 2 * r;
                float mayo = (1 - Soft(width, 0.017f + 0.006f * mid, 0.010f)) * Soft(r, 0.09f, 0.03f) * (1 - Soft(r, 0.83f, 0.03f));
                c = Color.Lerp(c, Color.Lerp(new Color(0.80f, 0.73f, 0.54f), new Color(0.88f, 0.83f, 0.67f), fine), mayo);
                // 青のり
                float nori = BackdropBuilder.NoiseHash(Mathf.FloorToInt(u * 230), Mathf.FloorToInt(v * 230), 2124);
                if (nori > 0.975f && r < 0.8f) c = Color.Lerp(c, new Color(0.17f, 0.24f, 0.11f), 0.75f);
                // かつおぶし
                float bonito = Mathf.Abs(Noise(u, v, 26, 2125) - 0.5f);
                if (bonito < 0.006f && Noise(u, v, 9, 2126) > 0.55f && r < 0.75f) c = Color.Lerp(c, new Color(0.60f, 0.42f, 0.30f), 0.7f);
                return c;
            }, false);
            var mat = LookMaterial("OkonomiyakiDisc", Color.white, 0.45f, 0, tex);
            foreach (var table in GimmicksOf<TurntableGimmick>(kit)) DressTurntable(kit, table, "Okonomiyaki", mat);
        }

        static void LookDeskFan(LookKit kit)
        {
            var body = LookMaterial("FanEnamel", new Color(0.80f, 0.77f, 0.67f), 0.6f);
            var trim = LookMaterial("FanTrim", new Color(0.36f, 0.42f, 0.42f), 0.55f);
            var steel = LookMaterial("FanSteel", new Color(0.70f, 0.71f, 0.71f), 0.7f, 0.5f);
            var blade = LookMaterial("FanBlade", new Color(0.52f, 0.63f, 0.66f), 0.7f);
            var front = Quaternion.Euler(90, 0, 0);   // 回転体の上向きを、風の向き(+Z)にする

            foreach (var fan in GimmicksOf<FanGimmick>(kit))
            {
                var t = fan.transform;
                kit.Hide(t, "Base", "Pole", "Head", "Blade0", "Blade1", "Blade2", "Hub");
                var look = kit.Container(t);
                const float kHeadY = 1.15f;

                // 台座・首・モーター
                kit.Part(look, "Body", kit.Mesh("FanBody", () => Merge(
                    (Lathe(40, 0, 0, 0.46f, 0, 0.46f, 0, 0.47f, 0.06f, 0.43f, 0.12f, 0.30f, 0.16f, 0.12f, 0.19f, 0.075f, 0.26f, 0.06f, 0.55f, 0.06f, 0.90f, 0, 0.90f), Matrix4x4.identity),
                    (Lathe(32, 0, -0.30f, 0.10f, -0.29f, 0.18f, -0.24f, 0.21f, -0.14f, 0.21f, -0.02f, 0.17f, 0.03f, 0, 0.03f), At(new Vector3(0, kHeadY, -0.10f), front)),
                    (Box(0.13f, 0.34f, 0.12f, 0.04f), At(0, 0.98f, -0.20f)))), body);
                // 台座のふち・スイッチ・銘板
                kit.Part(look, "Trim", kit.Mesh("FanTrim", () => Merge(
                    (Torus(0.465f, 0.02f, 40, 8), At(0, 0.025f, 0)),
                    (Lathe(16, 0, 0, 0.035f, 0, 0.035f, 0.03f, 0, 0.035f), At(new Vector3(-0.11f, 0.145f, 0.31f), Quaternion.Euler(20, 0, 0))),
                    (Lathe(16, 0, 0, 0.035f, 0, 0.035f, 0.03f, 0, 0.035f), At(new Vector3(0, 0.145f, 0.33f), Quaternion.Euler(20, 0, 0))),
                    (Lathe(16, 0, 0, 0.035f, 0, 0.035f, 0.03f, 0, 0.035f), At(new Vector3(0.11f, 0.145f, 0.31f), Quaternion.Euler(20, 0, 0))),
                    (Lathe(28, 0, 0, 0.13f, 0, 0.13f, 0.02f, 0.10f, 0.04f, 0, 0.045f), At(new Vector3(0, kHeadY, 0.26f), front)))), trim);
                // 羽根のかご(前と後ろ。輪と放射状の針金)
                kit.Part(look, "Cage", kit.Mesh("FanCage", () => FanCage(0.66f, kHeadY)), steel);

                // 羽根(Blades と一緒に回る)
                var blades = Reference<Transform>(fan, "m_blades");
                var spin = kit.Container(blades);
                kit.Part(spin, "Petals", kit.Mesh("FanPetals", () => FanPetals(4, 0.10f, 0.56f)), blade);
                kit.Part(spin, "Hub", kit.Mesh("FanHub", () => Lathe(28, 0, -0.05f, 0.115f, -0.05f, 0.12f, 0.02f, 0.09f, 0.06f, 0, 0.075f)), trim, Vector3.zero, front);
            }
        }

        static Mesh FanCage(float radius, float y)
        {
            var parts = new List<(Mesh, Matrix4x4)>();
            var front = Quaternion.Euler(90, 0, 0);
            Vector3 center = new Vector3(0, y, 0.08f);
            // 前後のかごの深さ(中心ほどふくらむ)
            float Depth(float r) => 0.17f * Mathf.Sqrt(Mathf.Max(0, 1 - r * r / (radius * radius)));
            parts.Add((Torus(radius, 0.028f, 48, 8), At(center, front)));
            foreach (int sign in new[] { 1, -1 })
            {
                foreach (float r in new[] { 0.50f, 0.32f }) parts.Add((Torus(r, 0.010f, 40, 5), At(center + Vector3.forward * (Depth(r) * sign), front)));
                int count = sign > 0 ? 20 : 12;
                for (int i = 0; i < count; i++)
                {
                    float a = i * Mathf.PI * 2 / count;
                    var path = new List<Vector3>();
                    for (int k = 0; k <= 5; k++)
                    {
                        float r = Mathf.Lerp(0.10f, radius, k / 5.0f);
                        path.Add(center + new Vector3(Mathf.Cos(a) * r, Mathf.Sin(a) * r, Depth(r) * sign));
                    }
                    parts.Add((Tube(path, 0.009f, 5), Matrix4x4.identity));
                }
            }
            return Merge(parts.ToArray());
        }

        // 幅の広い花びら形の羽根(+Z が前)。少しひねって、表と裏の両方を描く
        static Mesh FanPetals(int count, float inner, float outer)
        {
            const int kR = 8, kA = 8;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            for (int b = 0; b < count; b++)
            {
                float baseAngle = b * 360.0f / count;
                for (int face = 0; face < 2; face++)
                {
                    int start = verts.Count;
                    for (int i = 0; i <= kR; i++)
                    {
                        float t = (float)i / kR, r = Mathf.Lerp(inner, outer, t);
                        float width = Mathf.Lerp(26, 62, Mathf.Sin(t * Mathf.PI * 0.62f));
                        for (int j = 0; j <= kA; j++)
                        {
                            float s = (float)j / kA - 0.5f;
                            // 角を丸める(外側の端ほど、両端を内側へ下げる)
                            float rr = r - Mathf.Pow(Mathf.Abs(s) * 2, 4) * 0.09f * t;
                            float a = (baseAngle + s * width + t * 14) * Mathf.Deg2Rad;
                            verts.Add(new Vector3(Mathf.Cos(a) * rr, Mathf.Sin(a) * rr, s * 0.13f * Mathf.Lerp(1.0f, 0.75f, t)));
                        }
                    }
                    for (int i = 0; i < kR; i++)
                    {
                        for (int j = 0; j < kA; j++)
                        {
                            int p = start + i * (kA + 1) + j, q = p + kA + 1;
                            if (face == 0) tris.AddRange(new[] { p, p + 1, q, p + 1, q + 1, q });
                            else tris.AddRange(new[] { p, q, p + 1, p + 1, q, q + 1 });
                        }
                    }
                }
            }
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, new Vector2[verts.Count]);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        //========================================
        // DebugStage22 加速サーキット: 回転台 = 回る遊具の床 / 加速床 = ゴムのマット
        //========================================

        static void LookSchoolyardGimmicks(LookKit kit)
        {
            var tex = LookTexture("PlayDisc", 1024, (u, v) =>
            {
                float x = u * 2 - 1, y = v * 2 - 1, r = Mathf.Sqrt(x * x + y * y);
                float a = BackdropBuilder.Fract(Mathf.Atan2(y, x) / (Mathf.PI * 2) + 1);
                float n = Noise(u, v, 6, 2201), fine = Noise(u, v, 48, 2202);
                Color cream = new Color(0.74f, 0.70f, 0.60f), slate = new Color(0.42f, 0.49f, 0.53f), steel = new Color(0.50f, 0.51f, 0.52f);
                // 8枚の床板。くすんだクリーム色と灰青を交互に塗る
                float sector = a * 8;
                bool even = Mathf.FloorToInt(sector) % 2 == 0;
                Color c = even ? cream : slate;
                float seam = Mathf.Min(BackdropBuilder.Fract(sector), 1 - BackdropBuilder.Fract(sector)) / 8 * Mathf.PI * 2 * r;
                // 回る向き(時計回り)を示す、弓なりの矢羽根。床板ごとに1つ
                float mid = (BackdropBuilder.Fract(sector) - 0.5f) / 8 * Mathf.PI * 2 * 0.62f;
                float along = -mid, across = r - 0.62f;
                float chevron = Mathf.Abs(along - 0.06f + Mathf.Abs(across) * 0.75f);
                float mark = (1 - Soft(chevron, 0.032f, 0.010f)) * (1 - Soft(Mathf.Abs(across), 0.135f, 0.010f));
                c = Color.Lerp(c, even ? slate : cream, mark * 0.85f);
                // 塗装のはげ
                float worn = Mathf.Clamp01((Noise(u, v, 14, 2203) - 0.60f) * 6) * Mathf.Clamp01((fine - 0.35f) * 4);
                c = Color.Lerp(c, steel, worn * 0.55f);
                c *= 0.92f + n * 0.14f;
                c = Color.Lerp(new Color(0.20f, 0.21f, 0.22f), c, Soft(seam, 0.0055f, 0.005f));
                // 鉄の輪(ふち・内側)と中央のふた
                float rim = Mathf.Max(Soft(r, 0.945f, 0.006f), 1 - Soft(r, 0.17f, 0.006f));
                c = Color.Lerp(c, steel * (0.88f + fine * 0.22f), rim);
                foreach (float line in new[] { 0.945f, 0.17f, 0.12f }) c = Color.Lerp(new Color(0.22f, 0.23f, 0.24f), c, Soft(Mathf.Abs(r - line), 0.004f, 0.004f));
                // ふちのボルト
                float bolt = (BackdropBuilder.Fract(a * 32) - 0.5f) / 32 * Mathf.PI * 2 * 0.972f;
                float bd = Mathf.Sqrt(bolt * bolt + (r - 0.972f) * (r - 0.972f));
                c = Color.Lerp(new Color(0.30f, 0.31f, 0.32f), c, Soft(bd, 0.009f, 0.004f));
                return c;
            }, false);
            var disc = LookMaterial("PlayDisc", Color.white, 0.38f, 0.1f, tex);
            foreach (var table in GimmicksOf<TurntableGimmick>(kit)) DressTurntable(kit, table, "PlayDisc", disc);

            LookSpeedMats(kit);
        }

        // 加速床: 黒いゴムの枠に入ったマット。広がるひし形の模様(スクリプトが描く)は残し、色を土になじむ濃さに落とす
        static void LookSpeedMats(LookKit kit)
        {
            Color main = new Color(0.86f, 0.38f, 0.08f), light = new Color(0.98f, 0.62f, 0.22f);
            var baseMat = LookMaterial("SpeedMatBase", main, 0.15f);
            // セレクト画面では模様が動かないので、広がっている途中のひし形を絵にしておく
            var tex = LookTexture("SpeedMatPattern", 512, (u, v) =>
            {
                float d = (Mathf.Abs(u * 2 - 1) + Mathf.Abs(v * 2 - 1)) * 2 + 0.55f;
                float f = BackdropBuilder.Fract(d);
                float edge = Mathf.Min(f, 1 - f) / 0.02f;
                bool odd = Mathf.FloorToInt(d) % 2 == 0;
                return Color.Lerp(Color.Lerp(main, light, 0.5f), odd ? light : main, Mathf.Clamp01(edge));
            }, false);
            var pattern = LookMaterial("SpeedMatPattern", Color.white, 0.15f, 0, tex);
            var rubber = LookMaterial("SpeedMatRubber", new Color(0.17f, 0.165f, 0.16f), 0.3f);
            var line = LookMaterial("SpeedMatLine", new Color(0.82f, 0.80f, 0.75f), 0.2f);

            foreach (var floor in GimmicksOf<SpeedFloorGimmick>(kit))
            {
                if (floor.FloorMode != SpeedFloorGimmick.Mode.Accelerate) continue;
                SetColor(floor, ("m_accelerateColor", main), ("m_patternColorA", light), ("m_patternColorB", main));
                Vector2 size = new SerializedObject(floor).FindProperty("m_size").vector2Value;
                var baseRenderer = Reference<Renderer>(floor, "m_base");
                baseRenderer.sharedMaterial = baseMat;
                Record(baseRenderer);
                floor.ApplyShape();
                // 加速床では、上下に動く輪は再生中に使わない
                kit.Hide(floor.transform, "Ring0", "Ring1", "Ring2");

                var look = kit.Container(floor.transform);
                kit.Part(look, "Pattern", kit.Mesh("SpeedMatPattern", () => FlatQuad(size.x, size.y)), pattern, new Vector3(0, 0.015f, 0)).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                kit.Part(look, "Frame", kit.Mesh("SpeedMatFrame", () => MatFrame(size.x, size.y, 0.20f, 0.10f, 0.035f)), rubber);
                kit.Part(look, "Line", kit.Mesh("SpeedMatLine", () => MatFrame(size.x + 0.16f, size.y + 0.16f, 0.045f, 0.012f, 0.004f)), line, new Vector3(0, 0.047f, 0));
            }
        }

        // 上向きの平らな四角
        static Mesh FlatQuad(float x, float z)
        {
            var mesh = new Mesh
            {
                vertices = new[] { new Vector3(-x, 0, -z) * 0.5f, new Vector3(-x, 0, z) * 0.5f, new Vector3(x, 0, z) * 0.5f, new Vector3(x, 0, -z) * 0.5f },
                normals = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up },
                uv = new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) },
                triangles = new[] { 0, 1, 2, 0, 2, 3 },
            };
            return mesh;
        }

        // 四角い枠(内側 x × z、幅 width、高さ height の半分は床に埋まる)
        static Mesh MatFrame(float x, float z, float width, float height, float radius)
        {
            float px = x * 0.5f + width * 0.5f, pz = z * 0.5f + width * 0.5f;
            return Merge(
                (Box(x + width * 2, height, width, radius), At(0, 0, pz)), (Box(x + width * 2, height, width, radius), At(0, 0, -pz)),
                (Box(width, height - 0.002f, z, radius), At(px, 0, 0)), (Box(width, height - 0.002f, z, radius), At(-px, 0, 0)));
        }
    }
}
