using System;
using System.Reflection;
using System.Text;
using Nakagawa;
using Nakahira;
using UnityEditor;
using UnityEngine;

// ネット対戦のスクリプトが、ほかの人のスクリプトの private な名前(フィールド・メソッド)を読んでいる所が、今も使えるかを確かめる。
// ほかの人のスクリプトの名前が変わると、ネット対戦では何も起きなくなる(エラーにならずに見た目・音が出ない)ことがあるので、
// ローカルの変更を取り込んだあとなどに、メニューの「Tools → ネット対戦 → 他の人のスクリプトの名前を確かめる」で確かめる。
// 見つからない名前があれば Console に赤で出る(ネット対戦の側を直す)
public static class NetReflectionCheck
{
    const BindingFlags kPrivate = BindingFlags.NonPublic | BindingFlags.Instance;
    const BindingFlags kPrivateStatic = BindingFlags.NonPublic | BindingFlags.Static;

    [MenuItem("Tools/ネット対戦/他の人のスクリプトの名前を確かめる")]
    public static void Run()
    {
        var log = new StringBuilder();
        int missing = 0;

        void Field(Type t, string name, BindingFlags flags = kPrivate)
        {
            if (t.GetField(name, flags) != null) return;
            missing++;
            log.Append($"フィールドが見つからない: {t.Name}.{name}\n");
        }

        void Method(Type t, string name, Type[] args, BindingFlags flags = kPrivate)
        {
            if (t.GetMethod(name, flags, null, args, null) != null) return;
            missing++;
            log.Append($"メソッドが見つからない: {t.Name}.{name}({string.Join(", ", Array.ConvertAll(args, a => a.Name))})\n");
        }

        // NetworkDarumaCharacter
        Field(typeof(DarumaCharacter), "m_invincibleTimer");
        Field(typeof(DarumaCharacter), "m_blinkInterval");
        Field(typeof(DarumaStack), "m_head");
        Field(typeof(DarumaStack), "m_fallSpeed");
        // NetworkTumiki
        foreach (var f in new[] { "m_smokeTrail", "m_fireAura", "m_smokeMinSpeed", "m_isBreaking", "m_breakVelocity", "m_shatterDuration", "m_shatterPieces", "m_shatterSpread" })
            Field(typeof(TumikiBlock), f);
        // NetHitStopWatch
        foreach (var f in new[] { "m_timer", "m_timeScale", "m_shake" }) Field(typeof(HitStop), f);
        // NetEliminationSync(EliminationCinematic の設定・CameraShake・MatchAudio)
        foreach (var f in new[] { "m_enabled", "m_focusHeight", "m_effectPrefab", "m_effectLifetime", "m_fallEffectPrefab", "m_effectOnFall", "m_hideTextOnFall",
                                  "m_onAttack", "m_onFall", "m_onOther", "m_zoomOnlyOnFinal", "m_slowOnlyOnFinal", "m_slowTimeScale", "m_slowDuration",
                                  "m_recoverDuration", "m_zoomInTime", "m_zoomOutTime", "m_closeDistance", "m_closeFov" })
            Field(typeof(EliminationCinematic), f);
        Method(typeof(EliminationCinematic), "IsDecidingKO", Type.EmptyTypes, kPrivateStatic);
        foreach (var f in new[] { "m_elimination", "m_shakeOnFall", "m_fall" }) Field(typeof(CameraShake), f);
        Method(typeof(MatchAudio), "Play", new[] { typeof(AudioClip), typeof(float), typeof(float), typeof(Vector3?) });
        // NetEffects・NetEliminationSync が呼ぶ受け取り口
        Method(typeof(CameraShake), "OnTumikiHit", new[] { typeof(TumikiHitInfo) });
        Method(typeof(CameraShake), "OnHammerHit", new[] { typeof(HammerHitInfo) });
        Method(typeof(MatchAudio), "OnBlockHit", new[] { typeof(TumikiHitInfo) });
        Method(typeof(MatchAudio), "OnHammerHit", new[] { typeof(HammerHitInfo) });
        Method(typeof(MatchAudio), "OnPickedUp", new[] { typeof(TumikiPickupInfo) });
        Method(typeof(HammerHitEffect), "OnHammerHit", new[] { typeof(HammerHitInfo) });
        Method(typeof(HammerHitEffect), "OnShotFired", new[] { typeof(HammerHitInfo) });
        Method(typeof(TumikiCatchEffect), "OnPickedUp", new[] { typeof(TumikiPickupInfo) });
        Method(typeof(RallyVfx), "OnHammerHit", new[] { typeof(HammerHitInfo) });
        Method(typeof(DarumaotoshiDashVfx), "OnHammerHit", new[] { typeof(HammerHitInfo) });
        Method(typeof(KoBurstVfx), "OnEliminated", new[] { typeof(DarumaCharacter) });
        // NetResultFlow
        foreach (var f in new[] { "done", "leaving", "autoReturnDelay", "hintGroup" }) Field(typeof(ResultTowerScreen), f);
        foreach (var f in new[] { "done", "leaving", "hintGroup" }) Field(typeof(ResultScreen), f);

        if (missing == 0) Debug.Log("[NetReflectionCheck] ネット対戦が読んでいる名前は、すべて見つかりました");
        else Debug.LogError($"[NetReflectionCheck] 見つからない名前が {missing} 個あります(ネット対戦の側を直す)\n{log}");
    }
}
