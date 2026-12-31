using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;

namespace TanksRebirth.Internals.Common;

public enum LocalPlayerNotice {
    Joined,
    Left,
    Disconnected,
    Reconnected
}

/// <summary>
/// Maps physical inputs (keyboard, gamepads) to local players. A gamepad joins by pressing A or Start, and keeps its player for as long as
/// nobody makes it leave: when it's unplugged, its player waits for it.
/// <para>Taken players are always contiguous (0 to <see cref="Count"/> - 1), since the rest of the game relies on it.</para>
/// </summary>
public static class LocalPlayers {
    public const int MAX = 8;
    /// <summary>Value of <see cref="KeyboardPlayer"/> when every player uses a gamepad.</summary>
    public const int NO_KEYBOARD = -1;
    /// <summary>Value of <see cref="KeyboardPlayer"/> in an online context.</summary>
    public const int ONLINE = -2;

    struct Slot {
        /// <summary>A gamepad owns this player, even if it's currently unplugged.</summary>
        public bool Taken;
        /// <summary>The gamepad index, or -1 while waiting for the gamepad to come back.</summary>
        public int Pad;
        /// <summary>The model of the gamepad. Identical models share it.</summary>
        public string? Identifier;
        public long LostAt;

        public readonly bool IsWaiting => Taken && Pad < 0;
    }

    static readonly Slot[] _slots = new Slot[MAX];
    static readonly bool[] _wasConnected = new bool[InputUtils.MAX_GAMEPADS];
    static readonly long[] _connectedAt = new long[InputUtils.MAX_GAMEPADS];
    static long _tick;
    // the keyboard only plays because no gamepad has joined yet
    static bool _keyboardIsFallback;
    /// <summary>How long the gamepad that drives the menus must hold B to leave, in updates: it already uses B to go back.</summary>
    const int LEAVE_HOLD = 60;
    static int _leaveHeldFor;

    /// <summary>Fired with the player concerned.</summary>
    public static event Action<LocalPlayerNotice, int>? OnNotice;

    public static int KeyboardPlayer { get; set; }

    /// <summary>What to write in the settings: the choice of the user, not the fallback.</summary>
    public static int KeyboardPreference => _keyboardIsFallback ? NO_KEYBOARD : KeyboardPlayer == ONLINE ? 0 : KeyboardPlayer;

    public static int NumJoinedGamepads {
        get {
            int count = 0;
            foreach (var slot in _slots)
                if (slot.Taken) count++;
            return count;
        }
    }

    public static int Count => NumJoinedGamepads + (KeyboardPlayer >= 0 ? 1 : 0);

    public static bool UsesGamepad(int player) => player >= 0 && player < MAX && _slots[player].Taken;
    /// <summary>Whether this player's gamepad is unplugged.</summary>
    public static bool IsWaiting(int player) => player >= 0 && player < MAX && _slots[player].IsWaiting;
    /// <summary>The index of the gamepad of this player, or -1 if there is none right now.</summary>
    public static int GetGamepad(int player) => UsesGamepad(player) ? _slots[player].Pad : -1;

    /// <summary>The gamepad that drives the menus: the one of the first player who has one plugged in, or -1.</summary>
    public static int MenuGamepad {
        get {
            foreach (var slot in _slots)
                if (slot.Taken && slot.Pad >= 0) return slot.Pad;
            return -1;
        }
    }

    /// <summary>No gamepad has joined at launch, so the keyboard always starts as the first player.</summary>
    public static void LoadKeyboardPreference(int saved) {
        KeyboardPlayer = 0;
        _keyboardIsFallback = saved == NO_KEYBOARD;
    }

    /// <summary>Gives <paramref name="player"/> to the keyboard, or nobody with <see cref="NO_KEYBOARD"/>. The gamepads keep their order around it.</summary>
    public static void SetKeyboardPlayer(int player) {
        if (KeyboardPlayer == ONLINE) return;

        var pads = TakenSlots();
        if (pads.Count == 0) {
            KeyboardPlayer = 0;
            return;
        }

        _keyboardIsFallback = false;
        if (player < 0) {
            Arrange(pads, NO_KEYBOARD);
            return;
        }
        // no room left: the keyboard replaces the gamepad of that player
        if (pads.Count == MAX)
            pads.RemoveAt(Math.Min(player, MAX - 1));
        Arrange(pads, Math.Min(player, pads.Count));
    }

    /// <summary>Makes every gamepad leave, so that the players can join again in the order they want.</summary>
    public static void Reset() {
        if (KeyboardPlayer == ONLINE) return;
        if (KeyboardPlayer == NO_KEYBOARD) _keyboardIsFallback = true;
        Arrange([], 0);
    }

