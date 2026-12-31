using UnityEngine;

namespace Nakahira
{
    // ハンマーの性能。キャラクターごと(幽霊も含む)にアセットを用意して差をつける
    // 値は使うたびに直接読むので、再生中に変更しても即座に反映される
    [CreateAssetMenu(fileName = "HammerParams", menuName = "Nakahira/Hammer Params")]
    public class HammerParams : ScriptableObject
    {
        // 飛んできた(攻撃判定のある)積み木を打ち返す向きの決め方
        public enum ReturnAim
        {
            Facing,        // 持ち主が向いている向き(ハンマーの当たった位置に依存しない)
            HammerAngle,   // ハンマーが当たった角度(先端で捉えると左へ、根元で捉えると右へずれる)
        }


        [Header("振る速さ")]
        [Tooltip("薙ぎ払いにかかる時間(秒)")]
        [Min(0.01f)] public float SweepDuration = 0.25f;
        [Tooltip("股抜きショットにかかる時間(秒)")]
        [Min(0.01f)] public float ShotDuration = 0.3f;
        [Tooltip("薙ぎ払いの振り方。1 で等速。大きいほど出だしがゆっくり(タメ)で、振り抜くときに速くなる(全体の時間は SweepDuration のまま)")]
        [Min(1.0f)] public float SweepEasePower = 2.0f;

        [Header("切り返し(薙ぎ払いの連打)")]
        [Tooltip("振り始めてからこの時間(秒)の間に横振りを押すと、振り終わったあと逆向きに切り返す(右→左→右→…と何回でも続く)。\n振っている途中に押した分は、振り終わってから切り返す")]
        [Min(0.0f)] public float SweepComboWindow = 0.45f;
        [Tooltip("切り返しの受付が終わってから、ハンマーが待機の位置へ戻るまでの時間(秒。見た目だけ)")]
        [Min(0.0f)] public float SweepReturnTime = 0.15f;

        [Header("当たり判定")]
        [Tooltip("ハンマーが届く距離の倍率(1で見た目のハンマーの長さ)")]
        [Min(0.1f)] public float HitReachScale = 1.5f;
        [Tooltip("はじき返しアシスト。薙ぎ払いの振り始めから DeflectAssistTime 秒の間、攻撃判定のある積み木が振る軌道(振り始め〜振り終わりの扇形)のどこかに入ったら、すぐにはじき返す。\nハンマーはその角度へ移り、そこから振り抜く。オフなら、ハンマーがその位置を通ったときだけ当たる")]
        public bool DeflectAssist = true;
        [Tooltip("はじき返しアシストが効く時間(振り始めからの秒数)。短いほど、積み木が来る瞬間に押さないと打ち返せない(連打では隙間ができる)。\nこの後も、ハンマーが積み木の位置を通れば打ち返せる。SweepDuration 以上なら振っている間ずっと効く")]
        [Min(0.0f)] public float DeflectAssistTime = 0.08f;
        [Tooltip("アシストの時間の外で、攻撃判定のある積み木が体に当たったとき、ハンマーがこの時間(秒)以内にその角度を通るところなら、体に当たる前に打ち返したことにする。\n大きいほど打ち返しやすい(連打でも返りやすくなる)")]
        [Min(0.0f)] public float BodyHitReturnGrace = 0.04f;

        [Header("打ち返し")]
        [Tooltip("飛んできた積み木を打ち返す向き。Facing: 向いている向き / HammerAngle: ハンマーが当たった角度")]
        public ReturnAim ReturnAimMode = ReturnAim.Facing;
        [Tooltip("Facing のとき、向いている向きからずらす角度(度。右が+)")]
        [Range(-60.0f, 60.0f)] public float ReturnAimOffset = 0.0f;
        [Tooltip("打ち返した積み木が自分に当たらない時間(秒)")]
        [Min(0.0f)] public float ReturnImmunityTime = 0.5f;
        [Tooltip("打ち返すたびにヒットストップの時間に掛ける倍率")]
        [Min(1.0f)] public float ReturnHitStopGrowth = 1.6f;
        [Tooltip("打ち返しのヒットストップの上限(秒)")]
        [Min(0.0f)] public float ReturnHitStopMax = 2.0f;
        [Tooltip("打ち返した人が、打ち返しのヒットストップが明けてからも無敵でいる時間(秒)。ヒットストップの間も無敵(奈落以外すべて防ぐ。幽霊には関係ない)")]
        [Min(0.0f)] public float ReturnInvincibleExtra = 0.2f;
        [Tooltip("打ち返した積み木が、打ってきた相手を追いかけて1秒あたりに曲がれる角度(度/秒)。0 なら追いかけない(suehara)。\n2026-11-30: 必ず返ってくるのをやめるため 0 にした(中平)")]
        [Min(0.0f)] public float ReturnHomingTurnSpeed = 0.0f;
        [Tooltip("打ち返した積み木が、打ってきた相手を追いかける時間(秒)(suehara)")]
        [Min(0.0f)] public float ReturnHomingDuration = 1.5f;

