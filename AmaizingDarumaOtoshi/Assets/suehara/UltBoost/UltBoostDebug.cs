using Nakahira;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Yurube
{
    // 必殺技の強化版を試すためのデバッグ(2026-12-23 suehara)
    // ゲームパッドの Rスティック押し込みで、そのパッドで操作しているキャラの積み木を10段(強化版の条件の1つ。レベルは変えない)にする
    // エディターと Development Build だけで動く(製品版では何もしない)。ネット対戦のクライアントでは動かない
    // ネット対戦のホストでは、試合が始まってから、ホスト自身のキャラだけにする(開始待ちの Rスティック押し込みは「試合を はじめる」)
    public class UltBoostDebug : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            if (!Debug.isDebugBuild) return;
            var go = new GameObject("UltBoostDebug");
            DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideInHierarchy;
            go.AddComponent<UltBoostDebug>();
        }

        void Update()
        {
            foreach (var pad in Gamepad.all)
            {
                if (pad == null || !pad.rightStickButton.wasPressedThisFrame) continue;
                if (SpecialNet.IsClient) return;
                var match = DarumaMatch.Current;
                if (match != null && match.IsNetworked && (match.IsNetWaiting || match.IsCountingDown)) return;
                var character = FindCharacter(pad);
                if (character == null) continue;
                int added = FillStack(character, UltBoost.RequiredBlocks);
                Debug.Log($"[強化版デバッグ] {character.name} の積み木を {character.Stack.Count} 段にした（{added} 個足した）");
            }
        }

        // そのパッドで操作しているキャラ(見つからなければ、人が操作している最初のキャラ)
        static DarumaCharacter FindCharacter(Gamepad pad)
        {
            var match = DarumaMatch.Current;
            // ネット対戦: この PC の人のキャラ(ほかの人のキャラを選ばない)
            if (match != null && match.IsNetworked)
            {
                var local = NetMatchPlayer.Local;
                var mine = local != null && local.Player != null ? local.Player.Character : null;
                return mine != null && !mine.IsEliminated ? mine : null;
            }
            if (match != null)
            {
                DarumaCharacter firstHuman = null;
                foreach (var p in match.Players)
                {
                    if (p == null || p.IsCpu || p.Character == null || p.Character.IsEliminated) continue;
                    if (p.Entry != null && p.Entry.deviceId == pad.deviceId) return p.Character;
                    if (firstHuman == null) firstHuman = p.Character;
                }
                return firstHuman;
            }
            // 試合の外(ラボなど): CPU でないキャラ
            foreach (var c in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
                if (c != null && !c.IsEliminated && !(c.CommandSource is DarumaCpu)) return c;
            return null;
        }

        // 一番下に積み木を足して count 段にする。足した数を返す
        static int FillStack(DarumaCharacter character, int count)
        {
            if (character.Stack == null) return 0;
            var spawner = FindAnyObjectByType<Nakagawa.TumikiSpawner>();
            TumikiBlock prefab = spawner != null ? spawner.Prefab : null;
            if (prefab == null)
            {
                Debug.LogWarning("[強化版デバッグ] 積み木のプレハブが見つからない(TumikiSpawner がない場面)");
                return 0;
            }
            int added = 0;
            int guard = 0;
            while (character.Stack.Count < count && guard++ < count + 5)
            {
                // ネット対戦では、配ってから積む(積んでから配ると落ちてしまう。DarumaMatch の復活時の積み木と同じ)
                var go = SpecialNet.InstantiateBlock(prefab.gameObject, character.transform.position, character.transform.rotation);
                TumikiBlock block = go != null ? go.GetComponent<TumikiBlock>() : null;
                if (block == null) break;
                block.SetColor((TumikiColor)(character.Stack.Count % 4));
                var overflow = character.Stack.AddBottom(block);
                if (overflow != null) Destroy(overflow.gameObject);
                added++;
            }
            return added;
        }
    }
}
