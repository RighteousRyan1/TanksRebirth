using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.Globals.Assets;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.UI.MainMenu;
using TanksRebirth.Internals.Common;
using TanksRebirth.Internals.Common.Utilities;
using TanksRebirth.Net;

namespace TanksRebirth.GameContent.UI;

/// <summary>Shows who plays with what in the main menu, and asks unplugged players to come back anywhere.</summary>
public static class LocalPlayersUI {
    // virtual coordinates (1920x1080)
    const float LEFT = 24f, TOP = 330f, BOX_W = 330f, BOX_H = 58f, GAP = 8f;

    public static void Draw(SpriteBatch spriteBatch) {
        if (Client.IsConnected()) return;

        // without any gamepad, leave the menu as it always was
        bool inMenu = MainMenuUI.IsActive && !SettingsUI.IsOpen && (InputUtils.NumGamepadsConnected > 0 || LocalPlayers.NumJoinedGamepads > 0);
        if (inMenu) DrawSlots(spriteBatch);

        var unplugged = "";
        for (int i = 0; i < LocalPlayers.MAX; i++)
            if (LocalPlayers.IsWaiting(i)) unplugged += (unplugged == "" ? "P" : ", P") + (i + 1);
        if (unplugged != "")
            DrawText(spriteBatch, string.Format(TankGame.GameLanguage.Settings.GamepadUnplugged, unplugged),
                new Vector2(960, inMenu ? 925 : 100), Color.Orange, 1f);
    }

    static void DrawSlots(SpriteBatch spriteBatch) {
        var lang = TankGame.GameLanguage.Settings;

        for (int i = 0; i < LocalPlayers.MAX; i++) {
            bool taken = i < LocalPlayers.Count;
            var topLeft = new Vector2(LEFT, TOP + i * (BOX_H + GAP));
            var color = PlayerID.PlayerTankColors[i];

            // lights up while the gamepad is used, so that everyone can find themself
            int pad = LocalPlayers.GetGamepad(i);
            bool used = pad >= 0 && InputUtils.IsGamepadBeingUsed(pad);

            Fill(spriteBatch, topLeft, new Vector2(BOX_W, BOX_H), used ? Color.Lerp(Color.Black, color, 0.5f) : Color.Black * (taken ? 0.75f : 0.4f));
            Fill(spriteBatch, topLeft, new Vector2(10, BOX_H), color * (taken ? 1f : 0.35f));

            var input = !taken ? "-" : i == LocalPlayers.KeyboardPlayer ? lang.InputKeyboard : lang.InputGamepad;
            DrawText(spriteBatch, $"P{i + 1}  {input}", topLeft + new Vector2(28, BOX_H / 2),
                LocalPlayers.IsWaiting(i) ? Color.Orange : taken ? Color.White : Color.Gray, 0.7f, Anchor.LeftCenter);
        }

        if (LocalPlayers.NumJoinedGamepads < LocalPlayers.MAX)
            DrawText(spriteBatch, lang.GamepadJoin, new Vector2(LEFT, TOP - 14), Color.White, 0.6f, Anchor.BottomLeft);
    }

    static void Fill(SpriteBatch spriteBatch, Vector2 position, Vector2 size, Color color)
        => spriteBatch.Draw(TextureGlobals.Pixels[Color.White], position.ToResolution(), null, color, 0f, Vector2.Zero, size.ToResolution(), default, 0f);

    static void DrawText(SpriteBatch spriteBatch, string text, Vector2 position, Color color, float scale, Anchor anchor = Anchor.Center)
        => DrawUtils.DrawStringWithBorder(spriteBatch, FontGlobals.RebirthFont, text, position.ToResolution(), color, Color.Black,
            new Vector2(scale).ToResolution(), 0f, anchor);
}
