using UnityEngine;

// 試合の演出（MatchVfx）の設定。実体は Resources/MatchVfxSettings.asset（無ければ初期値で動く）
//  1. 土埃：走る・ダッシュ・ジャンプ・着地で足元に白い煙
//  2. ラリー：打ち返すたびに、止まっている間に集中線・光が強くなり、回数が多いとネガポジ反転する（Lethal League のような）
//  3. ハンマーの軌跡：振ったハンマーの通り道に、プレイヤーの色の弧
//  4. 即死の大爆発：打ち返して攻撃力が上がった積み木でやられたとき、光が集まってから大爆発
[CreateAssetMenu(menuName = "Daruma/Match Vfx Settings", fileName = "MatchVfxSettings")]
public class MatchVfxSettings : ScriptableObject
{
    [Header("1. 土埃")]
    public bool dust = true;
    [Tooltip("煙の色")]
    public Color dustColor = new Color(0.96f, 0.94f, 0.9f, 0.7f);
    [Tooltip("走っているとき、この距離（m）ごとに煙を出す")]
    public float runSpacing = 0.7f;
    [Tooltip("ダッシュしているとき、この距離（m）ごとに煙を出す")]
    public float dashSpacing = 0.3f;
    [Tooltip("煙の大きさ（走る・ダッシュ）")]
    public float runSize = 0.35f, dashSize = 0.55f;
    [Tooltip("ジャンプ・着地で、足元に輪のように出す煙の数")]
    public int jumpPuffs = 10, landPuffs = 14;
    [Tooltip("これより速く落ちて着地したら、着地の煙を出す（m/s）")]
    public float landSpeed = 4f;

    [Header("2. ラリー（打ち返したとき）")]
    public bool rally = true;
    [Tooltip("弾を中心に、画面の上で輪（衝撃波）が広がる")]
    public bool shockwave = true;
    [Tooltip("衝撃波の輪の色")]
    public Color shockwaveColor = new Color(1f, 1f, 1f, 0.9f);
    [Tooltip("輪が広がりきったときの大きさ（画面の高さに対する割合）。回数が増えるほど、ここから大きくなる")]
    public float shockwaveSize = 0.5f;
    [Tooltip("打ち返した回数 1 回ごとに、大きさに足す量")]
    public float shockwaveSizePerReturn = 0.15f;
    [Tooltip("輪が広がって消えるまでの秒数")]
    public float shockwaveTime = 0.35f;
    [Tooltip("止まっている間、この秒数ごとに弾から輪を出し続ける（0 で出さない）")]
    public float shockwavePulse = 0.22f;

    [Tooltip("弾を中心に円が広がり、その中をネガポジ反転する（今は使わない）")]
    public bool invert = false;
    [Tooltip("打ち返した回数がこの回数以上になると、止まっている間、弾を中心に円が広がって、その中がネガポジ反転する（Invert がオンのとき）")]
    [Min(1)] public int invertAt = 4;
    [Tooltip("反転の円が画面いっぱいに広がるまでの秒数")]
    public float invertExpand = 0.35f;
    [Tooltip("止まり終わってから、反転の円がしぼんで消えるまでの秒数")]
    public float invertShrink = 0.15f;
    [Tooltip("反転の円のシェーダー（Shaders/RallyInvertCircle）")]
    public Shader invertShader;
    [Tooltip("止まっている間のコントラスト（回数が増えるほど、ここまで上がる）")]
    public float contrast = 25f;
    [Tooltip("打った瞬間の白い光（明るさ）")]
    public float flash = 1.6f;
    [Tooltip("止まり終わってから、色が戻るまでの秒数")]
    public float recover = 0.25f;
    [Tooltip("打ち返したときのカメラの揺れ幅（m）。回数が増えるほど、ここから大きくなる。0 で揺らさない")]
    public float shake = 0.35f;
    [Tooltip("打ち返した回数 1 回ごとに、揺れ幅に足す量（m）")]
    public float shakePerReturn = 0.15f;
    [Tooltip("揺れ幅の上限（m）")]
    public float shakeMax = 1.2f;
    [Tooltip("集中線の濃さ（最大）。0 で出さない（今は出さない）")]
    [Range(0f, 1f)] public float speedLines = 0f;

