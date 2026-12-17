using UnityEngine;

// Yurube.SpecialCutIn（汎用カットイン）の差し替え口に、キャラごとの新しいカットインをつなぐ。
// どれも受け持たない技は、今までどおり SpecialCutIn が出す
public static class SpecialHeroCutInRouter
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        Yurube.SpecialCutIn.Override = (name, character) =>
            AkadaruHeroCutIn.TryShow(name, character) || AodaruHeroCutIn.TryShow(name, character)
            || MidaruHeroCutIn.TryShow(name, character) || KidaruHeroCutIn.TryShow(name, character)
            || DarumaotoshiHeroCutIn.TryShow(name, character);
        Yurube.SpecialCutIn.OverridePlaying = () => AkadaruHeroCutIn.IsPlaying || AodaruHeroCutIn.IsPlaying
            || MidaruHeroCutIn.IsPlaying || KidaruHeroCutIn.IsPlaying || DarumaotoshiHeroCutIn.IsPlaying;
    }
}
