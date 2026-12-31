using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // 箱を並べただけだった背景(Clubroom・Stadium・Ground)を、実際の場所として作り直した背景。元の背景は残してある
    //  ・ClubroomReal: タイトル・メニューの部室(TitleClubRoomDressing)の素材を、試合のカメラに合わせて並べ替えた部室(Stage24)
    // ステージへの反映(背景の差し替えと、床・壁の見た目)は StageBuilder.Looks.cs
    public static partial class BackdropBuilder
    {
        internal const string kClubroomRealId = "ClubroomReal";

        const string kClubroomScene = "Assets/Fujihara/Scene/MenuScene.unity";

        static IEnumerable<BackdropDef> RealizedDefinitions()
        {
            yield return new BackdropDef
            {
                Id = kClubroomRealId,
                Title = "だるま落とし部の部室",
                Description = "タイトル・メニューと同じ、だるま落とし部の部室。ステージは作業台の上に敷いた練習マット。左にロッカーと練習メニューのホワイトボード、右にハンマー掛けとベンチ、奥の窓の外では部員が素振りと走り込みをしている。",
                Build = BuildClubroomReal,
            };
        }

        //========================================
        // 部室(Stage24)
        //========================================

        static void BuildClubroomReal(Ctx c)
        {
            float T = kTableTop;
            var d = new Detail(c);

            // メニューのシーンに置いてある設定(文字・色・部員の頭など)のまま、部室を組み立てさせる
            Transform room, swinger, runner;
            var source = EditorSceneManager.OpenPreviewScene(kClubroomScene);
            try
            {
                TitleClubRoomDressing dressing = null;
                foreach (var go in source.GetRootGameObjects())
                {
                    dressing = go.GetComponentInChildren<TitleClubRoomDressing>(true);
                    if (dressing != null) break;
                }
                if (dressing == null) throw new InvalidOperationException($"{kClubroomScene} に TitleClubRoomDressing がありません");
                room = dressing.BuildRoomForBackdrop(out swinger, out runner);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(source);
            }
            room.SetParent(c.Root, false);
            room.name = "ClubRoom";

            Transform Find(string name) => room.Find(name);
            void Move(string name, Vector3 pos, float? yaw = null)
            {
                var t = Find(name);
                if (t == null) return;
                t.localPosition = pos;
                if (yaw.HasValue) t.localRotation = Quaternion.Euler(0, yaw.Value, 0);
            }
            List<Transform> All(string name)
            {
                var list = new List<Transform>();
                foreach (Transform t in room) if (t.name == name) list.Add(t);
                return list;
            }

            // 並べ替え(部屋の床が y = 0。ステージの作業台が中央の ±14 を占める)
            //  ・床の物は作業台の左右(x = ±16〜22)へ出す
            //  ・横断幕は、見下ろすカメラに入る高さ(窓の上のほう)まで下げる
            var tires = All("Tire");
            var holes = All("TireHole");
            for (int i = 0; i < tires.Count; i++)
            {
                var p = new Vector3(-22.3f + i * 0.4f, 0.5f + i * 0.9f, 1.5f + i * 0.2f);
                tires[i].localPosition = p;
                if (i < holes.Count) holes[i].localPosition = p;
            }
            var shoes = All("Sneaker");
            for (int i = 0; i < shoes.Count; i++) shoes[i].localPosition = new Vector3(-21.6f + i * 1.3f, 0.4f, 8.2f + i * 0.6f);
            Move("FloorHammer", new Vector3(-20.5f, 0.65f, -3.5f));
            var loose = All("LooseBlock");
            var loosePos = new[] { new Vector3(20.2f, 0.45f, 2.6f), new Vector3(22.6f, 0.45f, 3.8f), new Vector3(20.6f, 0.75f, -3.5f), new Vector3(23.2f, 0.45f, -0.6f) };
            for (int i = 0; i < loose.Count && i < loosePos.Length; i++) loose[i].localPosition = loosePos[i];
            Move("Bench", new Vector3(21.6f, 0, 11.0f), -86);
            {
                var target = new Vector3(-19.0f, 0, 22.5f);
                Vector3 from = new Vector3(-2, 0, 18);
                foreach (var t in All("TargetBlock")) t.localPosition += target - from;
                foreach (var t in All("TargetTape")) t.localPosition += target - from;
            }
            foreach (Transform t in room)
            {
                if (t.name == "Banner" || t.name == "BannerRed") t.localPosition += new Vector3(0, -2.9f, 0);
                var text = t.GetComponent<TMPro.TextMeshPro>();
                if (text != null && t.localPosition.y > 17.0f) t.localPosition += new Vector3(0, -2.9f, 0);
            }
            // 部員は校庭の地面に立たせる(タイトルでは部屋ごと下げた後に置いているので、その分を戻す)
            swinger.localPosition = new Vector3(-7.5f, 4.5f, 37.0f);
            runner.localPosition = new Vector3(6.0f, 4.5f, 48.0f);
            // 校庭に、石灰のトラックの線
            {
                var line = TitleDressingKit.Unlit(new Color(0.93f, 0.9f, 0.84f));
                foreach (float z in new[] { 38.5f, 44.0f, 52.0f })
                {
                    var q = TitleDressingKit.Quad(room, "TrackLine", new Vector3(6, 4.53f, z), new Vector3(120, 0.35f, 1), line);
                    q.localRotation = Quaternion.Euler(90, 0, 0);
                }
            }
            // 手前まで床を伸ばす
            var floor = Find("Floor");
            floor.localScale = new Vector3(6.4f, 1, 7.6f);
            floor.localPosition = new Vector3(0, 0, -12);
            floor.GetComponent<Renderer>().sharedMaterial.SetTextureScale("_BaseMap", new Vector2(2.4f, 2.8f));

            // 部屋の壁・窓は影を落とさない(作業台の上の積み木に、窓枠の影が重なって見づらくなる)。床の物は影で床になじませる
            var noShadow = new HashSet<string> { "Sky", "Cloud", "Schoolyard", "TrackLine", "SunShaft", "BackWallLeft", "BackWallRight", "BackWallBottom", "BackWallTop",
                "LeftWall", "RightWall", "WinFrameTop", "WinFrameBottom", "WinMullion", "WinMeet", "WainscotBack", "WainscotLeft", "WainscotRight", "Banner", "BannerRed", "Floor" };
            foreach (var r in room.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = noShadow.Contains(r.name) || r.GetComponent<TMPro.TextMeshPro>() != null ? ShadowCastingMode.Off : ShadowCastingMode.On;

            room.localPosition = new Vector3(0, T, 0);

            // 動く部員
            var members = room.gameObject.AddComponent<ClubroomMembers>();
            members.Set(swinger, swinger.Find("Head"), swinger.Find("HammerPivot"), runner);

            // 作業台(タイトルの作業台と同じ、木の天板と脚)
            var plankTex = d.Tex("TablePlanks", 512, (u, v) => Planks(u, v, 6, 401));
            var wood = d.TexMat("TableWood", plankTex, new Vector2(2, 2), 0.35f, new Color(0.86f, 0.68f, 0.52f));
            var dark = d.TexMat("TableLeg", plankTex, new Vector2(1, 1), 0.3f, new Color(0.55f, 0.42f, 0.32f));
            {
                var g = c.Group("WorkTable");
                d.Obj(g, "Top", d.RoundedBox("TableTop", new Vector3(31, 1.2f, 31), 0.25f, 3), new Vector3(0, -1.62f, 0), Quaternion.identity, Vector3.one, wood);
                foreach (float x in new[] { -13.6f, 13.6f })
                    foreach (float z in new[] { -13.6f, 13.6f })
                        c.Box(g, "Leg", new Vector3(x, (T - 2.2f) * 0.5f, z), new Vector3(1.6f, -T - 2.2f, 1.6f), 0, dark);
                foreach (float z in new[] { -13.6f, 13.6f }) c.Box(g, "RailX", new Vector3(0, -3.0f, z), new Vector3(26, 1.6f, 0.7f), 0, dark);
                foreach (float x in new[] { -13.6f, 13.6f }) c.Box(g, "RailZ", new Vector3(x, -3.0f, 0), new Vector3(0.7f, 1.6f, 26), 0, dark);
            }
            c.Backdrop.Supports.Style = StageBackdrop.SupportStyle.None;

            // 部屋の明かり(窓からの日ざしは奥の壁に当たらないので、蛍光灯の代わりに暖かい光で壁を照らす)
            {
                var g = c.Group("Lights");
                d.PointLight(g, "LightNorth", new Vector3(0, 9, 12), new Color(1.0f, 0.9f, 0.74f), 170, 48);
                d.PointLight(g, "LightWest", new Vector3(-12, 7, 0), new Color(1.0f, 0.9f, 0.76f), 90, 36);
                d.PointLight(g, "LightEast", new Vector3(12, 7, 0), new Color(1.0f, 0.9f, 0.76f), 90, 36);
            }

            // ステージの床(使い込んだ緑の練習マット)・壁(木の枠)
            var matTex = d.Tex("PracticeMat", 1024, (u, v) =>
            {
                // 4×4 枚のマットを敷いた継ぎ目と、すり切れて白っぽくなった所・足跡のような汚れ
                float n = Fbm(u * 8, v * 8, 8, 411);
                float fine = Fbm(u * 96, v * 96, 96, 412);
                float worn = Mathf.Clamp01((Fbm(u * 5, v * 5, 5, 413) - 0.55f) * 3.0f);
                Color k = Color.Lerp(new Color(0.23f, 0.36f, 0.27f), new Color(0.29f, 0.43f, 0.32f), n * 0.7f + fine * 0.3f);
                k = Color.Lerp(k, new Color(0.45f, 0.52f, 0.42f), worn * 0.35f);
                float su = Mathf.Abs(Frac(u * 4 + 0.5f) - 0.5f), sv = Mathf.Abs(Frac(v * 4 + 0.5f) - 0.5f);
                float s = Mathf.Min(su, sv);
                if (s < 0.008f) k *= 0.45f;
                else if (s < 0.018f) k *= 1.12f;
                k.a = 1;
                return k;
            });
            c.FloorMaterial = d.TexMat("StageFloor", matTex, Vector2.one, 0.22f, Color.white);
            c.WallMaterial = c.SeeThroughMat("StageWall", new Color(0.72f, 0.54f, 0.38f), 0.35f);
            c.WallMaterial.SetTexture("_BaseMap", plankTex);
            EditorUtility.SetDirty(c.WallMaterial);

            PersistRuntimeAssets(c, d, room);
            d.Save();
        }

        //========================================
        // 実行時に作る素材(ToyKit・TitleDressingKit)を、プレハブに保存できる形にする
        //========================================

        // root の下の、アセットになっていないメッシュ・テクスチャ・マテリアルを保存して差し替える
        // 同じ内容のテクスチャ・マテリアルは1つにまとめる(まとめて描けるので軽くなる)
        static void PersistRuntimeAssets(Ctx c, Detail d, Transform root)
        {
            var textures = new Dictionary<string, Texture2D>();
            var texByInstance = new Dictionary<Texture, Texture2D>();
            var materials = new Dictionary<string, Material>();
            var meshes = new Dictionary<Mesh, Mesh>();

            Texture2D KeepTexture(Texture2D tex)
            {
                if (texByInstance.TryGetValue(tex, out var done)) return done;
                string hash = Hash128.Compute(tex.GetRawTextureData()).ToString();
                if (!textures.TryGetValue(hash, out var saved))
                {
                    string path = $"{kTextureDir}/{c.Id}_Room{textures.Count:00}.png";
                    File.WriteAllBytes(path, tex.EncodeToPNG());
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                    var importer = (TextureImporter)AssetImporter.GetAtPath(path);
                    importer.wrapMode = tex.wrapMode;
                    importer.alphaIsTransparency = true;
                    importer.mipmapEnabled = true;
                    importer.anisoLevel = 4;
                    importer.SaveAndReimport();
                    saved = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
                    textures[hash] = saved;
                }
                texByInstance[tex] = saved;
                return saved;
            }

            Material KeepMaterial(Material mat)
            {
                if (mat == null || EditorUtility.IsPersistent(mat)) return mat;
                foreach (string prop in mat.GetTexturePropertyNames())
                {
                    if (mat.GetTexture(prop) is Texture2D t && !EditorUtility.IsPersistent(t)) mat.SetTexture(prop, KeepTexture(t));
                }
                string name = mat.name;
                mat.name = "Room";
                string key = mat.shader.name + EditorJsonUtility.ToJson(mat);
                mat.name = name;
                if (materials.TryGetValue(key, out var saved)) return saved;
                string path = $"{kMaterialDir}/{c.Id}_Room{materials.Count:00}.mat";
                saved = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (saved == null)
                {
                    saved = new Material(mat);
                    AssetDatabase.CreateAsset(saved, path);
                }
                else
                {
                    string keep = saved.name;
                    EditorUtility.CopySerialized(mat, saved);
                    saved.name = keep;
                    EditorUtility.SetDirty(saved);
                }
                AssetDatabase.SaveAssetIfDirty(saved);
                materials[key] = saved;
                return saved;
            }

            foreach (var mf in root.GetComponentsInChildren<MeshFilter>(true))
            {
                // 文字(TextMeshPro)のメッシュは、読み込んだときに文字から作り直される
                if (mf.GetComponent<TMPro.TextMeshPro>() != null) continue;
                var mesh = mf.sharedMesh;
                if (mesh == null || EditorUtility.IsPersistent(mesh)) continue;
                if (!meshes.TryGetValue(mesh, out var kept))
                {
                    kept = d.Custom($"Room{meshes.Count:00}", () => Object.Instantiate(mesh));
                    meshes[mesh] = kept;
                }
                mf.sharedMesh = kept;
            }
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                var text = r.GetComponent<TMPro.TextMeshPro>();
                if (text != null)
                {
                    text.fontSharedMaterial = KeepMaterial(text.fontSharedMaterial);
                    continue;
                }
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++) mats[i] = KeepMaterial(mats[i]);
                r.sharedMaterials = mats;
            }
            foreach (var col in root.GetComponentsInChildren<Collider>(true)) Object.DestroyImmediate(col);
            Debug.Log($"[BackdropBuilder] {c.Id}: マテリアル {materials.Count}・テクスチャ {textures.Count}・メッシュ {meshes.Count} を保存しました");
        }
    }
}
