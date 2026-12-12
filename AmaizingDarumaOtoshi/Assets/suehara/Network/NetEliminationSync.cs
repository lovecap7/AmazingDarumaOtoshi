using System.Reflection;
using Nakagawa;
using Nakahira;
using Unity.Netcode;
using UnityEngine;

// 脱落した瞬間の演出(中川さんの EliminationCinematic: カメラが寄る・K.O. のエフェクト)を、クライアントでも出す。
// NetMatch と同じ GameObject(シーンの NetworkObject)に付ける。
//  ・ホスト      : 脱落(DarumaCharacter.AnyEliminated。ホストでしか起きない)を、原因と場所といっしょにクライアントへ送る。
//                  ホストの演出は EliminationCinematic がそのまま出す。演出を止めているとき(いわだるの隕石など)は寄る演出だけ出さない
//                  (カメラの揺れ CameraShake・脱落の音 MatchAudio もクライアントで出す。キャラクターの処理を止めているので知らせが起きないため)
//  ・クライアント: 届いた脱落で、EliminationCinematic と同じ設定・同じ流れでエフェクトを出し、カメラを寄せ、スローにする。
//                  (位置はホストの遅くなった動きが届くが、ハンマーの振り・エフェクトなどクライアントで動かす見た目は
//                   クライアントの時間で進むので、クライアントの Time.timeScale も同じように落とす)
// EliminationCinematic の設定はシーンのものをそのまま読む(中川さんのファイルは変えない)
// 2026-12-12 追加:
//  ・寄る・スローは試合が決まる撃墜だけ(EliminationCinematic の「最後の1人だけ」。藤原さん 2026-12-09)。ホストで決めて送る
//  ・撃墜のエフェクト(藤原さんの KoBurstVfx: ヒットストップ・やられた場所を画面に残す・爆発/稲妻/衝撃波/吹っ飛び)と、
//    即死の大爆発(KillExplosionVfx)を、クライアントでも出す。やられたキャラに、ホストで決まった脱落の原因・向き・位置を入れてから渡す
public class NetEliminationSync : NetworkBehaviour
{
    const BindingFlags kPrivate = BindingFlags.NonPublic | BindingFlags.Instance;

    EliminationCinematic m_cinematic;
    MatchCamera m_camera;

    // クライアント: カメラの寄りの進み具合(実時間)
    bool m_playing;
    float m_time;
    Vector3 m_focus;
    bool m_zoom = true;   // 今回の演出でカメラを寄せるか(寄せないときはスローだけ)

    // ホスト: 即死の大爆発の候補(KillExplosionVfx と同じ決まり。攻撃力の高い積み木が当たった人と、当たったフレーム・攻撃力)
    readonly System.Collections.Generic.Dictionary<DarumaCharacter, (int frame, int power)> m_bigHits =
        new System.Collections.Generic.Dictionary<DarumaCharacter, (int frame, int power)>();

    // クライアント: 時間の速さを管理しているか(EliminationCinematic と同じ。他が変えたら手を引く)
    bool m_ownsTime;
    float m_baseTimeScale = 1.0f;
    float m_baseFixedDeltaTime = 0.02f;
    float m_appliedTimeScale = -1.0f;

    public override void OnNetworkSpawn()
    {
        if (!IsServer) return;
        DarumaCharacter.AnyEliminated += OnEliminated;
        TumikiBlock.Hit += OnBlockHit;
    }

    public override void OnNetworkDespawn()
    {
        DarumaCharacter.AnyEliminated -= OnEliminated;
        TumikiBlock.Hit -= OnBlockHit;
        StopZoom();
    }

    public override void OnDestroy()
    {
        DarumaCharacter.AnyEliminated -= OnEliminated;
        TumikiBlock.Hit -= OnBlockHit;
        StopZoom();
        base.OnDestroy();
    }