    [Header("3. ハンマーの軌跡")]
    public bool swingTrail = true;
    [Tooltip("軌跡が消えるまでの秒数")]
    public float trailLife = 0.14f;
    [Tooltip("軌跡の、柄の側の端（ハンマーの長さに対する割合。0 で根元、1 で先）")]
    [Range(0f, 1f)] public float trailInner = 0.45f;
    [Tooltip("軌跡の濃さ")]
    [Range(0f, 1f)] public float trailAlpha = 0.75f;

    [Header("4. 即死の大爆発（イメージ：呪術廻戦の「術式反転・赫」）")]
    public bool killExplosion = true;
    [Tooltip("この攻撃力以上の積み木（打ち返して上がったもの）でやられたら爆発する")]
    [Min(2)] public int minAttackPower = 2;
    [Tooltip("溜め：ステージ全体から光が集まってくる時間（秒）")]
    public float chargeTime = 1.1f;
    [Tooltip("溜め：光の筋が集まってくる範囲（中心からの距離 m。ステージ全体くらい）")]
    public float gatherRadius = 16f;
    [Tooltip("溜め：1秒あたりに集まる光の筋の数（最初・最後）")]
    public float gatherRateStart = 150f, gatherRateEnd = 900f;
    [Tooltip("爆発：広がって消えるまでの秒数")]
    public float explosionTime = 0.9f;
    [Tooltip("爆発：大きさ（光の球が広がる半径 m）")]
    public float explosionSize = 9f;
    [Tooltip("溜めの光の玉の大きさの倍率（試合のカメラは遠いので大きめ）")]
    public float chargeScale = 1.6f;
    [Tooltip("光の明るさ（1 より大きいとブルームでにじむ）")]
    public float glowIntensity = 3f;
    [Tooltip("溜めの間、画面を暗く・赤くする強さ（0〜1）")]
    [Range(0f, 1f)] public float chargeDarken = 0.7f;
    [Tooltip("爆発の色：真ん中（白に近い）と、まわり（赤）")]
    public Color coreColor = new Color(1f, 0.85f, 0.8f), outerColor = new Color(1f, 0.08f, 0.05f);
    [Tooltip("光るシェーダー（Shaders/VfxAdditive）")]
    public Shader additiveShader;
    [Tooltip("半透明のシェーダー（Shaders/VfxAlpha）。黒いふちなど暗い色を、物に隠れずに出すのに使う（ビルドに入るよう、ここから参照する）")]
    public Shader alphaShader;
    [Tooltip("撃墜（吹っ飛び）の光の柱・光の尾のシェーダー（Shaders/VfxKoBeam）")]
    public Shader koBeamShader;
    [Tooltip("撃墜（吹っ飛び）の放射状のトゲのシェーダー（Shaders/VfxKoBurst）")]
    public Shader koBurstShader;
    [Header("5. だるきんぐの必殺技「エクスカリバー」（イメージ：Fate のセイバーの約束された勝利の剣）")]
    public bool excalibur = true;
    [Tooltip("光の色：金（まわり）と、白に近い金（芯）")]
    public Color excaliburGold = new Color(1f, 0.78f, 0.25f), excaliburCore = new Color(1f, 0.97f, 0.82f);
    [Tooltip("詠唱：光の粒が地面から浮かび上がる範囲（m）")]
    public float excaliburMoteRadius = 14f;
    [Tooltip("詠唱：1秒あたりに浮かび上がる光の粒の数（最初・最後）")]
    public float excaliburMoteRateStart = 60f, excaliburMoteRateEnd = 260f;
    [Tooltip("詠唱：剣へ吸い込まれる光の筋の数（最大、1秒あたり）")]
    public float excaliburGatherRate = 320f;
    [Tooltip("詠唱：剣から空へ立ち上る光の柱の高さ（m）")]
    public float excaliburPillarHeight = 26f;
    [Tooltip("放つ：光の波が攻撃の線の端まで走る秒数")]
    public float excaliburWaveTime = 0.22f;
    [Tooltip("放つ：攻撃の線に沿って立ち上がる光の幕の高さ（m）")]
    public float excaliburCurtainHeight = 9f;
    [Tooltip("放つ：演出が消えるまでの秒数")]
    public float excaliburFireTime = 1.3f;
    [Tooltip("放つ：終点の爆発を、ステージの端からこの距離（m）だけ手前（ステージの内側）で起こす。光の波もそこまで走る")]
    public float excaliburBlastInset = 4.5f;
    [Tooltip("抉れた跡：溝の幅（攻撃の太さに対する倍率）")]
    public float excaliburScarWidth = 1.3f;
    [Tooltip("抉れた跡：残っている秒数（このあと 1.5 秒で消える）")]
    public float excaliburScarTime = 8f;
    [Tooltip("抉れた跡：溝の両側・クレーターのまわりに盛り上がる岩の大きさ（倍率）")]
    public float excaliburRockSize = 0.65f;
    [Tooltip("抉れた跡：岩の並ぶ密度（倍率。大きいほどすき間なく並ぶ）")]
    public float excaliburRockDensity = 0.7f;

