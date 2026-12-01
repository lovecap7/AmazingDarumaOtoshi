using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.TextCore;

namespace Yurube.Story
{
    // 操作ボタン表示で扱う Xbox コントローラー準拠のグリフ種別。
    public enum StoryButtonGlyph
    {
        None = 0,
        A,
        B,
        X,
        Y,
        LB,
        RB,
        LT,
        RT,
        LStick,
        RStick,
        DPad,
        DPadUpDown,
        Start,
        Select,
    }

    // 外部スプライト差し替え用の1件分。Inspector や初期化コードから登録できる。
    [Serializable]
    public struct StoryButtonGlyphOverride
    {
        public StoryButtonGlyph glyph;
        public Sprite sprite;
    }

    // 文章内の `{btn:アクション名}` を現在の入力デバイス・バインディングに応じて
    // Xbox コントローラーのインラインアイコン（TMP <sprite>）またはキーボード表示へ置換する共通部品。
    // ・外部画像アセットには依存せず、実行時に RGBA32 アトラスと TMP_SpriteAsset を生成する。
    // ・グリフ定義は下記の 1 テーブルに集約しており、後から Sprite に差し替え可能。
    // ・デバイス着脱・バインディング変更を監視し、使用中のテキスト表示を自動更新する。
    public static class StoryButtonPrompt
    {
        // ============================================================
        // 1. グリフ定義テーブル（1か所に集約。後からスプライトへ差し替え可）
        // ============================================================

        enum GlyphShape
        {
            CircleLetter,
            PlateText,
            Stick,
            DPadAll,
            DPadVertical,
            MenuLines,
            ViewBoxes,
        }

        sealed class GlyphSpec
        {
            public readonly StoryButtonGlyph Glyph;
            public readonly string SpriteName;
            public readonly string TextFallback;
            public readonly GlyphShape Shape;
            public readonly string Label;
            public readonly Color32 FillColor;
            public readonly Color32 RimColor;
            public readonly Color32 TextColor;
            public readonly bool Wide;
            public readonly int AtlasX;
            public readonly int AtlasY;
            public readonly int CellW;
            public readonly int CellH;

            public GlyphSpec(
                StoryButtonGlyph glyph,
                string spriteName,
                string textFallback,
                GlyphShape shape,
                string label,
                Color32 fillColor,
                Color32 rimColor,
                Color32 textColor,
                bool wide,
                int atlasX,
                int atlasY,
                int cellW,
                int cellH)
            {
                Glyph = glyph;
                SpriteName = spriteName;
                TextFallback = textFallback;
                Shape = shape;
                Label = label;
                FillColor = fillColor;
                RimColor = rimColor;
                TextColor = textColor;
                Wide = wide;
                AtlasX = atlasX;
                AtlasY = atlasY;
                CellW = cellW;
                CellH = cellH;
            }
        }

        const int AtlasWidth = 1024;
        const int AtlasHeight = 512;

        static readonly Color32 OutlineDark = new Color32(20, 22, 27, 255);
        static readonly Color32 PlateFill = new Color32(44, 49, 58, 255);
        static readonly Color32 PlateRim = new Color32(214, 222, 232, 255);
        static readonly Color32 StickFill = new Color32(58, 64, 76, 255);
        static readonly Color32 StickRim = new Color32(196, 204, 216, 255);
        static readonly Color32 WhiteText = new Color32(250, 252, 255, 255);
        static readonly Color32 YellowText = new Color32(255, 248, 220, 255);

        // グリフ定義の単一ソース。スプライト画像に差し替える場合は SetSpriteOverride(s) を使う。
        static readonly GlyphSpec[] s_glyphSpecs =
        {
            // 行0: フェイスボタン (Xbox: A=緑, B=赤, X=青, Y=黄) + スタート/セレクト
            new GlyphSpec(StoryButtonGlyph.A,      "xbox_a",      "[A]",      GlyphShape.CircleLetter, "A",  new Color32(54, 180, 72, 255),  new Color32(138, 234, 152, 255), WhiteText,  false,   0, 384, 128, 128),
            new GlyphSpec(StoryButtonGlyph.B,      "xbox_b",      "[B]",      GlyphShape.CircleLetter, "B",  new Color32(222, 62, 54, 255),  new Color32(255, 148, 140, 255), WhiteText,  false, 128, 384, 128, 128),
            new GlyphSpec(StoryButtonGlyph.X,      "xbox_x",      "[X]",      GlyphShape.CircleLetter, "X",  new Color32(44, 122, 232, 255), new Color32(136, 190, 255, 255), WhiteText,  false, 256, 384, 128, 128),
            new GlyphSpec(StoryButtonGlyph.Y,      "xbox_y",      "[Y]",      GlyphShape.CircleLetter, "Y",  new Color32(236, 174, 18, 255), new Color32(255, 224, 118, 255), YellowText, false, 384, 384, 128, 128),
            new GlyphSpec(StoryButtonGlyph.Start,  "xbox_start",  "[MENU]",   GlyphShape.MenuLines,    "",   PlateFill,                      PlateRim,                      WhiteText,  false, 512, 384, 128, 128),
            new GlyphSpec(StoryButtonGlyph.Select, "xbox_select", "[VIEW]",   GlyphShape.ViewBoxes,    "",   PlateFill,                      PlateRim,                      WhiteText,  false, 640, 384, 128, 128),

            // 行1: バンパー / トリガー (角丸の小プレート + 文字)
            new GlyphSpec(StoryButtonGlyph.LB,     "xbox_lb",     "[LB]",     GlyphShape.PlateText,    "LB", PlateFill,                      PlateRim,                      WhiteText,  true,    0, 256, 176, 128),
            new GlyphSpec(StoryButtonGlyph.RB,     "xbox_rb",     "[RB]",     GlyphShape.PlateText,    "RB", PlateFill,                      PlateRim,                      WhiteText,  true,  176, 256, 176, 128),
            new GlyphSpec(StoryButtonGlyph.LT,     "xbox_lt",     "[LT]",     GlyphShape.PlateText,    "LT", new Color32(36, 42, 52, 255),   PlateRim,                      WhiteText,  true,  352, 256, 176, 128),
            new GlyphSpec(StoryButtonGlyph.RT,     "xbox_rt",     "[RT]",     GlyphShape.PlateText,    "RT", new Color32(36, 42, 52, 255),   PlateRim,                      WhiteText,  true,  528, 256, 176, 128),

            // 行2: スティック (丸 + L/R) + 十字キー
            new GlyphSpec(StoryButtonGlyph.LStick,     "xbox_lstick",     "[Lスティック]", GlyphShape.Stick,        "L", StickFill, StickRim, WhiteText, false,   0, 128, 128, 128),
            new GlyphSpec(StoryButtonGlyph.RStick,     "xbox_rstick",     "[Rスティック]", GlyphShape.Stick,        "R", StickFill, StickRim, WhiteText, false, 128, 128, 128, 128),
            new GlyphSpec(StoryButtonGlyph.DPad,       "xbox_dpad",       "[十字キー]",    GlyphShape.DPadAll,      "",  PlateFill, PlateRim, WhiteText, false, 256, 128, 128, 128),
            new GlyphSpec(StoryButtonGlyph.DPadUpDown, "xbox_dpad_ud",    "[↑↓]",          GlyphShape.DPadVertical, "",  PlateFill, PlateRim, WhiteText, false, 384, 128, 128, 128),
        };

