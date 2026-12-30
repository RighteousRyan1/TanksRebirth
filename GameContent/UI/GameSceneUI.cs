using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.Globals.Assets;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.Systems.LevelSystem;
using TanksRebirth.GameContent.Tanks;
using TanksRebirth.GameContent.Tanks.AI;
using TanksRebirth.GameContent.UI.LevelEditor;
using TanksRebirth.GameContent.UI.MainMenu;
using TanksRebirth.Internals;
using TanksRebirth.Internals.Common;
using TanksRebirth.Internals.Common.Utilities;
using TanksRebirth.Net;
using TanksRebirth.GameContent.VersusMode;

namespace TanksRebirth.GameContent.UI;

public static class GameSceneUI {
    public static bool DrawingEnabled = true;
    /// <summary>With this many local players, the scores and the shells don't fit anymore: everyone gets a single panel instead.</summary>
    public static bool UsesPlayerPanels => VersusMatch.IsActive || !Client.IsConnected() && PlayerTank.NumLocalPlayers > 4;
    static GameSceneUI() {
        // any init logic
    }
    public static void DrawAll() {
        if (!DrawingEnabled) return;

        if (VersusMatch.IsActive) {
            VersusHud.Draw();
            return;
        }

        if (!MainMenuUI.IsActive && !LevelEditorUI.IsEditing) {
            var xpBar = GameHandler.ExpBar;
            xpBar.Position = new(WindowUtils.WindowWidth / 2, 50.ToResolutionY());
            xpBar.Draw(TankGame.SpriteRenderer);
        }

        DrawScores();
        DrawMissionInfoBar();
    }

    public static void DrawScores() {
        if (UsesPlayerPanels) {
            DrawPlayerPanels();
            return;
        }
        var connected = Client.IsConnected();
        var drawCount = connected ? GameHandler.MAX_PLAYERS : PlayerTank.NumLocalPlayers;
        for (int i = 0; i < drawCount; i++) {
            // slots can be empty after someone leaves
            if (connected && !Server.IsOccupied(i)) continue;

            float y = WindowUtils.WindowHeight * 0.9f;
            bool flip = i % 2 != 0;

            if (i >= 2) y -= WindowUtils.WindowHeight * 0.1f;

            DrawScore(PlayerID.PlayerTankColors[i], PlayerTank.KillCounts[i], y, flipSide: flip, scale: 2f);
        }
    }
    public static void DrawMissionInfoBar() {
        var font = FontGlobals.RebirthFontLarge;
        var infoScale = 0.5f;
        var alpha = 1f;
        var bar = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/mission_info");
        var tnk = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/tank2d");
        var barPos = new Vector2(WindowUtils.WindowWidth / 2, WindowUtils.WindowHeight - (bar.Height + 35).ToResolutionY());
        var missionInfo = LevelEditorUI.IsTestingLevel ? 
            LevelEditorUI.cachedMission.Name : $"{CampaignGlobals.LoadedCampaign.CurrentMission.Name ?? $"{TankGame.GameLanguage.General.Mission}"}";
        var infoMeasure = font.MeasureString(missionInfo) * infoScale;
        var infoScaling = 1f - ((float)missionInfo.Length / LevelEditorUI.MAX_MISSION_CHARS) + 0.4f;
        var tanksRemaining = $"× {AIManager.CountAll()}";

        DrawUtils.DrawTextureWithShadow(TankGame.SpriteRenderer, bar, barPos,
            Vector2.UnitY, IntermissionSystem.BannerColor, Vector2.One.ToResolution(), alpha, Anchor.Center, 
            shadowDistScale: 0.5f.ToResolutionF(), shadowAlpha: 0.5f);

        DrawUtils.DrawTextureWithShadow(TankGame.SpriteRenderer, tnk, barPos + new Vector2(bar.Size().X * 0.25f, 0).ToResolution(),
            Vector2.One, IntermissionSystem.BackgroundColor, new Vector2(2f).ToResolution(), 
            alpha, Anchor.Center, shadowDistScale: 0.5f.ToResolutionF(), shadowAlpha: 0.5f);

        DrawUtils.DrawStringWithBorderAndShadow(TankGame.SpriteRenderer, font, barPos - new Vector2(bar.Size().X / 6, 7.5f * infoScaling).ToResolution(),
            Vector2.One, missionInfo, IntermissionSystem.BackgroundColor, IntermissionSystem.ColorForBorders, new Vector2(infoScale * infoScaling).ToResolution(),
            1f, Anchor.BottomRight, shadowDistScale: 1f, origMeasureScale: infoScale, shadowAlpha: 0.5f, charSpacing: 10);

        DrawUtils.DrawStringWithBorderAndShadow(TankGame.SpriteRenderer, font, barPos + new Vector2(bar.Size().X * 0.375f, -7.5f).ToResolution(),
            Vector2.One, tanksRemaining, IntermissionSystem.BackgroundColor, IntermissionSystem.ColorForBorders, new Vector2(infoScale).ToResolution(),
            alpha, Anchor.BottomRight, shadowDistScale: 1f, origMeasureScale: infoScale, shadowAlpha: 0.5f, charSpacing: 5);
    }

