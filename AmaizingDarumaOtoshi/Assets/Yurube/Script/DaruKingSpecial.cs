using System.Collections.Generic;
using Nakahira;
using Nakagawa;
using UnityEngine;

namespace Yurube
{
    // だるきんぐの必殺技「エクスカリバー」。
    // 詠唱中に移動入力で方向を決め、任意の行動ボタンまたは詠唱時間経過で確定。
    // カットイン終了後、確定方向へ直線状の即死攻撃を1回だけ放つ。
    [RequireComponent(typeof(DarumaCharacter))]
    public class DaruKingSpecial : MonoBehaviour, ISpecialAbility, INetSpecial
    {
        [Header("詠唱")]
        [SerializeField] string m_specialName = "エクスカリバー";
        [Tooltip("自動で詠唱が完了するまでの時間(秒)")]
        [SerializeField, Min(0.1f)] float m_chargeDuration = 2.0f;
        [Tooltip("発動直後の入力を詠唱完了として拾わないための最小時間(秒)")]
        [SerializeField, Min(0.0f)] float m_anyButtonMinTime = 0.15f;
        // 2026-11-13 中平: 強すぎたので、詠唱中の向き変えを遅くし、カットインのあと少し待ってから斬るようにした(チームで決めた)
        [Tooltip("詠唱中に向きを変えられる速さの上限(度/秒)。0 なら上限なし")]
        [SerializeField, Min(0.0f)] float m_chargeTurnSpeed = 90.0f;
        [Tooltip("カットインが終わってから斬るまでの時間(秒)。この間は確定した向きの攻撃の線を出したままにする")]
        [SerializeField, Min(0.0f)] float m_strikeDelay = 0.1f;
        [Tooltip("攻撃判定の長さ(m)。ステージ端まで伸ばす場合はフォールバック値")]
        [SerializeField, Min(0.5f)] float m_attackLength = 14.0f;
        [Tooltip("ステージ端まで攻撃を伸ばす")]
        [SerializeField] bool m_useStageLength = true;
        [Tooltip("ステージ端より少し外側まで演出を伸ばす距離(m)")]
        [SerializeField, Min(0.0f)] float m_stageOvershoot = 2.0f;
        [Tooltip("ステージ範囲が取れない場合の攻撃長(m)")]
        [SerializeField, Min(1.0f)] float m_fallbackStageLength = 60.0f;
        [Tooltip("攻撃判定の太さ(m)")]
        [SerializeField, Min(0.1f)] float m_attackWidth = 3.2f;
        [Tooltip("攻撃エフェクトの表示時間(秒)")]
        [SerializeField, Min(0.2f)] float m_effectDuration = 1.0f;
        [Tooltip("無敵時間に追加する余裕(秒)")]
        [SerializeField, Min(0.0f)] float m_invincibleExtra = 0.35f;
        [Tooltip("無敵中の発光色が一周する速さ")]
        [SerializeField] float m_rainbowSpeed = 0.5f;
        [Tooltip("無敵中の発光の強さ")]
        [SerializeField] float m_rainbowEmission = 1.5f;
        [Tooltip("発動ログをConsoleに出す(テスト用)")]
        [SerializeField] bool m_logSpecial = true;

        enum State
        {
            Idle,
            Charging,
            CutIn,
            Windup,     // カットインのあと、斬るまで待つ(m_strikeDelay)
            Recover,
        }

        DarumaCharacter m_character;
        SpecialGauge m_gauge;
        State m_state = State.Idle;
        float m_stateTime;
        bool m_attackApplied;

        Vector3 m_attackOrigin;
        Vector3 m_attackDirection = Vector3.forward;
        float m_resolvedLength = 14.0f;
        bool m_previousMovementOnly;
        bool m_previousMovementLocked;
        bool m_movementFlagsStored;
        float m_previousMaxTurn;
        bool m_turnLimitStored;

        // 無敵表示: きだる/いわだると同じ発光レインボー
        Renderer[] m_rainbowRenderers;
        Material[][] m_originalMaterials;
        Material[][] m_rainbowMaterials;
        bool m_rainbowActive;

        GameObject m_guide;
        Material m_guideMaterial;
        LineRenderer m_guideLine;
        Material m_guideLineMaterial;

        class ChargeSpark
        {
            public Transform Transform;
            public float BaseAngle;
            public float Phase;
            public float Speed;
            public float Size;
        }

        GameObject m_chargeEffect;
        Material m_chargeMaterial;
        Transform m_chargeOrb;
        Light m_chargeLight;
        readonly List<ChargeSpark> m_chargeSparks = new List<ChargeSpark>();

        GameObject m_beam;
        float m_beamElapsed;
        Material m_beamGoldMaterial;
        Material m_beamWhiteMaterial;
        Material m_beamCurtainMaterial;
        Material m_beamLineMaterial;

        float m_attackFlashUntil;
        float m_attackFlashDuration = 0.30f;
        float m_attackFlashStrength = 0.55f;

        GUIStyle m_chargeStyle;
        Font m_uiFont;
        bool m_uiReady;