    /// <summary>Must run once after each gamepad poll.</summary>
    /// <param name="allowJoin">Whether new players can join right now. Unplugged players can always come back.</param>
    /// <param name="inMenu">Whether gamepads can leave, or replace the keyboard when they are the 8th.</param>
    /// <param name="inSubMenu">Whether B goes back to the previous menu, for the gamepad that drives them.</param>
    public static void Update(bool allowJoin, bool inMenu, bool inSubMenu) {
        _tick++;
        int menuPad = MenuGamepad;

        // every disconnection first, so that a gamepad that changes index within a frame finds its player
        for (int i = 0; i < InputUtils.MAX_GAMEPADS; i++) {
            if (InputUtils.GamePads[i].Current.IsConnected || !_wasConnected[i]) continue;
            _wasConnected[i] = false;

            int player = PlayerOf(i);
            if (player < 0) continue;
            _slots[player].Pad = -1;
            _slots[player].LostAt = _tick;
            OnNotice?.Invoke(LocalPlayerNotice.Disconnected, player);
        }

        for (int i = 0; i < InputUtils.MAX_GAMEPADS; i++) {
            if (!InputUtils.GamePads[i].Current.IsConnected || _wasConnected[i]) continue;
            _wasConnected[i] = true;
            _connectedAt[i] = _tick;

            // without ambiguity, the player doesn't even have to press a button
            if (CountWaiting(InputUtils.GamePads[i].Identifier) == 1)
                Claim(FindWaiting(InputUtils.GamePads[i].Identifier), i);
        }

        for (int i = 0; i < InputUtils.MAX_GAMEPADS; i++) {
            if (!InputUtils.GamePads[i].Current.IsConnected) continue;

            int player = PlayerOf(i);
            if (player < 0)
                HandleFreeGamepad(i, allowJoin, inMenu);
            // GameCube controllers have no Back button
            else if (inMenu && ((i == menuPad ? HoldsToLeave(i, inSubMenu) : InputUtils.ButtonJustPressed(i, Buttons.B)) || InputUtils.ButtonJustPressed(i, Buttons.Back)))
                Leave(player);
        }
    }

    static bool HoldsToLeave(int pad, bool inSubMenu) {
        // the press that came back to the main menu doesn't count
        if (InputUtils.ButtonJustPressed(pad, Buttons.B)) _leaveHeldFor = inSubMenu ? 0 : 1;
        else if (inSubMenu || !InputUtils.GamePads[pad].Current.IsButtonDown(Buttons.B)) _leaveHeldFor = 0;
        else if (_leaveHeldFor > 0) _leaveHeldFor++;
        if (_leaveHeldFor < LEAVE_HOLD) return false;
        _leaveHeldFor = 0;
        return true;
    }

    static void HandleFreeGamepad(int pad, bool allowJoin, bool inMenu) {
        if (!InputUtils.AnyButtonJustPressed(pad)) return;

        bool hasRoom = allowJoin && Count < MAX && KeyboardPlayer != ONLINE;
        int waiting = FindWaiting(InputUtils.GamePads[pad].Identifier);
        if (waiting < 0) waiting = FindWaiting(null);

        // a gamepad that was already there when the player lost theirs is someone new, unless nobody new can come in
        if (waiting >= 0 && (_connectedAt[pad] >= _slots[waiting].LostAt || !hasRoom)) {
            Claim(waiting, pad);
            return;
        }

        if (KeyboardPlayer == ONLINE) return;
        if (!InputUtils.ButtonJustPressed(pad, Buttons.A) && !InputUtils.ButtonJustPressed(pad, Buttons.Start)) return;

        int player;
        if (_keyboardIsFallback && inMenu) {
            player = KeyboardPlayer;
            KeyboardPlayer = NO_KEYBOARD;
            _keyboardIsFallback = false;
        }
        else if (hasRoom)
            player = Count;
        // the 8th gamepad takes the place of the keyboard, so that nobody else changes player
        else if (inMenu && Count == MAX && KeyboardPlayer >= 0) {
            player = KeyboardPlayer;
            KeyboardPlayer = NO_KEYBOARD;
        }
        else return;

        Assign(player, pad);
        OnNotice?.Invoke(LocalPlayerNotice.Joined, player);
    }

    static void Leave(int player) {
        var pads = TakenSlots();
        int keyboard = KeyboardPlayer;
        pads.RemoveAt(keyboard >= 0 && keyboard < player ? player - 1 : player);
        if (keyboard > player) keyboard--;
        if (pads.Count == 0 && keyboard < 0) {
            keyboard = 0;
            _keyboardIsFallback = true;
        }
        Arrange(pads, keyboard);
        OnNotice?.Invoke(LocalPlayerNotice.Left, player);
    }

    static void Claim(int player, int pad) {
        Assign(player, pad);
        OnNotice?.Invoke(LocalPlayerNotice.Reconnected, player);
    }

    static void Assign(int player, int pad) {
        _slots[player] = new Slot { Taken = true, Pad = pad, Identifier = InputUtils.GamePads[pad].Identifier };
        // the press that joined must not also lay a mine
        InputUtils.GamePads[pad].Previous = InputUtils.GamePads[pad].Current;
    }

    static List<Slot> TakenSlots() {
        var taken = new List<Slot>(MAX);
        foreach (var slot in _slots)
            if (slot.Taken) taken.Add(slot);
        return taken;
    }

    /// <summary>Hands out the players in order to <paramref name="pads"/>, skipping the one of the keyboard.</summary>
    static void Arrange(List<Slot> pads, int keyboard) {
        KeyboardPlayer = keyboard;
        int next = 0;
        for (int i = 0; i < MAX; i++)
            _slots[i] = i != keyboard && next < pads.Count ? pads[next++] : default;
    }

    static int PlayerOf(int pad) {
        for (int i = 0; i < MAX; i++)
            if (_slots[i].Taken && _slots[i].Pad == pad) return i;
        return -1;
    }

    /// <summary>The first player whose gamepad is unplugged. A null <paramref name="identifier"/> accepts any model.</summary>
    static int FindWaiting(string? identifier) {
        for (int i = 0; i < MAX; i++)
            if (_slots[i].IsWaiting && (identifier is null || _slots[i].Identifier == identifier)) return i;
        return -1;
    }

    static int CountWaiting(string? identifier) {
        int count = 0;
        foreach (var slot in _slots)
            if (slot.IsWaiting && slot.Identifier == identifier) count++;
        return count;
    }
}