        static readonly Dictionary<StoryButtonGlyph, GlyphSpec> s_specMap = BuildSpecMap();
        static readonly Dictionary<StoryButtonGlyph, Sprite> s_spriteOverrides = new Dictionary<StoryButtonGlyph, Sprite>();
        static readonly Dictionary<string, string> s_keyboardLabelOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        static TMP_SpriteAsset s_spriteAsset;
        static Texture2D s_atlasTex;
        static Material s_spriteMat;
        static bool s_atlasDirty = true;

        // ============================================================
        // 2. デバイス・バインディング監視
        // ============================================================

        static readonly Regex s_tokenRegex = new Regex(@"\{btn:([^{}\s]+)\}", RegexOptions.Compiled);
        static bool s_subscribed;
        static int s_version = 1;
        static bool s_lastHasGamepad;
        static bool s_lastMatchKeyboard;
        static float s_nextPollTime;
        static UnityEngine.Object s_cachedMatchSource;

        public static event Action Changed;

        public static int Version
        {
            get
            {
                EnsureSubscribed();
                PollDeviceOrPlayerState();
                return s_version;
            }
        }

        public static TMP_SpriteAsset SpriteAsset
        {
            get
            {
                EnsureSpriteAsset();
                return s_spriteAsset;
            }
        }

        // 後からスプライト画像へ差し替えるための公開 API（1か所のグリフ定義に反映される）
        public static void SetSpriteOverride(StoryButtonGlyph glyph, Sprite sprite)
        {
            if (glyph == StoryButtonGlyph.None) return;
            if (sprite == null) s_spriteOverrides.Remove(glyph);
            else s_spriteOverrides[glyph] = sprite;
            s_atlasDirty = true;
            BumpVersion();
        }

        public static void SetSpriteOverrides(IEnumerable<StoryButtonGlyphOverride> overrides)
        {
            if (overrides == null) return;
            foreach (var entry in overrides)
            {
                if (entry.glyph == StoryButtonGlyph.None) continue;
                if (entry.sprite == null) s_spriteOverrides.Remove(entry.glyph);
                else s_spriteOverrides[entry.glyph] = entry.sprite;
            }
            s_atlasDirty = true;
            BumpVersion();
        }

        public static void ClearSpriteOverrides()
        {
            if (s_spriteOverrides.Count == 0) return;
            s_spriteOverrides.Clear();
            s_atlasDirty = true;
            BumpVersion();
        }

        // コード管理のキー割り当てを変えたときに明示的に上書き・通知できる
        public static void SetKeyboardFallbackOverride(string actionName, string keyDisplay)
        {
            if (string.IsNullOrWhiteSpace(actionName)) return;
            string key = NormalizeActionName(actionName);
            if (string.IsNullOrWhiteSpace(keyDisplay)) s_keyboardLabelOverrides.Remove(key);
            else s_keyboardLabelOverrides[key] = keyDisplay.Trim();
            BumpVersion();
        }

        public static void NotifyBindingsChanged()
        {
            BumpVersion();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            if (s_subscribed)
            {
                InputSystem.onDeviceChange -= OnInputDeviceChange;
                InputSystem.onActionChange -= OnInputActionChange;
                s_subscribed = false;
            }

            if (s_spriteAsset != null) UnityEngine.Object.Destroy(s_spriteAsset);
            if (s_spriteMat != null) UnityEngine.Object.Destroy(s_spriteMat);
            if (s_atlasTex != null) UnityEngine.Object.Destroy(s_atlasTex);
            s_spriteAsset = null;
            s_spriteMat = null;
            s_atlasTex = null;
            s_atlasDirty = true;
            s_cachedMatchSource = null;
            s_version = 1;
            Changed = null;
        }

        static void EnsureSubscribed()
        {
            if (s_subscribed) return;
            s_subscribed = true;
            s_lastHasGamepad = Gamepad.current != null || Gamepad.all.Count > 0;
            s_lastMatchKeyboard = IsKeyboardMatchOnly();
            InputSystem.onDeviceChange += OnInputDeviceChange;
            InputSystem.onActionChange += OnInputActionChange;
        }