        public bool IsActive => m_state != State.Idle;
        public bool IsCharging => m_state == State.Charging;
        public float ChargeRemaining => m_state == State.Charging
            ? Mathf.Max(0.0f, m_chargeDuration - m_stateTime)
            : 0.0f;
        // ラボ表示用: 現在の状態名とフェーズ残り時間
        public string PhaseLabel
        {
            get
            {
                switch (m_state)
                {
                    case State.Charging: return "詠唱中";
                    case State.CutIn: return "カットイン中";
                    case State.Windup: return "斬撃準備";
                    case State.Recover: return "攻撃演出中";
                    default: return "待機";
                }
            }
        }
        public float PhaseRemaining
        {
            get
            {
                switch (m_state)
                {
                    case State.Charging: return ChargeRemaining;
                    case State.Windup: return Mathf.Max(0.0f, m_strikeDelay - m_stateTime);
                    case State.Recover: return Mathf.Max(0.0f, m_effectDuration - m_stateTime);
                    default: return 0.0f;
                }
            }
        }

        // ---- CPU がエクスカリバーを避けるための読み取り用(中平追加。動きには関係しない) ----
        // 発動したキャラクター(この人には当たらない)
        public DarumaCharacter Caster => m_character;
        // 攻撃の予定の線が出ていて、これから斬るか(詠唱中〜カットイン中)
        public bool IsThreatening => m_state == State.Charging || m_state == State.CutIn || m_state == State.Windup;
        // 攻撃判定の太さ(m)
        public float AttackWidth => m_attackWidth;
        // 攻撃の予定の線(詠唱中は今の向き、確定後は確定した向き)
        public void GetAttackLine(out Vector3 start, out Vector3 end)
        {
            Vector3 origin = m_state == State.Charging ? m_character.transform.position : m_attackOrigin;
            Vector3 direction = m_state == State.Charging ? HorizontalForward() : m_attackDirection;
            start = origin;
            end = origin + direction * m_resolvedLength;
        }

        // ---- CPU が詠唱を確定するため(CPU 用(中平)。人の操作は変わらない) ----
        // CPU から確定を頼まれたか(人の「任意の行動ボタン」の代わり。発動直後 m_anyButtonMinTime 秒は待つ)
        bool m_cpuConfirm;
        public void RequestConfirm()
        {
            if (m_state == State.Charging) m_cpuConfirm = true;
        }

        private void Awake()
        {
            m_character = GetComponent<DarumaCharacter>();
            m_gauge = GetComponent<SpecialGauge>();
        }

        private void Update()
        {
            if (m_character == null || m_gauge == null) return;

            if (m_beam != null) UpdateBeamEffect(Time.deltaTime);

            if (m_state == State.Idle)
            {
                // CPUのだるきんぐが、人間のキー入力で必殺技を出さないようにする(ほかのキャラと同じ)
                if (IsLocalHuman() && SpecialInput.WasPressed(m_character)) TryActivate();
                return;
            }

            if (m_state == State.Charging)
            {
                m_stateTime += Time.deltaTime;
                UpdateGuide();
                UpdateChargeEffect();

                // ネット対戦用(suehara): クライアントは自分では確定しない(ホストが確定した向きが届く。NetReceive)
                if (SpecialNet.IsClient) return;

                bool anyButton = m_stateTime >= m_anyButtonMinTime
                    && (SpecialInput.WasAnyActionPressed(m_character) || m_cpuConfirm);   // m_cpuConfirm:CPU 用(中平)
                if (anyButton || m_stateTime >= m_chargeDuration)
                    CompleteCharge();
                return;
            }

            if (m_state == State.CutIn && !DaruKingCutIn.IsPlaying)
            {
                // カットインのあと m_strikeDelay 秒待ってから斬る(その間は攻撃の線を出したまま。線から出れば助かる)
                m_state = State.Windup;
                m_stateTime = 0.0f;
            }

            if (m_state == State.Windup)
            {
                m_stateTime += Time.deltaTime;
                if (m_stateTime < m_strikeDelay) return;
                DestroyGuide();
                FireExcalibur();
                m_state = State.Recover;
                m_stateTime = 0.0f;
                return;
            }

            if (m_state == State.Recover)
            {
                m_stateTime += Time.deltaTime;
                if (m_stateTime >= m_effectDuration) EndSpecial();
            }
        }

        // 無敵の点滅で表示が消えないよう、必殺技中は表示固定＋レインボーにする
        private void LateUpdate()
        {
            if (m_state == State.Idle || m_character == null) return;
            if (!m_character.IsInvincible) return;

            foreach (var renderer in m_character.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer != null) renderer.enabled = true;
            }
            ApplyRainbow();
        }

        // ラボのボタンや CPU からも呼べる。発動できたら true(CPU の詠唱は時間で自動完了する)
        public bool TryActivate()
        {
            if (m_state != State.Idle) return false;
            if (m_character == null || m_gauge == null || !m_gauge.IsFull) return false;

            m_gauge.Consume();
            // ネット対戦用(suehara): クライアントでも詠唱の見た目(ガイド・光・虹色)を出す
            SpecialNet.Send(m_character, this, kNetBeginCharge);
            BeginCharge();

            if (m_logSpecial) Debug.Log("[だるきんぐ] エクスカリバー詠唱開始", this);
            return true;
        }

