using System;
using System.Linq;
using System.Text.Json.Serialization;
using TanksRebirth.GameContent.ID;

namespace TanksRebirth.GameContent.VersusMode;

public enum VersusModeKind {
    /// <summary>Limited lives, the last side standing wins.</summary>
    LastStanding,
    /// <summary>First side to a number of kills.</summary>
    Hunt,
    /// <summary>Stay alone in a zone that moves around.</summary>
    Hill,
    /// <summary>Carry the crown for as long as possible.</summary>
    Crown,
    /// <summary>Every kill gives the next weapon.</summary>
    Arsenal
}

/// <summary>The rules of a local versus match, saved with the settings of the game.</summary>
public class VersusSettings {
    public const int RANDOM_ARENA = -1;

    public static readonly int[] TeamChoices = [0, 2, 3, 4];
    /// <summary>0 is unlimited.</summary>
    public static readonly int[] LivesChoices = [0, 1, 2, 3, 5, 10];
    /// <summary>0 is no limit.</summary>
    public static readonly int[] MinutesChoices = [0, 1, 2, 3, 5, 8, 10];
    public static readonly int[] RoundsChoices = [1, 2, 3, 5];
    public static readonly int[] KillChoices = [3, 5, 10, 15, 20, 30];
    public static readonly int[] SecondsChoices = [20, 30, 60, 90, 120, 180];

    public VersusModeKind Mode { get; set; } = VersusModeKind.Hunt;
    /// <summary>The number of teams, 0 for a free for all.</summary>
    public int Teams { get; set; }
    /// <summary>The team of each player, from 0. Ignored in a free for all.</summary>
    public int[] PlayerTeams { get; set; } = [0, 1, 0, 1, 0, 1, 0, 1];
    /// <summary>An index in <see cref="VersusArena.All"/>, one more than the last for a generated arena, or <see cref="RANDOM_ARENA"/>.</summary>
    public int Arena { get; set; } = RANDOM_ARENA;
    public VersusWeapon Weapon { get; set; }
    public int Lives { get; set; } = 3;
    public int Minutes { get; set; } = 5;
    public int KillTarget { get; set; } = 10;
    public int SecondsTarget { get; set; } = 60;
    /// <summary>How many rounds a side has to win.</summary>
    public int Rounds { get; set; } = 1;
    public bool Bonuses { get; set; } = true;
    public bool FriendlyFire { get; set; }
    /// <summary>Limited lives in the modes that don't need them.</summary>
    public bool LimitedLives { get; set; }

    [JsonIgnore] public bool HasTeams => Teams > 0;
    /// <summary>The lives of each player per round, 0 if they are unlimited.</summary>
    [JsonIgnore] public int LivesPerRound => Mode == VersusModeKind.LastStanding ? Math.Max(Lives, 1) : LimitedLives ? Lives : 0;

    /// <summary>The score that ends a round, 0 if there is none.</summary>
    [JsonIgnore] public int Target => Mode switch {
        VersusModeKind.Hunt => KillTarget,
        VersusModeKind.Hill or VersusModeKind.Crown => SecondsTarget,
        VersusModeKind.Arsenal => VersusWeapons.Ladder.Length,
        _ => 0
    };

    /// <summary>Spreads the players evenly.</summary>
    public void SetTeams(int teams) {
        Teams = teams;
        for (int i = 0; i < PlayerTeams.Length; i++)
            PlayerTeams[i] = teams > 0 ? i % teams : 0;
    }

    /// <summary>The settings file can be edited by hand.</summary>
    public void Sanitize() {
        if (!Enum.IsDefined(Mode)) Mode = VersusModeKind.Hunt;
        if (!Enum.IsDefined(Weapon)) Weapon = VersusWeapon.Classic;
        if (!TeamChoices.Contains(Teams)) Teams = 0;
        if (PlayerTeams is null || PlayerTeams.Length != GameHandler.MAX_PLAYERS || PlayerTeams.Any(t => t < 0 || t >= Math.Max(Teams, 1))) {
            PlayerTeams = new int[GameHandler.MAX_PLAYERS];
            SetTeams(Teams);
        }
        if (Arena < RANDOM_ARENA || Arena > VersusArena.All.Length) Arena = RANDOM_ARENA;
        Lives = Math.Clamp(Lives, 0, 99);
        Minutes = Math.Clamp(Minutes, 0, 60);
        KillTarget = Math.Clamp(KillTarget, 1, 999);
        SecondsTarget = Math.Clamp(SecondsTarget, 1, 999);
        Rounds = Math.Clamp(Rounds, 1, 9);
    }

    // team -> what represents it
    public static int TeamIdOf(int team) => team switch {
        0 => TeamID.Blue,
        1 => TeamID.Red,
        2 => TeamID.Green,
        _ => TeamID.Yellow
    };
}
