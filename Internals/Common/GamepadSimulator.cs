using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;

namespace TanksRebirth.Internals.Common;

/// <summary>
/// Debug mode that replaces the real gamepads with fake ones (launch with --sim-pads or --sim-pads=N).
/// They join one after the other, then drive, aim and shoot on their own.
/// <para>F8: next gamepad, F9: unplug/plug it, F11: press A on it, F12: press B on it.</para>
/// <para>--sim-campaign=Name also starts that campaign on its own, and --sim-unplug keeps unplugging a gamepad for a few seconds.</para>
/// </summary>
public static class GamepadSimulator {
    const int JOIN_INTERVAL = 30;

    // holes on purpose: the game must not rely on contiguous indices
    static readonly int[] _indices = [0, 1, 3, 4, 6, 9, 12, 15];
    static readonly bool[] _plugged = new bool[_indices.Length];
    static Buttons _forced;
    static int _frame;
    static string? _campaign;
    static bool _autoUnplug;

    /// <summary>The number of fake gamepads. 0 when the mode is off.</summary>
    public static int Count { get; private set; }
    public static bool Enabled => Count > 0;
    /// <summary>The gamepad (from 0) that the function keys act on.</summary>
    public static int Selected { get; private set; }

    public static void ParseArguments(string[] args) {
        foreach (var arg in args) {
            if (arg.StartsWith("--sim-campaign=")) _campaign = arg["--sim-campaign=".Length..];
            if (arg == "--sim-unplug") _autoUnplug = true;
            if (!arg.StartsWith("--sim-pads")) continue;
            Enable(arg.StartsWith("--sim-pads=") && int.TryParse(arg["--sim-pads=".Length..], out int count) ? count : _indices.Length);
        }
    }

    public static void Enable(int count) {
        Count = Math.Clamp(count, 1, _indices.Length);
        for (int i = 0; i < Count; i++) _plugged[i] = true;
    }

    public static void Update() {
        if (!Enabled) return;
        _frame++;
        _forced = 0;
        if (InputUtils.KeyJustPressed(Keys.F8)) Selected = (Selected + 1) % Count;
        if (InputUtils.KeyJustPressed(Keys.F9)) _plugged[Selected] = !_plugged[Selected];
        if (InputUtils.KeyJustPressed(Keys.F11)) _forced = Buttons.A;
        if (InputUtils.KeyJustPressed(Keys.F12)) _forced = Buttons.B;

        // every 10 seconds, the next gamepad goes away for 3 seconds
        const int CYCLE = 600;
        if (_autoUnplug && _frame >= CYCLE) {
            int pad = _frame / CYCLE % Count;
            if (_frame % CYCLE == 0) _plugged[pad] = false;
            if (_frame % CYCLE == 180) _plugged[pad] = true;
        }
    }

    /// <summary>The campaign to start, once everyone has joined. Null every other time.</summary>
    public static string? TakeCampaign() {
        if (!Enabled || _campaign is null || _frame < JOIN_INTERVAL * (Count + 4)) return null;
        var campaign = _campaign;
        _campaign = null;
        return campaign;
    }

    // two models, like the real setup: 4 PS4 then 4 Xbox 360
    public static string GetIdentifier(int index) => Array.IndexOf(_indices, index) < 4 ? "SIM-PS4" : "SIM-360";

    public static GamePadState GetState(int index) {
        int pad = Array.IndexOf(_indices, index);
        if (pad < 0 || pad >= Count || !_plugged[pad]) return default;

        Buttons buttons = pad == Selected ? _forced : 0;
        if (_frame == JOIN_INTERVAL * (pad + 1)) buttons |= Buttons.A;
        // out of phase, so that it shows who does what. the rest value is the one of a worn GameCube trigger
        float trigger = (_frame + pad * 23) % 180 < 5 ? 1f : 0.15f;

        float move = _frame / 60f + pad * MathHelper.TwoPi / _indices.Length;
        float aim = -_frame / 90f + pad * MathHelper.TwoPi / _indices.Length;
        return new GamePadState(
            new GamePadThumbSticks(new Vector2(MathF.Cos(move), MathF.Sin(move)), new Vector2(MathF.Cos(aim), MathF.Sin(aim))),
            new GamePadTriggers(0f, trigger),
            new GamePadButtons(buttons),
            new GamePadDPad());
    }
}