    [Header("6. だるクールの必殺技「疾風連撃」の斬撃（稲妻をまとったプラズマの斬撃。色はプレイヤーの色）")]
    public bool aodaruPlasma = true;
    [Tooltip("もとの斬撃の見た目（水色の三日月）を隠して、プラズマの見た目だけにする")]
    public bool aodaruHideOriginal = true;
    [Tooltip("斬撃にまとわりつく稲妻の本数")]
    [Range(1, 8)] public int aodaruBolts = 4;
    [Tooltip("斬撃から外へ飛び出す枝分かれの稲妻の数（1秒あたり）")]
    public float aodaruForkRate = 26f;
    [Tooltip("稲妻がバチバチと形を変える間隔（秒）")]
    public float aodaruFlicker = 0.035f;
    [Tooltip("光のにじみの太さ（倍率）")]
    public float aodaruGlowWidth = 1f;
    [Tooltip("光の明るさ（1 より大きいとブルームでにじむ）")]
    public float aodaruIntensity = 3f;
    [Tooltip("火花の数（1秒あたり）")]
    public float aodaruSparkRate = 120f;
    [Tooltip("黒い稲妻の濃さ（0 で出さない）。白い床でも稲妻が見えやすくなる")]
    [Range(0f, 1f)] public float aodaruDark = 0.8f;

    [Header("7. 必殺技カットイン（イメージ：イナズマイレブンの必殺技）")]
    [Tooltip("だるきんぐの必殺技で、新しいカットイン（だるきんぐが動く・背景が変わる・技名が1文字ずつ出る）を使う。オフで前のカットイン")]
    public bool heroCutIn = true;
    [Tooltip("あつだるの必殺技「熱血乱舞」で、新しいカットインを使う。オフで前のカットイン")]
    public bool akadaruHeroCutIn = true;
    [Tooltip("熱血乱舞「炎の解放」で、あつだるが体ごと回る回数（多いほど速い）")]
    [Range(1, 12)] public int akadaruChargeTurns = 6;
    [Tooltip("熱血乱舞「乱舞」の薙ぎ払いで、あつだるが回る回数（多いほど速い）")]
    [Range(1, 10)] public int akadaruSweepTurns = 5;
    [Tooltip("熱血乱舞の5本の炎のハンマーが回る速さ（倍率。1 = 最初に作ったときの速さ）")]
    [Range(0.2f, 4f)] public float akadaruHammerSpin = 1.8f;
    [Tooltip("だるクールの必殺技「疾風連撃」で、新しいカットインを使う。オフで前のカットイン")]
    public bool aodaruHeroCutIn = true;
    [Tooltip("疾風連撃のカットインで、雷をまとったハンマーを振りまくる回数（多いほど速い）")]
    [Range(3, 10)] public int aodaruSlashCount = 7;
    [Tooltip("ちえだるの必殺技「包囲殲滅」で、新しいカットインを使う。オフで前のカットイン")]
    public bool midaruHeroCutIn = true;
    [Tooltip("だるげんきの必殺技「烈震跳撃」で、新しいカットインを使う。オフで前のカットイン")]
    public bool kidaruHeroCutIn = true;
    [Tooltip("いわだるの必殺技「巨岩墜落」で、新しいカットインを使う。オフで前のカットイン")]
    public bool iwadaruHeroCutIn = true;
    [Tooltip("へびだるの必殺技「反転毒沼」で、新しいカットインを使う。オフで前のカットイン")]
    public bool hebidaruHeroCutIn = true;
    [Tooltip("反転毒沼のカットインの最後に、画面を左右反転させる")]
    public bool hebidaruFlipScreen = true;
    [Tooltip("だるまおとしの必殺技「達磨疾走」で、新しいカットインを使う。オフで前のカットイン")]
    public bool darumaotoshiHeroCutIn = true;
    [Tooltip("どのキャラも、同じ試合で同じ必殺技の2回目以降は、カットインを短縮版にする。オフで毎回フル尺")]
    [UnityEngine.Serialization.FormerlySerializedAs("akadaruShortRepeat")] public bool cutInShortRepeat = true;
    [Tooltip("短縮版の長さ（秒）。フル尺は約 3.5 秒（いわだるは約 2.7 秒）")]
    [Range(0.8f, 2.5f)] public float cutInShortSeconds = 1.25f;
    [Tooltip("技名の文字（筆文字。Font/YujiSyuku-Regular）")]
    public Font cutInFont;
    [Tooltip("技名が1文字ずつ出る間隔（秒）")]
    public float cutInLetterInterval = 0.17f;
    [Tooltip("効果音（空ならプログラムで作った仮の音）：1文字ごと・技名がそろったとき・力をためる・斬る")]
    public AudioClip cutInLetterSe, cutInNameSe, cutInChargeSe, cutInSlashSe;

