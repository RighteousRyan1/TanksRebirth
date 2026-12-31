using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.Globals.Assets;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.Systems.Coordinates;
using TanksRebirth.GameContent.Tanks;
using TanksRebirth.GameContent.VersusMode;
using TanksRebirth.Internals.Common.Framework.Audio;
using TanksRebirth.Internals.Common.GameUI;
using TanksRebirth.Internals.Common.Utilities;
using TanksRebirth.Internals.UI;
using static TanksRebirth.GameContent.VersusMode.VersusText;

namespace TanksRebirth.GameContent.UI.MainMenu;

/// <summary>The rules of a local versus match.</summary>
public static partial class MainMenuUI {
    // virtual coordinates (1920x1080). the list of players is on the left of the window
    const float VS_X = 376f, VS_Y = 24f, VS_W = 1520f, VS_H = 806f;
    const float VS_COLUMN_W = 720f, VS_LEFT = VS_X + 30f, VS_RIGHT = VS_X + VS_W - 30f - VS_COLUMN_W;
    const float VS_ROWS_Y = 112f, VS_ROW_H = 50f, VS_ROW_STEP = 54f, VS_TEAMS_Y = 560f, VS_CHIP_W = 170f;

    public static UITextButton PlayButton_Versus;
    static readonly List<UIElement> _versusElements = [];
    static readonly List<UIElement> _versusChips = [];
    static uint _versusOpenedAt;
    static string? _versusProblem;

    static VersusSettings Versus => TankGame.Settings.Versus;

