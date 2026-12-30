using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;
using System.Linq;
using TanksRebirth.GameContent.ID;
using TanksRebirth.GameContent.Systems.Coordinates;
using TanksRebirth.GameContent.Systems.LevelSystem;

namespace TanksRebirth.GameContent.VersusMode;

/// <summary>
/// A level for the versus mode. Only its top left quarter is written (11x9), the rest is a mirror image, so that no side has an advantage.
/// <para>. floor, # wood, x cork, o hole, S spawn (2 per quarter), Z a place for the hill (the center always is one),
/// T teleporter (leads to the opposite corner)</para>
/// </summary>
public sealed class VersusArena {
    const int WIDTH = MapGrid.STD_WIDTH, HEIGHT = MapGrid.STD_HEIGHT, QUARTER_W = 11, QUARTER_H = 9;

    readonly string _french, _english;
    readonly char[,] _cells = new char[WIDTH, HEIGHT];

    public string Name => VersusText.Tr(_french, _english);
    /// <summary>In order around the center, so that neighbors in the list are neighbors in the arena.</summary>
    public Point[] Spawns { get; }
    /// <summary>Where a tank can go without breaking anything.</summary>
    public HashSet<Point> Reachable { get; }
    readonly List<Point> _zones = [];

    VersusArena(string french, string english, params string[] quarter) {
        _french = french;
        _english = english;

        var spawns = new List<Point>();
        for (int x = 0; x < WIDTH; x++) {
            for (int y = 0; y < HEIGHT; y++) {
                char cell = quarter[Math.Min(y, HEIGHT - 1 - y)][Math.Min(x, WIDTH - 1 - x)];
                _cells[x, y] = cell;
                if (cell == 'S') spawns.Add(new(x, y));
                if (cell == 'Z') _zones.Add(new(x, y));
            }
        }
        var center = new Vector2(WIDTH - 1, HEIGHT - 1) / 2f;
        Spawns = [.. spawns.OrderBy(s => MathF.Atan2(s.Y - center.Y, s.X - center.X))];
        Reachable = FindReachable();
    }

    public char this[int x, int y] => _cells[x, y];

    /// <summary>The places of the hill in the world, the center first.</summary>
    public Vector2[] GetZones() => [MapGrid.Current.Center, .. _zones.Select(z => MapGrid.Current.CellToWorld(z.X, z.Y))];

    static bool IsOpen(char cell) => cell is '.' or 'S' or 'Z' or 'T';