    [Header("8. だるげんきの必殺技「烈震跳撃」の試合中の演出（色はプレイヤーの色）")]
    [Tooltip("必殺技の間、体のまわりの力のオーラ・足元の光の輪・ハンマーの光を出す")]
    public bool kidaruQuakeAura = true;
    [Tooltip("着地の衝撃波を、地割れ・二重の衝撃波・土煙・岩・光の柱の演出にする")]
    public bool kidaruQuakeBlast = true;
    [Tooltip("もとの衝撃波の見た目（黄色い輪）を隠す（当たり判定は変わらない）")]
    public bool kidaruHideOriginal = true;
    [Tooltip("衝撃波の地割れの本数")]
    [Range(4, 16)] public int kidaruCracks = 10;
    [Tooltip("衝撃波で飛び散る岩・土煙の量（倍率）")]
    public float kidaruDebris = 1f;

    [Header("9. いわだるの必殺技「巨岩墜落」の試合中の演出")]
    [Tooltip("跳んでから余震までの間、即死の範囲に回る警告の輪、余震の範囲に点線の輪を出す")]
    public bool iwadaruWarningVfx = true;
    [Tooltip("跳んでいる岩に、燃える光・火の粉の尾を足す")]
    public bool iwadaruMeteorVfx = true;
    [Tooltip("着地（即死の赤い輪・土と火の柱）、余震（広がる輪と土煙の壁・地割れ）、落石が砕けた閃光を足す")]
    public bool iwadaruImpactVfx = true;
    [Tooltip("着地の跡を、砕けた床と溶岩の割れ目にする。オフなら元の跡（白っぽいクレーターと亀裂）")]
    public bool iwadaruCraterVfx = true;
    [Tooltip("跡の大きさ（1 で即死の範囲と同じ）")]
    [Range(0.4f, 1.5f)] public float iwadaruCraterSize = 1f;
    [Tooltip("跡が残る時間（秒）")]
    [Range(3f, 20f)] public float iwadaruCraterSeconds = 9f;

    [Header("10. ちえだるの必殺技「分身三角形」の見た目（色はプレイヤーの色）")]
    [Tooltip("三角形を新しい見た目（光る結界・頂点の光の柱・流れる光）にする")]
    public bool midaruTriangleVfx = true;
    [Tooltip("もとの三角形と分身の見た目を隠す（当たり判定は変わらない）")]
    public bool midaruHideOriginal = true;
    [Tooltip("開始点にも分身を出す（分身が2体になる）")]
    public bool midaruStartGhost = true;
    [Tooltip("分身の明るさ（0〜1）")]
    [Range(0f, 1f)] public float midaruGhostAlpha = 0.7f;

