using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.Systems.LevelSystem;
using TanksRebirth.GameContent.UI.LevelEditor;
using TanksRebirth.GameContent.UI.MainMenu;
using TanksRebirth.GameContent.VersusMode;
using TanksRebirth.Internals.Common;
using TanksRebirth.Internals.Common.GameUI;
using TanksRebirth.Internals.Common.Utilities;
using TanksRebirth.Internals.UI;
using static TanksRebirth.GameContent.VersusMode.VersusText;

namespace TanksRebirth.GameContent.UI;

/// <summary>
/// Lets the first player drive every menu with a gamepad. It moves a virtual mouse from one element to the next, so the menus themselves only
/// know about the mouse. Touching the real mouse takes the control back.
/// </summary>
public static class GamepadMenu {
    const float STICK_THRESHOLD = 0.5f, CURSOR_DEADZONE = 0.25f, CURSOR_SPEED = 14f;
    const int REPEAT_DELAY = 22, REPEAT_INTERVAL = 7, SLIDER_INTERVAL = 4, SETTLE_TIME = 3;

    static bool _engaged;
    static int _lastPad = -1;
    static UIElement? _focused;
    /// <summary>Frames before looking for an element: right after a page changes, the old elements are still there.</summary>
    static int _settle;
    static (object, object, int) _page;
    // where the focus was on each page, to find it again when coming back
    static readonly Dictionary<(object, object, int), Point> _remembered = [];
    static bool _freeCursor;
    static Vector2 _cursor;
    static Point _realMouse;
    static Point _direction;
    static int _heldFor;

    /// <summary>The gamepad that drives the menus: the one of the first player who has one, or -1.</summary>
    public static int Pad => LocalPlayers.MenuGamepad;

    static bool InLevelEditor => LevelEditorUI.IsActive && !MainMenuUI.IsActive && !GameUI.Paused;
    static bool InMenu => MainMenuUI.IsActive || GameUI.Paused || InLevelEditor;
    // there is nothing to select in these, only things to point at
    static bool NeedsFreeCursor => InLevelEditor || MainMenuUI.IsActive && MainMenuUI.MenuState == MainMenuUI.UIState.Cosmetics;

    /// <summary>Whether the gamepad has the control rather than the mouse.</summary>
    public static bool IsEngaged => _engaged && InMenu;
    /// <summary>The selected element is outlined instead.</summary>
    public static bool HidesCursor => IsEngaged && !_freeCursor;

    /// <summary>Whether the gamepad asks to go on, on a screen without buttons.</summary>
    public static bool IsConfirming => WindowUtils.WindowActive && Pad >= 0 && (Pressed(Buttons.A) || Pressed(Buttons.B) || Pressed(Buttons.Start));

    static bool Pressed(Buttons button) => InputUtils.ButtonJustPressed(Pad, button);