    static void InitializeVersus(SpriteFontBase font) {
        foreach (var element in _versusElements.Concat(_versusChips)) element.Remove();
        _versusElements.Clear();
        _versusChips.Clear();
        Versus.Sanitize();

        PlayButton_Versus = new(Tr("Joueur contre joueur", "Local Versus"), font, Color.WhiteSmoke) {
            IsVisible = false,
            Tooltip = Tr("Affrontez-vous à plusieurs sur le même écran.", "Fight each other on the same screen."),
            OnLeftClick = _ => OpenVersus()
        };
        PlayButton_Versus.SetDimensions(() => new Vector2(700, 530).ToResolution(), () => new Vector2(500, 50).ToResolution());

        AddVersusElement(new VersusWindow(), VS_X, VS_Y, VS_W, VS_H);

        int row = 0;
        void Left(string label, string description, Func<string> value, Action<int> step, Func<bool>? enabled = null)
            => AddVersusRow(VS_LEFT, row++, label, description, value, step, enabled);

        Left(Tr("Mode", "Mode"), "", () => ModeName(Versus.Mode),
            dir => Versus.Mode = GameUI.Cycle(Enum.GetValues<VersusModeKind>(), Versus.Mode, dir));
        Left(Tr("Équipes", "Teams"), Tr("Chacun pour soi, ou en équipes. Cliquez sur un joueur en bas pour changer son équipe.", "Free for all, or teams. Click a player below to change their team."),
            () => Versus.HasTeams ? Tr($"{Versus.Teams} équipes", $"{Versus.Teams} teams") : Tr("Chacun pour soi", "Free for all"),
            dir => Versus.SetTeams(GameUI.Cycle(VersusSettings.TeamChoices, Versus.Teams, dir)));
        Left(Tr("Objectif", "Goal"), Tr("Le score qui termine la manche.", "The score that ends the round."), DescribeGoal, StepGoal,
            () => Versus.Mode is not (VersusModeKind.LastStanding or VersusModeKind.Arsenal));
        Left(Tr("Vies", "Lives"), Tr("Les vies de chaque joueur pour une manche.", "The lives of each player for one round."),
            () => Versus.LivesPerRound == 0 ? Tr("Illimitées", "Unlimited") : Versus.LivesPerRound.ToString(), StepLives);
        Left(Tr("Temps", "Time"), Tr("La durée d'une manche. En cas d'égalité : mort subite !", "The length of a round. A tie leads to sudden death!"),
            () => Versus.Minutes == 0 ? Tr("Illimité", "Unlimited") : $"{Versus.Minutes} min",
            dir => Versus.Minutes = GameUI.Cycle(VersusSettings.MinutesChoices, Versus.Minutes, dir));
        Left(Tr("Manches", "Rounds"), Tr("Le nombre de manches à gagner pour remporter la partie.", "How many rounds to win for the match."),
            () => Versus.Rounds == 1 ? Tr("1 gagnante", "First to 1") : Tr($"{Versus.Rounds} gagnantes", $"First to {Versus.Rounds}"),
            dir => Versus.Rounds = GameUI.Cycle(VersusSettings.RoundsChoices, Versus.Rounds, dir));
        Left(Tr("Bonus", "Bonuses"), Tr("Vitesse, invisibilité, obus téléguidés et boucliers apparaissent dans l'arène.", "Speed, invisibility, homing shells and shields show up in the arena."),
            () => GameUI.OnOff(Versus.Bonuses), _ => Versus.Bonuses = !Versus.Bonuses);
        Left(Tr("Tir allié", "Friendly fire"), Tr("Si les équipiers peuvent se détruire entre eux.", "Whether teammates can destroy each other."),
            () => GameUI.OnOff(Versus.FriendlyFire), _ => Versus.FriendlyFire = !Versus.FriendlyFire, () => Versus.HasTeams);

        AddVersusRow(VS_RIGHT, 0, Tr("Arme", "Weapon"), "", () => WeaponName(Versus.Mode == VersusModeKind.Arsenal ? VersusWeapon.Classic : Versus.Weapon),
            dir => Versus.Weapon = GameUI.Cycle(Enum.GetValues<VersusWeapon>(), Versus.Weapon, dir), () => Versus.Mode != VersusModeKind.Arsenal);
        AddVersusRow(VS_RIGHT, 1, Tr("Arène", "Arena"), Tr("Les blocs clairs sont en liège : les explosions les détruisent. Les ronds violets sont des téléporteurs.", "Light blocks are cork: explosions destroy them. Purple dots are teleporters."),
            () => ArenaName(Versus.Arena), dir => {
                int count = VersusArena.All.Length + 2;
                Versus.Arena = ((Versus.Arena + 1 + dir) % count + count) % count - 1;
            });

        for (int i = 0; i < GameHandler.MAX_PLAYERS; i++) {
            int player = i;
            var chip = new VersusTeamChip(player) {
                IsVisible = false,
                OnLeftClick = _ => StepTeam(player, 1),
                OnRightClick = _ => StepTeam(player, -1)
            };
            chip.SetDimensions(() => new Vector2(VS_LEFT + player * (VS_CHIP_W + 14f), VS_TEAMS_Y + 42f).ToResolution(), () => new Vector2(VS_CHIP_W, 52f).ToResolution());
            _versusChips.Add(chip);
        }

        var start = new UITextButton(Tr("Jouer !", "Start!"), font, Color.Gold) {
            IsVisible = false,
            OnMouseOver = _ => SettingsUI.PlayTick(),
            OnLeftClick = _ => {
                if (IsVersusReady) TryStartVersus();
            }
        };
        AddVersusElement(start, VS_X + VS_W / 2f - 200f, 758f, 400f, 58f);
    }

    static void AddVersusElement(UIElement element, float x, float y, float width, float height) {
        element.SetDimensions(() => new Vector2(x, y).ToResolution(), () => new Vector2(width, height).ToResolution());
        element.IsVisible = false;
        _versusElements.Add(element);
    }

    static void AddVersusRow(float x, int row, string label, string description, Func<string> value, Action<int> step, Func<bool>? enabled = null)
        => AddVersusElement(new SettingRow(label, description, value, dir => {
            if (!IsVersusReady) return;
            _versusProblem = null;
            step(dir);
        }, enabled), x, VS_ROWS_Y + row * VS_ROW_STEP, VS_COLUMN_W, VS_ROW_H);

    // the click that opened the page must not also change a rule
    static bool IsVersusReady => RuntimeData.UpdateCount - _versusOpenedAt > 5 && !VersusMatch.IsActive;

    public static void OpenVersus() {
        _versusOpenedAt = RuntimeData.UpdateCount;
        _versusProblem = null;
        GameUI.BackButton.IsVisible = true;
        MenuState = UIState.Versus;
    }

