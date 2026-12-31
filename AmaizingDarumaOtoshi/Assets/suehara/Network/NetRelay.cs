using System;
using System.Threading.Tasks;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

// インターネット越しにつなぐ(Unity Relay。Unity の中継サーバーを通すので、ルーターの設定も IP アドレスもいらない)。試作(2026-12-31)
//  ・ホスト: PrepareHost で中継の席を取り、「さんかコード」(6文字)をもらう。このあと NetworkManager.StartHost を呼ぶ
//  ・さんか: PrepareClient にさんかコードを渡す。このあと NetworkManager.StartClient を呼ぶ
// どちらも最初に Unity のサービスへ匿名でサインインする(名前やメールアドレスは送らない。この PC に匿名の番号が残る)。
// LAN でつなぐとき(UnityTransport.SetConnectionData)は中継を使わない設定に自動で戻る。
// 無料で使える通信量には上限がある(Docs/NetworkHandoff.md)
public static class NetRelay
{
    public const int kCodeLength = 6;
    // さんかコードに使われる文字(まちがえやすい 0・O・1・I などは入っていない)
    public const string kCodeChars = "6789BCDFGHJKLMNPQRTW";

    static string s_code = "";

    // いま中継でつないでいるか
    public static bool IsActive
    {
        get
        {
            var nm = NetworkManager.Singleton;
            return nm != null && nm.IsListening && nm.NetworkConfig.NetworkTransport is UnityTransport t
                && t.Protocol == UnityTransport.ProtocolType.RelayUnityTransport;
        }
    }

    // いまの部屋のさんかコード(中継でつないでいなければ空)
    public static string Code => IsActive ? s_code : "";

    // ドメインの再読み込みをしない設定でも、再生のたびに戻す
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() => s_code = "";

    // ホスト: 中継の席を取る(connections = ホスト以外の人数)。地域は、サービスが近い所を選ぶ
    public static async Task<Ticket> PrepareHost(int connections)
    {
        await SignIn();
        Allocation a = await RelayService.Instance.CreateAllocationAsync(connections);
        string code = await RelayService.Instance.GetJoinCodeAsync(a.AllocationId);
        return new Ticket { Code = code, Region = a.Region, Data = a.ToRelayServerData("dtls") };
    }

    // さんか: さんかコードの部屋を探す
    public static async Task<Ticket> PrepareClient(string code)
    {
        await SignIn();
        JoinAllocation a = await RelayService.Instance.JoinAllocationAsync(code);
        return new Ticket { Code = code, Region = a.Region, Data = a.ToRelayServerData("dtls") };
    }

    // StartHost / StartClient の直前に呼ぶ
    public static void Use(UnityTransport transport, Ticket ticket)
    {
        s_code = ticket.Code;
        transport.SetRelayServerData(ticket.Data);
        Debug.Log($"[NetRelay] 中継の地域: {ticket.Region}");
    }

    static async Task SignIn()
    {
        if (UnityServices.State != ServicesInitializationState.Initialized) await UnityServices.InitializeAsync();
        if (!AuthenticationService.Instance.IsSignedIn) await AuthenticationService.Instance.SignInAnonymouslyAsync();
    }

    // 画面に出す説明(くわしい理由は Console に出す)
    public static string Explain(Exception e)
    {
        Debug.LogWarning("[NetRelay] " + e.GetType().Name + ": " + e.Message);
        if (e is RelayServiceException r)
        {
            switch (r.Reason)
            {
                case RelayExceptionReason.JoinCodeNotFound:
                case RelayExceptionReason.EntityNotFound:
                case RelayExceptionReason.InvalidRequest:
                case RelayExceptionReason.InvalidArgument:
                    return "その さんかコードの へやが 見つかりませんでした。\nコードを たしかめてね";
            }
        }
        return "インターネットの サービスに つながりませんでした。\nインターネットに つながっているか たしかめてね";
    }

    public class Ticket
    {
        public string Code, Region;
        public Unity.Networking.Transport.Relay.RelayServerData Data;
    }
}
