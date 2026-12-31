using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

// 必殺技カットイン（イナイレ風）の共通部分。ちえだる（MidaruHeroCutIn）・だるげんき（KidaruHeroCutIn）が使う。
//  ・ゲームを止める／戻す（Nakahira.TimeStop）
//  ・遠くの舞台・専用カメラ・RenderTexture・舞台専用の光のにじみ（Bloom・Vignette）
//  ・試合中のキャラの複製（AkadaruHeroCutIn.Clone）と、背後に出す半透明の巨大なキャラ
//  ・画面：カメラの絵・集中線・上下の黒帯・左上の名札・技名（1文字ずつ効果音つき）・白いフラッシュ
// 各キャラのクラスは、舞台の中身（BuildScene）・動き（Animate）・カメラ（CameraAt）・背景の色（BackgroundAt）・
// 光る瞬間（FlashAt）・効果音のきっかけ（Events）だけを書く。
public abstract class HeroCutInBase : MonoBehaviour
{
    protected const int Layer = 30;
    protected const float LetterStart = 0.62f;

    // ---- 各キャラが決めるもの ----
    protected abstract float Total { get; }
    protected abstract float FreezeAt { get; }                 // 確認用（0 以上ならその時刻で止める）
    protected abstract void BuildScene(Transform visual);
    protected abstract void Animate(float age, float dt);
    protected abstract void CameraAt(float age, out Vector3 pos, out Vector3 look, out float fov, out float roll);
    protected abstract void BackgroundAt(float age, out Color baseCol, out Color raysCol, out float spin);
    protected abstract float FlashAt(float age);               // 画面全体の白い光（0〜1）
    protected abstract void Events(float age);
    protected virtual float SpeedLinesAt(float age) => 0.5f;
    protected abstract float[] ShortParts { get; }            // 短縮版（2回目以降）で見せる区間。{始まり, 終わり, 長さの比} の並び
    // 舞台を置く遠くの場所（ほかのカットインの舞台と重ならないように、キャラごとにずらす）
    protected abstract Vector3 StageOrigin { get; }
    protected virtual bool LettersWhiteAt(float age) => false;
    protected virtual void DrawOverlay(float age, float w, float h) { }   // 技名の下に描く（閃光など）

    // ---- 状態 ----
    protected bool m_active;
    protected float m_age, m_shake;
    protected string m_name = "", m_charaName = "";
    protected Color m_color = Color.white, m_core = Color.white;
    int m_lettersShown;
    bool m_nameSe;
    CutInShort m_short;      // 短縮版のときだけ入る（フル尺なら null）
    int m_part;              // 短縮版の、今の区間
    bool m_skipping;         // 飛ばした所のきっかけを、音を出さずに済ませている間

    protected GameObject m_stage;
    protected Camera m_camera;
    RenderTexture m_rt;
    protected Transform m_hero, m_heroPivot;
    protected float m_hammerLen = 1.4f;
    Transform m_bgBase, m_bgRays;
    Material m_bgBaseMat, m_bgRaysMat;
    protected AudioSource m_audio;
    AudioSource m_letterAudio;
    protected readonly List<Object> m_owned = new List<Object>();

    static AudioClip s_letterSe, s_nameSe;
    protected static AudioClip s_chargeSe, s_slashSe, s_whooshSe;

    // ---------------- 始める・終わる ----------------
    protected bool Begin(string specialName, Nakahira.DarumaCharacter character, string fallbackName, string fallbackChara, Color fallbackColor)
    {
        Transform visual = character.transform.Find("Visual");
        if (visual == null) return false;

        if (m_active) Cleanup();
        else Nakahira.TimeStop.Begin(this, 0f);

        m_active = true;
        m_age = 0f;
        m_short = CutInShort.Next(fallbackName) ? new CutInShort(ShortParts) : null;   // 2回目以降は短縮版
        m_part = 0;
        m_name = string.IsNullOrEmpty(specialName) ? fallbackName : specialName;
        m_charaName = AkadaruHeroCutIn.CharacterName(character, fallbackChara);
        m_lettersShown = 0;
        m_nameSe = false;
        m_shake = 0.5f;

        var player = MatchVfx.PlayerOf(character);
        m_color = player != null ? MatchVfx.ColorOf(player) : fallbackColor;
        m_core = Color.Lerp(m_color, Color.white, 0.6f);

        BuildStage(visual);
        BuildScene(visual);
        PlaySe(DaruKingHeroCutIn.Clip(null, ref s_whooshSe, DaruKingHeroCutIn.MakeWhoosh), 0.8f, 1.15f);
        return true;
    }

