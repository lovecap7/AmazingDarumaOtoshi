using Nakahira;

namespace Yurube
{
    // 必殺技の強化版(2026-12-23 suehara)
    // 積み木を RequiredBlocks 段以上積んでいて、レベルが最大(LevelParams.MaxLevel)の状態で必殺技を発動すると、そのキャラの強化版になる
    // (発動した瞬間の段数とレベルで決まる。発動中に段が減っても強化版のまま。レベルの条件は 2026-12-31 に追加)
    public static class UltBoost
    {
        // 強化版になるのに必要な段数
        public const int RequiredBlocks = 10;

        // 今発動すると強化版になるか
        public static bool IsBoosted(DarumaCharacter character) =>
            character != null && character.Stack != null && character.Stack.Count >= RequiredBlocks && IsMaxLevel(character);

        // 見た目用: 強化版を撃てる段数とレベルか(ネット対戦のクライアントは、ホストから届いた段数とレベルで見る)
        public static bool ShowsBoost(DarumaCharacter character)
        {
            if (character == null || character.Stack == null) return false;
            int count = character.Stack.NetCount >= 0 ? character.Stack.NetCount : character.Stack.Count;
            return count >= RequiredBlocks && IsMaxLevel(character);
        }

        // レベルが最大か(前のパッシブを使う設定ではレベルが上がらないので、条件にしない)
        static bool IsMaxLevel(DarumaCharacter character)
        {
            if (DarumaLevel.LegacyPassives) return true;
            var match = DarumaMatch.Current;
            if (match == null) return DarumaLevel.GetLabLevel(character) >= LevelParams.MaxLevel;   // ラボ
            foreach (var p in match.Players)
                if (p != null && p.Character == character) return DarumaLevel.LevelOf(p) >= LevelParams.MaxLevel;
            return false;
        }
    }
}