    /// <summary>Starts the match, or shows why it can't.</summary>
    public static void TryStartVersus() {
        _versusProblem = VersusMatch.FindProblem();
        if (_versusProblem is not null) {
            SoundPlayer.SoundError();
            return;
        }
        _musicFading = true;
        VersusMatch.Start();
    }

    static void SetVersusVisibility(bool visible) {
        PlayButton_Versus.IsVisible = MenuState == UIState.PlayList;
        foreach (var element in _versusElements) element.IsVisible = visible;
        foreach (var chip in _versusChips) chip.IsVisible = visible && Versus.HasTeams;
    }

    static string DescribeGoal() => Versus.Mode switch {
        VersusModeKind.LastStanding => Tr("Survivre", "Survive"),
        VersusModeKind.Arsenal => Tr($"{Versus.Target} armes", $"{Versus.Target} weapons"),
        VersusModeKind.Hunt => Tr($"{Versus.KillTarget} points", $"{Versus.KillTarget} points"),
        _ => Tr($"{Versus.SecondsTarget} secondes", $"{Versus.SecondsTarget} seconds")
    };

    static void StepGoal(int dir) {
        if (Versus.Mode == VersusModeKind.Hunt) Versus.KillTarget = GameUI.Cycle(VersusSettings.KillChoices, Versus.KillTarget, dir);
        else Versus.SecondsTarget = GameUI.Cycle(VersusSettings.SecondsChoices, Versus.SecondsTarget, dir);
    }

    static void StepLives(int dir) {
        // a survival without limited lives would never end
        var choices = Versus.Mode == VersusModeKind.LastStanding ? VersusSettings.LivesChoices[1..] : VersusSettings.LivesChoices;
        int lives = GameUI.Cycle(choices, Versus.LivesPerRound, dir);
        if (Versus.Mode != VersusModeKind.LastStanding) Versus.LimitedLives = lives > 0;
        if (lives > 0) Versus.Lives = lives;
    }

    static void StepTeam(int player, int dir) {
        if (!IsVersusReady || !Versus.HasTeams) return;
        _versusProblem = null;
        Versus.PlayerTeams[player] = (Versus.PlayerTeams[player] + dir + Versus.Teams) % Versus.Teams;
        SettingsUI.PlayTick();
    }

    static string ArenaName(int arena) => arena == VersusSettings.RANDOM_ARENA ? Tr("Surprise", "Surprise")
        : arena < VersusArena.All.Length ? VersusArena.All[arena].Name : Tr("Générée au hasard", "Randomly built");

    static string DescribeVersus() {
        var mouse = MouseUtils.MousePosition;
        int row = _versusElements.OfType<SettingRow>().ToList().FindIndex(r => r.Hitbox.Contains(mouse));
        var hovered = row < 0 ? null : _versusElements.OfType<SettingRow>().ElementAt(row);
        if (hovered is not null && hovered.Description != "") return hovered.Description;
        // the weapon and the mode describe the current choice
        return hovered is not null && row > 0 && Versus.Mode != VersusModeKind.Arsenal ? WeaponDescription(Versus.Weapon) : ModeDescription(Versus.Mode);
    }

    /// <summary>The background, the plan of the arena and the description.</summary>
    sealed class VersusWindow : UIElement {
        public VersusWindow() => IgnoreMouseInteractions = true;

        public override void DrawSelf(SpriteBatch spriteBatch) {
            UIStyle.Window(spriteBatch, Hitbox);
            Section(spriteBatch, VS_LEFT, 54f, VS_COLUMN_W, VS_ROWS_Y + 8 * VS_ROW_STEP + 2f, Tr("Règles", "Rules"));
            Section(spriteBatch, VS_RIGHT, 54f, VS_COLUMN_W, VS_ROWS_Y + 8 * VS_ROW_STEP + 2f, Tr("Arène", "Arena"));
            DrawPlan(spriteBatch);

            if (Versus.HasTeams)
                Text(spriteBatch, Tr("Équipes : cliquez sur un joueur pour le changer", "Teams: click a player to switch them"), new(VS_X + VS_W / 2f, VS_TEAMS_Y + 22f), Color.White, 0.7f);
            Text(spriteBatch, _versusProblem ?? DescribeVersus(), new(VS_X + VS_W / 2f, 716f), _versusProblem is null ? Color.White : Color.Orange, 0.8f);
        }