        // 詠唱を始める(ホストとクライアントで同じ)
        void BeginCharge()
        {
            m_state = State.Charging;
            m_stateTime = 0.0f;
            m_attackApplied = false;
            m_cpuConfirm = false;   // CPU 用(中平)

            // 方向入力での旋回だけ残し、並進移動と攻撃を止める
            m_previousMovementOnly = m_character.MovementOnly;
            m_previousMovementLocked = m_character.MovementLocked;
            m_movementFlagsStored = true;
            m_character.MovementOnly = true;
            m_character.MovementLocked = true;
            // 詠唱中は向き変えの速さに上限をつける(2026-11-13 中平)
            if (!m_turnLimitStored)
            {
                m_previousMaxTurn = m_character.MaxTurnDegreesPerSecond;
                m_turnLimitStored = true;
            }
            m_character.MaxTurnDegreesPerSecond = m_chargeTurnSpeed;

            // 詠唱・カットイン・斬るまでの待ち・攻撃エフェクト終了まで内部無敵
            float invincibleTime = m_chargeDuration + 1.4f + m_strikeDelay + m_effectDuration + m_invincibleExtra;
            m_character.SetInvincible(invincibleTime);
            BeginRainbow();

            m_resolvedLength = ResolveAttackLength(HorizontalForward());
            CreateGuide();
        }

        void CompleteCharge()
        {
            if (m_state != State.Charging || m_character == null) return;

            Vector3 direction = HorizontalForward();
            Vector3 origin = m_character.transform.position;
            float length = ResolveAttackLength(direction);
            // ネット対戦用(suehara): 確定した向き・位置・長さをクライアントへ送る(クライアントはこれでカットイン・聖剣を出す)
            SpecialNet.Send(m_character, this, kNetConfirm,
                new[] { direction.x, direction.z, origin.x, origin.y, origin.z, length });
            ApplyConfirm(direction, origin, length);
        }

        // 確定した向きでカットインを始める(終わったら Update で斬撃。ホストとクライアントで同じ)
        void ApplyConfirm(Vector3 direction, Vector3 origin, float length)
        {
            m_attackDirection = direction;
            m_attackOrigin = origin;
            m_resolvedLength = length;
            // 攻撃の線(ガイド)は確定した向きで斬るまで残す(2026-11-13 中平)。詠唱の光だけ消す
            DestroyChargeEffect();
            RestoreTurnLimit();

            m_state = State.CutIn;
            m_stateTime = 0.0f;
            UpdateGuide();

            GameObject subject = m_character.Stack != null && m_character.Stack.Head != null
                ? m_character.Stack.Head.gameObject
                : m_character.gameObject;
            // カットインの顔クローンにレインボーマテリアルが写らないよう、
            // いったん元のマテリアルへ戻してからカットインを生成する。
            EndRainbow();
            DaruKingCutIn.Show(m_specialName, subject);
            BeginRainbow();

            if (m_logSpecial)
                Debug.Log($"[だるきんぐ] エクスカリバー方向確定 {m_attackDirection}", this);
        }

        //========================================
        // ネット対戦用(suehara): クライアントで、ホストの詠唱・確定と同じ見た目を出す
        //========================================

        const int kNetBeginCharge = 0;
        const int kNetConfirm = 1;

        public void NetReceive(int ev, float[] v, TumikiBlock[] blocks)
        {
            if (ev == kNetBeginCharge)
            {
                if (m_state != State.Idle) return;
                BeginCharge();
                return;
            }
            if (ev == kNetConfirm && v.Length >= 6)
            {
                // 詠唱の知らせが届く前に確定が来たときも、そこから始める
                if (m_state == State.Idle) BeginCharge();
                if (m_state != State.Charging) return;
                ApplyConfirm(new Vector3(v[0], 0.0f, v[1]).normalized, new Vector3(v[2], v[3], v[4]), v[5]);
            }
        }

        Vector3 HorizontalForward()
        {
            Vector3 direction = m_character.transform.forward;
            direction.y = 0.0f;
            if (direction.sqrMagnitude < 0.0001f) direction = Vector3.forward;
            return direction.normalized;
        }

        bool IsLocalHuman()
        {
            if (DarumaMatch.Current == null) return true;
            foreach (var p in DarumaMatch.Current.Players)
            {
                if (p.Character == m_character) return !p.IsCpu;
            }
            return false;
        }

        //========================================
        // 詠唱中の攻撃予定方向ガイド
        //========================================

        void CreateGuide()
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "DaruKingExcaliburGuide";
            var collider = cube.GetComponent<Collider>();
            if (collider != null) Destroy(collider);

