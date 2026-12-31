using System.Collections.Generic;
using Nakahira;
using Yurube.Achievements;

// ネット対戦の実績。した人の PC で数える(実績のセーブは PC ごとにあるので、ホストの PC に参加した人の分まで入らないように)。
//  ・判定はホストの AchievementTracker がする(当たり・撃破・連鎖などは、ホストにしか分からない)
//  ・ホスト自身の分は、そのままホストの PC で数える。参加した人の分は、その人の PC へ送って(NetMatchPlayer の RPC)、
//    ローカルと同じ入口(AchievementEvents)に流す。保存も、リザルトでの発表も、その人の PC でする
//  ・数えるのは試合の間だけ(開始待ちの間の練習は数えない)
// ローカルの試合では、どれも false を返すだけ(AchievementTracker が今までどおり数える)。
public static class NetAchievements
{
    // 知らせの種類(AchievementEvents の Raise~ と同じ)
    public enum Notice : byte
    {
        MatchStarted, MatchFinished, MatchLost, NoDamageWin, QuickWin,
        CharacterUsed, Stack, BlockTypesInStack,
        Hit, HammerMiss, Counter, Rally, CounterKO, Chain, ChainKO, MultiKO, OpportunistKO,
        Special, PassiveActivated,
    }

    // AchievementTracker が知らせる直前に呼ぶ。true なら、そこでは数えない
    // (参加した人の PC へ送った・試合の間ではない・クライアント(ホストから届いた分だけを数える))
    public static bool Take(DarumaMatch match, bool active, MatchPlayer who, Notice notice, int value = 1)
    {
        if (match == null || !match.IsNetworked) return false;
        return !active || Send(who, notice, value);
    }

    // ホスト: 試合が始まった。試合に出ている1人ずつに知らせる
    public static bool MatchStarted(DarumaMatch match)
    {
        if (match == null || !match.IsNetworked) return false;
        foreach (var p in match.Players) Raise(p, Notice.MatchStarted);
        return true;
    }

    // ホスト: 試合が終わった。勝ち負けは人ごとに違うので、1人ずつ知らせる(条件は AchievementTracker.OnMatchFinished と同じ)
    // damaged: この試合で被害を受けた人 / quickWinSeconds: 「早い勝利」にする時間
    public static bool MatchFinished(DarumaMatch match, DarumaMatch.MatchResult result, ICollection<MatchPlayer> damaged, float quickWinSeconds)
    {
        if (match == null || !match.IsNetworked) return false;
        var winner = result != null ? result.Winner : null;
        foreach (var p in match.Players)
        {
            if (p == null || p.IsCpu) continue;
            // チーム戦では、勝ったチームの人はみんな勝ち
            bool won = winner != null && (p == winner || (result.WinnerTeam >= 0 && p.Entry.team == result.WinnerTeam));
            bool hasBody = p.Character != null;   // 幽霊(体が無い)は対象外
            Raise(p, Notice.MatchFinished, !won ? 0 : hasBody && p.StackCount <= 1 ? 2 : 1);
            if (won)
            {
                if (hasBody && !damaged.Contains(p)) Raise(p, Notice.NoDamageWin);
                if (match.Elapsed <= quickWinSeconds) Raise(p, Notice.QuickWin);
            }
            else if (winner != null) Raise(p, Notice.MatchLost);   // 引き分けは負けに含めない
        }
        return true;
    }

    // ホスト: その人の PC で数える(ホスト自身の分なら、ここで数える)
    static void Raise(MatchPlayer who, Notice notice, int value = 1)
    {
        if (!Send(who, notice, value)) Count(notice, value);
    }

    // ホスト: 参加した人の分なら、その人の PC へ送る。ホスト自身の分なら false(この PC で数える)
    static bool Send(MatchPlayer who, Notice notice, int value)
    {
        if (who == null) return true;
        foreach (var p in NetMatchPlayer.All)
        {
            if (p == null || !p.IsSpawned || p.Player != who) continue;
            if (p.IsHostPlayer) return false;
            // キャラクターは番号で送る(NetCharacterList の並び)
            p.SendAchievement(notice, notice == Notice.CharacterUsed ? p.CharacterIndex : value);
            return true;
        }
        return true;   // もう抜けた人
    }

    // この PC の実績に数える(ローカルと同じ入口に流す)
    public static void Count(Notice notice, int value)
    {
        switch (notice)
        {
            case Notice.MatchStarted: AchievementEvents.RaiseMatchStarted(); break;
            case Notice.MatchFinished: AchievementEvents.RaiseMatchFinished(value > 0, value > 1); break;
            case Notice.MatchLost: AchievementEvents.RaiseMatchLost(); break;
            case Notice.NoDamageWin: AchievementEvents.RaiseNoDamageWin(); break;
            case Notice.QuickWin: AchievementEvents.RaiseQuickWin(); break;
            case Notice.CharacterUsed:
                var list = NetCharacterList.Instance;
                var data = list != null ? list.Character(value) : null;
                if (data != null && !string.IsNullOrEmpty(data.id)) AchievementEvents.RaiseCharacterUsed(data.id);
                break;
            case Notice.Stack: AchievementEvents.RaiseStack(value); break;
            case Notice.BlockTypesInStack: AchievementEvents.RaiseBlockTypesInStack(value); break;
            case Notice.Hit: AchievementEvents.RaiseHit(value); break;
            case Notice.HammerMiss: AchievementEvents.RaiseHammerMiss(); break;
            case Notice.Counter: AchievementEvents.RaiseCounter(); break;
            case Notice.Rally: AchievementEvents.RaiseRally(value); break;
            case Notice.CounterKO: AchievementEvents.RaiseCounterKO(); break;
            case Notice.Chain: AchievementEvents.RaiseChain(value); break;
            case Notice.ChainKO: AchievementEvents.RaiseChainKO(); break;
            case Notice.MultiKO: AchievementEvents.RaiseMultiKO(value); break;
            case Notice.OpportunistKO: AchievementEvents.RaiseOpportunistKO(); break;
            case Notice.Special: AchievementEvents.RaiseSpecial(); break;
            case Notice.PassiveActivated: AchievementEvents.RaisePassiveActivated(); break;
        }
    }
}
