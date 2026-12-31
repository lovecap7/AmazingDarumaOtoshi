using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Yurube
{
    // 必殺技ゲージが満タンのキャラにまとわせるオーラ(2026-12-23 suehara)
    // ・ふだんは金色。積み木10段でレベルが最大(強化版を撃てる)のときは虹色に光る
    // ・足元で回る光の輪(2重。逆向きに回り、脈打つ)
    // ・体を包む淡い光の柱(カメラの方を向く板)
    // ・体のまわりから立ちのぼる炎のような粒と、上へ走る光の筋、ときどき火花
    // ・満タンになった瞬間・強化版を撃てるようになった瞬間に、足元から衝撃の輪が広がる
    // ・必殺技を撃つと(ゲージが減るので)消える
    // 全キャラ共通。シーンに置かなくても自動で動く。見た目だけ(ネット対戦のクライアントでも、届いたゲージと段数で出す)
    public class UltBoostAura : MonoBehaviour
    {
        static readonly Color kColor = new Color(1.0f, 0.55f, 0.08f);   // 金色(光らせると明るくなるので、濃いめのだいだい)
        static readonly Color kCore = new Color(1.0f, 0.96f, 0.75f);    // 芯の白っぽい金
        const float kScanInterval = 0.5f;   // キャラを探し直す間隔(秒)
        const float kFadeSpeed = 4.0f;      // 出る・消える速さ(1/秒)

        class Aura
        {
            public DarumaCharacter character;
            public Transform root;
            public Transform ringOuter, ringInner, pillar;
            public Material ringOuterMat, ringInnerMat, pillarMat;
            public SpecialGauge gauge;
            public float on;            // 0〜1(出ている度合い)
            public float rainbow;       // 0〜1(虹色の度合い)
            public bool was;            // 前のフレームでゲージが満タンだったか
            public bool wasBoosted;     // 前のフレームで強化版を撃てた(虹色)か
            public float flameAcc, streakAcc, sparkAcc;
            public float burstTime = -10.0f;
            public Transform burst;
            public Material burstMat;
        }

        readonly Dictionary<DarumaCharacter, Aura> m_auras = new Dictionary<DarumaCharacter, Aura>();
        readonly List<DarumaCharacter> m_dead = new List<DarumaCharacter>();
        float m_nextScan;
        ParticleSystem m_flames, m_streaks, m_sparks;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create()
        {
            var go = new GameObject("UltBoostAura");
            DontDestroyOnLoad(go);
            go.AddComponent<UltBoostAura>();
        }

        void Awake()
        {
            m_flames = VfxKit.CreateSystem("AuraFlames", transform, true, VfxKit.SoftDot, 600, 0.3f, -0.15f, false, 0f, 2.2f);
            m_streaks = VfxKit.CreateSystem("AuraStreaks", transform, true, VfxKit.SoftDot, 200, 0.6f, 0f, false, 0.05f, 2.6f);
            m_sparks = VfxKit.CreateSystem("AuraSparks", transform, true, VfxKit.SoftDot, 200, 0.2f, 0.6f, false, 0f, 3.0f);
        }

        void Update()
        {
            if (Time.unscaledTime >= m_nextScan)
            {
                m_nextScan = Time.unscaledTime + kScanInterval;
                foreach (var c in FindObjectsByType<DarumaCharacter>(FindObjectsInactive.Exclude))
                    if (c != null && !m_auras.ContainsKey(c)) m_auras.Add(c, Build(c));
            }

            float dt = Time.deltaTime;
            Camera cam = Camera.main;
            m_dead.Clear();
            foreach (var pair in m_auras)
            {
                // 消えたキャラ(脱落・シーン切り替えで Destroy 済み)は、あとでまとめて外す
                if (pair.Value.character == null) { m_dead.Add(pair.Key); continue; }
                UpdateAura(pair.Value, dt, cam);
            }
            foreach (var c in m_dead)
            {
                var a = m_auras[c];
                if (a.root != null) Destroy(a.root.gameObject);
                DestroyMaterials(a);
                m_auras.Remove(c);
            }
        }

        Aura Build(DarumaCharacter c)
        {
            var a = new Aura { character = c };
            a.root = new GameObject("Aura_" + c.name).transform;
            a.root.SetParent(transform, false);
            a.ringOuter = Quad("RingOuter", a.root, VfxKit.RingWide, 2.0f, out a.ringOuterMat);
            a.ringInner = Quad("RingInner", a.root, VfxKit.Ring, 2.4f, out a.ringInnerMat);
            a.pillar = Quad("Pillar", a.root, VfxKit.Pillar, 1.4f, out a.pillarMat);
            a.burst = Quad("Burst", a.root, VfxKit.ShockRing, 2.5f, out a.burstMat);
            a.root.gameObject.SetActive(false);
            return a;
        }

        static Transform Quad(string name, Transform parent, Texture tex, float intensity, out Material mat)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            mat = VfxKit.AddMat(tex, intensity);
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        static void DestroyMaterials(Aura a)
        {
            if (a.ringOuterMat != null) Destroy(a.ringOuterMat);
            if (a.ringInnerMat != null) Destroy(a.ringInnerMat);
            if (a.pillarMat != null) Destroy(a.pillarMat);
            if (a.burstMat != null) Destroy(a.burstMat);
        }

        void UpdateAura(Aura a, float dt, Camera cam)
        {
            DarumaCharacter c = a.character;
            if (a.gauge == null) a.gauge = c.GetComponent<SpecialGauge>();
            // 必殺技ゲージが満タン(発動中は除く)ならオーラ。さらに積み木10段でレベルが最大(強化版を撃てる)なら虹色
            bool ready = !c.IsEliminated && c.gameObject.activeInHierarchy && a.gauge != null && a.gauge.IsFull && !a.gauge.IsSpecialActive;
            bool boosted = ready && UltBoost.ShowsBoost(c);
            float step = Mathf.Max(dt, Time.unscaledDeltaTime) * kFadeSpeed;
            a.on = Mathf.MoveTowards(a.on, ready ? 1.0f : 0.0f, step);
            a.rainbow = Mathf.MoveTowards(a.rainbow, boosted ? 1.0f : 0.0f, step);
            if ((ready && !a.was) || (boosted && !a.wasBoosted)) a.burstTime = Time.time;   // 満タンになった瞬間・強化版を撃てるようになった瞬間
            a.was = ready;
            a.wasBoosted = boosted;

            float burstAge = Time.time - a.burstTime;
            bool bursting = burstAge >= 0.0f && burstAge < 0.6f;
            bool visible = a.on > 0.001f || bursting;
            if (a.root.gameObject.activeSelf != visible) a.root.gameObject.SetActive(visible);
            if (!visible) return;

            Vector3 feet = c.transform.position;
            float height = c.Stack != null ? c.Stack.Height : 1.0f;
            float t = Time.time;
            a.root.position = feet;

            // 足元の輪(外側は大きくゆっくり、内側は逆向きに速く。どちらも脈打つ)
            float pulse = 1.0f + 0.06f * Mathf.Sin(t * 6.0f);
            a.ringOuter.localPosition = Vector3.up * 0.04f;
            a.ringOuter.rotation = Quaternion.Euler(90.0f, t * 40.0f, 0.0f);
            a.ringOuter.localScale = Vector3.one * (2.6f * pulse * Mathf.Lerp(0.6f, 1.0f, a.on));
            a.ringOuterMat.SetColor("_Color", WithAlpha(Tint(a, kColor, t * 0.5f), 0.55f * a.on));
            a.ringInner.localPosition = Vector3.up * 0.05f;
            a.ringInner.rotation = Quaternion.Euler(90.0f, -t * 90.0f, 0.0f);
            a.ringInner.localScale = Vector3.one * (1.7f * (2.0f - pulse) * Mathf.Lerp(0.6f, 1.0f, a.on));
            a.ringInnerMat.SetColor("_Color", WithAlpha(Tint(a, kCore, t * 0.5f + 0.5f), 0.6f * a.on));

            // 体を包む光の柱(縦にだけ回して、カメラの方を向ける)
            float pillarHeight = height + 1.2f;
            a.pillar.localPosition = Vector3.up * (pillarHeight * 0.5f);
            Vector3 toCam = cam != null ? cam.transform.position - feet : Vector3.back;
            toCam.y = 0.0f;
            a.pillar.rotation = toCam.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(-toCam.normalized, Vector3.up) : Quaternion.identity;
            a.pillar.localScale = new Vector3(2.6f + 0.2f * Mathf.Sin(t * 9.0f), pillarHeight, 1.0f);
            a.pillarMat.SetColor("_Color", WithAlpha(Tint(a, kColor, t * 0.5f + 0.25f), (0.5f + 0.1f * Mathf.Sin(t * 5.0f)) * a.on));

            // 満タン・強化版を撃てるようになった瞬間の衝撃の輪
            if (bursting)
            {
                float u = burstAge / 0.6f;
                a.burst.gameObject.SetActive(true);
                a.burst.localPosition = Vector3.up * 0.06f;
                a.burst.rotation = Quaternion.Euler(90.0f, 0.0f, 0.0f);
                a.burst.localScale = Vector3.one * Mathf.Lerp(1.0f, 7.0f, 1.0f - (1.0f - u) * (1.0f - u));
                a.burstMat.SetColor("_Color", WithAlpha(Tint(a, kCore, t * 2.0f), 1.0f - u));
            }
            else if (a.burst.gameObject.activeSelf) a.burst.gameObject.SetActive(false);

            if (!ready || dt <= 0.0f) return;

            // 立ちのぼる炎のような粒(体のまわり、高さはばらばら)
            a.flameAcc += dt * 110.0f;
            while (a.flameAcc >= 1.0f)
            {
                a.flameAcc -= 1.0f;
                Vector3 dir = Around();
                Vector3 pos = feet + dir * Random.Range(0.45f, 0.8f) + Vector3.up * Random.Range(0.0f, height);
                VfxKit.Emit(m_flames, pos, Vector3.up * Random.Range(1.5f, 3.2f) + dir * 0.3f,
                    Random.Range(0.3f, 0.6f), Random.Range(0.45f, 0.8f), Particle(a, Random.value < 0.8f ? kColor : kCore));
            }
            // 上へ走る光の筋
            a.streakAcc += dt * 14.0f;
            while (a.streakAcc >= 1.0f)
            {
                a.streakAcc -= 1.0f;
                Vector3 dir = Around();
                Vector3 pos = feet + dir * Random.Range(0.5f, 0.7f) + Vector3.up * Random.Range(0.0f, height * 0.6f);
                VfxKit.Emit(m_streaks, pos, Vector3.up * Random.Range(7.0f, 11.0f), Random.Range(0.08f, 0.14f), Random.Range(0.25f, 0.4f), Particle(a, kCore));
            }
            // 足元から舞う火花
            a.sparkAcc += dt * 10.0f;
            while (a.sparkAcc >= 1.0f)
            {
                a.sparkAcc -= 1.0f;
                Vector3 dir = Around();
                VfxKit.Emit(m_sparks, feet + dir * Random.Range(0.6f, 1.2f) + Vector3.up * 0.1f,
                    Vector3.up * Random.Range(2.5f, 4.5f) + dir * Random.Range(0.5f, 1.5f), Random.Range(0.05f, 0.09f), Random.Range(0.4f, 0.7f), Particle(a, kColor));
            }
        }

        // 虹色の度合い(a.rainbow)に合わせて、金色から虹色(時間で色相が回る)へ寄せる。hue は 0〜1 の色相のずれ
        static Color Tint(Aura a, Color gold, float hue)
        {
            if (a.rainbow <= 0.0f) return gold;
            Color rainbow = Color.HSVToRGB(Mathf.Repeat(hue, 1.0f), 0.85f, 1.0f);
            return Color.Lerp(gold, rainbow, a.rainbow);
        }

        // 粒の色: 虹色のときは1粒ずつばらばらの色にする
        static Color Particle(Aura a, Color gold)
        {
            return a.rainbow > 0.5f ? Color.HSVToRGB(Random.value, 0.8f, 1.0f) : gold;
        }

        static Color WithAlpha(Color c, float alpha)
        {
            c.a = alpha;
            return c;
        }

        static Vector3 Around()
        {
            float a = Random.Range(0.0f, Mathf.PI * 2.0f);
            return new Vector3(Mathf.Cos(a), 0.0f, Mathf.Sin(a));
        }

        void OnDestroy()
        {
            foreach (var a in m_auras.Values) DestroyMaterials(a);
        }
    }
}
