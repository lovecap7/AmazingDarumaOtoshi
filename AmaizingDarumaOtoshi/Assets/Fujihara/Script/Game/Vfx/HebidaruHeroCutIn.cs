using UnityEngine;

// へびだるの必殺技「反転毒沼」のカットイン（イメージ：イナズマイレブン 英雄たちのヴィクトリーロードの必殺技）。
// ゆるべさんの HebidaruCutIn の差し替え口（HebidaruCutIn.Override）から呼ばれる。必殺技の動き・当たり判定は変えない。
//  ・技は「毒の沼を出して、入った相手の操作を反対にする」ので「毒が湧く → 大蛇が現れる → 叩きつけて世界がひっくり返る」
//  ・毒は紫と黄緑（闇の技）。名札・技名の色はプレイヤーの色
//  ・カット割り（約 3.5 秒）
//    A 0.00〜0.60 不敵　：低い位置から顔のアップ。へびだるが蛇のように体をくねらせ、ハンマーをくるりと回す
//    B 0.60〜1.70 毒沼　：まわりを回るカメラ。足元から毒の沼が広がり、泡がぶくぶく湧いて紫の霧が立つ
//    C 1.70〜2.60 大蛇　：下から見上げる。背後の沼から巨大な毒の大蛇が鎌首をもたげ、光る目でにらむ
//    D 2.60〜3.50 反転　：正面。ハンマーを沼に叩きつけて毒がはね、画面がぐるりと上下さかさまにひっくり返って、試合へ
public class HebidaruHeroCutIn : HeroCutInBase
{
    const float ShotB = 0.6f, ShotC = 1.7f, ShotD = 2.6f, SlamAt = 2.82f, FlipAt = 2.9f, TotalTime = 3.5f;
    const int Segments = 34;
    static readonly Color Poison = new Color(0.62f, 0.2f, 0.95f);
    static readonly Color Venom = new Color(0.65f, 1f, 0.25f);

    public static float DebugFreezeAt = -1f;
    static HebidaruHeroCutIn s_instance;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics() { s_instance = null; DebugFreezeAt = -1f; }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Hook()
    {
        Yurube.HebidaruCutIn.Override = TryShow;
        Yurube.HebidaruCutIn.OverridePlaying = () => s_instance != null && s_instance.m_active;
    }

    // subject は頭（または体）
    static bool TryShow(string specialName, GameObject subject)
    {
        if (!MatchVfxSettings.Current.hebidaruHeroCutIn || subject == null) return false;
        var caster = subject.GetComponentInParent<Nakahira.DarumaCharacter>();
        if (caster == null) return false;
        if (s_instance == null)
        {
            var go = new GameObject("HebidaruHeroCutIn");
            DontDestroyOnLoad(go);
            s_instance = go.AddComponent<HebidaruHeroCutIn>();
        }
        return s_instance.Begin(specialName, caster, "反転毒沼", "へびだる", Poison);
    }

    protected override float Total => TotalTime;
    protected override float FreezeAt => DebugFreezeAt;
    // 短縮版：不敵 → 沼に叩きつけてひっくり返る
    protected override float[] ShortParts => new[] { 0f, ShotB, 0.3f, ShotD, TotalTime, 0.95f };
    protected override Vector3 StageOrigin => new Vector3(20000f, 20000f, 21600f);

    // ---------------- 舞台の中身 ----------------
    Transform m_ground, m_swamp, m_swampGlow, m_splash;
    Material m_groundMat, m_swampMat, m_serpentMat;
    Transform[] m_body;
    Transform m_eyeL, m_eyeR;
    ParticleSystem m_bubbles, m_mist, m_drops;
    bool m_cutB, m_cutC, m_hissSe, m_cutD, m_slamDone, m_flipSe;

