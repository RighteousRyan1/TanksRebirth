using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using System;
using System.Collections.Generic;
using System.Linq;
using TanksRebirth.GameContent.Globals;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.RebirthUtils;
using TanksRebirth.GameContent.Systems;
using TanksRebirth.GameContent.Systems.Coordinates;
using TanksRebirth.GameContent.Systems.LevelSystem;
using TanksRebirth.GameContent.Systems.ParticleSystem;
using TanksRebirth.GameContent.Tanks;
using TanksRebirth.GameContent.UI;
using TanksRebirth.GameContent.UI.MainMenu;
using TanksRebirth.Internals;
using TanksRebirth.Internals.Common;
using TanksRebirth.Internals.Common.Framework.Audio;
using TanksRebirth.Internals.Common.Utilities;

namespace TanksRebirth.GameContent.VersusMode;

public enum VersusPhase {
    Off,
    /// <summary>The screen fades to black, the arena isn't there yet.</summary>
    Loading,
    /// <summary>The arena is visible, but nobody can move yet.</summary>
    Countdown,
    Playing,
    Results
}

public enum VersusBonus {
    Speed,
    Invisibility,
    Homing,
    Shield
}

/// <summary>A line about something that just happened.</summary>
public readonly record struct VersusNews(string Text, Color Color, float Time);

/// <summary>
/// A local match between players, all against all or in teams. It replaces the campaign: the missions don't progress, and an arena without any
/// tank is loaded in place of a mission.
/// <para>A side is what wins: a player in a free for all, a team otherwise.</para>
/// </summary>
public static class VersusMatch {
    const int PLAYERS = GameHandler.MAX_PLAYERS;
    const int SECOND = 60;

    const float FADE_TIME = 45f, RESPAWN_TIME = 3 * SECOND, PROTECTION_TIME = 2 * SECOND, END_DELAY = 50f, RESULTS_TIME = 9 * SECOND;
    /// <summary>The results ignore the buttons that the players were still pressing.</summary>
    public const float RESULTS_LOCK = 1.5f * SECOND;
    const float CORK_TIME = 25 * SECOND, BONUS_INTERVAL = 8 * SECOND, HILL_TIME = 30 * SECOND, CROWN_IDLE_TIME = 15 * SECOND;
    const int MAX_BONUSES = 3;
    const float BASE_SPEED = 1.8f;
    /// <summary>The radius of the hill, in world units.</summary>
    public const float HILL_RADIUS = 48f;

    public static VersusPhase Phase { get; private set; }
    public static bool IsActive => Phase != VersusPhase.Off;
    public static VersusSettings Settings => TankGame.Settings.Versus;

    // per player
    public static int[] Kills { get; } = new int[PLAYERS];
    public static int[] Deaths { get; } = new int[PLAYERS];
    public static int[] Points { get; } = new int[PLAYERS];
    /// <summary>The lives left, counting the one being played. Meaningless if they are unlimited.</summary>
    public static int[] Lives { get; } = new int[PLAYERS];
    static readonly VersusWeapon[] _weapons = new VersusWeapon[PLAYERS];
    static readonly bool[] _playing = new bool[PLAYERS];
    /// <summary>Ticks before the player comes back, 0 or less if they aren't waiting.</summary>
    static readonly float[] _respawn = new float[PLAYERS];
    static readonly float[] _protection = new float[PLAYERS];
    static readonly float[,] _bonuses = new float[PLAYERS, 4];
    static readonly bool[] _needsWeapon = new bool[PLAYERS];
    static int _playerCount;

    /// <summary>The rounds won by each side.</summary>
    public static int[] RoundsWon { get; } = new int[PLAYERS];
    public static int Round { get; private set; }
    /// <summary>The side that won the round, or -1 for a draw.</summary>
    public static int Winner { get; private set; }
    public static bool IsMatchOver { get; private set; }
    public static float ResultsTime { get; private set; }

    public static VersusArena Arena { get; private set; } = VersusArena.All[0];
    /// <summary>Ticks left in the round. Meaningless without a time limit.</summary>
    public static float TimeLeft { get; private set; }
    public static bool IsSuddenDeath { get; private set; }
    static float _endDelay;

    static readonly List<VersusNews> _news = [];
    public static IReadOnlyList<VersusNews> News => _news;
    static float _clock;

    public static bool HasHill => Settings.Mode == VersusModeKind.Hill;
    public static bool HasCrown => Settings.Mode == VersusModeKind.Crown;
    static Vector2[] _zones = [];
    static int _zone;
    static float _zoneTime, _objectiveTicks;
    static Particle? _zoneMark;

    /// <summary>The player with the crown, or -1.</summary>
    public static int CrownHolder { get; private set; } = -1;
    public static Vector2 CrownPosition { get; private set; }
    static float _crownIdle;

