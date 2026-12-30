using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.Systems.Coordinates;
using TanksRebirth.GameContent.Tanks;

namespace TanksRebirth.GameContent.Systems.LevelSystem;

/// <summary>
/// Finds where to put the players that a <see cref="Mission"/> has no spawn for, without changing the mission.
/// The result only depends on the mission, so a player always comes back to the same place.
/// </summary>
public static class ExtraPlayerSpawns {
    // everything below is in cells
    const float CLOSER_TO_ENEMY_COST = 4f;
    const float SEEN_BY_ENEMY_COST = 3f;
    const float CROWDED_COST = 2f;

    /// <summary>What a tank can cross to reach a spawn, from the best case to the last resort.</summary>
    enum Crossing {
        Nothing,
        Cork,
        Anything
    }

    static readonly Point[] _directions = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>The spawns of the players below <paramref name="playerCount"/> that <paramref name="mission"/> forgot.
    /// Empty if the mission has no player at all.</summary>
    public static List<TankTemplate> Find(Mission mission, int playerCount) {
        var spawns = new List<TankTemplate>();
        var players = mission.Tanks.Where(t => t.IsPlayer).ToArray();
        if (players.Length == 0) return spawns;

        var missing = Enumerable.Range(0, playerCount).Where(type => !players.Any(p => p.PlayerType == type)).ToArray();
        if (missing.Length == 0) return spawns;

        int team = MainTeam(players);
        var allies = players.Where(p => p.Team == team).ToArray();

        var grid = MapGrid.Current;
        var enemies = mission.Tanks
            .Where(t => !t.IsPlayer && (t.Team == TeamID.NoTeam || t.Team != team))
            .Select(t => t.Position).ToArray();

        var blocks = new Dictionary<Point, int>();
        foreach (var block in mission.Blocks) blocks[block.Position] = block.Type;

        var taken = mission.Tanks.Select(t => t.Position).Concat(blocks.Keys).ToHashSet();
        // the original players set the standard for how close to an enemy one can start
        float fairDistance = allies.Min(a => DistanceToNearest(a.Position, enemies));

        foreach (var crossing in Enum.GetValues<Crossing>()) {
            var steps = Explore(grid, allies, blocks, crossing);

            while (spawns.Count < missing.Length) {
                var others = players.Concat(spawns).Select(t => t.Position).ToArray();
                Point? best = null;
                float bestCost = float.MaxValue;

                foreach (var (position, (distance, _)) in steps) {
                    if (taken.Contains(position)) continue;

                    float cost = distance
                        + CLOSER_TO_ENEMY_COST * MathF.Max(0f, fairDistance - DistanceToNearest(position, enemies));
                    if (enemies.Any(e => CanSee(e, position, blocks))) cost += SEEN_BY_ENEMY_COST;
                    if (DistanceToNearest(position, others) < 2f) cost += CROWDED_COST;

                    if (cost < bestCost) {
                        bestCost = cost;
                        best = position;
                    }
                }
                if (best is not { } cell) break;

                var ally = allies[steps[cell].Ally];
                taken.Add(cell);
                spawns.Add(new TankTemplate {
                    IsPlayer = true,
                    PlayerType = missing[spawns.Count],
                    Position = cell,
                    Rotation = ally.Rotation,
                    Team = team,
                });
            }
            if (spawns.Count == missing.Length) break;
        }
        return spawns;
    }

    /// <summary>The team of <paramref name="player"/>, unless the mission put them alone with the enemies: then it's the team of the other players.
    /// It happens to the 4th player in mission 21 of the vanilla campaign.</summary>
    public static int CorrectTeam(Mission mission, TankTemplate player) {
        int team = MainTeam(mission.Tanks.Where(t => t.IsPlayer));
        bool isWithEnemies = player.Team != TeamID.NoTeam && player.Team != team && mission.Tanks.Any(t => !t.IsPlayer && t.Team == player.Team);
        return isWithEnemies ? team : player.Team;
    }

    static int MainTeam(IEnumerable<TankTemplate> players) => players.GroupBy(p => p.Team).MaxBy(g => g.Count())!.Key;

    /// <summary>Every cell a tank can drive to from the <paramref name="allies"/>, with the distance and the index of the closest ally.</summary>
    static Dictionary<Point, (int Distance, int Ally)> Explore(MapGrid grid, TankTemplate[] allies, Dictionary<Point, int> blocks, Crossing crossing) {
        var steps = new Dictionary<Point, (int Distance, int Ally)>();
        var queue = new Queue<Point>();
        for (int i = 0; i < allies.Length; i++)
            if (steps.TryAdd(allies[i].Position, (0, i))) queue.Enqueue(allies[i].Position);

        while (queue.TryDequeue(out var from)) {
            var (distance, ally) = steps[from];
            foreach (var direction in _directions) {
                var to = from + direction;
                if (!grid.InBounds(to.X, to.Y) || !CanCross(to, blocks, crossing)) continue;
                if (steps.TryAdd(to, (distance + 1, ally))) queue.Enqueue(to);
            }
        }
        return steps;
    }

    static bool CanCross(Point position, Dictionary<Point, int> blocks, Crossing crossing) {
        if (!blocks.TryGetValue(position, out int type) || !Block.GetProperties(type).IsCollidable) return true;
        return crossing == Crossing.Anything || crossing == Crossing.Cork && Block.GetProperties(type).IsDestructible;
    }

    /// <summary>Whether a shell can go straight from one cell to the other. Shells fly over holes.</summary>
    static bool CanSee(Point from, Point to, Dictionary<Point, int> blocks) {
        var start = from.ToVector2();
        var path = to.ToVector2() - start;
        int samples = (int)MathF.Ceiling(path.Length() * 8f);
        for (int i = 1; i < samples; i++) {
            var at = start + path * i / samples;
            var cell = new Point((int)MathF.Round(at.X), (int)MathF.Round(at.Y));
            if (blocks.TryGetValue(cell, out int type) && Block.GetProperties(type).IsSolid) return false;
        }
        return true;
    }

    static float DistanceToNearest(Point position, Point[] others)
        => others.Length == 0 ? float.MaxValue : others.Min(o => Vector2.Distance(position.ToVector2(), o.ToVector2()));
}
