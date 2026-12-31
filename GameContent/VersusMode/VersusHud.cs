using FontStashSharp;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Linq;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.Globals.Assets;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.UI;
using TanksRebirth.Internals;
using TanksRebirth.Internals.Common.Utilities;

namespace TanksRebirth.GameContent.VersusMode;

/// <summary>Everything that a versus match draws over the game, in virtual coordinates (1920x1080).</summary>
public static class VersusHud {
    static SpriteBatch Batch => TankGame.SpriteRenderer;
    static VersusSettings Settings => VersusMatch.Settings;

    const float PANEL_W = 166f, PANEL_H = 150f, PANEL_SPACING = 205f, PANEL_TOP = 150f, PANEL_MARGIN = 8f;

    public static void Draw() {
        // the arena isn't there yet
        if (VersusMatch.Phase is VersusPhase.Off or VersusPhase.Loading && VersusMatch.Round == 0) return;

        for (int i = 0; i < Tanks.PlayerTank.NumLocalPlayers; i++) DrawPanel(i);
        DrawHill();
        DrawCrown();
        DrawHeader();
        if (VersusMatch.Phase == VersusPhase.Results) DrawResults();
        else DrawNews();
    }

    static void DrawPanel(int player) {
        bool isRight = player >= 4;
        var topLeft = new Vector2(isRight ? 1920f - PANEL_MARGIN - PANEL_W : PANEL_MARGIN, PANEL_TOP + player % 4 * PANEL_SPACING);
        var color = VersusMatch.ColorOf(player);
        bool isOut = VersusMatch.IsOut(player);

        GameSceneUI.Fill(topLeft + new Vector2(isRight ? PANEL_W - 8f : 0f, 0f), new Vector2(8f, PANEL_H), isOut ? Color.Lerp(color, Color.Black, 0.6f) : color);

        float left = topLeft.X + (isRight ? 10f : 18f);
        const float CONTENT_W = PANEL_W - 28f;
        var name = $"P{player + 1}";
        DrawText(name, new(left, topLeft.Y + 32f), color, 0.45f, Anchor.LeftCenter);

        bool isSurvival = Settings.Mode == VersusModeKind.LastStanding;
        var score = isSurvival ? $"×{Math.Max(VersusMatch.Lives[player], 0)}" : VersusMatch.Points[player].ToString();
        DrawText(score, new(left + CONTENT_W, topLeft.Y + 32f), Color.White, score.Length < 3 ? 0.55f : 0.42f, Anchor.RightCenter);

        if (isOut) {
            var size = FontGlobals.RebirthFontLarge.MeasureString(name) * 0.45f;
            GameSceneUI.DrawCross(new Vector2(left + size.X / 2f, topLeft.Y + 32f), new Vector2(size.X + 2f, 32f));
            return;
        }

        float respawn = VersusMatch.GetRespawnTime(player);
        if (respawn > 0f)
            DrawText(VersusText.Tr("Retour ", "Back in ") + MathF.Ceiling(respawn / 60f), new(left, topLeft.Y + 82f), Color.LightGray, 0.24f, Anchor.LeftCenter);
        else if (GameHandler.AllPlayerTanks[player] is { IsDestroyed: false } tank)
            DrawShells(player, tank, left, topLeft.Y + 82f, CONTENT_W);

        // what changes from one player to the other
        var detail = !isSurvival && VersusMatch.HasLimitedLives ? VersusText.Tr("Vies ", "Lives ") + Math.Max(VersusMatch.Lives[player], 0)
            : Settings.Mode == VersusModeKind.Arsenal || Settings.Weapon == VersusWeapon.Surprise ? VersusText.WeaponName(VersusMatch.WeaponOf(player))
            : "";
        if (detail != "") DrawText(detail, new(left, topLeft.Y + 126f), Color.White, FitScale(detail, 0.24f, CONTENT_W), Anchor.LeftCenter);
    }

    static void DrawShells(int player, Tanks.PlayerTank tank, float left, float y, float width) {
        int limit = tank.Properties.ShellLimit;
        // only mines
        if (limit == 0) {
            DrawText(VersusText.Tr("Mines ", "Mines ") + Math.Max((int)tank.Properties.MineLimit - tank.OwnedMineCount, 0), new(left, y), Color.White, 0.26f, Anchor.LeftCenter);
            return;
        }
        var shell = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/bullet_ui");
        float slot = width / Math.Max(limit, 5);
        for (int s = 0; s < limit; s++)
            DrawUtils.DrawTextureWithBorder(Batch, shell, new Vector2(left + slot * (s + 0.5f), y).ToResolution(),
                s < limit - tank.OwnedShellCount ? PlayerID.PlayerTankColorsBright[VersusMatch.SkinOf(player)] : Color.DimGray, Color.Black,
                new Vector2(slot * 0.85f / shell.Width).ToResolution(), 0f, Anchor.Center);
    }

