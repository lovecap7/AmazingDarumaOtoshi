using Nakahira;
using Unity.Netcode;
using UnityEngine;

// DarumaMatch と同じ GameObject に付けて、ネット対戦の試合にする(NetMatch が接続したときに付ける)。
// ホストで出したキャラクター・幽霊を、ネットワークに乗せて全員に配る。
public class NetMatchDriver : MonoBehaviour, INetMatchDriver
{
    public bool IsServer { get; set; }

    public void OnBodySpawned(GameObject body)
    {
        if (!IsServer) return;
        var no = body.GetComponent<NetworkObject>();
        if (no == null)
        {
            Debug.LogError($"[NetMatchDriver] {body.name} に NetworkObject がありません。Match のキャラクター・幽霊にはネット用プレハブ(*_Net)を設定してください");
            return;
        }
        no.Spawn(true);
    }

    // 魂の出る所は、やられたキャラクターから決める(GhostAppearEffect.Play と同じ)。クライアントにはもう居ないことがあるので、位置で送る
    public void OnGhostAppearing(DarumaGhost ghost, DarumaCharacter from)
    {
        if (!IsServer || ghost == null || from == null || !ghost.TryGetComponent<NetworkDarumaGhost>(out var net)) return;
        float height = ghost.AppearParams != null ? ghost.AppearParams.StartHeight : 0.0f;
        net.SendAppear(from.EliminationCause == EliminationCause.Fall ? from.EliminationPosition : from.transform.position + Vector3.up * height);
    }
}
