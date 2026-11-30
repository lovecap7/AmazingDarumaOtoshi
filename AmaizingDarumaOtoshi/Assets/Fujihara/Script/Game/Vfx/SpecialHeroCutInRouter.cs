using UnityEngine;

// ゆるべさんの SpecialCutIn（いくつもの必殺技で使う汎用カットイン）の差し替え口を、キャラごとの新しいカットインへ振り分ける。
// 差し替え口は1つしかないので、ここでまとめて登録する。どれも受け持たないときは、元のカットインがそのまま出る。
static class SpecialHeroCutInRouter
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        Yurube.SpecialCutIn.Override = (name, character) =>
            AkadaruHeroCutIn.TryShow(name, character) || AodaruHeroCutIn.TryShow(name, character);
        Yurube.SpecialCutIn.OverridePlaying = () => AkadaruHeroCutIn.IsPlaying || AodaruHeroCutIn.IsPlaying;
    }
}
