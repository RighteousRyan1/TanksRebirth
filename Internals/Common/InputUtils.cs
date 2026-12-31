using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using System.Linq;
using System.Runtime.InteropServices;
using TanksRebirth.Internals.Common.Utilities;

namespace TanksRebirth.Internals.Common;

#pragma warning disable IDE0079 // lol
#pragma warning disable SYSLIB1054
public enum MouseInput {
    None,
    Left,
    Right,
    Middle,
    Mouse3,
    Mouse4
}
#pragma warning disable IDE0079 // lol
#pragma warning disable SYSLIB1054
public static class InputUtils {
    #region Raw Input
    [StructLayout(LayoutKind.Sequential)]
    struct RAW_INPUT {
        public uint type;
        public INPUT_UNION u;
    }
    [StructLayout(LayoutKind.Explicit)]
    struct INPUT_UNION {
        [FieldOffset(0)]
        public KB_INPUT ki;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct KB_INPUT {
        public ushort w_vk;
        public ushort w_scan;
        public uint dw_flags;
        public uint time;
        public nint dw_info;
    }

    [DllImport("user32.dll")]
    static extern void mouse_event(uint dwFlags, uint dx, uint dy, uint dwData, nint dwExtraInfo);

    const uint MOUSE_RIGHTDOWN = 0x0008;
    const uint MOUSE_RIGHTUP = 0x0010;
    const uint MOUSE_LEFTDOWN = 0x0002;
    const uint MOUSE_LEFTUP = 0x0004;

    [DllImport("user32.dll", SetLastError = true)]
    static extern uint SendInput(uint nInputs, RAW_INPUT[] pInputs, int cbSize);

    const uint INPUT_KB = 1;
    const uint KEYEVENT_KEYUP = 0x0002;

    public static void MouseForce(bool down = true, bool right = false) {
        if (right) {
            if (down)
                mouse_event(MOUSE_RIGHTDOWN, 0, 0, 0, nint.Zero);
            else
                mouse_event(MOUSE_RIGHTUP, 0, 0, 0, nint.Zero);
            return;
        }

        if (down)
            mouse_event(MOUSE_LEFTDOWN, 0, 0, 0, nint.Zero);
        else
            mouse_event(MOUSE_LEFTUP, 0, 0, 0, nint.Zero);
    }
    public static void KeyForce(Keys key, bool down = true) {
        var inp = new RAW_INPUT[1];

        inp[0].type = INPUT_KB;
        inp[0].u.ki = new KB_INPUT {
            w_vk = (ushort)key,
            dw_flags = down ? 0 : KEYEVENT_KEYUP,
            dw_info = nint.Zero
        };

        SendInput(1, inp, Marshal.SizeOf(typeof(RAW_INPUT)));
    }
    #endregion

    static readonly Buttons[] _buttonBuffer = new Buttons[11];
    static readonly MouseInput[] _mouseBuffer = new MouseInput[5];

    public struct GamePadSnapshot {
        /// <summary>The previous frame of input.</summary>
        public GamePadState Previous;
        /// <summary>The current frame of input.</summary>
        public GamePadState Current;
        /// <summary>The capabilties of this controller.</summary>
        public GamePadCapabilities Capabilities;
        /// <summary>The model of this controller. Identical models share it.</summary>
        public string? Identifier;
    }

    public struct KBMSnapshot {
        public KeyboardState CurrentKey;
        public KeyboardState PreviousKey;

        public MouseState CurrentMouse;
        public MouseState PreviousMouse;
    }

    public delegate void OnGamePadConnect(int player);
    public delegate void OnGamePadDisconnect(int player);
    /// <summary>Called with the index of the gamepad, which is not the player. See <see cref="LocalPlayers"/>.</summary>
    public static event OnGamePadConnect? OnGamePadConnected;
    /// <summary>Called with the index of the gamepad, which is not the player. See <see cref="LocalPlayers"/>.</summary>
    public static event OnGamePadDisconnect? OnGamePadDisconnected;

    public const int MAX_GAMEPADS = 16;
    public static GamePadSnapshot[] GamePads { get; } = new GamePadSnapshot[MAX_GAMEPADS];
    public static KBMSnapshot KeyboardMouse = new();