    [Header("10-2. だるまおとしの必殺技「達磨疾走」の試合中の演出（色はプレイヤーの色）")]
    [Tooltip("必殺技の間、足元の光の輪・狙っている間の光・突進中の残像と光の筋・当たったときの衝撃を出す")]
    public bool darumaotoshiDashVfx = true;
    [Tooltip("もとの突進の跡（黄色い帯）と狙いの線を隠して、新しい光の帯・光の道（流れる矢印）にする（当たり判定・動きは変わらない）")]
    public bool darumaotoshiRecolor = true;

    [Header("11. 撃墜の爆発（ふつうの撃墜。即死の大爆発よりひかえめ）")]
    [Tooltip("撃墜した場所で爆発させる（カメラが寄らない撃墜でも、どこでやられたか分かるように）。即死の大爆発が出るときは出さない")]
    public bool koBurst = true;
    [Tooltip("場外に落ちた撃墜でも爆発させる（落ちた先は床の下なので、ふつうはオフ）")]
    public bool koBurstOnFall = false;
    public enum KoBurstStyle { 爆発, 稲妻, 衝撃波, 稲妻と衝撃波, 黒煙, 吹っ飛び, 墨と筆 }
    [Tooltip("撃墜のエフェクトの見た目。\n爆発：はじめに作った橙の火の玉の爆発\n稲妻：黒いふち付きの大きな稲妻が四方へ走る\n衝撃波：黒いふち付きの衝撃波が2重に広がる（床にも輪）\n稲妻と衝撃波：両方いっしょに\n黒煙：黒い煙のかたまりの中に炎がのぞく\n吹っ飛び：やられたキャラが回りながら場外へ吹っ飛び、画面の端から光の柱が立つ（スマブラのような撃墜）\n墨と筆：インパクトのコマ（白黒の集中線）→ プレイヤーの色の筆の一太刀と墨のしぶき → 「撃墜」の筆文字 → 頭が空の彼方へ飛んで「キラーン」")]
    public KoBurstStyle koBurstStyle = KoBurstStyle.吹っ飛び;
    [Tooltip("吹っ飛び・墨と筆：撃墜の瞬間に、画面が一瞬まっ黒→白黒反転するインパクトのコマを入れる（まぶしければオフ）")]
    public bool koInkImpactFrames = true;