    static float _bonusTimer;
    static readonly List<(Vector2 Position, float Time)> _brokenCork = [];

    static readonly string[] _songs = ["green4", "white3", "violet3", "pink3", "yellow3", "marine3", "ruby3", "gold3", "emerald4", "citrine3"];
    static string _song = _songs[0];
    /// <summary>The name of the music to play.</summary>
    public static string Song => IsSuddenDeath ? "black" : _song;

    static readonly Random Rand = new();

    static readonly PowerupTemplate[] _bonusTemplates = [
        MakeBonus(VersusBonus.Speed, "medal_speed"),
        MakeBonus(VersusBonus.Invisibility, "medal_invis"),
        MakeBonus(VersusBonus.Homing, "medal_homshell"),
        MakeBonus(VersusBonus.Shield, "medal_shield")
    ];
    // the effects are timed here: the powerups of the campaign undo each other when someone takes the same one twice
    static PowerupTemplate MakeBonus(VersusBonus bonus, string texture)
        => new(bonus.ToString(), $"Assets/textures/medal/{texture}", 1, Powerup.DEF_PICKUP_RANGE, tank => GiveBonus(tank, bonus), _ => { });

    static VersusMatch() {
        Tank.OnDamage += OnTankDamaged;
        Tank.OnFire += tank => EndProtection(tank);
        Tank.OnLayMine += (tank, _) => EndProtection(tank);
        Block.OnDestroy += block => {
            if (Phase == VersusPhase.Playing && block.Type == BlockID.Cork) _brokenCork.Add((block.Position, CORK_TIME));
        };
    }

    #region Sides

    public static int SideOf(int player) => Settings.HasTeams ? Settings.PlayerTeams[player] : player;
    public static int SideCount => Settings.HasTeams ? Settings.Teams : _playerCount;
    static IEnumerable<int> PlayersOf(int side) => Enumerable.Range(0, _playerCount).Where(p => SideOf(p) == side);
    /// <summary>The sides that have at least one player.</summary>
    public static IEnumerable<int> Sides => Enumerable.Range(0, SideCount).Where(s => PlayersOf(s).Any());

    /// <summary>Which of the player colors a player has: theirs, or the one of their team.</summary>
    public static int SkinOf(int player) => IsActive && Settings.HasTeams ? Settings.PlayerTeams[player] : player;
    public static Color ColorOf(int player) => PlayerID.PlayerTankColors[SkinOf(player)];
    /// <summary>Teams use the first player colors, so it works for both kinds of sides.</summary>
    public static Color ColorOfSide(int side) => PlayerID.PlayerTankColors[side];
    public static string NameOfSide(int side) => Settings.HasTeams ? VersusText.TeamName(side) : $"P{side + 1}";

    public static int ScoreOf(int side) => Settings.Mode switch {
        VersusModeKind.LastStanding => PlayersOf(side).Sum(p => Math.Max(Lives[p], 0)),
        VersusModeKind.Arsenal => PlayersOf(side).Max(p => Points[p]),
        _ => PlayersOf(side).Sum(p => Points[p])
    };

    public static bool HasLimitedLives => Settings.LivesPerRound > 0;
    public static bool IsOut(int player) => _playing[player] && HasLimitedLives && Lives[player] <= 0;
    public static float GetRespawnTime(int player) => _respawn[player];
    public static VersusWeapon WeaponOf(int player) => _weapons[player];
    public static bool IsAlive(int player) => GameHandler.AllPlayerTanks[player] is { IsDestroyed: false };
    /// <summary>Whether this player can keep the trigger pulled.</summary>
    public static bool HasAutomaticFire(int player) => Phase == VersusPhase.Playing && VersusWeapons.IsAutomatic(_weapons[player]);

    /// <summary>The players of the match, best first.</summary>
    public static int[] GetRanking() => [.. Enumerable.Range(0, _playerCount)
        .OrderByDescending(p => SideOf(p) == Winner)
        .ThenByDescending(p => ScoreOf(SideOf(p)))
        .ThenBy(SideOf)
        .ThenByDescending(p => Settings.Mode == VersusModeKind.LastStanding ? Math.Max(Lives[p], 0) : Points[p])
        .ThenByDescending(p => Kills[p])
        .ThenBy(p => Deaths[p])];

    #endregion

    #region Start and end

    /// <summary>What prevents a match from starting, or null.</summary>
    public static string? FindProblem() {
        int count = PlayerTank.NumLocalPlayers;
        if (count < 2)
            return VersusText.Tr("Il faut au moins 2 joueurs. Appuyez sur A ou Start sur une manette.", "At least 2 players are needed. Press A or Start on a gamepad.");
        if (Settings.HasTeams && Enumerable.Range(0, count).Select(p => Settings.PlayerTeams[p]).Distinct().Count() < 2)
            return VersusText.Tr("Tout le monde est dans la même équipe.", "Everyone is in the same team.");
        return null;
    }

