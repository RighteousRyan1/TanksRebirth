using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using System.Linq;
using TanksRebirth.Enums;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.RebirthUtils;
using TanksRebirth.GameContent.Speedrunning;
using TanksRebirth.GameContent.Systems;
using TanksRebirth.GameContent.Systems.LevelSystem;
using TanksRebirth.GameContent.Tanks;
using TanksRebirth.GameContent.UI.LevelEditor;
using TanksRebirth.GameContent.UI.MainMenu;
using TanksRebirth.Internals.Common;
using TanksRebirth.Internals.Common.Framework.Audio;
using TanksRebirth.Internals.Common.Framework.Input;
using TanksRebirth.Internals.Common.GameUI;
using TanksRebirth.Internals.Common.Utilities;
using TanksRebirth.Internals.UI;
using TanksRebirth.Net;

namespace TanksRebirth.GameContent.UI;

// holy fucking shit. this class is beyond horrid. organize ts

#pragma warning disable 
public static class GameUI {
    // this will be put somewhere else at some point istg
    /// <summary>The next (dir = 1) or previous (dir = -1) entry, wrapping around. Unknown values start from the first entry.</summary>
    internal static T Cycle<T>(T[] values, T current, int dir) {
        var index = Array.IndexOf(values, current);
        if (index < 0)
            return values[0];
        return values[((index + dir) % values.Length + values.Length) % values.Length];
    }
    internal static float NearestOf(float[] values, float value) => values.OrderBy(v => MathF.Abs(v - value)).First();
    internal static int NearestOf(int[] values, int value) => values.OrderBy(v => Math.Abs(v - value)).First();
    internal static string OnOff(bool value) => TankGame.GameLanguage.GetEnablement(value);
    // ^^^ IGNORE!!!!!

    public static bool InOptions { get; set; }

    public static Keybind Pause = new("Pause", Keys.Escape);

    public static UITextButton ResumeButton;
    public static UITextButton RestartButton;
    public static UITextButton OptionsButton;
    public static UITextButton QuitButton;

    public static UITextButton KeyboardPlayerButton;

    public static UITextButton VolumeButton;
    public static UITextButton GraphicsButton;
    public static UITextButton ControlsButton;
    public static UITextButton BackButton;

    public static UIElement[] menuElements;
    public static UIElement[] graphicsElements;

    public static bool Paused { get; set; } = false;

    static int _delay;

    static float _gpuSettingsOffset = 0f;

    // TODO: make rect scissor work -> get powerups to be pickupable
    static bool _initialized;

    internal static Vector2 QuitButtonSize = new(500, 150);
    internal static Vector2 OptionsButtonSize = new(500, 150);

    internal const float QUIT_BUTTON_Y = 850;
    internal const float OPTIONS_BUTTON_Y = 600;
    // the main menu shows smaller versions of these buttons, moved a little
    internal const float MENU_QUIT_BUTTON_Y = QUIT_BUTTON_Y - 50;
    internal const float MENU_OPTIONS_BUTTON_Y = OPTIONS_BUTTON_Y + 75;

    internal static Vector2 QuitButtonPos = new(700, QUIT_BUTTON_Y);
    internal static Vector2 OptionsButtonPos = new(700, OPTIONS_BUTTON_Y);

