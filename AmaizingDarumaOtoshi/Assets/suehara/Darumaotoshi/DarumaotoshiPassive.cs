using System.Collections.Generic;
using Nakahira;
using UnityEngine;

namespace Yurube
{
    // だるまおとしのパッシブ「2段抜き」(2026-12-11 suehara。CharacterData.levelPerk = LevelPerk.DoubleKnock)
    //  ・Lv2 から。だるまおとしが、ハンマーの直撃か、自分が飛ばした積み木(ハンマーで弾いた・抜いた段・股抜きショット・打ち返し)で
    //    敵の段を落とす(首だけなら脱落させる)たびに、スタックが1つたまる。相手はだれでもよい
    //  ・スタックが決まった数(LevelParams.perkDoubleKnockStacks。Lv2:4 / Lv3:3 / Lv4:3 / Lv5:2)になった一撃は「2段抜き」:
    //    すぐあとに、その相手の一番下の段をもう1段抜く(抜いた段も弾になって飛ぶ)。スタックは0に戻る
    //  ・8段以上積んでいる間(LevelParams.perkDoubleKnockAlwaysStacked)は、スタックに関係なく毎回2段抜き。丸がぜんぶオレンジに光る
    //  ・必殺技(だるま疾走)には関わらない: 必殺技の間の命中と、必殺技で抜いた段の弾の命中は数えない。
    //    2段目では「ハンマーが当たった」知らせを出さないので、必殺技ゲージも溜まらない
    //  ・スタックは頭の上(名札のさらに上)に丸で出す。やられて出直すと 0 に戻る
    // 動くのはホストだけ(DarumaLevel と同じ)。
    // ネット対戦のクライアントには、スタックの数と2段目を抜いた場所をホストから知らせて、丸と輪だけを出す(2026-12-29)
    [RequireComponent(typeof(DarumaCharacter))]
    public class DarumaotoshiPassive : MonoBehaviour, INetSpecial
    {
        [Tooltip("スタックの丸・2段抜きの輪の色")]
        [SerializeField] Color m_color = new Color(0.97f, 0.82f, 0.24f);
        [Tooltip("2段抜きをConsoleに出す(テスト用)")]
        [SerializeField] bool m_log = true;

        // 2段目を抜くまでの間(秒)。1段目の積み木と重ならず、「ダダン」と2回抜けて見えるように少しだけ遅らせる
        const float kSecondKnockDelay = 0.08f;
        // 2段抜きが出たとき、丸を光らせる時間(秒)
        const float kFlashTime = 0.45f;
        // 2段抜きの輪が広がる時間(秒)・大きさ(m)
        const float kRingTime = 0.3f;
        const float kRingRadius = 1.6f;
        const int kRingSegments = 32;
        // スタックの丸の置き場所: 名札(MatchDebugView の「1P」「CPU1」)の上の端と、丸との間(名札と同じ物差し。1920×1080 で 1 = 1px)
        //  名札は頭の上の点(積み木の上 0.6m)から 24 上が中心で、高さ 36 なので、上の端は 42 上
        const float kTagTop = 42.0f;
        const float kTagGap = 6.0f;
        // LevelHud の「LEVEL UP!」が跳ねている時間(秒)。そのあいだは文字が名札の上まで来るので、丸を出さない
        const float kLevelUpPopTime = 1.4f;

        struct PendingKnock
        {
            public DarumaCharacter victim;
            public Vector3 dir;
            public float time;
        }

        struct Ring
        {
            public LineRenderer line;
            public float age;
        }

        static Material s_lineMaterial;
        static Texture2D s_dot;

        DarumaCharacter m_character;
        DarumaotoshiSpecial m_special;
        int m_stacks;
        // 2段目を抜いている最中(その命中・手柄の知らせは数えない)
        bool m_applying;

        // 弾の「当たった」知らせは段を落とす前に出るので、すぐあとの「手柄」の知らせで、本当に段を落とせたかを確かめる
        DarumaCharacter m_pendingVictim;
        TumikiBlock m_pendingBlock;
        int m_pendingCount;
        int m_pendingFrame = -1;

        readonly List<PendingKnock> m_knocks = new List<PendingKnock>();
        readonly List<Ring> m_rings = new List<Ring>();
        float m_flashUntil;
        float m_levelUpTime = -10.0f;