    /// <summary>Starts a match, from the menu or from the results of the previous one.</summary>
    public static void Start() {
        Settings.Sanitize();
        Array.Clear(RoundsWon);
        Round = 0;
        IsMatchOver = false;
        CampaignGlobals.ShouldMissionsProgress = false;
        LoadRound();
    }

    static void LoadRound() {
        Phase = VersusPhase.Loading;
        // the campaign screens must not show up
        IntermissionSystem.Alpha = 0f;
        IntermissionSystem.ShouldFade = false;
        IntermissionSystem.ShouldFadeIn = false;
        IntermissionSystem.TimeBlack = FADE_TIME;
        IntermissionSystem.BackgroundColor = IntermissionSystem.DefaultBackgroundColor;
        IntermissionSystem.BannerColor = IntermissionSystem.DefaultStripColor;
    }

    /// <summary>Starts the whole match over, from the pause menu.</summary>
    public static void Restart() {
        CampaignGlobals.InMission = false;
        FreezeTanks();
        TankMusicSystem.StopAll();
        Start();
    }

    /// <summary>Forgets the match. The menu does it when it opens.</summary>
    public static void Stop() {
        if (!IsActive) return;
        Phase = VersusPhase.Off;
        _zoneMark?.Destroy();
        _zoneMark = null;
        IntermissionSystem.TimeBlack = 0f;
        IntermissionSystem.BlackAlpha = 0f;
    }

    static void ReturnToMenu() {
        if (!IsActive || MainMenuUI.IsActive) return;
        GameUI.QuitOut();
        MainMenuUI.OpenVersus();
    }

    static void BeginRound() {
        Round++;
        Winner = -1;
        IsSuddenDeath = false;
        _endDelay = 0f;
        ResultsTime = 0f;
        _clock = 0f;
        _objectiveTicks = 0f;
        _bonusTimer = BONUS_INTERVAL / 2f;
        TimeLeft = Settings.Minutes * 60 * SECOND;
        _brokenCork.Clear();
        _news.Clear();
        _playerCount = 0;
        for (int i = 0; i < PLAYERS; i++) {
            _playing[i] = false;
            Kills[i] = Deaths[i] = Points[i] = Lives[i] = 0;
            _respawn[i] = _protection[i] = 0f;
            _needsWeapon[i] = false;
            for (int b = 0; b < 4; b++) _bonuses[i, b] = 0f;
        }
        _song = _songs[Rand.Next(_songs.Length)];

        int choice = Settings.Arena == VersusSettings.RANDOM_ARENA ? Rand.Next(VersusArena.All.Length + 1) : Settings.Arena;
        Arena = choice < VersusArena.All.Length ? VersusArena.All[choice] : VersusArena.Generate(Rand);

        CampaignGlobals.LoadedCampaign = new Campaign();
        CampaignGlobals.LoadedCampaign.LoadMission(Arena.ToMission());
        CampaignGlobals.LoadedCampaign.SetupLoadedMission(true);

        _playerCount = PlayerTank.NumLocalPlayers;
        // neighbors are teammates, and nobody always starts at the same place
        var order = Enumerable.Range(0, _playerCount).OrderBy(_ => Rand.Next()).ToArray();
        if (Settings.HasTeams) {
            int firstTeam = Rand.Next(Settings.Teams);
            order = [.. order.OrderBy(p => (SideOf(p) + firstTeam) % Settings.Teams)];
        }
        // the spawns go by pairs, one pair per corner
        int offset = 2 * Rand.Next(Arena.Spawns.Length / 2);
        for (int i = 0; i < order.Length; i++) {
            AddPlayer(order[i]);
            Spawn(order[i], Arena.Spawns[(offset + i * Arena.Spawns.Length / order.Length) % Arena.Spawns.Length]);
        }

        _zones = Arena.GetZones();
        _zone = 0;
        _zoneTime = HILL_TIME;
        CrownHolder = -1;
        CrownPosition = _zones[0];
        _crownIdle = 0f;
        _zoneMark?.Destroy();
        _zoneMark = HasHill ? MakeZoneMark() : null;

        IntermissionSystem.IsAwaitingNewMission = false;
        IntermissionHandler.BeginIntroSequence();
        IntermissionHandler.CountdownAnimator?.Restart();
        IntermissionHandler.CountdownAnimator?.Run();
        Phase = VersusPhase.Countdown;
    }