    /// <summary>Must run once after each poll of the inputs, since it replaces the state of the mouse.</summary>
    public static void Update() {
        var real = InputUtils.KeyboardMouse.CurrentMouse;
        bool usesMouse = Math.Abs(real.X - _realMouse.X) + Math.Abs(real.Y - _realMouse.Y) > 4
            || real.LeftButton == ButtonState.Pressed || real.RightButton == ButtonState.Pressed;
        // small jitters must not add up
        if (usesMouse || !_engaged) _realMouse = real.Position;
        if (usesMouse) _engaged = false;

        int pad = Pad;
        bool justJoined = pad >= 0 && _lastPad < 0;
        _lastPad = pad;
        if (pad < 0 || !WindowUtils.WindowActive) {
            _engaged &= pad >= 0;
            Apply(real, false, false);
            return;
        }

        if (Pressed(Buttons.Start) && TogglePause()) {
            Engage(real);
            Apply(real, false, false);
            return;
        }
        if (!InMenu || CampaignCompleteUI.IsViewingResults) return;

        // the game is already starting
        if (MainMenuUI.IsActive && IntermissionSystem.TimeBlack > 0f) {
            Apply(real, false, false);
            return;
        }

        var direction = ReadDirection(pad);
        var stick = InputUtils.GamePads[pad].Current.ThumbSticks.Right;
        if (NeedsFreeCursor && stick.Length() < CURSOR_DEADZONE) stick = InputUtils.GamePads[pad].Current.ThumbSticks.Left;
        bool pointing = stick.Length() >= CURSOR_DEADZONE;

        if (!_engaged) {
            // the first press only shows what is selected
            if (justJoined || pointing || direction != Point.Zero || InputUtils.AnyButtonJustPressed(pad)) Engage(real);
            if (!Pressed(Buttons.B)) {
                Apply(real, false, false);
                return;
            }
        }

        if (Pressed(Buttons.B) && GoBack()) {
            Apply(real, false, false);
            return;
        }

        int turn = (Pressed(Buttons.RightShoulder) || Pressed(Buttons.RightTrigger) ? 1 : 0)
            - (Pressed(Buttons.LeftShoulder) || Pressed(Buttons.LeftTrigger) ? 1 : 0);
        if (turn != 0) TurnPage(turn);

        if (pointing) {
            _freeCursor = true;
            _cursor = Vector2.Clamp(_cursor + new Vector2(stick.X, -stick.Y) * CURSOR_SPEED.ToResolutionY() * stick.Length(),
                Vector2.Zero, WindowUtils.WindowBounds - Vector2.One);
        }
        else if (!NeedsFreeCursor) UpdateFocus(direction);
        // so that leaving this page counts as a change of page
        if (NeedsFreeCursor) _page = default;

        bool canClick = _freeCursor || _focused is not null && _settle <= 0;
        bool selects = canClick && Pressed(Buttons.A), goesBackwards = canClick && (Pressed(Buttons.X) || Pressed(Buttons.Y));
        if (selects) Remember();
        Apply(real, selects, goesBackwards);
    }

    static void Engage(MouseState real) {
        if (!_engaged) {
            _cursor = real.Position.ToVector2();
            _focused = null;
            _settle = SETTLE_TIME;
        }
        _engaged = true;
        _freeCursor = NeedsFreeCursor;
    }

    /// <summary>Puts the virtual mouse in place of the real one. A click only lasts one update.</summary>
    static void Apply(MouseState real, bool left, bool right) {
        if (!IsEngaged) return;
        InputUtils.KeyboardMouse.CurrentMouse = new MouseState((int)_cursor.X, (int)_cursor.Y, real.ScrollWheelValue,
            left ? ButtonState.Pressed : ButtonState.Released, real.MiddleButton, right ? ButtonState.Pressed : ButtonState.Released, real.XButton1, real.XButton2);
    }

    /// <summary>The direction to move in this update, with the repetition of a held key.</summary>
    static Point ReadDirection(int pad) {
        var state = InputUtils.GamePads[pad].Current;
        var direction = new Point(
            (state.DPad.Right == ButtonState.Pressed ? 1 : 0) - (state.DPad.Left == ButtonState.Pressed ? 1 : 0),
            (state.DPad.Down == ButtonState.Pressed ? 1 : 0) - (state.DPad.Up == ButtonState.Pressed ? 1 : 0));
        var stick = state.ThumbSticks.Left;
        if (direction == Point.Zero && stick.Length() > STICK_THRESHOLD)
            direction = Math.Abs(stick.X) > Math.Abs(stick.Y) ? new Point(Math.Sign(stick.X), 0) : new Point(0, -Math.Sign(stick.Y));
        if (direction.Y != 0) direction.X = 0;

        _heldFor = direction == _direction ? _heldFor + 1 : 0;
        _direction = direction;
        int interval = _focused is SliderRow && direction.X != 0 ? SLIDER_INTERVAL : REPEAT_INTERVAL;
        return _heldFor == 0 || _heldFor >= REPEAT_DELAY && (_heldFor - REPEAT_DELAY) % interval == 0 ? direction : Point.Zero;
    }

    #region Buttons

    static bool TogglePause() {
        // everyone answers the results of a versus match, and the menus have nothing to pause
        if (MainMenuUI.IsActive || CampaignCompleteUI.IsViewingResults || VersusMatch.Phase == VersusPhase.Results) return false;
        if (ControlsUI.InputLocked) return false;
        // the pause always opens on "Resume"
        _focused = null;
        _remembered.Clear();
        GameUI.Pause.Fire();
        return true;
    }