        static void OnInputDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is Gamepad || change == InputDeviceChange.Added || change == InputDeviceChange.Removed
                || change == InputDeviceChange.Reconnected || change == InputDeviceChange.Disconnected)
            {
                s_cachedMatchSource = null;
                BumpVersion();
            }
        }

        static void OnInputActionChange(object obj, InputActionChange change)
        {
            if (change == InputActionChange.BoundControlsChanged)
            {
                BumpVersion();
            }
        }

        static void PollDeviceOrPlayerState()
        {
            float now = Time.unscaledTime;
            if (now < s_nextPollTime) return;
            s_nextPollTime = now + 0.25f;

            bool hasPad = Gamepad.current != null || Gamepad.all.Count > 0;
            bool kbMatch = IsKeyboardMatchOnly();
            if (hasPad != s_lastHasGamepad || kbMatch != s_lastMatchKeyboard)
            {
                s_lastHasGamepad = hasPad;
                s_lastMatchKeyboard = kbMatch;
                BumpVersion();
            }
        }

        static void BumpVersion()
        {
            s_lastHasGamepad = Gamepad.current != null || Gamepad.all.Count > 0;
            s_lastMatchKeyboard = IsKeyboardMatchOnly();
            s_version++;
            Changed?.Invoke();
        }

        // ============================================================
        // 3. アクション名 → バインディング解決（Gamepad / Keyboard）
        // ============================================================

        public static bool UseGamepadGlyphs()
        {
            EnsureSubscribed();
            bool hasPad = Gamepad.current != null || Gamepad.all.Count > 0;
            if (!hasPad) return false;

            // 試合中にローカル操作が明示的に KeyboardDarumaInput のみのときはキーボード表記に合わせる
            if (IsKeyboardMatchOnly()) return false;
            return true;
        }

        static bool IsKeyboardMatchOnly()
        {
            if (s_cachedMatchSource == null)
            {
                var padHandler = UnityEngine.Object.FindAnyObjectByType<Nakahira.DarumaInputHandler>(FindObjectsInactive.Exclude);
                if (padHandler != null)
                {
                    s_cachedMatchSource = padHandler;
                }
                else
                {
                    var kbHandler = UnityEngine.Object.FindAnyObjectByType<KeyboardDarumaInput>(FindObjectsInactive.Exclude);
                    if (kbHandler != null) s_cachedMatchSource = kbHandler;
                }
            }

            if (s_cachedMatchSource is Nakahira.DarumaInputHandler handler && handler != null)
            {
                var pi = handler.GetComponent<PlayerInput>();
                if (pi != null && pi.devices.Count > 0)
                {
                    bool anyGamepad = false;
                    for (int i = 0; i < pi.devices.Count; i++)
                    {
                        if (pi.devices[i] is Gamepad) { anyGamepad = true; break; }
                    }
                    if (!anyGamepad) return true;
                }
                return false;
            }

            return s_cachedMatchSource is KeyboardDarumaInput kb && kb != null;
        }

        static InputActionAsset ResolveActionAsset()
        {
            // 1) 試合中の PlayerInput が持つアクションを最優先（実行時の再割り当てに追従）
            if (s_cachedMatchSource is Nakahira.DarumaInputHandler handler && handler != null)
            {
                var pi = handler.GetComponent<PlayerInput>();
                if (pi != null && pi.actions != null) return pi.actions;
            }

            var activePi = UnityEngine.Object.FindAnyObjectByType<PlayerInput>(FindObjectsInactive.Exclude);
            if (activePi != null && activePi.actions != null) return activePi.actions;

            // 2) MatchSettings のプレハブ設定（MenuScene 等でも DarumaControls を参照できる）
            var ms = MatchSettings.Instance;
            if (ms != null && ms.gamepadInputPrefab != null)
            {
                var prefabPi = ms.gamepadInputPrefab.GetComponent<PlayerInput>();
                if (prefabPi != null && prefabPi.actions != null) return prefabPi.actions;
            }

            return null;
        }

        // `{btn:アクション名}` を含んだテンプレートを現在の入力状態に合わせて整形する。
        public static string Format(string template)
        {
            if (string.IsNullOrEmpty(template)) return string.Empty;
            if (template.IndexOf("{btn:", StringComparison.Ordinal) < 0) return template;

            EnsureSubscribed();
            bool useGamepad = UseGamepadGlyphs();
            InputActionAsset asset = ResolveActionAsset();

            return s_tokenRegex.Replace(template, m =>
            {
                string rawAction = m.Groups[1].Value;
                return ResolveToken(rawAction, useGamepad, asset);
            });
        }

        // TMP_Text にスプライトアセットを紐付けつつテキストを設定し、デバイス・バインド変更時の自動更新を登録する。
        public static void Apply(TMP_Text target, string template, Action onFormatted = null)
        {
            if (target == null) return;
            EnsureSpriteAsset();
            target.spriteAsset = s_spriteAsset;
            target.tintAllSprites = false;

            var updater = target.GetComponent<StoryButtonPromptUpdater>();
            if (updater == null) updater = target.gameObject.AddComponent<StoryButtonPromptUpdater>();
            updater.SetTemplate(target, template, onFormatted);
        }

        // 会話の文字送りなど手動で `target.text` を設定する場合にもスプライトアセットを適用できる。
        public static void AttachSpriteAsset(TMP_Text target)
        {
            if (target == null) return;
            EnsureSpriteAsset();
            target.spriteAsset = s_spriteAsset;
            target.tintAllSprites = false;
        }

        // 単一アクションの表示文字列（<sprite name="..."> または [キー名]）を返す。
        public static string ResolveToken(string actionName)
        {
            EnsureSubscribed();
            return ResolveToken(actionName, UseGamepadGlyphs(), ResolveActionAsset());
        }

        static string ResolveToken(string rawAction, bool useGamepad, InputActionAsset asset)
        {
            string key = NormalizeActionName(rawAction);

            if (useGamepad)
            {
                StoryButtonGlyph glyph = ResolveGamepadGlyph(key, asset);
                if (glyph != StoryButtonGlyph.None && s_specMap.TryGetValue(glyph, out var spec))
                {
                    return $"<sprite name=\"{spec.SpriteName}\">";
                }
                string human = ResolveHumanReadableFromAsset(key, asset, wantGamepad: true);
                if (!string.IsNullOrEmpty(human)) return $"[{human}]";
            }
            else
            {
                if (s_keyboardLabelOverrides.TryGetValue(key, out string customKb))
                {
                    return FormatKeyBracket(customKb);
                }
                string kbAsset = ResolveHumanReadableFromAsset(key, asset, wantGamepad: false);
                if (!string.IsNullOrEmpty(kbAsset)) return FormatKeyBracket(kbAsset);
                string kbFallback = ResolveKeyboardFallback(key);
                if (!string.IsNullOrEmpty(kbFallback)) return FormatKeyBracket(kbFallback);
            }

            // 最終フォールバック
            StoryButtonGlyph fallbackGlyph = ResolveDefaultGamepadGlyph(key);
            if (fallbackGlyph != StoryButtonGlyph.None && s_specMap.TryGetValue(fallbackGlyph, out var fbSpec))
            {
                return useGamepad ? $"<sprite name=\"{fbSpec.SpriteName}\">" : fbSpec.TextFallback;
            }
            return $"[{rawAction}]";
        }

        static string FormatKeyBracket(string keyLabel)
        {
            if (string.IsNullOrEmpty(keyLabel)) return string.Empty;
            if (keyLabel.StartsWith("[", StringComparison.Ordinal) && keyLabel.EndsWith("]", StringComparison.Ordinal))
            {
                return keyLabel;
            }
            return $"[{keyLabel}]";
        }

        static string NormalizeActionName(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            string s = raw.Trim();
            switch (s.ToLowerInvariant())
            {
                case "move":
                case "移動":
                case "いどう":
                    return "Move";
                case "jump":
                case "ジャンプ":
                    return "Jump";
                case "sweep":
                case "hammer":
                case "ハンマー":
                case "凪ぎ払い":
                case "薙ぎ払い":
                    return "Sweep";
                case "shot":
                case "throw":
                case "ショット":
                case "飛ばす":
                    return "Shot";
                case "dash":
                case "ダッシュ":
                    return "Dash";
                case "special":
                case "必殺技":
                    return "Special";
                case "submit":
                case "advance":
                case "confirm":
                case "next":
                case "pickup":
                case "pickuphold":
                case "つぎへ":
                case "決定":
                case "けってい":
                    return "Submit";
                case "cancel":
                case "skip":
                case "back":
                case "スキップ":
                case "もどる":
                case "戻る":
                    return "Cancel";
                case "navigateupdown":
                case "selectupdown":
                case "updown":
                case "dpadupdown":
                    return "NavigateUpDown";
                case "navigate":
                case "dpad":
                    return "DPad";
                case "lstick":
                    return "LStick";
                case "rstick":
                    return "RStick";
                case "a":
                case "buttonsouth":
                    return "A";
                case "b":
                case "buttoneast":
                    return "B";
                case "x":
                case "buttonwest":
                    return "X";
                case "y":
                case "buttonnorth":
                    return "Y";
                case "lb":
                case "leftshoulder":
                    return "LB";
                case "rb":
                case "rightshoulder":
                    return "RB";
                case "lt":
                case "lefttrigger":
                    return "LT";
                case "rt":
                case "righttrigger":
                    return "RT";
                case "start":
                    return "Start";
                case "select":
                    return "Select";
                default:
                    return s;
            }
        }

        static StoryButtonGlyph ResolveGamepadGlyph(string key, InputActionAsset asset)
        {
            if (asset != null)
            {
                InputAction action = asset.FindAction(key, throwIfNotFound: false);
                if (action != null)
                {
                    var bindings = action.bindings;
                    for (int i = 0; i < bindings.Count; i++)
                    {
                        var b = bindings[i];
                        if (b.isComposite) continue;
                        string path = b.effectivePath;
                        if (string.IsNullOrEmpty(path)) continue;
                        if (path.IndexOf("<Gamepad>", StringComparison.OrdinalIgnoreCase) < 0
                            && path.IndexOf("Gamepad", StringComparison.OrdinalIgnoreCase) < 0)
                        {
                            continue;
                        }
                        var mapped = MapPathToGamepadGlyph(path);
                        if (mapped != StoryButtonGlyph.None) return mapped;
                    }
                }
            }

            return ResolveDefaultGamepadGlyph(key);
        }

        static string ResolveHumanReadableFromAsset(string key, InputActionAsset asset, bool wantGamepad)
        {
            if (asset == null) return null;
            InputAction action = asset.FindAction(key, throwIfNotFound: false);
            if (action == null) return null;

            var bindings = action.bindings;
            for (int i = 0; i < bindings.Count; i++)
            {
                var b = bindings[i];
                if (b.isComposite) continue;
                string path = b.effectivePath;
                if (string.IsNullOrEmpty(path)) continue;

                bool isPad = path.IndexOf("<Gamepad>", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isKbOrMouse = path.IndexOf("<Keyboard>", StringComparison.OrdinalIgnoreCase) >= 0
                                   || path.IndexOf("<Mouse>", StringComparison.OrdinalIgnoreCase) >= 0;
                if (wantGamepad && !isPad) continue;
                if (!wantGamepad && !isKbOrMouse) continue;

                string label = InputControlPath.ToHumanReadableString(
                    path,
                    InputControlPath.HumanReadableStringOptions.OmitDevice);
                if (!string.IsNullOrEmpty(label)) return label;
            }

            return null;
        }

        static StoryButtonGlyph MapPathToGamepadGlyph(string path)
        {
            if (string.IsNullOrEmpty(path)) return StoryButtonGlyph.None;
            string p = path.ToLowerInvariant();
            if (p.Contains("buttonsouth")) return StoryButtonGlyph.A;
            if (p.Contains("buttoneast")) return StoryButtonGlyph.B;
            if (p.Contains("buttonwest")) return StoryButtonGlyph.X;
            if (p.Contains("buttonnorth")) return StoryButtonGlyph.Y;
            if (p.Contains("leftshoulder")) return StoryButtonGlyph.LB;
            if (p.Contains("rightshoulder")) return StoryButtonGlyph.RB;
            if (p.Contains("lefttrigger")) return StoryButtonGlyph.LT;
            if (p.Contains("righttrigger")) return StoryButtonGlyph.RT;
            if (p.Contains("leftstick")) return StoryButtonGlyph.LStick;
            if (p.Contains("rightstick")) return StoryButtonGlyph.RStick;
            if (p.Contains("dpad")) return StoryButtonGlyph.DPad;
            if (p.Contains("start")) return StoryButtonGlyph.Start;
            if (p.Contains("select")) return StoryButtonGlyph.Select;
            return StoryButtonGlyph.None;
        }

        static StoryButtonGlyph ResolveDefaultGamepadGlyph(string key)
        {
            switch (key)
            {
                case "Move":
                case "LStick":
                    return StoryButtonGlyph.LStick;
                case "RStick":
                    return StoryButtonGlyph.RStick;
                case "Jump":
                case "Submit":
                case "A":
                    return StoryButtonGlyph.A;
                case "Sweep":
                case "X":
                    return StoryButtonGlyph.X;
                case "Shot":
                case "Cancel":
                case "B":
                    return StoryButtonGlyph.B;
                case "Dash":
                case "RB":
                    return StoryButtonGlyph.RB;
                case "Special":
                case "Y":
                    return StoryButtonGlyph.Y;
                case "LB":
                    return StoryButtonGlyph.LB;
                case "LT":
                    return StoryButtonGlyph.LT;
                case "RT":
                    return StoryButtonGlyph.RT;
                case "NavigateUpDown":
                    return StoryButtonGlyph.DPadUpDown;
                case "DPad":
                    return StoryButtonGlyph.DPad;
                case "Start":
                    return StoryButtonGlyph.Start;
                case "Select":
                    return StoryButtonGlyph.Select;
                default:
                    return StoryButtonGlyph.None;
            }
        }

        static string ResolveKeyboardFallback(string key)
        {
            // KeyboardDarumaInput / SpecialInput / MenuInput / StoryDramaDirector の実装と一致させる
            switch (key)
            {
                case "Move":
                case "LStick":
                    return "WASD";
                case "Jump":
                    return "Space";
                case "Sweep":
                    return "J";
                case "Shot":
                    return "K";
                case "Dash":
                    return "Shift";
                case "Special":
                    return "L";
                case "Submit":
                    return "Space";
                case "Cancel":
                    return "Esc";
                case "NavigateUpDown":
                    return "↑↓";
                case "DPad":
                    return "↑↓←→";
                case "A":
                    return "A";
                case "B":
                    return "B";
                case "X":
                    return "X";
                case "Y":
                    return "Y";
                case "LB":
                    return "LB";
                case "RB":
                    return "RB";
                case "LT":
                    return "LT";
                case "RT":
                    return "RT";
                case "Start":
                    return "Esc";
                case "Select":
                    return "Tab";
                default:
                    return null;
            }
        }

        // ============================================================
        // 4. TMP_SpriteAsset & プロシージャル高解像度アトラス生成
        // ============================================================

        static Dictionary<StoryButtonGlyph, GlyphSpec> BuildSpecMap()
        {
            var dict = new Dictionary<StoryButtonGlyph, GlyphSpec>(s_glyphSpecs.Length);
            foreach (var spec in s_glyphSpecs) dict[spec.Glyph] = spec;
            return dict;
        }

        static void EnsureSpriteAsset()
        {
            if (s_spriteAsset != null && !s_atlasDirty) return;

            if (s_atlasTex == null)
            {
                s_atlasTex = new Texture2D(AtlasWidth, AtlasHeight, TextureFormat.RGBA32, mipChain: false)
                {
                    name = "StoryXboxButtonAtlas",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear,
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }

            if (s_atlasDirty)
            {
                RebuildAtlasTexture();
                s_atlasDirty = false;
            }

            if (s_spriteMat == null)
            {
                Shader shader = Shader.Find("TextMeshPro/Sprite");
                if (shader == null) shader = Shader.Find("UI/Default");
                s_spriteMat = new Material(shader)
                {
                    name = "StoryXboxButtonMat",
                    hideFlags = HideFlags.HideAndDontSave,
                };
            }
            s_spriteMat.SetTexture(ShaderUtilities.ID_MainTex, s_atlasTex);

            if (s_spriteAsset == null)
            {
                s_spriteAsset = ScriptableObject.CreateInstance<TMP_SpriteAsset>();
                s_spriteAsset.name = "StoryXboxButtons";
                s_spriteAsset.hashCode = TMP_TextUtilities.GetSimpleHashCode(s_spriteAsset.name);
                s_spriteAsset.hideFlags = HideFlags.HideAndDontSave;
                s_spriteAsset.spriteSheet = s_atlasTex;
                s_spriteAsset.material = s_spriteMat;

                // TMP_Asset.version は internal setter のため設定を試み、未設定のままなら先に空状態で初期化を済ませる
                var versionProp = typeof(TMP_Asset).GetProperty(
                    "version",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                versionProp?.GetSetMethod(nonPublic: true)?.Invoke(s_spriteAsset, new object[] { "1.1.0" });
                if (string.IsNullOrEmpty(s_spriteAsset.version))
                {
                    s_spriteAsset.UpdateLookupTables();
                }

                var glyphs = s_spriteAsset.spriteGlyphTable;
                var chars = s_spriteAsset.spriteCharacterTable;
                glyphs.Clear();
                chars.Clear();

                for (int i = 0; i < s_glyphSpecs.Length; i++)
                {
                    var spec = s_glyphSpecs[i];
                    // fontFace.ascentLine と基準合わせするため bearingY = height * 0.85、幅に応じて横送り確保
                    var metrics = new GlyphMetrics(
                        width: spec.CellW,
                        height: spec.CellH,
                        bearingX: 2f,
                        bearingY: spec.CellH * 0.85f,
                        advance: spec.CellW + 4f);
                    var rect = new GlyphRect(spec.AtlasX, spec.AtlasY, spec.CellW, spec.CellH);
                    var spriteGlyph = new TMP_SpriteGlyph((uint)i, metrics, rect, scale: 1.0f, atlasIndex: 0);
                    glyphs.Add(spriteGlyph);

                    var spriteChar = new TMP_SpriteCharacter(0xFFFE, s_spriteAsset, spriteGlyph)
                    {
                        name = spec.SpriteName,
                        scale = 1.06f,
                    };
                    chars.Add(spriteChar);
                }

                s_spriteAsset.UpdateLookupTables();
            }
        }

        static void RebuildAtlasTexture()
        {
            var pixels = new Color32[AtlasWidth * AtlasHeight];
            // 透明クリアは Color32 の既定値 (0,0,0,0) で完了

            for (int i = 0; i < s_glyphSpecs.Length; i++)
            {
                var spec = s_glyphSpecs[i];
                if (s_spriteOverrides.TryGetValue(spec.Glyph, out Sprite overrideSprite) && overrideSprite != null)
                {
                    if (TryBlitSprite(pixels, spec, overrideSprite)) continue;
                }

                RasterizeProceduralGlyph(pixels, spec);
            }

            s_atlasTex.SetPixels32(pixels);
            s_atlasTex.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        static bool TryBlitSprite(Color32[] dstPixels, GlyphSpec spec, Sprite sprite)
        {
            Texture2D src = sprite.texture;
            if (src == null) return false;

            Rect r = sprite.textureRect;
            int sx0 = Mathf.FloorToInt(r.x);
            int sy0 = Mathf.FloorToInt(r.y);
            int sw = Mathf.FloorToInt(r.width);
            int sh = Mathf.FloorToInt(r.height);
            if (sw <= 0 || sh <= 0) return false;

            Color[] srcPixels;
            if (src.isReadable)
            {
                srcPixels = src.GetPixels(sx0, sy0, sw, sh);
            }
            else
            {
                // Read/Write 無効テクスチャでも差し替えが壊れないよう一時 RT 経由で読み取る
                var prev = RenderTexture.active;
                var rt = RenderTexture.GetTemporary(src.width, src.height, 0, RenderTextureFormat.ARGB32);
                Graphics.Blit(src, rt);
                RenderTexture.active = rt;
                var tmp = new Texture2D(sw, sh, TextureFormat.RGBA32, false);
                tmp.ReadPixels(new Rect(sx0, sy0, sw, sh), 0, 0);
                tmp.Apply(false, false);
                RenderTexture.active = prev;
                RenderTexture.ReleaseTemporary(rt);
                srcPixels = tmp.GetPixels();
                UnityEngine.Object.Destroy(tmp);
            }

            int pad = 6;
            int drawW = spec.CellW - pad * 2;
            int drawH = spec.CellH - pad * 2;
            for (int dy = 0; dy < drawH; dy++)
            {
                float v = (dy + 0.5f) / drawH * (sh - 1);
                int yA = Mathf.Clamp(Mathf.FloorToInt(v), 0, sh - 1);
                int yB = Mathf.Clamp(yA + 1, 0, sh - 1);
                float ty = v - yA;

                for (int dx = 0; dx < drawW; dx++)
                {
                    float u = (dx + 0.5f) / drawW * (sw - 1);
                    int xA = Mathf.Clamp(Mathf.FloorToInt(u), 0, sw - 1);
                    int xB = Mathf.Clamp(xA + 1, 0, sw - 1);
                    float tx = u - xA;

                    Color c00 = srcPixels[yA * sw + xA];
                    Color c10 = srcPixels[yA * sw + xB];
                    Color c01 = srcPixels[yB * sw + xA];
                    Color c11 = srcPixels[yB * sw + xB];
                    Color c = Color.Lerp(Color.Lerp(c00, c10, tx), Color.Lerp(c01, c11, tx), ty);
                    dstPixels[(spec.AtlasY + pad + dy) * AtlasWidth + (spec.AtlasX + pad + dx)] = c;
                }
            }

            return true;
        }

        // SDF + アンチエイリアスで各 Xbox ボタンをクリアに描画する
        static void RasterizeProceduralGlyph(Color32[] pixels, GlyphSpec spec)
        {
            int cw = spec.CellW;
            int ch = spec.CellH;
            float cx = cw * 0.5f;
            float cy = ch * 0.5f;
            float aa = 1.6f;

            for (int py = 0; py < ch; py++)
            {
                for (int px = 0; px < cw; px++)
                {
                    float x = (px + 0.5f) - cx;
                    float y = (py + 0.5f) - cy;
                    Color col = SampleGlyphPixel(spec, x, y, aa);
                    if (col.a <= 0.001f) continue;
                    pixels[(spec.AtlasY + py) * AtlasWidth + (spec.AtlasX + px)] = col;
                }
            }
        }

        static Color SampleGlyphPixel(GlyphSpec spec, float x, float y, float aa)
        {
            float bodyRadius = 54f;
            Color fill = spec.FillColor;
            Color rim = spec.RimColor;
            Color outline = OutlineDark;
            Color glyphTxt = spec.TextColor;

            float sdOuter;
            float sdInner;

            if (spec.Shape == GlyphShape.PlateText)
            {
                float hw = spec.CellW * 0.5f - 10f;
                float hh = spec.CellH * 0.5f - 14f;
                float corner = (spec.Glyph == StoryButtonGlyph.LB || spec.Glyph == StoryButtonGlyph.RB) ? 24f : 18f;
                sdOuter = SdRoundedBox(x, y, hw, hh, corner);
                sdInner = sdOuter + 4.5f;
            }
            else
            {
                sdOuter = Mathf.Sqrt(x * x + y * y) - bodyRadius;
                sdInner = sdOuter + 4.5f;
            }

            // 外側の濃い輪郭
            float outerAlpha = 1f - SmoothStep(-aa, aa, sdOuter);
            if (outerAlpha <= 0.001f) return Color.clear;

            Color c = outline;

            // 本体塗り + 上部のほのかなハイライト + 内側リム
            float innerAlpha = 1f - SmoothStep(-aa, aa, sdInner);
            if (innerAlpha > 0.001f)
            {
                float maxY = spec.Shape == GlyphShape.PlateText ? 48f : bodyRadius;
                float sheen = Mathf.Clamp01((y / maxY) * 0.5f + 0.5f);
                Color gradFill = Color.Lerp(fill * 0.82f, Color.Lerp(fill, Color.white, 0.22f), sheen * sheen);
                gradFill.a = 1f;

                // 内側リム線
                float rimBand = 1f - SmoothStep(-aa, aa, Mathf.Abs(sdInner + 1.5f) - 2.2f);
                Color bodyCol = Color.Lerp(gradFill, rim, rimBand * 0.72f);

                // 個別ディテール（スティック・十字キー・文字）
                bodyCol = ApplyShapeDetails(spec, x, y, aa, bodyCol, glyphTxt);
                c = Color.Lerp(c, bodyCol, innerAlpha);
            }

            c.a *= outerAlpha;
            return c;
        }

        static Color ApplyShapeDetails(GlyphSpec spec, float x, float y, float aa, Color bg, Color fg)
        {
            switch (spec.Shape)
            {
                case GlyphShape.CircleLetter:
                {
                    float d = SampleTextSdf(spec.Label, x, y, scale: 36f, charGap: 0f);
                    return BlendOutlinedForeground(bg, fg, d, strokeHalf: 4.9f, outlineExtra: 2.2f, aa);
                }
                case GlyphShape.PlateText:
                {
                    float d = SampleTextSdf(spec.Label, x, y, scale: 32f, charGap: 32f);
                    return BlendOutlinedForeground(bg, fg, d, strokeHalf: 4.2f, outlineExtra: 1.8f, aa);
                }
                case GlyphShape.Stick:
                {
                    // 外周溝 + 中央の傘（少し暗い円）+ L/R 文字
                    float r = Mathf.Sqrt(x * x + y * y);
                    float capRing = 1f - SmoothStep(-aa, aa, Mathf.Abs(r - 36f) - 2.0f);
                    Color res = Color.Lerp(bg, new Color(0.14f, 0.16f, 0.20f, 1f), capRing * 0.85f);
                    if (r < 35f)
                    {
                        res = Color.Lerp(res, new Color(0.32f, 0.36f, 0.42f, 1f), 0.55f);
                    }
                    float d = SampleTextSdf(spec.Label, x, y, scale: 27f, charGap: 0f);
                    return BlendOutlinedForeground(res, fg, d, strokeHalf: 3.8f, outlineExtra: 1.8f, aa);
                }
                case GlyphShape.DPadAll:
                case GlyphShape.DPadVertical:
                {
                    // 十字キーのクロス形状（上下のみ強調するか 4 方向すべて強調するか）
                    float dVert = SdRoundedBox(x, y, 11.5f, 34f, 5f);
                    float dHoriz = SdRoundedBox(x, y, 34f, 11.5f, 5f);
                    bool onlyVert = spec.Shape == GlyphShape.DPadVertical;
                    float armFillAlpha = 1f - SmoothStep(-aa, aa, Mathf.Min(dVert, dHoriz));
                    Color armCol = new Color(0.18f, 0.20f, 0.25f, 1f);
                    Color res = Color.Lerp(bg, armCol, armFillAlpha);

                    float activeSdf = onlyVert ? dVert : Mathf.Min(dVert, dHoriz);
                    float activeAlpha = 1f - SmoothStep(-aa, aa, activeSdf + 2.5f);
                    Color hiCol = onlyVert ? new Color(0.95f, 0.86f, 0.36f, 1f) : new Color(0.90f, 0.93f, 0.98f, 1f);
                    res = Color.Lerp(res, hiCol, activeAlpha);

                    // 中央のくぼみ円
                    float centerDot = 1f - SmoothStep(-aa, aa, Mathf.Sqrt(x * x + y * y) - 6.5f);
                    res = Color.Lerp(res, new Color(0.20f, 0.22f, 0.27f, 1f), centerDot * 0.7f);
                    return res;
                }
                case GlyphShape.MenuLines:
                {
                    float d1 = SdRoundedBox(x, y - 14f, 22f, 3.2f, 2f);
                    float d2 = SdRoundedBox(x, y,       22f, 3.2f, 2f);
                    float d3 = SdRoundedBox(x, y + 14f, 22f, 3.2f, 2f);
                    float d = Mathf.Min(d1, Mathf.Min(d2, d3));
                    float a = 1f - SmoothStep(-aa, aa, d);
                    return Color.Lerp(bg, fg, a);
                }
                case GlyphShape.ViewBoxes:
                {
                    float b1 = Mathf.Abs(SdRoundedBox(x + 7f, y - 6f, 13f, 11f, 2f)) - 2.2f;
                    float b2 = Mathf.Abs(SdRoundedBox(x - 7f, y + 6f, 13f, 11f, 2f)) - 2.2f;
                    float d = Mathf.Min(b1, b2);
                    float a = 1f - SmoothStep(-aa, aa, d);
                    return Color.Lerp(bg, fg, a);
                }
                default:
                    return bg;
            }
        }

        static Color BlendOutlinedForeground(Color bg, Color fg, float distanceToCenterline, float strokeHalf, float outlineExtra, float aa)
        {
            float strokeOuter = distanceToCenterline - (strokeHalf + outlineExtra);
            float strokeInner = distanceToCenterline - strokeHalf;
            float outerAlpha = 1f - SmoothStep(-aa, aa, strokeOuter);
            float innerAlpha = 1f - SmoothStep(-aa, aa, strokeInner);
            Color c = Color.Lerp(bg, OutlineDark, outerAlpha * 0.88f);
            return Color.Lerp(c, fg, innerAlpha);
        }

        // 文字列の中心線 SDF を計算する（最大2文字対応）
        static float SampleTextSdf(string text, float x, float y, float scale, float charGap)
        {
            if (string.IsNullOrEmpty(text)) return 999f;
            if (text.Length == 1)
            {
                return SampleCharSdf(text[0], x / scale, y / scale) * scale;
            }

            float halfOffset = charGap * 0.5f;
            float d0 = SampleCharSdf(text[0], (x + halfOffset) / scale, y / scale) * scale;
            float d1 = SampleCharSdf(text[1], (x - halfOffset) / scale, y / scale) * scale;
            return Mathf.Min(d0, d1);
        }

        static float SampleCharSdf(char ch, float x, float y)
        {
            float d = 999f;
            switch (ch)
            {
                case 'A':
                    d = MinSeg(d, x, y, -0.36f, -0.44f, 0.00f, 0.45f);
                    d = MinSeg(d, x, y,  0.36f, -0.44f, 0.00f, 0.45f);
                    d = MinSeg(d, x, y, -0.22f, -0.08f, 0.22f, -0.08f);
                    return d;
                case 'B':
                    d = MinSeg(d, x, y, -0.28f, -0.44f, -0.28f, 0.44f);
                    d = MinPoly(d, x, y, s_bTopLoop);
                    d = MinPoly(d, x, y, s_bBottomLoop);
                    return d;
                case 'X':
                    d = MinSeg(d, x, y, -0.35f, -0.44f, 0.35f, 0.44f);
                    d = MinSeg(d, x, y, -0.35f,  0.44f, 0.35f, -0.44f);
                    return d;
                case 'Y':
                    d = MinSeg(d, x, y, -0.35f, 0.44f, 0.00f, -0.02f);
                    d = MinSeg(d, x, y,  0.35f, 0.44f, 0.00f, -0.02f);
                    d = MinSeg(d, x, y,  0.00f, -0.02f, 0.00f, -0.46f);
                    return d;
                case 'L':
                    d = MinSeg(d, x, y, -0.26f, 0.44f, -0.26f, -0.42f);
                    d = MinSeg(d, x, y, -0.26f, -0.42f, 0.28f, -0.42f);
                    return d;
                case 'R':
                    d = MinSeg(d, x, y, -0.28f, -0.44f, -0.28f, 0.44f);
                    d = MinPoly(d, x, y, s_rLoop);
                    d = MinSeg(d, x, y, 0.02f, -0.01f, 0.32f, -0.44f);
                    return d;
                case 'T':
                    d = MinSeg(d, x, y, -0.34f, 0.44f, 0.34f, 0.44f);
                    d = MinSeg(d, x, y, 0.00f, 0.44f, 0.00f, -0.44f);
                    return d;
                default:
                    return 999f;
            }
        }

        static readonly Vector2[] s_bTopLoop =
        {
            new Vector2(-0.28f, 0.44f),
            new Vector2( 0.06f, 0.44f),
            new Vector2( 0.23f, 0.36f),
            new Vector2( 0.28f, 0.23f),
            new Vector2( 0.23f, 0.10f),
            new Vector2( 0.06f, 0.03f),
            new Vector2(-0.28f, 0.03f),
        };

        static readonly Vector2[] s_bBottomLoop =
        {
            new Vector2(-0.28f,  0.03f),
            new Vector2( 0.09f,  0.03f),
            new Vector2( 0.28f, -0.06f),
            new Vector2( 0.32f, -0.21f),
            new Vector2( 0.28f, -0.36f),
            new Vector2( 0.09f, -0.44f),
            new Vector2(-0.28f, -0.44f),
        };

        static readonly Vector2[] s_rLoop =
        {
            new Vector2(-0.28f,  0.44f),
            new Vector2( 0.08f,  0.44f),
            new Vector2( 0.26f,  0.35f),
            new Vector2( 0.30f,  0.21f),
            new Vector2( 0.26f,  0.07f),
            new Vector2( 0.08f, -0.01f),
            new Vector2(-0.28f, -0.01f),
        };

        static float MinPoly(float current, float x, float y, Vector2[] pts)
        {
            for (int i = 0; i < pts.Length - 1; i++)
            {
                current = MinSeg(current, x, y, pts[i].x, pts[i].y, pts[i + 1].x, pts[i + 1].y);
            }
            return current;
        }

        static float MinSeg(float current, float px, float py, float ax, float ay, float bx, float by)
        {
            float vx = bx - ax;
            float vy = by - ay;
            float wx = px - ax;
            float wy = py - ay;
            float lenSq = vx * vx + vy * vy;
            float t = lenSq > 1e-6f ? Mathf.Clamp01((wx * vx + wy * vy) / lenSq) : 0f;
            float dx = wx - vx * t;
            float dy = wy - vy * t;
            return Mathf.Min(current, Mathf.Sqrt(dx * dx + dy * dy));
        }

        static float SdRoundedBox(float x, float y, float halfW, float halfH, float radius)
        {
            float qx = Mathf.Abs(x) - (halfW - radius);
            float qy = Mathf.Abs(y) - (halfH - radius);
            float outLen = Mathf.Sqrt(Mathf.Max(qx, 0f) * Mathf.Max(qx, 0f) + Mathf.Max(qy, 0f) * Mathf.Max(qy, 0f));
            return outLen + Mathf.Min(Mathf.Max(qx, qy), 0f) - radius;
        }

        static float SmoothStep(float a, float b, float x)
        {
            float t = Mathf.Clamp01((x - a) / Mathf.Max(1e-5f, b - a));
            return t * t * (3f - 2f * t);
        }
    }

    // 任意の TMP_Text に取り付けられ、入力デバイスの着脱やバインド変更を検知して
    // テンプレート（{btn:...}）を自動再整形するコンポーネント。
    [DisallowMultipleComponent]
    public sealed class StoryButtonPromptUpdater : MonoBehaviour
    {
        TMP_Text m_target;
        string m_template;
        int m_lastVersion = -1;
        Action m_onFormatted;

        public void SetTemplate(TMP_Text target, string template, Action onFormatted = null)
        {
            m_target = target;
            m_template = template ?? string.Empty;
            m_onFormatted = onFormatted;
            m_lastVersion = -1;
            RefreshIfNeeded(force: true);
        }

        void OnEnable()
        {
            StoryButtonPrompt.Changed += OnPromptChanged;
            RefreshIfNeeded(force: true);
        }

        void OnDisable()
        {
            StoryButtonPrompt.Changed -= OnPromptChanged;
        }

        void Update()
        {
            if (m_target == null || m_template == null) return;
            RefreshIfNeeded(force: false);
        }

        void OnPromptChanged()
        {
            RefreshIfNeeded(force: true);
        }

        void RefreshIfNeeded(bool force)
        {
            if (m_target == null || m_template == null) return;
            int v = StoryButtonPrompt.Version;
            if (!force && v == m_lastVersion) return;

            m_lastVersion = v;
            StoryButtonPrompt.AttachSpriteAsset(m_target);
            m_target.text = StoryButtonPrompt.Format(m_template);
            m_onFormatted?.Invoke();
        }
    }
}