    static void EndRound(int winner) {
        Winner = winner;
        Phase = VersusPhase.Results;
        ResultsTime = 0f;
        if (winner >= 0) RoundsWon[winner]++;
        IsMatchOver = winner >= 0 && RoundsWon[winner] >= Settings.Rounds;

        CampaignGlobals.InMission = false;
        FreezeTanks();
        // their sounds would go on behind the results
        foreach (var shell in Shell.AllShells) shell?.Remove();
        foreach (var mine in Mine.AllMines) mine?.Remove();
        TankMusicSystem.StopAll();

        var fanfare = IsMatchOver ? "mission_complete_M20" : winner >= 0 ? "mission_complete" : "tank_player_death";
        SoundPlayer.PlaySoundInstance($"Assets/music/fanfares/{fanfare}.ogg", SoundContext.Effect, 0.5f);
        TankGame.ClientLog.Write($"Versus: {Settings.Mode} in '{Arena.Name}', {Settings.Weapon}, {Settings.Teams} teams. Round {Round} won by {(winner < 0 ? "nobody" : NameOfSide(winner))}, "
            + string.Join(" ", Enumerable.Range(0, _playerCount).Select(p => $"P{p + 1}:{Points[p]}/{Kills[p]}/{Deaths[p]}")), RebirthLogLevel.Info);
    }

    static void FreezeTanks() {
        foreach (var tank in GameHandler.AllTanks) {
            if (tank is null) continue;
            tank.Velocity = Vector2.Zero;
            tank.Physics.LinearVelocity = Vector2.Zero;
        }
    }

    #endregion

    #region Update

    /// <summary>Must run every tick of the game, after everything else moved.</summary>
    public static void Update() {
        if (!IsActive || MainMenuUI.IsActive) return;

        float delta = RuntimeData.DeltaFrames;
        _clock += delta;
        _news.RemoveAll(n => _clock - n.Time > 5 * SECOND);

        switch (Phase) {
            case VersusPhase.Loading:
                if (IntermissionSystem.BlackAlpha >= 1f) BeginRound();
                break;
            case VersusPhase.Countdown:
                if (CampaignGlobals.InMission) Phase = VersusPhase.Playing;
                break;
            case VersusPhase.Playing:
                UpdatePlaying(delta);
                break;
            case VersusPhase.Results:
                UpdateResults(delta);
                break;
        }
    }

    static void UpdatePlaying(float delta) {
        // someone can join during the pause
        for (int i = _playerCount; i < Math.Min(PlayerTank.NumLocalPlayers, PLAYERS); i++) {
            AddPlayer(i);
            _respawn[i] = SECOND;
        }

        for (int i = 0; i < _playerCount; i++) UpdatePlayer(i, delta);

        if (_endDelay > 0f) {
            _endDelay -= delta;
            if (_endDelay <= 0f) EndRound(Winner);
            return;
        }

        if (HasHill) UpdateHill(delta);
        if (HasCrown) UpdateCrown(delta);
        UpdateCork(delta);
        if (Settings.Bonuses) UpdateBonuses(delta);
        CheckEnd(delta);
    }

    static void UpdatePlayer(int player, float delta) {
        if (_respawn[player] > 0f) {
            _respawn[player] -= delta;
            if (_respawn[player] <= 0f) Spawn(player, FindSafeSpawn(player));
            return;
        }
        if (GameHandler.AllPlayerTanks[player] is not { IsDestroyed: false } tank) return;

        if (_needsWeapon[player]) {
            _needsWeapon[player] = false;
            Equip(player, tank);
        }

        if (_protection[player] > 0f) {
            _protection[player] -= delta;
            tank.DrawParamsTank.TankAlpha = _protection[player] > 0f && (int)(_protection[player] / 8f) % 2 == 0 ? 0.35f : 1f;
        }

        for (int b = 0; b < 4; b++) {
            if (_bonuses[player, b] <= 0f) continue;
            _bonuses[player, b] -= delta;
            if (_bonuses[player, b] > 0f) continue;
            switch ((VersusBonus)b) {
                case VersusBonus.Speed: tank.Properties.MaxSpeed = BASE_SPEED; break;
                case VersusBonus.Invisibility: tank.Properties.Invisible = false; break;
                // the weapon may have its own
                case VersusBonus.Homing: Equip(player, tank); break;
            }
        }
    }

    static void UpdateResults(float delta) {
        ResultsTime += delta;
        if (ResultsTime < RESULTS_LOCK) return;

        bool next = InputUtils.KeyJustPressed(Keys.Enter), leave = InputUtils.KeyJustPressed(Keys.Back);
        for (int i = 0; i < _playerCount; i++) {
            int pad = LocalPlayers.GetGamepad(i);
            if (pad < 0) continue;
            next |= InputUtils.ButtonJustPressed(pad, Buttons.A) || InputUtils.ButtonJustPressed(pad, Buttons.Start);
            leave |= InputUtils.ButtonJustPressed(pad, Buttons.B);
        }

        if (IsMatchOver && GamepadSimulator.PrepareNextVersus(Settings)) next = true;
        // nobody has to press anything between two rounds
        if (!IsMatchOver && ResultsTime >= RESULTS_TIME) next = true;

        if (IsMatchOver && leave)
            // not in the middle of the game loop, since it removes everything
            TankGame.MainThreadTasks.Enqueue(ReturnToMenu);
        else if (next) {
            if (IsMatchOver) Start();
            else LoadRound();
        }
    }