    internal static void Initialize() {
        if (_initialized) {
            foreach (var field in typeof(GameUI).GetFields()) {
                if (field.GetValue(null) is UIElement element) {
                    element.Remove();
                    field.SetValue(null, null);
                }
            }
        }
        _initialized = true;
        var ttColor = Color.LightGray;
        var font = FontGlobals.RebirthFont;

        ResumeButton = new(TankGame.GameLanguage.General.Resume, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        ResumeButton.SetDimensions(() => new Vector2(700, 100).ToResolution(), () => new Vector2(500, 150).ToResolution());
        ResumeButton.OnLeftClick = (uiElement) => Pause.Fire();

        RestartButton = new(TankGame.GameLanguage.General.StartOver, font, Color.WhiteSmoke) {
            IsVisible = false,
        };
        RestartButton.SetDimensions(() => new Vector2(700, 350).ToResolution(), () => new Vector2(500, 150).ToResolution());
        RestartButton.OnLeftClick = (uiElement) => StartOver();

        OptionsButton = new(TankGame.GameLanguage.Menu.Options, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        OptionsButton.SetDimensions(() => OptionsButtonPos.ToResolution(), () => OptionsButtonSize.ToResolution());
        OptionsButton.OnLeftClick = (uiElement) => {
            _delay = 1;
            InOptions = true;

            ResumeButton.IsVisible = false;
            RestartButton.IsVisible = false;
            QuitButton.IsVisible = false;
            OptionsButton.IsVisible = false;

            SetSettingsUIVisibility(true);

            MainMenuUI.MenuState = MainMenuUI.UIState.Settings;

            if (MainMenuUI.IsActive) {
                MainMenuUI.PlayButton.IsVisible = false;
            }
        };

        VolumeButton = new(TankGame.GameLanguage.Menu.Volume, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        VolumeButton.SetDimensions(() => new Vector2(700, 100).ToResolution(), () => new Vector2(500, 150).ToResolution());
        VolumeButton.OnLeftClick = (uiElement) => SettingsUI.Show(SettingsUI.Audio);

        GraphicsButton = new(TankGame.GameLanguage.Menu.Graphics, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        GraphicsButton.SetDimensions(() => new Vector2(700, 350).ToResolution(), () => new Vector2(500, 150).ToResolution());
        GraphicsButton.OnLeftClick = (uiElement) => SettingsUI.Show(SettingsUI.Video);

        ControlsButton = new(TankGame.GameLanguage.Menu.Controls, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        ControlsButton.SetDimensions(() => new Vector2(700, 600).ToResolution(), () => new Vector2(500, 150).ToResolution());
        ControlsButton.OnLeftClick = (uiElement) => SettingsUI.Show(SettingsUI.Controls);

        QuitButton = new(TankGame.GameLanguage.Menu.Quit, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        QuitButton.SetDimensions(() => QuitButtonPos.ToResolution(), () => QuitButtonSize.ToResolution());
        QuitButton.OnLeftClick = (ui) => {
            QuitOut();
        };

        BackButton = new(TankGame.GameLanguage.Menu.Back, font, Color.WhiteSmoke) {
            IsVisible = false
        };
        // smaller in the main menu. never write to its Size: the clicks would use another height than the one drawn
        BackButton.SetDimensions(() => new Vector2(700, 850).ToResolution(), () => new Vector2(500, MainMenuUI.IsActive ? 75 : 150).ToResolution());
        BackButton.OnLeftClick = (uiElement) => HandleBackButton();

        KeyboardPlayerButton = new($"{TankGame.GameLanguage.Settings.KeyboardPlayer}: {PlayerID.GetLocalizedPlayerColorName(PlayerTank.KbPlayer)}", font, Color.WhiteSmoke) {
            IsVisible = false
        };
        KeyboardPlayerButton.SetDimensions(() => new Vector2(WindowUtils.WindowWidth - 300.ToResolutionX(), 10.ToResolutionY()), () => new Vector2(250, 50).ToResolution());
        KeyboardPlayerButton.OnLeftClick = (ui) => {
            LocalPlayers.SetKeyboardPlayer(PlayerTank.KbPlayer + 1 >= PlayerTank.NumLocalPlayers ? LocalPlayers.NO_KEYBOARD : PlayerTank.KbPlayer + 1);

            KeyboardPlayerButton.Text = $"{TankGame.GameLanguage.Settings.KeyboardPlayer}: {PlayerID.GetLocalizedPlayerColorName(PlayerTank.KbPlayer)}";
        };

        // MainMenuUI.Initialize();

        SettingsUI.Initialize();
        VolumeUI.Initialize();
        GraphicsUI.Initialize();
        GameplayUI.Initialize();
        ControlsUI.Initialize();
        PostInitialize();
    }

    /// <summary>Opens (on the last used page) or closes the settings window, with the Back button under it.</summary>
    public static void SetSettingsUIVisibility(bool visible) {
        if (visible)
            SettingsUI.Open();
        else
            SettingsUI.Close();
        BackButton.IsVisible = visible;
    }

    public static void QuitOut(bool netSent = false) {
        if (!MainMenuUI.IsActive) {
            // if a non-host client tries quitting, deny them
            if (!netSent && Client.IsConnected() && !Client.IsHost()) {
                ChatSystem.SendMessage("Only the host can quit the campaign!", Color.Red);
                SoundPlayer.SoundError();
                return;
            }
            if (!netSent) Client.SendQuit();

            foreach (var elem in MainMenuUI.campaignNames) elem?.Remove();
            MainMenuUI.campaignNames.Clear();

            // LOL: fuck it it's a funny bug, leave it in.
            IntermissionSystem.ShouldDrawBanner = false;
            IntermissionSystem.ShouldDrawBonusBanner = false;
            IntermissionSystem.BlackAlpha = 0f;
            IntermissionSystem.Alpha = 0f;

            IntermissionSystem.BonusLifeAnimator?.Restart();
            IntermissionSystem.BonusLifeAnimator?.Stop();
            IntermissionSystem.IntermissionAnimator?.Restart();
            IntermissionSystem.IntermissionAnimator?.Stop();

            MainMenuUI.Open();
            if (LevelEditorUI.IsActive) {
                LevelEditorUI.Close(true);
                LevelEditorUI.IsEditing = false;
            }
        }
        else {
            TankGame.Quit();
        }
    }

    // this could probably be in a better place than GameUI.... modders might struggle to find it
    /// <summary>Starts the campaign over from the mission it was started on, with the starting lives and fresh stats.</summary>
    /// <param name="netSent">Whether this came from the host over the network.</param>
    public static void StartOver(bool netSent = false) {
        if (MainMenuUI.IsActive || CampaignCompleteUI.IsViewingResults)
            return;

        // if a non-host client tries starting over, deny
        if (!netSent && Client.IsConnected() && !Client.IsHost()) {
            ChatSystem.SendMessage("Only the host can start the campaign over!", Color.Red);
            SoundPlayer.SoundError();
            return;
        }
        if (!netSent) Client.SendStartOver();

        // close the pause menu without resuming the music
        Paused = false;
        ResumeButton.IsVisible = false;
        RestartButton.IsVisible = false;
        QuitButton.IsVisible = false;
        OptionsButton.IsVisible = false;
        TankMusicSystem.StopAll();

        if (VersusMode.VersusMatch.IsActive) {
            VersusMode.VersusMatch.Restart();
            return;
        }

        // freeze everything while the intermission fades in
        IntermissionSystem.IsAwaitingNewMission = true;
        CampaignGlobals.InMission = false;
        foreach (var tank in GameHandler.AllTanks) {
            if (tank is null) continue;
            tank.Velocity = Vector2.Zero;
            tank.Physics.LinearVelocity = Vector2.Zero;
        }

        // back to how the campaign began
        for (int i = 0; i < PlayerTank.Lives.Length; i++)
            PlayerTank.Lives[i] = PlayerTank.StartingLives;
        for (int i = 0; i < PlayerTank.KillCounts.Length; i++)
            PlayerTank.KillCounts[i] = 0;
        PlayerTank.TankKills.Clear();
        PlayerTank.PlayerStatistics = default;
        // a new one starts with the first mission
        Speedrun.CurrentSpeedrun = null;

        // should probably have a MissionEndContext for misc things
        IntermissionHandler.LastResult = (MissionEndContext)(-1);
        IntermissionSystem.ShouldDrawBanner = true;
        IntermissionSystem.ShouldDrawBonusBanner = false;
        IntermissionSystem.BonusLifeAnimator?.Restart();
        IntermissionSystem.BonusLifeAnimator?.Stop();

        // a level editor playtest restarts the mission being tested
        var missionId = CampaignGlobals.ShouldMissionsProgress ? MainMenuUI.MissionCheckpoint : CampaignGlobals.LoadedCampaign.CurrentMissionId;
        CampaignGlobals.LoadedCampaign.LoadMission(missionId);

        SceneManager.ClearTankTracks();

        // the intermission sets the mission up once the screen is covered
        IntermissionSystem.InitializeCountdowns();
        IntermissionSystem.TimeBlack =IntermissionSystem.DEF_TIMEBLACK;
        IntermissionSystem.BeginOperation(IntermissionHandler.DEF_INTERMISSION_TIME);
    }
    static void PostInitialize() {
        Pause.OnPress = () => {
            if (CampaignCompleteUI.IsViewingResults)
                return;
            if (InOptions) {
                HandleBackButton(escape: true);
                return;
            }
            else if (!MainMenuUI.IsActive) {
                Paused = !Paused;

                if (CampaignGlobals.InMission) {
                    if (Paused)
                        TankMusicSystem.PauseAll();
                    else
                        TankMusicSystem.ResumeAll();
                }

                if (Paused)
                    IntermissionSystem.TryPauseAll();
                else
                    IntermissionSystem.TryResumeAll();
            }

            ResumeButton.IsVisible = Paused;
            RestartButton.IsVisible = Paused;
            QuitButton.IsVisible = Paused;
            OptionsButton.IsVisible = Paused;
        };

        menuElements =
        [
            ResumeButton,
            RestartButton,
            QuitButton,
            OptionsButton,
            VolumeButton,
            GraphicsButton,
            ControlsButton,
            BackButton,

            GraphicsUI.VSyncBtn,
            GraphicsUI.PPLButton,
            GraphicsUI.WinKindBtn,
            GraphicsUI.ResBtn,
            GameplayUI.MenuGameplayBtn,
            GameplayUI.FadeTracksBtn,
            VolumeUI.MusicVolume,
            VolumeUI.EffectsVolume,
            VolumeUI.AmbientVolume
        ];
        graphicsElements =
        [
            GraphicsUI.VSyncBtn,
            GraphicsUI.PPLButton,
            GraphicsUI.WinKindBtn,
            GraphicsUI.ResBtn
        ];
        foreach (UIElement button in graphicsElements) {
            // button.HasScissor = true;
            // button.Scissor = () => new(0, (int)(WindowUtils.WindowHeight * 0.05f), WindowUtils.WindowWidth, (int)(WindowUtils.WindowHeight * 0.7f));
            button.OnMouseOver = (uiElement) => { SoundPlayer.PlaySoundInstance("Assets/sounds/menu/menu_tick.ogg", SoundContext.Effect); };
        }
        foreach (var e in menuElements)
            e.OnMouseOver = (uiElement) => { SoundPlayer.PlaySoundInstance("Assets/sounds/menu/menu_tick.ogg", SoundContext.Effect); };

        // UIElement.ResizeAndRelocate();
    }

    // 7/7/25 - WHAT THE FUCK IS THIS SHIT.
    // TODO: pls get arctan to finish the rewrite
    // TODO: arctan is fucking ignoring me

    // todo: ui states/screens/panels/whatever
    // anti-sigma code
    static void HandleBackButton(bool escape = false) {
        if (!_initialized)
            return;

        if (SettingsUI.IsOpen) {
            if (escape && ControlsUI.InputLocked)
                return;
            SetSettingsUIVisibility(false);
            KeyboardPlayerButton.IsVisible = false;

            if (MainMenuUI.IsActive) {
                MainMenuUI.MenuState = MainMenuUI.UIState.PrimaryMenu;
                MainMenuUI.PlayButton.IsVisible = true;
                OptionsButton.IsVisible = true;
                QuitButton.IsVisible = true;
            }
            else {
                InOptions = false;
                ResumeButton.IsVisible = true;
                RestartButton.IsVisible = true;
                OptionsButton.IsVisible = true;
                QuitButton.IsVisible = true;
            }
            return;
        }

        if (MainMenuUI.MenuState == MainMenuUI.UIState.Cosmetics) {
            MainMenuUI.MenuState = MainMenuUI.UIState.PlayList;
            CosmeticsUI.LeaveMenu();
        }
        if (MainMenuUI.MenuState == MainMenuUI.UIState.StatsMenu)
            MainMenuUI.MenuState = MainMenuUI.UIState.PrimaryMenu;

        if (MainMenuUI.IsActive && MainMenuUI.MenuState == MainMenuUI.UIState.Versus) {
            MainMenuUI.MenuState = MainMenuUI.UIState.PlayList;
            return;
        }

        // WHAT THE HELL IS THIS CODE????
        if (MainMenuUI.IsActive) {
            if (MainMenuUI.PlayButton.IsVisible)
                return;
            if (MainMenuUI.campaignNames.Count > 0) {
                foreach (var elem in MainMenuUI.campaignNames)
                    elem.Remove();
                MainMenuUI.MenuState = MainMenuUI.UIState.PlayList;

                MainMenuUI.campaignNames.Clear();
            }
            else if (MainMenuUI.PlayButton_SinglePlayer.IsVisible) {
                MainMenuUI.PlayButton.IsVisible = true;
                OptionsButton.IsVisible = true;
                QuitButton.IsVisible = true;

                BackButton.IsVisible = false;

                MainMenuUI.MenuState = MainMenuUI.UIState.PrimaryMenu;
            }

            else if (MainMenuUI.ConnectToServerButton.IsVisible || MainMenuUI.DisconnectButton.IsVisible) {
                MainMenuUI.MenuState = MainMenuUI.UIState.PlayList;
            }
            if (MainMenuUI.ModifiersOpen) {
                MainMenuUI.MenuState = MainMenuUI.UIState.PlayList;
            }
        }
        else {
            InOptions = false;
            VolumeUI.HideAll();
            BackButton.IsVisible = false;
            VolumeButton.IsVisible = false;
            GraphicsButton.IsVisible = false;
            ControlsButton.IsVisible = false;
        }

        // UIElement.ResizeAndRelocate();
    }

    // i swear these are present elsewhere in the codebase

    public static void UpdateButtons() {
        if (!_initialized)
            return;

        SettingsUI.Update();

        if (!MainMenuUI.IsActive)
            TankMusicSystem.UpdateVolume();

        if (_delay > 0 && !InputUtils.MouseLeft)
            _delay--;
    }
}