        // テスト・表示用
        public int Stacks => m_stacks;
        public int StacksNeeded => NeededFor(Level());
        public int DoubleKnockCount { get; private set; }

        void Awake()
        {
            m_character = GetComponent<DarumaCharacter>();
            m_special = GetComponent<DarumaotoshiSpecial>();
        }

        void OnEnable()
        {
            DarumaHammer.Hit += OnHammerHit;
            TumikiBlock.Hit += OnBlockHit;
            if (m_character != null) m_character.DealtDamage += OnDealtDamage;
            DarumaLevel.LevelUp += OnLevelUp;
        }

        void OnDisable()
        {
            DarumaHammer.Hit -= OnHammerHit;
            TumikiBlock.Hit -= OnBlockHit;
            if (m_character != null) m_character.DealtDamage -= OnDealtDamage;
            DarumaLevel.LevelUp -= OnLevelUp;
            m_knocks.Clear();
            foreach (var r in m_rings) if (r.line != null) Destroy(r.line.gameObject);
            m_rings.Clear();
        }

        //========================================
        // レベル
        //========================================

        // スタックの丸を出す状態か(前のパッシブに戻していない・脱落していない。ネット対戦のクライアントでも出す)
        bool Visible => !DarumaLevel.LegacyPassives && m_character != null && !m_character.IsEliminated;
        // パッシブが動く状態か(ネット対戦のクライアントでは動かさない)
        bool Working => Visible && !SpecialNet.IsClient;
        bool UltActive => m_special != null && m_special.IsActive;

        // 今のレベル(2段抜きのパッシブを持っていない・試合にいないなら 0)
        int Level()
        {
            if (m_character == null) return 0;
            var match = DarumaMatch.Current;
            if (match != null)
            {
                foreach (var p in match.Players)
                {
                    if (p == null || p.Character != m_character) continue;
                    if (p.CharacterData == null || p.CharacterData.levelPerk != LevelPerk.DoubleKnock) return 0;
                    return DarumaLevel.LevelOf(p);
                }
                return 0;
            }
            return DarumaLevel.GetLabLevel(m_character);   // ラボ(登録されていなければ 1)
        }

        // 2段抜きに必要なスタックの数(Lv1 なら 0 = パッシブはまだ動かない)
        static int NeededFor(int level)
        {
            int n = level - 1;   // Lv2 で 1
            if (n <= 0) return 0;
            int[] table = LevelParams.Instance.perkDoubleKnockStacks;
            if (table == null || table.Length == 0) return 0;
            return Mathf.Max(1, table[Mathf.Clamp(n - 1, 0, table.Length - 1)]);
        }

        //========================================
        // 命中を数える
        //========================================

        // ハンマーの直撃(打ち返し・積み木への命中は除く)
        void OnHammerHit(HammerHitInfo info)
        {
            // 必殺技の突進の命中も同じ知らせで来る。突進の命中もスタックに数える(2026-12-23)
            if (m_applying || !Working) return;
            if (!ReferenceEquals(info.Owner, m_character)) return;
            if (!info.Damaged || info.ReturnCount > 0) return;
            if (!(info.Target is DarumaCharacter victim) || victim == m_character) return;
            if (UltActive) AddStack(victim, m_character.transform.forward, "必殺技の突進", true);
            else AddStack(victim, victim.transform.position - m_character.transform.position, "ハンマー");
        }

        // 自分が飛ばした積み木が、敵に当たった(まだ段は落ちていない。直後の OnDealtDamage で確かめる)
        void OnBlockHit(TumikiHitInfo info)
        {
            if (m_applying || !Working || UltActive) return;
            if (!info.IsHarmful || info.Block == null) return;
            if (!ReferenceEquals(info.Block.Owner, m_character)) return;
            if (!(info.Target is DarumaCharacter victim) || victim == m_character || victim.IsEliminated) return;
            if (victim.IsProjectileInvincible) return;   // 段を落とされた直後・無敵中は、弾では落ちない
            if (DarumaotoshiSpecial.IsUltBlock(info.Block)) return;   // 必殺技で抜いた段の弾は数えない
            m_pendingVictim = victim;
            m_pendingBlock = info.Block;
            m_pendingCount = victim.Stack != null ? victim.Stack.Count : 0;
            m_pendingFrame = Time.frameCount;
        }