    readonly static bool[] _previousConnected = new bool[MAX_GAMEPADS];

    // they *must* have a keyboard + mouse plugged in, right?
    public static int NumConnectedInputs => NumGamepadsConnected + 1;
    public static int NumGamepadsConnected { get; private set; }
    public static void PollKBM() {
        KeyboardMouse.PreviousKey = KeyboardMouse.CurrentKey;
        KeyboardMouse.PreviousMouse = KeyboardMouse.CurrentMouse;

        KeyboardMouse.CurrentKey = Keyboard.GetState();
        KeyboardMouse.CurrentMouse = Mouse.GetState();
    }
    public static void PollGamepad() {
        GamepadSimulator.Update();

        for (int i = 0; i < MAX_GAMEPADS; i++) {
            bool wasConnected = GamePads[i].Current.IsConnected;
            GamePads[i].Previous = GamePads[i].Current;
            GamePads[i].Current = GamepadSimulator.Enabled ? GamepadSimulator.GetState(i) : GamePad.GetState(i);

            // these never change while the gamepad stays plugged in
            if (GamePads[i].Current.IsConnected && !wasConnected) {
                GamePads[i].Capabilities = GamePad.GetCapabilities(i);
                GamePads[i].Identifier = GamepadSimulator.Enabled ? GamepadSimulator.GetIdentifier(i) : GamePads[i].Capabilities.Identifier;
            }
        }
    }

    /// <summary>
    /// Monitors controller ports and fires events when controllers are plugged or unplugged.
    /// </summary>
    public static void Watch() {
        for (int i = 0; i < MAX_GAMEPADS; i++) {
            var index = i;
            var nowConnected = GamePads[i].Current.IsConnected;
            bool wasConnected = _previousConnected[i];

            // for some reason i was firing the event before modifying the values LOL
            if (nowConnected && !wasConnected) {
                NumGamepadsConnected++;
                OnGamePadConnected?.Invoke(index);
            }
            else if (!nowConnected && wasConnected) {
                NumGamepadsConnected--;
                OnGamePadDisconnected?.Invoke(index);
            }

            _previousConnected[i] = nowConnected;
        }
    }
    public static bool KeyJustPressed(Keys key) => KeyboardMouse.CurrentKey.IsKeyDown(key) && KeyboardMouse.PreviousKey.IsKeyUp(key);
    public static bool AreAllKeysDown(params Keys[] keys) => keys.All(key => KeyboardMouse.CurrentKey.IsKeyDown(key));
    public static bool AreAnyKeysDown(params Keys[] keys) => keys.Any(key => KeyboardMouse.CurrentKey.IsKeyDown(key));
    public static bool AreKeysJustPressed(params Keys[] keys) {
        bool allAreDown = keys.All(key => KeyboardMouse.CurrentKey.IsKeyDown(key));
        bool notAllUp = keys.Any(key => KeyboardMouse.PreviousKey.IsKeyUp(key));

        return allAreDown && notAllUp;
    }
    public static bool MouseLeft => KeyboardMouse.CurrentMouse.LeftButton == ButtonState.Pressed;
    public static bool MouseMiddle => KeyboardMouse.CurrentMouse.MiddleButton == ButtonState.Pressed;
    public static bool MouseRight => KeyboardMouse.CurrentMouse.RightButton == ButtonState.Pressed;
    public static bool Mouse3 => KeyboardMouse.CurrentMouse.XButton1 == ButtonState.Pressed;
    public static bool Mouse4 => KeyboardMouse.CurrentMouse.XButton2 == ButtonState.Pressed;