    // ホスト: KillExplosionVfx.OnBlockHit と同じ(打ち返して攻撃力が上がった積み木が当たった。この直後に即死することがある)
    void OnBlockHit(TumikiHitInfo info)
    {
        var s = MatchVfxSettings.Current;
        if (s == null || !s.killExplosion || !info.IsHarmful || info.Block == null) return;
        if (!(info.Target is DarumaCharacter victim)) return;
        if (info.Block.AttackPower < s.minAttackPower) return;
        m_bigHits[victim] = (Time.frameCount, info.Block.AttackPower);
    }

    // ホスト: この脱落が即死の大爆発になるか(KillExplosionVfx.OnEliminated と同じ決まり)。なるなら攻撃力、ならなければ 0
    int BigKillPower(DarumaCharacter c)
    {
        if (!m_bigHits.TryGetValue(c, out var hit)) return 0;
        m_bigHits.Remove(c);
        if (c.EliminationCause != EliminationCause.Projectile || Time.frameCount - hit.frame > 2) return 0;
        return hit.power;
    }

    // ホスト: EliminationCinematic と同じく、寄る・スローをこの撃墜で出すか(試合が決まる撃墜だけにする設定のとき)
    void DecideZoom(out bool zoom, out bool slow)
    {
        bool zoomOnlyOnFinal = Setting<bool>("m_zoomOnlyOnFinal");
        bool slowOnlyOnFinal = Setting<bool>("m_slowOnlyOnFinal");
        var method = typeof(EliminationCinematic).GetMethod("IsDecidingKO", BindingFlags.NonPublic | BindingFlags.Static);
        bool final = method == null || (bool)method.Invoke(null, null);
        zoom = !zoomOnlyOnFinal || final;
        slow = zoom || !slowOnlyOnFinal;
    }

    EliminationCinematic Cinematic
    {
        get
        {
            if (m_cinematic == null) m_cinematic = FindAnyObjectByType<EliminationCinematic>();
            return m_cinematic;
        }
    }

    T Setting<T>(string field)
    {
        var f = typeof(EliminationCinematic).GetField(field, kPrivate);
        return f != null && Cinematic != null ? (T)f.GetValue(Cinematic) : default;
    }

    // ホスト: 脱落をクライアントへ送る(カメラの揺れ・音はいつも。寄る演出は EliminationCinematic が動いているときだけ)
    void OnEliminated(DarumaCharacter character)
    {
        if (!IsSpawned || character == null) return;
        var cinematic = Cinematic;
        bool cinematicOn = cinematic != null && cinematic.isActiveAndEnabled;
        bool zoom = true, slow = true;
        if (cinematicOn) DecideZoom(out zoom, out slow);
        // やられたキャラ(撃墜のエフェクトが見た目を写し取る)。この知らせはキャラが消える知らせより先に届く
        var no = character.GetComponent<NetworkObject>();
        bool hasBody = no != null && no.IsSpawned;
        EliminatedRpc(hasBody ? new NetworkObjectReference(no) : default, hasBody,
            (byte)character.EliminationCause, character.transform.position, character.EliminationPosition, character.EliminationDirection,
            cinematicOn, zoom, slow, BigKillPower(character));
    }

    // クライアント: EliminationCinematic.OnEliminated と同じ流れ + 撃墜のエフェクト(KoBurstVfx・KillExplosionVfx)
    [Rpc(SendTo.NotServer)]
    void EliminatedRpc(NetworkObjectReference bodyRef, bool hasBody, byte causeValue, Vector3 position, Vector3 eliminationPosition, Vector3 direction,
                       bool cinematicOn, bool zoom, bool slow, int bigPower)
    {
        var cause = (EliminationCause)causeValue;
        ShakeAndSound(cause, position);
        // 試合が決まる撃墜のスローを出すときは、撃墜のヒットストップは出さない(KoBurstVfx は、ほかの演出が時間を変えているときは止めない)
        bool willSlow = slow && cinematicOn && Cinematic != null && Setting<bool>("m_enabled") && ShouldPlay(cause);
        PlayKoVfx(bodyRef, hasBody, cause, eliminationPosition, direction, bigPower, willSlow);
        if (!cinematicOn || Cinematic == null || !Setting<bool>("m_enabled")) return;
        float focusHeight = Setting<float>("m_focusHeight");
        if (cause == EliminationCause.Fall) SpawnFallEffect(eliminationPosition);
        if (!ShouldPlay(cause)) return;
        if (cause == EliminationCause.Fall)
        {
            if (slow) StartZoom(eliminationPosition + Vector3.up * focusHeight, zoom);
            return;
        }
        var effect = Setting<GameObject>("m_effectPrefab");
        if (effect != null) Destroy(Instantiate(effect, position, Quaternion.identity), Setting<float>("m_effectLifetime"));
        if (slow) StartZoom(position + Vector3.up * focusHeight, zoom);
    }