    // in virtual coordinates (1920x1080). the frame around the board leaves about 180 on each side
    const float PANEL_W = 166f, PANEL_H = 112f, PANEL_SPACING = 205f, PANEL_TOP = 170f, PANEL_MARGIN = 8f;

    /// <summary>One panel per player, on the sides of the board: P1 to P4 on the left, P5 to P8 on the right.</summary>
    static void DrawPlayerPanels() {
        var spriteBatch = TankGame.SpriteRenderer;
        var font = FontGlobals.RebirthFontLarge;
        var shell = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/bullet_ui");

        for (int i = 0; i < PlayerTank.NumLocalPlayers; i++) {
            bool isRight = i >= 4;
            var topLeft = new Vector2(isRight ? 1920f - PANEL_MARGIN - PANEL_W : PANEL_MARGIN, PANEL_TOP + i % 4 * PANEL_SPACING);
            var tank = GameHandler.AllPlayerTanks[i];
            bool isAlive = tank is { IsDestroyed: false };
            var color = PlayerID.PlayerTankColors[i];

            Fill(topLeft + new Vector2(isRight ? PANEL_W - 8f : 0f, 0f), new Vector2(8f, PANEL_H), color);

            float left = topLeft.X + (isRight ? 10f : 18f);
            const float CONTENT_W = PANEL_W - 28f;
            DrawUtils.DrawStringWithBorder(spriteBatch, font, $"P{i + 1}", new Vector2(left, topLeft.Y + 36f).ToResolution(),
                color, GetReadableBorder(color), new Vector2(0.45f).ToResolution(), 0f, Anchor.LeftCenter, 1.5f);
            DrawUtils.DrawStringWithBorder(spriteBatch, font, PlayerTank.KillCounts[i].ToString(), new Vector2(left + CONTENT_W, topLeft.Y + 36f).ToResolution(),
                Color.White, Color.Black, new Vector2(PlayerTank.KillCounts[i] < 100 ? 0.6f : 0.45f).ToResolution(), 0f, Anchor.RightCenter, 1.5f);

            if (!isAlive) {
                var nameSize = font.MeasureString($"P{i + 1}") * 0.45f;
                DrawCross(new Vector2(left + nameSize.X / 2f, topLeft.Y + 36f), new Vector2(nameSize.X + 2f, 32f));
                continue;
            }
            int limit = tank!.Properties.ShellLimit;
            float slot = CONTENT_W / Math.Max(limit, 5);
            float scale = slot * 0.85f / shell.Width;
            for (int s = 0; s < limit; s++)
                DrawUtils.DrawTextureWithBorder(spriteBatch, shell, new Vector2(left + slot * (s + 0.5f), topLeft.Y + 86f).ToResolution(),
                    s < limit - tank.OwnedShellCount ? PlayerID.PlayerTankColorsBright[i] : Color.DimGray, Color.Black, new Vector2(scale).ToResolution(), 0f, Anchor.Center);
        }
    }

    /// <summary>The number of a player above their tank, for as long as they play.</summary>
    public static void DrawPlayerLabel(SpriteBatch spriteBatch, PlayerTank tank, float scale) {
        var color = VersusMatch.ColorOf(tank.PlayerId);
        var position = MatrixUtils.ConvertWorldToScreen(Vector3.Zero, tank.DrawParams.World, tank.DrawParams.View, tank.DrawParams.Proj)
            - new Vector2(0, 58f).ToResolution();
        DrawUtils.DrawStringWithBorder(spriteBatch, FontGlobals.RebirthFontLarge, $"P{tank.PlayerId + 1}", position,
            color, GetReadableBorder(color), new Vector2(scale).ToResolution(), 0f, Anchor.Center);
    }

    /// <summary>White around dark colors, black around light ones.</summary>
    public static Color GetReadableBorder(Color color)
        => color.R * 0.299f + color.G * 0.587f + color.B * 0.114f < 110f ? Color.White : Color.Black;

