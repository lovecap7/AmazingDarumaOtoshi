using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Yurube.Story
{
    // プロローグ（「八年前の槌音」）で使う効果音のキー名・読み込み・再生を1か所に集約する。
    // 素材が未用意（null）でもコンパイル・実行でき、無音のまま進行する。
    public static class PreludeSfx
    {
        // ---- 台本 JSON の "se" やプロローグ演出で使うキー名 ----
        public const string Cheer = "cheer";                   // 大歓声（第4章勝利後など）
        public const string CheerLoop = "cheer_loop";          // 遠い歓声・環境音ループ（プロローグ 0〜11秒）
        public const string CheerFade = "cheer_fade";          // 歓声を絞って静かにする（第4章だるきんぐ登場）
        public const string LowStringsBgm = "low_strings_bgm"; // 低い弦BGM（プロローグ 2.5〜11秒）
        public const string Whoosh = "whoosh";                 // 振りかぶり・風を切る音（t=-0.5）
        public const string HammerHit = "hammer_hit";          // 槌の打撃SE（t=0）
        public const string TensionDrone = "tension_drone";    // 空気が張る低音（t=0.08〜0.9）
        public const string BlockImpact = "block_impact";      // 積み木命中SE（t=0.9）
        public const string Silence = "silence";               // 歓声・BGMの停止・静寂
        public const string Collapse = "collapse";             // 積み木が連なって崩れる音（汎用）
        public const string Collapse1 = "collapse_1";          // 積み木崩壊SE バリエーション1（上段）
        public const string Collapse2 = "collapse_2";          // 積み木崩壊SE バリエーション2（下段）
        public const string DustAftermath = "dust_aftermath";  // 崩壊後の埃のような低い余韻
        public const string LightsOff = "lights_off";          // 照明が一斉に落ちる「バチン」音（プロローグ 11秒）
        public const string Murmur = "murmur";                 // 観客席のどよめき・ざわめき
        public const string MetalHit = "metal_hit";            // 鋭い金属音（プロローグ 12秒）
        public const string BoyScream = "boy_scream";          // 少年の叫び（ボイス無しならSE・プロローグ 14秒）
        public const string QuietAmbient = "quiet_ambient";    // 静かなアンビエント＋心臓音のような低音（プロローグ 15.5〜24秒）
        public const string Heartbeat = "heartbeat";           // 操作パート長押し連動の心臓音パルスSE
        public const string PickupHammer = "pickup_hammer";    // 槌を拾う瞬間の重い低音SE・余韻（プロローグ 24秒）
        public const string PaperRustle = "paper_rustle";      // だるま新聞の紙の音（プロローグ 25秒）
        public const string Parry = "parry";                   // 王の剣の打ち返し［パリィ］（最終章トゥルー）
        public const string Shatter = "shatter";               // 王座と盾が砕ける音（最終章トゥルー）
        public const string Unlock = "unlock";                 // だるきんぐ解放通知の音（最終章トゥルー）
        public const string HeavyHammer = "heavy_hammer";      // 重い槌音（最終章バッド）
        public const string HammerDrag = "hammer_drag";        // 暗闇で重い槌を引きずる音（最終章バッド）

        // TODO: 本番SE/BGM素材を用意したら、Resources/Audio/Story/ に下記ファイル名で配置するか、
        //       RegisterClip で直接 AudioClip を登録して差し替える。
        static readonly Dictionary<string, string> ResourcePaths = new Dictionary<string, string>
        {
            { Cheer, "Audio/Story/prelude_cheer" },
            { CheerLoop, "Audio/Story/prelude_cheer_loop" },
            { LowStringsBgm, "Audio/Story/prelude_low_strings_bgm" },
            { Whoosh, "Audio/Story/prelude_whoosh" },
            { HammerHit, "Audio/Story/prelude_hammer_hit" },
            { TensionDrone, "Audio/Story/prelude_tension_drone" },
            { BlockImpact, "Audio/Story/prelude_block_impact" },
            { Collapse, "Audio/Story/prelude_collapse" },
            { Collapse1, "Audio/Story/prelude_collapse_1" },
            { Collapse2, "Audio/Story/prelude_collapse_2" },
            { DustAftermath, "Audio/Story/prelude_dust_aftermath" },
            { LightsOff, "Audio/Story/prelude_lights_off" },
            { Murmur, "Audio/Story/prelude_murmur" },
            { MetalHit, "Audio/Story/prelude_metal_hit" },
            { BoyScream, "Audio/Story/prelude_boy_scream" },
            { QuietAmbient, "Audio/Story/prelude_quiet_ambient" },
            { Heartbeat, "Audio/Story/prelude_heartbeat" },
            { PickupHammer, "Audio/Story/prelude_pickup_hammer" },
            { PaperRustle, "Audio/Story/prelude_paper_rustle" },
            { Parry, "Audio/Story/final_parry" },
            { Shatter, "Audio/Story/final_shatter" },
            { Unlock, "Audio/Story/final_unlock" },
            { HeavyHammer, "Audio/Story/final_heavy_hammer" },
            { HammerDrag, "Audio/Story/final_hammer_drag" },
        };

        // 必要であれば外部からクリップを上書き登録できるマップ（未設定なら Resources を探す）
        static readonly Dictionary<string, AudioClip> s_overrides = new Dictionary<string, AudioClip>();
        static AudioSource s_ambientSource;
        static AudioSource s_bgmSource;
        static AudioSource s_oneShotSource;
        static Coroutine s_ambientFadeRoutine;
        static MonoBehaviour s_ambientFadeHost;
        static Coroutine s_bgmFadeRoutine;
        static MonoBehaviour s_bgmFadeHost;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            s_overrides.Clear();
            s_ambientSource = null;
            s_bgmSource = null;
            s_oneShotSource = null;
            s_ambientFadeRoutine = null;
            s_ambientFadeHost = null;
            s_bgmFadeRoutine = null;
            s_bgmFadeHost = null;
        }

        public static void RegisterClip(string key, AudioClip clip)
        {
            if (string.IsNullOrEmpty(key)) return;
            s_overrides[key] = clip;
        }

        public static AudioClip Resolve(string key)
        {
            if (string.IsNullOrEmpty(key)) return null;
            if (s_overrides.TryGetValue(key, out var clip)) return clip;
            if (ResourcePaths.TryGetValue(key, out var path))
            {
                // TODO: 素材未用意のあいだは null が返り、無音のまま進行する
                return Resources.Load<AudioClip>(path);
            }
            return null;
        }

        // 台本行の "se" 指定を再生する。カンマ区切りで複数キー指定可（例："murmur,metal_hit"）
        public static void Play(string seSpec, MonoBehaviour host = null)
        {
            if (string.IsNullOrEmpty(seSpec)) return;
            var parts = seSpec.Split(',');
            float delay = 0f;
            foreach (var raw in parts)
            {
                string key = raw != null ? raw.Trim() : "";
                if (string.IsNullOrEmpty(key)) continue;
                if (key == Silence)
                {
                    StopAmbient();
                    continue;
                }
                if (key == CheerFade)
                {
                    FadeOutAmbient(host, 1.0f);
                    continue;
                }
                if (delay <= 0f || host == null)
                {
                    PlayKey(key);
                }
                else
                {
                    host.StartCoroutine(PlayDelayed(key, delay));
                }
                delay += 0.35f;
            }
        }

        public static void StopAll()
        {
            StopAmbient();
            StopBgm();
            if (s_oneShotSource != null) s_oneShotSource.Stop();
        }

        // プロローグ用：環境音・歓声のループ再生と音量変化（素材未配置でも安全に無音進行）
        public static void PlayAmbientLoop(string key, float volumeScale = 0.6f)
        {
            var clip = Resolve(key);
            if (clip == null && key == CheerLoop) clip = Resolve(Cheer);
            if (clip == null) return;
            EnsureSources();
            if (s_ambientSource == null) return;
            StopAmbientFade();
            s_ambientSource.Stop();
            s_ambientSource.clip = clip;
            s_ambientSource.loop = true;
            s_ambientSource.volume = Mathf.Clamp01(volumeScale) * 0.9f * GameSettings.SeVolume;
            s_ambientSource.Play();
        }

        public static void SetAmbientVolume(float volumeScale)
        {
            if (s_ambientSource == null) return;
            s_ambientSource.volume = Mathf.Clamp01(volumeScale) * 0.9f * GameSettings.SeVolume;
        }

        public static void FadeAmbientTo(MonoBehaviour host, float targetVolumeScale, float duration)
        {
            if (s_ambientSource == null || !s_ambientSource.isPlaying) return;
            float target = Mathf.Clamp01(targetVolumeScale) * 0.9f * GameSettings.SeVolume;
            if (host == null || duration <= 0.01f)
            {
                s_ambientSource.volume = target;
                if (target <= 0.001f) StopAmbient();
                return;
            }
            StopAmbientFade();
            s_ambientFadeHost = host;
            s_ambientFadeRoutine = host.StartCoroutine(FadeSourceRoutine(s_ambientSource, target, duration, target <= 0.001f, true));
        }

        // プロローグ用：低い弦BGMなどのループ再生・フェードアウト・即停止
        public static void PlayBgm(string key, float volumeScale = 0.65f, bool loop = true)
        {
            var clip = Resolve(key);
            if (clip == null) return;
            EnsureSources();
            if (s_bgmSource == null) return;
            StopBgmFade();
            s_bgmSource.Stop();
            s_bgmSource.clip = clip;
            s_bgmSource.loop = loop;
            s_bgmSource.volume = Mathf.Clamp01(volumeScale) * 0.85f * GameSettings.BgmVolume;
            s_bgmSource.Play();
        }

        public static void SetBgmVolume(float volumeScale)
        {
            if (s_bgmSource == null) return;
            s_bgmSource.volume = Mathf.Clamp01(volumeScale) * 0.85f * GameSettings.BgmVolume;
        }

        public static void FadeBgmTo(MonoBehaviour host, float targetVolumeScale, float duration)
        {
            if (s_bgmSource == null || !s_bgmSource.isPlaying) return;
            float target = Mathf.Clamp01(targetVolumeScale) * 0.85f * GameSettings.BgmVolume;
            if (host == null || duration <= 0.01f)
            {
                s_bgmSource.volume = target;
                if (target <= 0.001f) StopBgm();
                return;
            }
            StopBgmFade();
            s_bgmFadeHost = host;
            s_bgmFadeRoutine = host.StartCoroutine(FadeSourceRoutine(s_bgmSource, target, duration, target <= 0.001f, false));
        }

        public static void FadeOutBgm(MonoBehaviour host, float duration)
        {
            if (s_bgmSource == null || !s_bgmSource.isPlaying) return;
            if (host == null || duration <= 0.01f)
            {
                StopBgm();
                return;
            }
            StopBgmFade();
            s_bgmFadeHost = host;
            s_bgmFadeRoutine = host.StartCoroutine(FadeSourceRoutine(s_bgmSource, 0f, duration, true, false));
        }

        public static void StopBgm()
        {
            StopBgmFade();
            if (s_bgmSource != null && s_bgmSource.isPlaying) s_bgmSource.Stop();
        }

        public static void StopAmbientNow() => StopAmbient();

        public static void PlayOneShot(string key, float volumeScale = 1f)
        {
            PlayKey(key, volumeScale);
        }

        static void StopAmbient()
        {
            StopAmbientFade();
            if (s_ambientSource != null && s_ambientSource.isPlaying) s_ambientSource.Stop();
        }

        static void StopAmbientFade()
        {
            if (s_ambientFadeRoutine != null && s_ambientFadeHost != null)
            {
                s_ambientFadeHost.StopCoroutine(s_ambientFadeRoutine);
            }
            s_ambientFadeRoutine = null;
            s_ambientFadeHost = null;
        }

        static void StopBgmFade()
        {
            if (s_bgmFadeRoutine != null && s_bgmFadeHost != null)
            {
                s_bgmFadeHost.StopCoroutine(s_bgmFadeRoutine);
            }
            s_bgmFadeRoutine = null;
            s_bgmFadeHost = null;
        }

        static void FadeOutAmbient(MonoBehaviour host, float duration)
        {
            FadeAmbientTo(host, 0f, duration);
        }

        static IEnumerator FadeSourceRoutine(AudioSource source, float targetVol, float duration, bool stopOnEnd, bool isAmbient)
        {
            float startVol = source != null ? source.volume : 0f;
            float elapsed = 0f;
            while (elapsed < duration && source != null && source.isPlaying)
            {
                elapsed += Time.unscaledDeltaTime;
                float u = Mathf.Clamp01(elapsed / duration);
                source.volume = Mathf.Lerp(startVol, targetVol, u);
                yield return null;
            }
            if (source != null)
            {
                source.volume = targetVol;
                if (stopOnEnd && source.isPlaying) source.Stop();
            }
            if (isAmbient)
            {
                s_ambientFadeRoutine = null;
                s_ambientFadeHost = null;
            }
            else
            {
                s_bgmFadeRoutine = null;
                s_bgmFadeHost = null;
            }
        }

        static IEnumerator PlayDelayed(string key, float seconds)
        {
            yield return new WaitForSecondsRealtime(seconds);
            PlayKey(key);
        }

        static void PlayKey(string key, float extraVolumeScale = 1f)
        {
            var clip = Resolve(key);
            float pitch = 1f;
            float volScale = 1f;
            if (clip == null)
            {
                // 仮SEフォールバック（本番素材が Resources/Audio/Story/ に置かれればそちらを優先する）
                if ((key == Collapse1 || key == Collapse2) && Resolve(Collapse) != null)
                {
                    clip = Resolve(Collapse);
                    pitch = key == Collapse1 ? 1.06f : 0.88f;
                }
                else
                {
                    var ms = MatchSounds.Instance;
                    if (ms != null)
                    {
                        switch (key)
                        {
                            case Whoosh: clip = ms.Swing; pitch = 1.08f; volScale = 0.78f; break;
                            case HammerHit: clip = ms.HitBlock; pitch = 0.88f; volScale = 1.0f; break;
                            case BlockImpact: clip = ms.HitBlock; pitch = 0.72f; volScale = 1.15f; break;
                            case Collapse: clip = ms.BlockHitBlock; pitch = 0.82f; volScale = 0.95f; break;
                            case Collapse1: clip = ms.BlockHitBlock; pitch = 1.04f; volScale = 1.0f; break;
                            case Collapse2: clip = ms.BlockHitBlock; pitch = 0.82f; volScale = 1.05f; break;
                            case LightsOff: clip = ms.HitBlock; pitch = 0.45f; volScale = 0.95f; break;
                            case MetalHit: clip = ms.HitBlock; pitch = 1.65f; volScale = 1.05f; break;
                            case Heartbeat: clip = ms.Knock; pitch = 0.36f; volScale = 0.45f; break;
                            case PickupHammer: clip = ms.Knock; pitch = 0.55f; volScale = 1.1f; break;
                            case Parry: clip = ms.HitBlock; pitch = 1.35f; volScale = 1.0f; break;
                            case Shatter: clip = ms.KO; pitch = 0.85f; volScale = 1.0f; break;
                            case Unlock: clip = ms.Victory; pitch = 1.0f; volScale = 0.85f; break;
                            case HeavyHammer: clip = ms.Knock; pitch = 0.52f; volScale = 1.15f; break;
                            case HammerDrag: clip = ms.BlockHitBlock; pitch = 0.42f; volScale = 0.7f; break;
                        }
                    }
                }
            }
            if (clip == null) return;

            EnsureSources();
            float volume = 0.9f * volScale * Mathf.Clamp01(extraVolumeScale) * GameSettings.SeVolume;
            if (key == Cheer || key == Murmur)
            {
                if (s_ambientSource != null)
                {
                    StopAmbientFade();
                    s_ambientSource.Stop();
                    s_ambientSource.clip = clip;
                    s_ambientSource.volume = volume * 0.75f;
                    s_ambientSource.loop = false;
                    s_ambientSource.Play();
                }
            }
            else if (s_oneShotSource != null)
            {
                s_oneShotSource.pitch = pitch;
                s_oneShotSource.PlayOneShot(clip, volume);
            }
        }

        static void EnsureSources()
        {
            if (s_ambientSource != null && s_bgmSource != null && s_oneShotSource != null) return;
            var go = s_ambientSource != null ? s_ambientSource.gameObject : new GameObject("PreludeSfxPlayer");
            Object.DontDestroyOnLoad(go);
            if (s_ambientSource == null)
            {
                s_ambientSource = go.AddComponent<AudioSource>();
                s_ambientSource.playOnAwake = false;
                s_ambientSource.spatialBlend = 0f;
                s_ambientSource.ignoreListenerPause = true;
            }
            if (s_bgmSource == null)
            {
                s_bgmSource = go.AddComponent<AudioSource>();
                s_bgmSource.playOnAwake = false;
                s_bgmSource.spatialBlend = 0f;
                s_bgmSource.ignoreListenerPause = true;
            }
            if (s_oneShotSource == null)
            {
                s_oneShotSource = go.AddComponent<AudioSource>();
                s_oneShotSource.playOnAwake = false;
                s_oneShotSource.spatialBlend = 0f;
                s_oneShotSource.ignoreListenerPause = true;
            }
        }
    }
}