    [Header("11-2. 吹っ飛び（見た目が「吹っ飛び」のとき）")]
    [Tooltip("吹っ飛びのエフェクト全体の大きさの倍率（はじける光・軌跡・煙・光の柱をまとめて変える。1 で元の大きさ。飛んでいくキャラの大きさは変わらない）")]
    [Range(0.2f, 1.5f)] public float koFlyScale = 0.6f;
    [Tooltip("吹っ飛ぶ前に、画面全体をピタッと止める時間（実時間・秒）。ふつうのヒットストップより長くして「決まった！」感を出す。0 でふつうのヒットストップだけ")]
    [Min(0f)] public float koFlyFreezeTime = 0.2f;
    [Tooltip("止めている間、やられた所のまわりを暗くする濃さ（0 で暗くしない）")]
    [Range(0f, 1f)] public float koFlyDim = 0.55f;
    [Tooltip("吹っ飛ぶ速さ（m/秒）")]
    [Min(5f)] public float koFlySpeed = 38f;
    [Tooltip("吹っ飛ぶ向きの上向きの割合（0 で真横、1 で斜め45度上）")]
    [Range(0f, 1.5f)] public float koFlyUp = 0.35f;
    [Tooltip("吹っ飛びながら回る速さ（度/秒）")]
    [Min(0f)] public float koFlySpin = 1100f;
    [Tooltip("画面の外へ出なくても、この時間（秒）たったら光の柱を出す")]
    [Min(0.2f)] public float koFlyMaxTime = 1.2f;
    [Tooltip("吹っ飛んだあとに残る光の尾の長さ（秒）。0 で出さない")]
    [Min(0f)] public float koFlyTrailTime = 0.25f;
    [Tooltip("光の柱などの色を、やられたプレイヤーの色にする（オフなら下の色）")]
    public bool koBlastUsePlayerColor = true;
    [Tooltip("光の柱の色（プレイヤーの色を使わないとき・試合でないとき）")]
    public Color koBlastColor = new Color(1f, 0.3f, 0.15f);
    [Tooltip("光の柱の長さ（画面の高さに対する割合）")]
    [Range(0.1f, 1.5f)] public float koBlastLength = 0.9f;
    [Tooltip("光の柱の太さ（画面の高さに対する割合）")]
    [Range(0.02f, 0.4f)] public float koBlastWidth = 0.17f;
    [Tooltip("光の柱の時間（秒）")]
    [Min(0.1f)] public float koBlastTime = 0.75f;
    [Tooltip("光の柱が立ったときのカメラの揺れ（0 で揺らさない）")]
    [Min(0f)] public float koBlastShake = 0.8f;
    [Tooltip("稲妻のいちばん明るい芯の色（白っぽい黄色。衝撃波の明るい所にも使う）")]
    public Color koBurstBoltColor = new Color(1f, 0.96f, 0.8f);
    [Tooltip("稲妻のまわりの光（にじみ）の色（赤）")]
    public Color koBurstBoltHaloColor = new Color(1f, 0.14f, 0.04f);
    [Tooltip("稲妻・衝撃波の黒いふちの色（a = 濃さ）")]
    public Color koBurstOutlineColor = new Color(0.04f, 0.02f, 0.05f, 0.95f);
    [Tooltip("稲妻の本数（太い稲妻。それぞれ枝分かれする）")]
    [Range(2, 12)] public int koBurstBoltCount = 6;
    [Tooltip("稲妻がビリビリと形を変える間隔（秒）。小さいほど激しい")]
    [Range(0.01f, 0.1f)] public float koBurstBoltFlickerInterval = 0.03f;
    [Tooltip("衝撃波の放射状のトゲの色（暗い赤。真ん中は黒）")]
    public Color koShockRayColor = new Color(0.75f, 0.03f, 0.02f, 0.95f);
    [Tooltip("衝撃波の放射状の光の筋の数")]
    [Range(8, 60)] public int koShockRayCount = 32;
    [Tooltip("黒煙の色（a = 濃さ）")]
    public Color koBurstSmokeColor = new Color(0.07f, 0.06f, 0.06f, 0.9f);
    [Tooltip("黒煙の大きさの倍率（「爆発の大きさ」に掛ける。1 で同じ、2 で2倍）。煙のかたまり・炎・火花の飛ぶ速さ・衝撃波・焦げ跡がまとめて大きくなる")]
    [Range(0.2f, 3f)] public float koBurstSmokeScale = 1f;
    [Tooltip("爆発の大きさ（m）。即死の大爆発は 9")]
    [Min(0.5f)] public float koBurstSize = 5.5f;
    [Tooltip("爆発の時間（秒）")]
    [Min(0.1f)] public float koBurstTime = 0.8f;
    [Tooltip("真ん中の色（白っぽい黄色）")]
    public Color koBurstCoreColor = new Color(1f, 0.95f, 0.7f);
    [Tooltip("炎の色（橙）")]
    public Color koBurstFireColor = new Color(1f, 0.45f, 0.1f);
    [Tooltip("カメラの揺れの強さ（0 で揺らさない）")]
    [Min(0f)] public float koBurstShake = 0.6f;
    [Tooltip("撃墜されたあと、カメラがすぐに残りの人へ寄り直さないようにする（やられた場所をしばらく画面に収めておく）")]
    public bool koCameraHold = true;
    [Tooltip("やられた場所を画面に収めておく時間（秒）。過ぎるとカメラがなめらかに残りの人へ寄り直す")]
    [Min(0f)] public float koCameraHoldTime = 1.2f;
    [Tooltip("撃墜の瞬間に、画面全体を一瞬止める（ヒットストップ）。試合が決まる撃墜はスロー演出があるので止めない")]
    public bool koHitStop = true;
    [Tooltip("止める時間（実時間・秒）")]
    [Min(0f)] public float koHitStopTime = 0.08f;
    [Tooltip("止めている間の時間の速さ（0 で完全に止める）")]
    [Range(0f, 1f)] public float koHitStopScale = 0.03f;

    static MatchVfxSettings s_current;
    public static MatchVfxSettings Current
    {
        get
        {
            if (s_current != null) return s_current;
            s_current = Resources.Load<MatchVfxSettings>("MatchVfxSettings");
            if (s_current == null) s_current = CreateInstance<MatchVfxSettings>();
            return s_current;
        }
    }
}