    // helpers
    /// <summary>A red cross, in virtual coordinates. The white edge keeps it visible on the name of the red player.</summary>
    internal static void DrawCross(Vector2 center, Vector2 size) {
        foreach (var (thickness, color) in new[] { (10f, Color.White), (6.5f, Color.Red) }) {
            foreach (int direction in new[] { -1, 1 }) {
                var diagonal = new Vector2(size.X, size.Y * direction).ToResolution();
                var pixel = TextureGlobals.Pixels[Color.White];
                float length = diagonal.Length() + (thickness - 6.5f).ToResolutionY();
                TankGame.SpriteRenderer.Draw(pixel, center.ToResolution(), null, color, MathF.Atan2(diagonal.Y, diagonal.X),
                    pixel.Size() / 2, new Vector2(length, thickness.ToResolutionY()) / pixel.Size(), default, 0f);
            }
        }
    }
    internal static void Fill(Vector2 position, Vector2 size, Color color)
        => TankGame.SpriteRenderer.Draw(TextureGlobals.Pixels[Color.White], position.ToResolution(), null, color, 0f, Vector2.Zero, size.ToResolution(), default, 0f);

    static void DrawScore(Color color, int score, float y, bool flipSide = false, float scale = 1f, float pertrusion = 90) {
        color = ColorUtils.ChangeColorBrightness(color, 0.25f);
        var brighterColor = ColorUtils.ChangeColorBrightness(color, 0.5f);

        // draw the trailing part.

        // how much of the texture to crop and repeat
        var trim = 1;
        var inner = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/scoreboard_inner");
        var outer = GameResources.GetGameResource<Texture2D>("Assets/textures/ui/scoreboard_outer");

        var pertrusionPx = pertrusion.ToResolutionX();
        var yReal = y;

        var pertrusionReal = flipSide ? WindowUtils.WindowWidth - pertrusionPx : pertrusionPx;
        var outerPadding = flipSide ? WindowUtils.WindowWidth - pertrusionPx : 0;

        var pertrusionScaling = new Vector2(pertrusion, scale).ToResolution();
        var panelScale = new Vector2(scale).ToResolution();

        // draw inner part? cant remember this code lol
        DrawUtils.DrawTextureWithShadow(TankGame.SpriteRenderer, outer,
            new Vector2(outerPadding, yReal),
            shadowDir: Vector2.UnitY,
            color: brighterColor,
            scale: pertrusionScaling,
            alpha: 0.9f,
            Anchor.LeftCenter,
            flip: !flipSide ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
            rotation: 0f,
            shadowAlpha: 0.5f, shadowDistScale: 0.5f,
            srcRect: new(outer.Width - trim, 0, trim, outer.Height));

        DrawUtils.DrawTextureWithShadow(TankGame.SpriteRenderer, inner,
            new Vector2(outerPadding, yReal),
            shadowDir: Vector2.UnitY,
            color: Color.White,
            scale: pertrusionScaling,
            alpha: 0.9f,
            Anchor.LeftCenter,
            flip: !flipSide ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
            rotation: 0f,
            shadowAlpha: 0f, shadowDistScale: 0.5f,
            srcRect: new(inner.Width - trim, 0, trim, inner.Height));

        // draw the actual score thingy

        DrawUtils.DrawTextureWithShadow(TankGame.SpriteRenderer, outer,
            new Vector2(pertrusionReal, yReal),
            shadowDir: Vector2.UnitY,
            color: brighterColor,
            scale: panelScale,
            alpha: 0.9f,
            flipSide ? Anchor.RightCenter : Anchor.LeftCenter,
            flip: !flipSide ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
            shadowAlpha: 0.5f, shadowDistScale: 0.5f);

        DrawUtils.DrawTextureWithShadow(TankGame.SpriteRenderer, inner,
            new Vector2(pertrusionReal, yReal),
            shadowDir: Vector2.UnitY,
            color: Color.White,
            scale: panelScale,
            alpha: 0.9f,
            flipSide ? Anchor.RightCenter : Anchor.LeftCenter,
            flip: !flipSide ? SpriteEffects.FlipHorizontally : SpriteEffects.None,
            shadowAlpha: 0f, shadowDistScale: 0.5f);

        var textOffset = new Vector2(flipSide ? 10 : -10, -7f * scale).ToResolution();

        DrawUtils.DrawStringWithBorderAndShadow(TankGame.SpriteRenderer, FontGlobals.RebirthFontLarge,
            new Vector2(pertrusionReal, yReal) + textOffset,
            Vector2.One, score.ToString(), brighterColor, color, new Vector2(0.375f * scale).ToResolution(), 1f, shadowAlpha: 0.5f);
    }
}