    #endregion

    #region Players

    static void AddPlayer(int player) {
        _playing[player] = true;
        _playerCount = Math.Max(_playerCount, player + 1);
        Lives[player] = Settings.LivesPerRound;
        if (IsSuddenDeath && HasLimitedLives) Lives[player] = 1;
    }

    static void Spawn(int player, Point cell) {
        GameHandler.AllPlayerTanks[player]?.Remove(true);

        var position = MapGrid.Current.CellToWorld(cell.X, cell.Y);
        float rotation = MathUtils.RotationOf(MapGrid.Current.Center - position);
        var tank = new PlayerTank(player) {
            Position = position,
            ChassisRotation = rotation,
            DesiredChassisRotation = rotation,
            TurretRotation = rotation,
            Team = Settings.HasTeams ? VersusSettings.TeamIdOf(SideOf(player)) : TeamID.NoTeam
        };
        if (Settings.HasTeams) {
            tank.DrawParamsTank.TankTexture?.Dispose();
            var skin = PlayerID.Collection.GetKey(SkinOf(player))!.ToLower();
            tank.DrawParamsTank.TankTexture = Tank.Assets[$"plrtank_{skin}"]!.Duplicate(TankGame.Instance.GraphicsDevice);
            tank.Properties.DestructionColor = ColorOf(player);
        }

        for (int b = 0; b < 4; b++) _bonuses[player, b] = 0f;
        _respawn[player] = 0f;
        _needsWeapon[player] = false;
        _protection[player] = PROTECTION_TIME;

        if (Settings.Mode != VersusModeKind.Arsenal)
            _weapons[player] = Settings.Weapon == VersusWeapon.Surprise ? (VersusWeapon)Rand.Next((int)VersusWeapon.Surprise) : Settings.Weapon;
        Equip(player, tank);
    }

    static void Equip(int player, Tank tank) {
        if (Settings.Mode == VersusModeKind.Arsenal)
            _weapons[player] = VersusWeapons.Ladder[Math.Clamp(Points[player], 0, VersusWeapons.Ladder.Length - 1)];
        VersusWeapons.Equip(tank, _weapons[player]);
        if (_bonuses[player, (int)VersusBonus.Homing] > 0f) VersusWeapons.SetHoming(tank);
    }

    /// <summary>The spawn that is the farthest from the living enemies, and not on top of anybody or of a mine.</summary>
    static Point FindSafeSpawn(int player) {
        float Danger(Point cell) {
            var position = MapGrid.Current.CellToWorld(cell.X, cell.Y);
            float nearest = float.MaxValue;
            foreach (var tank in GameHandler.AllPlayerTanks) {
                if (tank is null || tank.IsDestroyed) continue;
                float distance = Vector2.Distance(tank.Position, position);
                if (distance < 30f) return -1000f;
                if (SideOf(tank.PlayerId) != SideOf(player)) nearest = Math.Min(nearest, distance);
            }
            foreach (var mine in Mine.AllMines)
                if (mine is not null && Vector2.Distance(mine.Position, position) < 60f) nearest -= 500f;
            return nearest;
        }
        // shuffled first, so that equal places take turns
        return Arena.Spawns.OrderBy(_ => Rand.Next()).MaxBy(Danger);
    }

    static void EndProtection(Tank tank) {
        if (Phase != VersusPhase.Playing || tank is not PlayerTank { IgnoreRegister: false } player || _protection[player.PlayerId] <= 0f) return;
        _protection[player.PlayerId] = 0f;
        tank.DrawParamsTank.TankAlpha = 1f;
    }

    /// <summary>Whether the rules make <paramref name="victim"/> ignore this hit.</summary>
    public static bool IsHarmless(Tank victim, ITankHurtContext context) {
        if (!IsActive || victim is not PlayerTank player || victim.IgnoreRegister) return false;
        // the round is already won
        if (Phase != VersusPhase.Playing || _endDelay > 0f) return true;
        if (_protection[player.PlayerId] > 0f) return true;
        return !Settings.FriendlyFire && context.Source is PlayerTank source && source.PlayerId != player.PlayerId
            && SideOf(source.PlayerId) == SideOf(player.PlayerId);
    }