    HashSet<Point> FindReachable() {
        var reached = new HashSet<Point>();
        if (Spawns.Length == 0) return reached;
        var open = new Queue<Point>([Spawns[0]]);
        reached.Add(Spawns[0]);
        while (open.TryDequeue(out var cell)) {
            foreach (var (dx, dy) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) }) {
                var next = new Point(cell.X + dx, cell.Y + dy);
                if (next.X < 0 || next.Y < 0 || next.X >= WIDTH || next.Y >= HEIGHT || !IsOpen(_cells[next.X, next.Y])) continue;
                if (reached.Add(next)) open.Enqueue(next);
            }
        }
        return reached;
    }

    /// <summary>What makes this arena unplayable, or null.</summary>
    public string? FindProblem() {
        if (Spawns.Length != GameHandler.MAX_PLAYERS) return $"{Spawns.Length} spawns";
        if (Spawns.FirstOrDefault(s => !Reachable.Contains(s), new(-1)) is { X: >= 0 } spawn) return $"spawn {spawn} isolated";
        if (_zones.FirstOrDefault(z => !Reachable.Contains(z), new(-1)) is { X: >= 0 } zone) return $"zone {zone} isolated";
        if (!Reachable.Contains(new(QUARTER_W - 1, QUARTER_H - 1))) return "center isolated";
        return null;
    }

    public Mission ToMission() {
        var blocks = new List<BlockTemplate>();
        byte link = 1;
        for (int x = 0; x < WIDTH; x++) {
            for (int y = 0; y < HEIGHT; y++) {
                var position = new Point(x, y);
                switch (_cells[x, y]) {
                    case '#': blocks.Add(new() { Type = BlockID.Wood, Stack = 1, Position = position }); break;
                    case 'x': blocks.Add(new() { Type = BlockID.Cork, Stack = 1, Position = position }); break;
                    case 'o': blocks.Add(new() { Type = BlockID.Hole, Stack = 1, Position = position }); break;
                    // the pair is made when its left half comes
                    case 'T' when x < WIDTH / 2:
                        blocks.Add(new() { Type = BlockID.Teleporter, Stack = 1, Position = position, TpLink = link });
                        blocks.Add(new() { Type = BlockID.Teleporter, Stack = 1, Position = new(WIDTH - 1 - x, HEIGHT - 1 - y), TpLink = link });
                        link++;
                        break;
                }
            }
        }
        return new Mission([], [.. blocks]) { Name = Name };
    }

    #region Levels

    // the camera looks from the bottom: a wall hides the lower half of the cell above it, so narrow lanes should be vertical

    public static readonly VersusArena[] All = [
        new("La place", "The Square",
            "..........#",
            ".S......S.#",
            "...........",
            "..##.......",
            "..#....xx..",
            "...Z...x...",
            "...........",
            "....#......",
            "....#......"),
        new("Les quatre coins", "Four Corners",
            ".....#.....",
            ".S...#...Z.",
            "...S.x.....",
            ".....#..#..",
            "........#..",
            "####x#.....",
            "...........",
            "..#...#....",
            "..#...#...."),
        new("Le labyrinthe", "The Maze",
            "...#.....#.",
            ".S.#.##..#.",
            "...#..#....",
            ".#..Z.#.##.",
            ".####.#....",
            "......#.S#.",
            "###.#...#..",
            "....#.#....",
            "..#...#..#."),
        new("La forteresse", "The Fortress",
            "..........#",
            ".S...#....#",
            ".....#..S..",
            "...Z.......",
            ".##..####x.",
            ".....#.....",
            ".....x...#.",
            "..#..#.....",
            "..#........"),
        new("Le gruyère", "Swiss Cheese",
            "...........",
            ".S..oo..S..",
            "....oo.....",
            "..o.....oo.",
            "..o..#.....",
            "....Z..o...",
            ".oo....o...",
            ".....o.....",
            "...o......."),
        new("Tout en liège", "All Cork",
            "...x...x...",
            ".S.x.x..S..",
            ".....x.....",
            "xx.x.x.xxx.",
            "...xx....x.",
            ".x.Z..xx...",
            ".xx.x..x.x.",
            "...xx......",
            ".x....x...."),
        new("Les portails", "The Portals",
            ".....#.....",
            ".S...#..S..",
            ".....#.....",
            ".T.......##",
            ".....#.....",
            "####.#.#...",
            ".....#.#...",
            "..Z........",
            ".....#....."),
        new("Les couloirs", "The Corridors",
            "....#......",
            ".S..#..#.S.",
            ".#.....#...",
            ".#..#..#..#",
            ".#..#.....#",
            "..Z.#..#...",
            ".#.....#...",
            ".#..#..#...",
            "....#......")
    ];

    #endregion

    /// <summary>A new arena every time, always playable.</summary>
    public static VersusArena Generate(Random random) {
        for (int attempt = 0; attempt < 100; attempt++) {
            var quarter = new char[QUARTER_W, QUARTER_H];
            for (int x = 0; x < QUARTER_W; x++)
                for (int y = 0; y < QUARTER_H; y++)
                    quarter[x, y] = '.';

            quarter[random.Next(0, 3), random.Next(0, 3)] = 'S';
            if (random.Next(2) == 0) quarter[random.Next(7, 9), random.Next(0, 3)] = 'S';
            else quarter[random.Next(0, 3), random.Next(5, 7)] = 'S';
            quarter[random.Next(4, 7), random.Next(3, 6)] = 'Z';

            int pieces = random.Next(6, 10);
            for (int i = 0; i < pieces; i++) {
                char material = random.Next(10) switch { < 6 => '#', < 9 => 'x', _ => 'o' };
                bool horizontal = random.Next(2) == 0;
                int length = random.Next(1, 5), startX = random.Next(QUARTER_W), startY = random.Next(QUARTER_H);
                for (int k = 0; k < length; k++) {
                    int x = startX + (horizontal ? k : 0), y = startY + (horizontal ? 0 : k);
                    if (x >= QUARTER_W || y >= QUARTER_H || quarter[x, y] != '.') break;
                    // leaves some room in the middle, for the zone and the crown
                    if (x >= QUARTER_W - 2 && y >= QUARTER_H - 2) break;
                    quarter[x, y] = material;
                }
            }

            var rows = Enumerable.Range(0, QUARTER_H).Select(y => string.Concat(Enumerable.Range(0, QUARTER_W).Select(x => quarter[x, y])));
            var arena = new VersusArena("Au hasard", "Random", [.. rows]);
            if (arena.FindProblem() is null && arena.Reachable.Count > WIDTH * HEIGHT * 0.55f) return arena;
        }
        return All[0];
    }
}
