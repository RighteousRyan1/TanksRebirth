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
    const float CLOSER_TO_ENEMY_COST = 8f;
    const float SEEN_BY_ENEMY_COST = 3f;
    // shoulder to shoulder, they block and shoot each other
    const float TIGHT_COST = 8f;
    const float UNEVEN_COST = 4f;
    const float IRREGULAR_COST = 6f;
    const float COMFORTABLE_SPACING = 2f;
    // a tidy start is worth a few steps, but not a dangerous one
    const float SYMMETRY_BONUS = 5f;
    const float DIAGONAL_COST = 2f;
    const float UNALIGNED_COST = 8f;
    const float SCATTERED_COST = 16f;
    // leaves the official spawns alone when they are already good
    const float MOVED_COST = 6f;
    const int MAX_OFFSET = 4;

    /// <summary>What a tank can cross to reach a spawn, from the best case to the last resort.</summary>
    enum Crossing {
        Nothing,
        Cork,
        Anything
    }

    static readonly Point[] _directions = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];

    /// <summary>Moves the players of <paramref name="mission"/> so that 8 of them start evenly spaced, when their official spawns are too tight for that.
    /// The original mission is left as it is. The players it has no spawn for are in <paramref name="extras"/>.</summary>
    public static Mission Arrange(Mission mission, int playerCount, out List<TankTemplate> extras) {
        extras = Find(mission, playerCount);
        var players = mission.Tanks.Where(t => t.IsPlayer).OrderBy(t => t.PlayerType).ToArray();
        if (players.Length != 4 || extras.Count != 4) return mission;

        int team = MainTeam(players);
        if (players.Any(p => CorrectTeam(mission, p) != team)) return mission;

        var board = new Board(mission, team, [.. players]);
        board.Explore(Crossing.Nothing);
        var originals = players.Select(p => p.Position).ToArray();
        if (board.FindEvenCells([.. originals, .. extras.Select(e => e.Position)]) is not { } cells) return mission;

        // everyone goes to the closest place: first the original players, then the others beside them
        var firsts = Match(originals, cells);
        var seconds = Match(firsts, cells.Except(firsts).ToArray());

        var tanks = mission.Tanks.ToArray();
        for (int i = 0; i < tanks.Length; i++)
            if (tanks[i].IsPlayer) tanks[i].Position = firsts[Array.FindIndex(players, p => p.PlayerType == tanks[i].PlayerType)];
        extras = extras.Select((e, i) => e with { Position = seconds[i] }).ToList();
        return mission with { Tanks = tanks };
    }

    /// <summary>One of the <paramref name="places"/> for each of the 4 cells of <paramref name="from"/>, with the least distance in total.</summary>
    static Point[] Match(Point[] from, Point[] places) {
        Point[] best = [];
        float bestDistance = float.MaxValue;

        void Try(Point[] chosen, float distance) {
            if (distance >= bestDistance) return;
            if (chosen.Length == from.Length) {
                bestDistance = distance;
                best = chosen;
                return;
            }
            foreach (var place in places)
                if (!chosen.Contains(place))
                    // squared, so that nobody goes far for the others to stay close
                    Try([.. chosen, place], distance + Vector2.DistanceSquared(from[chosen.Length].ToVector2(), place.ToVector2()));
        }
        Try([], 0f);
        return best;
    }

    /// <summary>The spawns of the players below <paramref name="playerCount"/> that <paramref name="mission"/> forgot.
    /// They repeat the formation of the original players next to it whenever the board allows it. Empty if the mission has no player at all.</summary>
    public static List<TankTemplate> Find(Mission mission, int playerCount) {
        var spawns = new List<TankTemplate>();
        var players = mission.Tanks.Where(t => t.IsPlayer).ToArray();
        if (players.Length == 0) return spawns;

        var missing = Enumerable.Range(0, playerCount).Where(type => !players.Any(p => p.PlayerType == type)).ToArray();
        if (missing.Length == 0) return spawns;

        int team = MainTeam(players);
        var allies = players.Where(p => CorrectTeam(mission, p) == team).OrderBy(p => p.PlayerType).ToList();
        var board = new Board(mission, team, allies);

        foreach (var crossing in Enum.GetValues<Crossing>()) {
            board.Explore(crossing);

            while (spawns.Count < missing.Length) {
                // with fewer than 4 original players, the formation doubles until everyone is there
                var formation = allies.Take(missing.Length - spawns.Count).ToArray();
                var cells = board.FindFormation(formation.Select(a => a.Position).ToArray());
                if (cells is null) {
                    if (board.FindCell([]) is not { } cell) break;
                    cells = [cell];
                }

                for (int i = 0; i < cells.Length; i++) {
                    var spawn = new TankTemplate {
                        IsPlayer = true,
                        PlayerType = missing[spawns.Count],
                        Position = cells[i],
                        Rotation = formation[i].Rotation,
                        Team = team,
                    };
                    spawns.Add(spawn);
                    allies.Add(spawn);
                    board.Take(cells[i]);
                }
            }
            if (spawns.Count == missing.Length) break;
        }
        return spawns;
    }

    /// <summary>What matters on the board of a mission to place players on it.</summary>
    sealed class Board {
        readonly Dictionary<Point, int> _blocks = [];
        readonly HashSet<Point> _taken;
        readonly List<Point> _players;
        readonly Point[] _allies;
        readonly Point[] _enemies;
        readonly float _fairDistance;
        // what one more tank costs on each cell that can be reached, whoever its neighbors are
        readonly Dictionary<Point, float> _costs = [];

        public Board(Mission mission, int team, List<TankTemplate> allies) {
            foreach (var block in mission.Blocks) _blocks[block.Position] = block.Type;
            _taken = mission.Tanks.Select(t => t.Position).Concat(_blocks.Keys).ToHashSet();
            _players = mission.Tanks.Where(t => t.IsPlayer).Select(t => t.Position).ToList();
            _allies = allies.Select(a => a.Position).ToArray();
            _enemies = mission.Tanks
                .Where(t => !t.IsPlayer && (t.Team == TeamID.NoTeam || t.Team != team))
                .Select(t => t.Position).ToArray();
            // the original players set the standard for how close to an enemy one can start
            _fairDistance = _allies.Min(a => DistanceToNearest(a, _enemies));
        }

        public void Take(Point cell) {
            _taken.Add(cell);
            _players.Add(cell);
        }

        public void Explore(Crossing crossing) {
            _costs.Clear();
            foreach (var (cell, distance) in ExtraPlayerSpawns.Explore(MapGrid.Current, _allies, _blocks, crossing)) {
                float cost = distance + CLOSER_TO_ENEMY_COST * MathF.Max(0f, _fairDistance - DistanceToNearest(cell, _enemies));
                if (_enemies.Any(e => CanSee(e, cell, _blocks))) cost += SEEN_BY_ENEMY_COST;
                _costs[cell] = cost;
            }
        }

        /// <summary>How bad it is to start on these cells together, whoever goes where.</summary>
        float CostOfAll(Point[] cells) {
            float cost = cells.Sum(c => _costs.TryGetValue(c, out float own) ? own : 0f)
                // the players must stay around every place that the mission chose
                + _allies.Sum(a => DistanceToNearest(a, cells));

            var spacings = cells.Select(c => DistanceToNearest(c, cells.Where(o => o != c).ToArray())).ToArray();
            cost += TIGHT_COST * spacings.Sum(s => MathF.Max(0f, COMFORTABLE_SPACING - s));
            cost += UNEVEN_COST * MathF.Min(3f, spacings.Max() - spacings.Min());
            if (!HasRegularGaps(cells.Select(c => c.X))) cost += IRREGULAR_COST;
            if (!HasRegularGaps(cells.Select(c => c.Y))) cost += IRREGULAR_COST;
            if (IsSymmetric(cells, true)) cost -= SYMMETRY_BONUS;
            if (IsSymmetric(cells, false)) cost -= SYMMETRY_BONUS;
            return cost;
        }

        /// <summary>8 cells better than the <paramref name="current"/> ones: two identical groups of 4, or 8 around a square. Null if there are none.</summary>
        public Point[]? FindEvenCells(Point[] current) {
            var grid = MapGrid.Current;
            var occupied = _taken.Except(_players).ToHashSet();
            var free = _costs.Keys.Where(c => !occupied.Contains(c)).ToHashSet();

            Point[]? best = null;
            float bestCost = CostOfAll(current) - MOVED_COST;

            void Consider(Point[] cells) {
                // the cheap part first, there are many candidates
                if (cells.Sum(c => _costs[c]) - SYMMETRY_BONUS * 2f >= bestCost || cells.Distinct().Count() != cells.Length) return;
                float cost = CostOfAll(cells);
                if (cost >= bestCost) return;
                bestCost = cost;
                best = cells;
            }

            foreach (var (columns, rows) in new[] { (1, 4), (4, 1), (2, 2), (3, 3) })
                for (int spacingX = 2; spacingX <= (columns > 1 ? 4 : 2); spacingX++)
                    for (int spacingY = 2; spacingY <= (rows > 1 ? 4 : 2); spacingY++) {
                        var shape = new List<Point>();
                        for (int x = 0; x < columns; x++)
                            for (int y = 0; y < rows; y++)
                                if (columns < 3 || rows < 3 || x != 1 || y != 1) shape.Add(new Point(x * spacingX, y * spacingY));

                        foreach (var corner in free) {
                            var group = shape.Select(p => p + corner).ToArray();
                            if (!group.All(free.Contains)) continue;
                            if (group.Length == 8) {
                                Consider(group);
                                continue;
                            }
                            for (int x = 2; x < grid.Width; x++) ConsiderTwice(group, new Point(x, 0));
                            for (int y = 2; y < grid.Height; y++) ConsiderTwice(group, new Point(0, y));
                        }
                    }
            return best;

            void ConsiderTwice(Point[] group, Point offset) {
                var other = group.Select(p => p + offset).ToArray();
                if (other.All(free.Contains)) Consider([.. group, .. other]);
            }
        }

        bool IsFree(Point cell) => _costs.ContainsKey(cell) && !_taken.Contains(cell);

        float CostOf(Point cell, IEnumerable<Point> others)
            => _costs[cell] + TIGHT_COST * MathF.Max(0f, COMFORTABLE_SPACING - DistanceToNearest(cell, _players.Concat(others).ToArray()));

        /// <summary>The best cell on its own, <paramref name="reserved"/> being the ones about to be taken.</summary>
        public Point? FindCell(List<Point> reserved) {
            Point? best = null;
            float bestCost = float.MaxValue;
            foreach (var cell in _costs.Keys) {
                if (!IsFree(cell) || reserved.Contains(cell)) continue;
                float cost = CostOf(cell, reserved);
                if (cost >= bestCost) continue;
                bestCost = cost;
                best = cell;
            }
            return best;
        }

        /// <summary>One cell per player of <paramref name="formation"/>, as tidy as possible. Null if there isn't enough room.</summary>
        public Point[]? FindFormation(Point[] formation) {
            Point[]? best = null;
            float bestCost = float.MaxValue;

            void Consider(Point[]? cells, float extraCost) {
                if (cells is null || cells.Distinct().Count() != cells.Length || !cells.All(IsFree)) return;
                var all = _players.Concat(cells).ToArray();
                float cost = extraCost + cells.Sum(c => CostOf(c, cells.Where(o => o != c)));
                if (IsSymmetric(all, true)) cost -= SYMMETRY_BONUS;
                if (IsSymmetric(all, false)) cost -= SYMMETRY_BONUS;
                if (cost >= bestCost) return;
                bestCost = cost;
                best = cells;
            }

            // twice the middle, to stay with integers
            var middle = new Point(formation.Min(p => p.X) + formation.Max(p => p.X), formation.Min(p => p.Y) + formation.Max(p => p.Y));

            for (int x = -MAX_OFFSET; x <= MAX_OFFSET; x++)
                for (int y = -MAX_OFFSET; y <= MAX_OFFSET; y++) {
                    if (x == 0 && y == 0) continue;
                    // the same formation beside, or each half going its own way
                    foreach (var (mirrorX, mirrorY) in new[] { (false, false), (true, false), (false, true), (true, true) }) {
                        if (mirrorX && x == 0 || mirrorY && y == 0) continue;
                        Consider(formation.Select(p => new Point(
                            p.X + (mirrorX ? x * Math.Sign(p.X * 2 - middle.X) : x),
                            p.Y + (mirrorY ? y * Math.Sign(p.Y * 2 - middle.Y) : y))).ToArray(),
                            x != 0 && y != 0 ? DIAGONAL_COST * formation.Length : 0f);
                    }
                }

            for (int length = 1; length <= MAX_OFFSET; length++)
                Consider(FindBesideEach(formation, length), UNALIGNED_COST);

            var scattered = new List<Point>();
            while (scattered.Count < formation.Length && FindCell(scattered) is { } cell) scattered.Add(cell);
            if (scattered.Count == formation.Length) Consider([.. scattered], SCATTERED_COST);
            return best;
        }

        /// <summary>Everyone in line with a player of <paramref name="formation"/>, at the same distance but not in the same direction.</summary>
        Point[]? FindBesideEach(Point[] formation, int length) {
            var cells = new List<Point>();
            foreach (var player in formation) {
                var options = _directions.Select(d => new Point(player.X + d.X * length, player.Y + d.Y * length))
                    .Where(c => IsFree(c) && !cells.Contains(c)).ToArray();
                if (options.Length == 0) return null;
                cells.Add(options.MinBy(c => CostOf(c, cells)));
            }
            return [.. cells];
        }
    }

    /// <summary>Whether the rows (or columns) are evenly spaced. A big gap is fine, it separates two groups on purpose.</summary>
    static bool HasRegularGaps(IEnumerable<int> coordinates) {
        var lines = coordinates.Distinct().Order().ToArray();
        return lines.Zip(lines.Skip(1), (a, b) => b - a).Where(gap => gap <= MAX_OFFSET).Distinct().Count() <= 1;
    }

    /// <summary>Whether the left mirrors the right (<paramref name="horizontally"/>), or the top mirrors the bottom.</summary>
    static bool IsSymmetric(Point[] cells, bool horizontally) {
        int sum = horizontally ? cells.Min(c => c.X) + cells.Max(c => c.X) : cells.Min(c => c.Y) + cells.Max(c => c.Y);
        return cells.All(c => cells.Contains(horizontally ? new Point(sum - c.X, c.Y) : new Point(c.X, sum - c.Y)));
    }

    /// <summary>The team of <paramref name="player"/>, unless the mission put them alone with the enemies: then it's the team of the other players.
    /// It happens to the 4th player in mission 21 of the vanilla campaign.</summary>
    public static int CorrectTeam(Mission mission, TankTemplate player) {
        int team = MainTeam(mission.Tanks.Where(t => t.IsPlayer));
        bool isWithEnemies = player.Team != TeamID.NoTeam && player.Team != team && mission.Tanks.Any(t => !t.IsPlayer && t.Team == player.Team);
        return isWithEnemies ? team : player.Team;
    }

    static int MainTeam(IEnumerable<TankTemplate> players) => players.GroupBy(p => p.Team).MaxBy(g => g.Count())!.Key;

    /// <summary>Every cell a tank can drive to from the <paramref name="allies"/>, with the distance to the closest one.</summary>
    static Dictionary<Point, int> Explore(MapGrid grid, Point[] allies, Dictionary<Point, int> blocks, Crossing crossing) {
        var steps = new Dictionary<Point, int>();
        var queue = new Queue<Point>();
        foreach (var ally in allies)
            if (steps.TryAdd(ally, 0)) queue.Enqueue(ally);

        while (queue.TryDequeue(out var from)) {
            foreach (var direction in _directions) {
                var to = from + direction;
                if (!grid.InBounds(to.X, to.Y) || !CanCross(to, blocks, crossing)) continue;
                if (steps.TryAdd(to, steps[from] + 1)) queue.Enqueue(to);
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