    static void OnTankDamaged(Tank tank, bool destroyed, ITankHurtContext context) {
        if (Phase != VersusPhase.Playing || !destroyed || tank is not PlayerTank { IgnoreRegister: false } victimTank) return;

        int victim = victimTank.PlayerId;
        Deaths[victim]++;
        if (HasLimitedLives) Lives[victim]--;
        _respawn[victim] = !HasLimitedLives || Lives[victim] > 0 ? RESPAWN_TIME : 0f;
        if (CrownHolder == victim) {
            CrownHolder = -1;
            CrownPosition = tank.Position;
            _crownIdle = 0f;
        }

        // the tank that shot may be gone since then, but not its player
        int killer = (context.Source as PlayerTank)?.PlayerId ?? -1;
        if (killer >= 0 && SideOf(killer) != SideOf(victim)) {
            Kills[killer]++;
            if (Settings.Mode is VersusModeKind.Hunt or VersusModeKind.Arsenal) Points[killer]++;
            if (Settings.Mode == VersusModeKind.Arsenal) _needsWeapon[killer] = true;
            Announce($"P{killer + 1}  >  P{victim + 1}", ColorOf(killer));
        }
        else {
            int culprit = killer >= 0 ? killer : victim;
            if (Settings.Mode is VersusModeKind.Hunt or VersusModeKind.Arsenal) Points[culprit] = Math.Max(Points[culprit] - 1, 0);
            if (Settings.Mode == VersusModeKind.Arsenal) _needsWeapon[culprit] = true;
            Announce(culprit == victim
                ? VersusText.Tr($"P{victim + 1} s'est détruit !", $"P{victim + 1} self-destructed!")
                : VersusText.Tr($"P{culprit + 1} a détruit son équipier P{victim + 1} !", $"P{culprit + 1} destroyed their teammate P{victim + 1}!"), ColorOf(culprit));
        }
        if (IsOut(victim))
            Announce(VersusText.Tr($"P{victim + 1} est éliminé !", $"P{victim + 1} is out!"), ColorOf(victim));
    }

    static void Announce(string text, Color color) {
        _news.Add(new(text, color, _clock));
        if (_news.Count > 4) _news.RemoveAt(0);
    }

    #endregion

    #region End of the round

    static void CheckEnd(float delta) {
        bool isTimed = Settings.Minutes > 0 && !IsSuddenDeath;
        if (isTimed) {
            float before = TimeLeft;
            TimeLeft = Math.Max(TimeLeft - delta, 0f);
            if (TimeLeft <= 10 * SECOND && (int)(before / SECOND) != (int)(TimeLeft / SECOND))
                SoundPlayer.PlaySoundInstance("Assets/sounds/menu/menu_tick.ogg", SoundContext.Effect);
        }

        var sides = Sides.ToArray();
        if (HasLimitedLives) {
            var left = sides.Where(s => PlayersOf(s).Any(p => Lives[p] > 0)).ToArray();
            if (left.Length <= 1) {
                // in the modes with a score, being the last one there isn't enough
                FinishWith(Settings.Mode == VersusModeKind.LastStanding || GetLeader(sides) < 0 ? left.FirstOrDefault(-1) : GetLeader(sides));
                return;
            }
        }

        int leader = GetLeader(sides);
        if (Settings.Target > 0 && sides.Any(s => ScoreOf(s) >= Settings.Target)) {
            if (leader >= 0) FinishWith(leader);
            // they got there at the same time
            else BeginSuddenDeath();
            return;
        }

        if (isTimed && TimeLeft <= 0f) {
            if (leader >= 0) FinishWith(leader);
            else BeginSuddenDeath();
        }
        else if (IsSuddenDeath && Settings.Mode != VersusModeKind.LastStanding && leader >= 0)
            FinishWith(leader);
    }

    /// <summary>The side with the best score, or -1 if there are several.</summary>
    static int GetLeader(int[] sides) {
        int best = sides.Max(ScoreOf);
        var leaders = sides.Where(s => ScoreOf(s) == best).ToArray();
        return leaders.Length == 1 ? leaders[0] : -1;
    }

    static void FinishWith(int side) {
        Winner = side;
        // enough to see the last explosion
        _endDelay = END_DELAY;
    }

    static void BeginSuddenDeath() {
        if (IsSuddenDeath) return;
        IsSuddenDeath = true;
        if (Settings.Mode == VersusModeKind.LastStanding) {
            // only the best sides go on, with a single life
            int best = Sides.Max(ScoreOf);
            var finalists = Sides.Where(s => ScoreOf(s) == best).ToHashSet();
            for (int i = 0; i < _playerCount; i++) {
                bool stays = finalists.Contains(SideOf(i)) && Lives[i] > 0;
                Lives[i] = stays ? 1 : 0;
                if (stays) continue;
                _respawn[i] = 0f;
                GameHandler.AllPlayerTanks[i]?.Remove(true);
            }
        }
        Announce(VersusText.Tr("Mort subite !", "Sudden death!"), Color.Red);
        SoundPlayer.PlaySoundInstance("Assets/sounds/game_over_whistle.ogg", SoundContext.Effect, 0.5f);
    }