        [Header("弾速")]
        [Tooltip("股抜きショットで打ち出す弾速")]
        public float ShotSpeed = 10.0f;
        [Tooltip("薙ぎ払いで落ちている積み木・相手の最下段を弾いたときの弾速(打ち返しの基本弾速でもある)")]
        public float SweepLaunchSpeed = 10.0f;
        [Tooltip("打ち返しの弾速 = 基本弾速 × 倍率^打ち返し回数")]
        public float ReturnSpeedRate = 1.25f;
        [Tooltip("打ち返しの弾速の上限")]
        public float MaxProjectileSpeed = 30.0f;

        [Header("手ごたえ(ヒットストップ)")]
        [Tooltip("積み木を弾いた・相手を叩いたときにスローになる時間(秒)")]
        [Min(0.0f)] public float HitStopDuration = 0.1f;
        [Tooltip("スロー中の時間の倍率(0.1なら0.1倍速)")]
        [Range(0.0f, 1.0f)] public float HitStopTimeScale = 0.1f;
        [Tooltip("スロー中に自分が震える幅(m)。見た目だけで当たり判定は動かない")]
        [Min(0.0f)] public float SelfShake = 0.04f;
        [Tooltip("スロー中に弾いた積み木・叩いた相手が震える幅(m)")]
        [Min(0.0f)] public float TargetShake = 0.1f;

        [Header("相殺(薙ぎ払い同士のかち合い)")]
        // 相殺を厳しくする条件(Fujihara)。連打しているだけで相殺が続くのをやめるため
        [Tooltip("2人の振り始めのずれがこの時間(秒)以内のときだけ相殺する。小さいほど厳しい。\nこれより遅れて振ると相殺にならず、先に振った方が当たる。0.25(SweepDuration)以上なら以前と同じ")]
        [Range(0.0f, 0.3f)] public float ClashTimingWindow = 0.05f;
        [Tooltip("お互いが相手をこの角度(度。正面から左右)以内に向いているときだけ相殺する。小さいほど厳しい。110 以上なら以前と同じ")]
        [Range(5.0f, 110.0f)] public float ClashMaxAngle = 45.0f;
        [Tooltip("連打の切り返し(2振り目から)でも相殺するか。オフなら、2人とも最初の一振りのときだけ相殺する。オンなら以前と同じ")]
        public bool ClashOnCombo = false;
        [Tooltip("かち合った瞬間に2人が止まる時間(秒)。このあとノックバックする")]
        [Min(0.0f)] public float ClashHitStop = 0.1f;
        [Tooltip("かち合ったあと、それぞれが下がる距離(m)。奈落・壁の手前で止まるので、短くなることがある")]
        [Min(0.0f)] public float ClashKnockbackDistance = 2.5f;
        [Tooltip("ノックバックにかける時間(秒)。止まっている間とこの間は操作できない。0 なら相殺しない")]
        [Min(0.0f)] public float ClashKnockbackTime = 0.3f;
        [Tooltip("かち合った位置に出すエフェクトのプレハブ(Assets/Nakahira/Player/Effects/HammerClash.prefab)。空なら出さない。\n見た目はプレハブの ParticleSystem で編集する")]
        public GameObject ClashEffectPrefab;

        [Header("トレイル(振っている間、ハンマーの頭から出る線)")]
        [Tooltip("使うトレイルのプレハブ(Assets/Nakahira/Player/Effects/HammerTrail*.prefab)。空ならトレイルを出さない。\n太さ・残る時間・色はプレハブの TrailRenderer で編集する")]
        public HammerTrail TrailPrefab;
    }
}