            m_guideMaterial = CreateEffectMaterial(new Color(1.0f, 0.82f, 0.30f, 0.30f));
            var renderer = cube.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                if (m_guideMaterial != null) renderer.sharedMaterial = m_guideMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }

            var lineObject = new GameObject("DaruKingExcaliburGuideLine");
            m_guideLine = lineObject.AddComponent<LineRenderer>();
            m_guideLine.positionCount = 2;
            m_guideLine.useWorldSpace = true;
            m_guideLine.widthMultiplier = 0.08f;
            m_guideLine.alignment = LineAlignment.View;
            m_guideLine.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            m_guideLine.receiveShadows = false;
            m_guideLineMaterial = CreateEffectMaterial(new Color(1.0f, 0.95f, 0.65f, 0.85f));
            if (m_guideLineMaterial != null) m_guideLine.sharedMaterial = m_guideLineMaterial;
            m_guideLine.startColor = new Color(1.0f, 0.95f, 0.65f, 0.85f);
            m_guideLine.endColor = new Color(1.0f, 0.95f, 0.65f, 0.85f);

            m_guide = cube;
            CreateChargeEffect();
            UpdateGuide();
        }

        void UpdateGuide()
        {
            if (m_guide == null || m_character == null) return;

            // 詠唱中は今の向き、確定後(カットイン〜斬るまで)は確定した向き
            bool charging = m_state == State.Charging;
            Vector3 direction = charging ? HorizontalForward() : m_attackDirection;
            Vector3 origin = charging ? m_character.transform.position : m_attackOrigin;
            if (charging) m_resolvedLength = ResolveAttackLength(direction);
            Vector3 center = origin + direction * (m_resolvedLength * 0.5f) + Vector3.up * 0.06f;
            m_guide.transform.position = center;
            m_guide.transform.rotation = Quaternion.LookRotation(direction, Vector3.up);
            m_guide.transform.localScale = new Vector3(m_attackWidth, 0.03f, m_resolvedLength);

            if (m_guideLine != null)
            {
                Vector3 start = origin + Vector3.up * 0.10f;
                Vector3 end = origin + direction * m_resolvedLength + Vector3.up * 0.10f;
                m_guideLine.SetPosition(0, start);
                m_guideLine.SetPosition(1, end);
            }
        }

        // ステージ範囲(StageArea)の端までを攻撃長にする。
        // StageArea.Clampを二分探索し、矩形ステージの外周までの距離を求める。
        float ResolveAttackLength(Vector3 direction)
        {
            if (!m_useStageLength) return m_attackLength;
            if (m_character == null) return m_attackLength;

            var match = DarumaMatch.Current;
            if (match == null || match.StageArea == null) return m_fallbackStageLength;

            Vector3 origin = m_character.transform.position;
            float low = 0.0f;
            float high = Mathf.Max(20.0f, m_fallbackStageLength);
            for (int i = 0; i < 22; i++)
            {
                float mid = (low + high) * 0.5f;
                Vector3 point = origin + direction * mid;
                Vector3 clamped = match.StageArea.Clamp(point, 0.0f);
                float dx = clamped.x - point.x;
                float dz = clamped.z - point.z;
                if (dx * dx + dz * dz < 0.0004f) low = mid;
                else high = mid;
            }
            return Mathf.Max(1.0f, low + m_stageOvershoot);
        }

        void CreateChargeEffect()
        {
            m_chargeEffect = new GameObject("DaruKingChargeGather");
            m_chargeMaterial = CreateEffectMaterial(new Color(1.0f, 0.82f, 0.28f, 0.88f));

            var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            orb.name = "ChargeOrb";
            var orbCollider = orb.GetComponent<Collider>();
            if (orbCollider != null) Destroy(orbCollider);
            orb.transform.SetParent(m_chargeEffect.transform, false);
            orb.transform.localScale = Vector3.one * 0.48f;
            var orbRenderer = orb.GetComponent<MeshRenderer>();
            if (orbRenderer != null)
            {
                if (m_chargeMaterial != null) orbRenderer.sharedMaterial = m_chargeMaterial;
                orbRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                orbRenderer.receiveShadows = false;
            }
            m_chargeOrb = orb.transform;

            for (int i = 0; i < 16; i++)
            {
                var spark = GameObject.CreatePrimitive(PrimitiveType.Cube);
                spark.name = $"ChargeSpark{i}";
                var collider = spark.GetComponent<Collider>();
                if (collider != null) Destroy(collider);
                spark.transform.SetParent(m_chargeEffect.transform, false);
                spark.transform.localScale = Vector3.one * 0.08f;
                var renderer = spark.GetComponent<MeshRenderer>();
                if (renderer != null)
                {
                    if (m_chargeMaterial != null) renderer.sharedMaterial = m_chargeMaterial;
                    renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                    renderer.receiveShadows = false;
                }

                m_chargeSparks.Add(new ChargeSpark
                {
                    Transform = spark.transform,
                    BaseAngle = i * Mathf.PI * 2.0f / 16.0f,
                    Phase = Random.Range(0.0f, 1.0f),
                    Speed = Random.Range(0.22f, 0.40f),
                    Size = Random.Range(0.06f, 0.15f),
                });
            }

            var lightObject = new GameObject("ChargeLight");
            lightObject.transform.SetParent(m_chargeEffect.transform, false);
            m_chargeLight = lightObject.AddComponent<Light>();
            m_chargeLight.type = LightType.Point;
            m_chargeLight.color = new Color(1.0f, 0.84f, 0.38f);
            m_chargeLight.intensity = 3.0f;
            m_chargeLight.range = 6.0f;
            m_chargeLight.shadows = LightShadows.None;
        }

        void UpdateChargeEffect()
        {
            if (m_chargeEffect == null || m_character == null) return;

            Vector3 center = m_character.transform.position
                + Vector3.up * 1.25f
                + HorizontalForward() * 0.55f;
            m_chargeEffect.transform.position = center;

            float intro = Mathf.SmoothStep(0.0f, 1.0f, Mathf.Clamp01(m_stateTime / 0.18f));
            m_chargeEffect.transform.localScale = Vector3.one * Mathf.Lerp(0.2f, 1.0f, intro);

            if (m_chargeOrb != null)
            {
                float pulse = 0.44f + 0.09f * Mathf.Sin(Time.time * 12.0f);
                m_chargeOrb.localScale = Vector3.one * pulse;
            }
            if (m_chargeLight != null)
                m_chargeLight.intensity = 2.4f + 1.2f * intro;

            for (int i = 0; i < m_chargeSparks.Count; i++)
            {
                var spark = m_chargeSparks[i];
                if (spark.Transform == null) continue;

                float cycle = Mathf.Repeat(Time.time * spark.Speed + spark.Phase, 1.0f);
                float angle = spark.BaseAngle + cycle * Mathf.PI * 3.0f;
                float radius = Mathf.Lerp(3.2f, 0.12f, cycle);
                spark.Transform.localPosition = new Vector3(
                    Mathf.Cos(angle) * radius,
                    Mathf.Sin(cycle * Mathf.PI) * 0.75f,
                    Mathf.Sin(angle) * radius * 0.38f);
                float scale = spark.Size * (1.0f - cycle * 0.75f) * intro;
                spark.Transform.localScale = Vector3.one * Mathf.Max(0.01f, scale);
                spark.Transform.rotation = Camera.main != null
                    ? Camera.main.transform.rotation
                    : Quaternion.identity;
            }
        }

        void DestroyChargeEffect()
        {
            if (m_chargeEffect != null) Destroy(m_chargeEffect);
            if (m_chargeMaterial != null) Destroy(m_chargeMaterial);
            m_chargeEffect = null;
            m_chargeMaterial = null;
            m_chargeOrb = null;
            m_chargeLight = null;
            m_chargeSparks.Clear();
        }

        void DestroyGuide()
        {
            DestroyChargeEffect();
            if (m_guide != null) Destroy(m_guide);
            if (m_guideMaterial != null) Destroy(m_guideMaterial);
            if (m_guideLine != null) Destroy(m_guideLine.gameObject);
            if (m_guideLineMaterial != null) Destroy(m_guideLineMaterial);
            m_guide = null;
            m_guideMaterial = null;
            m_guideLine = null;
            m_guideLineMaterial = null;
        }

        //========================================
        // カットイン後の直線攻撃
        //========================================

        void FireExcalibur()
        {
            if (m_attackApplied) return;
            m_attackApplied = true;

            m_attackFlashUntil = Time.unscaledTime + m_attackFlashDuration;
            m_attackFlashStrength = 0.55f;

            CreateBeam();
            // ネット対戦用(suehara): 倒すのはホストだけ(クライアントは見た目だけ)
            if (!SpecialNet.IsClient) ApplyExcaliburDamage();

            // あかだると同じ焦げシェーダーで、斬撃ラインの地面を焼く
            GroundScorch.SpawnLine(
                m_attackOrigin + Vector3.up * 0.02f,
                m_attackOrigin + m_attackDirection * m_resolvedLength + Vector3.up * 0.02f,
                m_attackWidth, 6.0f, 2.5f,
                new Color(0.055f, 0.04f, 0.03f),
                new Color(1.0f, 0.72f, 0.12f),
                0.55f);

            var camera = Camera.main;
            if (camera != null)
            {
                var shake = camera.GetComponent<CameraShake>();
                if (shake != null)
                    shake.Shake(new CameraShake.ShakeSettings(0.85f, 0.65f));
            }

            if (m_logSpecial)
                Debug.Log($"[だるきんぐ] エクスカリバー発射 長さ{m_resolvedLength:0.0}m 太さ{m_attackWidth:0.0}m", this);
        }

        void CreateBeam()
        {
            m_beam = new GameObject("DaruKingExcaliburSword");
            m_beam.transform.position = m_attackOrigin;
            m_beam.transform.rotation = Quaternion.LookRotation(m_attackDirection, Vector3.up);
            m_beam.layer = 0;
            m_beamElapsed = 0.0f;
            m_beam.transform.localScale = new Vector3(0.35f, 0.15f, 1.0f);

            m_beamGoldMaterial = CreateEffectMaterial(new Color(1.0f, 0.76f, 0.16f, 0.78f));
            m_beamWhiteMaterial = CreateEffectMaterial(new Color(1.0f, 1.0f, 0.92f, 0.95f));
            m_beamCurtainMaterial = CreateEffectMaterial(new Color(1.0f, 0.88f, 0.48f, 0.11f));
            m_beamLineMaterial = CreateEffectMaterial(new Color(1.0f, 1.0f, 0.90f, 0.95f));

            // 巨大な聖剣そのものを攻撃範囲いっぱいに投影する
            CreateBeamPart("Blade", new Vector3(0.0f, 0.72f, m_resolvedLength * 0.5f),
                new Vector3(m_attackWidth, 0.50f, m_resolvedLength), m_beamGoldMaterial);
            CreateBeamPart("BladeCore", new Vector3(0.0f, 0.78f, m_resolvedLength * 0.5f),
                new Vector3(m_attackWidth * 0.27f, 0.22f, m_resolvedLength * 0.98f), m_beamWhiteMaterial);
            CreateBeamPart("Guard", new Vector3(0.0f, 0.72f, -0.30f),
                new Vector3(m_attackWidth * 1.35f, 0.30f, 0.30f), m_beamGoldMaterial);
            CreateBeamPart("Grip", new Vector3(0.0f, 0.72f, -0.85f),
                new Vector3(0.18f, 0.18f, 0.80f), m_beamGoldMaterial);
            CreateBeamPart("Pommel", new Vector3(0.0f, 0.72f, -1.28f),
                new Vector3(0.34f, 0.34f, 0.34f), m_beamWhiteMaterial);

            // 聖剣から立ち上る光の幕と光柱
            CreateBeamPart("LightCurtain", new Vector3(0.0f, 1.90f, m_resolvedLength * 0.5f),
                new Vector3(m_attackWidth * 1.15f, 3.8f, m_resolvedLength), m_beamCurtainMaterial);
            for (int i = 0; i < 5; i++)
            {
                float z = m_resolvedLength * (i + 1) / 6.0f;
                CreateBeamPart($"LightPillar{i}", new Vector3(0.0f, 1.70f, z),
                    new Vector3(0.12f, 3.4f, 0.12f),
                    i % 2 == 0 ? m_beamWhiteMaterial : m_beamGoldMaterial);
            }

            CreateBeamEdgeLine("EdgeLeft", -m_attackWidth * 0.5f);
            CreateBeamEdgeLine("EdgeRight", m_attackWidth * 0.5f);
            CreateBeamEdgeLine("Center", 0.0f);

            GimmickShockwave.Create(m_attackOrigin + Vector3.up * 0.03f,
                new Color(1.0f, 0.82f, 0.30f, 0.95f), m_attackWidth * 2.0f, 0.5f);
            GimmickShockwave.Create(m_attackOrigin + m_attackDirection * m_resolvedLength + Vector3.up * 0.03f,
                new Color(1.0f, 1.0f, 0.85f, 0.9f), m_attackWidth * 2.4f, 0.6f);

            // 出現フレームでいきなり全開にならないよう、透明・縮小から始める
            SetBeamAlpha(0.0f);
        }

        void CreateBeamPart(string name, Vector3 localPosition, Vector3 localScale, Material material)
        {
            var cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = name;
            var collider = cube.GetComponent<Collider>();
            if (collider != null) Destroy(collider);
            cube.transform.SetParent(m_beam.transform, false);
            cube.transform.localPosition = localPosition;
            cube.transform.localScale = localScale;
            cube.layer = 0;

            var renderer = cube.GetComponent<MeshRenderer>();
            if (renderer != null)
            {
                if (material != null) renderer.sharedMaterial = material;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
            }
        }

        void CreateBeamEdgeLine(string name, float x)
        {
            var lineObject = new GameObject(name);
            lineObject.transform.SetParent(m_beam.transform, false);
            var line = lineObject.AddComponent<LineRenderer>();
            line.positionCount = 2;
            line.useWorldSpace = false;
            line.widthMultiplier = name == "Center" ? 0.14f : 0.075f;
            line.alignment = LineAlignment.View;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            if (m_beamLineMaterial != null) line.sharedMaterial = m_beamLineMaterial;
            line.startColor = new Color(1.0f, 1.0f, 0.90f, 0.95f);
            line.endColor = new Color(1.0f, 1.0f, 0.90f, 0.95f);
            line.SetPosition(0, new Vector3(x, 1.0f, 0.0f));
            line.SetPosition(1, new Vector3(x, 1.0f, m_resolvedLength));
        }

        void UpdateBeamEffect(float dt)
        {
            if (m_beam == null) return;

            m_beamElapsed += dt;
            float duration = Mathf.Max(0.2f, m_effectDuration);
            float fadeIn = Mathf.Clamp01(m_beamElapsed / 0.12f);
            float fadeOut = Mathf.Clamp01((duration - m_beamElapsed) / 0.32f);
            float alpha = Mathf.Min(fadeIn, fadeOut);
            SetBeamAlpha(alpha);

            float grow = Mathf.SmoothStep(0.0f, 1.0f, Mathf.Clamp01(m_beamElapsed / 0.16f));
            m_beam.transform.localScale = new Vector3(
                Mathf.Lerp(0.35f, 1.0f, grow),
                Mathf.Lerp(0.15f, 1.0f, grow),
                1.0f);

            if (m_beamElapsed >= duration) ClearBeam();
        }

        void SetBeamAlpha(float alpha)
        {
            SetMaterialAlpha(m_beamGoldMaterial, 0.78f * alpha);
            SetMaterialAlpha(m_beamWhiteMaterial, 0.95f * alpha);
            SetMaterialAlpha(m_beamCurtainMaterial, 0.11f * alpha);
            SetMaterialAlpha(m_beamLineMaterial, 0.95f * alpha);

            if (m_beam == null) return;
            foreach (var line in m_beam.GetComponentsInChildren<LineRenderer>())
            {
                if (line == null) continue;
                Color color = new Color(1.0f, 1.0f, 0.90f, 0.95f * alpha);
                line.startColor = color;
                line.endColor = color;
            }
        }

        void SetMaterialAlpha(Material material, float alpha)
        {
            if (material == null) return;
            if (material.HasProperty("_Color"))
            {
                Color color = material.GetColor("_Color");
                color.a = alpha;
                material.SetColor("_Color", color);
            }
            if (material.HasProperty("_BaseColor"))
            {
                Color color = material.GetColor("_BaseColor");
                color.a = alpha;
                material.SetColor("_BaseColor", color);
            }
        }

        void ApplyExcaliburDamage()
        {
            float halfWidth = m_attackWidth * 0.5f;

            foreach (var character in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
            {
                if (character == null || character == m_character) continue;
                if (character.IsInvincible) continue;
                if (DarumaMatch.AreFriends(m_character, character)) continue;   // チーム戦:味方には当たらない(中平)

                Vector3 delta = character.transform.position - m_attackOrigin;
                delta.y = 0.0f;
                float along = Vector3.Dot(delta, m_attackDirection);
                if (along < 0.0f || along > m_resolvedLength) continue;

                Vector3 closest = m_attackOrigin + m_attackDirection * along;
                Vector3 offset = character.transform.position - closest;
                offset.y = 0.0f;
                if (offset.sqrMagnitude > halfWidth * halfWidth) continue;

                character.Eliminate(EliminationCause.Other, Vector3.up, character.transform.position);
                // 出した人の撃墜として数える(Fujihara)
                if (character.IsEliminated && m_character != null) m_character.OnDealtDamage();
            }
        }

        Material CreateEffectMaterial(Color color)
        {
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Unlit/Color");
            if (shader == null) return null;

            var material = new Material(shader);
            if (material.HasProperty("_Color")) material.SetColor("_Color", color);
            if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", color);
            return material;
        }

        void EndSpecial()
        {
            m_state = State.Idle;
            m_stateTime = 0.0f;

            if (m_character != null)
            {
                m_character.SetInvincible(0.0f);
                if (m_movementFlagsStored)
                {
                    m_character.MovementOnly = m_previousMovementOnly;
                    m_character.MovementLocked = m_previousMovementLocked;
                }
            }
            m_movementFlagsStored = false;
            RestoreTurnLimit();
            EndRainbow();
        }

        // 詠唱中の向き変えの上限を元に戻す
        void RestoreTurnLimit()
        {
            if (!m_turnLimitStored) return;
            if (m_character != null) m_character.MaxTurnDegreesPerSecond = m_previousMaxTurn;
            m_turnLimitStored = false;
        }

        // きだる/いわだると同じ無敵レインボー
        void BeginRainbow()
        {
            if (m_rainbowActive || m_character == null) return;

            var all = m_character.GetComponentsInChildren<Renderer>(true);
            var list = new List<Renderer>();
            foreach (var renderer in all)
            {
                if (renderer is MeshRenderer || renderer is SkinnedMeshRenderer)
                    list.Add(renderer);
            }

            m_rainbowRenderers = list.ToArray();
            m_originalMaterials = new Material[m_rainbowRenderers.Length][];
            m_rainbowMaterials = new Material[m_rainbowRenderers.Length][];
            for (int i = 0; i < m_rainbowRenderers.Length; i++)
            {
                var originals = m_rainbowRenderers[i].sharedMaterials;
                m_originalMaterials[i] = originals;
                var copies = new Material[originals.Length];
                for (int j = 0; j < originals.Length; j++)
                {
                    if (originals[j] == null) continue;
                    copies[j] = new Material(originals[j]);
                    copies[j].EnableKeyword("_EMISSION");
                }
                m_rainbowMaterials[i] = copies;
                m_rainbowRenderers[i].sharedMaterials = copies;
            }

            m_rainbowActive = true;
            ApplyRainbow();
        }

        void ApplyRainbow()
        {
            if (!m_rainbowActive || m_rainbowMaterials == null) return;

            float hue = Mathf.Repeat(Time.time * m_rainbowSpeed, 1.0f);
            Color rainbow = Color.HSVToRGB(hue, 0.85f, 1.0f);
            Color emission = rainbow * Mathf.Max(1.0f, m_rainbowEmission);
            for (int i = 0; i < m_rainbowMaterials.Length; i++)
            {
                var materials = m_rainbowMaterials[i];
                if (materials == null) continue;
                for (int j = 0; j < materials.Length; j++)
                {
                    var material = materials[j];
                    if (material == null) continue;
                    if (material.HasProperty("_BaseColor")) material.SetColor("_BaseColor", rainbow);
                    if (material.HasProperty("_Color")) material.SetColor("_Color", rainbow);
                    if (material.HasProperty("_EmissionColor")) material.SetColor("_EmissionColor", emission);
                }
            }
        }

        void EndRainbow()
        {
            if (!m_rainbowActive) return;

            if (m_rainbowRenderers != null)
            {
                for (int i = 0; i < m_rainbowRenderers.Length; i++)
                {
                    if (m_rainbowMaterials != null && i < m_rainbowMaterials.Length && m_rainbowMaterials[i] != null)
                    {
                        foreach (var material in m_rainbowMaterials[i])
                        {
                            if (material != null) Destroy(material);
                        }
                    }
                    if (m_rainbowRenderers[i] == null) continue;
                    if (m_originalMaterials != null && m_originalMaterials[i] != null)
                        m_rainbowRenderers[i].sharedMaterials = m_originalMaterials[i];
                    m_rainbowRenderers[i].enabled = true;
                }
            }

            m_rainbowRenderers = null;
            m_originalMaterials = null;
            m_rainbowMaterials = null;
            m_rainbowActive = false;
        }

        void ClearBeam()
        {
            if (m_beam != null) Destroy(m_beam);
            if (m_beamGoldMaterial != null) Destroy(m_beamGoldMaterial);
            if (m_beamWhiteMaterial != null) Destroy(m_beamWhiteMaterial);
            if (m_beamCurtainMaterial != null) Destroy(m_beamCurtainMaterial);
            if (m_beamLineMaterial != null) Destroy(m_beamLineMaterial);
            m_beam = null;
            m_beamElapsed = 0.0f;
            m_beamGoldMaterial = null;
            m_beamWhiteMaterial = null;
            m_beamCurtainMaterial = null;
            m_beamLineMaterial = null;
        }

        private void OnDisable()
        {
            DestroyGuide();
            ClearBeam();
            EndSpecial();
        }

        private void OnDestroy()
        {
            DestroyGuide();
            ClearBeam();
            EndSpecial();
        }

        private void OnGUI()
        {
            SpecialGaugeHUD.Draw(m_gauge, m_character);

            // 発射フラッシュ
            float flashRemaining = m_attackFlashUntil - Time.unscaledTime;
            if (flashRemaining > 0.0f)
            {
                float alpha = Mathf.Clamp01(flashRemaining / Mathf.Max(0.01f, m_attackFlashDuration))
                    * m_attackFlashStrength;
                GUI.color = new Color(1.0f, 0.92f, 0.58f, alpha);
                GUI.DrawTexture(new Rect(0.0f, 0.0f, Screen.width, Screen.height),
                    Texture2D.whiteTexture);
                GUI.color = Color.white;
            }

            if (m_state != State.Charging) return;

            EnsureChargeStyles();
            float scale = Mathf.Max(0.5f, Screen.height / 1080.0f);
            Matrix4x4 oldMatrix = GUI.matrix;
            Color oldColor = GUI.color;
            GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity,
                new Vector3(scale, scale, 1.0f));

            float w = Screen.width / scale;
            float h = Screen.height / scale;
            float remaining = ChargeRemaining;
            float progress = Mathf.Clamp01(1.0f - remaining / Mathf.Max(0.01f, m_chargeDuration));

            var panel = new Rect(w * 0.5f - 240.0f, h - 245.0f, 480.0f, 74.0f);
            GUI.color = new Color(0.02f, 0.03f, 0.08f, 0.86f);
            GUI.DrawTexture(panel, Texture2D.whiteTexture);
            GUI.color = new Color(1.0f, 0.80f, 0.25f, 0.95f);
            GUI.DrawTexture(new Rect(panel.x, panel.y, panel.width, 2.0f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(panel.x, panel.y + panel.height - 2.0f, panel.width, 2.0f), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(panel.x, panel.y, 2.0f, panel.height), Texture2D.whiteTexture);
            GUI.DrawTexture(new Rect(panel.x + panel.width - 2.0f, panel.y, 2.0f, panel.height), Texture2D.whiteTexture);

            GUI.color = new Color(1.0f, 0.94f, 0.72f);
            GUI.Label(new Rect(panel.x + 12.0f, panel.y + 5.0f, panel.width - 24.0f, 30.0f),
                $"エクスカリバー  詠唱 {remaining:0.0}s", m_chargeStyle);

            var bar = new Rect(panel.x + 12.0f, panel.y + 42.0f, panel.width - 24.0f, 18.0f);
            GUI.color = new Color(0.0f, 0.0f, 0.0f, 0.8f);
            GUI.DrawTexture(bar, Texture2D.whiteTexture);
            GUI.color = new Color(1.0f, 0.78f, 0.22f);
            GUI.DrawTexture(new Rect(bar.x, bar.y, bar.width * progress, bar.height),
                Texture2D.whiteTexture);
            GUI.color = new Color(1.0f, 1.0f, 0.92f, 0.55f);
            GUI.DrawTexture(new Rect(bar.x + bar.width * progress - 2.0f, bar.y, 4.0f, bar.height),
                Texture2D.whiteTexture);

            GUI.matrix = oldMatrix;
            GUI.color = oldColor;
        }

        void EnsureChargeStyles()
        {
            if (m_uiReady) return;
            m_uiReady = true;
            m_uiFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Yu Gothic UI", "Yu Gothic", "Meiryo", "MS Gothic", "Noto Sans CJK JP" }, 24);
            if (m_uiFont == null) m_uiFont = GUI.skin.font;

            m_chargeStyle = new GUIStyle(GUI.skin.label);
            m_chargeStyle.font = m_uiFont;
            m_chargeStyle.fontSize = 22;
            m_chargeStyle.fontStyle = FontStyle.Bold;
            m_chargeStyle.alignment = TextAnchor.MiddleCenter;
            m_chargeStyle.normal.textColor = Color.white;
        }
    }
}
