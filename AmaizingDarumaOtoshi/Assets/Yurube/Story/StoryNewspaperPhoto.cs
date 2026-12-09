using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace Yurube.Story
{
    // だるま新聞の写真枠に載せる写真を、ゲーム内の専用カメラ＋RenderTextureで撮影する係。
    //  ・専用レイヤー（PhotoLayer = 30）の隔離スタジオにキャラ・小道具を配置して1フレームだけ撮影する
    //  ・シーン内の DirectionalLight が暗転スタジオに干渉しないよう cullingMask で完全分離する
    //  ・序章 "kidaru_onigiri"：だるげんきとおにぎりを大きく収めるクローズアップ
    //  ・プロローグ "prelude_hammer_spotlight"：暗い舞台床に部室の年季入り古い槌1本＋スポットライト（背景黒・人物なし）
    //  ・第1章 "akadaru_victory_closeup"：暗い背景にあつだるの顔アップ＋画面端にハンマーの一部（試合後の精悍な眼差し）
    //  ・第2章 "ch2_akadaru_hebidaru"：全国大会準々決勝、暗い背景に手前のあつだる＋ハンマーと右奥のへびだる（元チームメイト対決）
    public static class StoryNewspaperPhoto
    {
        const int PhotoLayer = 30;
        static readonly Vector3 StudioOrigin = new Vector3(4600f, 0f, 0f);
        static readonly Bounds s_unitBounds = new Bounds(Vector3.zero, Vector3.one);

        public const int PhotoWidth = 960;
        public const int PhotoHeight = 600;

        public static bool CanCapture(StoryNewspaperPhotoShot shot)
        {
            if (shot == null) return false;
            return !string.IsNullOrEmpty(shot.preset) || !string.IsNullOrEmpty(shot.character);
        }

        public static RenderTexture Capture(StoryNewspaperPhotoShot shot)
        {
            return Capture(shot, out _);
        }

        public static RenderTexture Capture(StoryNewspaperPhotoShot shot, out Vector2 focusViewport)
        {
            focusViewport = new Vector2(0.5f, 0.5f);
            if (!CanCapture(shot)) return null;

            var studio = new GameObject("NewspaperPhotoStudio");
            studio.transform.position = StudioOrigin;
            var ownedObjects = new List<Object>();

            RenderTexture rt = new RenderTexture(PhotoWidth, PhotoHeight, 24, RenderTextureFormat.ARGB32)
            {
                name = "DarumaNewsPhotoRT",
                antiAliasing = 2,
            };
            rt.Create();

            var camGo = new GameObject("StudioCamera");
            camGo.transform.SetParent(studio.transform, false);
            var cam = camGo.AddComponent<Camera>();
            cam.targetTexture = rt;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.cullingMask = 1 << PhotoLayer;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 40f;

            var camData = camGo.GetComponent<UniversalAdditionalCameraData>();
            if (camData == null) camData = camGo.AddComponent<UniversalAdditionalCameraData>();
            camData.renderPostProcessing = false;

            Vector3 camPos;
            Vector3 lookPos;
            Vector3 focusWorldLocal = Vector3.zero;
            float defaultFov = 36f;

            string preset = !string.IsNullOrEmpty(shot.preset) ? shot.preset.Trim().ToLowerInvariant() : "";
            if (preset == "prelude_hammer_spotlight")
            {
                cam.backgroundColor = Color.black;
                defaultFov = 32f;
                BuildPreludeHammerSpotlightScene(studio.transform, ownedObjects, out camPos, out lookPos, out focusWorldLocal);
            }
            else if (preset == "kidaru_onigiri")
            {
                cam.backgroundColor = new Color(0.18f, 0.16f, 0.14f, 1f);
                defaultFov = 33f;
                BuildKidaruOnigiriCloseupScene(studio.transform, ownedObjects, out camPos, out lookPos, out focusWorldLocal);
            }
            else if (preset == "akadaru_victory_closeup")
            {
                cam.backgroundColor = new Color(0.05f, 0.045f, 0.045f, 1f);
                defaultFov = 32f;
                BuildAkadaruVictoryCloseupScene(studio.transform, ownedObjects, out camPos, out lookPos, out focusWorldLocal);
            }
            else if (preset == "ch2_akadaru_hebidaru")
            {
                cam.backgroundColor = new Color(0.055f, 0.05f, 0.05f, 1f);
                defaultFov = 35f;
                BuildCh2QuarterfinalDuelScene(studio.transform, ownedObjects, out camPos, out lookPos, out focusWorldLocal);
            }
            else
            {
                cam.backgroundColor = new Color(0.24f, 0.21f, 0.18f, 1f);
                defaultFov = 36f;
                BuildGenericScene(studio.transform, shot, ownedObjects, out camPos, out lookPos, out focusWorldLocal);
            }

            if (shot.cameraOffset.sqrMagnitude > 0.0001f) camPos += shot.cameraOffset;
            if (shot.lookOffset.sqrMagnitude > 0.0001f) lookPos += shot.lookOffset;
            cam.fieldOfView = shot.fov > 5f ? shot.fov : defaultFov;

            camGo.transform.localPosition = camPos;
            camGo.transform.LookAt(StudioOrigin + lookPos);

            SetLayerRecursive(studio, PhotoLayer);
            Vector3 vp = cam.WorldToViewportPoint(StudioOrigin + focusWorldLocal);
            if (vp.z > 0f)
                focusViewport = new Vector2(Mathf.Clamp01(vp.x), Mathf.Clamp01(vp.y));

            cam.Render();
            cam.targetTexture = null;
            RenderTexture.active = null;

            Object.Destroy(studio);
            foreach (var obj in ownedObjects)
            {
                if (obj != null) Object.Destroy(obj);
            }

            return rt;
        }

        public static void Release(RenderTexture rt)
        {
            if (rt == null) return;
            rt.Release();
            Object.Destroy(rt);
        }

        static void SetLayerRecursive(GameObject go, int layer)
        {
            if (go == null) return;
            go.layer = layer;
            var t = go.transform;
            for (int i = 0; i < t.childCount; i++)
                SetLayerRecursive(t.GetChild(i).gameObject, layer);
        }

        // プロローグ：「暗い舞台の床に古い槌が1本、スポットライトが当たる」（背景黒・人物なし・年季入り槌）
        static void BuildPreludeHammerSpotlightScene(Transform root, List<Object> owned, out Vector3 camPos, out Vector3 lookPos, out Vector3 focusPos)
        {
            // 漆黒の舞台床（スポットの外が黒く沈むように低反射・極暗色）
            var floorMat = ToyKit.Lit(new Color(0.03f, 0.025f, 0.02f), 0.02f);
            owned.Add(floorMat);
            var floor = ToyKit.Primitive(PrimitiveType.Cube, "StageFloor", root);
            floor.localPosition = new Vector3(0f, -0.05f, 0f);
            floor.localScale = new Vector3(16f, 0.10f, 16f);
            floor.GetComponent<Renderer>().sharedMaterial = floorMat;

            // スポットライトが床に落とす明るい楕円光輪（背景との明暗差で槌の輪郭を浮かせる）
            var spotPoolMat = ToyKit.Lit(new Color(0.42f, 0.36f, 0.30f), 0.04f);
            owned.Add(spotPoolMat);
            var pool = ToyKit.Primitive(PrimitiveType.Cylinder, "SpotPool", root);
            pool.localPosition = new Vector3(0.02f, 0.004f, -0.02f);
            pool.localScale = new Vector3(2.35f, 0.004f, 1.75f);
            pool.GetComponent<Renderer>().sharedMaterial = spotPoolMat;

            // 部室の年季入り古い槌（斜め横向きにして槌頭・柄・布巻きのシルエットが一目で分かる向きに配置）
            var hammer = BuildOldHammerProp(root, new Vector3(0.02f, 0.19f, 0.02f), owned);
            hammer.localScale = Vector3.one * 1.65f;
            hammer.localRotation = Quaternion.Euler(2f, 34f, 0f);

            // 上からの鋭いスポットライト＋槌の縁を起こすリムライトでシルエットをはっきり分離させる
            var spot = AddSpotLight(root, "PreludeSpotlight", new Vector3(0.10f, 3.6f, 0.25f), new Vector3(0f, 0.08f, 0f),
                new Color(1f, 0.95f, 0.86f), 72f, 12f, 32f, 14f);
            spot.shadows = LightShadows.None;
            AddStudioPointLight(root, "HammerEdgeRim", new Vector3(-1.15f, 0.95f, -1.25f), new Color(1f, 0.94f, 0.84f), 9.5f, 5f);
            AddStudioPointLight(root, "HammerFaceKey", new Vector3(1.10f, 0.85f, 1.45f), new Color(0.95f, 0.92f, 0.86f), 5.5f, 5f);

            camPos = new Vector3(0.18f, 1.16f, 2.22f);
            lookPos = new Vector3(-0.04f, 0.16f, -0.02f);
            focusPos = new Vector3(0f, 0.18f, 0f);
        }

        // 序章：「だるげんきとおにぎりを画面の大半に収めるクローズアップ」
        static void BuildKidaruOnigiriCloseupScene(Transform root, List<Object> owned, out Vector3 camPos, out Vector3 lookPos, out Vector3 focusPos)
        {
            // 暗い遠景バック（被写体であるだるげんきとおにぎりが白く浮かぶ）
            var bgMat = ToyKit.Lit(new Color(0.24f, 0.21f, 0.18f), 0.04f);
            var woodMat = ToyKit.Lit(new Color(0.38f, 0.25f, 0.15f), 0.18f);
            owned.Add(bgMat);
            owned.Add(woodMat);

            var backWall = ToyKit.Primitive(PrimitiveType.Cube, "StudioWall", root);
            backWall.localPosition = new Vector3(0f, 2.2f, -2.5f);
            backWall.localScale = new Vector3(10f, 6f, 0.2f);
            backWall.GetComponent<Renderer>().sharedMaterial = bgMat;

            var desk = ToyKit.Primitive(PrimitiveType.Cube, "StudioDesk", root);
            desk.localPosition = new Vector3(0f, 1.18f, 0.42f);
            desk.localScale = new Vector3(4.2f, 0.08f, 1.1f);
            desk.GetComponent<Renderer>().sharedMaterial = woodMat;

            // だるげんき（やや左寄りに顔と上半身を大きく配置）
            SpawnVisualCharacter("kidaru", root, new Vector3(-0.04f, 0f, -0.35f), -6f, 3, Nakahira.TumikiColor.Yellow, new Color(0.95f, 0.78f, 0.18f), owned, out var head);
            if (head != null)
            {
                // おにぎりの方を見て頬張るような角度
                head.localRotation = Quaternion.Euler(5f, 10f, -5f);
            }

            // 机の上のおにぎり皿（クローズアップ内で手前右寄りに見える位置）
            var plateRoot = BuildOnigiriPlate(root, new Vector3(0.42f, 1.24f, 0.36f), owned);
            plateRoot.localScale = Vector3.one * 1.18f;

            // 口元近くで手に持って頬張る大きなおにぎり（赤丸マークの対象）
            var handOniPos = new Vector3(0.34f, 1.76f, 0.18f);
            var handOniRoot = new GameObject("HeldOnigiri").transform;
            handOniRoot.SetParent(root, false);
            handOniRoot.localPosition = handOniPos;
            handOniRoot.localRotation = Quaternion.Euler(-8f, 14f, 12f);

            var handMat = ToyKit.Lit(new Color(0.92f, 0.75f, 0.16f), 0.25f);
            owned.Add(handMat);
            var hand = ToyKit.Primitive(PrimitiveType.Sphere, "Hand", handOniRoot);
            hand.localPosition = new Vector3(0.11f, -0.10f, 0.02f);
            hand.localScale = new Vector3(0.17f, 0.15f, 0.17f);
            hand.GetComponent<Renderer>().sharedMaterial = handMat;

            BuildSingleOnigiri(handOniRoot, Vector3.zero, Quaternion.identity, 1.48f, owned);

            // 被写体に明るいキー＋輪郭リムを当て、背景とパキッと分離させる
            AddStudioPointLight(root, "KeyLight", new Vector3(0.85f, 2.75f, 1.95f), new Color(1f, 0.96f, 0.88f), 14f, 7f);
            AddStudioPointLight(root, "FillLight", new Vector3(-1.35f, 2.15f, 1.65f), new Color(0.92f, 0.92f, 0.98f), 6.5f, 7f);
            AddStudioPointLight(root, "RimLight", new Vector3(-0.35f, 2.95f, -1.45f), new Color(1f, 0.95f, 0.88f), 8f, 5f);

            camPos = new Vector3(0.32f, 1.96f, 1.32f);
            lookPos = new Vector3(0.08f, 1.78f, -0.12f);
            focusPos = handOniPos;
        }

        // 第1章：「あつだるの顔アップ＋暗い背景にクリーム色＋画面端にハンマーの一部」
        static void BuildAkadaruVictoryCloseupScene(Transform root, List<Object> owned, out Vector3 camPos, out Vector3 lookPos, out Vector3 focusPos)
        {
            // 光の範囲から十分に奥へ置いた極暗背景壁（墨色背景にあつだるの顔と鉢巻が浮かぶ）
            var bgMat = ToyKit.Lit(new Color(0.06f, 0.055f, 0.05f), 0.02f);
            owned.Add(bgMat);

            var backWall = ToyKit.Primitive(PrimitiveType.Cube, "StudioWall", root);
            backWall.localPosition = new Vector3(0f, 2.0f, -4.5f);
            backWall.localScale = new Vector3(12f, 7f, 0.2f);
            backWall.GetComponent<Renderer>().sharedMaterial = bgMat;

            // あつだる（カメラから見てやや左寄りに配置し、静かに前を見据える姿勢）
            SpawnVisualCharacter("akadaru", root, new Vector3(0.16f, 0f, -0.22f), 8f, 3, Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f), owned, out var head);
            if (head != null)
            {
                head.localRotation = Quaternion.Euler(2f, -6f, 0f);
                // キャプション「静かに拳を握る」に合わせ、新聞撮影時だけ口を閉じた真顔テクスチャへ差し替える
                var seriousTex = Resources.Load<Texture2D>("Story/akadaru_serious_BaseColor");
                var headMr = head.GetComponent<MeshRenderer>();
                if (seriousTex != null && headMr != null && headMr.sharedMaterial != null)
                {
                    var seriousMat = new Material(headMr.sharedMaterial);
                    if (seriousMat.HasProperty("_BaseMap")) seriousMat.SetTexture("_BaseMap", seriousTex);
                    if (seriousMat.HasProperty("_MainTex")) seriousMat.SetTexture("_MainTex", seriousTex);
                    headMr.sharedMaterial = seriousMat;
                    owned.Add(seriousMat);
                }
            }

            // 画面右端〜右下にハンマーの一部（槌頭と柄）が見切れて映る位置に配置
            var data = FindCharacterData("akadaru");
            GameObject hammerSrc = data != null ? (data.HammerFor(DarumaColor.Wood) ?? GameModelSettings.HammerModel) : GameModelSettings.HammerModel;
            Transform hammer = hammerSrc != null
                ? ToyKit.CreateHammerModel("HammerModelHead", hammerSrc)
                : null;
            if (hammer != null)
            {
                hammer.SetParent(root, false);
                hammer.localPosition = new Vector3(-0.78f, 0.78f, -0.45f);
                hammer.localRotation = Quaternion.Euler(-55f, 18f, 0f);
                float scale = 1.15f / ToyKit.HammerLength;
                hammer.localScale = Vector3.one * scale;
            }
            else
            {
                // モデル未取得時のフォールバック槌
                var fallbackHammer = BuildOldHammerProp(root, new Vector3(-0.56f, 1.72f, 0.12f), owned);
                fallbackHammer.localRotation = Quaternion.Euler(-38f, 45f, 52f);
                fallbackHammer.localScale = Vector3.one * 0.95f;
            }

            // 顔・鉢巻を明るく起こし、背景を暗く保つキー＋リム＋ハンマー補助ライト
            AddStudioPointLight(root, "AkadaruKeyLight", new Vector3(0.95f, 2.80f, 1.75f), new Color(1f, 0.96f, 0.88f), 16f, 5.4f);
            AddStudioPointLight(root, "AkadaruFillLight", new Vector3(-1.10f, 2.15f, 1.60f), new Color(0.92f, 0.92f, 0.96f), 5.0f, 4.8f);
            AddStudioPointLight(root, "AkadaruRimLight", new Vector3(-0.55f, 2.90f, -1.25f), new Color(1f, 0.95f, 0.88f), 11f, 4.2f);
            AddStudioPointLight(root, "HammerRimLight", new Vector3(-1.05f, 1.95f, 0.85f), new Color(1f, 0.95f, 0.86f), 7.5f, 3.4f);

            camPos = new Vector3(0.30f, 2.05f, 1.72f);
            lookPos = new Vector3(0.02f, 1.92f, -0.20f);
            focusPos = new Vector3(0.16f, 1.95f, -0.22f);
        }

        // 第2章：「全国大会 準々決勝」手前にあつだる＆ハンマー、右奥に元チームメイト・へびだるを配したモノクロ2ショット写真
        static void BuildCh2QuarterfinalDuelScene(Transform root, List<Object> owned, out Vector3 camPos, out Vector3 lookPos, out Vector3 focusPos)
        {
            var bgMat = ToyKit.Lit(new Color(0.055f, 0.05f, 0.05f), 0.02f);
            owned.Add(bgMat);

            var backWall = ToyKit.Primitive(PrimitiveType.Cube, "StudioWall", root);
            backWall.localPosition = new Vector3(0f, 2.0f, -4.8f);
            backWall.localScale = new Vector3(14f, 8f, 0.2f);
            backWall.GetComponent<Renderer>().sharedMaterial = bgMat;

            var floor = ToyKit.Primitive(PrimitiveType.Cube, "StudioFloor", root);
            floor.localPosition = new Vector3(0f, -0.05f, -1.0f);
            floor.localScale = new Vector3(14f, 0.1f, 10f);
            floor.GetComponent<Renderer>().sharedMaterial = bgMat;

            // 手前・画面左寄り（+X側）：勝利したあつだる（3/4正面で精悍に前を見据える）
            SpawnVisualCharacter("akadaru", root, new Vector3(0.46f, 0f, -0.05f), -20f, 3,
                Nakahira.TumikiColor.Red, new Color(0.85f, 0.22f, 0.18f), owned, out var akaHead);
            if (akaHead != null)
            {
                akaHead.localRotation = Quaternion.Euler(2f, 8f, 0f);
            }

            // 右奥・画面右寄り（-X側）：元チームメイトのへびだる（少し奥から対峙する構図）
            SpawnVisualCharacter("hebidaru", root, new Vector3(-0.66f, 0f, -0.68f), 24f, 3,
                Nakahira.TumikiColor.Blue, new Color(0.25f, 0.58f, 0.55f), owned, out var hebiHead);
            if (hebiHead != null)
            {
                hebiHead.localRotation = Quaternion.Euler(2f, -6f, 0f);
            }

            // あつだるの脇〜手前にハンマーを斜めに構えて「まっすぐな一撃」を表現
            var akaData = FindCharacterData("akadaru");
            GameObject hammerSrc = akaData != null ? (akaData.HammerFor(DarumaColor.Wood) ?? GameModelSettings.HammerModel) : GameModelSettings.HammerModel;
            Transform hammer = hammerSrc != null ? ToyKit.CreateHammerModel("HammerModelHead", hammerSrc) : null;
            if (hammer != null)
            {
                hammer.SetParent(root, false);
                hammer.localPosition = new Vector3(-0.04f, 0.78f, 0.22f);
                hammer.localRotation = Quaternion.Euler(-48f, -24f, 16f);
                float scale = 1.10f / ToyKit.HammerLength;
                hammer.localScale = Vector3.one * scale;
            }
            else
            {
                var fallbackHammer = BuildOldHammerProp(root, new Vector3(-0.04f, 1.35f, 0.22f), owned);
                fallbackHammer.localRotation = Quaternion.Euler(-34f, -30f, 40f);
                fallbackHammer.localScale = Vector3.one * 0.90f;
            }

            // あつだるを主光で明るく浮かび上がらせ、右奥のへびだるも輪郭がくっきり見える照明
            AddStudioPointLight(root, "AkaKeyLight", new Vector3(1.15f, 2.75f, 1.85f), new Color(1f, 0.96f, 0.88f), 15.5f, 5.8f);
            AddStudioPointLight(root, "AkaRimLight", new Vector3(0.95f, 2.85f, -1.25f), new Color(1f, 0.95f, 0.88f), 10.5f, 4.4f);
            AddStudioPointLight(root, "HebiKeyLight", new Vector3(-1.20f, 2.65f, 1.30f), new Color(0.92f, 0.94f, 0.98f), 11.5f, 5.6f);
            AddStudioPointLight(root, "HebiRimLight", new Vector3(-1.10f, 2.80f, -1.75f), new Color(0.96f, 0.94f, 0.90f), 10.0f, 4.4f);

            camPos = new Vector3(0.0f, 2.00f, 2.55f);
            lookPos = new Vector3(0.0f, 1.74f, -0.25f);
            focusPos = new Vector3(0.46f, 1.95f, -0.05f);
        }

        static void BuildGenericScene(Transform root, StoryNewspaperPhotoShot shot, List<Object> owned, out Vector3 camPos, out Vector3 lookPos, out Vector3 focusPos)
        {
            var wallMat = ToyKit.Lit(new Color(0.32f, 0.29f, 0.26f), 0.05f);
            var woodMat = ToyKit.Lit(new Color(0.42f, 0.28f, 0.18f), 0.18f);
            owned.Add(wallMat);
            owned.Add(woodMat);

            var backWall = ToyKit.Primitive(PrimitiveType.Cube, "StudioWall", root);
            backWall.localPosition = new Vector3(0f, 2.2f, -2.2f);
            backWall.localScale = new Vector3(10f, 5.5f, 0.2f);
            backWall.GetComponent<Renderer>().sharedMaterial = wallMat;

            var desk = ToyKit.Primitive(PrimitiveType.Cube, "StudioDesk", root);
            desk.localPosition = new Vector3(0f, 0.78f, 0.65f);
            desk.localScale = new Vector3(4.6f, 0.10f, 1.4f);
            desk.GetComponent<Renderer>().sharedMaterial = woodMat;

            string charId = !string.IsNullOrEmpty(shot.character) ? shot.character : "akadaru";
            Color fallback = ColorForCharacterId(charId);
            Nakahira.TumikiColor tColor = TumikiForCharacterId(charId);
            SpawnVisualCharacter(charId, root, new Vector3(0f, 0f, -0.35f), -10f, 3, tColor, fallback, owned, out var head);
            if (head != null)
                head.localRotation = Quaternion.Euler(2f, 8f, 0f);

            string prop = !string.IsNullOrEmpty(shot.prop) ? shot.prop.Trim().ToLowerInvariant() : "";
            if (prop == "onigiri")
            {
                BuildOnigiriPlate(root, new Vector3(0.45f, 0.845f, 0.72f), owned);
            }
            else if (prop == "old_hammer")
            {
                BuildOldHammerProp(root, new Vector3(0.20f, 0.90f, 0.72f), owned);
            }

            AddStudioPointLight(root, "KeyLight", new Vector3(1.2f, 3.0f, 2.2f), new Color(1f, 0.95f, 0.88f), 14f, 8f);
            AddStudioPointLight(root, "FillLight", new Vector3(-1.4f, 2.2f, 2.0f), new Color(0.85f, 0.88f, 0.96f), 6.5f, 8f);

            camPos = new Vector3(0.55f, 2.02f, 2.15f);
            lookPos = new Vector3(0f, 1.65f, -0.15f);
            focusPos = new Vector3(0f, 1.75f, -0.25f);
        }

        static Transform SpawnVisualCharacter(
            string id, Transform parent, Vector3 localPos, float yaw, int stackCount,
            Nakahira.TumikiColor tumikiColor, Color fallbackColor, List<Object> owned, out Transform headOut)
        {
            var root = new GameObject("PhotoChar_" + id).transform;
            root.SetParent(parent, false);
            root.localPosition = localPos;
            root.localRotation = Quaternion.Euler(0f, yaw, 0f);

            var gms = GameModelSettings.Current;
            var data = FindCharacterData(id);

            // 積み木ボディ
            var cylBounds = new Bounds(Vector3.zero, new Vector3(1f, 2f, 1f));
            for (int i = 0; i < stackCount; i++)
            {
                var block = new GameObject("Block_" + i);
                block.transform.SetParent(root, false);
                block.transform.localPosition = new Vector3(0f, Nakahira.TumikiBlock.kHeight * (i + 0.5f), 0f);
                block.transform.localScale = new Vector3(1f, 0.25f, 1f);
                var mf = block.AddComponent<MeshFilter>();
                var mr = block.AddComponent<MeshRenderer>();

                Mesh mesh = null;
                Material mat = null;
                if (gms != null && gms.UseWood)
                {
                    mesh = GameModelSettings.Fit(gms.woodMesh, cylBounds, false, 0f);
                    mat = gms.woodMaterial;
                    if (mesh != null && mat != null)
                    {
                        mf.sharedMesh = mesh;
                        mr.sharedMaterial = mat;
                        var mpb = new MaterialPropertyBlock();
                        mpb.SetColor("_BaseColor", gms.WoodTintFor(fallbackColor));
                        mr.SetPropertyBlock(mpb, 0);
                        continue;
                    }
                }
                if (gms != null && gms.UseTsumiki)
                {
                    mesh = GameModelSettings.Fit(gms.tsumikiMesh, cylBounds, false, 0f);
                    mat = gms.TsumikiMaterial(tumikiColor);
                }
                if (mat == null)
                {
                    mat = ToyKit.Lit(fallbackColor, 0.4f);
                    owned.Add(mat);
                }
                if (mesh == null)
                {
                    var tmp = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                    mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                    Object.Destroy(tmp);
                }
                mf.sharedMesh = mesh;
                mr.sharedMaterial = mat;
            }

            // 頭
            var head = new GameObject("Head").transform;
            head.SetParent(root, false);
            head.localPosition = new Vector3(0f, stackCount * Nakahira.TumikiBlock.kHeight + 0.45f, 0f);
            head.localScale = Vector3.one * 0.9f;
            var headMf = head.gameObject.AddComponent<MeshFilter>();
            var headMr = head.gameObject.AddComponent<MeshRenderer>();

            bool headDone = false;
            GameObject modelObj = data != null ? data.ModelFor(DarumaColor.Wood) : null;
            if (gms != null && modelObj != null && GameModelSettings.MeshOf(modelObj, out var headMesh, out var headMat))
            {
                var fitted = GameModelSettings.Fit(headMesh, s_unitBounds, true, gms.headYaw);
                if (fitted != null)
                {
                    headMf.sharedMesh = fitted;
                    headMr.sharedMaterial = headMat != null ? headMat : ToyKit.Lit(fallbackColor, 0.45f);
                    var whiteMpb = new MaterialPropertyBlock();
                    whiteMpb.SetColor("_BaseColor", Color.white);
                    headMr.SetPropertyBlock(whiteMpb, 0);
                    headDone = true;

                    var extras = new List<GameObject>();
                    if (data.extraModels != null) extras.AddRange(data.extraModels);
                    var band = GameModelSettings.HachimakiFor(DarumaColor.White);
                    if (band != null) extras.Add(band);

                    if (extras.Count > 0 && GameModelSettings.FitTransform(headMesh, s_unitBounds, gms.headYaw, out var eRot, out float eScale, out var eOffset))
                    {
                        foreach (var extra in extras)
                        {
                            if (extra == null) continue;
                            var ex = Object.Instantiate(extra, head, false);
                            ex.transform.localRotation = eRot;
                            ex.transform.localScale = Vector3.one * eScale;
                            ex.transform.localPosition = eOffset;
                            foreach (var smr in ex.GetComponentsInChildren<SkinnedMeshRenderer>(true))
                                smr.updateWhenOffscreen = true;
                        }
                    }
                }
            }
            if (!headDone)
            {
                var tmp = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                headMf.sharedMesh = tmp.GetComponent<MeshFilter>().sharedMesh;
                Object.Destroy(tmp);
                var fMat = ToyKit.Lit(fallbackColor, 0.45f);
                owned.Add(fMat);
                headMr.sharedMaterial = fMat;
            }

            headOut = head;
            return root;
        }

        static Transform BuildOnigiriPlate(Transform parent, Vector3 localPos, List<Object> owned)
        {
            var onigiriRoot = new GameObject("PhotoOnigiriPlate").transform;
            onigiriRoot.SetParent(parent, false);
            onigiriRoot.localPosition = localPos;

            var plateMat = ToyKit.Lit(new Color(0.96f, 0.95f, 0.92f), 0.35f);
            var rimMat = ToyKit.Lit(new Color(0.75f, 0.80f, 0.86f), 0.25f);
            owned.Add(plateMat);
            owned.Add(rimMat);

            var plate = ToyKit.Primitive(PrimitiveType.Cylinder, "Plate", onigiriRoot);
            plate.localScale = new Vector3(0.52f, 0.022f, 0.52f);
            plate.GetComponent<Renderer>().sharedMaterial = plateMat;
            var plateRim = ToyKit.Primitive(PrimitiveType.Cylinder, "PlateRim", onigiriRoot);
            plateRim.localPosition = new Vector3(0f, 0.012f, 0f);
            plateRim.localScale = new Vector3(0.54f, 0.008f, 0.54f);
            plateRim.GetComponent<Renderer>().sharedMaterial = rimMat;

            BuildSingleOnigiri(onigiriRoot, new Vector3(-0.10f, 0.08f, 0.04f), Quaternion.Euler(0f, 18f, 0f), 1f, owned);
            BuildSingleOnigiri(onigiriRoot, new Vector3(0.11f, 0.08f, -0.05f), Quaternion.Euler(0f, -28f, 0f), 1f, owned);

            return onigiriRoot;
        }

        static void BuildSingleOnigiri(Transform parent, Vector3 localPos, Quaternion localRot, float scale, List<Object> owned)
        {
            var riceMat = ToyKit.Lit(new Color(0.98f, 0.97f, 0.93f), 0.10f);
            var noriMat = ToyKit.Lit(new Color(0.06f, 0.11f, 0.07f), 0.08f);
            owned.Add(riceMat);
            owned.Add(noriMat);

            var oni = new GameObject("Onigiri").transform;
            oni.SetParent(parent, false);
            oni.localPosition = localPos;
            oni.localRotation = localRot;
            oni.localScale = Vector3.one * scale;

            var rice = ToyKit.Primitive(PrimitiveType.Sphere, "Rice", oni);
            rice.localScale = new Vector3(0.19f, 0.18f, 0.13f);
            rice.GetComponent<Renderer>().sharedMaterial = riceMat;

            var nori = ToyKit.Primitive(PrimitiveType.Cube, "Nori", oni);
            nori.localPosition = new Vector3(0f, -0.042f, 0f);
            nori.localScale = new Vector3(0.14f, 0.09f, 0.135f);
            nori.GetComponent<Renderer>().sharedMaterial = noriMat;
        }

        // 部室の年季入り古い槌を流用（布巻き・傷・バンド付き）
        static Transform BuildOldHammerProp(Transform parent, Vector3 localPos, List<Object> owned)
        {
            var hammer = new GameObject("PhotoOldHammer").transform;
            hammer.SetParent(parent, false);
            hammer.localPosition = localPos;
            hammer.localRotation = Quaternion.Euler(0f, -24f, 0f);

            var hMat = ToyKit.Lit(new Color(0.56f, 0.38f, 0.22f), 0.14f);
            var headMat = ToyKit.Lit(new Color(0.66f, 0.49f, 0.30f), 0.20f);
            var bandMat = ToyKit.Lit(new Color(0.14f, 0.13f, 0.12f), 0.28f);
            var clothMat = ToyKit.Lit(new Color(0.88f, 0.84f, 0.76f), 0.08f);
            var scarMat = ToyKit.Lit(new Color(0.10f, 0.07f, 0.05f), 0.05f);
            owned.Add(hMat);
            owned.Add(headMat);
            owned.Add(bandMat);
            owned.Add(clothMat);
            owned.Add(scarMat);

            var handle = ToyKit.Primitive(PrimitiveType.Cylinder, "Handle", hammer);
            handle.localPosition = new Vector3(-0.24f, -0.02f, 0f);
            handle.localRotation = Quaternion.Euler(0f, 0f, 90f);
            handle.localScale = new Vector3(0.085f, 0.44f, 0.085f);
            handle.GetComponent<Renderer>().sharedMaterial = hMat;

            for (int wi = 0; wi < 4; wi++)
            {
                var wrap = ToyKit.Primitive(PrimitiveType.Cylinder, "ClothWrap" + wi, hammer);
                wrap.localPosition = new Vector3(-0.52f + wi * 0.082f, -0.02f, 0f);
                wrap.localRotation = Quaternion.Euler(0f, (wi % 2 == 0 ? 7f : -6f), 90f);
                wrap.localScale = new Vector3(0.098f, 0.046f, 0.098f);
                wrap.GetComponent<Renderer>().sharedMaterial = clothMat;
            }

            var head = ToyKit.Primitive(PrimitiveType.Cylinder, "Head", hammer);
            head.localPosition = new Vector3(0.24f, 0.04f, 0f);
            head.localRotation = Quaternion.Euler(90f, 0f, 0f);
            head.localScale = new Vector3(0.28f, 0.32f, 0.28f);
            head.GetComponent<Renderer>().sharedMaterial = headMat;

            var band = ToyKit.Primitive(PrimitiveType.Cylinder, "Band", hammer);
            band.localPosition = new Vector3(0.24f, 0.04f, 0f);
            band.localRotation = Quaternion.Euler(90f, 0f, 0f);
            band.localScale = new Vector3(0.292f, 0.048f, 0.292f);
            band.GetComponent<Renderer>().sharedMaterial = bandMat;

            for (int si = 0; si < 3; si++)
            {
                var scar = ToyKit.Primitive(PrimitiveType.Cube, "Scar" + si, hammer);
                scar.localPosition = new Vector3(0.16f + si * 0.07f, 0.168f, -0.08f + si * 0.075f);
                scar.localRotation = Quaternion.Euler(14f * si, -22f + si * 15f, 18f);
                scar.localScale = new Vector3(0.13f, 0.016f, 0.026f);
                scar.GetComponent<Renderer>().sharedMaterial = scarMat;
            }
            return hammer;
        }

        static Light AddStudioPointLight(Transform parent, string name, Vector3 pos, Color color, float intensity, float range)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.cullingMask = 1 << PhotoLayer;
            l.shadows = LightShadows.None;
            return l;
        }

        static Light AddSpotLight(Transform parent, string name, Vector3 localPos, Vector3 localTarget, Color color, float intensity, float range, float spotAngle, float innerSpotAngle)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.LookAt(StudioOrigin + localTarget);
            var l = go.AddComponent<Light>();
            l.type = LightType.Spot;
            l.color = color;
            l.intensity = intensity;
            l.range = range;
            l.spotAngle = spotAngle;
            l.innerSpotAngle = innerSpotAngle;
            l.cullingMask = 1 << PhotoLayer;
            return l;
        }

        static CharacterData FindCharacterData(string id)
        {
            var gms = GameModelSettings.Current;
            var roster = gms != null ? gms.roster : null;
            if (roster == null)
            {
                var ach = Yurube.Achievements.AchievementSettings.Instance;
                roster = ach != null ? ach.Roster : null;
            }
            if (roster == null || roster.characters == null) return null;
            foreach (var c in roster.characters)
            {
                if (c != null && c.id == id) return c;
            }
            return null;
        }

        static Color ColorForCharacterId(string id)
        {
            switch (id)
            {
                case "kidaru": return new Color(0.95f, 0.78f, 0.18f);
                case "aodaru": return new Color(0.20f, 0.42f, 0.85f);
                case "midaru": return new Color(0.28f, 0.62f, 0.32f);
                case "iwadaru": return new Color(0.54f, 0.56f, 0.59f);
                case "hebidaru": return new Color(0.25f, 0.58f, 0.55f);
                case "daruking": return new Color(0.55f, 0.28f, 0.68f);
                default: return new Color(0.85f, 0.22f, 0.18f);
            }
        }

        static Nakahira.TumikiColor TumikiForCharacterId(string id)
        {
            switch (id)
            {
                case "kidaru": return Nakahira.TumikiColor.Yellow;
                case "aodaru": return Nakahira.TumikiColor.Blue;
                case "midaru": return Nakahira.TumikiColor.Green;
                default: return Nakahira.TumikiColor.Red;
            }
        }
    }
}
