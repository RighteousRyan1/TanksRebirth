using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using TanksRebirth.GameContent.VersusMode;

namespace TanksRebirth.Internals.Common;

/// <summary>
/// Debug mode that replaces the real gamepads with fake ones (launch with --sim-pads or --sim-pads=N).
/// They join one after the other, then drive, aim and shoot on their own.
/// <para>F8: next gamepad, F9: unplug/plug it, F11: press A on it, F12: press B on it.</para>
/// <para>--sim-versus=mode,teams,arena,weapon (numbers) starts a versus match, and --sim-versus=all goes through everything, forever. --sim-versus=menu only opens the rules.</para>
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
    static string? _versus;
    static bool _versusLoop;

    /// <summary>The number of fake gamepads. 0 when the mode is off.</summary>
    public static int Count { get; private set; }
    public static bool Enabled => Count > 0;
    /// <summary>The gamepad (from 0) that the function keys act on.</summary>
    public static int Selected { get; private set; }

    public static void ParseArguments(string[] args) {
        foreach (var arg in args) {
            if (arg.StartsWith("--sim-campaign=")) _campaign = arg["--sim-campaign=".Length..];
            if (arg == "--sim-unplug") _autoUnplug = true;
            if (arg.StartsWith("--sim-versus=")) _versus = arg["--sim-versus=".Length..];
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

    /// <summary>Writes the rules of the versus match to start, once everyone has joined. False every other time.</summary>
    public static bool TakeVersus(VersusSettings settings, out bool showsRules) {
        showsRules = _versus == "menu";
        if (!Enabled || _versus is null || _frame < JOIN_INTERVAL * (Count + 4)) return false;
        if (showsRules) {
            _versus = null;
            return true;
        }
        _versusLoop = _versus.StartsWith("all");
        var numbers = _versusLoop ? [] : Array.ConvertAll(_versus.Split(','), int.Parse);
        int Read(int index) => index < numbers.Length ? numbers[index] : 0;
        settings.Mode = (VersusModeKind)Read(0);
        settings.SetTeams(Read(1));
        settings.Arena = Read(2);
        settings.Weapon = (VersusWeapon)Read(3);
        // "all,3" skips the first 3 matches
        for (int i = _versusLoop && _versus.Contains(',') ? int.Parse(_versus.Split(',')[1]) : 0; i > 0; i--) PrepareNextVersus(settings);
        foreach (var arena in VersusArena.All)
            if (arena.FindProblem() is { } problem) TankGame.ClientLog.Write($"Versus arena '{arena.Name}': {problem}", RebirthLogLevel.Warn);
        _versus = null;
        return true;
    }

    /// <summary>With --sim-versus=all, changes the rules between two matches. False if the players decide.</summary>
    public static bool PrepareNextVersus(VersusSettings settings) {
        if (!_versusLoop) return false;
        settings.Mode = (VersusModeKind)(((int)settings.Mode + 1) % Enum.GetValues<VersusModeKind>().Length);
        settings.SetTeams(settings.Teams switch { 0 => 2, 2 => 4, _ => 0 });
        settings.Arena = (settings.Arena + 1) % (VersusArena.All.Length + 1);
        settings.Weapon = (VersusWeapon)(((int)settings.Weapon + 1) % Enum.GetValues<VersusWeapon>().Length);
        return true;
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
        var moveStick = new Vector2(MathF.Cos(move), MathF.Sin(move));
        float aim = -_frame / 90f + pad * MathHelper.TwoPi / _indices.Length;
        var aimStick = new Vector2(MathF.Cos(aim), MathF.Sin(aim));
        if (VersusMatch.TrySimulatePlayer(pad, _frame, ref moveStick, ref aimStick, out bool placesMine) && placesMine) buttons |= Buttons.A;
        return new GamePadState(
            new GamePadThumbSticks(moveStick, aimStick),
            new GamePadTriggers(0f, trigger),
            new GamePadButtons(buttons),
            new GamePadDPad());
    }
}