    // クライアント: 撃墜のエフェクト。即死の大爆発が決まっていたら先に出す(KoBurstVfx は大爆発のキャラには重ねて出さない)
    // suppressHitStop: このあとスローを出すので、撃墜のヒットストップはかけない(呼ぶ間だけ時間を止めておくと、KoBurstVfx はかけない)
    void PlayKoVfx(NetworkObjectReference bodyRef, bool hasBody, EliminationCause cause, Vector3 eliminationPosition, Vector3 direction, int bigPower, bool suppressHitStop)
    {
        DarumaCharacter character = null;
        if (hasBody && bodyRef.TryGet(out NetworkObject no)) character = no.GetComponent<DarumaCharacter>();
        if (character == null) return;
        character.NetSetElimination(cause, direction, eliminationPosition);
        if (bigPower > 0)
        {
            var big = FindAnyObjectByType<KillExplosionVfx>();
            if (big != null && big.isActiveAndEnabled) big.NetExplode(character, eliminationPosition + Vector3.up * 0.7f, bigPower);
        }
        float savedScale = Time.timeScale;
        if (suppressHitStop) Time.timeScale = 0.0f;
        try
        {
            NetEffects.InvokeReceiver<KoBurstVfx>("OnEliminated", character);
        }
        finally
        {
            if (suppressHitStop) Time.timeScale = savedScale;
        }
    }

    // CameraShake.OnEliminated・MatchAudio.OnEliminated と同じ(キャラクターはもう消えていることがあるので、原因と場所から出す)
    void ShakeAndSound(EliminationCause cause, Vector3 position)
    {
        bool attack = cause == EliminationCause.Projectile || cause == EliminationCause.Hammer;
        var shake = FindAnyObjectByType<CameraShake>();
        if (shake != null && shake.isActiveAndEnabled)
        {
            var t = typeof(CameraShake);
            if (attack) shake.Shake((CameraShake.ShakeSettings)t.GetField("m_elimination", kPrivate).GetValue(shake));
            else if (cause == EliminationCause.Fall && (bool)t.GetField("m_shakeOnFall", kPrivate).GetValue(shake))
                shake.Shake((CameraShake.ShakeSettings)t.GetField("m_fall", kPrivate).GetValue(shake));
        }
        var audio = FindAnyObjectByType<MatchAudio>();
        var sounds = MatchSounds.Instance;
        if (audio != null && audio.isActiveAndEnabled && sounds != null)
        {
            var play = typeof(MatchAudio).GetMethod("Play", kPrivate, null, new[] { typeof(AudioClip), typeof(float), typeof(float), typeof(Vector3?) }, null);
            play?.Invoke(audio, new object[] { cause == EliminationCause.Fall ? sounds.Fall : sounds.KO, 1.0f, 1.0f, (Vector3?)position });
        }
    }

    void SpawnFallEffect(Vector3 position)
    {
        var fall = Setting<GameObject>("m_fallEffectPrefab");
        var prefab = fall != null ? fall : Setting<GameObject>("m_effectPrefab");
        if (!Setting<bool>("m_effectOnFall") || prefab == null) return;
        var effect = Instantiate(prefab, position, Quaternion.identity);
        if (Setting<bool>("m_hideTextOnFall"))
        {
            foreach (var popup in effect.GetComponentsInChildren<EffectPopup>(true)) popup.HideText();
        }
        Destroy(effect, Setting<float>("m_effectLifetime"));
    }