        // 自分が段を落とした(ハンマー・弾・必殺技すべてで来る)。弾の命中の確認にだけ使う
        void OnDealtDamage(DarumaCharacter self)
        {
            var victim = m_pendingVictim;
            var block = m_pendingBlock;
            bool fresh = victim != null && m_pendingFrame == Time.frameCount;
            m_pendingVictim = null;
            m_pendingBlock = null;
            if (!fresh || m_applying || !Working || UltActive) return;
            bool damaged = victim.IsEliminated || (victim.Stack != null && victim.Stack.Count < m_pendingCount);
            if (!damaged) return;
            Vector3 dir = block != null && block.Direction.sqrMagnitude > 0.01f
                ? block.Direction
                : victim.transform.position - m_character.transform.position;
            AddStack(victim, dir, "弾");
        }

        // fromUlt: 必殺技の突進の命中。8段積みの「いつも2段抜き」は使わず、ふつうにスタックをためる
        // (突進は6秒で何十回も当たるので、毎回2段抜きにすると強すぎる)
        void AddStack(DarumaCharacter victim, Vector3 dir, string how, bool fromUlt = false)
        {
            var match = DarumaMatch.Current;
            if (match != null && match.IsFriendly(m_character, victim)) return;
            int level = Level();
            int need = NeededFor(level);
            if (need <= 0) return;

            if (AlwaysDouble && !fromUlt)
            {
                // たくさん積んでいる間は、スタックを使わずに毎回2段抜き(スタックはそのまま)
                ScheduleSecondKnock(victim, dir);
                if (m_log) Debug.Log($"[だるまおとし] Lv{level} 2段抜き（{m_character.Stack.Count}段積みでいつも。{how}で {victim.name}）", this);
                return;
            }

            m_stacks++;
            if (m_stacks < need)
            {
                SendStacks(false);
                return;
            }

            // たまりきった一撃: すぐあとに、この相手の段をもう1段抜く
            m_stacks = 0;
            m_flashUntil = Time.time + kFlashTime;
            SendStacks(true);
            ScheduleSecondKnock(victim, dir);
            if (m_log) Debug.Log($"[だるまおとし] Lv{level} 2段抜き発動（{how}で {victim.name} に{need}回目の命中）", this);
        }

        // 積んでいる段数が LevelParams.perkDoubleKnockAlwaysStacked 以上か(いつも2段抜きになる)
        bool AlwaysDouble
        {
            get
            {
                int threshold = LevelParams.Instance.perkDoubleKnockAlwaysStacked;
                if (threshold <= 0 || m_character.Stack == null) return false;
                // ネット対戦のクライアントは積み木を持っていないので、ホストから届いた段数で見る(ホスト・ローカルでは -1)
                int count = m_character.Stack.NetCount >= 0 ? m_character.Stack.NetCount : m_character.Stack.Count;
                return count >= threshold;
            }
        }

        //========================================
        // ネット対戦(2026-12-29): クライアントに丸と輪を出す
        //========================================

        const int kNetStacks = 0;   // スタックの数が変わった(v = 数, たまりきって光らせるなら 1)
        const int kNetKnock = 1;    // 2段目を抜いた(v = 場所)

        // ホスト: スタックの数をクライアントへ知らせる(通信していなければ何もしない)
        void SendStacks(bool flash) => SpecialNet.Send(m_character, this, kNetStacks, new[] { m_stacks, flash ? 1.0f : 0.0f });

        public void NetReceive(int ev, float[] v, TumikiBlock[] blocks)
        {
            if (ev == kNetStacks && v.Length >= 2)
            {
                m_stacks = Mathf.RoundToInt(v[0]);
                if (v[1] > 0.5f) m_flashUntil = Time.time + kFlashTime;
            }
            else if (ev == kNetKnock && v.Length >= 3) SpawnRing(new Vector3(v[0], v[1], v[2]));
        }