        static void Section(SpriteBatch spriteBatch, float x, float y, float width, float bottom, string title) {
            var header = Area(x, y, width, 46f);
            UIStyle.Section(spriteBatch, header, (int)bottom.ToResolutionY());
            var size = FontGlobals.RebirthFont.MeasureString(title);
            spriteBatch.DrawString(FontGlobals.RebirthFont, title, new Vector2(header.X + 16f.ToResolutionX(), header.Center.Y), UIStyle.Ink,
                new Vector2(0.85f).ToResolution(), 0f, new Vector2(0f, size.Y / 2f));
        }

        static void DrawPlan(SpriteBatch spriteBatch) {
            const float CELL = 18.5f, WIDTH = CELL * MapGrid.STD_WIDTH, HEIGHT = CELL * MapGrid.STD_HEIGHT;
            float left = VS_RIGHT + (VS_COLUMN_W - WIDTH) / 2f, top = VS_ROWS_Y + 2 * VS_ROW_STEP + 4f;
            UIStyle.Fill(spriteBatch, Area(left - 5f, top - 5f, WIDTH + 10f, HEIGHT + 10f), new Color(60, 38, 20));
            UIStyle.Fill(spriteBatch, Area(left, top, WIDTH, HEIGHT), new Color(196, 160, 104));

            if (Versus.Arena < 0 || Versus.Arena >= VersusArena.All.Length) {
                Text(spriteBatch, "?", new(left + WIDTH / 2f, top + HEIGHT / 2f), Color.White, 4f);
                return;
            }
            var arena = VersusArena.All[Versus.Arena];
            for (int x = 0; x < MapGrid.STD_WIDTH; x++) {
                for (int y = 0; y < MapGrid.STD_HEIGHT; y++) {
                    var (color, inset) = arena[x, y] switch {
                        '#' => (new Color(110, 66, 30), 0.5f),
                        'x' => (new Color(236, 212, 160), 0.5f),
                        'o' => (new Color(40, 28, 18), 1.5f),
                        'T' => (Color.MediumPurple, 2f),
                        'S' => (Color.White * 0.55f, 6f),
                        _ => (Color.Transparent, 0f)
                    };
                    if (color.A > 0) UIStyle.Fill(spriteBatch, Area(left + x * CELL + inset, top + y * CELL + inset, CELL - inset * 2f, CELL - inset * 2f), color);
                }
            }
        }

        static Rectangle Area(float x, float y, float width, float height) {
            var from = new Vector2(x, y).ToResolution().ToPoint();
            return new Rectangle(from, new Vector2(x + width, y + height).ToResolution().ToPoint() - from);
        }

        static void Text(SpriteBatch spriteBatch, string text, Vector2 position, Color color, float scale) {
            float width = FontGlobals.RebirthFont.MeasureString(text).X;
            DrawUtils.DrawStringWithBorder(spriteBatch, FontGlobals.RebirthFont, text, position.ToResolution(), color, Color.Black,
                new Vector2(Math.Min(scale, (VS_W - 60f) / width)).ToResolution(), 0f, Anchor.Center);
        }
    }

    /// <summary>A player with the color of their team.</summary>
    internal sealed class VersusTeamChip(int player) : UIElement {
        public override void DrawSelf(SpriteBatch spriteBatch) {
            bool isPlaying = player < PlayerTank.NumLocalPlayers;
            var color = PlayerID.PlayerTankColors[Versus.PlayerTeams[player]];
            UIStyle.PillButton(spriteBatch, Hitbox, Hitbox.Contains(MouseUtils.MousePosition), isPlaying ? 1f : 0.35f, color);
            DrawUtils.DrawStringWithBorder(spriteBatch, FontGlobals.RebirthFont, $"P{player + 1}  {TeamName(Versus.PlayerTeams[player])}", Hitbox.Center.ToVector2(),
                Color.White * (isPlaying ? 1f : 0.5f), Color.Black, new Vector2(0.65f).ToResolution(), 0f, Anchor.Center);
        }
    }
}