    protected void End()
    {
        if (!m_active) return;
        m_active = false;
        Cleanup();
        Nakahira.TimeStop.End(this);
    }

    void OnDisable() => End();

    protected virtual void Cleanup()
    {
        if (m_camera != null) m_camera.targetTexture = null;
        if (m_stage != null) Destroy(m_stage);
        foreach (var o in m_owned) if (o != null) Destroy(o);
        m_owned.Clear();
        if (m_rt != null) { m_rt.Release(); Destroy(m_rt); }
        m_stage = null; m_camera = null; m_rt = null;
        m_hero = m_heroPivot = null;
    }

    // ---------------- 舞台 ----------------
    void BuildStage(Transform visual)
    {
        m_stage = new GameObject(GetType().Name + "Stage");
        m_stage.transform.position = StageOrigin;

        m_rt = new RenderTexture(1920, 1080, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
        m_rt.Create();

        var camGo = new GameObject("CutInCamera");
        camGo.transform.SetParent(m_stage.transform, false);
        m_camera = camGo.AddComponent<Camera>();
        m_camera.clearFlags = CameraClearFlags.SolidColor;
        m_camera.backgroundColor = Color.black;
        m_camera.cullingMask = 1 << Layer;
        m_camera.nearClipPlane = 0.05f;
        m_camera.farClipPlane = 90f;
        m_camera.targetTexture = m_rt;
        var camData = m_camera.GetUniversalAdditionalCameraData();
        camData.renderPostProcessing = true;
        camData.volumeLayerMask = 1 << Layer;   // この舞台の光のにじみだけ
        camData.renderShadows = false;

        var volGo = new GameObject("CutInVolume") { layer = Layer };
        volGo.transform.SetParent(m_stage.transform, false);
        var volume = volGo.AddComponent<Volume>();
        volume.isGlobal = true;
        var profile = ScriptableObject.CreateInstance<VolumeProfile>();
        m_owned.Add(profile);
        var bloom = profile.Add<Bloom>(true);
        bloom.intensity.Override(1.5f);
        bloom.threshold.Override(0.9f);
        bloom.scatter.Override(0.7f);
        var vignette = profile.Add<Vignette>(true);
        vignette.intensity.Override(0.38f);
        vignette.color.Override(new Color(0.02f, 0.01f, 0.01f));
        volume.sharedProfile = profile;

        // 背景（カメラの子：縦グラデーション＋回る光線）
        m_bgBaseMat = VfxKit.Mat(DaruKingHeroCutIn.Gradient());
        m_bgBaseMat.renderQueue = 1000;
        m_owned.Add(m_bgBaseMat);
        m_bgBase = Quad("Bg", m_bgBaseMat, camGo.transform);
        m_bgRaysMat = VfxKit.AddMat(DaruKingHeroCutIn.Rays(), 1.4f);
        m_bgRaysMat.renderQueue = 1001;
        m_bgRaysMat.SetFloat("_ZTest", (float)CompareFunction.Always);
        m_owned.Add(m_bgRaysMat);
        m_bgRays = Quad("BgRays", m_bgRaysMat, camGo.transform);

        // 本人
        m_hero = AkadaruHeroCutIn.Clone(visual, "Hero", m_stage.transform);
        m_heroPivot = AkadaruHeroCutIn.FindChild(m_hero, "HammerPivot");
        m_hammerLen = HammerLength(m_heroPivot);

        if (m_audio == null)
        {
            m_audio = gameObject.AddComponent<AudioSource>();
            m_audio.playOnAwake = false;
            m_audio.spatialBlend = 0f;
            m_audio.ignoreListenerPause = true;
        }
        m_letterAudio = DaruKingHeroCutIn.LetterSource(gameObject, m_letterAudio);
    }

    static float HammerLength(Transform pivot)
    {
        if (pivot == null) return 1.4f;
        float tip = 0f;
        foreach (var mf in pivot.GetComponentsInChildren<MeshFilter>(true))
        {
            if (mf.sharedMesh == null) continue;
            var b = mf.sharedMesh.bounds;
            for (int i = 0; i < 8; i++)
            {
                var corner = b.center + Vector3.Scale(b.extents, new Vector3((i & 1) == 0 ? -1 : 1, (i & 2) == 0 ? -1 : 1, (i & 4) == 0 ? -1 : 1));
                tip = Mathf.Max(tip, pivot.InverseTransformPoint(mf.transform.TransformPoint(corner)).z);
            }
        }
        return tip > 0.3f ? tip : 1.4f;
    }

    // 半透明に光る複製（分身・背後の巨大なキャラ）。色は戻り値のマテリアルの color で変える
    protected Transform Ghost(Transform visual, string name, out Material mat, float intensity)
    {
        mat = VfxKit.AddMat(Texture2D.whiteTexture, intensity);
        m_owned.Add(mat);
        var t = AkadaruHeroCutIn.Clone(visual, name, m_stage.transform);
        foreach (var r in t.GetComponentsInChildren<Renderer>(true))
        {
            var mats = r.sharedMaterials;
            for (int i = 0; i < mats.Length; i++) mats[i] = mat;
            r.sharedMaterials = mats;
            var empty = new MaterialPropertyBlock();
            r.SetPropertyBlock(empty);
            for (int i = 0; i < mats.Length; i++) r.SetPropertyBlock(empty, i);
        }
        return t;
    }

    protected Transform Quad(string name, Material mat, Transform parent) => AkadaruHeroCutIn.MakeQuad(name, mat, parent).transform;

    // 板ごとに別のマテリアルの、光る板（SetBillboard や色の変更に使う）
    protected Transform GlowQuad(string name, Texture tex, float intensity)
    {
        var mat = VfxKit.AddMat(tex, intensity);
        m_owned.Add(mat);
        return Quad(name, mat, m_stage.transform);
    }

    protected LineRenderer Line(string name, Material mat, int points, bool world = true, Transform parent = null)
    {
        var go = new GameObject(name) { layer = Layer };
        go.transform.SetParent(parent != null ? parent : m_stage.transform, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.useWorldSpace = world;
        lr.positionCount = points;
        lr.alignment = LineAlignment.View;
        lr.textureMode = LineTextureMode.Stretch;
        lr.numCapVertices = 2;
        lr.shadowCastingMode = ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.enabled = false;
        return lr;
    }

    protected Material OwnedAdd(Texture tex, float intensity)
    {
        var m = VfxKit.AddMat(tex, intensity);
        m_owned.Add(m);
        return m;
    }

    protected void AddLight(Vector3 local, Color color, float intensity, float range)
    {
        var go = new GameObject("CutInLight");
        go.transform.SetParent(m_stage.transform, false);
        go.transform.localPosition = local;
        var l = go.AddComponent<Light>();
        l.type = LightType.Point;
        l.color = color;
        l.intensity = intensity;
        l.range = range;
        l.shadows = LightShadows.None;
    }

    protected ParticleSystem Particles(string name, bool additive, float grow, float gravity, float stretch, float intensity)
    {
        var ps = VfxKit.CreateSystem(name, m_stage.transform, additive, VfxKit.SoftDot, 1500, grow, gravity, true, stretch, intensity);
        ps.gameObject.layer = Layer;
        m_owned.Add(ps.GetComponent<ParticleSystemRenderer>().sharedMaterial);
        return ps;
    }

    protected Vector3 World(Vector3 local) => m_stage.transform.TransformPoint(local);
    protected static void SetColor(LineRenderer lr, Color c, float a) { c.a = Mathf.Clamp01(a); lr.startColor = c; lr.endColor = c; }
    protected static float Ease(float t) { t = Mathf.Clamp01(t); return 1f - (1f - t) * (1f - t) * (1f - t); }
    protected static float Spike(float age, float at, float len) => age >= at && age < at + len ? 1f - (age - at) / len : 0f;
    protected static Pose Blend(Pose a, Pose b, float t) => new Pose(Vector3.Lerp(a.position, b.position, t), Quaternion.Slerp(a.rotation, b.rotation, t));

    // 体の向き（顔をカメラへ向けた 180° に、ひねり・傾きを足す）
    protected static Quaternion BodyRot(float yaw, float leanX, float leanZ) => Quaternion.Euler(0f, 180f + yaw, 0f) * Quaternion.Euler(leanX, 0f, leanZ);

    protected void PlaySe(AudioClip clip, float volume, float pitch)
    {
        if (clip == null || m_audio == null || m_skipping) return;
        m_audio.pitch = pitch;
        m_audio.PlayOneShot(clip, volume * GameSettings.SeVolume);
    }

    // ---------------- 毎フレーム ----------------
    void Update()
    {
        if (!m_active) return;
        if (m_stage == null) { End(); return; }   // 途中でシーンが切り替わって、舞台が無くなった（時間を止めたままにしない）
        // 時間は1フレームずつ（最大 1/20 秒）進める。始めの準備で時間がかかっても、演出が飛ばないように
        bool frozen = FreezeAt >= 0f;
        float dt = frozen ? 1f / 60f : Mathf.Min(Time.unscaledDeltaTime, 0.05f);
        if (!frozen) m_age += dt;
        float raw = frozen ? FreezeAt : m_age;
        if (raw >= Duration) { End(); return; }
        float age = ToScene(raw);
        m_shake = Mathf.MoveTowards(m_shake, 0f, dt * 2.4f);

        if (m_short != null && m_short.PartAt(raw) != m_part) SkipTo(m_short.PartAt(raw));
        LetterEvents(raw);
        Events(age);
        Animate(age, dt);

        CameraAt(age, out var pos, out var look, out var fov, out var roll);
        var t = m_camera.transform;
        t.localPosition = pos;
        t.LookAt(World(look));
        t.Rotate(0f, 0f, roll, Space.Self);
        m_camera.fieldOfView = fov;
        float d = 60f;
        float h = 2f * d * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.4f;
        m_bgBase.localPosition = new Vector3(0f, 0f, d);
        m_bgBase.localRotation = Quaternion.identity;
        m_bgBase.localScale = new Vector3(h * 16f / 9f, h, 1f);
        m_bgRays.localPosition = new Vector3(0f, 0f, d - 1f);
        m_bgRays.localScale = new Vector3(h * 1.9f, h * 1.9f, 1f);

        BackgroundAt(age, out var baseCol, out var raysCol, out var spin);
        m_bgBaseMat.color = baseCol;
        m_bgRaysMat.color = raysCol;
        m_bgRays.localRotation = Quaternion.Euler(0f, 0f, age * spin);
    }

    // ---------------- 短縮版（2回目以降） ----------------
    float Duration => m_short != null ? m_short.Duration : Total;
    float ToScene(float raw) => m_short != null ? m_short.ToScene(raw) : raw;      // 流れた時間 → 元の演出の時刻
    float NameStart => m_short != null ? CutInShort.LetterStart : LetterStart;
    float NameInterval => m_short != null ? CutInShort.LetterInterval : Mathf.Max(0.03f, MatchVfxSettings.Current.cutInLetterInterval);

    // 次の区間へ飛ぶ：間のきっかけは、音と火花を出さずに済ませておく
    void SkipTo(int part)
    {
        m_part = part;
        float shake = m_shake;
        m_skipping = true;
        Events(m_short.PartFrom(part) - 0.001f);
        m_skipping = false;
        CutInShort.ClearParticles(m_stage);
        m_shake = Mathf.Max(shake, 0.4f);
    }

    // 技名を1文字ずつ（効果音つき）。そろったら「シャキーン」
    void LetterEvents(float age)
    {
        var s = MatchVfxSettings.Current;
        float interval = NameInterval;
        int want = Mathf.Clamp(Mathf.FloorToInt((age - NameStart) / interval) + 1, 0, m_name.Length);
        while (m_lettersShown < want)
        {
            m_lettersShown++;
            if (char.IsWhiteSpace(m_name[m_lettersShown - 1])) continue;
            DaruKingHeroCutIn.PlayLetter(m_letterAudio, DaruKingHeroCutIn.Clip(s.cutInLetterSe, ref s_letterSe, DaruKingHeroCutIn.MakeLetter));
            m_shake = Mathf.Max(m_shake, 0.2f);
        }
        if (!m_nameSe && m_lettersShown >= m_name.Length && age >= NameStart + interval * m_name.Length)
        {
            m_nameSe = true;
            PlaySe(DaruKingHeroCutIn.Clip(s.cutInNameSe, ref s_nameSe, DaruKingHeroCutIn.MakeName), 0.85f, 1f);
        }
    }

    // ---------------- 画面（2D） ----------------
    GUIStyle m_letterStyle, m_plateStyle;
    Font m_font;

    void OnGUI()
    {
        if (!m_active || Event.current.type != EventType.Repaint) return;
        float raw = FreezeAt >= 0f ? FreezeAt : m_age;
        if (raw >= Duration) return;
        float age = ToScene(raw);
        EnsureStyles();
        DaruKingHeroCutIn.RequestGlyphs(m_letterStyle, m_name, m_plateStyle, m_charaName);   // 文字が白く飛ばないように

        GUI.depth = -2000;
        var oldMatrix = GUI.matrix;
        var oldColor = GUI.color;
        float scale = Mathf.Max(0.4f, Screen.height / 1080f);
        GUI.matrix = Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(scale, scale, 1f));
        float w = Screen.width / scale, h = Screen.height / scale;

        // カメラの絵（揺れ）
        float sh = m_shake * m_shake * 30f;
        var shake = new Vector2(Mathf.Sin(age * 97f) * sh, Mathf.Cos(age * 131f) * sh);
        if (m_rt != null)
        {
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(-30f + shake.x, -20f + shake.y, w + 60f, h + 40f), m_rt, ScaleMode.ScaleAndCrop);
        }

        // 集中線
        GUI.color = new Color(1f, 1f, 1f, SpeedLinesAt(age));
        var jitter = Mathf.Floor(age * 24f);
        float ls = 1.45f + 0.05f * Mathf.Sin(jitter * 2.3f);
        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(jitter * 37f % 360f, new Vector2(w * 0.5f, h * 0.45f) * scale);
        GUI.DrawTexture(new Rect(w * 0.5f - w * ls * 0.5f, h * 0.45f - w * ls * 0.5f, w * ls, w * ls), VfxKit.SpeedLines);
        GUI.matrix = m0;

        // 上下の黒い帯
        float bar = Ease(Mathf.Clamp01(age / 0.18f)) * h * 0.085f;
        GUI.color = Color.black;
        GUI.DrawTexture(new Rect(0f, 0f, w, bar), Texture2D.whiteTexture);
        GUI.DrawTexture(new Rect(0f, h - bar, w, bar), Texture2D.whiteTexture);

        // 左上の名札
        float plateIn = Ease(Mathf.Clamp01((age - 0.08f) / 0.25f));
        if (plateIn > 0f)
        {
            float px = Mathf.Lerp(-420f, 40f, plateIn);
            var dark = Color.Lerp(m_color, Color.black, 0.85f);
            GUI.color = new Color(dark.r, dark.g, dark.b, 0.85f);
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 380f, 64f), Texture2D.whiteTexture);
            GUI.color = m_color;
            GUI.DrawTexture(new Rect(px - 20f, bar + 18f, 10f, 64f), Texture2D.whiteTexture);
            AkadaruHeroCutIn.DrawOutlined(new Rect(px + 6f, bar + 18f, 360f, 64f), m_charaName, m_plateStyle, Color.white, Color.Lerp(m_color, Color.black, 0.9f), 3f, 1f);
        }

        DrawOverlay(age, w, h);
        DrawName(raw, age, w, h);

        float flash = FlashAt(age);
        if (m_short != null) flash = Mathf.Max(flash, m_short.FlashAt(raw));
        if (flash > 0.001f)
        {
            var c = Color.Lerp(m_core, Color.white, 0.7f);
            GUI.color = new Color(c.r, c.g, c.b, Mathf.Clamp01(flash));
            GUI.DrawTexture(new Rect(0f, 0f, w, h), Texture2D.whiteTexture);
        }

        GUI.matrix = oldMatrix;
        GUI.color = oldColor;
    }

    void DrawName(float raw, float age, float w, float h)
    {
        if (m_name.Length == 0 || raw < NameStart) return;
        float interval = NameInterval;
        float scale = GUI.matrix.m00;

        float total = 0f;
        var widths = new float[m_name.Length];
        for (int i = 0; i < m_name.Length; i++)
        {
            widths[i] = m_letterStyle.CalcSize(new GUIContent(m_name[i].ToString())).x * 0.92f;
            total += widths[i];
        }
        float x = w * 0.5f - total * 0.5f;
        float baseY = h * 0.66f;
        float letterH = m_letterStyle.fontSize * 1.35f;

        DaruKingHeroCutIn.LetterColors(m_color, out Color fill, out Color top, out Color outer);
        if (LettersWhiteAt(age)) fill = top = Color.white;

        Matrix4x4 m0 = GUI.matrix;
        GUIUtility.RotateAroundPivot(-6f, new Vector2(w * 0.5f, baseY + letterH * 0.5f) * scale);
        for (int i = 0; i < m_name.Length; i++)
        {
            float e = raw - (NameStart + i * interval - DaruKingHeroCutIn.LetterLand);   // 音より少し早く出はじめ、音の瞬間に着地する
            if (e < 0f) break;
            float pop = DaruKingHeroCutIn.LetterPop(e, 2.5f);
            float alpha = Mathf.Clamp01(e / 0.025f);
            float jy = Mathf.Sin(i * 2.7f) * 12f;
            float rot = Mathf.Sin(i * 1.9f + 0.5f) * 6f;
            var center = new Vector2(x + widths[i] * 0.5f, baseY + letterH * 0.5f + jy);
            Matrix4x4 m1 = GUI.matrix;
            GUIUtility.ScaleAroundPivot(new Vector2(pop, pop), center * scale);
            GUIUtility.RotateAroundPivot(rot, center * scale);
            var rect = new Rect(center.x - widths[i], center.y - letterH * 0.5f, widths[i] * 2f, letterH);
            AkadaruHeroCutIn.DrawOutlined(rect, m_name[i].ToString(), m_letterStyle, fill, outer, 16f, alpha, Color.white, 8f, top);
            GUI.matrix = m1;
            x += widths[i];
        }
        GUI.matrix = m0;
    }

    void EnsureStyles()
    {
        var font = MatchVfxSettings.Current.cutInFont;
        if (m_letterStyle != null && m_font == font) return;
        m_font = font;
        m_letterStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 190, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false };
        m_plateStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleLeft, fontSize = 40, fontStyle = FontStyle.Bold, clipping = TextClipping.Overflow, wordWrap = false };
        if (font != null) { m_letterStyle.font = font; m_plateStyle.font = font; }
    }
}
