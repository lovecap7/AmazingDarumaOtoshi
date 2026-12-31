using Nakahira;
using Unity.Netcode;
using UnityEngine;

// ネット対戦用の幽霊(DarumaGhost_Net)に付ける。動き・ハンマーの当たりはホストだけで動かし、クライアントは位置(NetworkTransform)を受け取って見せるだけ。
// ハンマーの振りの見た目は NetworkHammerView が見せる。
// 出るときの演出(魂が降ってきてから幽霊が出る。GhostAppearEffect)は、ホストが知らせてクライアントでも出す(NetMatchDriver.OnGhostAppearing)
public class NetworkDarumaGhost : NetworkBehaviour
{
    // クライアント: 魂の演出の値(幽霊のプレハブに設定してあるもの)。復活の魂(NetMatch)は幽霊が消えてから出すので、覚えておく
    public static GhostAppearParams AppearParams { get; private set; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => AppearParams = null;

    public override void OnNetworkSpawn()
    {
        if (IsServer) return;
        var ghost = GetComponent<DarumaGhost>();
        if (ghost == null) return;
        ghost.enabled = false;
        if (ghost.AppearParams != null) AppearParams = ghost.AppearParams;
    }

    // ホスト: 出現の演出を始めた。soulFrom: 魂が飛び出す所
    public void SendAppear(Vector3 soulFrom)
    {
        if (IsSpawned && IsServer) AppearRpc(soulFrom);
    }

    [Rpc(SendTo.NotServer)]
    void AppearRpc(Vector3 soulFrom) => GhostAppearEffect.Play(GetComponent<DarumaGhost>(), soulFrom);
}
