using Nakahira;
using UnityEngine;
using UnityEngine.InputSystem;

// ネット対戦用の操作。キーボードとゲームパッドのどちらでも操作できる(同時に使ってもよい)
//   ゲームパッド(DarumaControls と同じ割り当て): 左スティック / 十字キー:移動  A(下):ジャンプ  X(左):薙ぎ払い  B(右):股抜きショット
//                                               R(右肩):ダッシュ(押している間) / 素早く2回でブリンク
//   キーボード: WASD / 矢印:移動  Space:ジャンプ  J:薙ぎ払い  K:股抜きショット  左Shift:ダッシュ / 素早く2回でブリンク
// 1台の画面に1人なので、つながっているゲームパッドはどれでも使う(最後に触ったもの = Gamepad.current)
// スティックの向きはカメラ基準に直す(DarumaInputHandler と同じ)
public class NetPadKeyboardInput : MonoBehaviour, IDarumaCommandSource
{
    const float kDeadZone = 0.2f;
    Transform m_camera;
    // ダッシュボタンを素早く2回押したか(ブリンク。DarumaInputHandler・KeyboardDarumaInput と同じ)
    readonly DoubleTapDetector m_blinkTap = new DoubleTapDetector();

    public DarumaCommand ReadCommand()
    {
        if (m_camera == null && Camera.main != null) m_camera = Camera.main.transform;
        // 同じPCで複数の画面を動かすと、ゲームパッドの入力は裏の画面にも届くので、選んでいる画面だけ入力を読む
        if (!Application.isFocused) return default;
        // ネット対戦のメニュー(NetSessionMenu)を開いている間は動かさない
        if (NetSessionMenu.IsOpen) return default;
        // ステージの抽選の演出を見ている間も動かさない
        if (NetStageLottery.IsPlaying) return default;

        Vector2 stick = Vector2.zero;
        bool jump = false, sweep = false, shot = false;
        bool dashHeld = false, dashPressed = false;

        var k = Keyboard.current;
        if (k != null)
        {
            float x = (k.dKey.isPressed || k.rightArrowKey.isPressed ? 1f : 0f) - (k.aKey.isPressed || k.leftArrowKey.isPressed ? 1f : 0f);
            float y = (k.wKey.isPressed || k.upArrowKey.isPressed ? 1f : 0f) - (k.sKey.isPressed || k.downArrowKey.isPressed ? 1f : 0f);
            stick += new Vector2(x, y);
            jump |= k.spaceKey.wasPressedThisFrame;
            sweep |= k.jKey.wasPressedThisFrame;
            shot |= k.kKey.wasPressedThisFrame;
            dashHeld |= k.leftShiftKey.isPressed;
            dashPressed |= k.leftShiftKey.wasPressedThisFrame;
        }

        var pad = Gamepad.current;
        if (pad != null)
        {
            Vector2 s = pad.leftStick.ReadValue();
            if (s.magnitude < kDeadZone) s = Vector2.zero;
            stick += s + pad.dpad.ReadValue();
            jump |= pad.buttonSouth.wasPressedThisFrame;
            sweep |= pad.buttonWest.wasPressedThisFrame;
            shot |= pad.buttonEast.wasPressedThisFrame;
            dashHeld |= pad.rightShoulder.isPressed;
            dashPressed |= pad.rightShoulder.wasPressedThisFrame;
        }

        return new DarumaCommand
        {
            Move = ToWorldMove(Vector2.ClampMagnitude(stick, 1f)),
            Jump = jump,
            Sweep = sweep,
            Shot = shot,
            Dash = dashHeld,
            Blink = m_blinkTap.Update(dashPressed, DashParams.Instance.BlinkDoubleTapWindow),
        };
    }

    // 操作を受け付けるか(この画面を選んでいて、メニュー・抽選の演出を出していない)
    static bool Accepting => Application.isFocused && !NetSessionMenu.IsOpen && !NetStageLottery.IsPlaying;

    // 必殺技ボタンを押したか(ローカルと同じ: キーボードは L、ゲームパッドは上(Y / △))
    public bool ReadSpecialPressed()
    {
        if (!Accepting) return false;
        var k = Keyboard.current;
        if (k != null && k.lKey.wasPressedThisFrame) return true;
        var pad = Gamepad.current;
        return pad != null && pad.buttonNorth.wasPressedThisFrame;
    }

    // 何かの行動ボタンを押したか(だるきんぐの詠唱の確定。ローカルの SpecialInput.WasAnyActionPressed と同じボタン。ただし Start はメニューを開くので除く)
    public bool ReadAnyActionPressed()
    {
        if (!Accepting) return false;
        var k = Keyboard.current;
        if (k != null && (k.spaceKey.wasPressedThisFrame || k.jKey.wasPressedThisFrame || k.kKey.wasPressedThisFrame
            || k.lKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame)) return true;
        var pad = Gamepad.current;
        return pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
            || pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame
            || pad.leftShoulder.wasPressedThisFrame || pad.rightShoulder.wasPressedThisFrame
            || pad.leftTrigger.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame
            || pad.selectButton.wasPressedThisFrame);
    }

    // ダッシュ以外の行動ボタンを押したか(みだるの分身三角形の発動。ローカルの SpecialInput.WasAnyActionPressedExceptDash と同じボタン。
    // ダッシュは R と左Shift。キーボードの行動ボタンにはもともと左Shift が入っていない)
    public bool ReadAnyActionExceptDashPressed()
    {
        if (!Accepting) return false;
        var k = Keyboard.current;
        if (k != null && (k.spaceKey.wasPressedThisFrame || k.jKey.wasPressedThisFrame || k.kKey.wasPressedThisFrame
            || k.lKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame)) return true;
        var pad = Gamepad.current;
        return pad != null && (pad.buttonSouth.wasPressedThisFrame || pad.buttonEast.wasPressedThisFrame
            || pad.buttonWest.wasPressedThisFrame || pad.buttonNorth.wasPressedThisFrame
            || pad.leftShoulder.wasPressedThisFrame
            || pad.leftTrigger.wasPressedThisFrame || pad.rightTrigger.wasPressedThisFrame
            || pad.selectButton.wasPressedThisFrame);
    }

    Vector2 ToWorldMove(Vector2 stick)
    {
        if (m_camera == null) return stick;
        Vector3 forward = Vector3.ProjectOnPlane(m_camera.forward, Vector3.up).normalized;
        Vector3 right = Vector3.ProjectOnPlane(m_camera.right, Vector3.up).normalized;
        Vector3 dir = forward * stick.y + right * stick.x;
        return new Vector2(dir.x, dir.z);
    }
}