    /// <summary>Does what the Back button of the page would do. False if there is nowhere to go back to.</summary>
    static bool GoBack() {
        if (ControlsUI.IsRebinding) {
            ControlsUI.CancelRebind();
            return true;
        }
        if (MainMenuUI.IsActive) return MainMenuUI.GoBack();
        if (!GameUI.Paused) return false;
        // closes the settings, or resumes the game
        GameUI.Pause.Fire();
        return true;
    }

    static void TurnPage(int direction) {
        if (SettingsUI.IsOpen) {
            if (ControlsUI.InputLocked) return;
            SettingsUI.Cycle(direction);
        }
        else if (MainMenuUI.IsActive && MainMenuUI.MenuState == MainMenuUI.UIState.Modifiers) MainMenuUI.CycleModifiersPage(direction);
        else if (MainMenuUI.IsActive && MainMenuUI.MenuState == MainMenuUI.UIState.Campaigns)
            MainMenuUI.MissionCheckpoint = Math.Max(MainMenuUI.MissionCheckpoint + direction, 0);
        else return;
        SettingsUI.PlayTick();
    }

    #endregion

    #region Focus

    static void UpdateFocus(Point direction) {
        var page = ((object)(MainMenuUI.IsActive ? MainMenuUI.MenuState : "pause"), (object)(SettingsUI.IsOpen ? SettingsUI.Current : ""), MainMenuUI.ModifiersPage);
        // not "!=", which would compare the boxed values by reference
        if (!page.Equals(_page)) {
            _page = page;
            _focused = null;
            _freeCursor = false;
            _settle = SETTLE_TIME;
        }
        if (_settle > 0) {
            _settle--;
            return;
        }

        // the free cursor stays where it is until a direction is pressed
        if (_freeCursor) {
            if (direction == Point.Zero) return;
            _freeCursor = false;
            _focused = null;
        }

        if (_focused is null || !IsSelectable(_focused)) {
            _focused = FindFirst();
            direction = Point.Zero;
        }
        if (_focused is null) return;

        if (direction.X != 0 && _focused is SliderRow slider) {
            slider.Value = MathF.Round((slider.Value + direction.X * 0.05f) * 20f) / 20f;
            SettingsUI.PlayTick();
        }
        else if (direction != Point.Zero) {
            _focused = MainMenuUI.StepModCard(_focused, direction.Y) ?? FindNext(_focused, direction) ?? _focused;
            Remember();
        }
        _cursor = _focused.Hitbox.Center.ToVector2();
    }

    static void Remember() {
        if (_focused is not null && !_freeCursor) _remembered[_page] = _focused.Hitbox.Center;
    }

    static bool IsSelectable(UIElement element) {
        if (!element.IsVisible || element.IgnoreMouseInteractions || !element.IsInteractable || element.Hitbox.Width <= 0 || element.Hitbox.Height <= 0) return false;
        if (element.OnLeftClick is null && element.OnLeftDown is null && element is not (SliderRow or UITextInput)) return false;
        var center = element.Hitbox.Center;
        // what is under something else can't be clicked
        return WindowUtils.ScreenRect.Contains(center) && UIElement.AllUIElements.Contains(element) && UIElement.GetElementsAt(center.ToVector2(), true).Contains(element);
    }

    static List<UIElement> FindAll() => [.. UIElement.AllUIElements.ToArray().Where(IsSelectable)];

    static UIElement? FindFirst() {
        var all = FindAll();
        if (_remembered.TryGetValue(_page, out var center) && all.Find(e => e.Hitbox.Contains(center)) is { } remembered) return remembered;
        return all.Find(e => e == GameUI.ResumeButton || e == MainMenuUI.PlayButton || e == MainMenuUI.PlayButton_SinglePlayer)
            ?? all.Find(e => MainMenuUI.campaignNames.Contains(e) && e is UITextButton { Text: "Vanilla" })
            ?? all.Find(e => MainMenuUI.campaignNames.Contains(e))
            ?? all.Where(e => e is SettingRow or SliderRow or ModifierRow or ModEntryCard).OrderBy(e => e.Hitbox.X).ThenBy(e => e.Hitbox.Y).FirstOrDefault()
            ?? all.OrderBy(e => e.Hitbox.Y).ThenBy(e => e.Hitbox.X).FirstOrDefault();
    }