    /// <summary>The edge of the hill over everything else, since the walls hide what is on the ground.</summary>
    static void DrawHill() {
        if (!VersusMatch.HasHill || VersusMatch.Phase is VersusPhase.Loading or VersusPhase.Results) return;
        const int DOTS = 48;
        var pixel = TextureGlobals.Pixels[Color.White];
        for (int i = 0; i < DOTS; i++) {
            float angle = (i + RuntimeData.RunTime * 0.02f) * MathHelper.TwoPi / DOTS;
            var offset = new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * VersusMatch.HILL_RADIUS;
            var position = MatrixUtils.ConvertWorldToScreen(Vector3.Zero,
                Matrix.CreateTranslation(VersusMatch.HillPosition.X + offset.X, 0f, VersusMatch.HillPosition.Y + offset.Y), CameraGlobals.GameView, CameraGlobals.GameProjection);
            Batch.Draw(pixel, position, null, Color.Black * 0.5f, 0f, pixel.Size() / 2f, new Vector2(11f).ToResolution() / pixel.Size(), default, 0f);
            Batch.Draw(pixel, position, null, VersusMatch.HillColor, 0f, pixel.Size() / 2f, new Vector2(7f).ToResolution() / pixel.Size(), default, 0f);
        }
    }

    static void DrawCrown() {
        if (!VersusMatch.HasCrown || VersusMatch.Phase is VersusPhase.Loading or VersusPhase.Results) return;
        var texture = GameResources.GetGameResource<Texture2D>("Assets/textures/versus/crown");
        var position = MatrixUtils.ConvertWorldToScreen(Vector3.Zero,
            Matrix.CreateTranslation(VersusMatch.CrownPosition.X, 11f, VersusMatch.CrownPosition.Y), CameraGlobals.GameView, CameraGlobals.GameProjection);
        bool isCarried = VersusMatch.CrownHolder >= 0;
        // above the number of the player, or floating over the ground
        float height = isCarried ? 100f : 10f + MathF.Sin(RuntimeData.RunTime * 0.08f) * 8f;
        Batch.Draw(texture, position - new Vector2(0f, height).ToResolution(), null, Color.White, 0f, texture.Size() / 2f,
            new Vector2(isCarried ? 0.42f : 0.6f).ToResolution(), default, 0f);
    }

    static void DrawHeader() {
        bool isSuddenDeath = VersusMatch.IsSuddenDeath;
        var title = VersusText.ModeName(Settings.Mode);
        if (Settings.Mode is VersusModeKind.Hunt or VersusModeKind.Hill or VersusModeKind.Crown)
            title += VersusText.Tr($" : {Settings.Target} points", $": {Settings.Target} points");
        if (Settings.Rounds > 1) title += VersusText.Tr($"   Manche {VersusMatch.Round}", $"   Round {VersusMatch.Round}");

        var time = isSuddenDeath ? VersusText.Tr("Mort subite", "Sudden death")
            : Settings.Minutes == 0 ? "" : FormatTime(VersusMatch.TimeLeft);
        if (time != "") {
            bool isUrgent = isSuddenDeath || VersusMatch.TimeLeft <= 10 * 60;
            DrawText(time, new(960f, 34f), isUrgent ? Color.Red : Color.White, 0.48f, Anchor.Center);
        }
        DrawText(title, new(960f, time == "" ? 40f : 80f), Color.Gold, 0.28f, Anchor.Center);

        if (!Settings.HasTeams) return;
        // the total of each team, on both sides of the time
        var sides = VersusMatch.Sides.ToArray();
        for (int i = 0; i < sides.Length; i++) {
            int fromCenter = i < (sides.Length + 1) / 2 ? i - (sides.Length + 1) / 2 : i - (sides.Length + 1) / 2 + 1;
            float x = 960f + fromCenter * 190f + Math.Sign(fromCenter) * 60f;
            var color = VersusMatch.ColorOfSide(sides[i]);
            DrawText(VersusMatch.ScoreOf(sides[i]).ToString(), new(x, 34f), color, 0.48f, Anchor.Center);
            DrawText(VersusMatch.NameOfSide(sides[i]), new(x, 78f), color, 0.22f, Anchor.Center);
        }
    }

    static void DrawNews() {
        float y = 1052f;
        foreach (var news in VersusMatch.News.Reverse().Take(2)) {
            DrawText(news.Text, new(960f, y), news.Color, 0.26f, Anchor.Center);
            y -= 34f;
        }
    }