        void ScheduleSecondKnock(DarumaCharacter victim, Vector3 dir)
        {
            dir.y = 0.0f;
            if (dir.sqrMagnitude < 0.0001f) dir = m_character.transform.forward;
            m_knocks.Add(new PendingKnock { victim = victim, dir = dir.normalized, time = Time.time + kSecondKnockDelay });
        }

        //========================================
        // 2段目
        //========================================

        void Update()
        {
            for (int i = m_knocks.Count - 1; i >= 0; i--)
            {
                if (Time.time < m_knocks[i].time) continue;
                var k = m_knocks[i];
                m_knocks.RemoveAt(i);
                SecondKnock(k.victim, k.dir);
            }
            UpdateRings();
        }

        void SecondKnock(DarumaCharacter victim, Vector3 dir)
        {
            if (victim == null || victim.IsEliminated || m_character == null) return;
            // 首だけにした相手を2段目で脱落させない設定なら、首だけのときは出さない
            if (!LevelParams.Instance.perkDoubleKnockCanEliminate && (victim.Stack == null || victim.Stack.Count == 0)) return;

            float speed = m_character.Hammer != null && m_character.Hammer.Params != null ? m_character.Hammer.Params.SweepLaunchSpeed : 30.0f;
            m_applying = true;
            bool damaged = victim.KnockBottom(dir, speed, m_character, out _);
            // だれが崩したかを試合に知らせる(得点・撃墜の手柄)。必殺技ゲージは「ハンマーが当たった」知らせで溜まるので、ここでは溜まらない
            if (damaged) m_character.OnDealtDamage();
            m_applying = false;
            if (!damaged) return;

            DoubleKnockCount++;
            if (!victim.IsEliminated) victim.StartHitStop(0.06f, 0.1f, 0.15f);
            Vector3 at = victim.transform.position;
            SpawnRing(at);
            SpecialNet.Send(m_character, this, kNetKnock, new[] { at.x, at.y, at.z });   // ネット対戦のクライアントにも同じ輪を出す
            if (m_log) Debug.Log($"[だるまおとし] 2段目を抜いた: {victim.name}（残り {(victim.IsEliminated ? "脱落" : (victim.Stack != null ? victim.Stack.Count : 0) + "段")}）", this);
        }

        //========================================
        // 見た目
        //========================================

        // 2段目を抜いた所に、地面から広がる輪を出す
        void SpawnRing(Vector3 position)
        {
            if (s_lineMaterial == null)
            {
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) return;
                s_lineMaterial = new Material(shader);
            }
            var go = new GameObject("DarumaotoshiDoubleKnock");
            go.transform.position = position + Vector3.up * 0.3f;
            go.transform.rotation = Quaternion.Euler(90.0f, 0.0f, 0.0f);   // 地面に寝かせる(面の向き = Z)
            var line = go.AddComponent<LineRenderer>();
            line.sharedMaterial = s_lineMaterial;
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = kRingSegments;
            line.alignment = LineAlignment.TransformZ;
            line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            line.receiveShadows = false;
            m_rings.Add(new Ring { line = line, age = 0.0f });
            ApplyRing(line, 0.0f);
        }

        void UpdateRings()
        {
            for (int i = m_rings.Count - 1; i >= 0; i--)
            {
                var r = m_rings[i];
                r.age += Time.deltaTime;
                float t = r.age / kRingTime;
                if (r.line == null || t >= 1.0f)
                {
                    if (r.line != null) Destroy(r.line.gameObject);
                    m_rings.RemoveAt(i);
                    continue;
                }
                ApplyRing(r.line, t);
                m_rings[i] = r;
            }
        }

