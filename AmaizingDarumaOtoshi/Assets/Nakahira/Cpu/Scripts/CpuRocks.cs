using UnityEngine;
using UnityEngine.AI;
using Yurube;

namespace Nakahira
{
    // いわだるのパッシブ「落石」の岩(IwaRockfall)を CPU が扱うための部品(2026-12-07。設計メモ 13)
    //  ・岩は通れない障害物なので、床に落ちてから沈むまで NavMeshObstacle でナビメッシュから切り抜く(CpuRockObstacle)
    //  ・岩の連鎖(いわだるの必殺技の追撃が届いた岩が砕け、岩のまわりの敵の段を 1 段落とす)の数え方
    //  ・満タンのいわだるのそばの岩(輪に入ると危ない)の見分け方
    public static class CpuRocks
    {
        // 追撃が届くとみなす、いわだるから岩までの距離に足す余裕(m。満タンのいわだるが歩いてすぐ届く分)
        public const float kDangerOwnerExtra = 4.0f;
        // 段差の上下で別の階にいる相手には当たらない(IwaRockfall と同じ)
        const float kVerticalRange = 3.0f;

        static int s_frame = -1;

        // 毎フレーム 1 回:床に落ちた岩に、ナビメッシュの切り抜きを付ける(全部の CPU で共通)
        public static void Refresh()
        {
            if (s_frame == Time.frameCount) return;
            s_frame = Time.frameCount;
            foreach (var rock in IwaRockfall.All)
            {
                if (rock == null) continue;
                CpuRockObstacle.Attach(rock);
            }
        }

        // owner の岩で、center に追撃(半径 aftershock)が届いたときに砕ける岩の輪に入っている敵の数
        // (IwaRockfall.Shatter と同じく 1 人 1 段まで。無敵・幽霊は数えない)
        public static int CountChainHits(CpuContext c, Vector3 center, float aftershock)
        {
            float blast = IwaRockfall.BlastRadius + DarumaCharacter.kBodyRadius;
            int count = 0;
            foreach (var o in c.Perception.Opponents)
            {
                if (o.IsGhost || o.IsInvincible || o.Character == null) continue;
                if (!CpuAttackTarget.IsAllowed(c, o.Player)) continue;   // ストーリー用(Yurube)
                foreach (var rock in IwaRockfall.All)
                {
                    if (!IsOwnSolid(rock, c.Self)) continue;
                    Vector3 rp = rock.transform.position;
                    if (CpuContext.FlatDistance(rp, center) > aftershock) continue;
                    if (Mathf.Abs(o.Position.y - rp.y) > kVerticalRange) continue;
                    if (CpuContext.FlatDistance(o.Position, rp) > blast) continue;
                    count++;
                    break;
                }
            }
            return count;
        }

        private static bool IsOwnSolid(IwaRockfall rock, DarumaCharacter owner)
        {
            return rock != null && rock.IsSolid && rock.Owner == owner;
        }

        // self から見て、敵のいわだるの岩か(自分・味方の岩は自分のハンマーでは壊れない・自分には当たらない)
        public static bool IsEnemyRock(IwaRockfall rock, DarumaCharacter self)
        {
            if (rock == null || !rock.IsSolid) return false;
            DarumaCharacter owner = rock.Owner;
            if (owner == null || owner == self) return false;
            return !DarumaMatch.AreFriends(owner, self);
        }

        // 岩の輪に入ると危ないか:持ち主のいわだるが生きていて、必殺技のゲージが満タン(画面の READY! で見える)で、
        // 岩から 追撃の半径 + kDangerOwnerExtra 以内にいる
        public static bool IsDangerous(IwaRockfall rock)
        {
            DarumaCharacter owner = rock != null ? rock.Owner : null;
            if (owner == null || owner.IsEliminated || !owner.isActiveAndEnabled) return false;
            var special = owner.GetComponent<IwadaruSpecial>();
            var gauge = owner.GetComponent<SpecialGauge>();
            if (special == null || gauge == null || !gauge.IsFull || special.IsActive) return false;
            return CpuContext.FlatDistance(owner.transform.position, rock.transform.position) <= special.AftershockRadius + kDangerOwnerExtra;
        }
    }

    // 岩 1 つのナビメッシュの切り抜き(岩の子として作る。床に落ちている間だけ有効)
    public class CpuRockObstacle : MonoBehaviour
    {
        // 当たり判定より水平にこの距離(m)だけ広く切り抜く(せり上がり塀と同じ。岩と壁の間のぎりぎりの隙間を道にしない)
        const float kMargin = 0.2f;

        IwaRockfall m_rock;
        NavMeshObstacle m_obstacle;

        public static void Attach(IwaRockfall rock)
        {
            if (rock.GetComponentInChildren<CpuRockObstacle>(true) != null) return;
            var go = new GameObject("CpuNavObstacle");
            go.hideFlags = HideFlags.DontSave;
            go.transform.SetParent(rock.transform, false);
            var self = go.AddComponent<CpuRockObstacle>();
            self.m_rock = rock;
            self.m_obstacle = go.AddComponent<NavMeshObstacle>();
            self.m_obstacle.shape = NavMeshObstacleShape.Capsule;
            self.m_obstacle.radius = IwaRockfall.BodyRadius + kMargin;
            self.m_obstacle.height = 1.0f;
            self.m_obstacle.center = new Vector3(0.0f, 0.5f, 0.0f);
            self.m_obstacle.carving = true;
            self.m_obstacle.carveOnlyStationary = true;
            self.Sync();
        }

        private void Update()
        {
            Sync();
        }

        private void Sync()
        {
            if (m_obstacle == null) return;
            bool solid = m_rock != null && m_rock.IsSolid;
            if (m_obstacle.enabled != solid) m_obstacle.enabled = solid;
        }
    }
}
