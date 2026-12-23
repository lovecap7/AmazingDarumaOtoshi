using Nakahira;

namespace Yurube
{
    // 必殺技の強化版(2026-12-23 suehara)
    // 積み木を RequiredBlocks 段以上積んでいる状態で必殺技を発動すると、そのキャラの強化版になる
    // (発動した瞬間の段数で決まる。発動中に段が減っても強化版のまま)
    public static class UltBoost
    {
        // 強化版になるのに必要な段数
        public const int RequiredBlocks = 10;

        // 今発動すると強化版になるか
        public static bool IsBoosted(DarumaCharacter character) =>
            character != null && character.Stack != null && character.Stack.Count >= RequiredBlocks;

        // 見た目用: 強化版を撃てる段数を積んでいるか(ネット対戦のクライアントは、ホストから届いた段数で見る)
        public static bool ShowsBoost(DarumaCharacter character)
        {
            if (character == null || character.Stack == null) return false;
            int count = character.Stack.NetCount >= 0 ? character.Stack.NetCount : character.Stack.Count;
            return count >= RequiredBlocks;
        }
    }
}
