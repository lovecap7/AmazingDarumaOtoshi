using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Nakahira;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Nakagawa.EditorTools
{
    // 対戦ステージ(本編 Stage01〜 / デバッグ DebugStage01〜 / 追加ギミックの確認 GimmickDebugStage01〜)を、ステージをまとめたシーン(Assets/Nakagawa/Stages/AllStages.unity)の中に生成する
    // 各ステージはこのファイルの定義(床・壁・ギミック・積み木の生成エリア・出現位置・説明)から作るので、数値を直して作り直せる
    // 床はすべて同じ高さ(段差なし)。床の穴・壁のない縁は奈落(落ちると脱落)
    // 開いているシーンには触れない(別のシーンを追加で開いて組み立て、保存して閉じる)
    // (ステージごとの床・壁の作り込み(Dress)は StageBuilder.Dressing.cs)
    public static partial class StageBuilder
    {
        const string kStageDir = "Assets/Nakagawa/Stages";
        const string kDocPath = kStageDir + "/StageList.md";
        const string kCombinedPath = kStageDir + "/AllStages.unity";
        const string kPrefabDir = "Assets/Nakagawa/Prefabs";
        const string kMaterialDir = "Assets/Nakagawa/Materials";
        const string kRandomPatternPath = "Assets/Nakagawa/SpawnPatterns/SpawnPattern_Random.asset";
        const string kEqualPatternPath = "Assets/Nakagawa/SpawnPatterns/SpawnPattern_Equal.asset";
        const string kBounceImpactPath = "Assets/Nakagawa/TumikiImpacts/TumikiImpact_Bounce.asset";
        const string kSeeThroughWallMaterial = kMaterialDir + "/WallSeeThrough.mat";
        const string kDurabilityImpactPath = "Assets/Nakagawa/TumikiImpacts/TumikiImpact_Durability.asset";
        const string kCrackMaterial = kMaterialDir + "/TumikiCrack.mat";
        const string kDamageMaterial = kMaterialDir + "/TumikiDamage.mat";
        const string kParticleMaterial = kMaterialDir + "/GimmickParticle.mat";

        const string kNakahira = "Assets/Nakahira/Player";
        const string kCharacterPrefab = kNakahira + "/Prefabs/DarumaCharacter.prefab";
        const string kGhostPrefab = kNakahira + "/Prefabs/DarumaGhost.prefab";
        const string kPlayerPrefab = kNakahira + "/Prefabs/DarumaPlayer.prefab";
        const string kTumikiPrefab = kNakahira + "/Prefabs/Tumiki.prefab";
        const string kStageMaterial = kNakahira + "/Materials/Stage.mat";
        const string kWallMaterial = kNakahira + "/Materials/Wall.mat";

        const float kWallHeight = 1.5f;
        // せり上がり塀の高さ。ジャンプの高さ(Jump_Common の Height 1.8m)より十分高くして、跳んでも登れないようにする
        public const float kRisingWallHeight = 2.5f;
        // 見下ろすカメラの角度(既定 / DebugStage31〜70。DebugStage21〜28 のカメラの設定に合わせた)
        const float kCameraPitch = 55.0f;
        const float kLowCameraPitch = 40.0f;
        // 1ステージの積み木の生成エリアの最低数と、エリアのうち積み木を置ける場所の割合の下限(検証用)
        const int kMinSpawnAreas = 6;
        const float kMinSpawnCapacity = 0.2f;
        const float kBumperBaseRadius = 0.8f;   // Bumper.prefab の円盤の半径(スケール1のとき)

        // ステージは1つずつのシーンを作らず、すべてまとめたシーン(AllStages)の中に組み立てる
        // (同じ id のステージは入れ替え、他のステージ・共有の物はそのまま残す)

        [MenuItem("Nakagawa/Stages/AllStages にすべてのステージを作る")]
        public static void BuildAll()
        {
            BuildIntoCombined(def => true);
        }

        // 本編のステージ(Stage01〜。背景のあるステージ)だけを作り直す。デバッグステージはそのまま
        [MenuItem("Nakagawa/Stages/AllStages に本編のステージを作る")]
        public static void BuildMainStages()
        {
            BuildIntoCombined(def => !IsDebugStage(def.Id));
        }

        // 追加ギミックを試すステージ(GimmickDebugStage01〜)だけを作り直す。他のステージはそのまま
        [MenuItem("Nakagawa/Stages/AllStages に追加ギミックのデバッグステージを作る")]
        public static void BuildGimmickDebugStages()
        {
            BuildIntoCombined(def => def.Id.StartsWith(kGimmickDebugPrefix));
        }

        // 追加ギミックと元からあるギミックを組み合わせたデバッグステージ(DebugStage21〜30)だけを作り直す。他のステージはそのまま
        [MenuItem("Nakagawa/Stages/AllStages にデバッグステージ21〜30を作る")]
        public static void BuildDebugStages21To30()
        {
            BuildIntoCombined(def => InNumberRange(def.Id, kDebugPrefix, 21, 30));
        }

        // 背景のテーマごとに5つずつ作ったデバッグステージ(DebugStage31〜70)だけを作り直す。他のステージはそのまま
        [MenuItem("Nakagawa/Stages/AllStages にデバッグステージ31〜70を作る")]
        public static void BuildDebugStages31To70()
        {
            BuildIntoCombined(def => InNumberRange(def.Id, kDebugPrefix, 31, 70));
        }

        // 新しいギミックの本編ステージ(Stage21〜24: 氷・麻雀卓・大会・部室)だけを作り直す。他のステージはそのまま
        [MenuItem("Nakagawa/Stages/AllStages に Stage21〜24 を作る")]
        public static void BuildStages21To24()
        {
            BuildIntoCombined(def => InNumberRange(def.Id, kStagePrefix, 21, 24));
        }

        // ミニゲーム由来のギミックの本編ステージ(Stage25〜26: 墨の筆跡・ねずみ花火)だけを作り直す。他のステージはそのまま
        // 計画は MinigameStagePlans.md。背景(Kakizome・HanabiEngawa)も作り直してから組み立てる
        [MenuItem("Nakagawa/Stages/AllStages に Stage25〜26 を作る")]
        public static void BuildStages25To26()
        {
            BackdropBuilder.Rebuild("Kakizome");
            BackdropBuilder.Rebuild("HanabiEngawa");
            BuildIntoCombined(def => InNumberRange(def.Id, kStagePrefix, 25, 26));
        }

        // 本編のステージのうち、番号が from〜to のものだけを作り直す(ほかのステージを足したときにも使える)
        public static void BuildMainStageRange(int from, int to)
        {
            BuildIntoCombined(def => InNumberRange(def.Id, kStagePrefix, from, to));
        }

        // id が「接頭辞 + 通し番号」で、番号が from〜to か
        static bool InNumberRange(string id, string prefix, int from, int to)
        {
            if (!id.StartsWith(prefix) || !int.TryParse(id.Substring(prefix.Length), out int n)) return false;
            return n >= from && n <= to;
        }

        // デバッグ用のステージか(DebugStage01〜 / GimmickDebugStage01〜)。並び順・作り直しの対象の判定に使う
        public static bool IsDebugStage(string id) => id.Contains(kDebugPrefix);

        // 条件に合うステージを一時的なシーンに組み立て、まとめたシーンへ移す(一時的なシーンは保存しない)
        static void BuildIntoCombined(Predicate<StageDef> filter)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (Load<GameObject>($"{kPrefabDir}/TumikiSpawnArea.prefab") == null || Load<TumikiSpawnPattern>(kRandomPatternPath) == null)
            {
                GimmickTestFieldBuilder.BuildSpawnAssets();
            }
            if (!AdditionalGimmickBuilder.PrefabsExist()) AdditionalGimmickBuilder.BuildAll();
            EnsureFolder(kStageDir);
            SetupTumikiPrefab();

            var defs = Definitions();
            var targets = defs.FindAll(filter);
            var report = new StringBuilder();
            StageCombiner.AddOrUpdateStages(targets.ConvertAll(d => d.Id), id =>
            {
                var def = targets.Find(d => d.Id == id);
                Scene scene = BuildStageScene(def, out string line);
                report.AppendLine(line);
                return scene;
            });

            WriteDocument(defs);
            AssetDatabase.Refresh();
            BackdropBuilder.RestoreEmissionKeywords();
            Debug.Log($"[StageBuilder] {targets.Count}ステージを {kCombinedPath} に作りました\n" + report);
        }

        //========================================
        // ステージの定義
        //========================================

        // ステージの id の接頭辞(デバッグステージ / 本編)
        public const string kDebugPrefix = "DebugStage";
        public const string kStagePrefix = "Stage";
        // 追加ギミックを試すステージ(名前に kDebugPrefix を含むので、デバッグステージとして扱われる)
        public const string kGimmickDebugPrefix = "Gimmick" + kDebugPrefix;

        // 背景の id(BackdropBuilder の定義)
        const string kChanomaBackdrop = "Chanoma";
        const string kKotatsuBackdrop = "Kotatsu";
        const string kKitchenBackdrop = "Kitchen";
        const string kDeskBackdrop = "Desk";
        const string kEngawaBackdrop = "Engawa";
        const string kBathBackdrop = "Bath";
        const string kClubroomBackdrop = "Clubroom";
        const string kGroundBackdrop = "Ground";
        const string kDojoBackdrop = "Dojo";
        const string kStadiumBackdrop = "Stadium";
        const string kSlopeBackdrop = "Slope";
        const string kCruiseBackdrop = "Cruise";
        const string kRuinsBackdrop = "Ruins";
        const string kSpaceBackdrop = "Space";
        const string kKakizomeBackdrop = "Kakizome";
        const string kHanabiEngawaBackdrop = "HanabiEngawa";
        const string kIceSeaBackdrop = "IceSea";

        class StageDef
        {
            public string Id, Title, Concept, Flow;
            public int MaxBlocks = 24;
            public Action<Ctx> Build;
            // 床・壁の重なりを直したあとに行う見た目の作り込み(枠の飾り・小物など。当たり判定は足さない)。なければ何もしない
            public Action<Ctx> Dress;
            public string Layout; // 生成後に埋める
            // 背景の id(BackdropBuilder の定義)。なければ背景なし
            public string Backdrop;
            // 見下ろすカメラの角度
            public float CameraPitch = kCameraPitch;
            // ふつうの積み木の生成の間隔に掛ける倍率(1 なら設定どおり。別の供給元が主のステージで大きくする)
            public float SpawnIntervalScale = 1.0f;
        }

        static List<StageDef> Definitions()
        {
            var list = new List<StageDef>();
            // id は「接頭辞 + シリーズ内の通し番号」(DebugStage01, Stage01 ...)。BeginSeries で接頭辞と番号を切り替える
            string prefix = "Stage";
            int number = 0;
            void BeginSeries(string seriesPrefix)
            {
                prefix = seriesPrefix;
                number = 0;
            }
            StageDef Add(string title, int maxBlocks, string concept, string flow, Action<Ctx> build)
            {
                var def = new StageDef { Id = $"{prefix}{++number:00}", Title = title, MaxBlocks = maxBlocks, Concept = concept, Flow = flow, Build = build };
                list.Add(def);
                return def;
            }

            //----------------------------------------
            // デバッグステージ(DebugStage01〜20)。ギミックの組み合わせを試すための、背景のないステージ
            //----------------------------------------
            BeginSeries(kDebugPrefix);

            Add("基本の闘技場", 24,
                "ギミックなしの正方形の闘技場。全ステージの基準となる、操作と駆け引きの基本だけで戦う舞台。",
                "中央の補給所に積み木が湧くたびに全員が中央へ集まり、拾い合いと打ち返しの乱戦になる。四方の壁で弾が跳ね返るので、中央で戦いながら壁からの跳弾にも気を配る展開。積み木を多く抱えた人ほど遅くなるため、序盤に積みすぎた人が狙われやすい。",
                c =>
                {
                    c.Arena(0, 0, 24, 24, true, true, true, true);
                    c.AreaCircle(0, 0, 4);
                    // 壁際(壁にかぶせて置く。床の上の部分にだけ湧く)
                    c.AreaRect(0, 10.5f, 8, 4);
                    c.AreaRect(0, -10.5f, 8, 4);
                    c.AreaRect(10.5f, 0, 4, 8);
                    c.AreaRect(-10.5f, 0, 4, 8);
                    c.AreaCircle(5, -5, 1.5f);
                    c.AreaCircle(-5, 5, 1.5f);
                    c.Spawns(new Vector2(-8, -8), new Vector2(8, -8), new Vector2(-8, 8), new Vector2(8, 8));
                });

            Add("四隅の補給所", 28,
                "四隅に補給所がある闘技場。出現位置は各辺の中央で、どの補給所にも同じ距離。",
                "序盤は最寄りの補給所に分かれて積み木を集める静かな立ち上がり。補給所の中に立っているとそのエリアには湧かないので、居座りは損になり、自然と隣の補給所へ遠征する流れが生まれる。遠征中の背中を狙う撃ち合いが中盤の山場。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    // 四隅の補給所は壁の角にかぶせる
                    c.AreaRect(-11, -11, 5, 5);
                    c.AreaRect(11, -11, 5, 5);
                    c.AreaRect(-11, 11, 5, 5);
                    c.AreaRect(11, 11, 5, 5);
                    c.AreaCircle(0, 0, 3);
                    c.AreaCircle(5.5f, -5.5f, 1.5f);
                    c.AreaCircle(-5.5f, 5.5f, 1.5f);
                    c.Spawns(new Vector2(0, -10), new Vector2(0, 10), new Vector2(-10, 0), new Vector2(10, 0));
                });

            Add("奈落の舞台", 20,
                "壁のない小さな正方形の舞台。縁から落ちれば即脱落。",
                "打ち返された積み木に押し出されるより、避けた拍子に落ちる事故が怖いステージ。全員が中央に寄りたがるので、中央の補給所を巡る近距離戦になる。弾も場外へ消えていくので積み木は少なめで推移し、一つひとつの積み木の価値が高い。",
                c =>
                {
                    c.Arena(0, 0, 22, 22, false, false, false, false);
                    c.AreaCircle(0, 0, 4);
                    // 縁(崖の外へはみ出して置く。床の上の部分にだけ湧く)
                    c.AreaRect(0, 10.5f, 8, 3);
                    c.AreaRect(0, -10.5f, 8, 3);
                    c.AreaRect(10.5f, 0, 3, 8);
                    c.AreaRect(-10.5f, 0, 3, 8);
                    c.AreaCircle(4.5f, -4.5f, 1.2f);
                    c.AreaCircle(-4.5f, 4.5f, 1.2f);
                    c.Spawns(new Vector2(-7, -7), new Vector2(7, -7), new Vector2(-7, 7), new Vector2(7, 7));
                });

            Add("ピンボールホール", 30,
                "中央にバンパーを格子状に並べた縦長のホール。補給所は南北の端。",
                "中央を通る弾はバンパーで何度もはじかれ、予測不能な方向へ飛ぶ。補給所は両端にあるので、積み木を取りに行くには中央のバンパー地帯を抜けるか外側を回るかの選択になる。バンパーを盾にして撃ち合う陣地戦と、はじかれた流れ弾による事故が見どころ。",
                c =>
                {
                    c.Arena(0, 0, 26, 30, true, true, true, true);
                    foreach (var p in new[] { new Vector2(-5, -4), new Vector2(0, -4), new Vector2(5, -4), new Vector2(-2.5f, 0), new Vector2(2.5f, 0), new Vector2(-5, 4), new Vector2(0, 4), new Vector2(5, 4) })
                    {
                        c.Bumper(p.x, p.y, 1.5f);
                    }
                    c.AreaRect(0, -13.5f, 12, 4);
                    c.AreaRect(0, 13.5f, 12, 4);
                    c.AreaRect(-12.2f, 0, 3, 6);
                    c.AreaRect(12.2f, 0, 3, 6);
                    // バンパーにかぶせて置く(バンパーと重ならない所にだけ湧く)
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(0, 6.2f, 2);
                    c.AreaCircle(0, -6.2f, 2);
                    c.Spawns(new Vector2(-10, -7), new Vector2(10, -7), new Vector2(-10, 7), new Vector2(10, 7));
                });

            Add("回る中心", 24,
                "中央に回転台を埋め込んだ闘技場。補給所は回転台の上。",
                "積み木は回転台の上に湧き、回りながら位置を変えるので、拾いに行くタイミングが重要。回転台の上を通る弾は台の回転に合わせて曲がるため、台越しの射撃は狙いがずれる。台の外から曲がりを読んで当てる上級者が有利になる。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Turntable(0, 0, 5, true, 40);
                    c.AreaCircle(0, 0, 4);
                    c.AreaCircle(6.5f, 0, 1.5f);
                    c.AreaCircle(-6.5f, 0, 1.5f);
                    c.AreaRect(0, 12, 8, 3);
                    c.AreaRect(0, -12, 8, 3);
                    c.AreaRect(12, 0, 3, 8);
                    c.AreaRect(-12, 0, 3, 8);
                    c.Spawns(new Vector2(-9, -9), new Vector2(9, -9), new Vector2(-9, 9), new Vector2(9, 9));
                });

            Add("風の回廊", 26,
                "東西に長い回廊。西の壁際を扇風機が往復し、東へ向かって風を送り続ける。",
                "風上(西)から撃った弾は加速して遠くまで届き、風下(東)から撃った弾は失速する。西側の補給所は風が強く積み木が東へ流れやすい。風上を奪い合う陣取りが中心で、扇風機が近づく瞬間に風下へ一気に押し込まれる場面が生まれる。",
                c =>
                {
                    c.Arena(0, 0, 36, 16, true, true, true, true);
                    c.Fan(new Vector2(-17, -5), new Vector2(-17, 5), Vector3.right, 32, 4, 12, 1.5f);
                    c.AreaRect(-6, 0, 4, 10);
                    c.AreaRect(8, 0, 4, 10);
                    // 扇風機の通り道にかぶせて置く
                    c.AreaRect(-16.5f, 0, 3, 6);
                    c.AreaRect(17.5f, 0, 3, 8);
                    c.AreaRect(1, 7.5f, 6, 3);
                    c.AreaRect(1, -7.5f, 6, 3);
                    c.Spawns(new Vector2(-13, -5), new Vector2(-13, 5), new Vector2(14, -5), new Vector2(14, 5));
                });

            Add("双子の渦", 28,
                "東西に逆回りの回転台を二つ並べた闘技場。補給所は各回転台の中心と、二つの間。",
                "西は時計回り、東は反時計回りなので、台の上で弾が曲がる向きが左右で逆になる。間の補給所は両方の台に挟まれ、取りに行くと両側から曲がる弾が飛んでくる激戦区。回転の向きを覚えて弾の曲がりを利用できるかが勝負を分ける。",
                c =>
                {
                    c.Arena(0, 0, 32, 22, true, true, true, true);
                    c.Turntable(-8, 0, 5, true, 60);
                    c.Turntable(8, 0, 5, false, 60);
                    c.AreaCircle(-8, 0, 2.5f);
                    c.AreaCircle(8, 0, 2.5f);
                    c.AreaRect(0, 0, 3, 8);
                    c.AreaRect(0, 10.5f, 6, 3);
                    c.AreaRect(0, -10.5f, 6, 3);
                    c.AreaRect(15.5f, 0, 3, 6);
                    c.AreaRect(-15.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-13, -8), new Vector2(13, -8), new Vector2(-13, 8), new Vector2(13, 8));
                });

            Add("十字路", 24,
                "十字形の通路だけのステージ。通路の横は奈落、交差点にはバンパー。補給所は各通路の行き止まり。",
                "通路の幅が狭く、横から撃たれると避ける余地が少ない。交差点のバンパーで押し合いになると奈落へ落とされる危険がある。補給所は行き止まりにあるので、取りに行くと逃げ道のない袋小路で狙われる。取りに行く勇気と待ち伏せの読み合い。",
                c =>
                {
                    c.Floor(0, 0, 36, 8);
                    c.Floor(0, 0, 8, 36);
                    c.Wall(17.5f, 0, 1, 8);
                    c.Wall(-17.5f, 0, 1, 8);
                    c.Wall(0, 17.5f, 8, 1);
                    c.Wall(0, -17.5f, 8, 1);
                    c.Bumper(0, 0, 2);
                    c.AreaRect(14.5f, 0, 4, 6);
                    c.AreaRect(-14.5f, 0, 4, 6);
                    c.AreaRect(0, 14.5f, 6, 4);
                    c.AreaRect(0, -14.5f, 6, 4);
                    // 交差点のバンパーにかぶせる / 通路の角から奈落へはみ出す
                    c.AreaCircle(0, 0, 3.5f);
                    c.AreaRect(5.5f, 5.5f, 5, 5);
                    c.AreaRect(-5.5f, -5.5f, 5, 5);
                    c.Spawns(new Vector2(8, 0), new Vector2(-8, 0), new Vector2(0, 8), new Vector2(0, -8));
                });

            Add("群島", 20,
                "四つの島を細い橋でつないだステージ。各自が自分の島から始まり、積み木は橋の上に湧く。",
                "島の外周は壁で守られているが、橋の両側は奈落。積み木を手に入れるには橋に出る必要があり、橋の上で撃たれると避けた先が奈落になる。自分の島に籠って橋の上の相手を撃つ守りと、橋を渡って攻める攻めのバランスが問われる。",
                c =>
                {
                    c.Arena(-8, -8, 9, 9, false, true, false, true);
                    c.Arena(8, -8, 9, 9, false, true, true, false);
                    c.Arena(-8, 8, 9, 9, true, false, false, true);
                    c.Arena(8, 8, 9, 9, true, false, true, false);
                    c.Floor(0, 8, 7, 3);
                    c.Floor(0, -8, 7, 3);
                    c.Floor(8, 0, 3, 7);
                    c.Floor(-8, 0, 3, 7);
                    // 橋(両側の奈落へはみ出す)
                    c.AreaRect(0, 8, 5, 4);
                    c.AreaRect(0, -8, 5, 4);
                    c.AreaRect(8, 0, 4, 5);
                    c.AreaRect(-8, 0, 4, 5);
                    // 島の内側の角(奈落へはみ出す)
                    c.AreaRect(4.5f, 4.5f, 3, 3);
                    c.AreaRect(-4.5f, 4.5f, 3, 3);
                    c.AreaRect(4.5f, -4.5f, 3, 3);
                    c.AreaRect(-4.5f, -4.5f, 3, 3);
                    c.Spawns(new Vector2(-8, -8), new Vector2(8, -8), new Vector2(-8, 8), new Vector2(8, 8));
                });

            Add("バンパーの柵", 24,
                "中央の補給所をバンパーの輪が囲む闘技場。",
                "補給所に入るにはバンパーの隙間を抜ける必要があり、触れるとはじき出される。輪の外から隙間越しに撃つ、輪の中で拾った積み木を守る、という攻守がはっきり分かれる。輪に当たった弾は外へはじき返されるので、輪の周りは流れ弾が多い。",
                c =>
                {
                    c.Arena(0, 0, 28, 28, true, true, true, true);
                    for (int i = 0; i < 8; i++)
                    {
                        float a = i * Mathf.PI * 2.0f / 8;
                        c.Bumper(Mathf.Cos(a) * 6.5f, Mathf.Sin(a) * 6.5f, 1.3f);
                    }
                    c.AreaCircle(0, 0, 3.5f);
                    // 輪のバンパーにかぶせる
                    c.AreaCircle(0, 8.3f, 2);
                    c.AreaCircle(0, -8.3f, 2);
                    c.AreaCircle(8.3f, 0, 2);
                    c.AreaCircle(-8.3f, 0, 2);
                    c.AreaRect(0, 13, 8, 3);
                    c.AreaRect(0, -13, 8, 3);
                    c.Spawns(new Vector2(-10, -10), new Vector2(10, -10), new Vector2(-10, 10), new Vector2(10, 10));
                });

            Add("吹きさらしの崖", 22,
                "北側だけ壁があり、南側は崖。北の壁際を扇風機が往復して崖へ向かう風を送る。崖際にはバンパー。",
                "風は常に崖の方向へ吹くので、南側に立つほど落下の危険が高い。補給所は風上の北の壁際にあり、全員が北へ集まって押し合う。崖際のバンパーにはじかれると風に乗って奈落へ一直線。風下へ追い込む立ち回りが決め手。",
                c =>
                {
                    c.Arena(0, 0, 26, 20, true, false, false, false);
                    c.Fan(new Vector2(-10, 9), new Vector2(10, 9), Vector3.back, 18, 4, 14, 2);
                    c.Bumper(-7, -6, 1.3f);
                    c.Bumper(0, -7, 1.3f);
                    c.Bumper(7, -6, 1.3f);
                    c.AreaRect(0, 5.5f, 18, 3);
                    c.AreaCircle(0, -1, 2.5f);
                    // 崖の外へはみ出す / 崖際のバンパーにかぶせる
                    c.AreaRect(0, -9.5f, 8, 3);
                    c.AreaRect(12, 6, 3, 6);
                    c.AreaRect(-12, 6, 3, 6);
                    c.AreaCircle(-7, -3.8f, 1.8f);
                    c.AreaCircle(7, -3.8f, 1.8f);
                    c.Spawns(new Vector2(-10, 2), new Vector2(10, 2), new Vector2(-10, -3), new Vector2(10, -3));
                });

            Add("回転寿司", 26,
                "床の大半を占める巨大な回転台。補給所は台の上に四つ。",
                "湧いた積み木はゆっくり回りながら流れてくるので、台の外で待つか、台に乗って取りに行くかを選べる。台の上にいると弾が曲がり狙いにくい一方、台の外の相手からも当てにくい。流れてくる積み木の取り合いが絶えず起こる。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Turntable(0, 0, 9, true, 30);
                    c.AreaCircle(6, 0, 2);
                    c.AreaCircle(-6, 0, 2);
                    c.AreaCircle(0, 6, 2);
                    c.AreaCircle(0, -6, 2);
                    c.AreaRect(0, 12, 8, 3);
                    c.AreaRect(0, -12, 8, 3);
                    c.AreaRect(12, 0, 3, 8);
                    c.AreaRect(-12, 0, 3, 8);
                    c.Spawns(new Vector2(-10.5f, -10.5f), new Vector2(10.5f, -10.5f), new Vector2(-10.5f, 10.5f), new Vector2(10.5f, 10.5f));
                });

            Add("風の要塞", 26,
                "四隅の扇風機が壁沿いに風を送り、外周をぐるりと回る風の環ができた闘技場。",
                "外周に近づくと時計回りに流され、外周を通る弾も風に乗って周回するように曲がる。風の環の内側は無風で、中央の補給所を巡る戦いになる。外周に押し出された相手は流されて体勢を崩すので、内側から外周へ追い出す攻めが有効。",
                c =>
                {
                    c.Arena(0, 0, 28, 28, true, true, true, true);
                    c.Fan(new Vector2(-12, -12), new Vector2(-12, -12), Vector3.right, 24, 4, 10, 0);
                    c.Fan(new Vector2(12, -12), new Vector2(12, -12), Vector3.forward, 24, 4, 10, 0);
                    c.Fan(new Vector2(12, 12), new Vector2(12, 12), Vector3.left, 24, 4, 10, 0);
                    c.Fan(new Vector2(-12, 12), new Vector2(-12, 12), Vector3.back, 24, 4, 10, 0);
                    c.AreaCircle(0, 0, 4);
                    // 風の環の中(壁にかぶせる) / 隅の扇風機にかぶせる
                    c.AreaRect(0, 13, 6, 3);
                    c.AreaRect(0, -13, 6, 3);
                    c.AreaRect(13, 0, 3, 6);
                    c.AreaRect(-13, 0, 3, 6);
                    c.AreaCircle(12, 12, 2);
                    c.AreaCircle(-12, -12, 2);
                    c.Spawns(new Vector2(-6, -6), new Vector2(6, -6), new Vector2(-6, 6), new Vector2(6, 6));
                });

            Add("バンパー迷路", 28,
                "バンパーを格子状に敷き詰めた闘技場。補給所は東西の端。",
                "どこに撃ってもどこかのバンパーにはじかれ、弾の行方がほとんど読めない。狙って当てるより、数を撃って跳弾を当てる手数勝負になる。補給所の東西を行き来するには迷路を抜ける必要があり、移動中に跳弾を受ける事故が多発する。",
                c =>
                {
                    c.Arena(0, 0, 30, 24, true, true, true, true);
                    foreach (int x in new[] { -8, -4, 0, 4, 8 })
                    {
                        foreach (int z in new[] { -6, 0, 6 }) c.Bumper(x, z, 1.2f);
                    }
                    c.AreaRect(13.5f, 0, 4, 14);
                    c.AreaRect(-13.5f, 0, 4, 14);
                    c.AreaCircle(2, 0, 1.8f);
                    c.AreaRect(0, 11.5f, 6, 3);
                    c.AreaRect(0, -11.5f, 6, 3);
                    c.AreaCircle(4, 3, 1.5f);
                    c.AreaCircle(-4, -3, 1.5f);
                    c.Spawns(new Vector2(-6, -10), new Vector2(6, -10), new Vector2(-6, 10), new Vector2(6, 10));
                });

            Add("二本橋", 26,
                "東西の陣地を二本の橋でつないだステージ。橋の間の柱に立つ扇風機が、橋の上へ横風を送る。",
                "橋を渡ると横風で奈落側へ押されるので、渡るだけで危険。補給所は東西の陣地にあり、自陣で積み木を集めて対岸を撃つ撃ち合いが基本。横風で曲がる弾を橋の上の相手に当てる、風を利用した狙撃が決め手になる。",
                c =>
                {
                    c.Arena(-10, 0, 12, 16, true, true, false, true);
                    c.Arena(10, 0, 12, 16, true, true, true, false);
                    c.Floor(0, 5, 8, 3);
                    c.Floor(0, -5, 8, 3);
                    c.Floor(0, 0, 2, 2.4f);
                    c.Fan(new Vector2(0, 0.6f), new Vector2(0, 0.6f), Vector3.forward, 7, 8, 18, 0);
                    c.Fan(new Vector2(0, -0.6f), new Vector2(0, -0.6f), Vector3.back, 7, 8, 18, 0);
                    c.AreaRect(-10, 0, 6, 10);
                    c.AreaRect(10, 0, 6, 10);
                    // 橋(両側の奈落へはみ出す) / 中央の柱の扇風機にかぶせる / 壁にかぶせる
                    c.AreaRect(0, 5, 6, 4);
                    c.AreaRect(0, -5, 6, 4);
                    c.AreaRect(-4.5f, 0, 3, 4);
                    c.AreaRect(-10, 8, 6, 2.5f);
                    c.AreaRect(10, -8, 6, 2.5f);
                    c.Spawns(new Vector2(-14.5f, -6), new Vector2(-14.5f, 6), new Vector2(14.5f, -6), new Vector2(14.5f, 6));
                });

            Add("回転決闘場", 18,
                "壁のない小さな舞台の中央に回転台、四隅にバンパー。",
                "足元の回転台に乗ると流されて位置がずれ、四隅のバンパーにはじかれると場外へ放り出される。逃げ場のない狭い舞台で、回転台の流れを利用して相手をバンパーや縁へ運ぶ、押し出し合いの短期決戦になる。",
                c =>
                {
                    c.Arena(0, 0, 20, 20, false, false, false, false);
                    c.Turntable(0, 0, 7, false, 50);
                    c.Bumper(-8, -8, 1.3f);
                    c.Bumper(8, -8, 1.3f);
                    c.Bumper(-8, 8, 1.3f);
                    c.Bumper(8, 8, 1.3f);
                    c.AreaCircle(0, 0, 3);
                    // 縁(奈落へはみ出す) / 隅のバンパーにかぶせる
                    c.AreaRect(0, 9.5f, 6, 2);
                    c.AreaRect(0, -9.5f, 6, 2);
                    c.AreaRect(9.5f, 0, 2, 6);
                    c.AreaRect(-9.5f, 0, 2, 6);
                    c.AreaCircle(8.6f, 5.6f, 1.5f);
                    c.AreaCircle(-8.6f, -5.6f, 1.5f);
                    c.Spawns(new Vector2(-6, -6), new Vector2(6, -6), new Vector2(-6, 6), new Vector2(6, 6));
                });

            Add("挟み撃ちの風", 22,
                "東西に長い闘技場の両端から、中央へ向かって扇風機が風を送る。",
                "両端の風が全員を中央へ押し寄せるので、離れて戦うのが難しい。中央の補給所に人と積み木が集まり、ステージで一番の密集戦になる。風に逆らって端へ逃げると動きが鈍るため、中央で戦い抜く体力勝負になる。",
                c =>
                {
                    c.Arena(0, 0, 36, 14, true, true, true, true);
                    c.Fan(new Vector2(-17, 0), new Vector2(-17, 0), Vector3.right, 16, 14, 10, 0);
                    c.Fan(new Vector2(17, 0), new Vector2(17, 0), Vector3.left, 16, 14, 10, 0);
                    c.AreaCircle(0, 0, 3);
                    // 壁にかぶせる / 両端の扇風機にかぶせる
                    c.AreaRect(-8, 6.5f, 5, 3);
                    c.AreaRect(8, 6.5f, 5, 3);
                    c.AreaRect(-8, -6.5f, 5, 3);
                    c.AreaRect(8, -6.5f, 5, 3);
                    c.AreaCircle(-15.5f, 0, 1.8f);
                    c.AreaCircle(15.5f, 0, 1.8f);
                    c.Spawns(new Vector2(-14, -4), new Vector2(-14, 4), new Vector2(14, -4), new Vector2(14, 4));
                });

            Add("歯車工場", 28,
                "歯車のように噛み合う三つの回転台。両端が時計回り、中央が反時計回りで、接する所の速さが揃っている。",
                "積み木は台から台へ受け渡されながら8の字を描くように流れていく。台の境目をまたぐ弾は曲がる向きが途中で変わり、軌道が蛇行する。三つの補給所はそれぞれ台の中心にあり、流れを読んで先回りする判断力が試される。",
                c =>
                {
                    c.Arena(0, 0, 32, 24, true, true, true, true);
                    c.Turntable(-9, 0, 5, true, 48);
                    c.Turntable(0, 0, 4, false, 60);
                    c.Turntable(9, 0, 5, true, 48);
                    c.AreaCircle(-9, 0, 2.5f);
                    c.AreaCircle(0, 0, 2);
                    c.AreaCircle(9, 0, 2.5f);
                    c.AreaRect(0, 11, 8, 3);
                    c.AreaRect(0, -11, 8, 3);
                    c.AreaRect(15.5f, 0, 3, 6);
                    c.AreaRect(-15.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-12, -9), new Vector2(12, -9), new Vector2(-12, 9), new Vector2(12, 9));
                });

            Add("外周回廊", 26,
                "中央に大穴が空いた口の字形の回廊。内側の縁は奈落、穴の四隅の近くにバンパー。",
                "回廊は一周できるので、追いかけっこと回り込みが起きやすい。内側の縁で弾を避けると穴へ落ちる危険があり、バンパーにはじかれる場所では特に注意が必要。補給所は各辺の中央にあり、角を曲がった先で鉢合わせる遭遇戦が多い。",
                c =>
                {
                    c.Floor(0, 11, 32, 10);
                    c.Floor(0, -11, 32, 10);
                    c.Floor(-11, 0, 10, 12);
                    c.Floor(11, 0, 10, 12);
                    c.Wall(0, 15.5f, 32, 1);
                    c.Wall(0, -15.5f, 32, 1);
                    c.Wall(15.5f, 0, 1, 30);
                    c.Wall(-15.5f, 0, 1, 30);
                    c.Bumper(-8.5f, -8.5f, 1.3f);
                    c.Bumper(8.5f, -8.5f, 1.3f);
                    c.Bumper(-8.5f, 8.5f, 1.3f);
                    c.Bumper(8.5f, 8.5f, 1.3f);
                    // 内側の縁(大穴へはみ出す) / 穴の四隅のバンパーにかぶせる
                    c.AreaRect(0, 7.5f, 8, 4);
                    c.AreaRect(0, -7.5f, 8, 4);
                    c.AreaRect(7.5f, 0, 4, 8);
                    c.AreaRect(-7.5f, 0, 4, 8);
                    c.AreaCircle(10, 10, 2);
                    c.AreaCircle(-10, 10, 2);
                    c.AreaCircle(10, -10, 2);
                    c.AreaCircle(-10, -10, 2);
                    c.Spawns(new Vector2(-12, -12), new Vector2(12, -12), new Vector2(-12, 12), new Vector2(12, 12));
                });

            Add("嵐の目", 26,
                "中央に高速の回転台、四隅の扇風機が中央へ向けて風を送る。補給所は各辺の中央の無風地帯。",
                "風が全員を中央の回転台へ引き寄せ、台の上では高速回転で弾も体も大きく流される。補給所は風の当たらない外側にあるので、外で積み木を集め、中央へ流されてきた相手を狙うのが定石。台の上での混戦に巻き込まれるかどうかが分かれ目。",
                c =>
                {
                    c.Arena(0, 0, 30, 30, true, true, true, true);
                    c.Turntable(0, 0, 6, true, 70);
                    c.Fan(new Vector2(-13, -13), new Vector2(-13, -13), new Vector3(1, 0, 1), 12, 4, 12, 0);
                    c.Fan(new Vector2(13, -13), new Vector2(13, -13), new Vector3(-1, 0, 1), 12, 4, 12, 0);
                    c.Fan(new Vector2(13, 13), new Vector2(13, 13), new Vector3(-1, 0, -1), 12, 4, 12, 0);
                    c.Fan(new Vector2(-13, 13), new Vector2(-13, 13), new Vector3(1, 0, -1), 12, 4, 12, 0);
                    c.AreaCircle(0, 11, 2);
                    c.AreaCircle(0, -11, 2);
                    c.AreaCircle(11, 0, 2);
                    c.AreaCircle(-11, 0, 2);
                    // 中央の回転台 / 隅の扇風機にかぶせる
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(11.5f, -11.5f, 2.5f);
                    c.AreaCircle(-11.5f, 11.5f, 2.5f);
                    c.Spawns(new Vector2(-8, -8), new Vector2(8, -8), new Vector2(-8, 8), new Vector2(8, 8));
                });

            //----------------------------------------
            // デバッグステージ(DebugStage21〜30)。追加ギミック(せり上がり塀・加速床/減速床・移動床・ワープゲート・
            // シューターレーン・回転砲台)と、元からあるギミックを組み合わせたステージ
            // 21〜28 には背景(部室・運動場・道場・スタジアム・ゲレンデ・客船のデッキ・遺跡・宇宙ステーション)を付ける
            //----------------------------------------

            Add("波打つ防波堤", 26,
                "南北の陣地を、東西に一列に並んだせり上がり塀が仕切る。塀は西から東へ波のように順番に立ち上がる。四隅寄りにバンパー。",
                "塀が下がっている所だけが通り道になり、その切れ目は西から東へ流れていく。塀が立っている間は弾が跳ね返るので、切れ目を狙って撃ち込むか、塀の上に乗って高台から撃つかの駆け引きになる。切れ目を追って走ると、バンパーにはじかれて塀の前に押し戻されることもある。",
                c =>
                {
                    c.Arena(0, 0, 28, 24, true, true, true, true);
                    for (int i = 0; i < 13; i++) c.RisingWall(-12 + i * 2, 0, new Vector2(2, 1.2f), i * 0.25f);
                    c.Bumper(-8, 6, 1.2f);
                    c.Bumper(8, 6, 1.2f);
                    c.Bumper(-8, -6, 1.2f);
                    c.Bumper(8, -6, 1.2f);
                    c.AreaCircle(0, 6, 2.5f);
                    c.AreaCircle(0, -6, 2.5f);
                    // 四隅(壁にかぶせる)
                    c.AreaRect(-12, 10.5f, 4, 3);
                    c.AreaRect(12, 10.5f, 4, 3);
                    c.AreaRect(-12, -10.5f, 4, 3);
                    c.AreaRect(12, -10.5f, 4, 3);
                    c.Spawns(new Vector2(-11, 4), new Vector2(11, -4), new Vector2(-4, -9), new Vector2(4, 9));
                }).Backdrop = BackdropBuilder.kHarborRealId;

            Add("加速サーキット", 26,
                "中央の回転台を囲む周回路。各辺の中央に加速床、四隅に減速床が置かれている。",
                "加速床で一気に速くなった体と弾は、隅の減速床でがくんと落ちる。速さの変わり目で相手との距離が急に縮まったり開いたりするので、周回の流れを読んで待ち伏せるのが強い。中央の回転台に飛び込んだ弾は曲がりながら飛び出し、思わぬ方向から飛んでくる。",
                c =>
                {
                    c.MaxGimmickTypes = 3;
                    c.Arena(0, 0, 30, 30, true, true, true, true);
                    c.Turntable(0, 0, 5, true, 45);
                    c.SpeedFloor(0, 10, new Vector2(3, 3), true);
                    c.SpeedFloor(10, 0, new Vector2(3, 3), true);
                    c.SpeedFloor(0, -10, new Vector2(3, 3), true);
                    c.SpeedFloor(-10, 0, new Vector2(3, 3), true);
                    c.SpeedFloor(10, 10, new Vector2(3, 3), false);
                    c.SpeedFloor(-10, 10, new Vector2(3, 3), false);
                    c.SpeedFloor(10, -10, new Vector2(3, 3), false);
                    c.SpeedFloor(-10, -10, new Vector2(3, 3), false);
                    c.AreaCircle(0, 0, 2.5f);
                    // 各辺の壁にかぶせる
                    c.AreaRect(0, 13, 6, 3);
                    c.AreaRect(0, -13, 6, 3);
                    c.AreaRect(13, 0, 3, 6);
                    c.AreaRect(-13, 0, 3, 6);
                    c.AreaCircle(7, 0, 1.5f);
                    c.Spawns(new Vector2(-6, 6), new Vector2(6, 6), new Vector2(-6, -6), new Vector2(6, -6));
                }).Backdrop = BackdropBuilder.kSchoolyardRealId;

            Add("渡し舟の大河", 24,
                "南北に流れる大河(奈落)で東西の岸が分かれ、二艘の木のパレットが岸の間を往復する。河の中央に小島。両岸の扇風機が河へ向けて風を送る。",
                "対岸へ渡る手段はパレットだけで、乗っている間は逃げ場がない。岸の扇風機は河へ向けて吹くので、岸の端で撃ち合うと風に押されて河へ落ちる。小島の補給所は危険だが積み木が湧きやすく、パレットの往復に合わせて乗り込むタイミングが勝負。",
                c =>
                {
                    c.Arena(-10, 0, 12, 24, true, true, false, true);
                    c.Arena(10, 0, 12, 24, true, true, true, false);
                    c.Floor(0, 0, 3, 3);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.0f, 1.2f, new Vector2(-2.5f, 7), new Vector2(2.5f, 7));
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.0f, 1.2f, new Vector2(2.5f, -7), new Vector2(-2.5f, -7));
                    c.Fan(new Vector2(-15, 0), new Vector2(-15, 0), Vector3.right, 10, 4, 10, 0);
                    c.Fan(new Vector2(15, 0), new Vector2(15, 0), Vector3.left, 10, 4, 10, 0);
                    c.AreaRect(-10, 8, 6, 4);
                    c.AreaRect(-10, -8, 6, 4);
                    c.AreaRect(10, 8, 6, 4);
                    c.AreaRect(10, -8, 6, 4);
                    c.AreaCircle(0, 0, 1.2f);
                    // 扇風機の前
                    c.AreaCircle(-11, 0, 1.5f);
                    c.AreaCircle(11, 0, 1.5f);
                    c.Spawns(new Vector2(-13, 4), new Vector2(-13, -4), new Vector2(13, 4), new Vector2(13, -4));
                }).Backdrop = kDojoBackdrop;

            Add("ワープ群島", 24,
                "奈落に浮かぶ四つの島。橋はなく、島の間はワープゲートでしか行き来できない。各島の中央にバンパー。",
                "内側の角のゲート(グループ0)はどの島へ飛ぶかランダム、外側の角のゲートはプレイヤーだけを対角の島へ送る。積み木は内側のゲートでしか運べないので、島ごとの積み木の偏りが生まれる。ゲートから出た直後を狙い撃ちされやすく、出口の光を見て待ち伏せる・逃げる駆け引きが中心になる。",
                c =>
                {
                    c.Arena(8, 8, 10, 10, true, false, true, false);
                    c.Arena(-8, 8, 10, 10, true, false, false, true);
                    c.Arena(8, -8, 10, 10, false, true, true, false);
                    c.Arena(-8, -8, 10, 10, false, true, false, true);
                    foreach (var p in new[] { new Vector2(8, 8), new Vector2(-8, 8), new Vector2(8, -8), new Vector2(-8, -8) }) c.Bumper(p.x, p.y, 1.2f);
                    // 内側の角: どこへ飛ぶか分からないゲート(どちらも・ランダム)
                    c.WarpGate(5.5f, 5.5f, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-5.5f, 5.5f, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(5.5f, -5.5f, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-5.5f, -5.5f, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    // 外側の角: 対角の島へ(プレイヤーのみ)
                    c.WarpGate(10.5f, 10.5f, 0, 1, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-10.5f, -10.5f, 0, 1, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-10.5f, 10.5f, 0, 2, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(10.5f, -10.5f, 0, 2, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.AreaCircle(11, 6, 1.5f);
                    c.AreaCircle(-11, 6, 1.5f);
                    c.AreaCircle(11, -6, 1.5f);
                    c.AreaCircle(-11, -6, 1.5f);
                    c.AreaCircle(6, 11, 1.5f);
                    c.AreaCircle(-6, -11, 1.5f);
                    c.Spawns(new Vector2(5, 9), new Vector2(-9, 5), new Vector2(9, -5), new Vector2(-5, -9));
                }).Backdrop = kStadiumBackdrop;

            Add("砲台の砦", 26,
                "東西に向かい合う二基の回転砲台が首を振りながら積み木を撃ち出す。中央の南北の線には、波のように立ち上がるせり上がり塀。",
                "砲台は持ち主なしの弾を扇状にばらまくので、誰の手柄にもならない流れ弾が常に飛び交う。中央の塀が立っている間は反対側の砲台の弾が防がれ、下がった所からは弾が抜けてくる。塀の動きを見て、砲台の弾から身を隠しつつ積み木を集める立ち回りが求められる。",
                c =>
                {
                    c.Arena(0, 0, 30, 26, true, true, true, true);
                    c.Cannon(-8, 0, 90, TumikiCannon.RotationMode.Swing, 1, 3);
                    c.Cannon(8, 0, 270, TumikiCannon.RotationMode.Swing, 1, 3);
                    for (int i = 0; i < 10; i++) c.RisingWall(0, -9 + i * 2, new Vector2(1.2f, 2), i * 0.3f);
                    c.AreaCircle(-8, 8, 2);
                    c.AreaCircle(8, 8, 2);
                    c.AreaCircle(-8, -8, 2);
                    c.AreaCircle(8, -8, 2);
                    // 東西の壁にかぶせる
                    c.AreaRect(-13, 0, 3, 6);
                    c.AreaRect(13, 0, 3, 6);
                    c.Spawns(new Vector2(-4, 5), new Vector2(4, -5), new Vector2(-4, -5), new Vector2(4, 5));
                }).Backdrop = kSlopeBackdrop;

            Add("シューター回廊", 26,
                "四隅のシューターレーンが、中央の回転台へ向けて斜めに積み木を撃ち出す。",
                "レーンに積み木を運べば必ず中央へ向けて飛ぶが、回転台の上を通ると弾道が曲がり、どこへ抜けるかは回転の向き次第。落ちていた積み木は持ち主なしで飛ぶので、自分で殴った積み木をレーンへ打ち込むと手柄を保ったまま撃ち出せる。レーンの前に立つと流れ弾の通り道になるので注意。",
                c =>
                {
                    c.Arena(0, 0, 32, 24, true, true, true, true);
                    c.Turntable(0, 0, 4, true, 50);
                    c.ShooterLane(-12, -8, 45, new Vector2(2.5f, 3));
                    c.ShooterLane(12, 8, 225, new Vector2(2.5f, 3));
                    c.ShooterLane(12, -8, 315, new Vector2(2.5f, 3));
                    c.ShooterLane(-12, 8, 135, new Vector2(2.5f, 3));
                    c.AreaCircle(0, 0, 2);
                    // 南北・東西の壁にかぶせる
                    c.AreaRect(0, 10, 8, 3);
                    c.AreaRect(0, -10, 8, 3);
                    c.AreaRect(14.5f, 0, 3, 6);
                    c.AreaRect(-14.5f, 0, 3, 6);
                    c.AreaCircle(7, 0, 1.5f);
                    c.Spawns(new Vector2(-7, 4), new Vector2(7, -4), new Vector2(-7, -4), new Vector2(7, 4));
                }).Backdrop = kCruiseBackdrop;

            Add("氷と泥の庭", 26,
                "加速床と減速床が市松模様に並ぶ庭。中央に大きなバンパー、四隅に小さなバンパー。",
                "加速床(オレンジ)を踏むと体も弾も一気に速くなり、減速床(青緑)では泥にはまったように遅くなる。止まっている積み木も加速床の上では向いている方向へ走り出すので、床の色を見て積み木の行き先を読む必要がある。中央のバンパーにはじかれて加速床へ飛び込むと、そのまま壁まで滑っていく。",
                c =>
                {
                    c.MaxGimmickTypes = 3;
                    c.Arena(0, 0, 28, 28, true, true, true, true);
                    c.SpeedFloor(6, 6, new Vector2(4, 4), true);
                    c.SpeedFloor(-6, 6, new Vector2(4, 4), true);
                    c.SpeedFloor(6, -6, new Vector2(4, 4), true);
                    c.SpeedFloor(-6, -6, new Vector2(4, 4), true);
                    c.SpeedFloor(0, 8, new Vector2(3, 3), false);
                    c.SpeedFloor(0, -8, new Vector2(3, 3), false);
                    c.SpeedFloor(8, 0, new Vector2(3, 3), false);
                    c.SpeedFloor(-8, 0, new Vector2(3, 3), false);
                    c.Bumper(0, 0, 1.6f);
                    c.Bumper(11, 11, 1.2f);
                    c.Bumper(-11, 11, 1.2f);
                    c.Bumper(11, -11, 1.2f);
                    c.Bumper(-11, -11, 1.2f);
                    c.AreaCircle(0, 4, 1.5f);
                    c.AreaCircle(0, -4, 1.5f);
                    c.AreaCircle(4, 0, 1.5f);
                    c.AreaCircle(-4, 0, 1.5f);
                    // 南北の壁にかぶせる
                    c.AreaRect(0, 12.5f, 6, 2);
                    c.AreaRect(0, -12.5f, 6, 2);
                    c.Spawns(new Vector2(-11, 4), new Vector2(11, -4), new Vector2(4, 11), new Vector2(-4, -11));
                }).Backdrop = kRuinsBackdrop;

            Add("流れる足場の工場", 26,
                "中央に四角い大穴が空いた工場。穴の中を二枚のパレットが同じ向きに周回し、外周の四隅のシューターレーンが壁沿いに時計回りに積み木を送る。",
                "外周の積み木はレーンからレーンへと時計回りに運ばれ続け、レーンの先に立つ相手を襲う。穴を突っ切るにはパレットに乗るしかなく、周回のタイミングを外すと奈落へ落ちる。パレットの上から外周の相手を撃つか、外周を回って積み木を集めるかの選択になる。",
                c =>
                {
                    // 遊べる範囲 32×32m。中央 12×12m の穴を残して床を並べ、四方に壁
                    c.Floor(0, 11.5f, 34, 11);
                    c.Floor(0, -11.5f, 34, 11);
                    c.Floor(-11.5f, 0, 11, 12);
                    c.Floor(11.5f, 0, 11, 12);
                    c.Wall(0, 16.5f, 34, 1);
                    c.Wall(0, -16.5f, 34, 1);
                    c.Wall(16.5f, 0, 1, 32);
                    c.Wall(-16.5f, 0, 1, 32);
                    // 同じ経路・同じ速さで、反対側から周回を始める(ぶつからない)
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.Loop, 2.5f, 1.0f,
                        new Vector2(-4.5f, -4.5f), new Vector2(4.5f, -4.5f), new Vector2(4.5f, 4.5f), new Vector2(-4.5f, 4.5f));
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.Loop, 2.5f, 1.0f,
                        new Vector2(4.5f, 4.5f), new Vector2(-4.5f, 4.5f), new Vector2(-4.5f, -4.5f), new Vector2(4.5f, -4.5f));
                    c.ShooterLane(-12, -12, 0, new Vector2(2.5f, 3));
                    c.ShooterLane(-12, 12, 90, new Vector2(2.5f, 3));
                    c.ShooterLane(12, 12, 180, new Vector2(2.5f, 3));
                    c.ShooterLane(12, -12, 270, new Vector2(2.5f, 3));
                    c.AreaRect(0, 11, 8, 3);
                    c.AreaRect(0, -11, 8, 3);
                    c.AreaRect(11, 0, 3, 8);
                    c.AreaRect(-11, 0, 3, 8);
                    c.AreaCircle(14, 8, 1.5f);
                    c.AreaCircle(-14, -8, 1.5f);
                    c.Spawns(new Vector2(-9, 9), new Vector2(9, 9), new Vector2(-9, -9), new Vector2(9, -9));
                }).Backdrop = kSpaceBackdrop;

            Add("嵐のワープ", 24,
                "東西に長い闘技場。両端の扇風機が南北に往復しながら中央へ風を送る。四隅寄りにどちらも送るワープゲート、南北の中央に積み木だけを送り向きを反転させるゲート。",
                "風に押されてゲートへ流され、思わぬ場所へ飛ばされるのがこのステージの事故の元。南北の積み木専用ゲートはゲートの向きを基準に回すので、北のゲートに飛び込んだ弾は南のゲートから反対向きに飛び出す。風の切れ目とゲートの位置を覚えれば、遠くの相手を奇襲できる。",
                c =>
                {
                    c.Arena(0, 0, 34, 20, true, true, true, true);
                    c.Fan(new Vector2(-16, 6), new Vector2(-16, -6), Vector3.right, 14, 4, 12, 2);
                    c.Fan(new Vector2(16, -6), new Vector2(16, 6), Vector3.left, 14, 4, 12, 2);
                    c.WarpGate(-8, 6, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(8, 6, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-8, -6, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(8, -6, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(0, 7, 0, 1, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.WarpGate(0, -7, 180, 1, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(-4, 0, 1.2f);
                    // 四隅(壁にかぶせる)
                    c.AreaRect(-12, 8.5f, 4, 2);
                    c.AreaRect(12, 8.5f, 4, 2);
                    c.AreaRect(-12, -8.5f, 4, 2);
                    c.AreaRect(12, -8.5f, 4, 2);
                    c.Spawns(new Vector2(-4, 4), new Vector2(4, -4), new Vector2(4, 4), new Vector2(-4, -4));
                });

            Add("総力戦の闘技場", 28,
                "中央の回転砲台を、交互に立ち上がるせり上がり塀が囲む。四隅には加速床。",
                "砲台から扇状にばらまかれる積み木は、塀が下がっている面からしか外へ出てこない。塀が上がると中の積み木は閉じ込められ、塀の上は砲台を見下ろす高台になる。四隅の加速床で勢いをつけた弾や体が中央へ飛び込み、砲台のまわりは常に乱戦になる。",
                c =>
                {
                    c.MaxGimmickTypes = 3;
                    c.Arena(0, 0, 30, 30, true, true, true, true);
                    c.Cannon(0, 0, 0, TumikiCannon.RotationMode.Spin, 1, 4);
                    // 砲台を囲む塀(北・南は横長、東・西は縦長)。隣どうしで開始をずらして交互に立ち上がる
                    c.RisingWall(-2, 5, new Vector2(2, 1), 0.0f);
                    c.RisingWall(2, 5, new Vector2(2, 1), 2.0f);
                    c.RisingWall(5, 2, new Vector2(1, 2), 4.0f);
                    c.RisingWall(5, -2, new Vector2(1, 2), 6.0f);
                    c.RisingWall(2, -5, new Vector2(2, 1), 0.0f);
                    c.RisingWall(-2, -5, new Vector2(2, 1), 2.0f);
                    c.RisingWall(-5, -2, new Vector2(1, 2), 4.0f);
                    c.RisingWall(-5, 2, new Vector2(1, 2), 6.0f);
                    c.SpeedFloor(10, 10, new Vector2(3, 3), true);
                    c.SpeedFloor(-10, 10, new Vector2(3, 3), true);
                    c.SpeedFloor(10, -10, new Vector2(3, 3), true);
                    c.SpeedFloor(-10, -10, new Vector2(3, 3), true);
                    // 各辺の壁にかぶせる
                    c.AreaRect(0, 12.5f, 8, 3);
                    c.AreaRect(0, -12.5f, 8, 3);
                    c.AreaRect(12.5f, 0, 3, 8);
                    c.AreaRect(-12.5f, 0, 3, 8);
                    c.AreaCircle(0, 8, 1.5f);
                    c.AreaCircle(0, -8, 1.5f);
                    c.Spawns(new Vector2(-8, 3), new Vector2(8, -3), new Vector2(3, 8), new Vector2(-3, -8));
                });

            //----------------------------------------
            // デバッグステージ(DebugStage31〜70)。背景のテーマごとに5つずつ
            // 31〜35 部室 / 36〜40 運動場 / 41〜45 道場 / 46〜50 スタジアム / 51〜55 ゲレンデ /
            // 56〜60 豪華客船のデッキ / 61〜65 遺跡 / 66〜70 宇宙ステーション
            // 形はテーマの再現より遊びやすさを優先する
            //  ・遊べる範囲は 26〜30×18〜24m ほどに収め、すぐに撃ち合いになるようにする
            //  ・どのステージにも、落ちる場所(穴・壁のない縁)か押し出す仕掛けを入れる
            //  ・足場は地続きにする。穴を渡る移動床は、穴の幅いっぱいの「動く橋」にする(遠く離れた足場は作らない)
            //  ・積み木が多く湧く場所ほど危ない所に置き、取りに行くかどうかの駆け引きを作る
            //----------------------------------------

            // 部室(DebugStage31〜35)。背景: Clubroom

            Add("長机の会議", 24,
                "部室の長机が二本、東西に並ぶ。机の間は、両端の仕切り(せり上がり塀)が閉じると会議室になる。東西の端にボールのようなバンパー。",
                "両端の仕切りは時間をずらして閉じるので、会議室はいつもどちらか一方からだけ入れる。中の補給所は守りやすいが、開いている側から撃ち込まれる。仕切りが上がる瞬間に中にいれば閉じこもれ、乗っていれば机より高い所から撃ち下ろせる。東西のバンパーは、外を回る相手を会議室の入口へはじき返す。",
                c =>
                {
                    c.Arena(0, 0, 26, 20, true, true, true, true);
                    c.Wall(0, 3.5f, 10, 1);
                    c.Wall(0, -3.5f, 10, 1);
                    c.RisingWall(-5.5f, 0, new Vector2(1, 6), 0.0f);
                    c.RisingWall(5.5f, 0, new Vector2(1, 6), 4.0f);
                    c.Bumper(-10, 0, 1.2f);
                    c.Bumper(10, 0, 1.2f);
                    c.AreaCircle(0, 0, 2.2f);
                    // 南北の壁にかぶせる / 四隅
                    c.AreaRect(0, 8.5f, 8, 3);
                    c.AreaRect(0, -8.5f, 8, 3);
                    c.AreaCircle(-10.5f, 6, 1.2f);
                    c.AreaCircle(10.5f, -6, 1.2f);
                    c.AreaCircle(-10.5f, -6, 1.2f);
                    c.AreaCircle(10.5f, 6, 1.2f);
                    c.Spawns(new Vector2(-7, 7), new Vector2(7, -7), new Vector2(-7, -7), new Vector2(7, 7));
                }).Backdrop = kClubroomBackdrop;

            Add("ロッカーの迷路", 24,
                "風車の羽のように四枚のロッカー(壁)が中央を囲む部室。北の通路には北西の扇風機が東へ、南の通路には南東の扇風機が西へ風を送る。",
                "ロッカーの切れ目は風車のようにずれているので、真ん中へはどの方向からも斜めに入ることになり、跳弾で死角から狙える。南北の通路は風に乗ると速く走れて弾も伸びるが、補給所で立ち止まると流される。東西のバンパーは通路の出口で待つ相手をはじき出す。",
                c =>
                {
                    c.Arena(0, 0, 28, 20, true, true, true, true);
                    c.Wall(-3, 4, 6, 1);
                    c.Wall(4, 3, 1, 6);
                    c.Wall(3, -4, 6, 1);
                    c.Wall(-4, -3, 1, 6);
                    c.Fan(new Vector2(-13, 7.5f), new Vector2(-13, 7.5f), Vector3.right, 20, 3, 9, 0);
                    c.Fan(new Vector2(13, -7.5f), new Vector2(13, -7.5f), Vector3.left, 20, 3, 9, 0);
                    c.Bumper(-9, -2, 1.2f);
                    c.Bumper(9, 2, 1.2f);
                    c.AreaCircle(0, 0, 1.8f);
                    // 風の通路(南北の壁にかぶせる) / 東西の壁にかぶせる
                    c.AreaRect(0, 8.5f, 6, 2.5f);
                    c.AreaRect(0, -8.5f, 6, 2.5f);
                    c.AreaRect(-12.5f, 2, 2, 4);
                    c.AreaRect(12.5f, -2, 2, 4);
                    c.AreaCircle(-7, 5, 1.0f);
                    c.AreaCircle(7, -5, 1.0f);
                    c.Spawns(new Vector2(-11, 6), new Vector2(11, -6), new Vector2(-11, -6), new Vector2(11, 6));
                }).Backdrop = kClubroomBackdrop;

            Add("回る事務椅子", 24,
                "東西に壁のない部室。北西と南東に事務椅子のような逆回りの回転台、残りの二か所にバンパー。",
                "回転台は東西の崖のほうへ向けて回るので、上に乗った体も積み木も縁へ運ばれていく。回転台の上の補給所で拾っている間に撃たれると、回転の勢いのまま崖から落ちる。バンパーにはじかれた体が回転台に乗ると、さらに外へ振り出される。",
                c =>
                {
                    c.Arena(0, 0, 24, 22, true, true, false, false);
                    c.Turntable(-5, 4, 3.5f, true, 50);
                    c.Turntable(5, -4, 3.5f, false, 50);
                    c.Bumper(5, 5, 1.3f);
                    c.Bumper(-5, -5, 1.3f);
                    c.AreaCircle(-5, 4, 1.8f);
                    c.AreaCircle(5, -4, 1.8f);
                    c.AreaCircle(0, 0, 1.5f);
                    // 南北の壁にかぶせる / 東西の崖の外へはみ出す
                    c.AreaRect(0, 10, 6, 2);
                    c.AreaRect(0, -10, 6, 2);
                    c.AreaRect(11, 0, 3, 5);
                    c.AreaRect(-11, 0, 3, 5);
                    c.Spawns(new Vector2(-9, -8), new Vector2(9, 8), new Vector2(9, -8), new Vector2(-9, 8));
                }).Backdrop = kClubroomBackdrop;

            Add("窓からの風", 22,
                "南の壁の中央だけが開いた窓になっている部室。北の壁際の扇風機が東西へ往復しながら、窓へ向けて風を送る。窓の前にバンパーが二つ。",
                "風は窓へ向けて吹くので、窓の前で撃ち合うと押し出されて落ちる。窓の両脇は壁が残っていて、風を受けても落ちない安全地帯。窓の前の補給所は積み木が多いが、バンパーにはじかれて風に乗ると窓の外へ一直線。扇風機の往復を見て、風が来ない間に拾う。",
                c =>
                {
                    c.Arena(0, 0, 26, 18, true, false, true, true);
                    c.Wall(-9.5f, -8.5f, 7, 1);
                    c.Wall(9.5f, -8.5f, 7, 1);
                    c.Fan(new Vector2(-8, 8), new Vector2(8, 8), Vector3.back, 16, 4, 9, 2);
                    c.Bumper(-4, -3, 1.2f);
                    c.Bumper(4, -3, 1.2f);
                    // 窓の前(窓の外へはみ出す)
                    c.AreaRect(0, -7.5f, 8, 3);
                    c.AreaCircle(0, 0, 1.8f);
                    c.AreaCircle(-10.5f, -6, 1.2f);
                    c.AreaCircle(10.5f, -6, 1.2f);
                    // 東西の壁にかぶせる
                    c.AreaRect(-11.5f, 4, 2, 4);
                    c.AreaRect(11.5f, 4, 2, 4);
                    c.Spawns(new Vector2(-8, 5), new Vector2(8, 5), new Vector2(-8, -3), new Vector2(8, -3));
                }).Backdrop = kClubroomBackdrop;

            Add("抜けた床板", 24,
                "床板が抜けて中央に穴が空いた部室。穴の幅いっぱいの板(移動床)が東西に往復し、東西の端のワープゲートが互いにつながる。",
                "穴の南北の縁は補給所で、拾っているところを撃たれると穴へ落ちる。板は穴の東西の端まで届くので近道に使えるが、乗っている間は南北の縁から狙い撃ちされる。ワープゲートで反対側へ回り込めるものの、出口で待ち伏せされやすい。",
                c =>
                {
                    // 遊べる範囲 28×22m。中央 10×6m の穴を残して床を並べ、四方に壁
                    c.Floor(0, 7.5f, 30, 9);
                    c.Floor(0, -7.5f, 30, 9);
                    c.Floor(-10, 0, 10, 6);
                    c.Floor(10, 0, 10, 6);
                    c.Wall(0, 11.5f, 30, 1);
                    c.Wall(0, -11.5f, 30, 1);
                    c.Wall(14.5f, 0, 1, 24);
                    c.Wall(-14.5f, 0, 1, 24);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.0f, 1.2f, new Vector2(-3.55f, 0), new Vector2(3.55f, 0));
                    c.WarpGate(-11, 0, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(11, 0, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    // 穴の南北の縁
                    c.AreaRect(0, 4.5f, 8, 2.5f);
                    c.AreaRect(0, -4.5f, 8, 2.5f);
                    c.AreaCircle(-11, 8, 1.5f);
                    c.AreaCircle(11, -8, 1.5f);
                    c.AreaCircle(-7, 0, 1.0f);
                    c.AreaCircle(7, 0, 1.0f);
                    c.Spawns(new Vector2(-11, 4), new Vector2(11, -4), new Vector2(-6, -8), new Vector2(6, 8));
                }).Backdrop = kClubroomBackdrop;

            // 運動場(DebugStage36〜40)。背景: Ground

            Add("トラックの周回", 24,
                "内側のフィールドが奈落になった、東西に長いトラック。南北の直線に加速床、東西のカーブにバンパー。",
                "トラックの内側は奈落なので、直線で撃たれると内側へ落ちる。加速床で勢いのついた体はカーブのバンパーにはじかれ、内側の穴へ飛び込みかねない。内側の縁の補給所は積み木が多いが、取りに行くのは命がけ。外周の壁際を回って安全に集めるか、内側で勝負するか。",
                c =>
                {
                    // 遊べる範囲 32×20m。中央 16×6m の穴を残して床を並べ、四方に壁
                    c.Floor(0, 7, 34, 8);
                    c.Floor(0, -7, 34, 8);
                    c.Floor(-12.5f, 0, 9, 6);
                    c.Floor(12.5f, 0, 9, 6);
                    c.Wall(0, 10.5f, 34, 1);
                    c.Wall(0, -10.5f, 34, 1);
                    c.Wall(16.5f, 0, 1, 22);
                    c.Wall(-16.5f, 0, 1, 22);
                    c.SpeedFloor(0, 6.5f, new Vector2(10, 3), true);
                    c.SpeedFloor(0, -6.5f, new Vector2(10, 3), true);
                    c.Bumper(-12, 0, 1.4f);
                    c.Bumper(12, 0, 1.4f);
                    // 内側の穴の縁
                    c.AreaRect(0, 4, 8, 2);
                    c.AreaRect(0, -4, 8, 2);
                    // 東西の壁にかぶせる
                    c.AreaRect(-15, 0, 2, 4);
                    c.AreaRect(15, 0, 2, 4);
                    c.AreaCircle(-7, 8, 1.2f);
                    c.AreaCircle(7, -8, 1.2f);
                    c.Spawns(new Vector2(-11, 7), new Vector2(11, -7), new Vector2(-11, -7), new Vector2(11, 7));
                }).Backdrop = kGroundBackdrop;

            Add("玉入れのかご", 24,
                "東西に壁のない運動場。中央の回転砲台が玉入れのかごのように回りながら積み木を四方へばらまき、砲台を斜めに四つのバンパーが囲む。",
                "砲台からばらまかれた積み木の半分は東西の崖のほうへ転がっていく。崖際の補給所は積み木が多いが、バンパーにはじかれた体や流れ弾で落とされやすい。南北の壁際は安全だが積み木が少ない。砲台のそばで流れ弾を拾うか、崖際で稼ぐか。",
                c =>
                {
                    c.Arena(0, 0, 24, 24, true, true, false, false);
                    c.Cannon(0, 0, 0, TumikiCannon.RotationMode.Spin, 1, 3);
                    c.Bumper(-6, 6, 1.2f);
                    c.Bumper(6, 6, 1.2f);
                    c.Bumper(-6, -6, 1.2f);
                    c.Bumper(6, -6, 1.2f);
                    // 南北の壁にかぶせる / 東西の崖の外へはみ出す
                    c.AreaRect(0, 11, 6, 2);
                    c.AreaRect(0, -11, 6, 2);
                    c.AreaRect(11, 0, 3, 6);
                    c.AreaRect(-11, 0, 3, 6);
                    c.AreaCircle(0, 4.5f, 1.2f);
                    c.AreaCircle(0, -4.5f, 1.2f);
                    c.Spawns(new Vector2(-7.5f, 2), new Vector2(7.5f, -2), new Vector2(2, 7.5f), new Vector2(-2, -7.5f));
                }).Backdrop = kGroundBackdrop;

            Add("障害物走", 24,
                "東西に長いコース。中央の帯に5本のハードル(せり上がり塀)が並び、西から順に立ち上がる。南北の通路のあちこちにぬかるみ(減速床)。",
                "ハードルは跳んでも越えられない高さなので、立っている間は中央の帯が小部屋に区切られる。ハードルの間の補給所は、両隣が下がっている間だけ出入りできる。南北の通路は回り道だが、ぬかるみに足を取られると狙い撃ちされる。ハードルが上がる瞬間に乗っていれば、高台から撃ち下ろせる。",
                c =>
                {
                    c.Arena(0, 0, 32, 18, true, true, true, true);
                    for (int i = 0; i < 5; i++) c.RisingWall(-10 + i * 5, 0, new Vector2(1, 8), i * 0.6f);
                    c.SpeedFloor(-7.5f, 6, new Vector2(3, 3), false);
                    c.SpeedFloor(2.5f, 6, new Vector2(3, 3), false);
                    c.SpeedFloor(7.5f, -6, new Vector2(3, 3), false);
                    c.SpeedFloor(-2.5f, -6, new Vector2(3, 3), false);
                    // ハードルの間
                    c.AreaCircle(-7.5f, 0, 1.3f);
                    c.AreaCircle(-2.5f, 0, 1.3f);
                    c.AreaCircle(2.5f, 0, 1.3f);
                    c.AreaCircle(7.5f, 0, 1.3f);
                    // 東西の壁にかぶせる
                    c.AreaRect(-14.5f, 0, 3, 4);
                    c.AreaRect(14.5f, 0, 3, 4);
                    c.Spawns(new Vector2(-13, -6), new Vector2(13, 6), new Vector2(-13, 6), new Vector2(13, -6));
                }).Backdrop = kGroundBackdrop;

            Add("グラウンドの砂嵐", 24,
                "東西が崖のグラウンド。北の扇風機は東西に往復しながら南へ、南の扇風機は逆向きに往復しながら北へ砂嵐を吹きつける。中央に大きなバンパー。",
                "南北の風は往復の向きが逆なので、風の当たる場所が刻々と入れ替わる。風に押されながら中央のバンパーにはじかれると、東西の崖まで転がることも。崖際の補給所は積み木が多い代わりに落ちやすい。風の切れ目を読んで、崖際の相手を撃ち落とす。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, true, false, false);
                    c.Fan(new Vector2(-10, 10), new Vector2(10, 10), Vector3.back, 10, 4, 9, 1.5f);
                    c.Fan(new Vector2(10, -10), new Vector2(-10, -10), Vector3.forward, 10, 4, 9, 1.5f);
                    c.Bumper(0, 0, 1.6f);
                    // 東西の崖の外へはみ出す
                    c.AreaRect(13, 0, 3, 6);
                    c.AreaRect(-13, 0, 3, 6);
                    c.AreaCircle(0, 4, 1.2f);
                    c.AreaCircle(0, -4, 1.2f);
                    c.AreaCircle(-11, 7, 1.2f);
                    c.AreaCircle(11, -7, 1.2f);
                    c.Spawns(new Vector2(-7, 3), new Vector2(7, -3), new Vector2(-7, -5), new Vector2(7, 5));
                }).Backdrop = kGroundBackdrop;

            Add("リレーのバトンゾーン", 24,
                "中央の仕切りで南北のレーンに分かれたコース。仕切りは真ん中と両端が切れている。四隅のシューターレーンが積み木を隅から隅へリレーし、仕切りの切れ目の南北にバンパー。",
                "レーンに乗った積み木はバトンのように隅から隅へ受け渡され、レーンの上を一直線に走る。仕切りの真ん中の切れ目は南北を行き来する近道だが、両側のバンパーにはじかれやすい。自分で殴った積み木をリレーに乗せれば、遠くの相手を狙える。",
                c =>
                {
                    c.Arena(0, 0, 30, 18, true, true, true, true);
                    c.Wall(-6.5f, 0, 9, 1);
                    c.Wall(6.5f, 0, 9, 1);
                    c.ShooterLane(-13, 4.5f, 90, new Vector2(2.5f, 3));
                    c.ShooterLane(13, 4.5f, 180, new Vector2(2.5f, 3));
                    c.ShooterLane(13, -4.5f, 270, new Vector2(2.5f, 3));
                    c.ShooterLane(-13, -4.5f, 0, new Vector2(2.5f, 3));
                    c.Bumper(0, 4.5f, 1.0f);
                    c.Bumper(0, -4.5f, 1.0f);
                    c.AreaCircle(-6, 4.5f, 1.5f);
                    c.AreaCircle(6, -4.5f, 1.5f);
                    // 南北の壁にかぶせる / 仕切りの東西の切れ目
                    c.AreaRect(0, 8, 6, 2);
                    c.AreaRect(0, -8, 6, 2);
                    c.AreaRect(-13.5f, 0, 2, 2.5f);
                    c.AreaRect(13.5f, 0, 2, 2.5f);
                    c.Spawns(new Vector2(-8, -5), new Vector2(8, 5), new Vector2(4, -6), new Vector2(-4, 6));
                }).Backdrop = kGroundBackdrop;

            // 道場(DebugStage41〜45)。背景: Dojo

            Add("畳の土俵", 22,
                "壁のない小さな畳の上。中央に回転台の土俵、そのまわりの斜め四方にバンパー。",
                "どの縁も崖なので、はじかれる・押し出されるがそのまま脱落につながる。狭いので最初から撃ち合いになり、土俵の回転が弾を曲げ、乗っている相手を外へ運ぶ。縁の補給所は落下と隣り合わせで、押し出し合いが勝負を決める。",
                c =>
                {
                    c.Arena(0, 0, 20, 20, false, false, false, false);
                    c.Turntable(0, 0, 3, true, 40);
                    c.Bumper(-4.5f, 4.5f, 1.0f);
                    c.Bumper(4.5f, 4.5f, 1.0f);
                    c.Bumper(-4.5f, -4.5f, 1.0f);
                    c.Bumper(4.5f, -4.5f, 1.0f);
                    c.AreaCircle(0, 0, 2);
                    // 崖の外へはみ出す
                    c.AreaRect(0, 9, 8, 3);
                    c.AreaRect(0, -9, 8, 3);
                    c.AreaRect(9, 0, 3, 8);
                    c.AreaRect(-9, 0, 3, 8);
                    c.AreaCircle(5.5f, 0, 1.0f);
                    c.AreaCircle(-5.5f, 0, 1.0f);
                    c.Spawns(new Vector2(-7, -7), new Vector2(7, 7), new Vector2(-7, 7), new Vector2(7, -7));
                }).Backdrop = kDojoBackdrop;

            Add("襖の間", 24,
                "南北二列の襖(せり上がり塀)が、隣どうし時間をずらして開け閉めされる道場。列の両端はいつも開いている。中央に大きなバンパー。",
                "襖は跳んでも越えられないので、閉じている所は壁、開いている所だけが南北の通り道。北の列と南の列は開くタイミングがずれていて、中央の部屋に入ると両側の襖が閉じて閉じ込められることも。中央のバンパーのまわりの補給所を、襖の開閉に合わせて奪い合う。",
                c =>
                {
                    c.Arena(0, 0, 28, 20, true, true, true, true);
                    for (int i = 0; i < 6; i++)
                    {
                        c.RisingWall(-10 + i * 4, 4, new Vector2(4, 1), i * 0.4f);
                        c.RisingWall(-10 + i * 4, -4, new Vector2(4, 1), 1.5f + i * 0.4f);
                    }
                    c.Bumper(0, 0, 1.4f);
                    c.AreaCircle(-7, 0, 1.5f);
                    c.AreaCircle(7, 0, 1.5f);
                    // 南北・東西の壁にかぶせる
                    c.AreaRect(0, 8.5f, 8, 3);
                    c.AreaRect(0, -8.5f, 8, 3);
                    c.AreaRect(-12.5f, 7, 3, 4);
                    c.AreaRect(12.5f, -7, 3, 4);
                    c.Spawns(new Vector2(-8, 7.5f), new Vector2(8, 7.5f), new Vector2(-8, -7.5f), new Vector2(8, -7.5f));
                }).Backdrop = kDojoBackdrop;

            Add("雑巾がけの廊下", 24,
                "東西の端が開いた長い廊下。雑巾がけでつるつるになった床(加速床)が東西に伸び、端の手前にワックスの乾いていない減速床。",
                "加速床に乗ると体も弾も一気に滑り、そのまま廊下の端から飛び出しかねない。端の手前の減速床が最後のブレーキ。加速床の上の積み木は走り出すので、拾いに行くより流れてくるのを待つのも手。廊下の端の補給所は、滑ってきた相手に押し出される危険地帯。",
                c =>
                {
                    c.Arena(0, 0, 30, 16, true, true, false, false);
                    c.SpeedFloor(-6, 4, new Vector2(12, 2.5f), true);
                    c.SpeedFloor(6, -4, new Vector2(12, 2.5f), true);
                    c.SpeedFloor(-13.5f, 4, new Vector2(3, 2.5f), false);
                    c.SpeedFloor(13.5f, -4, new Vector2(3, 2.5f), false);
                    c.AreaCircle(0, 0, 2);
                    c.AreaCircle(-6, -4, 1.5f);
                    c.AreaCircle(6, 4, 1.5f);
                    // 東西の端の外へはみ出す / 北の壁にかぶせる
                    c.AreaRect(-14, 0, 3, 4);
                    c.AreaRect(14, 0, 3, 4);
                    c.AreaRect(0, 7, 6, 2);
                    c.Spawns(new Vector2(-10, -1), new Vector2(10, 1), new Vector2(-4, 6), new Vector2(4, -6));
                }).Backdrop = kDojoBackdrop;

            Add("太鼓の響き", 24,
                "中央に大太鼓のような大きなバンパー。北東と南西に回転台、その外側に小太鼓のバンパー。",
                "大太鼓に当たった弾は大きくはじかれ、回転台の上を通ると曲がってさらに読めなくなる。回転台の補給所は流されながら拾うことになり、大太鼓の陰から狙われる。大太鼓を盾にして回り込む立ち回りが鍵。",
                c =>
                {
                    c.Arena(0, 0, 24, 22, true, true, true, true);
                    c.Bumper(0, 0, 2.0f);
                    c.Bumper(-8.5f, 7, 1.2f);
                    c.Bumper(8.5f, -7, 1.2f);
                    c.Turntable(-6, -5, 3, false, 45);
                    c.Turntable(6, 5, 3, true, 45);
                    c.AreaCircle(-6, -5, 1.8f);
                    c.AreaCircle(6, 5, 1.8f);
                    c.AreaCircle(0, 4, 1.0f);
                    c.AreaCircle(0, -4, 1.0f);
                    // 南・東西の壁にかぶせる
                    c.AreaRect(0, -10, 8, 2);
                    c.AreaRect(11, -6, 2, 4);
                    c.AreaRect(-11, 6, 2, 4);
                    c.Spawns(new Vector2(-8, 1), new Vector2(8, -1), new Vector2(-5, 9), new Vector2(5, -9));
                }).Backdrop = kDojoBackdrop;

            Add("中庭の稽古場", 24,
                "東西二つの中庭(奈落)を囲む稽古場。中庭の間を南北に渡り廊下が通り、中庭の中では板(移動床)が東西に往復して、渡り廊下と外側の縁側をつなぐ。中庭の角にバンパー。",
                "どこも地続きで、北と南の稽古場は渡り廊下か外側の縁側を通って行き来する。中庭の板は渡り廊下と縁側の両方に届く近道だが、板の南北は穴なので、乗っている所を撃たれると落ちる。中庭の角のバンパーは、縁を歩く相手を中庭へはじき落とす。渡り廊下の補給所は四方から狙われる激戦区。",
                c =>
                {
                    // 遊べる範囲 28×22m。東西に 7×6m の中庭(穴)を残して床を並べ、四方に壁
                    c.Floor(0, 7.5f, 30, 9);
                    c.Floor(0, -7.5f, 30, 9);
                    c.Floor(0, 0, 7, 6);
                    c.Floor(-12.75f, 0, 4.5f, 6);
                    c.Floor(12.75f, 0, 4.5f, 6);
                    c.Wall(0, 11.5f, 30, 1);
                    c.Wall(0, -11.5f, 30, 1);
                    c.Wall(14.5f, 0, 1, 24);
                    c.Wall(-14.5f, 0, 1, 24);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 1.6f, 1.0f, new Vector2(-9.05f, 0), new Vector2(-4.95f, 0));
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 1.6f, 1.0f, new Vector2(4.95f, 0), new Vector2(9.05f, 0));
                    c.Bumper(7, 5, 1.2f);
                    c.Bumper(-7, -5, 1.2f);
                    // 渡り廊下 / 縁側 / 中庭の縁
                    c.AreaCircle(0, 0, 2);
                    c.AreaCircle(-12.75f, 0, 1.2f);
                    c.AreaCircle(12.75f, 0, 1.2f);
                    c.AreaCircle(-7, 5, 1.2f);
                    c.AreaCircle(7, -5, 1.2f);
                    // 南北の壁にかぶせる
                    c.AreaRect(0, 9.5f, 8, 2.5f);
                    c.AreaRect(0, -9.5f, 8, 2.5f);
                    c.Spawns(new Vector2(-11, 7.5f), new Vector2(11, -7.5f), new Vector2(-11, -7.5f), new Vector2(11, 7.5f));
                }).Backdrop = kDojoBackdrop;

            // スタジアム(DebugStage46〜50)。背景: Stadium

            Add("センターサークル", 24,
                "東西に長いピッチ。東西の壁の真ん中がゴールの口になっていて、そこだけ外へ落ちる。中央にセンターサークルの回転台、ゴール前にキーパーのバンパー。",
                "相手をゴールの口へ撃ち込めば、そのまま場外へ落とせる。ゴール前のキーパー(バンパー)が弾も体もはじくので、正面からは決まりにくく、回転台で曲げた弾や跳弾で角度をつけて狙う。ゴール脇の補給所は積み木が多いが、キーパーにはじかれてゴールへ転がる危険がある。",
                c =>
                {
                    // 遊べる範囲 30×20m。東西の壁は南北に 6m 空けてゴールの口にする
                    c.Floor(0, 0, 32, 22);
                    c.Wall(0, 10.5f, 32, 1);
                    c.Wall(0, -10.5f, 32, 1);
                    c.Wall(15.5f, 6.5f, 1, 7);
                    c.Wall(15.5f, -6.5f, 1, 7);
                    c.Wall(-15.5f, 6.5f, 1, 7);
                    c.Wall(-15.5f, -6.5f, 1, 7);
                    c.Turntable(0, 0, 4, true, 40);
                    c.Bumper(-11.5f, 0, 1.0f);
                    c.Bumper(11.5f, 0, 1.0f);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(-7, 0, 1.0f);
                    c.AreaCircle(7, 0, 1.0f);
                    // ゴール脇 / 南北の壁にかぶせる
                    c.AreaCircle(-13.5f, 6.5f, 1.2f);
                    c.AreaCircle(13.5f, -6.5f, 1.2f);
                    c.AreaRect(0, 9, 8, 2);
                    c.AreaRect(0, -9, 8, 2);
                    c.Spawns(new Vector2(-7, -6), new Vector2(7, 6), new Vector2(-7, 6), new Vector2(7, -6));
                }).Backdrop = kStadiumBackdrop;

            Add("観客席のウェーブ", 24,
                "南北の観客席の前に並んだせり上がり塀が、ウェーブのように順番に立ち上がる。東の扇風機が南北に往復しながら西へ風を送る。",
                "北と南のウェーブは逆向きに流れるので、塀の切れ目の位置が南北で違う。塀は跳んでも越えられず、観客席側の補給所へは切れ目を通って入るしかない。中央の帯は東からの風で西へ流され、風上の東から撃つ弾は速く飛ぶ。",
                c =>
                {
                    c.Arena(0, 0, 30, 22, true, true, true, true);
                    for (int i = 0; i < 8; i++)
                    {
                        c.RisingWall(-10.5f + i * 3, 5.5f, new Vector2(3, 1), i * 0.3f);
                        c.RisingWall(10.5f - i * 3, -5.5f, new Vector2(3, 1), i * 0.3f);
                    }
                    c.Fan(new Vector2(14, -2.5f), new Vector2(14, 2.5f), Vector3.left, 26, 4, 9, 1.5f);
                    c.AreaCircle(0, 0, 2);
                    c.AreaCircle(-8, 0, 1.5f);
                    c.AreaCircle(8, 0, 1.5f);
                    // 南北の壁にかぶせる / 風下の西の壁際
                    c.AreaRect(0, 9.5f, 10, 2.5f);
                    c.AreaRect(0, -9.5f, 10, 2.5f);
                    c.AreaCircle(-12.5f, 0, 1.2f);
                    c.Spawns(new Vector2(-12, 9), new Vector2(12, 9), new Vector2(-12, -9), new Vector2(12, -9));
                }).Backdrop = kStadiumBackdrop;

            Add("PK戦のゴール", 24,
                "東西のゴール前に、どちらへも送るワープゲート。南北の中央には積み木だけを送り向きを反転させるゲート。中央寄りにバンパー。",
                "ゴールのゲートに飛び込むと、どちらのゴールから出るか分からない。南北の積み木専用ゲートに撃ち込んだ弾は、反対側のゲートから逆向きに飛び出すので、ゴール前で待つ相手への奇襲になる。狭いピッチなので、ゲートから出た直後にすぐ撃ち合いになる。",
                c =>
                {
                    c.Arena(0, 0, 30, 18, true, true, true, true);
                    c.WarpGate(-13, 0, 90, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(13, 0, 270, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(0, 6.5f, 0, 1, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.WarpGate(0, -6.5f, 180, 1, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.Bumper(-7, 0, 1.2f);
                    c.Bumper(7, 0, 1.2f);
                    c.AreaCircle(0, 0, 2.2f);
                    c.AreaCircle(-4, 4.5f, 1.0f);
                    c.AreaCircle(4, -4.5f, 1.0f);
                    // 四隅(壁にかぶせる)
                    c.AreaRect(-11, 7.5f, 4, 2);
                    c.AreaRect(11, -7.5f, 4, 2);
                    c.AreaRect(11, 7.5f, 4, 2);
                    c.AreaRect(-11, -7.5f, 4, 2);
                    c.Spawns(new Vector2(-7, -4.5f), new Vector2(7, 4.5f), new Vector2(7, -4.5f), new Vector2(-7, 4.5f));
                }).Backdrop = kStadiumBackdrop;

            Add("スプリンクラーの芝", 24,
                "南北の回転砲台が、スプリンクラーのように首を振って積み木をまく。東西の芝は水を含んだ減速床。",
                "砲台から扇状にまかれた積み木が、中央から東西へ散らばる。濡れた芝(減速床)に入ると動きも弾も遅くなり、砲台の流れ弾をかわしにくい。四隅の補給所で集めるか、砲台のそばの流れ弾を拾うかの選択。",
                c =>
                {
                    c.Arena(0, 0, 28, 24, true, true, true, true);
                    c.Cannon(0, 5.5f, 180, TumikiCannon.RotationMode.Swing, 1, 3);
                    c.Cannon(0, -5.5f, 0, TumikiCannon.RotationMode.Swing, 1, 3);
                    c.SpeedFloor(-8, 0, new Vector2(4, 5), false);
                    c.SpeedFloor(8, 0, new Vector2(4, 5), false);
                    c.AreaCircle(-8, 8, 2);
                    c.AreaCircle(8, -8, 2);
                    c.AreaCircle(8, 8, 2);
                    c.AreaCircle(-8, -8, 2);
                    // 東西の壁にかぶせる
                    c.AreaRect(-12.5f, 0, 3, 6);
                    c.AreaRect(12.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-11, 4.5f), new Vector2(11, -4.5f), new Vector2(-11, -4.5f), new Vector2(11, 4.5f));
                }).Backdrop = kStadiumBackdrop;

            Add("跳ねるボール", 24,
                "中央を菱形に囲む四つのバンパー。四隅には加速床。",
                "四隅の加速床で勢いのついた弾や体が、中央のバンパーに飛び込んで大きくはじかれる。中央の補給所はバンパーに囲まれていて、入るのも出るのも一苦労。跳ね返りを計算して、バンパー越しに中央の相手を狙う。",
                c =>
                {
                    c.Arena(0, 0, 26, 22, true, true, true, true);
                    c.Bumper(-5.5f, 0, 1.3f);
                    c.Bumper(5.5f, 0, 1.3f);
                    c.Bumper(0, 4.5f, 1.3f);
                    c.Bumper(0, -4.5f, 1.3f);
                    c.SpeedFloor(-9.5f, 7, new Vector2(3, 3), true);
                    c.SpeedFloor(9.5f, -7, new Vector2(3, 3), true);
                    c.SpeedFloor(9.5f, 7, new Vector2(3, 3), true);
                    c.SpeedFloor(-9.5f, -7, new Vector2(3, 3), true);
                    c.AreaCircle(0, 0, 1.8f);
                    c.AreaCircle(5, 5, 1.0f);
                    c.AreaCircle(-5, -5, 1.0f);
                    // 南北・東西の壁にかぶせる
                    c.AreaRect(0, 9.5f, 6, 2.5f);
                    c.AreaRect(0, -9.5f, 6, 2.5f);
                    c.AreaRect(11.5f, 0, 2.5f, 5);
                    c.AreaRect(-11.5f, 0, 2.5f, 5);
                    c.Spawns(new Vector2(-5, 8), new Vector2(5, -8), new Vector2(-9, 2.5f), new Vector2(9, -2.5f));
                }).Backdrop = kStadiumBackdrop;

            // ゲレンデ(DebugStage51〜55)。背景: Slope

            Add("リフトの谷", 24,
                "東西に細長い谷(奈落)が走る雪原。谷の中をリフト(移動床)が谷の幅いっぱいで東西に往復し、谷の東西の端は雪の橋でつながる。北と南の扇風機が、逆向きに往復しながら谷へ向けて吹雪を吹きつける。",
                "南北の雪原はどこからでも谷をはさんで撃ち合える距離。リフトは動く橋で、来た所でいつでも対岸へ渡れるが、待っている間に吹雪で谷へ押し出されることも。谷の縁の補給所は積み木が多いが、撃たれると谷へ落ちる。東西の雪の橋は安全な回り道だが、橋の上で待ち伏せされやすい。",
                c =>
                {
                    // 遊べる範囲 28×22m。中央に 18×3m の谷(穴)を残して床を並べ、四方に壁
                    c.Floor(0, 6.75f, 30, 10.5f);
                    c.Floor(0, -6.75f, 30, 10.5f);
                    c.Floor(-12, 0, 6, 3);
                    c.Floor(12, 0, 6, 3);
                    c.Wall(0, 11.5f, 30, 1);
                    c.Wall(0, -11.5f, 30, 1);
                    c.Wall(14.5f, 0, 1, 24);
                    c.Wall(-14.5f, 0, 1, 24);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.0f, 1.0f, new Vector2(-7.55f, 0), new Vector2(7.55f, 0));
                    c.Fan(new Vector2(-9, 10.5f), new Vector2(9, 10.5f), Vector3.back, 9, 4, 8, 1.5f);
                    c.Fan(new Vector2(9, -10.5f), new Vector2(-9, -10.5f), Vector3.forward, 9, 4, 8, 1.5f);
                    // 谷の縁 / 雪の橋 / 隅
                    c.AreaRect(0, 3, 8, 2);
                    c.AreaRect(0, -3, 8, 2);
                    c.AreaCircle(-12, 0, 1.2f);
                    c.AreaCircle(12, 0, 1.2f);
                    c.AreaCircle(-12, 7, 1.5f);
                    c.AreaCircle(12, -7, 1.5f);
                    c.Spawns(new Vector2(-6, 7), new Vector2(6, -7), new Vector2(6, 7), new Vector2(-6, -7));
                }).Backdrop = kSlopeBackdrop;

            Add("こぶ斜面", 24,
                "南側が崖になった斜面。こぶのようなバンパーが点在し、ところどころに加速床。",
                "加速床で勢いがつくと、こぶ(バンパー)にはじかれて思わぬ方向へ飛ばされる。南の崖際の補給所は積み木が湧いても取りに行くのが怖い。こぶを盾にしながら、加速床を使って一気に間合いを詰める。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, false, true, true);
                    c.SpeedFloor(-6, 3, new Vector2(3, 6), true);
                    c.SpeedFloor(6, -3, new Vector2(3, 6), true);
                    c.Bumper(0, 6, 1.2f);
                    c.Bumper(-5, -6, 1.2f);
                    c.Bumper(8, 4, 1.2f);
                    c.Bumper(-9.5f, 1, 1.2f);
                    c.AreaCircle(0, 0, 2);
                    // 南の崖の外へはみ出す / 北・東西の壁にかぶせる
                    c.AreaRect(0, -10, 8, 3);
                    c.AreaRect(0, 9.5f, 8, 2.5f);
                    c.AreaRect(-12.5f, 7, 2.5f, 4);
                    c.AreaRect(12.5f, -6, 2.5f, 4);
                    c.AreaCircle(-11, -8, 1.2f);
                    c.Spawns(new Vector2(-9, -4), new Vector2(9, 0), new Vector2(-6, 9), new Vector2(6, -9));
                }).Backdrop = kSlopeBackdrop;

            Add("雪だるまの林", 24,
                "東西が崖の雪原に、雪だるまのようなバンパーが斜めに並ぶ。北東と南西に回転台。",
                "斜めに並んだ雪だるまのせいで、まっすぐ撃てる場所が限られる。回転台の上で弾が曲がり、雪だるまに当たってさらに向きが変わる。東西の崖際の補給所は、はじかれて落ちる危険と隣り合わせ。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, true, false, false);
                    c.Bumper(-9, 6, 1.2f);
                    c.Bumper(-3, 2, 1.2f);
                    c.Bumper(3, -2, 1.2f);
                    c.Bumper(9, -6, 1.2f);
                    c.Bumper(-3, -7, 1.2f);
                    c.Bumper(3, 7, 1.2f);
                    c.Turntable(-9, -4.5f, 3, false, 40);
                    c.Turntable(9, 4.5f, 3, true, 40);
                    c.AreaCircle(-9, -4.5f, 1.8f);
                    c.AreaCircle(9, 4.5f, 1.8f);
                    c.AreaCircle(0, 0, 1.5f);
                    // 東西の崖の外へはみ出す / 北の壁にかぶせる
                    c.AreaRect(13, 0, 3, 6);
                    c.AreaRect(-13, 0, 3, 6);
                    c.AreaRect(0, 10, 6, 2);
                    c.Spawns(new Vector2(-10, 1), new Vector2(10, -1), new Vector2(-7, -9.5f), new Vector2(7, 9.5f));
                }).Backdrop = kSlopeBackdrop;

            Add("雪崩の斜面", 24,
                "南側が崖の斜面。北の扇風機が東西に往復しながら雪崩のような風を南へ吹き下ろす。中ほどには雪よけの柵(せり上がり塀)。",
                "風は北から南の崖へ吹くので、南へ行くほど危ない。柵が立ち上がっている間はその陰が風よけと盾になり、下がると風が吹き抜ける。柵は跳んでも越えられないので、陰に入るには柵の切れ目を回り込む。柵の陰で待つか、崖際の補給所へ取りに行くかの判断が分かれ目。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, false, true, true);
                    c.Fan(new Vector2(-8, 10), new Vector2(8, 10), Vector3.back, 20, 4, 9, 2);
                    c.RisingWall(-8, -2, new Vector2(4, 1), 0.0f);
                    c.RisingWall(0, -2, new Vector2(4, 1), 1.5f);
                    c.RisingWall(8, -2, new Vector2(4, 1), 3.0f);
                    c.AreaCircle(0, 3, 2);
                    // 東西の壁にかぶせる / 南の崖の外へはみ出す
                    c.AreaRect(-12, 5, 3, 4);
                    c.AreaRect(12, 5, 3, 4);
                    c.AreaRect(0, -10, 10, 3);
                    c.AreaCircle(-10.5f, -7, 1.5f);
                    c.AreaCircle(10.5f, -7, 1.5f);
                    c.Spawns(new Vector2(-6, 6), new Vector2(6, 6), new Vector2(-5, -6), new Vector2(5, -6));
                }).Backdrop = kSlopeBackdrop;

            Add("ゴンドラの乗り継ぎ", 24,
                "北の雪原から南へ三本の尾根が伸び、尾根の間の細い谷をゴンドラ(移動床)が谷の幅いっぱいで南北に往復する。東西の尾根の南の端どうしをワープゲートがつなぐ。",
                "尾根どうしは北の雪原を回ればつながっているが、ゴンドラが来た所なら谷を一歩で渡れる近道になる。ゴンドラを待つ間に撃たれると谷へ落ちる。東西の尾根の南の端のゲートで一気に反対側へ行けるが、出口で待ち伏せされやすい。中央の尾根は両側の谷から狙われる激戦区。",
                c =>
                {
                    // 遊べる範囲 28×22m。北の雪原(z 6〜11)から三本の尾根を伸ばし、間に 3m の谷を二本残す
                    c.Floor(0, 9, 30, 6);
                    c.Floor(-11.25f, -3, 7.5f, 18);
                    c.Floor(0, -3, 9, 18);
                    c.Floor(11.25f, -3, 7.5f, 18);
                    c.Wall(0, 11.5f, 30, 1);
                    c.Wall(-14.5f, 0, 1, 24);
                    c.Wall(14.5f, 0, 1, 24);
                    c.Wall(-11.25f, -11.5f, 7.5f, 1);
                    c.Wall(0, -11.5f, 9, 1);
                    c.Wall(11.25f, -11.5f, 7.5f, 1);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.0f, 1.0f, new Vector2(-6, 4.5f), new Vector2(-6, -9.5f));
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.0f, 1.0f, new Vector2(6, -9.5f), new Vector2(6, 4.5f));
                    c.WarpGate(-11, -9, 0, 0, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(11, -9, 0, 0, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.AreaCircle(0, -3, 2);
                    c.AreaRect(0, -10, 6, 2);
                    c.AreaCircle(-11, -3, 1.5f);
                    c.AreaCircle(11, -3, 1.5f);
                    // 北の雪原(北の壁にかぶせる)
                    c.AreaRect(0, 9, 8, 3);
                    c.AreaCircle(-11, 8.5f, 1.2f);
                    c.AreaCircle(11, 8.5f, 1.2f);
                    c.Spawns(new Vector2(-11, 2), new Vector2(11, 2), new Vector2(-11, -6.5f), new Vector2(11, -6.5f));
                }).Backdrop = kSlopeBackdrop;

            // 豪華客船のデッキ(DebugStage56〜60)。背景: Cruise

            Add("プールサイド", 24,
                "中央にプール(奈落)のあるデッキ。プールの中を浮き輪のボート(移動床)が縁に沿って周回し、プールの角に浮き輪のバンパー。",
                "ボートはプールの縁すれすれを回るので、近づいた所で飛び乗れば近道になる。乗り遅れるとプールへ落ちる。プールの縁の補給所は、ボートの上からも縁からも狙われ、角のバンパーにはじかれるとプールへ転がり込む。デッキを大回りするか、ボートで近道するかの選択。",
                c =>
                {
                    // 遊べる範囲 26×22m。中央 12×8m のプールを残して床を並べ、四方に手すり(壁)
                    c.Floor(0, 8, 28, 8);
                    c.Floor(0, -8, 28, 8);
                    c.Floor(-10, 0, 8, 8);
                    c.Floor(10, 0, 8, 8);
                    c.Wall(0, 11.5f, 28, 1);
                    c.Wall(0, -11.5f, 28, 1);
                    c.Wall(13.5f, 0, 1, 24);
                    c.Wall(-13.5f, 0, 1, 24);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.Loop, 2.0f, 0.8f,
                        new Vector2(-4.5f, -2.5f), new Vector2(4.5f, -2.5f), new Vector2(4.5f, 2.5f), new Vector2(-4.5f, 2.5f));
                    c.Bumper(-8, 6.5f, 1.2f);
                    c.Bumper(8, -6.5f, 1.2f);
                    // プールの縁
                    c.AreaRect(0, 6, 8, 3);
                    c.AreaRect(0, -6, 8, 3);
                    c.AreaCircle(-10, 0, 1.5f);
                    c.AreaCircle(10, 0, 1.5f);
                    c.AreaCircle(-5, -9.5f, 1.5f);
                    c.AreaCircle(5, 9.5f, 1.5f);
                    c.Spawns(new Vector2(-11, 8.5f), new Vector2(11, -8.5f), new Vector2(11, 8.5f), new Vector2(-11, -8.5f));
                }).Backdrop = kCruiseBackdrop;

            Add("船首の突風", 24,
                "東へ向かって細くなっていく船首のデッキ。手すりは西と南北にしかなく、船首は海(崖)。西の扇風機が南北に往復しながら船首へ向けて突風を送る。甲板にはキャプスタンのようなバンパー。",
                "風は西から船首へ吹き、船首へ行くほど足場が細くなる。船首の先端の補給所は積み木が多いが、風とバンパーに押されると海へ落ちる。風上の西から撃つ弾は伸び、風下から撃ち返す弾は押し戻される。船首の段の角に追い詰めれば、風が勝手に落としてくれる。",
                c =>
                {
                    // 遊べる範囲: 甲板 21×20m(西と南北に手すり)+ 船首の段(5×15m, 4×8m)
                    c.Floor(-5, 0, 22, 22);
                    c.Floor(8.5f, 0, 5, 15);
                    c.Floor(13, 0, 4, 8);
                    c.Wall(-15.5f, 0, 1, 22);
                    c.Wall(-5, 10.5f, 22, 1);
                    c.Wall(-5, -10.5f, 22, 1);
                    c.Fan(new Vector2(-14, -6), new Vector2(-14, 6), Vector3.right, 24, 4, 9, 1.5f);
                    c.Bumper(-3, 5, 1.3f);
                    c.Bumper(-3, -5, 1.3f);
                    c.Bumper(5, 0, 1.3f);
                    c.AreaCircle(-8, 0, 2);
                    // 船首の先端(海へはみ出す) / 船首の段 / 南北の手すりにかぶせる
                    c.AreaRect(13.5f, 0, 3, 6);
                    c.AreaCircle(8.5f, 5, 1.2f);
                    c.AreaCircle(8.5f, -5, 1.2f);
                    c.AreaRect(-5, 9, 8, 2);
                    c.AreaRect(-5, -9, 8, 2);
                    c.Spawns(new Vector2(-11, 7), new Vector2(-11, -7), new Vector2(2, 8), new Vector2(2, -8));
                }).Backdrop = kCruiseBackdrop;

            Add("カジノのルーレット", 24,
                "船内カジノの床の大半を、大きなルーレット(回転台)が占める。四隅にバンパー。",
                "ルーレットの上を通る弾は大きく曲がり、どこへ抜けるかは回転次第。ルーレットの上の補給所は回りながら外へ運ばれるので、縁で待ち構えて拾うのも手。四隅のバンパーは壁際へ逃げた相手を中へはじき返す。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Turntable(0, 0, 6, true, 60);
                    c.Bumper(-9, 9, 1.2f);
                    c.Bumper(9, 9, 1.2f);
                    c.Bumper(-9, -9, 1.2f);
                    c.Bumper(9, -9, 1.2f);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(4, -4, 1.5f);
                    // 各辺の壁にかぶせる
                    c.AreaRect(0, 11.5f, 6, 3);
                    c.AreaRect(0, -11.5f, 6, 3);
                    c.AreaRect(11.5f, 0, 3, 6);
                    c.AreaRect(-11.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-9, 4), new Vector2(9, -4), new Vector2(4, 9), new Vector2(-4, -9));
                }).Backdrop = kCruiseBackdrop;

            Add("船室のワープ扉", 24,
                "中央に壁で囲まれた船室。船室の中と甲板の隅に、どこへ飛ぶか分からないワープゲート。甲板の隅にバンパー。",
                "船室の入口は四隅の狭い隙間だけで、中の補給所は守りやすく攻めにくい。ワープゲートに飛び込めば一気に船室へ入れることもあるが、行き先はランダム。船室の壁越しの跳弾と、ゲートからの奇襲が見どころ。",
                c =>
                {
                    c.Arena(0, 0, 32, 22, true, true, true, true);
                    c.Wall(-7, 0, 1, 10);
                    c.Wall(7, 0, 1, 10);
                    c.Wall(0, 5.5f, 10, 1);
                    c.Wall(0, -5.5f, 10, 1);
                    c.WarpGate(-3, 0, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(3, 0, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-12, 7.5f, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(12, -7.5f, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.Bumper(-12, -6, 1.2f);
                    c.Bumper(12, 6, 1.2f);
                    c.AreaCircle(0, 2.5f, 1.5f);
                    c.AreaCircle(0, -2.5f, 1.5f);
                    // 東西・南北の壁にかぶせる
                    c.AreaRect(-15, 0, 2, 4);
                    c.AreaRect(15, 0, 2, 4);
                    c.AreaRect(0, 9, 8, 2.5f);
                    c.AreaRect(0, -9, 8, 2.5f);
                    c.Spawns(new Vector2(-11, 2.5f), new Vector2(11, -2.5f), new Vector2(-10, -8), new Vector2(10, 8));
                }).Backdrop = kCruiseBackdrop;

            Add("濡れた甲板の荷揚げ", 24,
                "南北のクレーン(回転砲台)が首を振りながら荷物(積み木)を甲板へ降ろす。甲板の中央は濡れて滑る加速床。",
                "クレーンから扇状にばらまかれた積み木が中央へ集まり、濡れた甲板の上で勝手に滑っていく。中央に立つと両方のクレーンの流れ弾を浴びる。四隅の補給所で集めつつ、滑ってくる積み木を横取りする。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, true, true, true);
                    c.Cannon(0, 7.5f, 180, TumikiCannon.RotationMode.Swing, 1, 3);
                    c.Cannon(0, -7.5f, 0, TumikiCannon.RotationMode.Swing, 1, 3);
                    c.SpeedFloor(-5, 0, new Vector2(3, 6), true);
                    c.SpeedFloor(5, 0, new Vector2(3, 6), true);
                    c.AreaCircle(-9, 6, 2);
                    c.AreaCircle(9, -6, 2);
                    c.AreaCircle(9, 6, 2);
                    c.AreaCircle(-9, -6, 2);
                    // 東西の壁にかぶせる
                    c.AreaRect(-12.5f, 0, 3, 6);
                    c.AreaRect(12.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-10, 1), new Vector2(10, -1), new Vector2(0, 3), new Vector2(0, -3));
                }).Backdrop = kCruiseBackdrop;

            // 遺跡(DebugStage61〜65)。背景: Ruins

            Add("仕掛けの回廊", 24,
                "互い違いに並んだ石柱(せり上がり塀)が、順番にせり上がっては沈む回廊。中央に石の円盤(回転台)。",
                "柱は跳んでも越えられず、上がっている間は盾になり、沈むと見通しが開ける。柱の陰から陰へ移りながら撃ち合い、中央の円盤の補給所を狙う。円盤を通る弾は曲がるので、柱の隙間から曲げて当てることもできる。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, true, true, true);
                    int n = 0;
                    foreach (float z in new[] { 4.5f, -4.5f })
                    {
                        foreach (float x in new[] { -8.0f, 0.0f, 8.0f }) c.RisingWall(x, z, new Vector2(1.5f, 1.5f), n++ * 0.7f);
                    }
                    c.RisingWall(-9, 0, new Vector2(1.5f, 1.5f), n++ * 0.7f);
                    c.RisingWall(9, 0, new Vector2(1.5f, 1.5f), n++ * 0.7f);
                    c.Turntable(0, 0, 2.5f, true, 50);
                    c.AreaCircle(0, 0, 1.8f);
                    c.AreaCircle(4.5f, 0, 1.2f);
                    c.AreaCircle(-4.5f, 0, 1.2f);
                    // 南北・東西の壁にかぶせる
                    c.AreaRect(0, 9.5f, 8, 3);
                    c.AreaRect(0, -9.5f, 8, 3);
                    c.AreaRect(-12.5f, 0, 3, 6);
                    c.AreaRect(12.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-11, 8), new Vector2(11, -8), new Vector2(-11, -8), new Vector2(11, 8));
                }).Backdrop = kRuinsBackdrop;

            Add("石像の守護者", 24,
                "北西と南東の隅の石像(回転砲台)が、首を振りながら中央へ積み木を撃ち出す。中央の両脇にバンパー。",
                "石像の弾は対角線に沿って飛んでくるので、北西と南東を結ぶ線上は常に危険。バンパーにはじかれた流れ弾が思わぬ方向から飛んでくる。石像のない北東・南西の隅の補給所は、比較的安全に集められる。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Cannon(-10.5f, 10.5f, 135, TumikiCannon.RotationMode.Swing, 1, 2);
                    c.Cannon(10.5f, -10.5f, 315, TumikiCannon.RotationMode.Swing, 1, 2);
                    c.Bumper(-4, -4, 1.4f);
                    c.Bumper(4, 4, 1.4f);
                    c.AreaCircle(0, 0, 2);
                    c.AreaCircle(-8.5f, -8.5f, 2);
                    c.AreaCircle(8.5f, 8.5f, 2);
                    // 各辺の壁にかぶせる
                    c.AreaRect(0, 11.5f, 6, 3);
                    c.AreaRect(0, -11.5f, 6, 3);
                    c.AreaRect(11.5f, 0, 3, 6);
                    c.AreaRect(-11.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-8, 2), new Vector2(8, -2), new Vector2(2, 8), new Vector2(-2, -8));
                }).Backdrop = kRuinsBackdrop;

            Add("崩れた神殿", 22,
                "壁のない神殿の床。床が二か所崩れて穴が空き、穴の中を崩れた石(移動床)が東西に往復する。北西と南東の祭壇はワープゲートでつながる。",
                "どの縁も崖で、床の中にも穴がある。穴の石は穴の東西の端まで届く近道だが、石の南北には隙間があり、撃たれると穴へ落ちる。穴のそばの補給所は、穴と崖にはさまれた危険地帯。祭壇のゲートで対角へ飛べば挟み撃ちを抜けられるが、出口の祭壇は崖際。",
                c =>
                {
                    // 遊べる範囲 24×22m(壁なし)。北西寄りと南東寄りに 5×4m の穴を残して床を並べる
                    c.Floor(0, 8.5f, 24, 5);
                    c.Floor(0, -8.5f, 24, 5);
                    c.Floor(-10.25f, 0, 3.5f, 12);
                    c.Floor(0, 0, 7, 12);
                    c.Floor(10.25f, 0, 3.5f, 12);
                    c.Floor(-6, -2, 5, 8);
                    c.Floor(6, 2, 5, 8);
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 1.5f, 1.0f, new Vector2(-7.05f, 4), new Vector2(-4.95f, 4));
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 1.5f, 1.0f, new Vector2(7.05f, -4), new Vector2(4.95f, -4));
                    c.WarpGate(-10, 9, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(10, -9, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.AreaCircle(0, 0, 2);
                    // 穴のそば
                    c.AreaCircle(-6, -3, 1.2f);
                    c.AreaCircle(6, 3, 1.2f);
                    // 崖の外へはみ出す
                    c.AreaRect(0, 10.5f, 8, 2);
                    c.AreaRect(0, -10.5f, 8, 2);
                    c.AreaRect(11.5f, 0, 2, 6);
                    c.AreaRect(-11.5f, 0, 2, 6);
                    c.Spawns(new Vector2(-9, -4), new Vector2(9, 4), new Vector2(-4, 8.5f), new Vector2(4, -8.5f));
                }).Backdrop = kRuinsBackdrop;

            Add("流砂と仕掛け壁", 24,
                "あちこちに流砂(減速床)が広がる遺跡。中央の石柱と、北西・南東の仕掛け壁が時間差でせり上がる。",
                "流砂に足を取られると動きが鈍り、仕掛け壁の陰に逃げ込むのが遅れる。中央の石柱が上がると南北の補給所の間の射線がさえぎられる。流砂を避けて回り込むか、遅くなるのを承知で突っ切るか。",
                c =>
                {
                    c.Arena(0, 0, 28, 24, true, true, true, true);
                    c.SpeedFloor(-7, 0, new Vector2(4, 4), false);
                    c.SpeedFloor(7, 0, new Vector2(4, 4), false);
                    c.SpeedFloor(0, 7, new Vector2(4, 3), false);
                    c.SpeedFloor(0, -7, new Vector2(4, 3), false);
                    c.RisingWall(0, 0, new Vector2(2, 2), 0.0f);
                    c.RisingWall(-7, 6, new Vector2(3, 1), 1.5f);
                    c.RisingWall(7, -6, new Vector2(3, 1), 3.0f);
                    c.AreaCircle(0, 3.5f, 1.2f);
                    c.AreaCircle(0, -3.5f, 1.2f);
                    c.AreaCircle(-7, -7, 1.5f);
                    c.AreaCircle(7, 7, 1.5f);
                    // 東西の壁にかぶせる
                    c.AreaRect(-12.5f, 7, 3, 4);
                    c.AreaRect(12.5f, -7, 3, 4);
                    c.Spawns(new Vector2(-10, -3), new Vector2(10, 3), new Vector2(-4, 10), new Vector2(4, -10));
                }).Backdrop = kRuinsBackdrop;

            Add("風の神殿", 24,
                "中央に石の円盤(回転台)がある神殿。東西の扇風機が南北に往復しながら円盤へ風を吹きつける。",
                "東西からの風が円盤の上でぶつかり、回転と合わさって弾も体も渦を巻くように流される。風の届かない南北の壁際の補給所は安全だが、円盤まわりの補給所は流されながらの取り合いになる。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Fan(new Vector2(-12, -6), new Vector2(-12, 6), Vector3.right, 11, 4, 10, 1.5f);
                    c.Fan(new Vector2(12, 6), new Vector2(12, -6), Vector3.left, 11, 4, 10, 1.5f);
                    c.Turntable(0, 0, 4, false, 45);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(-6, 0, 1.2f);
                    c.AreaCircle(6, 0, 1.2f);
                    c.AreaCircle(0, 8, 1.2f);
                    // 南北の壁にかぶせる
                    c.AreaRect(0, 11.5f, 8, 3);
                    c.AreaRect(0, -11.5f, 8, 3);
                    c.Spawns(new Vector2(-8.5f, 8.5f), new Vector2(8.5f, -8.5f), new Vector2(-8.5f, -8.5f), new Vector2(8.5f, 8.5f));
                }).Backdrop = kRuinsBackdrop;

            // 宇宙ステーション(DebugStage66〜70)。背景: Space

            Add("ドッキングポート", 22,
                "東西に長い本体の南北に、ドッキングベイが直接つながった十字形の宇宙ステーション。手すりは本体の東西の端とベイの先にしかなく、長い縁はどこも宇宙(奈落)。本体の両端とベイの奥に、どこへ飛ぶか分からないワープゲート。中央にバンパー。",
                "本体とベイの角が十字の交差点になっていて、どこから来た相手とも撃ち合える。長い縁はどこも奈落なので、撃ち合いはいつも落下と隣り合わせ。中央のバンパーにはじかれると縁まで転がる。ゲートに飛び込めば端から端へ一気に回り込めるが、行き先はランダムで、出た先で待ち伏せされることも。",
                c =>
                {
                    // 本体 28×8m(東西の端に手すり)+ 南北のベイ 10×6m(先に手すり)
                    c.Floor(0, 0, 30, 8);
                    c.Floor(0, 7.5f, 10, 7);
                    c.Floor(0, -7.5f, 10, 7);
                    c.Wall(14.5f, 0, 1, 8);
                    c.Wall(-14.5f, 0, 1, 8);
                    c.Wall(0, 10.5f, 10, 1);
                    c.Wall(0, -10.5f, 10, 1);
                    c.WarpGate(12, 0, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(-12, 0, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(0, 8, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(0, -8, 0, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.Bumper(0, 0, 1.6f);
                    c.AreaCircle(-7, 0, 1.5f);
                    c.AreaCircle(7, 0, 1.5f);
                    c.AreaCircle(-3, 7, 1.2f);
                    c.AreaCircle(3, -7, 1.2f);
                    // 本体の長い縁(宇宙へはみ出す)
                    c.AreaRect(-9, -3.5f, 6, 2);
                    c.AreaRect(9, 3.5f, 6, 2);
                    c.Spawns(new Vector2(-10, 1.5f), new Vector2(10, -1.5f), new Vector2(3, 8.5f), new Vector2(-3, -8.5f));
                }).Backdrop = kSpaceBackdrop;

            Add("人工重力リング", 24,
                "床の大半を占める人工重力のリング(回転台)がゆっくり回る。四隅には推進装置の加速床。",
                "リングの上では弾がゆっくり曲がり続け、遠くの相手ほど当てにくい。四隅の加速床で勢いをつけて飛び出すと、リングの上を一気に横切れる。リング中央の補給所は回りながら外へ運ばれていく。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Turntable(0, 0, 7, true, 30);
                    c.SpeedFloor(-9, 9, new Vector2(3, 3), true);
                    c.SpeedFloor(9, 9, new Vector2(3, 3), true);
                    c.SpeedFloor(-9, -9, new Vector2(3, 3), true);
                    c.SpeedFloor(9, -9, new Vector2(3, 3), true);
                    c.AreaCircle(0, 0, 2);
                    c.AreaCircle(4, 4, 1.2f);
                    c.AreaCircle(-4, -4, 1.2f);
                    // 南北・東の壁にかぶせる
                    c.AreaRect(0, 11.5f, 6, 3);
                    c.AreaRect(0, -11.5f, 6, 3);
                    c.AreaRect(11.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-10, 4), new Vector2(9, -5), new Vector2(4, -10), new Vector2(-4, 10));
                }).Backdrop = kSpaceBackdrop;

            Add("エアロック", 24,
                "東西のエアロックの扉(せり上がり塀)が、時間差で開け閉めされる。東西の端の扇風機が、中央へ向けて減圧の風を吹き込む。",
                "扉は跳んでも越えられず、閉じている所では中央の区画と東西の区画が分かれる。扉の開け閉めに合わせて中央へ攻め込むか、端で風に押されながら待つか。扉が上がる瞬間に乗っていれば、高台から撃ち下ろせる。",
                c =>
                {
                    c.Arena(0, 0, 30, 20, true, true, true, true);
                    for (int i = 0; i < 5; i++)
                    {
                        c.RisingWall(-6, -8 + i * 4, new Vector2(1, 4), i * 0.6f);
                        c.RisingWall(6, -8 + i * 4, new Vector2(1, 4), 1.5f + i * 0.6f);
                    }
                    c.Fan(new Vector2(-14, 0), new Vector2(-14, 0), Vector3.right, 13, 4, 10, 0);
                    c.Fan(new Vector2(14, 0), new Vector2(14, 0), Vector3.left, 13, 4, 10, 0);
                    c.AreaCircle(0, 4, 1.5f);
                    c.AreaCircle(0, -4, 1.5f);
                    c.AreaCircle(-10.5f, -5, 1.5f);
                    c.AreaCircle(10.5f, 5, 1.5f);
                    // 南北の壁にかぶせる
                    c.AreaRect(-10.5f, 8, 4, 2);
                    c.AreaRect(10.5f, -8, 4, 2);
                    c.Spawns(new Vector2(-10.5f, 2.5f), new Vector2(10.5f, -2.5f), new Vector2(-3, 7.5f), new Vector2(3, -7.5f));
                }).Backdrop = kSpaceBackdrop;

            Add("ソーラーパネルの翼", 22,
                "中央のハブから東西にソーラーパネルの翼が伸びる。翼の先のシューターレーンがハブへ向けて積み木を撃ち出し、ハブの南北にバンパー。",
                "翼は細長く、南北の縁はどこも奈落。翼の先のレーンに積み木を運べばハブへ一直線に撃ち込めるが、ハブのバンパーではじかれて翼の外へ飛ぶこともある。翼の上で撃ち合うと、避けた先が奈落になりやすい。",
                c =>
                {
                    c.Floor(0, 0, 10, 10);
                    c.Floor(-12, 0, 14, 8);
                    c.Floor(12, 0, 14, 8);
                    c.ShooterLane(-16, 0, 90, new Vector2(2.5f, 3));
                    c.ShooterLane(16, 0, 270, new Vector2(2.5f, 3));
                    c.Bumper(0, 3, 1.2f);
                    c.Bumper(0, -3, 1.2f);
                    c.AreaCircle(-11, 0, 1.5f);
                    c.AreaCircle(11, 0, 1.5f);
                    c.AreaCircle(-3, 0, 1.2f);
                    c.AreaCircle(3, 0, 1.2f);
                    // 翼の縁の外へはみ出す
                    c.AreaRect(-12, 4, 8, 3);
                    c.AreaRect(12, -4, 8, 3);
                    c.Spawns(new Vector2(-14, -3), new Vector2(14, 3), new Vector2(-7, -2.5f), new Vector2(7, 2.5f));
                }).Backdrop = kSpaceBackdrop;

            Add("宇宙ゴミの回収", 24,
                "中央の回転砲台が宇宙ゴミ(積み木)をまき散らす。四隅には積み木だけを吸い込んで別の隅から吐き出す回収ゲート(ワープゲート)。",
                "砲台からまかれた積み木が四隅へ流れると、回収ゲートに吸い込まれて別の隅から飛び出す。ゲートの前に立つと、どこから飛んできたか分からない弾に当たる。自分で殴った積み木をゲートに打ち込めば、離れた隅の相手を狙える。",
                c =>
                {
                    c.Arena(0, 0, 28, 24, true, true, true, true);
                    c.Cannon(0, 0, 0, TumikiCannon.RotationMode.Spin, 1, 3);
                    c.WarpGate(-10.5f, 8.5f, 135, 0, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.WarpGate(10.5f, 8.5f, 225, 0, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.WarpGate(10.5f, -8.5f, 315, 0, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.WarpGate(-10.5f, -8.5f, 45, 0, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.AreaCircle(-6, -6, 1.5f);
                    c.AreaCircle(6, 6, 1.5f);
                    // 南北・東西の壁にかぶせる
                    c.AreaRect(0, 10.5f, 8, 3);
                    c.AreaRect(0, -10.5f, 8, 3);
                    c.AreaRect(12.5f, 0, 3, 6);
                    c.AreaRect(-12.5f, 0, 3, 6);
                    c.Spawns(new Vector2(-7, 4), new Vector2(7, -4), new Vector2(4, 8), new Vector2(-4, -8));
                }).Backdrop = kSpaceBackdrop;

            //----------------------------------------
            // 本編のステージ(Stage01〜)。家にある物とその周りをテーマにした背景の上で戦う
            //----------------------------------------
            BeginSeries(kStagePrefix);

            // お茶の間の机の上(Stage01〜05)。ちゃぶ台の上に積んだ本の上で戦う。背景: Chanoma

            Add("お盆の上", 24,
                "ちゃぶ台に置かれたお盆の上。縁が壁になった闘技場で、湯呑みのように並んだ4つのバンパーが中央の補給所を囲む。",
                "四方の縁(壁)で弾が跳ね返るので、どこにいても跳弾が飛んでくる。中央の補給所へはバンパーの間を抜けて入ることになり、はじかれた弾や体が思わぬ方向へ飛ぶ。お茶の間シリーズの入門として、基本の撃ち合いとバンパーの使い方を覚える舞台。",
                c =>
                {
                    c.Arena(0, 0, 24, 20, true, true, true, true);
                    c.Bumper(-6, -4, 1.4f);
                    c.Bumper(6, -4, 1.4f);
                    c.Bumper(-6, 4, 1.4f);
                    c.Bumper(6, 4, 1.4f);
                    c.AreaCircle(0, 0, 3.5f);
                    // 湯呑みのようなバンパーにかぶせる / お盆の縁(壁)の角にかぶせる
                    c.AreaCircle(-8, -5.5f, 1.8f);
                    c.AreaCircle(8, -5.5f, 1.8f);
                    c.AreaCircle(-8, 5.5f, 1.8f);
                    c.AreaCircle(8, 5.5f, 1.8f);
                    c.AreaRect(10.5f, 9, 4, 3);
                    c.AreaRect(-10.5f, -9, 4, 3);
                    c.Spawns(new Vector2(-9.5f, 0), new Vector2(9.5f, 0), new Vector2(0, -7.5f), new Vector2(0, 7.5f));
                }).Backdrop = kChanomaBackdrop;

            Add("卓上扇風機", 22,
                "東西だけ壁のある本の上。中央の扇風機二台が首を振るように東西へ往復し、南北の崖へ向けて風を送る。",
                "風の通り道が左右に動き続けるので、南北の崖際に立つと風に押されて落ちる危険がある。補給所は風の来ない東西の壁際。扇風機の往復を読んで風の切れ目を渡り、反対側の補給所へ攻め込むタイミングが勝負を分ける。",
                c =>
                {
                    c.Arena(0, 0, 24, 24, false, false, true, true);
                    c.Fan(new Vector2(-6, 0.7f), new Vector2(6, 0.7f), Vector3.forward, 12, 4, 12, 2);
                    c.Fan(new Vector2(-6, -0.7f), new Vector2(6, -0.7f), Vector3.back, 12, 4, 12, 2);
                    c.AreaRect(-9.5f, 0, 3, 10);
                    c.AreaRect(9.5f, 0, 3, 10);
                    // 崖の外へはみ出す / 中央の扇風機にかぶせる
                    c.AreaRect(0, 11, 8, 3);
                    c.AreaRect(0, -11, 8, 3);
                    c.AreaRect(0, 0, 4, 8);
                    c.AreaCircle(4, -5, 1.5f);
                    c.AreaCircle(-4, 5, 1.5f);
                    c.Spawns(new Vector2(-9, -8), new Vector2(9, -8), new Vector2(-9, 8), new Vector2(9, 8));
                }).Backdrop = kChanomaBackdrop;

            Add("みかんの回転盆", 22,
                "中央の本の上に、みかんを載せるような回転盆。四方の小さな本の島と、細い栞の橋でつながっている。",
                "積み木は中央の回転盆の上に湧き、回りながら流れていく。各自の島から橋を渡って取りに行くが、橋の両側は崖なので、渡っている最中に撃たれると逃げ場がない。回転盆の上では弾が曲がるので、島から盆の上の相手を狙うには曲がりを読む必要がある。",
                c =>
                {
                    c.Floor(0, 0, 14, 14);
                    c.Turntable(0, 0, 5.5f, true, 45);
                    c.Arena(0, 13, 10, 6, true, false, false, false);
                    c.Arena(0, -13, 10, 6, false, true, false, false);
                    c.Arena(13, 0, 6, 10, false, false, true, false);
                    c.Arena(-13, 0, 6, 10, false, false, false, true);
                    c.Floor(0, 8.5f, 3, 3);
                    c.Floor(0, -8.5f, 3, 3);
                    c.Floor(8.5f, 0, 3, 3);
                    c.Floor(-8.5f, 0, 3, 3);
                    c.AreaCircle(0, 0, 3);
                    // 四方の島の角(崖へはみ出す) / 中央の本の角(崖へはみ出す)
                    c.AreaRect(-4, 12.5f, 3, 4);
                    c.AreaRect(4, -12.5f, 3, 4);
                    c.AreaRect(12.5f, 4, 4, 3);
                    c.AreaRect(-12.5f, -4, 4, 3);
                    c.AreaCircle(6.5f, 6.5f, 1.5f);
                    c.AreaCircle(-6.5f, -6.5f, 1.5f);
                    c.Spawns(new Vector2(0, 13), new Vector2(0, -13), new Vector2(13, 0), new Vector2(-13, 0));
                }).Backdrop = kChanomaBackdrop;

            Add("栞の橋", 26,
                "開いた二冊の本を一本の栞がつなぐ。本の外側は壁、栞の両側は崖。栞の入口をバンパーが固める。",
                "補給所はそれぞれの本の両端にあるので、序盤は自分の本の上で積み木を集める撃ち合い。相手の本へ攻め込むには細い栞を渡るしかなく、入口のバンパーにはじかれると崖へ落ちる危険がある。栞の上での撃ち合いと、入口での押し合いが山場。",
                c =>
                {
                    c.Arena(-10, 0, 8, 24, true, true, false, true);
                    c.Arena(10, 0, 8, 24, true, true, true, false);
                    c.Floor(0, 0, 12, 4);
                    c.Bumper(-8.5f, 4, 1.2f);
                    c.Bumper(-8.5f, -4, 1.2f);
                    c.Bumper(8.5f, 4, 1.2f);
                    c.Bumper(8.5f, -4, 1.2f);
                    c.AreaRect(-10, 8.5f, 6, 4);
                    c.AreaRect(-10, -8.5f, 6, 4);
                    c.AreaRect(10, 8.5f, 6, 4);
                    c.AreaRect(10, -8.5f, 6, 4);
                    // 栞(両側の崖へはみ出す) / 入口のバンパーにかぶせる
                    c.AreaRect(0, 0, 10, 5);
                    c.AreaCircle(8.5f, 6, 1.6f);
                    c.AreaCircle(-8.5f, -6, 1.6f);
                    c.Spawns(new Vector2(-11, -2.5f), new Vector2(-11, 2.5f), new Vector2(11, -2.5f), new Vector2(11, 2.5f));
                }).Backdrop = kChanomaBackdrop;

            Add("ちゃぶ台返し", 26,
                "南側だけ壁のない大きな本の上。北の隅の扇風機二台が、ちゃぶ台をひっくり返すような突風を南の崖へ斜めに吹きつける。",
                "風は北の隅から南の崖へ向かって吹くので、南へ行くほど落下の危険が高い。補給所は風上の北の壁際と、崖に近い南の中央。安全な北で地道に集めるか、崖際の補給所で一気に稼ぐかの選択になる。中央のバンパーにはじかれて風に乗ると、そのまま崖まで運ばれる。",
                c =>
                {
                    c.Arena(0, 0, 30, 24, true, false, true, true);
                    c.Fan(new Vector2(-13, 10), new Vector2(-13, 10), new Vector3(1, 0, -1), 20, 5, 12, 0);
                    c.Fan(new Vector2(13, 10), new Vector2(13, 10), new Vector3(-1, 0, -1), 20, 5, 12, 0);
                    c.Bumper(-6, 2, 1.3f);
                    c.Bumper(6, 2, 1.3f);
                    c.Bumper(0, -4, 1.3f);
                    c.AreaRect(0, 9, 10, 3);
                    c.AreaCircle(0, -8.5f, 2.5f);
                    // 南の崖の外へはみ出す / 隅の扇風機・バンパーにかぶせる
                    c.AreaRect(0, -11.5f, 10, 2);
                    c.AreaCircle(11.5f, 9, 2);
                    c.AreaCircle(-11.5f, 9, 2);
                    c.AreaCircle(6, 4, 1.6f);
                    c.AreaCircle(0, -6.2f, 1.6f);
                    c.Spawns(new Vector2(-10, -2), new Vector2(10, -2), new Vector2(-10, 6), new Vector2(10, 6));
                }).Backdrop = kChanomaBackdrop;

            // 台所の調理台(Stage06〜08)。調理台の上に重ねたまな板の上で戦う。背景: Kitchen
            Add("まな板の上", 24,
                "調理台に置いた細長いまな板の上。長い辺には縁(壁)があり、短い辺の先は調理台へ真っ逆さま。野菜のように並んだ4つのバンパーが中央を囲む。",
                "東西の端は崖なので、端に近い補給所は積み木が湧いても取りに行くのが怖い。中央の補給所はバンパーの間にあり、はじかれた弾が縁で跳ね返って戻ってくる。端へ押し出すか、中央で跳弾を浴びるかの駆け引き。",
                c =>
                {
                    c.Arena(0, 0, 26, 18, true, true, false, false);
                    c.Bumper(-6, 0, 1.3f);
                    c.Bumper(6, 0, 1.3f);
                    c.Bumper(0, 4.5f, 1.3f);
                    c.Bumper(0, -4.5f, 1.3f);
                    c.AreaCircle(0, 0, 2.5f);
                    // 崖の外へはみ出す / 縁(壁)にかぶせる / バンパーにかぶせる
                    c.AreaRect(12, 0, 3, 6);
                    c.AreaRect(-12, 0, 3, 6);
                    c.AreaRect(0, 8, 6, 3);
                    c.AreaRect(0, -8, 6, 3);
                    c.AreaCircle(-6, 2.2f, 1.6f);
                    c.Spawns(new Vector2(-10, 5), new Vector2(10, 5), new Vector2(-10, -5), new Vector2(10, -5));
                }).Backdrop = kKitchenBackdrop;

            Add("電子レンジの回転皿", 20,
                "四方を壁に囲まれた電子レンジの中。床の大半を大きな回転皿が占め、ゆっくり逆回りに回り続ける。",
                "回転皿の上を通る弾は大きく曲がり、壁で跳ね返ってさらに読めない軌道になる。出現位置は皿の外の四隅で、皿に乗ると流されて位置がずれる。皿の上の補給所に湧いた積み木は回りながら外へ運ばれるので、皿の縁で待ち構えるのも手。",
                c =>
                {
                    c.Arena(0, 0, 22, 22, true, true, true, true);
                    c.Turntable(0, 0, 7, false, 50);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(4, 4, 1.5f);
                    c.AreaRect(0, 10, 6, 3);
                    c.AreaRect(0, -10, 6, 3);
                    c.AreaRect(10, 0, 3, 6);
                    c.AreaRect(-10, 0, 3, 6);
                    c.Spawns(new Vector2(-8.5f, -8.5f), new Vector2(8.5f, -8.5f), new Vector2(-8.5f, 8.5f), new Vector2(8.5f, 8.5f));
                }).Backdrop = kKitchenBackdrop;

            Add("流し台", 24,
                "中央に流しの穴が空いた調理台。西の壁際を換気扇の風が上下に往復し、東の崖へ向かって吹き続ける。",
                "穴のまわりを回る口の字の通路で、東へ行くほど風下で崖が近い。風上(西)から撃つ弾は風に乗って伸び、風下からの弾は押し戻される。穴の縁の補給所は落ちる危険と隣り合わせ。風の往復の切れ目を読んで攻め込む。",
                c =>
                {
                    c.Floor(-0.5f, 7.5f, 29, 7);
                    c.Floor(-0.5f, -7.5f, 29, 7);
                    c.Floor(-10, 0, 10, 8);
                    c.Floor(9.5f, 0, 9, 8);
                    c.Wall(-0.5f, 10.5f, 29, 1);
                    c.Wall(-0.5f, -10.5f, 29, 1);
                    c.Wall(-14.5f, 0, 1, 20);
                    c.Fan(new Vector2(-12, -6), new Vector2(-12, 6), Vector3.right, 26, 4, 10, 2);
                    c.Bumper(0, 7.5f, 1.2f);
                    c.Bumper(0, -7.5f, 1.2f);
                    c.AreaRect(9.5f, 0, 4, 6);
                    // 東の崖・中央の穴へはみ出す / 換気扇の通り道の近く / バンパーにかぶせる
                    c.AreaRect(13.5f, 7.5f, 3, 6);
                    c.AreaRect(13.5f, -7.5f, 3, 6);
                    c.AreaRect(0, 0, 14, 10);
                    c.AreaCircle(-9, 0, 2);
                    c.AreaCircle(2.5f, 7.5f, 1.8f);
                    c.Spawns(new Vector2(-8, 7.5f), new Vector2(8, 7.5f), new Vector2(-8, -7.5f), new Vector2(8, -7.5f));
                }).Backdrop = kKitchenBackdrop;

            // 子ども部屋の勉強机(Stage09〜11)。机に積んだ教科書・ノートの上で戦う。背景: Desk
            Add("消しゴムの林", 26,
                "四方を壁で囲んだノートの上に、消しゴムのようなバンパーが互い違いに立ち並ぶ。",
                "どの方向に撃っても消しゴムにはじかれ、壁で跳ね返る跳弾の多いステージ。出現位置は四隅で、補給所は中央と壁際。林の隙間を縫って撃つか、壁に跳ね返して裏から当てるかの撃ち合い。",
                c =>
                {
                    c.Arena(0, 0, 30, 20, true, true, true, true);
                    c.Bumper(-8, -4, 1.3f);
                    c.Bumper(0, -4, 1.3f);
                    c.Bumper(8, -4, 1.3f);
                    c.Bumper(-4, 4, 1.3f);
                    c.Bumper(4, 4, 1.3f);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaRect(0, 9.5f, 8, 3);
                    c.AreaRect(0, -9.5f, 8, 3);
                    c.AreaRect(14, 0, 3, 6);
                    c.AreaRect(-14, 0, 3, 6);
                    c.AreaCircle(-8, -1.8f, 1.6f);
                    c.Spawns(new Vector2(-12, -7), new Vector2(12, -7), new Vector2(-12, 7), new Vector2(12, 7));
                }).Backdrop = kDeskBackdrop;

            Add("定規の橋", 22,
                "東西の教科書を三本の定規がつなぐ。真ん中の定規の途中には小さな回転台の付いた消しゴムの島。",
                "自分の教科書の上で積み木を集め、細い定規を渡って攻め込む。定規の両側は崖なので、撃たれて避けると落ちる。中央の島の回転台に乗ると流されて定規から外れやすい。三本のどの定規から攻めるかの読み合い。",
                c =>
                {
                    c.Arena(-11, 0, 10, 16, true, true, false, true);
                    c.Arena(11, 0, 10, 16, true, true, true, false);
                    c.Floor(0, 5, 12, 2.5f);
                    c.Floor(0, -5, 12, 2.5f);
                    c.Floor(0, 0, 12, 2.5f);
                    c.Floor(0, 0, 6, 6);
                    c.Turntable(0, 0, 2.8f, true, 60);
                    c.AreaCircle(0, 0, 2);
                    c.AreaRect(11, 0, 4, 4);
                    c.AreaRect(-11, 0, 4, 4);
                    // 定規(崖へはみ出す) / 壁にかぶせる
                    c.AreaRect(0, 5, 8, 3.5f);
                    c.AreaRect(0, -5, 8, 3.5f);
                    c.AreaRect(-11, 8, 6, 2.5f);
                    c.Spawns(new Vector2(-11, -5), new Vector2(11, -5), new Vector2(-11, 5), new Vector2(11, 5));
                }).Backdrop = kDeskBackdrop;

            Add("鉛筆の仕切り", 24,
                "鉛筆の仕切り(壁)で区切られた筆箱の中。南西の隅の小型扇風機が、南の通路へ東向きの風を送る。",
                "仕切りに沿って弾が跳ね返るので、壁越しの跳弾を狙える。南の通路は風に乗った弾が速く飛ぶ危険地帯。中央のバンパーのまわりと、仕切りの陰の補給所を行き来しながら、壁を使って相手の死角から撃つ。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, true, true, true);
                    c.Wall(-5, 4, 1, 10);
                    c.Wall(5, -4, 1, 10);
                    c.Fan(new Vector2(-12.5f, -8), new Vector2(-12.5f, -8), Vector3.right, 24, 4, 10, 0);
                    c.Bumper(0, 0, 1.3f);
                    c.AreaRect(0, 10, 8, 3);
                    c.AreaRect(0, -10, 8, 3);
                    c.AreaRect(13, -6, 3, 6);
                    c.AreaRect(-13, 4, 3, 6);
                    c.AreaCircle(-10.5f, -8, 1.8f);
                    c.AreaCircle(0, 2.2f, 1.6f);
                    c.Spawns(new Vector2(-10, 8), new Vector2(10, 8), new Vector2(-10, -3), new Vector2(10, 3));
                }).Backdrop = kDeskBackdrop;

            // 夏の縁側(Stage12〜14)。縁側の板の間と庭で戦う。背景: Engawa
            Add("縁側の板の間", 24,
                "障子の前の細長い板の間。南と東西は庭へ落ちる崖。西の端の扇風機が首を振るように南北へ往復し、東へ風を送る。",
                "風は西から東へ吹き抜けるので、東の端ほど落ちやすい。南の縁も崖なので、風に流されながら撃ち合うと足元が危うい。補給所は障子の前・庭側の縁・東の端に分かれ、風上の西を取った人が有利になる。",
                c =>
                {
                    c.Arena(0, 0, 36, 12, true, false, false, false);
                    c.Fan(new Vector2(-16, -3), new Vector2(-16, 3), Vector3.right, 30, 4, 10, 1.5f);
                    c.Bumper(6, 2, 1.2f);
                    c.Bumper(-2, -2, 1.2f);
                    c.AreaCircle(2, -0.5f, 1.5f);
                    c.AreaRect(17, 0, 3, 8);
                    c.AreaRect(0, -5.5f, 10, 3);
                    c.AreaRect(0, 5.5f, 8, 3);
                    c.AreaCircle(-13.5f, 0, 1.8f);
                    c.AreaCircle(6, 4.2f, 1.6f);
                    c.Spawns(new Vector2(-10, 3), new Vector2(10, 3), new Vector2(-10, -3), new Vector2(10, -3));
                }).Backdrop = kEngawaBackdrop;

            Add("庭の飛び石", 20,
                "庭に並んだ飛び石が、中央の大きな石でX字に交わる。中央の石には回転台。まわりはすべて崖。",
                "各自が四隅の石から始まり、斜めに並ぶ飛び石を渡って中央へ向かう。石と石の継ぎ目は狭く、横から撃たれると落ちやすい。中央の回転台の補給所を取るか、途中の石の補給所で稼ぐか。",
                c =>
                {
                    c.Floor(-12, -8, 8, 8);
                    c.Floor(-6, -4, 6, 6);
                    c.Floor(0, 0, 8, 8);
                    c.Floor(6, 4, 6, 6);
                    c.Floor(12, 8, 8, 8);
                    c.Floor(-12, 8, 8, 8);
                    c.Floor(-6, 4, 6, 6);
                    c.Floor(6, -4, 6, 6);
                    c.Floor(12, -8, 8, 8);
                    c.Turntable(0, 0, 3.5f, false, 40);
                    c.AreaCircle(0, 0, 2.5f);
                    // 途中の石・四隅の石の外側(崖へはみ出す)
                    c.AreaRect(6, 4, 7, 7);
                    c.AreaRect(-6, -4, 7, 7);
                    c.AreaRect(-6, 4, 7, 7);
                    c.AreaRect(6, -4, 7, 7);
                    c.AreaRect(14.8f, -10.8f, 4, 4);
                    c.AreaRect(-14.8f, 10.8f, 4, 4);
                    c.Spawns(new Vector2(-12, -8), new Vector2(12, -8), new Vector2(-12, 8), new Vector2(12, 8));
                }).Backdrop = kEngawaBackdrop;

            Add("蚊取り線香の渦", 24,
                "蚊取り線香のような渦巻きの仕切り(壁)が中心へ向かって巻いている。四方の通路から中心の補給所へ向かう。",
                "渦巻きの通路は細く、仕切りで弾が何度も跳ね返る。中心へ行くには通路を回り込む必要があり、外周の補給所で集めてから中心を目指すのが基本。曲がり角の先での鉢合わせと、壁越しの跳弾が見どころ。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Wall(-3, 9, 20, 1);
                    c.Wall(7.5f, 1, 1, 15);
                    c.Wall(-0.5f, -6, 15, 1);
                    c.Wall(-8.5f, -0.75f, 1, 9.5f);
                    c.Wall(-3, 3.5f, 10, 1);
                    c.Bumper(10.5f, 10.5f, 1.2f);
                    c.Bumper(-10.5f, -10.5f, 1.2f);
                    c.AreaCircle(2, -1, 2.5f);
                    c.AreaRect(0, 11.5f, 8, 4);
                    c.AreaRect(10.5f, -5, 4, 6);
                    c.AreaRect(-5, -10, 6, 4);
                    c.AreaRect(-11, 6, 4, 4);
                    c.AreaCircle(-3, 6.2f, 1.8f);
                    c.Spawns(new Vector2(-10, 11.2f), new Vector2(10.5f, 0), new Vector2(0, -10), new Vector2(-11, -2));
                }).Backdrop = kEngawaBackdrop;

            // お風呂場(Stage15〜17)。タイルの床に置いた風呂ふた・洗面器の上で戦う。背景: Bath
            Add("洗い場の渦", 24,
                "南側だけ壁のない洗い場。南寄りの排水口の渦(高速の回転台)が、近づいた物を巻き込んで流す。",
                "排水口の渦は南の崖のすぐそばにあり、乗ると流されて崖へ運ばれやすい。渦の上の補給所は危険だが積み木が多く湧く。北の壁際は安全な撃ち合いの場。バンパーにはじかれて渦に入ると、そのまま崖へ一直線。",
                c =>
                {
                    c.Arena(0, 0, 28, 22, true, false, true, true);
                    c.Turntable(0, -6, 4, false, 70);
                    c.Bumper(-8, 4, 1.3f);
                    c.Bumper(8, 4, 1.3f);
                    c.AreaCircle(0, -6, 2);
                    c.AreaRect(0, -10.5f, 8, 3);
                    c.AreaRect(0, 10.5f, 8, 3);
                    c.AreaRect(13.5f, 0, 3, 6);
                    c.AreaRect(-13.5f, 0, 3, 6);
                    c.AreaCircle(-6, 5.8f, 1.6f);
                    c.Spawns(new Vector2(-10, -5), new Vector2(10, -5), new Vector2(-10, 7), new Vector2(10, 7));
                }).Backdrop = kBathBackdrop;

            Add("湯船のふた", 24,
                "湯船に渡した三枚の風呂ふたの上。長い辺は湯船の縁(壁)、短い辺の先は湯船へ落ちる崖。アヒルのようなバンパーが浮かぶ。",
                "東西の端は崖なので、端の補給所は落下と隣り合わせ。中央のバンパーのまわりで撃ち合うと、はじかれた弾が縁で跳ね返って戻ってくる。三枚のふたの継ぎ目をまたいで追いかけっこが起きる。",
                c =>
                {
                    c.Floor(-8, 0, 8, 20);
                    c.Floor(0, 0, 8, 20);
                    c.Floor(8, 0, 8, 20);
                    c.Wall(0, 9.5f, 24, 1);
                    c.Wall(0, -9.5f, 24, 1);
                    c.Bumper(-8, 3, 1.3f);
                    c.Bumper(0, -3, 1.3f);
                    c.Bumper(8, 3, 1.3f);
                    c.AreaRect(11.5f, 0, 3, 8);
                    c.AreaRect(-11.5f, 0, 3, 8);
                    c.AreaCircle(0, -0.8f, 1.6f);
                    c.AreaRect(0, 8, 8, 3);
                    c.AreaRect(0, -8, 8, 3);
                    c.AreaCircle(-10, 4.5f, 1.6f);
                    c.Spawns(new Vector2(-9, -5), new Vector2(9, -5), new Vector2(-6, 6), new Vector2(6, 6));
                }).Backdrop = kBathBackdrop;

            Add("換気扇のつむじ風", 22,
                "壁のない風呂いすの上。北西と南東の隅の扇風機が縁に沿って逆向きに風を送り、外周につむじ風ができる。",
                "外周の風は時計回りに体と弾を運び、縁から押し出そうとする。中央はバンパー二つが並ぶ無風地帯。外周の補給所は風に乗って崖へ流されやすく、中央の補給所はバンパーにはじかれやすい。",
                c =>
                {
                    c.Arena(0, 0, 24, 24, false, false, false, false);
                    c.Fan(new Vector2(-10, 10), new Vector2(-10, 10), Vector3.right, 20, 4, 12, 0);
                    c.Fan(new Vector2(10, -10), new Vector2(10, -10), Vector3.left, 20, 4, 12, 0);
                    c.Bumper(0, 3, 1.2f);
                    c.Bumper(0, -3, 1.2f);
                    c.AreaCircle(0, 1, 1.6f);
                    c.AreaRect(0, 11.5f, 8, 2.5f);
                    c.AreaRect(0, -11.5f, 8, 2.5f);
                    c.AreaRect(11.5f, 0, 2.5f, 8);
                    c.AreaRect(-11.5f, 0, 2.5f, 8);
                    c.AreaCircle(-8, 10, 1.8f);
                    c.Spawns(new Vector2(-6, 6), new Vector2(6, 6), new Vector2(-6, -6), new Vector2(6, -6));
                }).Backdrop = kBathBackdrop;

            // Stage18〜20 は専用のビルダー(Stage18 は手で作ったもの、Stage19 は BilliardStageBuilder、Stage20 は RouletteStageBuilder)で作るので、ここでは番号を飛ばす
            // (Stage21〜 はこの定義から作る。案は StageProposals.md)
            number = 20;

            // 新しいギミックの本編ステージ(Stage21〜24)

            Add("氷割りゲーム", 22,
                "ちゃぶ台の上のクラッシュアイスゲーム。六角形の氷のタイルを大きな六角形に並べた盤で、出現地点だけは割れない床(タイル4枚分の黒い石)。出現地点は正方形の四隅。盤の外は崖で、壁はない。",
                "序盤は氷の上の積み木を取り合う。ジャンプして氷に着地すると、着地したタイルと隣のタイルにひびが入り、3回で崩れ落ちる(上の積み木も人も一緒に落ちる)。崩れた氷は10秒で元に戻る。" +
                "積み木の少ない軽い人ほど跳べるので、積んで重くなった人の足元を割って落とせる。割れた所が多いほど穴だらけになり、割れない出現地点の小さな床が逃げ場になる。",
                c =>
                {
                    // 半径5(タイル5枚分)の大きな六角形。出現地点は、ひし形に並んだ4枚をまとめた割れない床を4か所(左右・上下に対称)
                    // 床の中心(4枚の真ん中の辺の中点)は (±5.4, ±5.2)。六角形の格子では正方形ぴったりにはできないので、いちばん近い形(縦横の差 4%)
                    // 出現位置の順: 1 北東 / 2 北西 / 3 南東 / 4 南西(どの2か所も、一辺 約10.4m 以上離れる)
                    var spawnFloors = c.IceBoardGroups(Vector2.zero, 5, 2.4f,
                        new[] { new Vector2Int(1, 2), new Vector2Int(1, 3), new Vector2Int(2, 2), new Vector2Int(0, 3) },
                        new[] { new Vector2Int(-3, 2), new Vector2Int(-4, 3), new Vector2Int(-4, 2), new Vector2Int(-3, 3) },
                        new[] { new Vector2Int(3, -2), new Vector2Int(4, -3), new Vector2Int(4, -2), new Vector2Int(3, -3) },
                        new[] { new Vector2Int(-1, -2), new Vector2Int(-1, -3), new Vector2Int(-2, -2), new Vector2Int(0, -3) });
                    c.AreaCircle(0, 0, 2.5f);
                    // 出現地点の床の間(東西・南北) / 盤の縁の4か所
                    c.AreaCircle(9.6f, 0, 2);
                    c.AreaCircle(-9.6f, 0, 2);
                    c.AreaCircle(0, 8.3f, 2);
                    c.AreaCircle(0, -8.3f, 2);
                    c.AreaCircle(7.2f, 8.3f, 1.5f);
                    c.AreaCircle(-7.2f, 8.3f, 1.5f);
                    c.AreaCircle(7.2f, -8.3f, 1.5f);
                    c.AreaCircle(-7.2f, -8.3f, 1.5f);
                    // 出現位置は、割れない床の中心(4枚のタイルの中心の平均)
                    c.Spawns(spawnFloors.ToArray());
                    // 冷たい海に浮かぶ氷の盤(支えなし)。割れない床は黒い石灰岩(背景 IceSea の床のマテリアル)
                }).Backdrop = kIceSeaBackdrop;

            var mahjongStage = Add("こたつの全自動卓", 24,
                "お茶の間のこたつに置いた全自動麻雀卓。全周が縁(壁)の卓の上に、空から4種類の牌が降ってくる。中央の 9×9m はふたで、ふだんは床。" +
                "ふたの真ん中の 3×3m は開かない島で、各プレイヤーの点数と、洗牌までのカウントダウンのランプがある。",
                "牌(東・南・西・北)は触れると取れ、攻撃を受けると手持ちから1枚落とす(やられると全部)。場の牌は積み木に当たると弾かれる。" +
                "同じ牌3枚(ポン)か4種を1枚ずつそろえると、牌が空に集まって巨大になり、ポンの形で中央のふたの上に落ちてくる(近くの人ははじかれる)。" +
                "5秒後に「ツモ！」で洗牌が始まり、島のまわりの4枚の板が下へ開いて、発動した人以外のプレイヤーと積み木が穴の近い縁へ流される(島の上の人は外へ押し出される)。そのあと縁の内側から積み木が補充される。" +
                "牌を持っている人ほど狙われ、あと1枚の人を全員で殴って止めるか、落ちた牌を横取りするかの駆け引きになる。全周が壁なので、落下はふたが開いている間だけ。",
                c =>
                {
                    // 中央のふた(穴)は 9×9m(案の 6×6m の1.5倍)
                    c.Mahjong(0, 0, 26, 26, 9, 9);
                    // 四隅 / 4辺の中央(壁にかぶせる) / ふたの上(閉じている間だけ湧く)
                    c.AreaCircle(-10.5f, -10.5f, 2.5f);
                    c.AreaCircle(10.5f, -10.5f, 2.5f);
                    c.AreaCircle(-10.5f, 10.5f, 2.5f);
                    c.AreaCircle(10.5f, 10.5f, 2.5f);
                    c.AreaRect(0, 11.5f, 6, 3);
                    c.AreaRect(0, -11.5f, 6, 3);
                    c.AreaRect(11.5f, 0, 3, 6);
                    c.AreaRect(-11.5f, 0, 3, 6);
                    c.AreaRect(0, 0, 7.5f, 7.5f);
                    c.Spawns(new Vector2(-7, -7), new Vector2(7, -7), new Vector2(-7, 7), new Vector2(7, 7));
                });
            // 背景は冬のこたつ(卓を大きなこたつの天板の上に置く。BackdropBuilder.Kotatsu.cs)
            mahjongStage.Backdrop = kKotatsuBackdrop;
            // 卓の本体(黒い樹脂の縁・四隅の丸い耳・横のトレー・本体)・各辺の点数表示とプレイヤー表記・点棒入れ・中央の穴の中
            mahjongStage.Dress = c => c.DressMahjongTable(26, 26, 9);

            var finalStage = Add("決勝の特設ステージ", 24,
                "スタジアムの特設ステージ。南北だけ壁があり、東西は崖。左右の広い床(せり上がり塀)が、交互に高台へせり上がっては下がる。",
                "上がっている側は高台と盾になり、下がっている側は見通しが開く。上がった床の側面で弾が跳ね返るので、中央の通路は跳弾が多い。" +
                "床が上がる前に乗っていれば一緒に持ち上がり、高台から撃ち下ろせる(高さ2.5mなので、上がったあとは跳んでも登れない)。東西の崖が落下の場所。",
                c =>
                {
                    // 床はパネルの継ぎ目が見える特設ステージの床(遠近感が分かる程度の控えめな模様。引数は壁の下まで含めた床の広さ)
                    c.FloorMaterial = StadiumStageFloorMaterial(20, 18);
                    c.Arena(0, 0, 20, 16, true, true, false, false);
                    // 左右の床が交互に上下する(1周 38秒 = 床20 + 予兆3 + 上昇2 + 壁10 + 下降3。開始のずれは西 11秒・東 32秒)
                    // 高さは既定の 2.5m(跳んでも登れない。上がる前に乗っていれば一緒に持ち上がる)
                    c.RisingWall(-5.7f, 0, new Vector2(5.7f, 8.2f), 11);
                    c.Tune("m_floorTime", 20);
                    c.Tune("m_warningTime", 3);
                    c.Tune("m_riseTime", 2);
                    c.Tune("m_wallTime", 10);
                    c.Tune("m_lowerTime", 3);
                    c.RisingWall(5.7f, 0, new Vector2(5.7f, 8.2f), 32);
                    c.Tune("m_floorTime", 20);
                    c.Tune("m_warningTime", 3);
                    c.Tune("m_riseTime", 2);
                    c.Tune("m_wallTime", 10);
                    c.Tune("m_lowerTime", 3);
                    c.AreaRect(0, 0, 4, 8);
                    c.AreaRect(0, 5.5f, 16, 3);
                    c.AreaRect(0, -5.5f, 16, 3);
                    c.AreaCircle(-6, 0, 2.5f);
                    c.AreaCircle(6, 0, 2.5f);
                    c.Spawns(new Vector2(-9, 6), new Vector2(9, -6), new Vector2(-9, -6), new Vector2(9, 6));
                });
            finalStage.Backdrop = BackdropBuilder.kArenaRealId;
            // 床の縁の LED の帯と、四隅の照明トラス
            finalStage.Dress = c => c.DressFinalStage();

            var sandbagStage = Add("部室のサンドバッグ", 16,
                "だるま落とし部の部室。全周が壁の部屋の中央に、大きなサンドバッグが立っている。",
                "ハンマーで殴るたびに、殴った人の反対側へ積み木が1個出るので、全員が中央に集まって殴り合い、出た積み木の横取りが起きる。" +
                "殴られ続けたサンドバッグは点滅しながらふくらみ、床に8方向の線が出たあと破裂して、攻撃判定のある積み木を8方向へ撃ち出す。" +
                "破裂が近づくと、殴り続けるか離れるかの読み合いになり、破裂の弾は壁で跳ね返って連鎖する。サンドバッグは10秒で元に戻る。ふつうの積み木の生成は少なめ。",
                c =>
                {
                    c.Arena(0, 0, 26, 26, true, true, true, true);
                    c.Sandbag(0, 0, 1.5f);
                    c.AreaCircle(-10, -10, 2);
                    c.AreaCircle(10, -10, 2);
                    c.AreaCircle(-10, 10, 2);
                    c.AreaCircle(10, 10, 2);
                    // 南北の壁にかぶせる
                    c.AreaRect(0, 11.5f, 8, 3);
                    c.AreaRect(0, -11.5f, 8, 3);
                    c.Spawns(new Vector2(-6.5f, -6.5f), new Vector2(6.5f, -6.5f), new Vector2(-6.5f, 6.5f), new Vector2(6.5f, 6.5f));
                });
            sandbagStage.Backdrop = BackdropBuilder.kClubroomRealId;
            sandbagStage.SpawnIntervalScale = 1.6f;

            // ミニゲーム由来のギミックの本編ステージ(Stage25〜26)。計画は MinigameStagePlans.md

            var kakizomeStage = Add("書き初めの半紙", 24,
                "お正月の座卓に広げた書き初めの半紙の上。北と南を文鎮が押さえ、東西の端は座卓からはみ出した崖。歩いた跡と、打った積み木の通り道に、自分の色の墨の線が引かれる。下敷きがのぞく補給所には墨が付かない。",
                "墨の線は、引いた本人が通り過ぎて足元から離れると「速い道」になる(立ち止まっていても、まっすぐ歩いても速くならない)。補給所への道を一度引いておき、あとからその道を走って積み木を集める。" +
                "積むほど筆が細くなり、軽い人ほど太い道を引けるので、積んだ人は道を作りにくく、軽い人に回り込まれる。撃った積み木は一直線に墨の線を引き、文鎮で跳ね返るとその先まで伸びる。" +
                "相手の道を撃ち抜いて上書きするのも、自分の逃げ道を先に引いておくのも、ショット1本でできる。墨は10秒で乾くので、道は最近通った所だけになる。",
                c =>
                {
                    c.Arena(0, 0, 28, 20, true, true, false, false);
                    // 下敷き(墨が付かない床)。補給所と同じ形
                    var feltRects = new[] { new Rect(-3, 6.5f, 6, 2), new Rect(-3, -8.5f, 6, 2), new Rect(10.5f, -2, 2, 4), new Rect(-12.5f, -2, 2, 4) };
                    var feltCircles = new[] { new Vector3(0, 0, 2.5f), new Vector3(7, 0, 1.5f), new Vector3(-7, 0, 1.5f) };
                    c.InkTrail(new Rect(-14, -10, 28, 20), feltRects, feltCircles);
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaRect(0, 7.5f, 6, 2);
                    c.AreaRect(0, -7.5f, 6, 2);
                    c.AreaCircle(7, 0, 1.5f);
                    c.AreaCircle(-7, 0, 1.5f);
                    c.AreaRect(11.5f, 0, 2, 4);
                    c.AreaRect(-11.5f, 0, 2, 4);
                    c.Spawns(new Vector2(-8, -5), new Vector2(8, 5), new Vector2(-8, 5), new Vector2(8, -5));
                });
            kakizomeStage.Backdrop = kKakizomeBackdrop;
            // 北と南の壁を文鎮に見立てる
            kakizomeStage.Dress = c => c.DressBunchinWalls();

            Add("縁側のねずみ花火", 24,
                "花火の夜の縁側。北は雨戸、東西は柱、南は庭へ落ちる崖。板の上に水を張ったバケツが2つと、庭寄りに水風船(バンパー)が2つ。ねずみ花火の火種が、いちばん高く積んだ人に付く。",
                "開始から15秒たつと、いちばん高く積んだ人の頭でねずみ花火が回り出す。持っている人は少し速くなり、積み木かハンマーでだれかを崩すと火種がその人に移る。" +
                "10秒の時間切れで、持っている人の積み木が上から1つずつ爆発してはじけ飛び(頭だけならやられる)、まわりへの流れ弾になる。次の火種は15秒後。ほかの人はバケツの柱を回って逃げ、積み木を撃って近寄らせない。" +
                "庭寄りに逃げると水風船にはじかれて崖へ飛ばされるので、逃げ道は北側に偏る。勝っている人ほど火種を押し付けられるので、積みすぎは損になる。",
                c =>
                {
                    c.Arena(0, 0, 28, 20, true, false, true, true);
                    c.Bucket(-6, 1, 1.25f, 1.5f);
                    c.Bucket(6, 1, 1.25f, 1.5f);
                    c.WaterBalloon(-3, -4.5f, 1.25f);
                    c.WaterBalloon(3, -4.5f, 1.25f);
                    c.NezumiHanabi();
                    c.AreaCircle(0, 0, 2.5f);
                    c.AreaCircle(-10, 1, 1.5f);
                    c.AreaCircle(10, 1, 1.5f);
                    c.AreaRect(-5, 8, 5, 2);
                    c.AreaRect(5, 8, 5, 2);
                    c.AreaRect(-5, -7.5f, 5, 2);
                    c.AreaRect(5, -7.5f, 5, 2);
                    // 2人のときに使う最初の2か所は、左右で同じ条件になる組
                    c.Spawns(new Vector2(-11, -3), new Vector2(11, -3), new Vector2(-11, 5), new Vector2(11, 5));
                }).Backdrop = kHanabiEngawaBackdrop;

            //----------------------------------------
            // 追加ギミックの確認用ステージ(GimmickDebugStage01〜)。背景なし・種類の数の制限なし
            //----------------------------------------
            BeginSeries(kGimmickDebugPrefix);

            Add("追加ギミック見本市", 30,
                "追加ギミック6種(せり上がり塀・加速床/減速床・移動床・ワープゲート・シューターレーン・回転砲台)を1つの闘技場にまとめた確認用ステージ。",
                "北西の塀が波のように立ち上がって壁と高台を作り、北東の加速床・減速床で弾と体の速さが変わる。南西の穴は移動床でしか渡れず、ワープゲートは色(グループ)ごとに行き先が決まっている。東のシューターレーンは乗った積み木を一直線に撃ち出し、中央南の回転砲台は生成命令のたびに積み木を扇状にばらまく。",
                c =>
                {
                    c.MaxGimmickTypes = int.MaxValue;

                    // 遊べる範囲 36×32m。南西に穴(移動床で渡る)を空けた床と、四方の壁
                    c.Floor(0, 3, 38, 28);
                    c.Floor(0, -15.5f, 38, 3);
                    c.Floor(-17, -12.5f, 4, 3);
                    c.Floor(8, -12.5f, 22, 3);
                    c.Wall(0, 16.5f, 38, 1);
                    c.Wall(0, -16.5f, 38, 1);
                    c.Wall(18.5f, 0, 1, 34);
                    c.Wall(-18.5f, 0, 1, 34);

                    // 案1: せり上がり塀(北西)。開始を0.3秒ずつずらして、西から東へ波のように立ち上がる
                    for (int i = 0; i < 5; i++) c.RisingWall(-15 + i * 2, 12, new Vector2(2, 1.5f), i * 0.3f);

                    // 案2: 加速床・減速床(北東)
                    c.SpeedFloor(4, 12, new Vector2(3, 3), true);
                    c.SpeedFloor(10, 12, new Vector2(3, 3), false);

                    // 案3: 移動床(南西の穴を往復)
                    c.MovingFloor(new Vector2(2.9f, 2.9f), MovingFloorGimmick.LoopMode.PingPong, 2.5f, 1.5f,
                        new Vector2(-13.5f, -12.5f), new Vector2(-4.5f, -12.5f));

                    // 案4: ワープゲート
                    //  グループ0(どちらも・ランダム): 西・北・南東の3か所
                    c.WarpGate(-15, 4, 90, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(0, 9, 180, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(16, -12.5f, 270, 0, WarpGateGimmick.TargetType.Both, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.Keep);
                    //  グループ1(プレイヤーのみ・順番)
                    c.WarpGate(-9, -7, 0, 1, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    c.WarpGate(8, 4, 0, 1, WarpGateGimmick.TargetType.Players, WarpGateGimmick.Selection.Sequential, WarpGateGimmick.Orientation.Keep);
                    //  グループ2(積み木のみ・ゲートの向きを基準に回す)
                    c.WarpGate(-15, -4, 90, 2, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);
                    c.WarpGate(16, 10, 270, 2, WarpGateGimmick.TargetType.Blocks, WarpGateGimmick.Selection.Random, WarpGateGimmick.Orientation.RelativeToGate);

                    // 案5: シューターレーン(東: 西向き / 南東: 北向き)
                    c.ShooterLane(15.5f, 3, 270, new Vector2(2.5f, 3));
                    c.ShooterLane(12, -7, 0, new Vector2(2.5f, 3));

                    // 案6: 回転砲台(中央南。生成エリアの一種)
                    c.Cannon(2, -6, 0, TumikiCannon.RotationMode.Spin, 1, 4);

                    // 積み木の生成エリア
                    c.AreaCircle(0, 2, 2.5f);
                    c.AreaRect(-11, 8, 6, 3);
                    c.AreaRect(7, 8.5f, 6, 2.5f);
                    c.AreaCircle(-11, -2, 2);
                    c.AreaRect(8, -12.5f, 6, 3);
                    c.AreaCircle(12, -1, 1.8f);
                    c.Spawns(new Vector2(-6, 0), new Vector2(6, -1), new Vector2(-2, 6), new Vector2(-3, -6));
                });

            // DebugStage31〜70 は、DebugStage21〜28 と同じ浅い角度のカメラで見下ろす
            foreach (var def in list)
            {
                if (InNumberRange(def.Id, kDebugPrefix, 31, 70)) def.CameraPitch = kLowCameraPitch;
            }
            return list;
        }

        //========================================
        // ステージの組み立て
        //========================================

        // ステージ1つ分の組み立てと、配置の検証(床の上か・ギミックと重なっていないか)を座標の計算で行う
        // (開いている他のシーンの物と混ざらないよう、物理演算は使わない)
        partial class Ctx
        {
            public Scene Scene;
            public Transform Stage, Gimmicks, Areas;
            public readonly List<Rect> Floors = new List<Rect>();
            public readonly List<Vector2> SpawnPoints = new List<Vector2>();
            public readonly List<TumikiSpawnArea> AreaList = new List<TumikiSpawnArea>();
            public readonly List<string> AreaDesc = new List<string>();
            // 積み木を置けない場所(バンパー・扇風機の当たり判定)を円で近似
            public readonly List<Vector3> Blockers = new List<Vector3>(); // x, z, 半径
            public readonly List<Vector3> Tables = new List<Vector3>();   // x, z, 半径
            public readonly SortedSet<string> GimmickTypes = new SortedSet<string>();
            // ギミックの種類ごとの数(名前 → 数)
            public readonly Dictionary<string, int> GimmickCounts = new Dictionary<string, int>();
            // 1ステージに置いてよいギミックの種類の数(ギミックを試すステージでは増やす)
            public int MaxGimmickTypes = 2;
            // 床・壁の見た目(背景に合わせる場合。null なら既定)
            public Material FloorMaterial, WallMaterial;
            int m_fanIndex;

            public void Floor(float cx, float cz, float w, float d)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = $"Floor_{Floors.Count}";
                go.transform.SetParent(Stage, false);
                go.transform.localPosition = new Vector3(cx, -0.5f, cz);
                go.transform.localScale = new Vector3(w, 1.0f, d);
                go.GetComponent<Renderer>().sharedMaterial = FloorMaterial != null ? FloorMaterial : Load<Material>(kStageMaterial);
                go.isStatic = true;
                Floors.Add(new Rect(cx - w * 0.5f, cz - d * 0.5f, w, d));
            }

            public void Wall(float cx, float cz, float w, float d)
            {
                var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "Wall";
                go.transform.SetParent(Stage, false);
                go.transform.localPosition = new Vector3(cx, kWallHeight * 0.5f, cz);
                go.transform.localScale = new Vector3(w, kWallHeight, d);
                go.GetComponent<Renderer>().sharedMaterial = WallMaterial != null ? WallMaterial : SeeThroughWallMaterial();
                go.AddComponent<ReflectWall>();
                go.isStatic = true;
            }

            // 遊べる範囲 w×d の床。壁を置く辺は壁の下まで床を伸ばす
            public void Arena(float cx, float cz, float w, float d, bool north, bool south, bool east, bool west)
            {
                float xMin = cx - w * 0.5f - (west ? 1 : 0);
                float xMax = cx + w * 0.5f + (east ? 1 : 0);
                float zMin = cz - d * 0.5f - (south ? 1 : 0);
                float zMax = cz + d * 0.5f + (north ? 1 : 0);
                Floor((xMin + xMax) * 0.5f, (zMin + zMax) * 0.5f, xMax - xMin, zMax - zMin);
                float fw = xMax - xMin, fd = zMax - zMin, mx = (xMin + xMax) * 0.5f, mz = (zMin + zMax) * 0.5f;
                if (north) Wall(mx, zMax - 0.5f, fw, 1);
                if (south) Wall(mx, zMin + 0.5f, fw, 1);
                if (east) Wall(xMax - 0.5f, mz, 1, fd);
                if (west) Wall(xMin + 0.5f, mz, 1, fd);
            }

            public void Bumper(float x, float z, float scale)
            {
                var go = Place("Bumper", new Vector3(x, 0, z));
                go.transform.localScale = new Vector3(scale, 1.0f, scale);
                Blockers.Add(new Vector3(x, z, kBumperBaseRadius * scale * 1.12f)); // 外周のリングまで
                Count("バンパー");
            }

            // ギミックを1つ数える(説明の「ギミック」の欄と、種類の数の検証に使う)
            public void Count(string gimmickName)
            {
                GimmickTypes.Add(gimmickName);
                GimmickCounts.TryGetValue(gimmickName, out int n);
                GimmickCounts[gimmickName] = n + 1;
            }

            // speed: 往復の速さ(0なら止まったまま)
            public void Fan(Vector2 a, Vector2 b, Vector3 dir, float length, float width, float force, float speed)
            {
                var group = new GameObject($"Fan_Group_{m_fanIndex++}").transform;
                group.SetParent(Gimmicks, false);
                var pa = new GameObject("PointA").transform;
                pa.SetParent(group, false);
                pa.position = new Vector3(a.x, 0, a.y);
                var pb = new GameObject("PointB").transform;
                pb.SetParent(group, false);
                pb.position = new Vector3(b.x, 0, b.y);

                var go = Place("Fan", pa.position, group);
                var fan = go.GetComponent<FanGimmick>();
                var so = new SerializedObject(fan);
                so.FindProperty("m_pointA").objectReferenceValue = pa;
                so.FindProperty("m_pointB").objectReferenceValue = pb;
                so.FindProperty("m_windDirection").vector3Value = dir.normalized;
                so.FindProperty("m_windLength").floatValue = length;
                so.FindProperty("m_windSize").vector2Value = new Vector2(width, 2.0f);
                so.FindProperty("m_windForce").floatValue = force;
                so.FindProperty("m_moveSpeed").floatValue = speed;
                so.ApplyModifiedPropertiesWithoutUndo();
                go.transform.rotation = Quaternion.LookRotation(new Vector3(dir.x, 0, dir.z));
                fan.ApplyParticleSettings();

                // 往復の経路全体を積み木を置けない場所にする(点で近似)
                int steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(a, b)));
                for (int i = 0; i <= steps; i++)
                {
                    Vector2 p = Vector2.Lerp(a, b, (float)i / steps);
                    Blockers.Add(new Vector3(p.x, p.y, 0.8f));
                }
                Count("扇風機");
            }

            public void Turntable(float x, float z, float radius, bool clockwise, float speed)
            {
                var go = Place("Turntable", new Vector3(x, 0, z));
                var table = go.GetComponent<TurntableGimmick>();
                go.name = clockwise ? "Turntable_Clockwise" : "Turntable_CounterClockwise";
                var so = new SerializedObject(table);
                so.FindProperty("m_direction").enumValueIndex = (int)(clockwise ? TurntableGimmick.Direction.Clockwise : TurntableGimmick.Direction.CounterClockwise);
                so.FindProperty("m_radius").floatValue = radius;
                so.FindProperty("m_speed").floatValue = speed;
                so.ApplyModifiedPropertiesWithoutUndo();
                table.ApplyShape();
                Tables.Add(new Vector3(x, z, radius));
                Count("回転台");
            }

            //---- 追加ギミック(プレハブは AdditionalGimmickBuilder が作る) ----

            int m_movingFloorIndex;

            // せり上がり塀。phaseOffset: 開始のずれ(秒)。並べて少しずつずらすと波のように立ち上がる
            // 高さはジャンプで登れない kRisingWallHeight(せり上がるときに乗っていれば、持ち上げられて上に乗れる)
            // height: 上がったときの高さ(既定はジャンプで登れない高さ。広い床として使うときは低くして、跳び乗れるようにする)
            public void RisingWall(float x, float z, Vector2 size, float phaseOffset, float height = kRisingWallHeight)
            {
                var go = Place(AdditionalGimmickBuilder.kRisingWall, new Vector3(x, 0, z));
                var wall = go.GetComponent<RisingWallGimmick>();
                var so = new SerializedObject(wall);
                so.FindProperty("m_size").vector2Value = size;
                so.FindProperty("m_wallHeight").floatValue = height;
                so.FindProperty("m_phaseOffset").floatValue = phaseOffset;
                so.ApplyModifiedPropertiesWithoutUndo();
                wall.ApplyShape();
                Count("せり上がり塀");
            }

            public void SpeedFloor(float x, float z, Vector2 size, bool accelerate)
            {
                var go = Place(accelerate ? AdditionalGimmickBuilder.kAccelerateFloor : AdditionalGimmickBuilder.kDecelerateFloor, new Vector3(x, 0, z));
                var floor = go.GetComponent<SpeedFloorGimmick>();
                var so = new SerializedObject(floor);
                so.FindProperty("m_size").vector2Value = size;
                so.ApplyModifiedPropertiesWithoutUndo();
                floor.ApplyShape();
                Count(accelerate ? "加速床" : "減速床");
            }

            // 移動床。points の順に移動する(最初の地点から始める)。床の上面は床と同じ高さ
            public void MovingFloor(Vector2 size, MovingFloorGimmick.LoopMode mode, float speed, float wait, params Vector2[] points)
            {
                var group = new GameObject($"MovingFloor_Group_{m_movingFloorIndex++}").transform;
                group.SetParent(Gimmicks, false);
                var go = Place(AdditionalGimmickBuilder.kMovingFloor, new Vector3(points[0].x, 0, points[0].y), group);
                var floor = go.GetComponent<MovingFloorGimmick>();
                var so = new SerializedObject(floor);
                var list = so.FindProperty("m_waypoints");
                list.arraySize = points.Length;
                for (int i = 0; i < points.Length; i++)
                {
                    var t = new GameObject($"Point{i}").transform;
                    t.SetParent(group, false);
                    t.position = new Vector3(points[i].x, 0, points[i].y);
                    var element = list.GetArrayElementAtIndex(i);
                    element.FindPropertyRelative("Point").objectReferenceValue = t;
                    element.FindPropertyRelative("WaitTime").floatValue = -1.0f;
                }
                so.FindProperty("m_size").vector2Value = size;
                so.FindProperty("m_loopMode").enumValueIndex = (int)mode;
                so.FindProperty("m_speed").floatValue = speed;
                so.FindProperty("m_waitTime").floatValue = wait;
                so.ApplyModifiedPropertiesWithoutUndo();
                floor.ApplyShape();
                Count("移動床");
            }

            // ワープゲート。yaw: ゲートの向き(ゲートの向きを基準に回す方式で使う)
            public void WarpGate(float x, float z, float yaw, int group, WarpGateGimmick.TargetType target,
                WarpGateGimmick.Selection selection, WarpGateGimmick.Orientation orientation, float radius = 1.0f)
            {
                var go = Place(AdditionalGimmickBuilder.kWarpGate, new Vector3(x, 0, z));
                go.transform.rotation = Quaternion.Euler(0, yaw, 0);
                go.name = $"WarpGate_G{group}_{target}";
                var gate = go.GetComponent<WarpGateGimmick>();
                var so = new SerializedObject(gate);
                so.FindProperty("m_radius").floatValue = radius;
                so.FindProperty("m_group").intValue = group;
                so.FindProperty("m_target").enumValueIndex = (int)target;
                so.FindProperty("m_selection").enumValueIndex = (int)selection;
                so.FindProperty("m_orientation").enumValueIndex = (int)orientation;
                so.ApplyModifiedPropertiesWithoutUndo();
                gate.ApplyShape();
                Count("ワープゲート");
            }

            // シューターレーン。yaw: 飛ばす向き(0 = 北(+Z))。size: 幅×長さ
            public void ShooterLane(float x, float z, float yaw, Vector2 size)
            {
                var go = Place(AdditionalGimmickBuilder.kShooterLane, new Vector3(x, 0, z));
                go.transform.rotation = Quaternion.Euler(0, yaw, 0);
                var lane = go.GetComponent<ShooterLaneGimmick>();
                var so = new SerializedObject(lane);
                so.FindProperty("m_size").vector2Value = size;
                so.ApplyModifiedPropertiesWithoutUndo();
                lane.ApplyShape();
                Count("シューターレーン");
            }

            // 回転砲台(生成エリアの一種。TumikiSpawner の命令で積み木を撃つ)。yaw: 首振り・固定の基準の向き
            public void Cannon(float x, float z, float yaw, TumikiCannon.RotationMode mode, int minAmount, int maxAmount)
            {
                var go = Place(AdditionalGimmickBuilder.kCannon, new Vector3(x, 0, z));
                go.transform.rotation = Quaternion.Euler(0, yaw, 0);
                var cannon = go.GetComponent<TumikiCannon>();
                var so = new SerializedObject(cannon);
                so.FindProperty("m_rotationMode").enumValueIndex = (int)mode;
                so.FindProperty("m_minAmount").intValue = minAmount;
                so.FindProperty("m_maxAmount").intValue = maxAmount;
                float radius = so.FindProperty("m_radius").floatValue;
                so.ApplyModifiedPropertiesWithoutUndo();
                cannon.ApplyShape();
                Blockers.Add(new Vector3(x, z, radius + 0.1f));
                Count("回転砲台");
            }

            public void AreaRect(float x, float z, float w, float d)
            {
                AddArea(x, z, TumikiSpawnArea.Shape.Rectangle, new Vector2(w, d), 0);
                AreaDesc.Add($"矩形{w}×{d}");
            }

            public void AreaCircle(float x, float z, float r)
            {
                AddArea(x, z, TumikiSpawnArea.Shape.Circle, Vector2.zero, r);
                AreaDesc.Add($"円形 半径{r}");
            }

            void AddArea(float x, float z, TumikiSpawnArea.Shape shape, Vector2 size, float radius)
            {
                var go = Place("TumikiSpawnArea", new Vector3(x, 0, z), Areas);
                go.name = $"SpawnArea_{AreaList.Count + 1}_{shape}";
                var area = go.GetComponent<TumikiSpawnArea>();
                ConfigureArea(area, shape, size, radius);
                AreaList.Add(area);
            }

            public void Spawns(params Vector2[] points) => SpawnPoints.AddRange(points);

            //---- 本編 Stage21〜 の新しいギミック ----

            // 作っているステージの id(メッシュのアセットの名前に使う)と、メッシュをアセットに保存するか(検証だけの組み立てでは保存しない)
            public string Id;
            public bool SaveMeshes;
            // 積み木の生成(TumikiSpawner)ができたあとに、参照を入れる先(コンポーネントとプロパティ名)
            public readonly List<(Object target, string property)> SpawnerLinks = new List<(Object, string)>();
            MeshAssetStore m_meshStore;

            // 床として扱う範囲(当たり判定のある床をギミックが自分で作る所。配置の検証にだけ使う)
            public void FloorRegion(Rect rect) => Floors.Add(rect);

            // 割れる氷。fill の範囲のうち、すでに置いた動かない床のない所を、六角形のタイル(向かい合う辺の間 flat m)で埋める
            // タイルは動かない床(Rigidbody なし)。動かない床と重なる所は切り取る(すき間も重なりもできない)
            public void IceField(Rect fill, float flat)
            {
                var root = new GameObject("IceField");
                root.transform.SetParent(Gimmicks, false);
                var ice = root.AddComponent<IceFloorGimmick>();
                var mats = new IceMaterials();
                var solid = new List<Rect>(Floors);

                float apothem = flat * 0.5f;
                float circum = apothem / Mathf.Cos(30.0f * Mathf.Deg2Rad);
                int rMax = Mathf.CeilToInt(Mathf.Max(fill.width, fill.height) / (1.5f * circum)) + 2;
                int qMax = Mathf.CeilToInt(Mathf.Max(fill.width, fill.height) / flat) + rMax + 2;
                var tiles = new List<(int q, int r, Vector2 c, List<List<Vector2>> pieces)>();
                for (int r = -rMax; r <= rMax; r++)
                {
                    for (int q = -qMax; q <= qMax; q++)
                    {
                        Vector2 c = new Vector2(fill.center.x + flat * (q + r * 0.5f), fill.center.y + 1.5f * circum * r);
                        if (c.x < fill.xMin - circum || c.x > fill.xMax + circum || c.y < fill.yMin - circum || c.y > fill.yMax + circum) continue;
                        var hex = new List<Vector2>();
                        for (int k = 0; k < 6; k++)
                        {
                            float a = (30.0f + 60.0f * k) * Mathf.Deg2Rad;
                            hex.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * circum);
                        }
                        // 範囲の中だけ残し、動かない床の所を切り取る
                        var pieces = new List<List<Vector2>> { Poly.ClipToRect(hex, fill) };
                        foreach (var s in solid)
                        {
                            var next = new List<List<Vector2>>();
                            foreach (var p in pieces) next.AddRange(Poly.Subtract(p, s));
                            pieces = next;
                        }
                        pieces.RemoveAll(p => p.Count < 3 || Poly.Area(p) < 0.01f);
                        if (pieces.Count > 0) tiles.Add((q, r, c, pieces));
                    }
                }

                var specs = new List<IceTileSpec>();
                foreach (var (q, r, c, pieces) in tiles) specs.Add(new IceTileSpec { Q = q, R = r, Pivot = c, Pieces = pieces });
                BuildIceTiles(root, ice, specs, apothem, mats);
                FloorRegion(fill);
            }

            // 割れる氷の盤。中心 center・半径 radius(タイルの数)の大きな六角形に、六角形のタイル(向かい合う辺の間 flat m)を並べる
            // solidCenters(六角形の格子の軸座標)を中心にした7枚分(中心と周りの6枚)は、割れない床(出現地点など)にする
            // 盤の外は崖。動かない床・壁は置かない
            public void IceBoard(Vector2 center, int radius, float flat, params Vector2Int[] solidCenters)
            {
                var groups = new Vector2Int[solidCenters.Length][];
                (int dq, int dr)[] dirs = { (0, 0), (1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1) };
                for (int i = 0; i < solidCenters.Length; i++)
                {
                    groups[i] = new Vector2Int[dirs.Length];
                    for (int k = 0; k < dirs.Length; k++) groups[i][k] = solidCenters[i] + new Vector2Int(dirs[k].dq, dirs[k].dr);
                }
                IceBoardGroups(center, radius, flat, groups);
            }

            // 割れる氷の盤(割れない床をタイルの組で指定する版)。solidGroups の組ごとに、そのタイルをまとめて割れない床(出現地点など)にする
            // 戻り値: 組ごとの床の中心(タイルの中心の平均。出現位置に使う)
            public List<Vector2> IceBoardGroups(Vector2 center, int radius, float flat, params Vector2Int[][] solidGroups)
            {
                var root = new GameObject("IceField");
                root.transform.SetParent(Gimmicks, false);
                var ice = root.AddComponent<IceFloorGimmick>();
                var mats = new IceMaterials();
                float apothem = flat * 0.5f;
                float circum = apothem / Mathf.Cos(30.0f * Mathf.Deg2Rad);
                Vector2 CellCenter(int q, int r) => center + new Vector2(flat * (q + r * 0.5f), 1.5f * circum * r);
                int Distance(int dq, int dr) => Mathf.Max(Mathf.Abs(dq), Mathf.Max(Mathf.Abs(dr), Mathf.Abs(dq + dr)));

                var specs = new List<IceTileSpec>();
                var clusters = new List<IceTileSpec>();
                var centers = new List<Vector2>();
                foreach (var group in solidGroups)
                {
                    Vector2 sum = Vector2.zero;
                    foreach (var cell in group) sum += CellCenter(cell.x, cell.y);
                    Vector2 c = sum / Mathf.Max(1, group.Length);
                    centers.Add(c);
                    clusters.Add(new IceTileSpec { Q = group[0].x, R = group[0].y, Pivot = c, Pieces = new List<List<Vector2>>(), Solid = true });
                }
                for (int r = -radius; r <= radius; r++)
                {
                    for (int q = -radius; q <= radius; q++)
                    {
                        if (Distance(q, r) > radius) continue;
                        var hex = Poly.Hexagon(CellCenter(q, r), circum);
                        int cluster = -1;
                        for (int i = 0; i < solidGroups.Length; i++)
                        {
                            foreach (var cell in solidGroups[i]) if (cell.x == q && cell.y == r) cluster = i;
                        }
                        if (cluster >= 0) clusters[cluster].Pieces.Add(hex);
                        else specs.Add(new IceTileSpec { Q = q, R = r, Pivot = CellCenter(q, r), Pieces = new List<List<Vector2>> { hex } });
                    }
                }
                specs.AddRange(clusters);
                BuildIceTiles(root, ice, specs, apothem, mats);
                return centers;
            }

            // 氷のタイル1枚分(割れない床なら、7枚分を1つにまとめたもの)
            class IceTileSpec
            {
                public int Q, R;
                public Vector2 Pivot;
                public List<List<Vector2>> Pieces;
                public bool Solid;
            }

            // タイルを組み立てて IceFloorGimmick に入れる
            //  ・Root(当たり判定。崩れたら落とす) → Visual(見た目。予兆で揺らす) → 縁・ひび
            //  ・メッシュはステージごとに1つのアセットへまとめて保存する
            void BuildIceTiles(GameObject root, IceFloorGimmick ice, List<IceTileSpec> specs, float apothem, IceMaterials mats)
            {
                if (SaveMeshes) m_meshStore = new MeshAssetStore($"{kMeshDir}/{Id}_IceTiles.asset");
                var index = new Dictionary<(int, int), int>();
                for (int i = 0; i < specs.Count; i++) if (!specs[i].Solid) index[(specs[i].Q, specs[i].R)] = i;
                (int dq, int dr)[] dirs = { (1, 0), (1, -1), (0, -1), (-1, 0), (-1, 1), (0, 1) };
                Material solidMat = FloorMaterial != null ? FloorMaterial : Load<Material>(kStageMaterial);

                var so = new SerializedObject(ice);
                var list = so.FindProperty("m_tiles");
                list.arraySize = specs.Count;
                for (int i = 0; i < specs.Count; i++)
                {
                    var spec = specs[i];
                    int q = spec.Q, r = spec.R;
                    Vector2 c = spec.Pivot;
                    var pieces = spec.Pieces;
                    string name = spec.Solid ? $"SolidFloor_{q}_{r}" : $"IceTile_{q}_{r}";
                    var go = new GameObject(name);
                    go.transform.SetParent(root.transform, false);
                    go.transform.localPosition = new Vector3(c.x, 0, c.y);
                    var body = Poly.PrismMesh(pieces, c, 1.0f, name);
                    m_meshStore?.Add(body);
                    var col = go.AddComponent<MeshCollider>();
                    col.sharedMesh = body;
                    var visual = new GameObject("Visual").transform;
                    visual.SetParent(go.transform, false);
                    visual.gameObject.AddComponent<MeshFilter>().sharedMesh = body;
                    var renderer = visual.gameObject.AddComponent<MeshRenderer>();
                    renderer.sharedMaterial = spec.Solid ? solidMat : mats.Ice;

                    Renderer edge = null;
                    var cracks = new Renderer[spec.Solid ? 0 : 2];
                    if (!spec.Solid)
                    {
                        var edgeMesh = Poly.EdgeMesh(pieces, c, 0.07f, 0.006f, $"IceEdge_{q}_{r}");
                        m_meshStore?.Add(edgeMesh);
                        edge = MeshChild(visual, "Edge", edgeMesh, mats.Edge);
                        var rng = new System.Random(q * 7919 + r * 104729 + 17);
                        for (int k = 0; k < cracks.Length; k++)
                        {
                            var crackMesh = Poly.CrackMesh(pieces, c, apothem, k == 0 ? 2 : 3, rng, 0.05f, 0.008f + k * 0.001f, $"IceCrack{k}_{q}_{r}");
                            m_meshStore?.Add(crackMesh);
                            cracks[k] = MeshChild(visual, $"Crack{k + 1}", crackMesh, mats.Crack);
                            // ひびは割れてから見せる(エディタ・ステージの写真では無傷に見えるように)
                            cracks[k].enabled = false;
                        }
                    }

                    var e = list.GetArrayElementAtIndex(i);
                    e.FindPropertyRelative("Q").intValue = q;
                    e.FindPropertyRelative("R").intValue = r;
                    e.FindPropertyRelative("Root").objectReferenceValue = go.transform;
                    e.FindPropertyRelative("Visual").objectReferenceValue = visual;
                    e.FindPropertyRelative("Body").objectReferenceValue = renderer;
                    e.FindPropertyRelative("Collider").objectReferenceValue = col;
                    e.FindPropertyRelative("Edge").objectReferenceValue = edge;
                    e.FindPropertyRelative("Solid").boolValue = spec.Solid;
                    e.FindPropertyRelative("Depth").floatValue = 1.0f;
                    var cr = e.FindPropertyRelative("Cracks");
                    cr.arraySize = cracks.Length;
                    for (int k = 0; k < cracks.Length; k++) cr.GetArrayElementAtIndex(k).objectReferenceValue = cracks[k];
                    var neighbors = new List<int>();
                    if (!spec.Solid) foreach (var (dq, dr) in dirs) if (index.TryGetValue((q + dq, r + dr), out int n)) neighbors.Add(n);
                    var nb = e.FindPropertyRelative("Neighbors");
                    nb.arraySize = neighbors.Count;
                    for (int k = 0; k < neighbors.Count; k++) nb.GetArrayElementAtIndex(k).intValue = neighbors[k];

                    // 上から見た形(継ぎ目の処理用。Root からの相対)と、配置の検証用の床
                    var points = new List<Vector2>();
                    var sizes = new List<int>();
                    foreach (var piece in pieces)
                    {
                        sizes.Add(piece.Count);
                        foreach (var p in piece) points.Add(p - c);
                        FloorPolygons.Add(piece);
                    }
                    var pp = e.FindPropertyRelative("Points");
                    pp.arraySize = points.Count;
                    for (int k = 0; k < points.Count; k++) pp.GetArrayElementAtIndex(k).vector2Value = points[k];
                    var ps = e.FindPropertyRelative("PieceSizes");
                    ps.arraySize = sizes.Count;
                    for (int k = 0; k < sizes.Count; k++) ps.GetArrayElementAtIndex(k).intValue = sizes[k];
                }
                so.ApplyModifiedPropertiesWithoutUndo();
                m_meshStore?.Save();
                Count("割れる氷");
            }

            // 全自動麻雀卓。遊べる範囲 w×d(全周が壁)の中央に lw×ld のふた(閉じている間は床、開くと穴)
            // ふたの真ん中の island 四方は開かない島(中央の装飾)。ふたは正方形(lw = ld)として板を作る
            public void Mahjong(float cx, float cz, float w, float d, float lw, float ld, float island = 3.0f)
            {
                var felt = LitMaterial("MahjongFelt", new Color(0.2f, 0.36f, 0.27f), 0.04f);
                BackdropBuilder.ApplyMahjongFelt(felt, false);
                var floorBefore = FloorMaterial;
                FloorMaterial = felt;
                float xMin = cx - w * 0.5f - 1, xMax = cx + w * 0.5f + 1, zMin = cz - d * 0.5f - 1, zMax = cz + d * 0.5f + 1;
                float lx0 = cx - lw * 0.5f, lx1 = cx + lw * 0.5f, lz0 = cz - ld * 0.5f, lz1 = cz + ld * 0.5f;
                // ふたの周りの床(ふたの所だけ空ける)
                Floor((xMin + xMax) * 0.5f, (lz1 + zMax) * 0.5f, xMax - xMin, zMax - lz1);
                Floor((xMin + xMax) * 0.5f, (zMin + lz0) * 0.5f, xMax - xMin, lz0 - zMin);
                Floor((lx1 + xMax) * 0.5f, cz, xMax - lx1, ld);
                Floor((xMin + lx0) * 0.5f, cz, lx0 - xMin, ld);
                FloorMaterial = floorBefore;
                Wall(cx, zMax - 0.5f, xMax - xMin, 1);
                Wall(cx, zMin + 0.5f, xMax - xMin, 1);
                Wall(xMax - 0.5f, cz, 1, zMax - zMin);
                Wall(xMin + 0.5f, cz, 1, zMax - zMin);

                var root = new GameObject("MahjongTable");
                root.transform.SetParent(Gimmicks, false);
                root.transform.position = new Vector3(cx, 0, cz);
                var table = root.AddComponent<MahjongTable>();

                // ふた(上面が床の高さ)。動かない床と同じく Rigidbody なし
                //  ・当たり判定は lw×ld の箱1つ(見た目なし)。開くと消える
                //  ・見た目は、中央の島(island 四方。開かない)のまわりの4枚の台形の板。外側の辺の蝶番を軸に、内側の辺から下へ開く
                //  ・島の上面に中央の装飾(Nakagawa/MahjongConsole。点数とカウントダウンのランプ)
                //  ・穴の口(島のまわり)に暗がりの板(Nakagawa/HoleDarkness)。開いた穴の中を、深いほど暗く見せる
                var lid = new GameObject("Lid").transform;
                lid.SetParent(root.transform, false);
                var lidBody = GameObject.CreatePrimitive(PrimitiveType.Cube);
                lidBody.name = "LidBody";
                lidBody.transform.SetParent(lid, false);
                lidBody.transform.localPosition = new Vector3(0, -0.5f, 0);
                lidBody.transform.localScale = new Vector3(lw, 1.0f, ld);
                Object.DestroyImmediate(lidBody.GetComponent<MeshRenderer>());
                Object.DestroyImmediate(lidBody.GetComponent<MeshFilter>());

                var store = SaveMeshes ? new MeshAssetStore($"{kMeshDir}/{Id}_MahjongLid.asset") : null;
                float hx = lw * 0.5f, ih = island * 0.5f;
                // 板(南・東・北・西)。蝶番は外側の辺。板は蝶番の +Z(内側)へ伸びる
                var panelMesh = MahjongPanelMesh(hx, ih, hx - ih, 0.1f, 0.018f);
                panelMesh.name = "LidPanel";
                store?.Add(panelMesh);
                var panels = new Transform[4];
                float[] yaws = { 0, -90, 180, 90 };
                for (int i = 0; i < 4; i++)
                {
                    var rot = Quaternion.Euler(0, yaws[i], 0);
                    var hinge = new GameObject($"PanelHinge{i}").transform;
                    hinge.SetParent(lid, false);
                    hinge.localPosition = rot * new Vector3(0, 0, -hx);
                    hinge.localRotation = rot;
                    var panel = new GameObject("Panel", typeof(MeshFilter), typeof(MeshRenderer));
                    panel.transform.SetParent(hinge, false);
                    panel.GetComponent<MeshFilter>().sharedMesh = panelMesh;
                    panel.GetComponent<MeshRenderer>().sharedMaterial = felt;
                    panels[i] = hinge;
                }

                // 中央の島(穴の底まで届く柱。上面に装飾)
                var islandSide = LitMaterial("MahjongIslandSide", new Color(0.06f, 0.062f, 0.068f), 0.5f);
                var islandBody = GameObject.CreatePrimitive(PrimitiveType.Cube);
                islandBody.name = "Island";
                islandBody.transform.SetParent(root.transform, false);
                const float kIslandDepth = 11.0f;
                islandBody.transform.localPosition = new Vector3(0, -kIslandDepth * 0.5f, 0);
                islandBody.transform.localScale = new Vector3(island, kIslandDepth, island);
                islandBody.GetComponent<Renderer>().sharedMaterial = islandSide;
                var console = GameObject.CreatePrimitive(PrimitiveType.Quad);
                console.name = "Console";
                Object.DestroyImmediate(console.GetComponent<Collider>());
                console.transform.SetParent(root.transform, false);
                console.transform.localPosition = new Vector3(0, 0.004f, 0);
                console.transform.localRotation = Quaternion.Euler(90, 0, 0);
                console.transform.localScale = new Vector3(island, island, 1);
                var consoleRenderer = console.GetComponent<MeshRenderer>();
                consoleRenderer.sharedMaterial = ShaderMaterial("MahjongConsole", "Nakagawa/MahjongConsole");
                consoleRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                // 穴の口の暗がり(ふたの板の下面より上・床のすぐ下)
                var darkMesh = MahjongRingMesh(hx, ih);
                darkMesh.name = "HoleDarkness";
                store?.Add(darkMesh);
                var dark = new GameObject("HoleDarkness", typeof(MeshFilter), typeof(MeshRenderer));
                dark.transform.SetParent(root.transform, false);
                dark.transform.localPosition = new Vector3(0, -0.012f, 0);
                dark.GetComponent<MeshFilter>().sharedMesh = darkMesh;
                var darkRenderer = dark.GetComponent<MeshRenderer>();
                darkRenderer.sharedMaterial = ShaderMaterial("MahjongHoleDarkness", "Nakagawa/HoleDarkness");
                darkRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                darkRenderer.receiveShadows = false;
                store?.Save();

                // 穴のまわりの縁取り(床の上。「ツモ！」の間は黄色く点滅する)
                var edgeMat = LitMaterial("MahjongLidEdge", new Color(0.32f, 0.3f, 0.26f), 0.2f);
                var edges = new Renderer[4];
                float ew = 0.12f;
                Vector3[] pos = { new Vector3(0, 0.005f, ld * 0.5f + ew * 0.5f), new Vector3(0, 0.005f, -ld * 0.5f - ew * 0.5f), new Vector3(lw * 0.5f + ew * 0.5f, 0.005f, 0), new Vector3(-lw * 0.5f - ew * 0.5f, 0.005f, 0) };
                Vector3[] scl = { new Vector3(lw + ew * 2, 0.01f, ew), new Vector3(lw + ew * 2, 0.01f, ew), new Vector3(ew, 0.01f, ld), new Vector3(ew, 0.01f, ld) };
                for (int i = 0; i < 4; i++)
                {
                    var e = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    Object.DestroyImmediate(e.GetComponent<Collider>());
                    e.name = $"LidEdge{i}";
                    e.transform.SetParent(root.transform, false);
                    e.transform.localPosition = pos[i];
                    e.transform.localScale = scl[i];
                    e.GetComponent<Renderer>().sharedMaterial = edgeMat;
                    edges[i] = e.GetComponent<Renderer>();
                }

                var so = new SerializedObject(table);
                so.FindProperty("m_tableSize").vector2Value = new Vector2(w, d);
                so.FindProperty("m_lid").objectReferenceValue = lid;
                so.FindProperty("m_lidCollider").objectReferenceValue = lidBody.GetComponent<Collider>();
                so.FindProperty("m_lidSize").vector2Value = new Vector2(lw, ld);
                var pp = so.FindProperty("m_lidPanels");
                pp.arraySize = panels.Length;
                for (int i = 0; i < panels.Length; i++) pp.GetArrayElementAtIndex(i).objectReferenceValue = panels[i];
                so.FindProperty("m_islandSize").vector2Value = new Vector2(island, island);
                so.FindProperty("m_islandCollider").objectReferenceValue = islandBody.GetComponent<Collider>();
                so.FindProperty("m_console").objectReferenceValue = consoleRenderer;
                var ep = so.FindProperty("m_lidEdges");
                ep.arraySize = edges.Length;
                for (int i = 0; i < edges.Length; i++) ep.GetArrayElementAtIndex(i).objectReferenceValue = edges[i];
                so.FindProperty("m_tileMaterial").objectReferenceValue = LitMaterial("MahjongTile", MahjongTileArt.Ivory, 0.55f);
                so.FindProperty("m_backMaterial").objectReferenceValue = LitMaterial("MahjongTileBack", MahjongTileArt.Back, 0.5f);
                so.FindProperty("m_tumikiPrefab").objectReferenceValue = Load<GameObject>(kTumikiPrefab).GetComponent<TumikiBlock>();
                so.ApplyModifiedPropertiesWithoutUndo();
                SpawnerLinks.Add((table, "m_spawner"));
                FloorRegion(new Rect(lx0, lz0, lw, ld));
                Count("牌と洗牌");
            }

            // サンドバッグ(半径 radius)。当たり判定は壁と同じ(飛んでいる積み木は跳ね返る)
            public void Sandbag(float x, float z, float radius)
            {
                const float kHeight = 2.6f;
                var root = new GameObject("Sandbag");
                root.transform.SetParent(Gimmicks, false);
                root.transform.position = new Vector3(x, 0, z);
                var cap = root.AddComponent<CapsuleCollider>();
                cap.radius = radius;
                cap.height = kHeight + 1.0f;
                cap.center = new Vector3(0, (kHeight + 1.0f) * 0.5f, 0);
                root.AddComponent<ReflectWall>();
                var bag = root.AddComponent<SandbagGimmick>();

                var canvas = LitMaterial("SandbagCanvas", new Color(0.93f, 0.91f, 0.86f), 0.1f);
                var leather = LitMaterial("SandbagLeather", new Color(0.36f, 0.3f, 0.26f), 0.3f);
                var visual = new GameObject("Visual").transform;
                visual.SetParent(root.transform, false);
                var body = Primitive(PrimitiveType.Cylinder, visual, "Body", new Vector3(0, kHeight * 0.5f + 0.15f, 0), new Vector3(radius * 2, kHeight * 0.5f, radius * 2), canvas);
                Primitive(PrimitiveType.Cylinder, visual, "Base", new Vector3(0, 0.08f, 0), new Vector3(radius * 2 + 0.2f, 0.08f, radius * 2 + 0.2f), leather);
                Primitive(PrimitiveType.Cylinder, visual, "BandLow", new Vector3(0, 0.75f, 0), new Vector3(radius * 2 + 0.04f, 0.07f, radius * 2 + 0.04f), leather);
                Primitive(PrimitiveType.Cylinder, visual, "BandHigh", new Vector3(0, kHeight - 0.35f, 0), new Vector3(radius * 2 + 0.04f, 0.07f, radius * 2 + 0.04f), leather);
                Primitive(PrimitiveType.Cylinder, visual, "Cap", new Vector3(0, kHeight + 0.18f, 0), new Vector3(radius * 1.6f, 0.05f, radius * 1.6f), leather);

                var so = new SerializedObject(bag);
                so.FindProperty("m_radius").floatValue = radius;
                so.FindProperty("m_visual").objectReferenceValue = visual;
                so.FindProperty("m_collider").objectReferenceValue = cap;
                var br = so.FindProperty("m_blinkRenderers");
                br.arraySize = 1;
                br.GetArrayElementAtIndex(0).objectReferenceValue = body.GetComponent<Renderer>();
                so.FindProperty("m_tumikiPrefab").objectReferenceValue = Load<GameObject>(kTumikiPrefab).GetComponent<TumikiBlock>();
                so.ApplyModifiedPropertiesWithoutUndo();
                SpawnerLinks.Add((bag, "m_spawner"));
                Blockers.Add(new Vector3(x, z, radius + 0.1f));
                Count("サンドバッグ");
            }

            //---- 本編 Stage25〜 のミニゲーム由来のギミック ----

            // 墨の筆跡。area: 墨が付く範囲。feltRects / feltCircles(x, z, 半径): 下敷き(墨が付かない床。見た目もフェルトにする)
            public void InkTrail(Rect area, Rect[] feltRects, Vector3[] feltCircles)
            {
                var root = new GameObject("InkTrail");
                root.transform.SetParent(Gimmicks, false);
                root.transform.position = new Vector3(area.center.x, 0, area.center.y);

                // 下敷き(床の上に薄く重ねた見た目だけ)
                var felt = Load<Material>("Assets/Nakagawa/Backdrops/Materials/Kakizome_Felt.mat");
                if (felt == null) felt = LitMaterial("InkFelt", new Color(0.21f, 0.24f, 0.33f), 0.05f);
                var feltRoot = new GameObject("Shitajiki").transform;
                feltRoot.SetParent(root.transform, false);
                foreach (var r in feltRects)
                {
                    var go = Primitive(PrimitiveType.Cube, feltRoot, "Felt", Vector3.zero, new Vector3(r.width, 0.01f, r.height), felt);
                    go.transform.position = new Vector3(r.center.x, 0.005f, r.center.y);
                    go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }
                foreach (var cc in feltCircles)
                {
                    var go = Primitive(PrimitiveType.Cylinder, feltRoot, "Felt", Vector3.zero, new Vector3(cc.z * 2, 0.005f, cc.z * 2), felt);
                    go.transform.position = new Vector3(cc.x, 0.005f, cc.y);
                    go.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                }

                // 墨を描く板(床の少し上)
                var overlay = Primitive(PrimitiveType.Quad, root.transform, "InkOverlay", new Vector3(0, 0.02f, 0), new Vector3(area.width, area.height, 1), InkMaterial());
                overlay.transform.localRotation = Quaternion.Euler(90, 0, 0);
                var renderer = overlay.GetComponent<Renderer>();
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;

                var ink = root.AddComponent<InkTrailGimmick>();
                var so = new SerializedObject(ink);
                so.FindProperty("m_size").vector2Value = area.size;
                so.FindProperty("m_overlay").objectReferenceValue = renderer;
                var rects = so.FindProperty("m_noPaintRects");
                rects.arraySize = feltRects.Length;
                for (int i = 0; i < feltRects.Length; i++) rects.GetArrayElementAtIndex(i).rectValue = feltRects[i];
                var circles = so.FindProperty("m_noPaintCircles");
                circles.arraySize = feltCircles.Length;
                for (int i = 0; i < feltCircles.Length; i++) circles.GetArrayElementAtIndex(i).vector3Value = feltCircles[i];
                so.ApplyModifiedPropertiesWithoutUndo();
                Count("墨の筆跡");
            }

            // 全自動卓のふたの板1枚(台形の厚い板)。蝶番の辺(外側。長さ outerHalf×2)が z = 0、内側の辺(長さ innerHalf×2)が z = length
            // 上面は y = 0。隣の板・島との間に gap のすき間をあける(すき間から下の暗がりが見えて、継ぎ目の線になる)
            static Mesh MahjongPanelMesh(float outerHalf, float innerHalf, float length, float thick, float gap)
            {
                float slant = gap * 1.4142f;
                float oh = outerHalf - slant, ih = innerHalf - slant + gap, l = length - gap;
                // 上から見て時計回り(内側の左 → 内側の右 → 外側の右 → 外側の左)
                var top = new[] { new Vector3(-ih, 0, l), new Vector3(ih, 0, l), new Vector3(oh, 0, 0), new Vector3(-oh, 0, 0) };
                var verts = new List<Vector3>();
                var normals = new List<Vector3>();
                var uvs = new List<Vector2>();
                var tris = new List<int>();
                void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 e)
                {
                    int s = verts.Count;
                    Vector3 n = Vector3.Cross(b - a, c - a).normalized;
                    foreach (var v in new[] { a, b, c, e })
                    {
                        verts.Add(v);
                        normals.Add(n);
                        uvs.Add(new Vector2(v.x, v.z + v.y));
                    }
                    tris.AddRange(new[] { s, s + 1, s + 2, s, s + 2, s + 3 });
                }
                Vector3 down = Vector3.down * thick;
                Quad(top[0], top[1], top[2], top[3]);
                Quad(top[3] + down, top[2] + down, top[1] + down, top[0] + down);
                for (int i = 0; i < 4; i++)
                {
                    Vector3 p = top[i], q = top[(i + 1) % 4];
                    Quad(q, p, p + down, q + down);
                }
                var mesh = new Mesh();
                mesh.SetVertices(verts);
                mesh.SetNormals(normals);
                mesh.SetUVs(0, uvs);
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateBounds();
                return mesh;
            }

            // 四角い枠の形の平らな板(外側 outerHalf・内側 innerHalf。上向き)
            static Mesh MahjongRingMesh(float outerHalf, float innerHalf)
            {
                float o = outerHalf, i = innerHalf;
                var verts = new[]
                {
                    new Vector3(-o, 0, -o), new Vector3(o, 0, -o), new Vector3(o, 0, o), new Vector3(-o, 0, o),
                    new Vector3(-i, 0, -i), new Vector3(i, 0, -i), new Vector3(i, 0, i), new Vector3(-i, 0, i),
                };
                var tris = new List<int>();
                for (int k = 0; k < 4; k++)
                {
                    int a = k, b = (k + 1) % 4, c = 4 + (k + 1) % 4, e = 4 + k;
                    tris.AddRange(new[] { a, e, c, a, c, b });
                }
                var mesh = new Mesh { vertices = verts };
                mesh.SetTriangles(tris, 0);
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                return mesh;
            }

            // 自分で書いたシェーダーのマテリアル(Assets/Nakagawa/Materials/<name>.mat。値はシェーダーの初期値のまま)
            static Material ShaderMaterial(string name, string shaderName)
            {
                string path = $"{kMaterialDir}/{name}.mat";
                var shader = Shader.Find(shaderName);
                var mat = Load<Material>(path);
                if (mat == null)
                {
                    EnsureFolder(kMaterialDir);
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, path);
                }
                else if (shader != null && mat.shader != shader) mat.shader = shader;
                return mat;
            }

            static Material InkMaterial()
            {
                const string path = kMaterialDir + "/InkTrail.mat";
                var shader = Shader.Find("Nakagawa/InkTrail");
                var mat = Load<Material>(path);
                if (mat == null)
                {
                    EnsureFolder(kMaterialDir);
                    mat = new Material(shader);
                    AssetDatabase.CreateAsset(mat, path);
                }
                else if (shader != null && mat.shader != shader) mat.shader = shader;
                return mat;
            }

            // ねずみ花火(ステージ全体で1つ。場所は持っている人に付いていく)
            public void NezumiHanabi()
            {
                var root = new GameObject("NezumiHanabi");
                root.transform.SetParent(Gimmicks, false);
                root.AddComponent<NezumiHanabiGimmick>();
                Count("ねずみ花火");
            }

            // 水を張ったバケツ(柱。飛んでいる積み木は跳ね返る)。ギミックの種類には数えない
            public void Bucket(float x, float z, float radius, float height)
            {
                var root = new GameObject("Bucket");
                root.transform.SetParent(Gimmicks, false);
                root.transform.position = new Vector3(x, 0, z);
                var cap = root.AddComponent<CapsuleCollider>();
                cap.radius = radius;
                cap.height = Mathf.Max(height, radius * 2) + 0.5f;
                cap.center = new Vector3(0, cap.height * 0.5f, 0);
                root.AddComponent<ReflectWall>();
                root.isStatic = true;

                var metal = LitMaterial("BucketMetal", new Color(0.52f, 0.54f, 0.55f), 0.7f);
                var metalDark = LitMaterial("BucketMetalDark", new Color(0.38f, 0.4f, 0.41f), 0.75f);
                var water = LitMaterial("BucketWater", new Color(0.16f, 0.22f, 0.26f), 0.95f);
                var visual = new GameObject("Visual").transform;
                visual.SetParent(root.transform, false);
                Primitive(PrimitiveType.Cylinder, visual, "Body", new Vector3(0, height * 0.5f, 0), new Vector3(radius * 2, height * 0.5f, radius * 2), metal);
                Primitive(PrimitiveType.Cylinder, visual, "BandLow", new Vector3(0, height * 0.25f, 0), new Vector3(radius * 2 + 0.06f, 0.05f, radius * 2 + 0.06f), metalDark);
                Primitive(PrimitiveType.Cylinder, visual, "Rim", new Vector3(0, height - 0.04f, 0), new Vector3(radius * 2 + 0.12f, 0.06f, radius * 2 + 0.12f), metalDark);
                Primitive(PrimitiveType.Cylinder, visual, "Water", new Vector3(0, height - 0.12f, 0), new Vector3(radius * 1.9f, 0.04f, radius * 1.9f), water);
                Primitive(PrimitiveType.Capsule, visual, "Handle", new Vector3(0, height + 0.35f, 0), new Vector3(0.08f, radius * 0.95f, 0.08f), metalDark).transform.localRotation = Quaternion.Euler(0, 0, 90);
                Blockers.Add(new Vector3(x, z, radius + 0.1f));
            }

            // 水風船に見立てたバンパー(色を彩度の低い水色にする)
            public void WaterBalloon(float x, float z, float scale)
            {
                Bumper(x, z, scale);
                var bumper = Gimmicks.GetChild(Gimmicks.childCount - 1).GetComponent<BumperGimmick>();
                if (bumper == null) return;
                bumper.name = "WaterBalloon";
                var so = new SerializedObject(bumper);
                var renderer = so.FindProperty("m_renderer").objectReferenceValue as Renderer;
                // 既定のバンパーの縁と上の飾り(黄色)は、黄色が「予兆」の意味なので、結び目の色(くすんだ白)にする
                var knot = LitMaterial("WaterBalloonKnot", new Color(0.82f, 0.84f, 0.84f), 0.6f);
                foreach (var r in bumper.GetComponentsInChildren<Renderer>(true)) r.sharedMaterial = knot;
                if (renderer != null) renderer.sharedMaterial = LitMaterial("WaterBalloon", new Color(0.66f, 0.76f, 0.8f), 0.9f);
                so.FindProperty("m_flashColor").colorValue = new Color(0.95f, 0.97f, 1.0f);
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            static GameObject Primitive(PrimitiveType type, Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat)
            {
                var go = GameObject.CreatePrimitive(type);
                Object.DestroyImmediate(go.GetComponent<Collider>());
                go.name = name;
                go.transform.SetParent(parent, false);
                go.transform.localPosition = localPos;
                go.transform.localScale = localScale;
                go.GetComponent<Renderer>().sharedMaterial = mat;
                return go;
            }

            static Renderer MeshChild(Transform parent, string name, Mesh mesh, Material mat)
            {
                var go = new GameObject(name);
                go.transform.SetParent(parent, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var r = go.AddComponent<MeshRenderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                return r;
            }

            class IceMaterials
            {
                public readonly Material Ice = IceTileMaterial();
                public readonly Material Edge = LitMaterial("IceTileEdge", new Color(0.9f, 0.95f, 0.98f), 0.5f);
                public readonly Material Crack = LitMaterial("IceTileCrack", new Color(0.16f, 0.18f, 0.24f), 0.1f);
            }

            GameObject Place(string prefabName, Vector3 pos, Transform parent = null)
            {
                var prefab = Load<GameObject>($"{kPrefabDir}/{prefabName}.prefab");
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, Scene);
                go.transform.SetParent(parent != null ? parent : Gimmicks, false);
                go.transform.position = pos;
                // 直後の Tune で値を変える対象(StageBuilder.DefinitionWriter.cs)
                LastPlaced = go;
                return go;
            }

            public bool OnFloor(float x, float z)
            {
                foreach (var r in Floors)
                {
                    if (x >= r.xMin && x <= r.xMax && z >= r.yMin && z <= r.yMax) return true;
                }
                var p = new Vector2(x, z);
                foreach (var poly in FloorPolygons) if (Poly.Contains(poly, p)) return true;
                return false;
            }

            public Rect Bounds()
            {
                bool any = false;
                Rect b = default;
                void Grow(Rect r)
                {
                    b = any ? Rect.MinMaxRect(Mathf.Min(b.xMin, r.xMin), Mathf.Min(b.yMin, r.yMin), Mathf.Max(b.xMax, r.xMax), Mathf.Max(b.yMax, r.yMax)) : r;
                    any = true;
                }
                foreach (var r in Floors) Grow(r);
                foreach (var poly in FloorPolygons) foreach (var p in poly) Grow(new Rect(p, Vector2.zero));
                return b;
            }

            // 箱ではない形の床(六角形の氷など。上から見た凸多角形)。配置の検証と、ステージの広さに使う
            public readonly List<List<Vector2>> FloorPolygons = new List<List<Vector2>>();
        }

        static void ConfigureArea(TumikiSpawnArea area, TumikiSpawnArea.Shape shape, Vector2 size, float radius)
        {
            var so = new SerializedObject(area);
            so.FindProperty("m_shape").enumValueIndex = (int)shape;
            so.FindProperty("m_size").vector2Value = size;
            so.FindProperty("m_radius").floatValue = radius;
            so.ApplyModifiedPropertiesWithoutUndo();
            area.ApplyShape();
        }

        //========================================
        // 生成エリアだけを写す
        //========================================

        // 定義から作った生成エリア1つ分
        struct AreaSpec
        {
            public string Name;
            public Vector3 Position;
            public Quaternion Rotation;
            public TumikiSpawnArea.Shape Shape;
            public Vector2 Size;
            public float Radius;
        }

        // 定義の積み木の生成エリアを、まとめたシーン(AllStages)と、フォルダにあるステージのシーンへ写す
        // ステージ(床・ギミック・背景など)は作り直さないので、まとめたシーンで手を加えた所はそのまま残る
        [MenuItem("Nakagawa/Stages/定義の生成エリアだけを写す(AllStages とステージのシーン)")]
        public static void SyncSpawnAreas()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            if (Load<GameObject>($"{kPrefabDir}/TumikiSpawnArea.prefab") == null) GimmickTestFieldBuilder.BuildSpawnAssets();

            // 定義からステージを一時的なシーンに組み立てて、生成エリアと検証の結果を取り出す(保存しない)
            Scene original = SceneManager.GetActiveScene();
            var defs = Definitions();
            var specs = new Dictionary<string, List<AreaSpec>>();
            var report = new StringBuilder();
            foreach (var def in defs)
            {
                specs[def.Id] = BuildAreaSpecs(def, out string validation);
                report.AppendLine($"{def.Id} {def.Title}: 生成エリア{specs[def.Id].Count}か所 / {validation}");
            }
            if (original.IsValid()) SceneManager.SetActiveScene(original);

            // まとめたシーン
            int combinedCount = 0;
            if (File.Exists(kCombinedPath))
            {
                Scene combined = SceneManager.GetSceneByPath(kCombinedPath);
                bool wasLoaded = combined.IsValid() && combined.isLoaded;
                if (!wasLoaded) combined = EditorSceneManager.OpenScene(kCombinedPath, OpenSceneMode.Additive);
                foreach (var root in combined.GetRootGameObjects())
                {
                    var entry = root.GetComponent<StageEntry>();
                    var def = defs.Find(d => d.Id == root.name);
                    if (entry == null || def == null) continue;
                    ApplyAreaSpecs(root.transform, specs[def.Id]);
                    if (entry.Info != null) SetLayout(entry.Info, def);
                    combinedCount++;
                }
                EditorSceneManager.SaveScene(combined);
                if (!wasLoaded) EditorSceneManager.CloseScene(combined, true);
            }

            // ステージのシーン(あるものだけ)
            int sceneCount = 0;
            foreach (var def in defs)
            {
                string path = $"{kStageDir}/{def.Id}.unity";
                if (!File.Exists(path)) continue;
                Scene scene = SceneManager.GetSceneByPath(path);
                bool wasLoaded = scene.IsValid() && scene.isLoaded;
                if (!wasLoaded) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                foreach (var root in scene.GetRootGameObjects())
                {
                    if (root.GetComponent<TumikiSpawner>() != null) ApplyAreaSpecs(root.transform, specs[def.Id]);
                    if (root.TryGetComponent<StageInfo>(out var info)) SetLayout(info, def);
                }
                EditorSceneManager.SaveScene(scene);
                if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
                sceneCount++;
            }

            WriteDocument(defs);
            AssetDatabase.Refresh();
            Debug.Log($"[StageBuilder] 生成エリアを写しました(AllStages {combinedCount}ステージ / ステージのシーン {sceneCount}個)\n" + report);
        }

        static void SetLayout(StageInfo info, StageDef def)
        {
            info.Set(def.Id, def.Title, def.Concept, def.Flow, def.Layout);
            EditorUtility.SetDirty(info);
        }

        // 定義どおりにステージを一時的なシーンに組み立て、生成エリアを取り出す
        static List<AreaSpec> BuildAreaSpecs(StageDef def, out string validation)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);
            var list = new List<AreaSpec>();
            try
            {
                var c = new Ctx { Scene = scene, Id = def.Id };
                c.Stage = new GameObject("Stage").transform;
                c.Gimmicks = new GameObject("Gimmicks").transform;
                c.Areas = new GameObject("TumikiSpawner").transform;
                def.Build(c);
                def.Layout = Layout(c, c.Bounds(), def.MaxBlocks);
                validation = Validate(c);
                foreach (var area in c.AreaList)
                {
                    var so = new SerializedObject(area);
                    list.Add(new AreaSpec
                    {
                        Name = area.name,
                        Position = area.transform.position,
                        Rotation = area.transform.rotation,
                        Shape = (TumikiSpawnArea.Shape)so.FindProperty("m_shape").enumValueIndex,
                        Size = so.FindProperty("m_size").vector2Value,
                        Radius = so.FindProperty("m_radius").floatValue,
                    });
                }
            }
            finally
            {
                EditorSceneManager.CloseScene(scene, true);
            }
            return list;
        }

        // stageRoot の下の生成エリアを、specs に入れ替える(TumikiSpawner の子に置く)
        static void ApplyAreaSpecs(Transform stageRoot, List<AreaSpec> specs)
        {
            var spawner = stageRoot.GetComponentInChildren<TumikiSpawner>(true);
            Transform parent = spawner != null ? spawner.transform : stageRoot;
            foreach (var old in stageRoot.GetComponentsInChildren<TumikiSpawnArea>(true)) Object.DestroyImmediate(old.gameObject);

            var prefab = Load<GameObject>($"{kPrefabDir}/TumikiSpawnArea.prefab");
            foreach (var spec in specs)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab, stageRoot.gameObject.scene);
                go.transform.SetParent(parent, false);
                go.transform.SetPositionAndRotation(spec.Position, spec.Rotation);
                go.name = spec.Name;
                ConfigureArea(go.GetComponent<TumikiSpawnArea>(), spec.Shape, spec.Size, spec.Radius);
            }
        }

        // ステージ1つ分を、新しい一時的なシーン(保存しない)に組み立てる。シーンを閉じるのは呼んだ側
        // (StageCombiner がまとめたシーンへ移してから閉じる)
        static Scene BuildStageScene(StageDef def, out string report)
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            SceneManager.SetActiveScene(scene);

            var c = new Ctx { Scene = scene, Id = def.Id, SaveMeshes = true };
            StageBackdrop backdrop = BackdropBuilder.LoadOrBuild(def.Backdrop);
            if (backdrop != null)
            {
                c.FloorMaterial = backdrop.FloorMaterial;
                c.WallMaterial = backdrop.WallMaterial;
            }
            c.Stage = new GameObject("Stage").transform;
            c.Gimmicks = new GameObject("Gimmicks").transform;
            var spawnerGo = new GameObject("TumikiSpawner");
            c.Areas = spawnerGo.transform;
            def.Build(c);
            // 重なった床・壁の同じ平面の面はちらつくので、重ならないように分ける・縮める
            StageGeometryFixer.Fix(c.Stage);
            def.Dress?.Invoke(c);

            Rect bounds = c.Bounds();
            Vector3 center = new Vector3(bounds.center.x, 0, bounds.center.y);

            // 奈落の見た目(床の穴や縁の外が真っ暗に見えるように。当たり判定なし)
            var abyss = GameObject.CreatePrimitive(PrimitiveType.Cube);
            abyss.name = "Abyss";
            Object.DestroyImmediate(abyss.GetComponent<Collider>());
            abyss.transform.SetParent(c.Stage, false);
            abyss.transform.position = new Vector3(center.x, -12.0f, center.z);
            abyss.transform.localScale = new Vector3(bounds.width + 80, 0.1f, bounds.height + 80);
            abyss.GetComponent<Renderer>().sharedMaterial = AbyssMaterial();

            var stageArea = new GameObject("StageArea").AddComponent<StageArea>();
            stageArea.transform.position = center;
            var saSo = new SerializedObject(stageArea);
            saSo.FindProperty("m_size").vector2Value = bounds.size;
            saSo.ApplyModifiedPropertiesWithoutUndo();

            // 背景(当たり判定のない飾り)。まとめたシーンでは、このステージの子に移される
            if (backdrop != null) BackdropBuilder.Place(scene, null, backdrop, center, bounds.size, c.Stage);

            var spawnRoot = new GameObject("SpawnPoints").transform;
            var spawns = new Transform[c.SpawnPoints.Count];
            for (int i = 0; i < spawns.Length; i++)
            {
                spawns[i] = new GameObject($"SpawnPoint{i + 1}").transform;
                spawns[i].SetParent(spawnRoot, false);
                spawns[i].position = new Vector3(c.SpawnPoints[i].x, 0, c.SpawnPoints[i].y);
            }

            DarumaMatch match = BuildMatch(spawns, stageArea);
            var spawner = spawnerGo.AddComponent<TumikiSpawner>();
            SetupSpawner(spawner, c.AreaList, def.MaxBlocks, match, def.SpawnIntervalScale);
            // ギミックから積み木の生成(盤面の上限・色の決め方)を参照する
            foreach (var (target, property) in c.SpawnerLinks)
            {
                var so = new SerializedObject(target);
                so.FindProperty(property).objectReferenceValue = spawner;
                so.ApplyModifiedPropertiesWithoutUndo();
            }

            BuildLightAndCamera(bounds, def.CameraPitch);
            SetupCameraAndDebugTools(scene);

            string layout = Layout(c, bounds, def.MaxBlocks);
            def.Layout = layout;
            new GameObject("StageInfo").AddComponent<StageInfo>().Set(def.Id, def.Title, def.Concept, def.Flow, layout);

            report = $"{def.Id} {def.Title}: {Validate(c)}";
            return scene;
        }

        static DarumaMatch BuildMatch(Transform[] spawns, StageArea stageArea)
        {
            var go = new GameObject("Match");
            go.SetActive(false);

            var pim = go.AddComponent<PlayerInputManager>();
            var pimSo = new SerializedObject(pim);
            pimSo.FindProperty("m_NotificationBehavior").intValue = 3;
            pimSo.FindProperty("m_JoinBehavior").intValue = 0;
            pimSo.FindProperty("m_MaxPlayerCount").intValue = -1;
            pimSo.FindProperty("m_PlayerPrefab").objectReferenceValue = Load<GameObject>(kPlayerPrefab);
            pimSo.ApplyModifiedPropertiesWithoutUndo();

            var match = go.AddComponent<DarumaMatch>();
            var so = new SerializedObject(match);
            var points = so.FindProperty("m_spawnPoints");
            points.arraySize = spawns.Length;
            for (int i = 0; i < spawns.Length; i++) points.GetArrayElementAtIndex(i).objectReferenceValue = spawns[i];
            so.FindProperty("m_stageArea").objectReferenceValue = stageArea;
            so.FindProperty("m_characterPrefab").objectReferenceValue = Load<GameObject>(kCharacterPrefab).GetComponent<DarumaCharacter>();
            so.FindProperty("m_ghostPrefab").objectReferenceValue = Load<GameObject>(kGhostPrefab).GetComponent<DarumaGhost>();
            so.FindProperty("m_tumikiPrefab").objectReferenceValue = Load<GameObject>(kTumikiPrefab).GetComponent<TumikiBlock>();
            so.FindProperty("m_dummyCount").intValue = 0;
            so.ApplyModifiedPropertiesWithoutUndo();

            go.SetActive(true);
            return match;
        }

        static void SetupSpawner(TumikiSpawner spawner, List<TumikiSpawnArea> areas, int maxBlocks, DarumaMatch match, float intervalScale = 1.0f)
        {
            var scaleSo = new SerializedObject(spawner);
            scaleSo.FindProperty("m_intervalScale").floatValue = intervalScale;
            scaleSo.ApplyModifiedPropertiesWithoutUndo();
            var so = new SerializedObject(spawner);
            so.FindProperty("m_tumikiPrefab").objectReferenceValue = Load<GameObject>(kTumikiPrefab).GetComponent<TumikiBlock>();
            var patterns = so.FindProperty("m_patterns");
            patterns.arraySize = 2;
            patterns.GetArrayElementAtIndex(0).objectReferenceValue = Load<TumikiSpawnPattern>(kRandomPatternPath);
            patterns.GetArrayElementAtIndex(1).objectReferenceValue = Load<TumikiSpawnPattern>(kEqualPatternPath);
            // 生成エリアは TumikiSpawner がゲーム開始時に盤面から探す
            so.FindProperty("m_maxBlocksOnBoard").intValue = maxBlocks;
            so.FindProperty("m_match").objectReferenceValue = match;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ステージ全体が収まる見下ろしのカメラ
        static void BuildLightAndCamera(Rect bounds, float pitch)
        {
            var light = new GameObject("Directional Light").AddComponent<Light>();
            light.type = LightType.Directional;
            light.shadows = LightShadows.Soft;
            light.transform.rotation = Quaternion.Euler(50.0f, -30.0f, 0.0f);

            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.tag = "MainCamera";
            camera.gameObject.AddComponent<AudioListener>();
            camera.fieldOfView = 45.0f;
            camera.aspect = 16.0f / 9.0f;
            if (pitch < kCameraPitch) FrameLowCamera(camera, bounds, pitch);
            else FrameCamera(camera, bounds, pitch);
            camera.ResetAspect();
        }

        // 浅い角度のカメラ(DebugStage21〜28 で手で合わせた構図に合わせる)
        //  ・手前の床の端が画面の下端ぎりぎり(kLowNearEdge)。奥は遠くて小さく映るので、画面の上側に空きができる
        //  ・手前の床の両端が、左右に余白 kLowSideMargin を残して画面に収まるまで引く
        static void FrameLowCamera(Camera camera, Rect bounds, float pitch)
        {
            const float kLowNearEdge = -0.03f;
            const float kLowSideMargin = 0.02f;
            const float kFarEdgeMax = 0.95f;
            Quaternion rot = Quaternion.Euler(pitch, 0.0f, 0.0f);
            var nearLeft = new Vector3(bounds.xMin, 0.0f, bounds.yMin);
            var nearRight = new Vector3(bounds.xMax, 0.0f, bounds.yMin);
            var farLeft = new Vector3(bounds.xMin, 0.0f, bounds.yMax);
            for (float distance = 10.0f; distance < 200.0f; distance += 0.25f)
            {
                // 手前の端が画面の下端に来るよう、見る位置(床の上)を南北にずらす
                float lo = bounds.yMin - 20.0f, hi = bounds.yMax + 20.0f;
                for (int i = 0; i < 40; i++)
                {
                    float mid = (lo + hi) * 0.5f;
                    camera.transform.SetPositionAndRotation(new Vector3(bounds.center.x, 0.0f, mid) - rot * Vector3.forward * distance, rot);
                    if (camera.WorldToViewportPoint(nearLeft).y < kLowNearEdge) hi = mid;
                    else lo = mid;
                }
                Vector3 l = camera.WorldToViewportPoint(nearLeft), r = camera.WorldToViewportPoint(nearRight), f = camera.WorldToViewportPoint(farLeft);
                if (l.z > 0 && l.x >= kLowSideMargin && r.x <= 1 - kLowSideMargin && f.y <= kFarEdgeMax) return;
            }
        }

        static void FrameCamera(Camera camera, Rect bounds, float pitch)
        {
            Quaternion rot = Quaternion.Euler(pitch, 0.0f, 0.0f);
            Vector3 target = new Vector3(bounds.center.x, 0.0f, bounds.center.y);

            // 16:9の画面で、ステージの四隅(床と壁の上端)がすべて余白付きで映るまで引く
            var corners = new List<Vector3>();
            foreach (float y in new[] { 0.0f, kWallHeight })
            {
                corners.Add(new Vector3(bounds.xMin, y, bounds.yMin));
                corners.Add(new Vector3(bounds.xMax, y, bounds.yMin));
                corners.Add(new Vector3(bounds.xMin, y, bounds.yMax));
                corners.Add(new Vector3(bounds.xMax, y, bounds.yMax));
            }
            const float kMargin = 0.04f;
            for (float distance = 10.0f; distance < 200.0f; distance += 0.5f)
            {
                camera.transform.SetPositionAndRotation(target - rot * Vector3.forward * distance, rot);
                bool fits = true;
                foreach (var p in corners)
                {
                    Vector3 v = camera.WorldToViewportPoint(p);
                    if (v.z <= 0 || v.x < kMargin || v.x > 1 - kMargin || v.y < kMargin || v.y > 1 - kMargin) { fits = false; break; }
                }
                if (fits) break;
            }
        }

        // カメラの演出(プレイヤーを追う・揺れる・壁を透過する)、壁の透過用マテリアル、デバッグ用の切り替え(積み木の衝突の振る舞い)を付ける
        // 付いていれば何もしない
        public static void SetupCameraAndDebugTools(Scene scene)
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var camera = root.GetComponent<Camera>();
                if (camera == null || !root.CompareTag("MainCamera")) continue;
                if (root.GetComponent<MatchCamera>() == null) root.AddComponent<MatchCamera>();
                if (root.GetComponent<CameraShake>() == null) root.AddComponent<CameraShake>();
                if (root.GetComponent<SeeThroughTargets>() == null) root.AddComponent<SeeThroughTargets>();
                var cinematic = root.GetComponent<EliminationCinematic>();
                if (cinematic == null) cinematic = root.AddComponent<EliminationCinematic>();
                var cinematicSo = new SerializedObject(cinematic);
                if (cinematicSo.FindProperty("m_effectPrefab").objectReferenceValue == null)
                {
                    var prefab = Load<GameObject>(EffectBuilder.kEliminationEffectPath);
                    if (prefab == null) prefab = EffectBuilder.BuildEliminationEffect();
                    cinematicSo.FindProperty("m_effectPrefab").objectReferenceValue = prefab;
                    cinematicSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // 壁(ReflectWall)の元のマテリアルを、裏が透けて見えるマテリアルに置き換える
            var wallMaterial = Load<Material>(kWallMaterial);
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var wall in root.GetComponentsInChildren<ReflectWall>(true))
                {
                    var r = wall.GetComponent<Renderer>();
                    if (r != null && r.sharedMaterial == wallMaterial) r.sharedMaterial = SeeThroughWallMaterial();
                }
            }

            // デバッグ用の切り替え。モードが未設定なら既定の並びを入れる
            var toggle = FindInScene<TumikiImpactModeToggle>(scene);
            if (toggle == null)
            {
                var go = new GameObject("DebugTools");
                SceneManager.MoveGameObjectToScene(go, scene);
                toggle = go.AddComponent<TumikiImpactModeToggle>();
            }
            SetupImpactModes(toggle);
            // 出現位置のデバッグ表示
            if (toggle.GetComponent<SpawnPointDebugView>() == null) toggle.gameObject.AddComponent<SpawnPointDebugView>();
            // ステージをまとめたシーンでは、再生中にステージごとのカメラを調整・保存できるようにする
            var switcher = FindInScene<StageSwitcher>(scene);
            if (switcher != null)
            {
                if (toggle.GetComponent<StageCameraTuner>() == null) toggle.gameObject.AddComponent<StageCameraTuner>();
                var switcherSo = new SerializedObject(switcher);
                var presetsProp = switcherSo.FindProperty("m_cameraPresets");
                if (presetsProp.objectReferenceValue == null)
                {
                    presetsProp.objectReferenceValue = StageCombiner.LoadOrCreateCameraPresets();
                    switcherSo.ApplyModifiedPropertiesWithoutUndo();
                }
            }

            // 画面下の表示(ストック・点数・撃墜数)は試合と同じ GameObject に付ける
            var match = FindInScene<DarumaMatch>(scene);
            if (match != null && match.GetComponent<MatchHud>() == null) match.gameObject.AddComponent<MatchHud>();

            // 飛んできた積み木に乗ったときの成功エフェクト(エフェクトのプレハブが未設定なら設定する)
            var effect = FindInScene<TumikiCatchEffect>(scene);
            if (effect == null)
            {
                var go = new GameObject("Effects");
                SceneManager.MoveGameObjectToScene(go, scene);
                effect = go.AddComponent<TumikiCatchEffect>();
            }
            var effectSo = new SerializedObject(effect);
            if (effectSo.FindProperty("m_particleMaterial").objectReferenceValue == null)
            {
                effectSo.FindProperty("m_particleMaterial").objectReferenceValue = Load<Material>(kParticleMaterial);
            }
            if (effectSo.FindProperty("m_effectPrefab").objectReferenceValue == null)
            {
                var prefab = Load<GameObject>(EffectBuilder.kCatchEffectPath);
                if (prefab == null) prefab = EffectBuilder.BuildCatchEffect();
                effectSo.FindProperty("m_effectPrefab").objectReferenceValue = prefab;
                // 派手なエフェクトに合わせて、カメラも少し揺らす
                effectSo.FindProperty("m_shakeCamera").boolValue = true;
            }
            effectSo.ApplyModifiedPropertiesWithoutUndo();
        }

        static T FindInScene<T>(Scene scene) where T : Component
        {
            foreach (var root in scene.GetRootGameObjects())
            {
                var c = root.GetComponentInChildren<T>(true);
                if (c != null) return c;
            }
            return null;
        }

        // M キーで切り替えるモード: 1回ヒットで破壊 → 2回 → 3回 → 非破壊(すでに設定されていれば何もしない)
        static void SetupImpactModes(TumikiImpactModeToggle toggle)
        {
            var so = new SerializedObject(toggle);
            var modes = so.FindProperty("m_modeList");
            if (modes.arraySize > 0) return;

            var impact = DurabilityImpactAsset();
            var list = new (string name, int durability)[]
            {
                ("1回ヒットで破壊", 1),
                ("2回ヒットで破壊", 2),
                ("3回ヒットで破壊", 3),
                ("非破壊", 0),
            };
            modes.arraySize = list.Length;
            for (int i = 0; i < list.Length; i++)
            {
                var m = modes.GetArrayElementAtIndex(i);
                m.FindPropertyRelative("Name").stringValue = list[i].name;
                m.FindPropertyRelative("Impact").objectReferenceValue = impact;
                m.FindPropertyRelative("Durability").intValue = list[i].durability;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // 積み木のプレハブに耐久度(ヒビの見た目つき)を付ける。付いていれば何もしない
        [MenuItem("Nakagawa/Tumiki/積み木のプレハブに耐久度を付ける")]
        public static void SetupTumikiPrefab()
        {
            var root = PrefabUtility.LoadPrefabContents(kTumikiPrefab);
            try
            {
                bool changed = false;
                if (root.GetComponent<TumikiEdgeSlip>() == null)
                {
                    root.AddComponent<TumikiEdgeSlip>();
                    changed = true;
                }
                var durability = root.GetComponent<TumikiDurability>();
                if (durability == null)
                {
                    durability = root.AddComponent<TumikiDurability>();
                    var so = new SerializedObject(durability);
                    so.FindProperty("m_crackMaterial").objectReferenceValue = CrackMaterial();
                    so.ApplyModifiedPropertiesWithoutUndo();
                    changed = true;
                }
                // 損傷の見た目(シェーダー)
                var dso = new SerializedObject(durability);
                var damage = dso.FindProperty("m_damageMaterial");
                if (damage.objectReferenceValue == null)
                {
                    damage.objectReferenceValue = DamageMaterial();
                    dso.ApplyModifiedPropertiesWithoutUndo();
                    changed = true;
                }
                if (!changed) return;
                PrefabUtility.SaveAsPrefabAsset(root, kTumikiPrefab);
                Debug.Log("[StageBuilder] 積み木のプレハブに耐久度(損傷の見た目)・縁から落ちる処理を付けました");
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        // 積み木の損傷の見た目(ヒビ・汚れ・欠けを重ねて描くシェーダー)
        static Material DamageMaterial()
        {
            var mat = Load<Material>(kDamageMaterial);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Nakagawa/TumikiDamage"));
            EnsureFolder(kMaterialDir);
            AssetDatabase.CreateAsset(mat, kDamageMaterial);
            return mat;
        }

        // ヒビの色(光の影響を受けない暗い色)
        static Material CrackMaterial()
        {
            var mat = Load<Material>(kCrackMaterial);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
            mat.SetColor("_BaseColor", new Color(0.08f, 0.06f, 0.05f, 1.0f));
            EnsureFolder(kMaterialDir);
            AssetDatabase.CreateAsset(mat, kCrackMaterial);
            return mat;
        }

        static TumikiImpactAsset DurabilityImpactAsset()
        {
            var asset = Load<TumikiDurabilityImpact>(kDurabilityImpactPath);
            if (asset != null) return asset;
            EnsureFolder(Path.GetDirectoryName(kDurabilityImpactPath).Replace('\\', '/'));
            asset = ScriptableObject.CreateInstance<TumikiDurabilityImpact>();
            var so = new SerializedObject(asset);
            so.FindProperty("m_displayName").stringValue = "耐久度つき";
            so.FindProperty("m_onSurvive").objectReferenceValue = BounceImpactAsset();
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(asset, kDurabilityImpactPath);
            return asset;
        }

        // 既存のステージのシーンに、カメラの演出・壁の透過・デバッグ用の切り替えを付ける(ステージは作り直さない)
        [MenuItem("Nakagawa/Stages/今あるステージのシーンを更新する(カメラ・壁・デバッグ)")]
        public static void UpdateExistingStages()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            SetupTumikiPrefab();
            Scene original = SceneManager.GetActiveScene();
            int count = 0;
            foreach (var file in Directory.GetFiles(kStageDir, "Stage*.unity"))
            {
                string path = file.Replace('\\', '/');
                Scene loaded = SceneManager.GetSceneByPath(path);
                bool wasLoaded = loaded.IsValid() && loaded.isLoaded;
                Scene scene = wasLoaded ? loaded : EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
                SetupCameraAndDebugTools(scene);
                EditorSceneManager.SaveScene(scene);
                if (!wasLoaded) EditorSceneManager.CloseScene(scene, true);
                count++;
            }
            if (original.IsValid()) SceneManager.SetActiveScene(original);
            Debug.Log($"[StageBuilder] {count}ステージにカメラの演出・壁の透過・デバッグ用の切り替えを付けました");
        }

        // 裏が透けて見える壁のマテリアル(色などは元の壁のマテリアルから写す)
        static Material SeeThroughWallMaterial()
        {
            var mat = Load<Material>(kSeeThroughWallMaterial);
            if (mat != null) return mat;
            mat = new Material(Shader.Find("Nakagawa/SeeThroughWall"));
            var src = Load<Material>(kWallMaterial);
            if (src != null)
            {
                foreach (var prop in new[] { "_BaseColor", "_Smoothness", "_Metallic" })
                {
                    if (!src.HasProperty(prop)) continue;
                    if (prop == "_BaseColor") mat.SetColor(prop, src.GetColor(prop));
                    else mat.SetFloat(prop, src.GetFloat(prop));
                }
                if (src.HasProperty("_BaseMap")) mat.SetTexture("_BaseMap", src.GetTexture("_BaseMap"));
            }
            EnsureFolder(kMaterialDir);
            AssetDatabase.CreateAsset(mat, kSeeThroughWallMaterial);
            return mat;
        }

        static TumikiImpactAsset BounceImpactAsset()
        {
            var asset = Load<TumikiBounceImpact>(kBounceImpactPath);
            if (asset != null) return asset;
            EnsureFolder(Path.GetDirectoryName(kBounceImpactPath).Replace('\\', '/'));
            asset = ScriptableObject.CreateInstance<TumikiBounceImpact>();
            var so = new SerializedObject(asset);
            so.FindProperty("m_displayName").stringValue = "非破壊(跳ね返る)";
            so.ApplyModifiedPropertiesWithoutUndo();
            AssetDatabase.CreateAsset(asset, kBounceImpactPath);
            return asset;
        }

        //========================================
        // 検証・説明
        //========================================

        static string Validate(Ctx c)
        {
            var problems = new List<string>();
            if (c.SpawnPoints.Count != 4) problems.Add($"出現位置が{c.SpawnPoints.Count}か所");
            if (c.AreaList.Count < kMinSpawnAreas) problems.Add($"生成エリアが{c.AreaList.Count}か所({kMinSpawnAreas}か所以上にする)");
            if (c.GimmickTypes.Count > c.MaxGimmickTypes) problems.Add($"ギミックが{c.GimmickTypes.Count}種類({c.MaxGimmickTypes}種類まで)");

            // 出現位置: 床の上で、ギミック・生成エリアと重ならない
            foreach (var p in c.SpawnPoints)
            {
                float r = DarumaCharacter.kBodyRadius;
                if (!CircleOnFloor(c, p, r)) problems.Add($"出現位置{p}が床からはみ出している");
                foreach (var b in c.Blockers)
                {
                    if (Vector2.Distance(p, new Vector2(b.x, b.y)) < b.z + r) problems.Add($"出現位置{p}がギミックと重なる");
                }
                foreach (var area in c.AreaList)
                {
                    if (area.Contains(new Vector3(p.x, 0, p.y), -r)) problems.Add($"出現位置{p}が生成エリア{area.name}の中");
                }
            }

            // 回転台: 円全体が床の上(台には当たり判定がないので、床がないと落ちる)
            foreach (var t in c.Tables)
            {
                if (!CircleOnFloor(c, new Vector2(t.x, t.y), t.z)) problems.Add($"回転台({t.x},{t.y})が床からはみ出している");
            }

            // 生成エリア: 積み木を置ける場所の割合(床の上で、ギミックと重ならない)
            var capacity = new List<string>();
            foreach (var area in c.AreaList)
            {
                int total = 0, ok = 0;
                Vector3 o = area.transform.position;
                for (float x = -16; x <= 16; x += 0.5f)
                {
                    for (float z = -16; z <= 16; z += 0.5f)
                    {
                        var wp = new Vector3(o.x + x, 0, o.z + z);
                        if (!area.Contains(wp, TumikiBlock.kRadius)) continue;
                        total++;
                        var p = new Vector2(wp.x, wp.z);
                        if (!CircleOnFloor(c, p, TumikiBlock.kRadius)) continue;
                        bool blocked = false;
                        foreach (var b in c.Blockers)
                        {
                            if (Vector2.Distance(p, new Vector2(b.x, b.y)) < b.z + TumikiBlock.kRadius + 0.1f) blocked = true;
                        }
                        if (!blocked) ok++;
                    }
                }
                float ratio = total > 0 ? (float)ok / total : 0.0f;
                capacity.Add($"{ratio:P0}");
                // エリアは床の外・ギミックにかぶせて置いてよい(床の上で空いている所にだけ湧く)。ほとんど置けないものだけ知らせる
                if (ratio < kMinSpawnCapacity) problems.Add($"生成エリア{area.name}で置ける場所が{ratio:P0}しかない");
            }

            string result = problems.Count == 0 ? "OK" : "要確認: " + string.Join(" / ", problems);
            return $"{result} (生成エリアの置ける割合 {string.Join(", ", capacity)})";
        }

        // 円の中心と外周8点がすべて床の上か
        static bool CircleOnFloor(Ctx c, Vector2 p, float r)
        {
            if (!c.OnFloor(p.x, p.y)) return false;
            for (int i = 0; i < 8; i++)
            {
                float a = i * Mathf.PI / 4;
                if (!c.OnFloor(p.x + Mathf.Cos(a) * r, p.y + Mathf.Sin(a) * r)) return false;
            }
            return true;
        }

        // 説明の「ギミック」の欄に並べる順
        static readonly string[] kGimmickOrder =
        {
            "扇風機", "バンパー", "回転台", "せり上がり塀", "加速床", "減速床", "移動床", "ワープゲート", "シューターレーン", "回転砲台",
        };

        static string Layout(Ctx c, Rect bounds, int maxBlocks)
        {
            // 決まった順に並べ、順番の決まっていない種類は後ろに足す
            var gimmicks = new List<string>();
            var order = new List<string>(kGimmickOrder);
            foreach (var name in c.GimmickCounts.Keys) if (!order.Contains(name)) order.Add(name);
            foreach (var name in order)
            {
                if (c.GimmickCounts.TryGetValue(name, out int n) && n > 0) gimmicks.Add($"{name}×{n}");
            }
            return $"広さ: {bounds.width}×{bounds.height}m\n" +
                   $"ギミック: {(gimmicks.Count == 0 ? "なし" : string.Join("、", gimmicks))}\n" +
                   $"生成エリア: {c.AreaList.Count}か所({string.Join("、", c.AreaDesc)})\n" +
                   $"盤面の積み木の上限: {maxBlocks}個";
        }

        // 今回作ったステージ(Layout のあるもの)は書き直し、作らなかったステージは前の一覧の内容を残す
        static void WriteDocument(List<StageDef> defs)
        {
            ReadExistingDocument(out var oldRows, out var oldSections);

            var sb = new StringBuilder();
            sb.AppendLine("# ステージ一覧");
            sb.AppendLine();
            sb.AppendLine("`Nakagawa > Stages > AllStages にすべてのステージを作る` で生成したステージの一覧です。定義は `Assets/Nakagawa/Editor/StageBuilder.cs` にあります。");
            sb.AppendLine("各シーンの `StageInfo` オブジェクトにも同じ内容が入っています。");
            sb.AppendLine();
            sb.AppendLine("| No. | 名前 | ギミック | 生成エリア | 背景 |");
            sb.AppendLine("|---|---|---|---|---|");
            foreach (var d in defs)
            {
                if (d.Layout == null)
                {
                    if (oldRows.TryGetValue(d.Id, out var row)) sb.AppendLine(row);
                    continue;
                }
                string[] lines = d.Layout.Split('\n');
                sb.AppendLine($"| {d.Id} | {d.Title} | {lines[1].Replace("ギミック: ", "")} | {lines[2].Replace("生成エリア: ", "")} | {(string.IsNullOrEmpty(d.Backdrop) ? "なし" : d.Backdrop)} |");
            }
            sb.AppendLine();
            foreach (var d in defs)
            {
                if (d.Layout == null)
                {
                    if (oldSections.TryGetValue(d.Id, out var section)) sb.Append(section);
                    continue;
                }
                sb.AppendLine($"## {d.Id} {d.Title}");
                sb.AppendLine();
                foreach (var line in d.Layout.Split('\n')) sb.AppendLine($"- {line}");
                if (!string.IsNullOrEmpty(d.Backdrop)) sb.AppendLine($"- 背景: {d.Backdrop}");
                sb.AppendLine();
                sb.AppendLine($"**コンセプト**: {d.Concept}");
                sb.AppendLine();
                sb.AppendLine($"**予想される試合展開**: {d.Flow}");
                sb.AppendLine();
            }
            File.WriteAllText(kDocPath, sb.ToString(), new UTF8Encoding(false));
        }

        // 前の一覧から、ステージごとの表の行と説明(## から次の ## の前まで)を読む
        static void ReadExistingDocument(out Dictionary<string, string> rows, out Dictionary<string, string> sections)
        {
            rows = new Dictionary<string, string>();
            sections = new Dictionary<string, string>();
            if (!File.Exists(kDocPath)) return;

            string currentId = null;
            var current = new StringBuilder();
            foreach (var raw in File.ReadAllLines(kDocPath))
            {
                string line = raw.TrimEnd();
                // ステージの行(見出しの行・区切りの行は除く)
                if (line.StartsWith("| ") && !line.StartsWith("| No.") && !line.StartsWith("|---"))
                {
                    string[] cells = line.Split('|');
                    string id = cells[1].Trim();
                    // 背景の列がない古い行には足す
                    rows[id] = cells.Length >= 7 ? line : line + " なし |";
                    continue;
                }
                if (line.StartsWith("## "))
                {
                    if (currentId != null) sections[currentId] = current.ToString();
                    currentId = line.Substring(3).Split(' ')[0];
                    current.Clear();
                }
                if (currentId != null) current.AppendLine(line);
            }
            if (currentId != null) sections[currentId] = current.ToString();
        }

        //========================================
        // 補助
        //========================================

        static Material AbyssMaterial()
        {
            string path = $"{kMaterialDir}/Abyss.mat";
            var mat = Load<Material>(path);
            if (mat != null) return mat;
            mat = new Material(Load<Material>(kStageMaterial));
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.05f, 0.05f, 0.09f));
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", new Color(0.05f, 0.05f, 0.09f));
            AssetDatabase.CreateAsset(mat, path);
            return mat;
        }

        static T Load<T>(string path) where T : Object => AssetDatabase.LoadAssetAtPath<T>(path);

        static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            int slash = path.LastIndexOf('/');
            AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1));
        }

        //========================================
        // Stage21〜 の新しいギミックの見た目
        //========================================

        const string kMeshDir = "Assets/Nakagawa/Meshes";

        // URP の Lit のマテリアル(Assets/Nakagawa/Materials/<name>.mat)。あれば色とつやを上書きする
        static Material LitMaterial(string name, Color color, float smoothness)
        {
            string path = $"{kMaterialDir}/{name}.mat";
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            var mat = Load<Material>(path);
            if (mat == null)
            {
                EnsureFolder(kMaterialDir);
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader) mat.shader = shader;
            mat.SetColor("_BaseColor", color);
            mat.SetFloat("_Smoothness", smoothness);
            mat.SetFloat("_Metallic", 0.0f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 割れる氷のタイル(Assets/Nakagawa/Materials/IceTile.mat)。透明感のある氷のシェーダー(Nakagawa/IceTile)
        // 海面(波で上下する)より下は水の中として描く
        static Material IceTileMaterial()
        {
            string path = $"{kMaterialDir}/IceTile.mat";
            var shader = Shader.Find("Nakagawa/IceTile");
            var mat = Load<Material>(path);
            if (mat == null)
            {
                EnsureFolder(kMaterialDir);
                mat = new Material(shader);
                AssetDatabase.CreateAsset(mat, path);
            }
            else if (shader != null && mat.shader != shader) mat.shader = shader;

            // 中の模様は、浮いている氷(背景 IceSea)と同じテクスチャ。海面の高さ・うねりも海と同じにする
            mat.SetTexture("_BaseMap", BackdropBuilder.IceInnerTexture());
            mat.SetColor("_BaseColor", new Color(0.80f, 0.88f, 0.92f));
            mat.SetFloat("_Bob", 0.0f);
            BackdropBuilder.ApplySeaToIce(mat);
            // 透け具合(霜の所は白く曇らせて、床として見えるようにする)
            mat.SetFloat("_Opacity", 0.36f);
            mat.SetFloat("_FrostOpacity", 0.38f);
            mat.SetFloat("_Smoothness", 0.92f);
            EditorUtility.SetDirty(mat);
            return mat;
        }

        // 1つのアセットファイルに、たくさんのメッシュをまとめて保存する(作り直すと中身を入れ替える。ファイルの GUID は変わらない)
        class MeshAssetStore
        {
            readonly string m_path;
            readonly Mesh m_main;

            public MeshAssetStore(string path)
            {
                m_path = path;
                EnsureFolder(Path.GetDirectoryName(path).Replace('\\', '/'));
                m_main = Load<Mesh>(path);
                if (m_main == null)
                {
                    m_main = new Mesh { name = Path.GetFileNameWithoutExtension(path) };
                    AssetDatabase.CreateAsset(m_main, path);
                    return;
                }
                foreach (var sub in AssetDatabase.LoadAllAssetRepresentationsAtPath(path))
                {
                    if (sub == null || sub == m_main) continue;
                    AssetDatabase.RemoveObjectFromAsset(sub);
                    Object.DestroyImmediate(sub, true);
                }
            }

            public void Add(Mesh mesh)
            {
                if (mesh != null) AssetDatabase.AddObjectToAsset(mesh, m_main);
            }

            public void Save()
            {
                EditorUtility.SetDirty(m_main);
                AssetDatabase.SaveAssets();
            }
        }

        // 床の高さ(XZ 平面)の多角形の計算と、そのメッシュ。多角形は上から見て反時計回り(Vector2 の y が Z)
        static class Poly
        {
            public static float Area(List<Vector2> p)
            {
                float a = 0.0f;
                for (int i = 0; i < p.Count; i++)
                {
                    Vector2 u = p[i], v = p[(i + 1) % p.Count];
                    a += u.x * v.y - v.x * u.y;
                }
                return Mathf.Abs(a) * 0.5f;
            }

            // axis(0: X / 1: Z) が value 以上(keepGreater)/以下の側だけを残す
            static List<Vector2> ClipHalf(List<Vector2> poly, int axis, float value, bool keepGreater)
            {
                var res = new List<Vector2>();
                if (poly.Count == 0) return res;
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                    bool ina = keepGreater ? a[axis] >= value : a[axis] <= value;
                    bool inb = keepGreater ? b[axis] >= value : b[axis] <= value;
                    if (ina) res.Add(a);
                    if (ina != inb)
                    {
                        float t = (value - a[axis]) / (b[axis] - a[axis]);
                        res.Add(Vector2.Lerp(a, b, t));
                    }
                }
                return res;
            }

            // 頂点が上下を向いた六角形(反時計回り)。circum: 中心から頂点までの距離
            public static List<Vector2> Hexagon(Vector2 c, float circum)
            {
                var hex = new List<Vector2>();
                for (int k = 0; k < 6; k++)
                {
                    float a = (30.0f + 60.0f * k) * Mathf.Deg2Rad;
                    hex.Add(c + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * circum);
                }
                return hex;
            }

            public static List<Vector2> ClipToRect(List<Vector2> poly, Rect r)
            {
                poly = ClipHalf(poly, 0, r.xMin, true);
                poly = ClipHalf(poly, 0, r.xMax, false);
                poly = ClipHalf(poly, 1, r.yMin, true);
                return ClipHalf(poly, 1, r.yMax, false);
            }

            // 凸多角形から長方形を取り除いた残り(凸多角形の組)
            public static List<List<Vector2>> Subtract(List<Vector2> poly, Rect r)
            {
                float xMin = float.MaxValue, xMax = float.MinValue, zMin = float.MaxValue, zMax = float.MinValue;
                foreach (var p in poly)
                {
                    xMin = Mathf.Min(xMin, p.x); xMax = Mathf.Max(xMax, p.x);
                    zMin = Mathf.Min(zMin, p.y); zMax = Mathf.Max(zMax, p.y);
                }
                if (xMax <= r.xMin || xMin >= r.xMax || zMax <= r.yMin || zMin >= r.yMax) return new List<List<Vector2>> { poly };
                var mid = ClipHalf(ClipHalf(poly, 0, r.xMin, true), 0, r.xMax, false);
                var parts = new List<List<Vector2>>
                {
                    ClipHalf(poly, 0, r.xMin, false),
                    ClipHalf(poly, 0, r.xMax, true),
                    ClipHalf(mid, 1, r.yMin, false),
                    ClipHalf(mid, 1, r.yMax, true),
                };
                parts.RemoveAll(p => p.Count < 3 || Area(p) < 0.0001f);
                return parts;
            }

            public static bool Contains(List<Vector2> poly, Vector2 p)
            {
                for (int i = 0; i < poly.Count; i++)
                {
                    Vector2 a = poly[i], b = poly[(i + 1) % poly.Count];
                    if ((b.x - a.x) * (p.y - a.y) - (b.y - a.y) * (p.x - a.x) < -0.0001f) return false;
                }
                return true;
            }

            static bool InAny(List<List<Vector2>> pieces, Vector2 p, List<Vector2> except = null)
            {
                foreach (var piece in pieces) if (piece != except && Contains(piece, p)) return true;
                return false;
            }

            static Vector2 Centroid(List<Vector2> p)
            {
                Vector2 c = Vector2.zero;
                foreach (var v in p) c += v;
                return c / Mathf.Max(1, p.Count);
            }

            // 三角形を、法線が normal の向きを向くように足す
            static void Tri(List<Vector3> v, List<int> t, int a, int b, int c, Vector3 normal)
            {
                Vector3 n = Vector3.Cross(v[b] - v[a], v[c] - v[a]);
                if (Vector3.Dot(n, normal) < 0.0f) (b, c) = (c, b);
                t.Add(a); t.Add(b); t.Add(c);
            }

            static Mesh Build(string name, List<Vector3> v, List<int> t, List<Vector2> uv)
            {
                var m = new Mesh { name = name };
                m.SetVertices(v);
                if (uv != null) m.SetUVs(0, uv);
                m.SetTriangles(t, 0);
                m.RecalculateNormals();
                m.RecalculateBounds();
                return m;
            }

            // 上面(高さ0)と側面(下へ depth)の柱。座標は center からの相対
            public static Mesh PrismMesh(List<List<Vector2>> pieces, Vector2 center, float depth, string name)
            {
                var v = new List<Vector3>();
                var uv = new List<Vector2>();
                var t = new List<int>();
                foreach (var piece in pieces)
                {
                    int top = v.Count;
                    foreach (var p in piece)
                    {
                        v.Add(new Vector3(p.x - center.x, 0, p.y - center.y));
                        uv.Add(p * 0.35f);
                    }
                    for (int i = 1; i < piece.Count - 1; i++) Tri(v, t, top, top + i, top + i + 1, Vector3.up);
                    for (int i = 0; i < piece.Count; i++)
                    {
                        Vector2 a = piece[i], b = piece[(i + 1) % piece.Count];
                        Vector2 d = b - a;
                        if (d.sqrMagnitude < 0.0001f) continue;
                        var outward = new Vector3(d.y, 0, -d.x);
                        // 同じタイルの別の欠片と接している側面は作らない(内側の面に積み木が引っかからないように)
                        Vector2 out2 = new Vector2(d.y, -d.x).normalized;
                        if (InAny(pieces, (a + b) * 0.5f + out2 * 0.05f, piece)) continue;
                        int s = v.Count;
                        v.Add(new Vector3(a.x - center.x, 0, a.y - center.y));
                        v.Add(new Vector3(b.x - center.x, 0, b.y - center.y));
                        v.Add(new Vector3(b.x - center.x, -depth, b.y - center.y));
                        v.Add(new Vector3(a.x - center.x, -depth, a.y - center.y));
                        uv.Add(new Vector2(0, 0)); uv.Add(new Vector2(d.magnitude * 0.35f, 0));
                        uv.Add(new Vector2(d.magnitude * 0.35f, -depth * 0.35f)); uv.Add(new Vector2(0, -depth * 0.35f));
                        Tri(v, t, s, s + 1, s + 2, outward);
                        Tri(v, t, s, s + 2, s + 3, outward);
                    }
                }
                return Build(name, v, t, uv);
            }

            // 縁の帯(内側へ width、高さ y)。同じタイルの別の欠片と接している辺には付けない
            public static Mesh EdgeMesh(List<List<Vector2>> pieces, Vector2 center, float width, float y, string name)
            {
                var v = new List<Vector3>();
                var t = new List<int>();
                foreach (var piece in pieces)
                {
                    for (int i = 0; i < piece.Count; i++)
                    {
                        Vector2 a = piece[i], b = piece[(i + 1) % piece.Count];
                        Vector2 d = b - a;
                        if (d.sqrMagnitude < 0.0001f) continue;
                        Vector2 inward = new Vector2(-d.y, d.x).normalized;
                        if (InAny(pieces, (a + b) * 0.5f - inward * 0.05f, piece)) continue;
                        int s = v.Count;
                        Vector2 c = center;
                        v.Add(new Vector3(a.x - c.x, y, a.y - c.y));
                        v.Add(new Vector3(b.x - c.x, y, b.y - c.y));
                        v.Add(new Vector3(b.x + inward.x * width - c.x, y, b.y + inward.y * width - c.y));
                        v.Add(new Vector3(a.x + inward.x * width - c.x, y, a.y + inward.y * width - c.y));
                        Tri(v, t, s, s + 1, s + 2, Vector3.up);
                        Tri(v, t, s, s + 2, s + 3, Vector3.up);
                    }
                }
                return Build(name, v, t, null);
            }

            // ひび(中心付近から外へ伸びる折れ線を branches 本)。タイルの外にはみ出す所は描かない
            public static Mesh CrackMesh(List<List<Vector2>> pieces, Vector2 center, float apothem, int branches, System.Random rng, float width, float y, string name)
            {
                var v = new List<Vector3>();
                var t = new List<int>();
                List<Vector2> largest = pieces[0];
                foreach (var p in pieces) if (Area(p) > Area(largest)) largest = p;
                Vector2 origin = Contains(largest, center) ? center : Centroid(largest);
                for (int b = 0; b < branches; b++)
                {
                    float angle = (float)(rng.NextDouble() * Mathf.PI * 2.0);
                    Vector2 p = origin + new Vector2((float)rng.NextDouble() - 0.5f, (float)rng.NextDouble() - 0.5f) * (apothem * 0.3f);
                    for (int s = 0; s < 3; s++)
                    {
                        angle += ((float)rng.NextDouble() - 0.5f) * 1.2f;
                        Vector2 q = p + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * (apothem * (0.28f + (float)rng.NextDouble() * 0.12f));
                        if (!InAny(pieces, p) || !InAny(pieces, q)) break;
                        Vector2 d = (q - p).normalized;
                        Vector2 n = new Vector2(-d.y, d.x) * (width * 0.5f * (1.0f - s * 0.25f));
                        int i0 = v.Count;
                        v.Add(new Vector3(p.x + n.x - center.x, y, p.y + n.y - center.y));
                        v.Add(new Vector3(q.x + n.x - center.x, y, q.y + n.y - center.y));
                        v.Add(new Vector3(q.x - n.x - center.x, y, q.y - n.y - center.y));
                        v.Add(new Vector3(p.x - n.x - center.x, y, p.y - n.y - center.y));
                        Tri(v, t, i0, i0 + 1, i0 + 2, Vector3.up);
                        Tri(v, t, i0, i0 + 2, i0 + 3, Vector3.up);
                        p = q;
                    }
                }
                return Build(name, v, t, null);
            }
        }
    }
}
