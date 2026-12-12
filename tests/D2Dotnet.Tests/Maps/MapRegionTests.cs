using D2Dotnet.Maps;

namespace D2Dotnet.Tests.Maps;

/// <summary>
/// <see cref="MapGrid.LargestRegion"/> and <see cref="MapGrid.ReachableFrom"/> against the SampleBot's old
/// <c>Bot.MainRegion</c> flood fill (kept here verbatim), and <see cref="MapLevel.FindPreset(ObjectId)"/>, on hand-made
/// and random levels (no map generation: quick).
/// </summary>
public sealed class MapRegionTests
{
    // A level whose top-left tile is (tileX, tileY), its collision map drawn row by row: '.' walkable, '#' blocked.
    private static MapLevel Level(int tileX, int tileY, params string[] rows) => new()
    {
        Id = AreaId.BloodMoor,
        Bounds = new Rect(tileX, tileY, rows[0].Length / MapLevel.SubtilesPerTile, rows.Length / MapLevel.SubtilesPerTile),
        Collision = new CollisionMap(rows[0].Length, rows.Length,
            rows.SelectMany(r => r.Select(c => c == '.' ? (ushort)0 : CollisionMap.BlockPlayer)).ToArray()),
    };

    private static MapLevel RandomLevel(int seed, double walls)
    {
        var random = new Random(seed);
        var rows = Enumerable.Range(0, 20).Select(_ => new string(Enumerable.Range(0, 25).Select(_ => random.NextDouble() < walls ? '#' : '.').ToArray())).ToArray();
        return Level(3 + seed % 4, 7 + seed % 3, rows);
    }

    // Bot.MainRegion's flood fill before it moved (stage 11), verbatim but for its cache.
    private static HashSet<Point> OldMainRegion(MapLevel level)
    {
        var grid = new MapGrid(level);
        var seen = new HashSet<Point>();
        HashSet<Point> best = [];
        int left = level.Bounds.Left * 5, top = level.Bounds.Top * 5, right = level.Bounds.Right * 5, bottom = level.Bounds.Bottom * 5;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var start = new Point(x, y);
                if (!grid.IsWalkable(start) || !seen.Add(start))
                    continue;
                var part = new HashSet<Point> { start };
                var queue = new Queue<Point>([start]);
                while (queue.Count > 0)
                {
                    var c = queue.Dequeue();
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var n = new Point(c.X + dx, c.Y + dy);
                            if ((dx, dy) == (0, 0) || n.X < left || n.Y < top || n.X >= right || n.Y >= bottom || !grid.IsWalkable(n)
                                || (dx != 0 && dy != 0 && (!grid.IsWalkable(new Point(c.X + dx, c.Y)) || !grid.IsWalkable(new Point(c.X, c.Y + dy)))))
                                continue;
                            if (seen.Add(n))
                            {
                                part.Add(n);
                                queue.Enqueue(n);
                            }
                        }
                    }
                }

                if (part.Count > best.Count)
                    best = part;
            }
        }

        return best;
    }

    private static Rect SubtileBounds(MapLevel level) =>
        Rect.FromEdges(level.Bounds.Left * 5, level.Bounds.Top * 5, level.Bounds.Right * 5, level.Bounds.Bottom * 5);

    [Fact]
    public void LargestRegion_IsTheOldMainRegion_OnRandomLevels()
    {
        for (var seed = 0; seed < 200; seed++)
        {
            var level = RandomLevel(seed, walls: 0.25 + seed % 5 * 0.08);
            var old = OldMainRegion(level);
            var grid = new MapGrid(level);
            Assert.True(old.SetEquals(grid.LargestRegion(SubtileBounds(level))), $"seed {seed}");
            Assert.True(old.SetEquals(grid.LargestRegion()), $"seed {seed}, the grid's bounds");
        }
    }

    [Fact]
    public void LargestRegion_LeavesOutPockets_AndNeverCutsACorner()
    {
        // Subtiles 50..59 by 100..104: a room of 9 on the left, a pocket of 4 on the right touching it only diagonally.
        var level = Level(10, 20,
            "...#######",
            "...#######",
            "...#######",
            "###..#####",
            "###..#####");
        var grid = new MapGrid(level);

        var main = grid.LargestRegion();

        Assert.Equal(9, main.Count);
        Assert.All(main, p => Assert.True(p.X <= 52 && p.Y <= 102));
        Assert.Equal(4, grid.ReachableFrom(new Point(53, 103)).Count);
        Assert.True(main.SetEquals(grid.ReachableFrom(new Point(51, 101))));
        Assert.Empty(grid.ReachableFrom(new Point(55, 100)));
        Assert.Empty(grid.ReachableFrom(new Point(40, 100)));
        // Bounds cut the walk short.
        Assert.Equal(6, grid.ReachableFrom(new Point(50, 100), new Rect(50, 100, 2, 3)).Count);
    }

    [Fact]
    public void ReachableFrom_IsThePartOfTheLargestRegion_ItStartsIn()
    {
        for (var seed = 0; seed < 50; seed++)
        {
            var level = RandomLevel(seed, walls: 0.4);
            var grid = new MapGrid(level);
            var main = grid.LargestRegion();
            if (main.Count == 0)
                continue;
            Assert.True(main.SetEquals(grid.ReachableFrom(main.First())), $"seed {seed}");
        }
    }

    [Fact]
    public void FindPreset_IsTheFirstOfTheClass_InWorldSubtiles()
    {
        var level = new MapLevel
        {
            Id = AreaId.HallsOfTheDeadLevel3,
            Bounds = new Rect(10, 20, 4, 4),
            Presets =
            [
                new PresetUnit(PresetKind.Npc, (int)ObjectId.HoradricCubeChest, new Point(1, 1)),
                new PresetUnit(PresetKind.Object, (int)ObjectId.HoradricCubeChest, new Point(3, 4)),
                new PresetUnit(PresetKind.Object, (int)ObjectId.HoradricCubeChest, new Point(9, 9)),
                new PresetUnit(PresetKind.Npc, (int)MonsterId.Andariel, new Point(7, 2)),
            ],
        };

        Assert.Equal(new Point(53, 104), level.FindPreset(ObjectId.HoradricCubeChest));
        Assert.Equal(new Point(57, 102), level.FindPreset(MonsterId.Andariel));
        Assert.Null(level.FindPreset(ObjectId.Bank));
        Assert.Null(level.FindPreset(MonsterId.Duriel));
        Assert.Null(new MapLevel().FindPreset(ObjectId.Bank));
    }
}
