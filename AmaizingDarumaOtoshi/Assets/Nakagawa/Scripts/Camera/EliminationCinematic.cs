using Nakahira;
using UnityEngine;

namespace Nakagawa
{
    // プレイヤーが脱落した瞬間に、一瞬スローにしてカメラを脱落した場所へ寄せ、その場所にエフェクトを出す演出(MatchCamera と同じカメラに付ける)
    // 流れ(実時間): 寄る → スローのまま止める → 通常の速さに戻しながら引く
    // 時間の速さ(Time.timeScale)は演出の前の値に戻す。演出中に他(試合の進行など)が時間の速さを変えたら、その値を優先して手を引く
    // 落下で脱落したときは、場外判定に触れた位置に同じエフェクトを文字なしで出す(カメラの演出は既定ではしない)
    [RequireComponent(typeof(MatchCamera))]
    [DefaultExecutionOrder(-50)]
    public class EliminationCinematic : MonoBehaviour
    {
        [SerializeField] bool m_enabled = true;

        [Header("演出する脱落")]
        [Tooltip("積み木・ハンマーの攻撃で脱落したとき")]
        [SerializeField] bool m_onAttack = true;
        [Tooltip("奈落に落ちて脱落したとき(落ちた先は床の下なので、既定ではオフ)")]
        [SerializeField] bool m_onFall = false;
        [Tooltip("それ以外(原因不明)で脱落したとき")]
        [SerializeField] bool m_onOther = true;

        // 差し替え用(Fujihara): 戦っている最中に急にカメラが寄ると邪魔なので、寄るのは試合が決まる撃墜だけにできるようにした
        [Header("最後の1人だけ(Fujihara)")]
        [Tooltip("オン: カメラが寄るのは、試合が決まる撃墜(残りが1人・1チームになった)のときだけ。" +
                 "それ以外の撃墜ではカメラはそのまま(エフェクトは出す)。試合がないシーンでは今までどおり毎回寄る")]
        [SerializeField] bool m_zoomOnlyOnFinal = true;
        [Tooltip("オン: スローも、試合が決まる撃墜のときだけにする(オフなら、カメラは寄らずにスローだけ毎回かかる)")]
        [SerializeField] bool m_slowOnlyOnFinal = true;

        [Header("スロー")]
        [Tooltip("スロー中の時間の速さ")]
        [SerializeField, Range(0.01f, 1.0f)] float m_slowTimeScale = 0.15f;
        [Tooltip("スローのまま止める時間(実時間・秒)")]
        [SerializeField, Min(0.0f)] float m_slowDuration = 0.7f;
        [Tooltip("通常の速さに戻すまでの時間(実時間・秒)")]
        [SerializeField, Min(0.0f)] float m_recoverDuration = 0.35f;

        [Header("クローズアップ")]
        [Tooltip("脱落した場所からカメラまでの距離(m)")]
        [SerializeField, Min(0.5f)] float m_closeDistance = 9.0f;
        [Tooltip("寄ったときの視野角")]
        [SerializeField, Range(5.0f, 90.0f)] float m_closeFov = 26.0f;
        [Tooltip("脱落した場所から見る点までの高さ(m)")]
        [SerializeField] float m_focusHeight = 0.8f;
        [Tooltip("寄るのにかける時間(実時間・秒)")]
        [SerializeField, Min(0.01f)] float m_zoomInTime = 0.12f;
        [Tooltip("引くのにかける時間(実時間・秒。スローが終わってから)")]
        [SerializeField, Min(0.01f)] float m_zoomOutTime = 0.4f;

        [Header("エフェクト")]
        [Tooltip("脱落した場所に出すエフェクト(キャラクターはすぐに消えるので、寄った先で見せるもの)。未設定なら出さない")]
        [SerializeField] GameObject m_effectPrefab;
        [Tooltip("エフェクトを消すまでの時間(ゲーム内の時間・秒。スロー中はゆっくり進む)")]
        [SerializeField, Min(0.1f)] float m_effectLifetime = 3.0f;

        [Header("場外(落下)のエフェクト")]
        [Tooltip("落下で脱落したとき、場外判定に触れた位置にエフェクトを出す(カメラの演出は「演出する脱落」の設定に従う)")]
        [SerializeField] bool m_effectOnFall = true;
        [Tooltip("落下のときに出すエフェクト。未設定なら上の「エフェクト」と同じものを使う")]
        [SerializeField] GameObject m_fallEffectPrefab;
        [Tooltip("落下のときは文字(K.O.! など)を出さない")]
        [SerializeField] bool m_hideTextOnFall = true;

        MatchCamera m_camera;
        bool m_playing;
        float m_time;
        Vector3 m_focus;
        bool m_zoom = true;   // 差し替え用(Fujihara): 今回の演出でカメラを寄せるか

        // 時間の速さを管理しているか(他が変えたら手を引く)
        bool m_ownsTime;
        float m_baseTimeScale = 1.0f;
        float m_baseFixedDeltaTime = 0.02f;
        float m_appliedTimeScale = -1.0f;

        public bool IsPlaying => m_playing;

        private void Awake()
        {
            m_camera = GetComponent<MatchCamera>();
        }

        private void OnEnable()
        {
            DarumaCharacter.AnyEliminated += OnEliminated;
        }

        private void OnDisable()
        {
            DarumaCharacter.AnyEliminated -= OnEliminated;
            Stop();
        }