    bool ShouldPlay(EliminationCause cause)
    {
        switch (cause)
        {
            case EliminationCause.Projectile:
            case EliminationCause.Hammer:
                return Setting<bool>("m_onAttack");
            case EliminationCause.Fall:
                return Setting<bool>("m_onFall");
            default:
                return Setting<bool>("m_onOther");
        }
    }

    // zoom = false ならスローだけ(カメラは寄せない。EliminationCinematic.Play と同じ)
    void StartZoom(Vector3 focus, bool zoom)
    {
        if (m_camera == null && Cinematic != null) m_camera = Cinematic.GetComponent<MatchCamera>();
        if (m_camera == null) return;
        // 寄せている途中に寄せない演出が来たら、寄せたまま続ける(急に戻らないように)
        m_zoom = zoom || (m_playing && m_zoom);
        if (!m_playing)
        {
            m_baseTimeScale = Time.timeScale;
            m_baseFixedDeltaTime = Time.fixedDeltaTime;
            // 止まっている(必殺技のカットイン中など)ときは時間には触れない
            m_ownsTime = m_baseTimeScale > 0.0f;
        }
        m_focus = focus;
        m_time = 0.0f;
        m_playing = true;
        ApplyZoom();
    }

    private void Update()
    {
        if (!m_playing) return;
        m_time += Time.unscaledDeltaTime;
        ApplyZoom();
    }

    // EliminationCinematic.Apply と同じ(時間の速さ・クローズアップ)
    void ApplyZoom()
    {
        if (m_camera == null) { StopZoom(); return; }
        float slow = Setting<float>("m_slowDuration");

        if (m_ownsTime && m_appliedTimeScale >= 0.0f && !Mathf.Approximately(Time.timeScale, m_appliedTimeScale))
        {
            // 他が時間の速さを変えた: そちらを優先し、物理の刻みだけ元に戻す
            m_ownsTime = false;
            Time.fixedDeltaTime = m_baseFixedDeltaTime;
        }
        float slowScale = Setting<float>("m_slowTimeScale");
        float rate = m_time < slow
            ? slowScale
            : Mathf.Lerp(slowScale, 1.0f, Smooth((m_time - slow) / Mathf.Max(0.0001f, Setting<float>("m_recoverDuration"))));
        if (m_ownsTime)
        {
            Time.timeScale = m_baseTimeScale * rate;
            Time.fixedDeltaTime = m_baseFixedDeltaTime * rate;
            m_appliedTimeScale = Time.timeScale;
        }

        float weight = m_time < slow
            ? Smooth(m_time / Mathf.Max(0.01f, Setting<float>("m_zoomInTime")))
            : 1.0f - Smooth((m_time - slow) / Mathf.Max(0.01f, Setting<float>("m_zoomOutTime")));
        Vector3 position = m_focus - m_camera.BaseRotation * Vector3.forward * Setting<float>("m_closeDistance");
        if (m_zoom) m_camera.SetOverride(position, Setting<float>("m_closeFov"), weight);   // 寄せないときはカメラに触れない
        if (m_time >= slow + Mathf.Max(Setting<float>("m_recoverDuration"), Setting<float>("m_zoomOutTime"))) StopZoom();
    }

    void StopZoom()
    {
        if (!m_playing) return;
        m_playing = false;
        if (m_ownsTime)
        {
            Time.timeScale = m_baseTimeScale;
            Time.fixedDeltaTime = m_baseFixedDeltaTime;
        }
        m_ownsTime = false;
        m_appliedTimeScale = -1.0f;
        if (m_camera != null) m_camera.ClearOverride();
    }

    static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3.0f - 2.0f * t);
    }
}