    protected override void BuildScene(Transform visual)
    {
        m_cutB = m_cutC = m_hissSe = m_cutD = m_slamDone = m_flipSe = false;

        AddLight(new Vector3(-1.5f, 2.4f, -2.5f), new Color(0.9f, 0.85f, 1f), 4f, 12f);
        AddLight(new Vector3(0.6f, 0.3f, -1f), Poison, 5f, 7f);

        m_groundMat = VfxKit.Mat(Texture2D.whiteTexture);
        m_owned.Add(m_groundMat);
        m_ground = Quad("Ground", m_groundMat, m_stage.transform);
        m_ground.localPosition = new Vector3(0f, -0.01f, 0f);
        m_ground.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m_ground.localScale = Vector3.one * 80f;

        // 毒の沼（暗い紫の円）と、その上の光
        m_swampMat = VfxKit.Mat(VfxKit.SoftDot);
        m_owned.Add(m_swampMat);
        m_swamp = Quad("Swamp", m_swampMat, m_stage.transform);
        m_swampGlow = GlowQuad("SwampGlow", VfxKit.Ring, 2.2f);
        m_splash = GlowQuad("Splash", VfxKit.Ring, 2.8f);

        // 巨大な毒の大蛇（光る玉をつなげた体）
        m_serpentMat = OwnedAdd(Texture2D.whiteTexture, 1.3f);
        m_body = new Transform[Segments];
        var sphere = Resources.GetBuiltinResource<Mesh>("Sphere.fbx");
        for (int i = 0; i < Segments; i++)
        {
            var go = new GameObject("Serpent" + i) { layer = Layer };
            go.transform.SetParent(m_stage.transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = sphere;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m_serpentMat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            go.SetActive(false);
            m_body[i] = go.transform;
        }
        m_eyeL = GlowQuad("SerpentEyeL", VfxKit.SoftDot, 3.5f);
        m_eyeR = GlowQuad("SerpentEyeR", VfxKit.SoftDot, 3.5f);

        m_bubbles = Particles("HebiBubbles", true, 0.6f, -0.2f, 0f, 2.2f);
        m_mist = Particles("HebiMist", false, 2.6f, -0.02f, 0f, 1f);
        m_drops = Particles("HebiDrops", true, 0.4f, 1.2f, 0.03f, 2.6f);
    }

    // ---------------- きっかけ ----------------
    protected override void Events(float age)
    {
        var s = MatchVfxSettings.Current;
        if (!m_cutB && age >= ShotB)
        {
            m_cutB = true;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInChargeSe, ref s_chargeSe, DaruKingHeroCutIn.MakeCharge), 0.6f, 0.6f);
        }
        if (!m_cutC && age >= ShotC) { m_cutC = true; m_shake = 0.6f; }
        // 大蛇が鎌首をもたげる：「シャーッ」
        if (!m_hissSe && age >= ShotC + 0.35f)
        {
            m_hissSe = true;
            m_shake = Mathf.Max(m_shake, 0.5f);
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 1.7f);
        }
        if (!m_cutD && age >= ShotD)
        {
            m_cutD = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.8f, 0.9f);
        }
        // 叩きつけて毒がはねる：「バシャァッ」
        if (!m_slamDone && age >= SlamAt)
        {
            m_slamDone = true;
            m_shake = 1f;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInSlashSe, ref s_slashSe, DaruKingHeroCutIn.MakeSlash), 1f, 0.75f);
            var at = World(new Vector3(0f, 0.1f, 0.4f));
            for (int i = 0; i < 160; i++)
            {
                var dir = new Vector3(Random.Range(-1f, 1f), Random.Range(0.6f, 2f), Random.Range(-1f, 1f));
                VfxKit.Emit(m_drops, at, dir * Random.Range(2f, 6f), Random.Range(0.05f, 0.14f), Random.Range(0.4f, 0.8f), Random.value < 0.6f ? Poison : Venom);
            }
        }
        // ひっくり返る：「ギュルン」
        if (!m_flipSe && age >= FlipAt && s.hebidaruFlipScreen)
        {
            m_flipSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 1f, 1.3f);
        }
    }

    // ---------------- 動き ----------------
    static readonly Pose ReadyPose = new Pose(new Vector3(0.6f, 0.55f, 0f), Quaternion.LookRotation(new Vector3(0.6f, 0.65f, 0.2f), Vector3.up));
    static readonly Pose RaisedPose = new Pose(new Vector3(0.12f, 0.95f, 0f), Quaternion.LookRotation(new Vector3(0.04f, 1f, -0.04f), Vector3.back));
    static readonly Pose DownPose = new Pose(new Vector3(0f, 0.45f, 0.35f), Quaternion.LookRotation(new Vector3(0f, -0.85f, 1f), Vector3.up));

    protected override void Animate(float age, float dt)
    {
        var camRot = m_camera.transform.rotation;
        Vector3 pos = Vector3.zero;
        float yaw = 0f, leanX = 0f, leanZ = 0f;
        Pose hammer = ReadyPose;

        if (age < ShotC)
        {
            // 蛇のように体をくねらせる（左右に傾きながら揺れる）
            float w = Mathf.Sin(age * 9f);
            leanZ = 14f * w;
            pos.x = 0.08f * Mathf.Sin(age * 9f - 0.6f);
            yaw = 12f * Mathf.Sin(age * 4.5f);
            // A ではハンマーをくるりと1回転、B では頭の上で回し続ける
            float spin = age < ShotB ? Ease(age / ShotB) * 360f : (age - ShotB) * 720f;
            var up = Quaternion.Euler(0f, spin, 0f);
            var dir = up * new Vector3(0.7f, age < ShotB ? 0.5f : 0.9f, 0.3f);
            hammer = new Pose(new Vector3(0f, 0.75f, 0f) + up * new Vector3(0.35f, 0f, 0f), Quaternion.LookRotation(dir, Vector3.up));
        }
        else if (age < ShotD)
        {
            // 大蛇と一緒に、ハンマーを高く掲げる
            float u = Ease(Mathf.Clamp01((age - ShotC) / 0.3f));
            hammer = Blend(ReadyPose, RaisedPose, u);
            leanX = -10f * u;
            leanZ = 6f * Mathf.Sin(age * 6f);
        }
        else
        {
            // 沼にハンマーを叩きつける
            float strike = Mathf.Clamp01((age - (SlamAt - 0.08f)) / 0.08f);
            hammer = Blend(RaisedPose, DownPose, strike);
            leanX = Mathf.Lerp(-12f, 16f, strike);
            if (age >= SlamAt)
            {
                float sq = 1f - Mathf.Clamp01((age - SlamAt) / 0.3f);
                m_hero.localScale = new Vector3(1f + 0.2f * sq, 1f - 0.22f * sq, 1f + 0.2f * sq);
            }
        }
        m_hero.localPosition = pos;
        m_hero.localRotation = BodyRot(yaw, leanX, leanZ);
        if (age < ShotD || age < SlamAt) m_hero.localScale = Vector3.one;
        if (m_heroPivot != null) { m_heroPivot.localPosition = hammer.position; m_heroPivot.localRotation = hammer.rotation; }

        AnimateSwamp(age, dt, camRot);
        AnimateSerpent(age, camRot);
    }

    void AnimateSwamp(float age, float dt, Quaternion camRot)
    {
        m_groundMat.color = new Color(0.07f, 0.05f, 0.09f);
        // 沼：B で足元から広がる
        float grow = Ease(Mathf.Clamp01((age - ShotB) / 0.7f));
        float size = Mathf.Max(0.01f, grow * 9f);
        m_swamp.localPosition = new Vector3(0f, 0.005f, 0f);
        m_swamp.localRotation = Quaternion.Euler(90f, 0f, 0f);
        m_swamp.localScale = Vector3.one * size;
        m_swampMat.color = new Color(0.25f, 0.05f, 0.35f, 0.95f);
        m_swampGlow.localPosition = new Vector3(0f, 0.02f, 0f);
        m_swampGlow.localRotation = Quaternion.Euler(90f, age * 30f, 0f);
        m_swampGlow.localScale = Vector3.one * size * 0.95f * (1f + 0.03f * Mathf.Sin(age * 10f));
        m_swampGlow.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(Venom.r, Venom.g, Venom.b, 0.6f * grow);

        // 叩きつけで、毒のはねる輪
        float e = (age - SlamAt) / 0.5f;
        bool on = e >= 0f && e < 1f;
        m_splash.gameObject.SetActive(on);
        if (on)
        {
            m_splash.localPosition = new Vector3(0f, 0.05f, 0.4f);
            m_splash.localRotation = Quaternion.Euler(90f, 0f, 0f);
            m_splash.localScale = Vector3.one * Mathf.Lerp(0.5f, 12f, Ease(e));
            m_splash.GetComponent<MeshRenderer>().sharedMaterial.color = new Color(Poison.r, Poison.g, Poison.b, 1f - e);
        }

        // 泡と霧
        if (dt > 0f && grow > 0f)
        {
            int n = Mathf.RoundToInt(dt * 90f * grow);
            for (int k = 0; k < n; k++)
            {
                var p = Random.insideUnitCircle * size * 0.45f;
                var at = World(new Vector3(p.x, 0.05f, p.y));
                VfxKit.Emit(m_bubbles, at, Vector3.up * Random.Range(0.6f, 2f), Random.Range(0.08f, 0.22f), Random.Range(0.3f, 0.7f), Random.value < 0.65f ? Poison : Venom);
                if (Random.value < 0.35f)
                    VfxKit.Emit(m_mist, at, Vector3.up * Random.Range(0.2f, 0.8f) + new Vector3(p.x, 0f, p.y) * 0.1f, Random.Range(0.8f, 1.6f), Random.Range(0.8f, 1.4f),
                        new Color(0.45f, 0.18f, 0.6f, 0.35f));
            }
        }
    }

    // 大蛇：背後の沼から S 字にうねって伸び上がり、頭がこちらをにらむ
    void AnimateSerpent(float age, Quaternion camRot)
    {
        float rise = Mathf.Clamp01((age - ShotC) / 0.55f);
        bool on = age >= ShotC && age < ShotD + 0.3f;
        float fade = age < ShotD ? 1f : 1f - Mathf.Clamp01((age - ShotD) / 0.3f);
        int shown = on ? Mathf.CeilToInt(Segments * Ease(rise)) : 0;
        Vector3 head = Vector3.zero;
        for (int i = 0; i < Segments; i++)
        {
            var seg = m_body[i];
            bool vis = i < shown;
            if (seg.gameObject.activeSelf != vis) seg.gameObject.SetActive(vis);
            if (!vis) continue;
            float t = (float)i / (Segments - 1);
            // 根元は沼の中（奥）、先へ行くほど高く手前へ。うねりは時間で流れる
            float sway = Mathf.Sin(t * 7f - age * 6f) * (1.8f * (1f - t * 0.6f));
            var p = new Vector3(sway + 1.2f, t * 6.2f * Ease(rise), 10f - t * 5f);
            seg.localPosition = p;
            float thick = Mathf.Lerp(1.6f, 0.9f, t) * (i == shown - 1 ? 2.3f : 1f);   // いちばん先は大きな頭
            seg.localScale = new Vector3(thick, thick * 1.1f, thick);
            if (i == shown - 1) head = p;
        }
        m_serpentMat.color = new Color(Poison.r * 0.8f, Poison.g * 0.6f, Poison.b, 0.3f * fade * (0.9f + 0.1f * Mathf.Sin(age * 15f)));

        // 光る目（頭のまわり、こちら向き）
        bool eyes = on && rise > 0.7f;
        m_eyeL.gameObject.SetActive(eyes);
        m_eyeR.gameObject.SetActive(eyes);
        if (eyes)
        {
            float glow = Mathf.Clamp01((rise - 0.7f) / 0.3f) * fade;
            AkadaruHeroCutIn.SetBillboard(m_eyeL, World(head + new Vector3(-0.55f, 0.3f, -1.1f)), camRot, 1.5f, new Color(Venom.r, Venom.g, Venom.b, glow));
            AkadaruHeroCutIn.SetBillboard(m_eyeR, World(head + new Vector3(0.55f, 0.3f, -1.1f)), camRot, 1.5f, new Color(Venom.r, Venom.g, Venom.b, glow));
        }
    }

    // ---------------- カメラ ----------------
    protected override void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll)
    {
        roll = 0f;
        if (age < ShotB)
        {
            float u = age / ShotB;
            pos = Vector3.Lerp(new Vector3(-0.8f, 0.3f, -2.6f), new Vector3(-0.5f, 0.35f, -2.1f), Ease(u));
            look = new Vector3(0f, 0.6f, 0f);
            fov = 46f;
            roll = -6f * Mathf.Sin(age * 4.5f);
        }
        else if (age < ShotC)
        {
            float u = (age - ShotB) / (ShotC - ShotB);
            float ang = Mathf.Lerp(40f, -40f, u) * Mathf.Deg2Rad;
            float r = Mathf.Lerp(5.2f, 4.2f, u);
            pos = new Vector3(Mathf.Sin(ang) * r, Mathf.Lerp(2.2f, 1.4f, u), -Mathf.Cos(ang) * r);
            look = new Vector3(0f, 0.4f, 0f);
            fov = 52f;
            roll = 6f;
        }
        else if (age < ShotD)
        {
            // 下から見上げる：手前にへびだる、奥に大蛇
            float u = (age - ShotC) / (ShotD - ShotC);
            pos = Vector3.Lerp(new Vector3(-1.2f, 0.25f, -3.4f), new Vector3(-1f, 0.3f, -3f), u);
            look = new Vector3(0.4f, 2.6f, 4f);
            fov = 64f;
            roll = -4f;
        }
        else
        {
            float u = Mathf.Clamp01((age - ShotD) / (TotalTime - ShotD));
            pos = Vector3.Lerp(new Vector3(0f, 1f, -4.4f), new Vector3(0f, 0.9f, -3.6f), Ease(u));
            look = new Vector3(0f, 0.45f, 0f);
            fov = 52f;
            // 反転：画面がぐるりと上下さかさまにひっくり返る
            if (MatchVfxSettings.Current.hebidaruFlipScreen)
            {
                float f = Mathf.Clamp01((age - FlipAt) / 0.22f);
                roll = 180f * f * f * (3f - 2f * f);
            }
        }
    }

    protected override void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin)
    {
        var deep = new Color(0.1f, 0.03f, 0.14f);
        if (age < ShotB) { baseCol = deep; raysCol = new Color(Poison.r, Poison.g, Poison.b, 0.25f); spin = -30f; }
        else if (age < ShotC)
        {
            float u = Mathf.Clamp01((age - ShotB) / (ShotC - ShotB));
            baseCol = Color.Lerp(deep, new Color(0.18f, 0.04f, 0.22f), u);
            raysCol = new Color(Venom.r, Venom.g, Venom.b, 0.12f + 0.2f * u);
            spin = 40f + 40f * u;
        }
        else if (age < ShotD) { baseCol = new Color(0.05f, 0.08f, 0.04f); raysCol = new Color(Poison.r, Poison.g, Poison.b, 0.45f); spin = -20f; }
        else
        {
            float flash = Mathf.Clamp01(1f - Mathf.Abs(age - SlamAt) / 0.18f);
            baseCol = Color.Lerp(deep, Venom, flash * 0.6f);
            raysCol = new Color(Venom.r, Venom.g, Venom.b, 0.35f + 0.4f * flash);
            spin = 160f;
        }
    }

    protected override float FlashAt(float age)
    {
        float flash = Mathf.Max(Spike(age, 0f, 0.12f), Mathf.Max(Spike(age, ShotB, 0.08f), Mathf.Max(Spike(age, ShotC, 0.1f), Spike(age, ShotD, 0.08f))));
        flash = Mathf.Max(flash, 0.55f * Spike(age, SlamAt, 0.18f));
        float outro = Mathf.Clamp01((age - (TotalTime - 0.2f)) / 0.12f) * (1f - Mathf.Clamp01((age - (TotalTime - 0.06f)) / 0.06f));
        return Mathf.Max(flash, outro);
    }

    protected override float SpeedLinesAt(float age) => age < ShotB ? 0.45f : age < ShotC ? 0.3f : 0.65f;
    protected override bool LettersWhiteAt(float age) => age >= SlamAt && age < SlamAt + 0.12f;
}