        private void OnEliminated(DarumaCharacter character)
        {
            if (!m_enabled) return;
            if (character.EliminationCause == EliminationCause.Fall) SpawnFallEffect(character);
            if (!ShouldPlay(character.EliminationCause)) return;
            // 差し替え用(Fujihara): 試合が決まる撃墜以外は、カメラを寄せない(設定によってはスローもしない)
            bool final = IsDecidingKO();
            bool zoom = !m_zoomOnlyOnFinal || final;
            bool slow = zoom || !m_slowOnlyOnFinal;
            if (character.EliminationCause == EliminationCause.Fall)
            {
                // 落下のエフェクトは SpawnFallEffect で出したので、カメラの演出だけ
                if (slow) Play(character.EliminationPosition + Vector3.up * m_focusHeight, zoom);
                return;
            }
            Vector3 position = character.transform.position;
            if (m_effectPrefab != null) Destroy(Instantiate(m_effectPrefab, position, Quaternion.identity), m_effectLifetime);
            if (slow) Play(position + Vector3.up * m_focusHeight, zoom);
        }

        // 差し替え用(Fujihara): この撃墜で試合が決まるか(残りが1人・1チーム以下になったか)
        // DarumaMatch は AnyEliminated より先に(DarumaCharacter.Eliminated で)脱落を数え終えている
        private static bool IsDecidingKO()
        {
            var match = DarumaMatch.Current;
            if (match == null || match.Players == null) return true;          // 試合がないシーン: 今までどおり
            if (match.IsFinished) return true;
            if (match.Mode == MatchSetup.MatchMode.Time) return false;          // タイム制は撃墜では決まらない
            var units = new System.Collections.Generic.HashSet<int>();
            foreach (var p in match.Players)
            {
                if (p == null) continue;
                bool inGame = match.Mode == MatchSetup.MatchMode.Ghost ? p.IsAlive : p.State != MatchPlayer.PlayerState.Out;
                if (!inGame) continue;
                units.Add(match.Rules.teams && p.Entry.team >= 0 ? 1000 + p.Entry.team : p.Index);
            }
            return units.Count <= 1;
        }

        // 落下で脱落した: 場外判定に触れた位置(DarumaCharacter.EliminationPosition)にエフェクトを出す
        private void SpawnFallEffect(DarumaCharacter character)
        {
            var prefab = m_fallEffectPrefab != null ? m_fallEffectPrefab : m_effectPrefab;
            if (!m_effectOnFall || prefab == null) return;
            var effect = Instantiate(prefab, character.EliminationPosition, Quaternion.identity);
            if (m_hideTextOnFall)
            {
                foreach (var popup in effect.GetComponentsInChildren<EffectPopup>(true)) popup.HideText();
            }
            Destroy(effect, m_effectLifetime);
        }

        private bool ShouldPlay(EliminationCause cause)
        {
            switch (cause)
            {
                case EliminationCause.Projectile:
                case EliminationCause.Hammer:
                    return m_onAttack;
                case EliminationCause.Fall:
                    return m_onFall;
                default:
                    return m_onOther;
            }
        }

        // 指定した点で演出を始める(演出中なら新しい点でやり直す)。他の演出から呼んでもよい
        public void Play(Vector3 focus) => Play(focus, true);

        // 差し替え用(Fujihara): zoom = false ならスローだけ(カメラは寄せない)
        public void Play(Vector3 focus, bool zoom)
        {
            // 寄せている途中に寄せない演出が来たら、寄せたまま続ける(急に戻らないように)
            m_zoom = zoom || (m_playing && m_zoom);
            if (!m_playing)
            {
                m_baseTimeScale = Time.timeScale;
                m_baseFixedDeltaTime = Time.fixedDeltaTime;
                // 止まっている(ポーズ中など)ときは時間には触れない
                m_ownsTime = m_baseTimeScale > 0.0f;
            }
            m_focus = focus;
            m_time = 0.0f;
            m_playing = true;
            Apply();
        }

        private void Update()
        {
            if (!m_playing) return;
            m_time += Time.unscaledDeltaTime;
            Apply();
        }

        private void Apply()
        {
            // 時間の速さ
            if (m_ownsTime && m_appliedTimeScale >= 0.0f && !Mathf.Approximately(Time.timeScale, m_appliedTimeScale))
            {
                // 他が時間の速さを変えた: そちらを優先し、物理の刻みだけ元に戻す
                m_ownsTime = false;
                Time.fixedDeltaTime = m_baseFixedDeltaTime;
            }
            float rate = m_time < m_slowDuration
                ? m_slowTimeScale
                : Mathf.Lerp(m_slowTimeScale, 1.0f, Smooth((m_time - m_slowDuration) / Mathf.Max(0.0001f, m_recoverDuration)));
            if (m_ownsTime)
            {
                Time.timeScale = m_baseTimeScale * rate;
                // 物理の刻みも同じ割合で細かくして、スロー中も動きがなめらかになるようにする
                Time.fixedDeltaTime = m_baseFixedDeltaTime * rate;
                m_appliedTimeScale = Time.timeScale;
            }

            // クローズアップ
            float weight = m_time < m_slowDuration
                ? Smooth(m_time / m_zoomInTime)
                : 1.0f - Smooth((m_time - m_slowDuration) / m_zoomOutTime);
            Vector3 position = m_focus - m_camera.BaseRotation * Vector3.forward * m_closeDistance;
            if (m_zoom) m_camera.SetOverride(position, m_closeFov, weight);   // 差し替え用(Fujihara): 寄せないときはカメラに触れない

            if (m_time >= m_slowDuration + Mathf.Max(m_recoverDuration, m_zoomOutTime)) Stop();
        }

        private void Stop()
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

        private static float Smooth(float t)
        {
            t = Mathf.Clamp01(t);
            return t * t * (3.0f - 2.0f * t);
        }
    }
}
