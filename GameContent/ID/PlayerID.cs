using Microsoft.Xna.Framework;
using System.Collections.Generic;
using TanksRebirth.Internals.Common.Framework.Collections;
using TanksRebirth.Internals.Common.Utilities;

namespace TanksRebirth.GameContent.ID;

public sealed class PlayerID
{
    public const int Blue = 0;
    public const int Red = 1;
    public const int Green = 2;
    public const int Yellow = 3;
    public const int Orange = 4;
    public const int Cyan = 5;
    public const int Magenta = 6;
    public const int White = 7;

    // in order: Blue, Red, Green, Yellow, Orange, Cyan, Magenta, White
    public static readonly Color[] PlayerTankColors = [
        Color.Blue,
        Color.Red,
        Color.Lime,
        Color.Yellow,
        Color.Orange,
        Color.Cyan,
        Color.Magenta,
        Color.White
    ];
    public static readonly Color[] PlayerTankColorsBright = [
        ColorUtils.ChangeColorBrightness(Color.Blue, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.Red, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.Lime, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.Yellow, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.Orange, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.Cyan, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.Magenta, 0.5f),
        ColorUtils.ChangeColorBrightness(Color.White, 0.5f)
    ];

    public static string GetLocalizedPlayerColorName(int playerId) => playerId switch {
        Blue => TankGame.GameLanguage.Teams.Blue,
        Red => TankGame.GameLanguage.Teams.Red,
        Green => TankGame.GameLanguage.Teams.Green,
        Yellow => TankGame.GameLanguage.Teams.Yellow,
        Orange => TankGame.GameLanguage.Teams.Orange,
        Cyan => TankGame.GameLanguage.Teams.Cyan,
        Magenta => TankGame.GameLanguage.Teams.Magenta,
        White => TankGame.GameLanguage.Teams.White,
        // this should never happen, but just in case...
        _ => TankGame.GameLanguage.Basic.Disabled,
    };

    public static ReflectionDictionary<PlayerID> Collection { get; internal set; } = new(MemberType.Fields);
}