    /// <summary>The closest element in a direction. Up and down go around when there is nothing left.</summary>
    static UIElement? FindNext(UIElement from, Point direction) {
        // turned so that the direction is always "to the right"
        (float Near, float Far, float Low, float High) Turn(Rectangle box) =>
            direction.X > 0 ? (box.Left, box.Right, box.Top, box.Bottom)
            : direction.X < 0 ? (-box.Right, -box.Left, box.Top, box.Bottom)
            : direction.Y > 0 ? (box.Top, box.Bottom, box.Left, box.Right)
            : (-box.Bottom, -box.Top, box.Left, box.Right);

        var start = Turn(from.Hitbox);
        UIElement? best = null, around = null;
        float bestScore = float.MaxValue, aroundNear = start.Near;
        foreach (var element in FindAll()) {
            if (element == from) continue;
            var box = Turn(element.Hitbox);
            float aside = Math.Max(0f, Math.Max(box.Low - start.High, start.Low - box.High));
            if (direction.Y != 0 && aside <= 0f && box.Near < aroundNear) {
                aroundNear = box.Near;
                around = element;
            }
            // it must be past this one, not only a little further
            if ((box.Near + box.Far) / 2f <= start.Far) continue;
            // columns come before distance: "down" must not jump to the next one
            float score = Math.Max(0f, box.Near - start.Far) + aside * 3f + (direction.Y != 0 && aside > 0f ? 10000f : 0f) + Math.Abs(box.Low + box.High - start.Low - start.High) * 0.05f;
            if (score >= bestScore) continue;
            bestScore = score;
            best = element;
        }
        return best ?? around;
    }

    #endregion

    /// <summary>The outline of the selected element, and what the buttons do.</summary>
    public static void Draw(SpriteBatch spriteBatch) {
        if (!IsEngaged || CampaignCompleteUI.IsViewingResults || MainMenuUI.IsActive && IntermissionSystem.TimeBlack > 0f) return;

        if (!_freeCursor && _settle <= 0 && _focused is { IsVisible: true }) {
            var box = _focused.Hitbox;
            box.Inflate(UIStyle.Px(5f), UIStyle.Px(5f));
            int edge = UIStyle.Px(4f);
            void Side(int x, int y, int width, int height) => UIStyle.Fill(spriteBatch, new Rectangle(x, y, width, height), Color.Gold);
            Side(box.X, box.Y, box.Width, edge);
            Side(box.X, box.Bottom - edge, box.Width, edge);
            Side(box.X, box.Y, edge, box.Height);
            Side(box.Right - edge, box.Y, edge, box.Height);
        }

        var state = MainMenuUI.MenuState;
        bool inMainMenu = MainMenuUI.IsActive;
        bool hasValues = _focused is SettingRow or ModifierRow or MainMenuUI.VersusTeamChip;
        var help = new List<string> {
            hasValues && !_freeCursor ? Tr("A / Croix : valeur suivante", "A / Cross: next value") : Tr("A / Croix : choisir", "A / Cross: select")
        };
        if (hasValues && !_freeCursor) help.Add(Tr("X / Carré : précédente", "X / Square: previous"));
        if (_focused is SliderRow && !_freeCursor) help.Add(Tr("Gauche / droite : régler", "Left / right: adjust"));
        if (SettingsUI.IsOpen || inMainMenu && state == MainMenuUI.UIState.Modifiers && MainMenuUI.ModifiersPageCount > 1) help.Add(Tr("L / R : page", "L / R: page"));
        else if (inMainMenu && state == MainMenuUI.UIState.Campaigns) help.Add(Tr("L / R : mission de départ", "L / R: first mission"));
        if (InLevelEditor) help.Add(Tr("Start : pause", "Start: pause"));
        else if (inMainMenu && state == MainMenuUI.UIState.PrimaryMenu) help.Add(Tr("B / Rond (maintenir) : laisser sa place", "B / Circle (hold): leave"));
        else help.Add(Tr("B / Rond : retour", "B / Circle: back"));

        // the window of the mods is on the left, and goes down to the bottom
        float x = inMainMenu && state == MainMenuUI.UIState.ModsMenu ? 1400f : 960f;
        DrawUtils.DrawStringWithBorder(spriteBatch, FontGlobals.RebirthFont, string.Join("     ", help), new Vector2(x, 1054f).ToResolution(), Color.White, Color.Black,
            new Vector2(0.7f).ToResolution(), 0f, Anchor.Center);
    }
}