    static void DrawResults() {
        GameSceneUI.Fill(Vector2.Zero, new Vector2(1920f, 1080f), Color.Black * 0.45f);

        var ranking = VersusMatch.GetRanking();
        const float WIDTH = 1060f, ROW = 62f;
        float height = 250f + ranking.Length * ROW, left = 960f - WIDTH / 2f, top = 540f - height / 2f;
        UIStyle.Window(Batch, new Rectangle((int)left.ToResolutionX(), (int)top.ToResolutionY(), (int)WIDTH.ToResolutionX(), (int)height.ToResolutionY()));

        int winner = VersusMatch.Winner;
        bool isOver = VersusMatch.IsMatchOver;
        var who = winner < 0 ? "" : VersusMatch.NameOfSide(winner);
        var title = winner < 0 ? VersusText.Tr("Égalité !", "Draw!")
            : isOver ? VersusText.Tr($"Victoire : {who} !", Settings.HasTeams ? $"{who} team wins!" : $"{who} wins!")
            : VersusText.Tr($"Manche gagnée : {who}", Settings.HasTeams ? $"{who} team wins the round" : $"{who} wins the round");
        DrawText(title, new(960f, top + 62f), winner < 0 ? Color.White : VersusMatch.ColorOfSide(winner), FitScale(title, 0.6f, WIDTH - 60f), Anchor.Center);

        bool hasRounds = Settings.Rounds > 1;
        float[] columns = [left + 530f, left + 690f, left + 840f, left + 980f];
        float headerY = top + 132f;
        DrawText(ScoreTitle, new(columns[0], headerY), Color.LightGray, 0.2f, Anchor.Center);
        DrawText(VersusText.Tr("Détruits", "Kills"), new(columns[1], headerY), Color.LightGray, 0.2f, Anchor.Center);
        DrawText(VersusText.Tr("Pertes", "Deaths"), new(columns[2], headerY), Color.LightGray, 0.2f, Anchor.Center);
        if (hasRounds) DrawText(VersusText.Tr("Manches", "Rounds"), new(columns[3], headerY), Color.LightGray, 0.2f, Anchor.Center);

        for (int i = 0; i < ranking.Length; i++) {
            int player = ranking[i], side = VersusMatch.SideOf(player);
            float y = top + 152f + ROW * (i + 0.5f);
            var color = VersusMatch.ColorOf(player);
            GameSceneUI.Fill(new(left + 30f, y - ROW / 2f + 3f), new(WIDTH - 60f, ROW - 6f), side == winner ? Color.Gold * 0.35f : Color.Black * 0.45f);
            GameSceneUI.Fill(new(left + 30f, y - ROW / 2f + 3f), new(10f, ROW - 6f), color);
            DrawText($"P{player + 1}", new(left + 60f, y), color, 0.38f, Anchor.LeftCenter);
            if (Settings.HasTeams) DrawText(VersusText.TeamName(side), new(left + 180f, y), color, 0.28f, Anchor.LeftCenter);

            int score = Settings.Mode == VersusModeKind.LastStanding ? Math.Max(VersusMatch.Lives[player], 0) : VersusMatch.Points[player];
            DrawText(score.ToString(), new(columns[0], y), Color.White, 0.38f, Anchor.Center);
            DrawText(VersusMatch.Kills[player].ToString(), new(columns[1], y), Color.White, 0.3f, Anchor.Center);
            DrawText(VersusMatch.Deaths[player].ToString(), new(columns[2], y), Color.White, 0.3f, Anchor.Center);
            if (hasRounds) DrawText($"{VersusMatch.RoundsWon[side]} / {Settings.Rounds}", new(columns[3], y), Color.White, 0.3f, Anchor.Center);
        }

        if (VersusMatch.ResultsTime < VersusMatch.RESULTS_LOCK) return;
        var help = isOver ? VersusText.Tr("A / Entrée : revanche       B / Retour arrière : menu", "A / Enter: play again       B / Backspace: menu")
            : VersusText.Tr("A / Entrée : manche suivante", "A / Enter: next round");
        DrawText(help, new(960f, top + height - 50f), Color.White, 0.25f, Anchor.Center);
    }

    static string ScoreTitle => Settings.Mode switch {
        VersusModeKind.LastStanding => VersusText.Tr("Vies", "Lives"),
        VersusModeKind.Arsenal => VersusText.Tr("Armes", "Weapons"),
        _ => VersusText.Tr("Points", "Points")
    };

    static string FormatTime(float ticks) {
        int seconds = (int)MathF.Ceiling(ticks / 60f);
        return $"{seconds / 60}:{seconds % 60:00}";
    }

    static float FitScale(string text, float scale, float width)
        => Math.Min(scale, width / Math.Max(FontGlobals.RebirthFontLarge.MeasureString(text).X, 1f));

    static void DrawText(string text, Vector2 position, Color color, float scale, Anchor anchor)
        => DrawUtils.DrawStringWithBorder(Batch, FontGlobals.RebirthFontLarge, text, position.ToResolution(), color, GameSceneUI.GetReadableBorder(color),
            new Vector2(scale).ToResolution(), 0f, anchor, scale > 0.3f ? 1.5f : 1f);
}