    public static bool OldMouseLeft => KeyboardMouse.PreviousMouse.LeftButton == ButtonState.Pressed;
    public static bool OldMouseMiddle => KeyboardMouse.PreviousMouse.MiddleButton == ButtonState.Pressed;
    public static bool OldMouseRight => KeyboardMouse.PreviousMouse.RightButton == ButtonState.Pressed;
    public static bool OldMouse3 => KeyboardMouse.PreviousMouse.XButton1 == ButtonState.Pressed;
    public static bool OldMouse4 => KeyboardMouse.PreviousMouse.XButton2 == ButtonState.Pressed;
    public static bool Click(bool rightClick = false) {
        bool clicked = !rightClick ? KeyboardMouse.CurrentMouse.LeftButton == ButtonState.Pressed && KeyboardMouse.PreviousMouse.LeftButton == ButtonState.Released
            : KeyboardMouse.CurrentMouse.RightButton == ButtonState.Pressed && KeyboardMouse.PreviousMouse.RightButton == ButtonState.Released;
        return WindowUtils.WindowActive && clicked;
    }
    public static bool ClickRelease(bool rightClick = false) {
        bool released = !rightClick ? KeyboardMouse.CurrentMouse.LeftButton != ButtonState.Pressed && KeyboardMouse.PreviousMouse.LeftButton != ButtonState.Released
            : KeyboardMouse.CurrentMouse.RightButton != ButtonState.Pressed && KeyboardMouse.PreviousMouse.RightButton != ButtonState.Released;
        return WindowUtils.WindowActive && released;
    }
    public static Keys FirstPressedKey {
        get {
            if (KeyboardMouse.CurrentKey.GetPressedKeys().Length > 0)
                return KeyboardMouse.CurrentKey.GetPressedKeys()[^1];
            return Keys.None;
        }
    }
    /// <summary>
    /// Returns true if the user has used the gamepad this frame (i.e: pressed buttons, moved stick, pulled trigger)
    /// </summary>
    /// <param name="index">The index of the gamepad, not the player.</param>
    public static bool IsGamepadBeingUsed(int index) {
        var state = GamePads[index].Current;

        if (!state.IsConnected)
            return false;

        bool isUsed =
            state.Buttons.A == ButtonState.Pressed ||
            state.Buttons.B == ButtonState.Pressed ||
            state.Buttons.X == ButtonState.Pressed ||
            state.Buttons.Y == ButtonState.Pressed ||
            state.Buttons.Start == ButtonState.Pressed ||
            state.Buttons.Back == ButtonState.Pressed ||
            state.Buttons.LeftShoulder == ButtonState.Pressed ||
            state.Buttons.RightShoulder == ButtonState.Pressed ||
            state.DPad.IsPressed() ||
            Math.Abs(state.ThumbSticks.Left.X) > 0.1f ||
            Math.Abs(state.ThumbSticks.Left.Y) > 0.1f ||
            Math.Abs(state.ThumbSticks.Right.X) > 0.1f ||
            Math.Abs(state.ThumbSticks.Right.Y) > 0.1f ||
            state.Triggers.Left > 0.05f ||
            state.Triggers.Right > 0.05f;

        return isUsed;
    }

    private static bool IsPressed(this GamePadDPad dpad) {
        return dpad.Up == ButtonState.Pressed ||
               dpad.Down == ButtonState.Pressed ||
               dpad.Left == ButtonState.Pressed ||
               dpad.Right == ButtonState.Pressed;
    }