    #endregion

    #region Hill and crown

    public static Vector2 HillPosition => _zones.Length > 0 ? _zones[_zone] : Vector2.Zero;
    /// <summary>The color of who holds the hill, white if it is free.</summary>
    public static Color HillColor { get; private set; } = Color.White;
    /// <summary>Ticks before the hill moves.</summary>
    public static float HillTimeLeft => _zoneTime;

    static Particle MakeZoneMark() {
        var texture = GameResources.GetGameResource<Texture2D>("Assets/textures/versus/zone");
        var mark = GameHandler.Particles.MakeParticle(new Vector3(HillPosition.X, 0.2f, HillPosition.Y), texture);
        mark.Additive = false;
        mark.ApplyGameLight = false;
        mark.Pitch = -MathHelper.PiOver2;
        // a flat particle applies its scale twice
        mark.Scale = new(MathF.Sqrt(HILL_RADIUS * 2f / texture.Width));
        return mark;
    }

    static void UpdateHill(float delta) {
        if (_zoneMark is null || _zoneMark.Destroyed) _zoneMark = MakeZoneMark();

        _zoneTime -= delta;
        if (_zoneTime <= 0f && _zones.Length > 1) {
            _zone = (_zone + Rand.Next(1, _zones.Length)) % _zones.Length;
            _zoneTime = HILL_TIME;
            _objectiveTicks = 0f;
            _zoneMark.Position = new Vector3(HillPosition.X, 0.2f, HillPosition.Y);
            GameHandler.Particles.MakeImpactRing(new Vector3(HillPosition.X, 5f, HillPosition.Y), 120f, 30f, 0.8f);
            SoundPlayer.PlaySoundInstance("Assets/sounds/shiny_get.ogg", SoundContext.Effect, 0.4f);
        }

        var inside = Enumerable.Range(0, _playerCount)
            .Where(p => IsAlive(p) && Vector2.Distance(GameHandler.AllPlayerTanks[p].Position, HillPosition) <= HILL_RADIUS).ToArray();
        bool isHeld = inside.Length > 0 && inside.All(p => SideOf(p) == SideOf(inside[0]));

        var color = inside.Length == 0 ? Color.White : isHeld ? ColorOf(inside[0]) : (int)(_clock / 10f) % 2 == 0 ? Color.White : Color.Gray;
        // about to move
        bool blinks = _zoneTime < 3 * SECOND && _zones.Length > 1 && (int)(_zoneTime / 12f) % 2 == 0;
        HillColor = color * (blinks ? 0.25f : 1f);
        _zoneMark.Color = color;
        _zoneMark.Alpha = blinks ? 0.25f : 1f;

        // teammates take turns: together they aren't faster
        if (isHeld && ScoreEverySecond(delta)) Points[inside[Rand.Next(inside.Length)]]++;
    }

    static void UpdateCrown(float delta) {
        if (CrownHolder >= 0) {
            if (GameHandler.AllPlayerTanks[CrownHolder] is { IsDestroyed: false } holder) {
                CrownPosition = holder.Position;
                if (ScoreEverySecond(delta)) Points[CrownHolder]++;
                return;
            }
            CrownHolder = -1;
        }

        for (int i = 0; i < _playerCount; i++) {
            if (!IsAlive(i) || Vector2.Distance(GameHandler.AllPlayerTanks[i].Position, CrownPosition) > 20f) continue;
            CrownHolder = i;
            _objectiveTicks = 0f;
            _crownIdle = 0f;
            Announce(VersusText.Tr($"P{i + 1} a la couronne !", $"P{i + 1} has the crown!"), ColorOf(i));
            SoundPlayer.PlaySoundInstance("Assets/sounds/shiny_get.ogg", SoundContext.Effect, 0.5f);
            return;
        }

        _crownIdle += delta;
        if (_crownIdle >= CROWN_IDLE_TIME) {
            CrownPosition = _zones[0];
            _crownIdle = 0f;
        }
    }

    static bool ScoreEverySecond(float delta) {
        _objectiveTicks += delta;
        if (_objectiveTicks < SECOND) return false;
        _objectiveTicks -= SECOND;
        return true;
    }

    #endregion