        void ApplyRing(LineRenderer line, float t)
        {
            float ease = 1.0f - (1.0f - t) * (1.0f - t);
            float radius = Mathf.Max(0.05f, kRingRadius * ease);
            for (int i = 0; i < kRingSegments; i++)
            {
                float a = 2.0f * Mathf.PI * i / kRingSegments;
                line.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, Mathf.Sin(a) * radius, 0.0f));
            }
            line.widthMultiplier = Mathf.Lerp(0.35f, 0.05f, t);
            Color c = m_color;
            c.a = 0.95f * (1.0f - t);
            line.startColor = c;
            line.endColor = c;
        }

        // 自分のレベルが上がった(「LEVEL UP!」が跳ねているあいだは丸を出さない)
        void OnLevelUp(MatchPlayer p, int level)
        {
            if (p != null && p.Character == m_character) m_levelUpTime = Time.unscaledTime;
        }

        // スタックの丸を、頭の上の名札(「1P」「CPU1」)のさらに上に並べる
        // (「Lv」の文字は名札の下で頭に重なるので、その下には置かない。Lv の表示と同じく、LevelParams の showLevel がオフなら出さない)
        // どれかのキャラの必殺技カットインが出ているか(イナイレ風のカットインは SpecialCutIn などの IsPlaying に入っている)
        static bool IsCutInPlaying()
        {
            return SpecialCutIn.IsPlaying || IwadaruCutIn.IsPlaying
                || HebidaruCutIn.IsPlaying || DaruKingCutIn.IsPlaying
                || AodaruCutIn.IsPlaying || MidaruCutIn.IsPlaying
                || KidaruCutIn.IsPlaying;
        }

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint) return;
            if (!Visible || LevelHud.Suppress || !LevelParams.Instance.showLevel) return;
            // OnGUI はどの画面よりも手前に描かれるので、必殺技のカットイン中は出さない(2026-12-23)
            if (IsCutInPlaying()) return;
            // ネット対戦のメニュー・ステージの抽選の画面の上にも重ならないようにする(ローカルではどちらも false)
            if (NetSessionMenu.IsOpen || NetStageLottery.IsPlaying) return;
            if (Time.unscaledTime - m_levelUpTime < kLevelUpPopTime) return;
            int need = NeededFor(Level());
            if (need <= 0) return;
            var cam = Camera.main;
            if (cam == null) return;

            // 名札・Lv の文字と同じ点(積み木の上 0.6m)から測る
            float height = m_character.Stack != null ? m_character.Stack.Height + 0.6f : 1.8f;
            Vector3 sp = cam.WorldToScreenPoint(m_character.transform.position + Vector3.up * height);
            if (sp.z <= 0.0f) return;

            if (s_dot == null) s_dot = MakeDot(32);
            // 名札と同じ物差し(CanvasScaler: 1920×1080、幅と高さの間を取る)
            float scale = Mathf.Sqrt(Screen.width / 1920.0f * (Screen.height / 1080.0f));
            float size = 15.0f * scale;
            float gap = 5.0f * scale;
            float outline = 2.5f * scale;
            float total = need * size + (need - 1) * gap;
            float x = sp.x - total * 0.5f;
            float y = Screen.height - sp.y - (kTagTop + kTagGap) * scale - size;
            bool flash = Time.time < m_flashUntil;
            bool always = AlwaysDouble;   // 8段積み以上: 丸がぜんぶオレンジに光る(いつも2段抜き)
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.time * 10.0f);

            Color old = GUI.color;
            for (int i = 0; i < need; i++)
            {
                var rect = new Rect(x + i * (size + gap), y, size, size);
                var back = new Rect(rect.x - outline, rect.y - outline, rect.width + outline * 2.0f, rect.height + outline * 2.0f);
                GUI.color = new Color(0.0f, 0.0f, 0.0f, 0.6f);
                GUI.DrawTexture(back, s_dot);

                Color c;
                if (flash) c = Color.white;
                else if (always) c = Color.Lerp(new Color(1.0f, 0.45f, 0.1f), new Color(1.0f, 0.75f, 0.3f), pulse);
                else if (i < m_stacks) c = m_color;
                else if (i == need - 1 && m_stacks == need - 1) c = new Color(m_color.r, m_color.g, m_color.b, 0.25f + 0.5f * pulse);   // あと1つ: 最後の丸が点滅
                else c = new Color(0.25f, 0.25f, 0.25f, 0.8f);
                GUI.color = c;
                GUI.DrawTexture(rect, s_dot);
            }
            GUI.color = old;
        }

        // ふちのなめらかな白い丸の画像
        static Texture2D MakeDot(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.filterMode = FilterMode.Bilinear;
            float r = size * 0.5f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), new Vector2(r, r));
                    float a = Mathf.Clamp01(r - d);
                    tex.SetPixel(x, y, new Color(1.0f, 1.0f, 1.0f, a));
                }
            }
            tex.Apply();
            return tex;
        }
    }
}
