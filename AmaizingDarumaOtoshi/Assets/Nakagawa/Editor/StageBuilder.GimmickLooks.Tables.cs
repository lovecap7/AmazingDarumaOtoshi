using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // ギミックの見た目の作り込み(ステージ専用のギミック編)。決まりは StageBuilder.GimmickLooks.cs の先頭
    public static partial class StageBuilder
    {
        // 名前が一致する最初の子孫(足した見た目は除く)
        static Transform FindDeep(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name && !IsLookPart(t)) return t;
            return null;
        }

        static List<Transform> FindAllDeep(Transform root, string name)
        {
            var list = new List<Transform>();
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) if (t.name == name && !IsLookPart(t)) list.Add(t);
            return list;
        }

        //========================================
        // Stage19 ビリヤード台: 玉に番号、手袋と袖
        //========================================

        static void LookBilliardGimmicks(LookKit kit)
        {
            const float kR = 0.9f;
            var white = LookMaterial("BallSpot", new Color(0.93f, 0.92f, 0.88f), 0.85f);
            foreach (var ball in GimmicksOf<BilliardBall>(kit))
            {
                int number = new SerializedObject(ball).FindProperty("m_number").intValue;
                if (number <= 0) continue;
                var visual = Reference<Transform>(ball, "m_visual");
                kit.Hide(visual, "Spot");
                var look = kit.Container(visual);
                foreach (float x in new[] { 90.0f, -90.0f })
                {
                    var rot = Quaternion.Euler(x, 0, 0);
                    Vector3 dir = rot * Vector3.up;
                    kit.Part(look, "NumberSpot", kit.Mesh("BallSpot", () => BackdropBuilder.NewLathe(Arc(0, 0, kR * 1.010f, kR * 1.010f, 67, 90, 8).ToArray(), 40)), white, Vector3.zero, rot);
                    var text = kit.Part(look, "Number", kit.Mesh($"BallNumber_{number}", () => TextMeshOf(number.ToString(), 5.4f, new Color(0.10f, 0.10f, 0.11f), true)), TextFont.material,
                        dir * (kR * 1.016f), Quaternion.LookRotation(-dir, Vector3.up));
                    text.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
            }

            var rig = FindDeep(kit.Root, "CueRig");
            if (rig == null) return;
            var grip = FindDeep(rig, "GripHand");
            var bridge = FindDeep(rig, "BridgeHand");
            LookSleeve(kit, grip, "Arm", "Cuff", null, 0.50f);
            LookSleeve(kit, bridge, "Arm", "Cuff", "Palm", 0.52f);
        }

        // 手袋の甲(縫い目の3本線つき)と、シャツの袖口・上着の袖
        static void LookSleeve(LookKit kit, Transform hand, string armName, string cuffName, string palmName, float radius)
        {
            var arm = FindDeep(hand, armName);
            var cuff = FindDeep(hand, cuffName);
            var cloth = arm.GetComponent<Renderer>().sharedMaterial;
            var shirt = LookMaterial("ShirtCuff", new Color(0.86f, 0.86f, 0.84f), 0.15f);
            var glove = LookMaterial("Glove", new Color(0.90f, 0.90f, 0.88f), 0.2f);
            var button = LookMaterial("CuffButton", new Color(0.72f, 0.58f, 0.30f), 0.65f, 0.6f);
            kit.Hide(hand, armName, cuffName, "Button");
            var look = kit.Container(hand);

            // 腕の円柱の、手に近い側の端を袖口にする
            float half = arm.localScale.y;
            Vector3 up = arm.localRotation * Vector3.up;
            Vector3 a = arm.localPosition - up * half, b = arm.localPosition + up * half;
            Vector3 wrist = a.sqrMagnitude < b.sqrMagnitude ? a : b, axis = (arm.localPosition - wrist).normalized;
            wrist = Vector3.Lerp(wrist, cuff.localPosition, 0.6f);
            var rot = Quaternion.FromToRotation(Vector3.up, axis);
            float len = half * 2, r = radius;
            string size = $"{Mathf.RoundToInt(r * 100)}_{Mathf.RoundToInt(len * 100)}";
            kit.Part(look, "ShirtCuff", kit.Mesh("ShirtCuff_" + size, () => Lathe(36, r * 0.80f, 0.0f, r * 0.98f, 0.0f, r * 1.03f, 0.04f, r * 1.03f, 0.36f, r * 0.9f, 0.42f)), shirt, wrist, rot);
            kit.Part(look, "JacketSleeve", kit.Mesh("JacketSleeve_" + size, () => Lathe(36,
                r * 0.95f, 0.30f, r * 1.12f, 0.28f, r * 1.18f, 0.33f, r * 1.18f, 0.40f, r * 1.14f, 0.9f, r * 1.24f, 1.5f, r * 1.19f, 1.9f, r * 1.32f, 2.6f, r * 1.28f, 3.2f, r * 1.42f, len - 0.15f, r * 1.30f, len, 0, len + 0.02f)), cloth, wrist, rot);
            // 手袋の手首(手のひらから袖口の中まで)
            Vector3 center = palmName != null ? FindDeep(hand, palmName).localPosition : new Vector3(0, -0.1f, 0);
            Vector3 along = wrist + axis * 0.10f - center;
            float reach = along.magnitude;
            kit.Part(look, "GloveWrist", kit.Mesh($"GloveWrist_{size}_{Mathf.RoundToInt(reach * 100)}", () => Lathe(32, 0, 0, r * 0.50f, 0, r * 0.62f, reach * 0.35f, r * 0.70f, reach * 0.70f, r * 0.84f, reach, 0, reach)), glove,
                center, Quaternion.FromToRotation(Vector3.up, along.normalized));
            // 袖のボタン(上を向いた側に3つ)
            Vector3 side = Vector3.ProjectOnPlane(Vector3.up, axis);
            side = side.sqrMagnitude > 0.01f ? side.normalized : Vector3.ProjectOnPlane(Vector3.forward, axis).normalized;
            for (int i = 0; i < 3; i++)
            {
                kit.Part(look, "Button", kit.Mesh("CuffButton", () => Lathe(16, 0, 0, 0.075f, 0, 0.075f, 0.025f, 0.05f, 0.04f, 0, 0.035f)), button,
                    wrist + axis * (0.52f + i * 0.22f) + side * (r * 1.17f), Quaternion.FromToRotation(Vector3.up, side));
            }

            if (palmName == null) return;
            var palm = FindDeep(hand, palmName);
            kit.Hide(hand, palmName);
            Vector3 s = palm.localScale;
            string palmKey = $"{Mathf.RoundToInt(s.x * 100)}_{Mathf.RoundToInt(s.z * 100)}";
            kit.Part(look, "Palm", kit.Mesh("GlovePalm_" + palmKey, () =>
            {
                var parts = new List<(Mesh, Matrix4x4)> { (Box(s.x * 0.94f, s.y * 0.86f, s.z * 0.90f, Mathf.Min(s.y * 0.40f, 0.28f)), Matrix4x4.identity) };
                // 甲の縫い目
                for (int i = -1; i <= 1; i++)
                {
                    var path = new List<Vector3>();
                    for (int k = 0; k <= 6; k++)
                    {
                        float t = k / 6.0f;
                        path.Add(new Vector3(i * s.x * Mathf.Lerp(0.13f, 0.22f, t), s.y * (0.425f + 0.03f * Mathf.Sin(t * Mathf.PI)), s.z * Mathf.Lerp(-0.22f, 0.28f, t)));
                    }
                    parts.Add((Tube(path, 0.028f, 6), Matrix4x4.identity));
                }
                return Merge(parts.ToArray());
            }), glove, palm.localPosition, palm.localRotation);
        }

        //========================================
        // Stage20 ルーレット盤: 軸と取っ手、電飾の受け金具、ディーラーの手、重り、チップ
        //========================================

        static void LookRouletteGimmicks(LookKit kit)
        {
            var game = FindDeep(kit.Root, "RouletteGame");
            var root = game != null ? game : kit.Root;
            var spindle = FindDeep(kit.Root, "Spindle");
            var vis = spindle.parent;
            var gold = spindle.GetComponent<Renderer>().sharedMaterial;
            var goldDark = FindDeep(vis, "TurretCap").GetComponent<Renderer>().sharedMaterial;
            float r = spindle.localScale.x * 0.5f;

            // 軸: なめらかに削り出した1本の柱と、4本の取っ手
            kit.Hide(vis, "Spindle", "SpindleDome", "TurretPost", "TurretCap", "TurretArm", "TurretKnob");
            var look = kit.Container(vis);
            kit.Part(look, "Spindle", kit.Mesh("RouletteSpindle", () => Lathe(64,
                0, 0, r + 0.10f, 0, r + 0.10f, 0, r + 0.12f, 0.08f, r + 0.06f, 0.16f, r, 0.20f, r, 0.20f, r * 0.97f, 0.62f, r, 0.90f, r, 0.90f, r + 0.04f, 0.96f, r + 0.02f, 1.04f, r * 0.94f, 1.10f,
                r * 0.94f, 1.10f, r * 0.80f, 1.34f, r * 0.58f, 1.55f, r * 0.36f, 1.70f, 0.36f, 1.86f, 0.30f, 2.02f, 0.42f, 2.12f, 0.48f, 2.30f, 0.42f, 2.48f, 0.24f, 2.56f, 0, 2.56f)), gold);
            kit.Part(look, "SpindleCap", kit.Mesh("RouletteSpindleCap", () => Merge(
                (Lathe(40, 0.20f, 2.54f, 0.24f, 2.60f, 0.18f, 2.66f, 0.30f, 2.76f, 0.34f, 2.90f, 0.28f, 3.04f, 0.14f, 3.13f, 0, 3.15f), Matrix4x4.identity),
                (Torus(r * 0.99f, 0.035f, 64, 8), At(0, 0.55f, 0)))), goldDark);
            for (int i = 0; i < 4; i++)
            {
                kit.Part(look, "Handle", kit.Mesh("RouletteHandle", () => Lathe(28, 0.13f, 0.30f, 0.15f, 0.55f, 0.19f, 0.62f, 0.15f, 0.70f, 0.11f, 1.20f, 0.12f, 1.75f, 0.19f, 1.86f, 0.13f, 1.96f, 0.20f, 2.10f, 0.27f, 2.32f, 0.27f, 2.52f, 0.20f, 2.72f, 0.09f, 2.82f, 0, 2.84f)),
                    gold, new Vector3(0, 2.30f, 0), Quaternion.Euler(90, i * 90 + 45, 0));
            }

            // 縁の電飾: 金の受け金具。電球の素の色は電球色にする(再生中の光り方はスクリプトのまま)
            var rim = FindDeep(root, "RimLights");
            var bulbs = new List<Renderer>();
            foreach (var bulb in rim.GetComponentsInChildren<Renderer>(true)) if (!IsLookPart(bulb.transform)) bulbs.Add(bulb);
            var bulbMat = BulbMaterial(bulbs[0].sharedMaterial);
            var rimLook = kit.Container(rim);
            kit.Part(rimLook, "Sockets", kit.Mesh("RouletteSockets", () =>
            {
                var parts = new List<(Mesh, Matrix4x4)>();
                foreach (var bulb in bulbs)
                    parts.Add((Lathe(16, 0.27f, -0.14f, 0.28f, -0.03f, 0.25f, 0.02f, 0.19f, 0.02f, 0.17f, -0.06f), Matrix4x4.Translate(rim.InverseTransformPoint(bulb.transform.position))));
                return Merge(parts.ToArray());
            }), gold);
            foreach (var bulb in bulbs)
            {
                bulb.sharedMaterial = bulbMat;
                Record(bulb);
            }

            var hand = FindDeep(root, "DealerHand");
            LookSleeve(kit, hand, "Sleeve", "Cuff", "Palm", 0.72f);

            LookWeight(kit, FindDeep(root, "WeightTemplate"));
            LookChips(kit, FindDeep(root, "BetChipTemplate"));
        }

        static Material BulbMaterial(Material source)
        {
            const string path = "Assets/Nakagawa/Backdrops/Materials/Stage_Gim_RouletteBulb.mat";
            var mat = Load<Material>(path);
            if (mat == null)
            {
                mat = new Material(source);
                AssetDatabase.CreateAsset(mat, path);
            }
            var warm = new Color(1.0f, 0.80f, 0.45f, 1.0f);
            foreach (string p in new[] { "_BaseColor", "_Color" }) if (mat.HasProperty(p)) mat.SetColor(p, warm);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        static void LookWeight(LookKit kit, Transform weight)
        {
            var iron = LookMaterial("WeightIron", new Color(0.20f, 0.205f, 0.22f), 0.45f, 0.4f);
            var worn = LookMaterial("WeightWorn", new Color(0.42f, 0.42f, 0.43f), 0.55f, 0.55f);
            kit.Hide(weight, "Body", "Top", "HandleL", "HandleR", "HandleTop", "Label");
            var look = kit.Container(weight);
            // 「1t」は取っ手の手前に置く(元の文字は、物の裏にあっても透けて見える)
            kit.Part(look, "Label", kit.Mesh("WeightLabel", () => TextMeshOf("1t", 6.4f, new Color(0.88f, 0.87f, 0.83f), true)), TextFont.material, new Vector3(0, 1.345f, -0.44f), Quaternion.Euler(90, 0, 0))
                .shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            kit.Part(look, "Body", kit.Mesh("WeightBody", () => Lathe(48, 0, 0, 0.90f, 0, 0.98f, 0.03f, 1.0f, 0.10f, 1.0f, 0.24f, 0.95f, 0.30f, 0.95f, 0.30f, 0.93f, 0.95f, 0.93f, 0.95f, 0.98f, 1.01f, 0.98f, 1.16f, 0.92f, 1.26f, 0.80f, 1.31f, 0.80f, 1.31f, 0, 1.33f)), iron);
            kit.Part(look, "Handle", kit.Mesh("WeightHandle", () =>
            {
                var path = new List<Vector3> { new Vector3(-0.46f, 1.28f, 0) };
                for (int i = 0; i <= 10; i++)
                {
                    float a = Mathf.PI * (1 - i / 10.0f);
                    path.Add(new Vector3(Mathf.Cos(a) * 0.46f, 1.56f + Mathf.Sin(a) * 0.36f, 0));
                }
                path.Add(new Vector3(0.46f, 1.28f, 0));
                return Merge((Tube(path, 0.095f, 12), Matrix4x4.identity),
                    (Lathe(20, 0.19f, 0, 0.19f, 0.05f, 0.12f, 0.09f), At(-0.46f, 1.31f, 0)), (Lathe(20, 0.19f, 0, 0.19f, 0.05f, 0.12f, 0.09f), At(0.46f, 1.31f, 0)));
            }), worn);
        }

        static void LookChips(LookKit kit, Transform chips)
        {
            var ivory = LookMaterial("ChipIvory", new Color(0.88f, 0.86f, 0.79f), 0.55f);
            var old = new List<Renderer>();
            foreach (var r in chips.GetComponentsInChildren<Renderer>(true)) if (r.name == "Chip" && !IsLookPart(r.transform)) old.Add(r);
            kit.Hide(chips, "Chip", "Edge");
            var look = kit.Container(chips);
            for (int i = 0; i < old.Count; i++)
            {
                // 積んだときのわずかなずれ
                Vector3 pos = old[i].transform.localPosition + new Vector3(Mathf.Sin(i * 2.3f), 0, Mathf.Cos(i * 1.7f)) * 0.035f;
                var rot = Quaternion.Euler(0, i * 17, 0);
                kit.Part(look, "Chip", kit.Mesh("RouletteChip", () => Lathe(48, 0, -0.115f, 0.96f, -0.115f, 1.0f, -0.08f, 1.0f, 0.08f, 0.96f, 0.115f, 0.80f, 0.115f, 0.80f, 0.115f, 0.78f, 0.10f, 0, 0.10f)), old[i].sharedMaterial, pos, rot);
                kit.Part(look, "Marks", kit.Mesh("RouletteChipMarks", () =>
                {
                    var parts = new List<(Mesh, Matrix4x4)> { (Lathe(40, 0.52f, 0.09f, 0.58f, 0.09f, 0.58f, 0.106f, 0.52f, 0.106f), Matrix4x4.identity) };
                    for (int k = 0; k < 8; k++)
                    {
                        var q = Quaternion.Euler(0, k * 45, 0);
                        parts.Add((Box(0.27f, 0.236f, 0.18f, 0.02f), At(q * new Vector3(0, 0, 0.905f), q)));
                    }
                    return Merge(parts.ToArray());
                }), ivory, pos, rot);
            }
        }

        //========================================
        // Stage21 氷割りゲーム: 氷のふちを、内側へ不ぞろいに広がる霜にする
        //========================================

        static void LookIceGimmicks(LookKit kit)
        {
            foreach (var ice in GimmicksOf<IceFloorGimmick>(kit))
            {
                var tiles = new SerializedObject(ice).FindProperty("m_tiles");
                for (int i = 0; i < tiles.arraySize; i++)
                {
                    var tile = tiles.GetArrayElementAtIndex(i);
                    var edge = tile.FindPropertyRelative("Edge").objectReferenceValue as Renderer;
                    if (edge == null || tile.FindPropertyRelative("Solid").boolValue || tile.FindPropertyRelative("PieceSizes").arraySize != 1) continue;
                    var points = tile.FindPropertyRelative("Points");
                    var poly = new List<Vector2>();
                    for (int k = 0; k < points.arraySize; k++) poly.Add(points.GetArrayElementAtIndex(k).vector2Value);
                    var filter = edge.GetComponent<MeshFilter>();
                    int seed = i;
                    filter.sharedMesh = kit.Mesh($"IceFrost_{i}", () => FrostEdge(poly, seed));
                    Record(filter);
                }
            }
        }

        // 多角形のふちの帯。外側はまっすぐ、内側は霜がはったように不ぞろい
        static Mesh FrostEdge(List<Vector2> poly, int seed)
        {
            const int kSteps = 14;
            const float kHeight = 0.006f;
            Vector2 center = Vector2.zero;
            foreach (var p in poly) center += p / poly.Count;
            var verts = new List<Vector3>();
            var tris = new List<int>();
            int total = poly.Count * kSteps;
            for (int i = 0; i < total; i++)
            {
                Vector2 a = poly[i / kSteps], b = poly[(i / kSteps + 1) % poly.Count];
                Vector2 p = Vector2.Lerp(a, b, (i % kSteps) / (float)kSteps);
                float n = BackdropBuilder.NoiseFbm(i * 24.0f / total, 0.5f, 24, 2300 + seed);
                float fine = BackdropBuilder.NoiseHash(i, seed, 2301);
                float width = 0.035f + Mathf.Pow(Mathf.Clamp01(n * 1.35f - 0.15f), 2) * 0.17f + fine * 0.03f;
                Vector2 q = p + (center - p).normalized * width;
                verts.Add(new Vector3(p.x, kHeight, p.y));
                verts.Add(new Vector3(q.x, kHeight, q.y));
            }
            for (int i = 0; i < total; i++)
            {
                int o0 = i * 2, i0 = o0 + 1, o1 = (i + 1) % total * 2, i1 = o1 + 1;
                AddUp(o0, i0, o1);
                AddUp(o1, i0, i1);
            }
            void AddUp(int x, int y, int z)
            {
                // 上から見て表になる向きにそろえる
                if (Vector3.Cross(verts[y] - verts[x], verts[z] - verts[x]).y > 0) tris.AddRange(new[] { x, y, z });
                else tris.AddRange(new[] { x, z, y });
            }
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetUVs(0, new Vector2[verts.Count]);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateNormals();
            return mesh;
        }

        //========================================
        // Stage22 全自動卓: ふたの縁取りを、角の丸い金属の細い枠にする
        //========================================

        static void LookMahjongGimmicks(LookKit kit)
        {
            var bronze = LookMaterial("MahjongTrim", new Color(0.36f, 0.33f, 0.27f), 0.6f, 0.55f);
            for (int i = 0; i < 4; i++)
            {
                var edge = FindDeep(kit.Root, $"LidEdge{i}");
                if (edge == null) continue;
                Vector3 s = edge.localScale;
                bool alongX = s.x > s.z;
                float length = Mathf.Max(s.x, s.z);
                kit.Swap(edge.GetComponent<Renderer>(), edge, alongX ? "LidTrimX" : "LidTrimZ", () => alongX ? Box(length, 0.05f, 0.13f, 0.022f) : Box(0.13f, 0.05f, length, 0.022f), bronze);
            }
        }

        //========================================
        // Stage24 サンドバッグ: 帯の間がふくらんだ布の袋、革の帯とふた
        //========================================

        static void LookSandbagGimmicks(LookKit kit)
        {
            var tex = LookTexture("SandbagCanvas", 1024, (u, v) =>
            {
                float n = Noise(u, v, 6, 2401), mid = Noise(u, v, 20, 2402);
                // 布目と、手あかの汚れ
                float weave = (Mathf.Sin(u * 1024 * Mathf.PI / 4) + Mathf.Sin(v * 1024 * Mathf.PI / 6)) * 0.012f;
                Color c = Color.Lerp(new Color(0.83f, 0.79f, 0.70f), new Color(0.98f, 0.96f, 0.91f), Mathf.Clamp01(n * 0.9f + 0.15f));
                c *= 0.98f + weave;
                c = Color.Lerp(c, new Color(0.62f, 0.55f, 0.45f), Mathf.Clamp01((mid - 0.60f) * 2.5f) * 0.35f + Mathf.Clamp01(0.10f - v) * 2.5f);
                // 前と後ろに、かすれた的の輪(1周 9.4m、高さ 2.65m)
                float du = (BackdropBuilder.Fract(u * 2) - 0.5f) * 0.5f * 9.42f, dv = (v - 0.52f) * 2.65f;
                float d = Mathf.Sqrt(du * du + dv * dv);
                float ring = Mathf.Max(1 - Soft(Mathf.Abs(d - 0.50f), 0.045f, 0.02f), 1 - Soft(d, 0.14f, 0.02f));
                c = Color.Lerp(c, new Color(0.50f, 0.27f, 0.22f), ring * Mathf.Clamp01(1.25f - mid * 1.1f) * 0.8f);
                // 帯で締めた所から伸びる、縦のしわ
                float band = Mathf.Min(Mathf.Abs(v - 0.264f), Mathf.Abs(v - 0.83f));
                float fold = Mathf.Abs(Noise(u, 0.5f, 36, 2403) - 0.5f) * 2;
                c *= 1 - Mathf.Clamp01(1 - band / (0.07f + 0.12f * Noise(u, 0.2f, 24, 2404))) * Mathf.Clamp01(1 - fold * 3.0f) * 0.32f;
                // 左右の縫い目
                float seam = Mathf.Abs(BackdropBuilder.Fract(u * 2 + 0.5f) - 0.5f) * 0.5f * 9.42f;
                if (seam < 0.012f) c *= 0.55f;
                else if (Mathf.Abs(seam - 0.055f) < 0.010f && BackdropBuilder.Fract(v * 34) < 0.6f) c = new Color(0.52f, 0.42f, 0.32f);
                return c;
            });
            var canvas = LookMaterial("SandbagCanvas", new Color(0.93f, 0.91f, 0.86f), 0.12f, 0, tex);
            var leatherTex = LookTexture("Leather", 256, (u, v) =>
            {
                float n = Noise(u, v, 8, 2411), fine = Noise(u, v, 48, 2412);
                return Color.Lerp(new Color(0.60f, 0.58f, 0.56f), Color.white, Mathf.Clamp01(n * 0.6f + fine * 0.5f));
            });
            var leather = LookMaterial("SandbagLeather", new Color(0.40f, 0.30f, 0.23f), 0.38f, 0, leatherTex, new Vector2(4, 1));
            var metal = LookMaterial("SandbagMetal", new Color(0.62f, 0.61f, 0.58f), 0.65f, 0.6f);

            foreach (var bag in GimmicksOf<SandbagGimmick>(kit))
            {
                var visual = Reference<Transform>(bag, "m_visual");
                var body = FindDeep(visual, "Body").GetComponent<Renderer>();
                float r = new SerializedObject(bag).FindProperty("m_radius").floatValue;
                kit.Hide(visual, "Base", "BandLow", "BandHigh", "Cap");
                kit.Swap(body, bag.transform, "SandbagBody", () =>
                {
                    var p = new List<Vector2> { new Vector2(0, 0.05f), new Vector2(r * 0.94f, 0.05f) };
                    void Bulge(float y0, float y1, float swell)
                    {
                        for (int i = 0; i <= 8; i++) p.Add(new Vector2(r * 0.965f + Mathf.Sin(i * Mathf.PI / 8) * swell, Mathf.Lerp(y0, y1, i / 8.0f)));
                    }
                    Bulge(0.10f, 0.72f, 0.05f);
                    Bulge(0.78f, 2.22f, 0.10f);
                    Bulge(2.28f, 2.58f, 0.03f);
                    p.Add(new Vector2(r * 0.90f, 2.70f));
                    p.Add(new Vector2(r * 0.78f, 2.77f));
                    p.Add(new Vector2(0, 2.80f));
                    return HeightUv(BackdropBuilder.NewLathe(p.ToArray(), 72), 0.05f, 2.70f);
                }, canvas);

                var look = kit.Container(visual);
                kit.Part(look, "Leather", kit.Mesh("SandbagLeather", () => Merge(
                    (Lathe(64, r * 0.90f, 0, r + 0.10f, 0, r + 0.12f, 0.05f, r + 0.10f, 0.13f, r + 0.02f, 0.17f, r * 0.90f, 0.17f), Matrix4x4.identity),
                    (Lathe(64, r * 0.94f, 0.66f, r + 0.005f, 0.66f, r + 0.03f, 0.69f, r + 0.03f, 0.81f, r + 0.005f, 0.84f, r * 0.94f, 0.84f), Matrix4x4.identity),
                    (Lathe(64, r * 0.94f, 2.16f, r + 0.005f, 2.16f, r + 0.03f, 2.19f, r + 0.03f, 2.31f, r + 0.005f, 2.34f, r * 0.94f, 2.34f), Matrix4x4.identity),
                    (Lathe(64, r * 0.76f, 2.74f, r * 0.80f, 2.78f, r * 0.79f, 2.83f, r * 0.74f, 2.86f, 0, 2.87f), Matrix4x4.identity),
                    // ふたの上の、つり金具を留める十字の革
                    (Box(r * 1.25f, 0.04f, 0.30f, 0.015f), At(0, 2.885f, 0)), (Box(0.30f, 0.036f, r * 1.25f, 0.015f), At(0, 2.883f, 0)))), leather);
                kit.Part(look, "Metal", kit.Mesh("SandbagMetal", () =>
                {
                    var parts = new List<(Mesh, Matrix4x4)>
                    {
                        (Torus(0.20f, 0.035f, 28, 10), At(new Vector3(0, 3.02f, 0), Quaternion.Euler(78, 25, 0))),
                        (Lathe(24, 0, 2.90f, 0.13f, 2.90f, 0.13f, 2.93f, 0.08f, 2.96f, 0, 2.96f), Matrix4x4.identity),
                    };
                    for (int i = 0; i < 16; i++)
                    {
                        float a = i * Mathf.PI / 8;
                        parts.Add((Ball(0.035f, 0.022f, 10, 5), At(Mathf.Cos(a) * r * 0.70f, 2.865f, Mathf.Sin(a) * r * 0.70f)));
                    }
                    // 帯のバックル(前後)
                    foreach (float z in new[] { 1.0f, -1.0f }) foreach (float y in new[] { 0.75f, 2.25f })
                    {
                        parts.Add((Box(0.26f, 0.035f, 0.03f, 0.012f), At(0, y + 0.10f, z * (r + 0.04f))));
                        parts.Add((Box(0.26f, 0.035f, 0.03f, 0.012f), At(0, y - 0.10f, z * (r + 0.04f))));
                        parts.Add((Box(0.035f, 0.22f, 0.03f, 0.012f), At(0.125f, y, z * (r + 0.04f))));
                        parts.Add((Box(0.035f, 0.22f, 0.03f, 0.012f), At(-0.125f, y, z * (r + 0.04f))));
                        parts.Add((Box(0.14f, 0.025f, 0.03f, 0.010f), At(0.05f, y, z * (r + 0.045f))));
                    }
                    return Merge(parts.ToArray());
                }), metal);
            }
        }

        //========================================
        // Stage25 書き初め: 下敷きのフェルトに、縫い取りのふち
        //========================================

        static void LookInkGimmicks(LookKit kit)
        {
            var sheet = FindDeep(kit.Root, "Shitajiki");
            if (sheet == null) return;
            var trim = LookMaterial("FeltTrim", new Color(0.13f, 0.15f, 0.21f), 0.08f);
            int n = 0;
            var look = kit.Container(sheet);
            foreach (var felt in FindAllDeep(sheet, "Felt"))
            {
                Vector3 s = felt.localScale;
                // 円は円柱(高さは半分)、四角は箱で作ってある
                bool round = Mathf.Abs(s.y - 0.005f) < 0.001f;
                kit.Part(look, "Trim", kit.Mesh($"FeltTrim_{n++}", () => round
                    ? Lathe(72, s.x * 0.5f - 0.16f, 0.004f, s.x * 0.5f - 0.002f, 0.004f, s.x * 0.5f - 0.002f, 0.010f, s.x * 0.5f - 0.02f, 0.015f, s.x * 0.5f - 0.14f, 0.015f, s.x * 0.5f - 0.16f, 0.010f)
                    : MatFrame(s.x - 0.32f, s.z - 0.32f, 0.158f, 0.030f, 0.010f)), trim, new Vector3(felt.localPosition.x, 0, felt.localPosition.z))
                    .shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        }

        //========================================
        // Stage26 ねずみ花火: 水ヨーヨー、口の開いたブリキのバケツ、ねずみ花火の本体
        //========================================

        static void LookHanabiGimmicks(LookKit kit)
        {
            LookWaterBalloon(kit);
            LookBucket(kit);
            LookFirework(kit);
        }

        static void LookWaterBalloon(LookKit kit)
        {
            var tex = LookTexture("WaterBalloon", 512, (u, v) =>
            {
                float n = Noise(u, v, 6, 2601);
                Color c = Color.Lerp(new Color(0.50f, 0.63f, 0.69f), new Color(0.62f, 0.73f, 0.78f), n);
                // 上から流れる白い渦と、細い線
                float swirl = BackdropBuilder.Fract(u * 5 + Mathf.Sin(v * Mathf.PI) * 0.55f) - 0.5f;
                float lane = Mathf.Abs(swirl);
                c = Color.Lerp(new Color(0.90f, 0.92f, 0.92f), c, Soft(lane, 0.12f + 0.03f * Mathf.Sin(v * 25), 0.025f));
                c = Color.Lerp(new Color(0.33f, 0.44f, 0.52f), c, Soft(Mathf.Abs(lane - 0.24f), 0.018f, 0.018f));
                return c;
            });
            var skin = LookMaterial("WaterBalloon", Color.white, 0.92f, 0, tex);
            var rubber = LookMaterial("WaterBalloonKnot", new Color(0.78f, 0.80f, 0.79f), 0.45f);
            foreach (var bumper in GimmicksOf<BumperGimmick>(kit))
            {
                var visual = Reference<Transform>(bumper, "m_visual");
                kit.Hide(visual, "Ring", "Top");
                kit.Swap(Reference<Renderer>(bumper, "m_renderer"), bumper.transform, "WaterBalloon", () =>
                {
                    // 床に置かれて少しつぶれた球。上はとがって口につながる
                    var p = Arc(0, 0.43f, 1.02f, 0.42f, -90, 74, 22);
                    p.Add(new Vector2(0.13f, 0.875f));
                    p.Add(new Vector2(0.075f, 0.93f));
                    p.Add(new Vector2(0, 0.93f));
                    return BackdropBuilder.NewLathe(p.ToArray(), 56);
                }, skin);
                SetColor(bumper, ("m_flashColor", new Color(1.6f, 1.6f, 1.6f)));
                var look = kit.Container(visual);
                kit.Part(look, "Knot", kit.Mesh("WaterBalloonKnot", () =>
                {
                    // 結び目と、指にかける輪ゴム(風船の上に寝かせる)
                    var loop = new List<Vector3>();
                    for (int i = 0; i < 40; i++)
                    {
                        float a = i * Mathf.PI * 2 / 40;
                        float x = 0.36f + Mathf.Cos(a) * 0.32f, z = Mathf.Sin(a) * 0.24f;
                        float d = Mathf.Sqrt(x * x + z * z) / 1.02f;
                        loop.Add(new Vector3(x, 0.43f + 0.42f * Mathf.Sqrt(Mathf.Max(0, 1 - d * d)) + 0.045f + Mathf.Clamp01(0.25f - x) * 0.35f, z));
                    }
                    return Merge((Torus(0.085f, 0.035f, 20, 8), At(0, 0.93f, 0)), (Lathe(20, 0.05f, 0.93f, 0.06f, 0.98f, 0.13f, 1.04f, 0.10f, 1.045f, 0.03f, 1.0f, 0, 1.0f), Matrix4x4.identity), (Tube(loop, 0.018f, 8, true), Matrix4x4.identity));
                }), rubber);
            }
        }

        static void LookBucket(LookKit kit)
        {
            var tinTex = LookTexture("BucketTin", 512, (u, v) =>
            {
                float n = Noise(u, v, 10, 2611), fine = Noise(u, v, 40, 2612);
                float shade = Mathf.Lerp(0.72f, 1.0f, Mathf.Round(n * 5) / 5 * 0.6f + fine * 0.4f);
                return new Color(shade, shade, shade * 1.01f);
            });
            var tin = LookMaterial("BucketTin", new Color(0.60f, 0.62f, 0.63f), 0.55f, 0.35f, tinTex, new Vector2(3, 1));
            var wire = LookMaterial("BucketWire", new Color(0.40f, 0.41f, 0.42f), 0.6f, 0.5f);
            var water = LookMaterial("BucketWater", new Color(0.13f, 0.19f, 0.23f), 0.96f);
            var grip = LookMaterial("BucketGrip", new Color(0.46f, 0.33f, 0.22f), 0.3f);
            var paper = LookMaterial("SparklerPaper", new Color(0.70f, 0.52f, 0.48f), 0.15f);
            var stick = LookMaterial("SparklerStick", new Color(0.62f, 0.56f, 0.44f), 0.15f);
            var burnt = LookMaterial("SparklerBurnt", new Color(0.12f, 0.11f, 0.11f), 0.1f);

            foreach (var bucket in FindAllDeep(kit.Root, "Bucket"))
            {
                var visual = bucket.Find("Visual");
                if (visual == null) continue;
                Vector3 s = FindDeep(visual, "Body").localScale;
                float r = s.x * 0.5f, h = s.y * 2;
                kit.Hide(visual, "Body", "BandLow", "Rim", "Water", "Handle");
                var look = kit.Container(visual);
                float bottom = r * 0.84f;
                float Side(float y) => Mathf.Lerp(bottom, r, y / h);
                kit.Part(look, "Tin", kit.Mesh("BucketTin", () =>
                {
                    // 底の輪 → 外側(2本の補強の筋) → 丸めた口 → 内側
                    var p = new List<Vector2> { new Vector2(0, 0.03f), new Vector2(bottom - 0.05f, 0.03f), new Vector2(bottom, 0), new Vector2(bottom + 0.03f, 0.02f), new Vector2(Side(0.08f) + 0.01f, 0.09f) };
                    foreach (float y in new[] { h * 0.34f, h * 0.68f })
                    {
                        p.Add(new Vector2(Side(y - 0.05f), y - 0.05f));
                        p.Add(new Vector2(Side(y) + 0.035f, y - 0.015f));
                        p.Add(new Vector2(Side(y) + 0.035f, y + 0.015f));
                        p.Add(new Vector2(Side(y + 0.05f), y + 0.05f));
                    }
                    p.Add(new Vector2(r, h - 0.06f));
                    p.AddRange(Arc(r + 0.01f, h - 0.01f, 0.045f, 0.045f, -50, 215, 10));
                    p.Add(new Vector2(r - 0.05f, h - 0.10f));
                    p.Add(new Vector2(Side(h * 0.4f) - 0.05f, h * 0.4f));
                    return BackdropBuilder.NewLathe(p.ToArray(), 56);
                }), tin);
                float level = h * 0.76f;
                kit.Part(look, "Water", kit.Mesh("BucketWater", () => Lathe(48, Side(level) - 0.04f, level, 0, level)), water);
                kit.Part(look, "Wire", kit.Mesh("BucketHandle", () =>
                {
                    var path = new List<Vector3>();
                    for (int i = 0; i <= 24; i++)
                    {
                        float a = Mathf.PI * i / 24;
                        path.Add(new Vector3(Mathf.Cos(a) * (r + 0.07f), h - 0.10f + Mathf.Sin(a) * r * 0.62f, Mathf.Sin(a) * r * 0.30f));
                    }
                    return Merge((Tube(path, 0.028f, 8), Matrix4x4.identity), (Box(0.05f, 0.20f, 0.22f, 0.02f), At(r + 0.03f, h - 0.13f, 0)), (Box(0.05f, 0.20f, 0.22f, 0.02f), At(-r - 0.03f, h - 0.13f, 0)));
                }), wire);
                kit.Part(look, "Grip", kit.Mesh("BucketGrip", () => Lathe(20, 0, -0.24f, 0.05f, -0.24f, 0.065f, -0.20f, 0.075f, 0, 0.065f, 0.20f, 0.05f, 0.24f, 0, 0.24f)), grip,
                    new Vector3(0, h - 0.10f + r * 0.62f, r * 0.30f), Quaternion.Euler(0, 0, 90));

                // 使い終わった手持ち花火(水に差してある)
                var sticks = new[] { (new Vector3(-0.30f, 0, -0.15f), new Vector3(16, 0, 24)), (new Vector3(-0.10f, 0, -0.30f), new Vector3(-20, 0, 12)), (new Vector3(-0.22f, 0, 0.12f), new Vector3(8, 0, 32)) };
                foreach (var (at, tilt) in sticks)
                {
                    Vector3 pos = new Vector3(at.x * r, level - 0.10f, at.z * r);
                    var rot = Quaternion.Euler(tilt);
                    kit.Part(look, "Stick", kit.Mesh("SparklerStick", () => Lathe(8, 0, 0, 0.018f, 0, 0.018f, 0.50f, 0, 0.50f)), stick, pos, rot);
                    kit.Part(look, "Paper", kit.Mesh("SparklerPaper", () => Lathe(10, 0, 0.46f, 0.035f, 0.46f, 0.042f, 0.52f, 0.042f, 0.86f, 0.03f, 0.88f, 0, 0.88f)), paper, pos, rot);
                    kit.Part(look, "Burnt", kit.Mesh("SparklerBurnt", () => Lathe(8, 0, 0.86f, 0.034f, 0.86f, 0.026f, 0.93f, 0.012f, 0.98f, 0, 0.98f)), burnt, pos, rot);
                }
            }
        }

        // ねずみ花火の本体(火薬を巻いた紙の輪)。ふだんは隠しておき、再生中にスクリプトが火花の輪の中へ付ける
        static void LookFirework(LookKit kit)
        {
            var tex = LookTexture("NezumiPaper", 256, (u, v) =>
            {
                float n = Noise(u, v, 12, 2621);
                float stripe = Mathf.Abs(BackdropBuilder.Fract(u * 14 + v) - 0.5f);
                return Color.Lerp(new Color(0.60f, 0.25f, 0.20f), new Color(0.87f, 0.82f, 0.70f), Soft(stripe, 0.25f, 0.05f)) * (0.9f + n * 0.15f);
            });
            var paper = LookMaterial("NezumiPaper", Color.white, 0.2f, 0, tex);
            foreach (var hanabi in GimmicksOf<NezumiHanabiGimmick>(kit))
            {
                var body = kit.Container(hanabi.transform);
                kit.Part(body, "PaperRing", kit.Mesh("NezumiRing", () =>
                {
                    // 端が少し外へ出た、ひと巻きの筒
                    var path = new List<Vector3>();
                    for (int i = 0; i <= 44; i++)
                    {
                        float a = i / 44.0f * Mathf.PI * 2.15f, r = Mathf.Lerp(0.42f, 0.62f, i / 44.0f);
                        path.Add(new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
                    }
                    var mesh = Tube(path, 0.10f, 10);
                    var uv = mesh.uv;
                    for (int i = 0; i < uv.Length; i++) uv[i] = new Vector2(uv[i].y / 3.6f, uv[i].x);
                    mesh.uv = uv;
                    return mesh;
                }), paper).shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                body.gameObject.SetActive(false);
                var so = new SerializedObject(hanabi);
                so.FindProperty("m_body").objectReferenceValue = body;
                so.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