    /// <summary>Makes a simulated player hunt the nearest enemy and go for the objective, to test the rules without anybody.</summary>
    public static bool TrySimulatePlayer(int player, int frame, ref Vector2 move, ref Vector2 aim, out bool placesMine) {
        placesMine = false;
        if (Phase != VersusPhase.Playing || !IsAlive(player)) return false;
        var position = GameHandler.AllPlayerTanks[player].Position;
        var enemy = GameHandler.AllPlayerTanks.Where(t => t is { IsDestroyed: false } && SideOf(t.PlayerId) != SideOf(player))
            .MinBy(t => Vector2.Distance(t.Position, position));
        if (enemy is not null) aim = ToStick(enemy.Position - position);
        // goes there half of the time, and around the obstacles the rest of it
        if ((frame + player * 37) % 240 < 130) {
            if (HasHill) move = ToStick(HillPosition - position);
            else if (HasCrown && CrownHolder != player) move = ToStick(CrownPosition - position);
        }
        placesMine = (frame + player * 211) % 1700 == 0 || _weapons[player] == VersusWeapon.Mines && (frame + player * 61) % 150 == 0;
        return true;

        static Vector2 ToStick(Vector2 direction) => direction.LengthSquared() < 1f ? Vector2.Zero : Vector2.Normalize(new Vector2(direction.X, -direction.Y));
    }

    #region Arena

    /// <summary>The cork grows back, or there would be nothing left after a few minutes.</summary>
    static void UpdateCork(float delta) {
        for (int i = _brokenCork.Count - 1; i >= 0; i--) {
            var (position, time) = _brokenCork[i];
            _brokenCork[i] = (position, time - delta);
            if (time > 0f) continue;
            bool isBusy = GameHandler.AllPlayerTanks.Any(t => t is { IsDestroyed: false } && Vector2.Distance(t.Position, position) < Block.SIDE_LENGTH * 1.7f)
                || Mine.AllMines.Any(m => m is not null && Vector2.Distance(m.Position, position) < Block.SIDE_LENGTH)
                || HasCrown && Vector2.Distance(CrownPosition, position) < Block.SIDE_LENGTH
                || Powerup.Powerups.Any(p => p is { InWorld: true } && Vector2.Distance(p.Position.FlattenZ(), position) < Block.SIDE_LENGTH);
            if (isBusy) continue;
            _brokenCork.RemoveAt(i);
            _ = new Block(BlockID.Cork, 1, position);
        }
    }

    static void UpdateBonuses(float delta) {
        _bonusTimer -= delta;
        if (_bonusTimer > 0f) return;
        _bonusTimer = BONUS_INTERVAL;
        if (Powerup.Powerups.Count(p => p is { InWorld: true }) >= MAX_BONUSES) return;

        var places = Arena.Reachable.Where(c => Arena[c.X, c.Y] == '.').Select(c => MapGrid.Current.CellToWorld(c.X, c.Y))
            .Where(p => GameHandler.AllPlayerTanks.All(t => t is null || t.IsDestroyed || Vector2.Distance(t.Position, p) > 65f)
                && Powerup.Powerups.All(b => b is not { InWorld: true } || Vector2.Distance(b.Position.FlattenZ(), p) > 80f)).ToArray();
        if (places.Length == 0) return;

        // homing mines don't exist
        int kinds = _bonusTemplates.Length;
        int kind = Rand.Next(kinds);
        if (kind == (int)VersusBonus.Homing && Settings.Mode != VersusModeKind.Arsenal && Settings.Weapon is VersusWeapon.Mines or VersusWeapon.Homing)
            kind = (int)VersusBonus.Shield;
        var place = places[Rand.Next(places.Length)];
        new Powerup(_bonusTemplates[kind]).Spawn(new Vector3(place.X, 12f, place.Y));
        GameHandler.Particles.MakeShineSpot(new Vector3(place.X, 12f, place.Y), Color.Gold, 1f);
    }

    static void GiveBonus(Tank tank, VersusBonus bonus) {
        if (Phase != VersusPhase.Playing || tank is not PlayerTank player) return;
        int id = player.PlayerId;
        switch (bonus) {
            case VersusBonus.Speed:
                _bonuses[id, (int)bonus] = 10 * SECOND;
                tank.Properties.MaxSpeed = BASE_SPEED * 1.5f;
                break;
            case VersusBonus.Invisibility:
                _bonuses[id, (int)bonus] = 8 * SECOND;
                tank.Properties.Invisible = true;
                tank.DoInvisibilityGFXandSFX();
                break;
            case VersusBonus.Homing:
                _bonuses[id, (int)bonus] = 12 * SECOND;
                VersusWeapons.SetHoming(tank);
                break;
            case VersusBonus.Shield:
                // until it breaks
                tank.Extras.Armor?.Remove();
                tank.Extras.Armor = new TankArmor(tank, 1);
                break;
        }
        Announce($"P{id + 1} : {VersusText.BonusName(bonus)}", ColorOf(id));
        SoundPlayer.PlaySoundInstance("Assets/sounds/shiny_get.ogg", SoundContext.Effect, 0.5f);
    }

    #endregion
}