    public static ReadOnlySpan<Buttons> GetPressedButtons(GamePadButtons buttons, bool excludeSystemButtons = false) {
        int count = 0;

        if (buttons.A == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.A;
        if (buttons.B == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.B;
        if (buttons.Back == ButtonState.Pressed && !excludeSystemButtons)
            _buttonBuffer[count++] = Buttons.Back;
        if (buttons.BigButton == ButtonState.Pressed && !excludeSystemButtons)
            _buttonBuffer[count++] = Buttons.BigButton;
        if (buttons.LeftShoulder == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.LeftShoulder;
        if (buttons.LeftStick == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.LeftStick;
        if (buttons.RightShoulder == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.RightShoulder;
        if (buttons.RightStick == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.RightStick;
        if (buttons.Start == ButtonState.Pressed && !excludeSystemButtons)
            _buttonBuffer[count++] = Buttons.Start;
        if (buttons.X == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.X;
        if (buttons.Y == ButtonState.Pressed)
            _buttonBuffer[count++] = Buttons.Y;

        return _buttonBuffer.AsSpan(0, count);
    }
    public static bool CheckMouseInputPressed(MouseInput mouseInput) {
        return mouseInput switch {
            MouseInput.Left => MouseLeft,
            MouseInput.Right => MouseRight,
            MouseInput.Middle => MouseMiddle,
            MouseInput.Mouse3 => Mouse3,
            MouseInput.Mouse4 => Mouse4,
            _ => false
        };
    }
    /// <summary>Whether <paramref name="mouseInput"/> went down this frame (like <see cref="KeyJustPressed"/> for keys).</summary>
    public static bool CheckMouseFreshInput(MouseInput mouseInput) {
        return mouseInput switch {
            MouseInput.Left => MouseLeft && KeyboardMouse.PreviousMouse.LeftButton == ButtonState.Released,
            MouseInput.Right => MouseRight && KeyboardMouse.PreviousMouse.RightButton == ButtonState.Released,
            MouseInput.Middle => MouseMiddle && KeyboardMouse.PreviousMouse.MiddleButton == ButtonState.Released,
            MouseInput.Mouse3 => Mouse3 && KeyboardMouse.PreviousMouse.XButton1 == ButtonState.Released,
            MouseInput.Mouse4 => Mouse4 && KeyboardMouse.PreviousMouse.XButton2 == ButtonState.Released,
            _ => false
        };
    }

    /// <summary>A display name for a mouse button ("Right Mouse", "Mouse 4"...).</summary>
    public static string MouseAsString(this MouseInput mouseInput) => mouseInput switch {
        MouseInput.Left => "Left Mouse",
        MouseInput.Right => "Right Mouse",
        MouseInput.Middle => "Middle Mouse",
        MouseInput.Mouse3 => "Mouse 4",
        MouseInput.Mouse4 => "Mouse 5",
        _ => "None"
    };

    public static ReadOnlySpan<MouseInput> GetPressedMouseButtons() {
        int count = 0;

        if (MouseLeft) _mouseBuffer[count++] = MouseInput.Left;
        if (MouseRight) _mouseBuffer[count++] = MouseInput.Right;
        if (MouseMiddle) _mouseBuffer[count++] = MouseInput.Middle;
        if (Mouse3) _mouseBuffer[count++] = MouseInput.Mouse3;
        if (Mouse4) _mouseBuffer[count++] = MouseInput.Mouse4;

        return _mouseBuffer.AsSpan(0, count);
    }
    public static bool ButtonJustPressed(int index, Buttons button)
        => IsButtonDown(GamePads[index].Current, button) && !IsButtonDown(GamePads[index].Previous, button);

    /// <summary>How far a trigger must be pulled to count as pressed. The ones of GameCube controllers never rest exactly at 0.</summary>
    const float TRIGGER_THRESHOLD = 0.4f;
    public static bool IsButtonDown(GamePadState state, Buttons button) => button switch {
        Buttons.LeftTrigger => state.Triggers.Left > TRIGGER_THRESHOLD,
        Buttons.RightTrigger => state.Triggers.Right > TRIGGER_THRESHOLD,
        _ => state.IsButtonDown(button)
    };
    /// <summary>Whether a button (not a stick, trigger or D-Pad) of the gamepad went down this frame.</summary>
    public static bool AnyButtonJustPressed(int index) {
        foreach (var button in GetPressedButtons(GamePads[index].Current.Buttons))
            if (GamePads[index].Previous.IsButtonUp(button)) return true;
        return false;
    }
    public static int DeltaScrollWheel => KeyboardMouse.CurrentMouse.ScrollWheelValue / 120;
    public static int OldDeltaScrollWheel => KeyboardMouse.PreviousMouse.ScrollWheelValue / 120;
    public static int GetScrollWheelChange() => DeltaScrollWheel == OldDeltaScrollWheel ? 0 : DeltaScrollWheel - OldDeltaScrollWheel;
    public static float ApplyDeadzone(float value, float minDeadzone, float maxDeadzone, float minVal, float maxVal) {
        float mid = (minVal + maxVal) * 0.5f;

        float offset = value - mid;
        float magnitude = MathF.Abs(offset);
        float sign = MathF.Sign(offset);

        if (magnitude < minDeadzone)
            return 0f;

        if (magnitude > maxDeadzone)
            return sign;


        // rescale between MinDeadzone and MaxDeadzone to [0, 1]
        float normalized = (magnitude - minDeadzone) / (maxDeadzone - minDeadzone);
        return MathHelper.Clamp(normalized * sign, minVal, maxVal);
    }
}