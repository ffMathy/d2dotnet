using D2Dotnet.Maps;

namespace D2Dotnet.Tests.Maps;

/// <summary>World coordinates of levels, and paths across them, on hand-made levels.</summary>
public sealed class MapGridTests
{
    // A level whose top-left tile is (tileX, tileY), its collision map drawn row by row: '.' walkable, '#' blocked,
    // 'm' a missile barrier (walkable), ' ' uncovered.
    private static MapLevel Level(AreaId id, int tileX, int tileY, params string[] rows)
    {
        var width = rows[0].Length;
        var cells = rows.SelectMany(r => r.Select(c => c switch
        {
            '.' => (ushort)0,
            '#' => CollisionMap.BlockPlayer,
            'm' => CollisionMap.MissileBarrier,
            _ => CollisionMap.Uncovered,
        })).ToArray();
        return new MapLevel
        {
            Id = id,
            Bounds = new Rect(tileX, tileY, width / MapLevel.SubtilesPerTile, rows.Length / MapLevel.SubtilesPerTile),
            Collision = new CollisionMap(width, rows.Length, cells),
        };
    }

    // Subtiles 50..54 by 100..104.
    private static readonly MapLevel Town = Level(AreaId.RogueEncampment, 10, 20,
        ".....",
        ".###.",
        ".#...",
        ".#.#.",
        "...#.");

    // Right of the town: subtiles 55..64 by 100..104.
    private static readonly MapLevel Moor = Level(AreaId.BloodMoor, 11, 20,
        "..........",
        "########..",
        "..........",
        "..........",
        "    ......");

    [Theory]
    [InlineData(5, 5, true)]
    [InlineData(2, 2, true)] // the rock's corner beside them
    [InlineData(3, 2, false)] // the rock right below them
    [InlineData(4, 3, false)] // in the rock
    [InlineData(5, 0, false)] // at the level's edge
    public void HasRoomToStand_TheFourSubtilesBesideThem_AreFreeToo(int x, int y, bool room)
    {
        var grid = new MapGrid(Level(AreaId.BloodMoor, 0, 0,
            "..........",
            "..........",
            "..........",
            "...###....",
            "..........",
            "..........",
            "..........",
            "..........",
            "..........",
            ".........."));
        Assert.Equal(room, grid.HasRoomToStand(new Point(x, y)));
    }

    // (The fire bowl on the way to Jamella: a path one subtile past it let nobody through, 39 stalls.)
    [Theory]
    [InlineData(15, true)] // round it, with room
    [InlineData(3, false)] // a passage as wide as this: past it all the same
    public void FindPath_KeepsRoomBesideAnObject_WhereThereIs(int height, bool room)
    {
        var middle = height / 2;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 8, 3), Collision = new CollisionMap(40, 15, [.. Enumerable.Range(0, 40 * 15).Select(i => i / 40 < height ? (ushort)0 : CollisionMap.BlockPlayer)]) });
        grid.Overlay(new Rect(20, middle, 1, 1), [CollisionMap.Object]);
        var path = grid.FindPath(new Point(5, middle), new Point(35, middle))!;
        Assert.Equal(room, !path.Any(p => Math.Abs(p.X - 20) + Math.Abs(p.Y - middle) <= 1));
        Assert.InRange(path.Count, 31, 33);
        Assert.Equal(room, !grid.FindPathTo(new Point(5, middle), p => p.X == 35)!.Any(p => Math.Abs(p.X - 20) + Math.Abs(p.Y - middle) <= 1));
    }

    // (The Arreat Plateau's rampart: a gap two subtiles wide lets no character through; they walked at it for five minutes.)
    [Theory]
    [InlineData(2, true, 30)] // too narrow: the wide gap farther on
    [InlineData(3, true, 5)] // room enough: straight through
    [InlineData(2, false, 5)] // no other way: at it all the same
    public void FindPath_LeavesAGapTooNarrowToStandIn_ForAWiderOneFartherOn(int gap, bool wideOne, int crossedAt)
    {
        const int Wall = 20;
        var grid = new MapGrid(new MapLevel
        {
            Id = AreaId.BloodMoor,
            Bounds = new Rect(0, 0, 8, 8),
            Collision = new CollisionMap(40, 40, [.. Enumerable.Range(0, 40 * 40).Select(i =>
                i % 40 is >= Wall and < Wall + 10 && !(i / 40 >= 5 && i / 40 < 5 + gap) && !(wideOne && i / 40 is >= 30 and < 36) ? CollisionMap.BlockPlayer : (ushort)0)]),
        });
        var path = grid.FindPath(new Point(5, 6), new Point(38, 6))!;
        Assert.InRange(path.First(p => p.X == Wall + 5).Y, crossedAt, crossedAt + 5);
        Assert.InRange(grid.FindPathTo(new Point(5, 6), p => p.X == 38)!.First(p => p.X == Wall + 5).Y, crossedAt, crossedAt + 5);
    }

    // (What lies right against a wall is still reached by the short way.)
    [Fact]
    public void FindPathTo_AtTheEndOfTheWay_AWallBesideItCostsNothing()
    {
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 8, 3), Collision = new CollisionMap(40, 15, [.. Enumerable.Range(0, 40 * 15).Select(i => i / 40 < 14 ? (ushort)0 : CollisionMap.BlockPlayer)]) });
        Assert.NotNull(grid.FindPathTo(new Point(5, 10), p => p == new Point(12, 13), maxLength: 12));
        Assert.NotNull(grid.FindPath(new Point(5, 13), new Point(12, 13), null, 40));
    }

    [Fact]
    public void Overlay_TheGamesCollision_DecidesWhereItLies()
    {
        // The moor's open row 102 is a wall in the game (subtiles 55..64), and its wall at 101 has a gap at 58.
        var grid = new MapGrid(Town, Moor);
        Assert.NotNull(grid.FindPath(new Point(56, 100), new Point(56, 103)));
        var cells = new ushort[10 * 3];
        for (var x = 0; x < 10; x++)
        {
            cells[x] = 0; // row 100: open, as the map
            cells[10 + x] = x == 3 || x >= 8 ? (ushort)0 : CollisionMap.BlockPlayer; // row 101: the wall to 62, a gap at 58
            cells[20 + x] = CollisionMap.BlockPlayer; // row 102: a wall the map does not hold
        }

        var differ = grid.Overlay(new Rect(55, 100, 10, 3), cells);

        Assert.Equal(11, differ.Count); // the gap at 58,101 and the ten subtiles of row 102
        Assert.Contains(new Point(58, 101), differ);
        Assert.True(grid.IsWalkable(new Point(58, 101)));
        Assert.False(grid.IsWalkable(new Point(60, 102)));
        Assert.True(grid.IsWalkable(new Point(60, 103))); // outside the room: the map
        // The way down goes round through the town now, never over the new wall.
        var path = grid.FindPath(new Point(56, 100), new Point(56, 103));
        Assert.NotNull(path);
        Assert.DoesNotContain(path, p => p.Y == 102 && p.X >= 55);

        // Laid again at the same place: the newer one counts (the gap closed, row 102 open again as on the map).
        Array.Fill(cells, (ushort)0, 20, 10);
        cells[13] = CollisionMap.BlockPlayer;
        Assert.Empty(grid.Overlay(new Rect(55, 100, 10, 3), cells));
        Assert.False(grid.IsWalkable(new Point(58, 101)));
        Assert.True(grid.IsWalkable(new Point(60, 102)));
    }

    [Fact]
    public void Overlay_AnObjectInTheGamesCollision_BlocksWalking_AUnitDoesNot()
    {
        // The moor's row 103, open on the map: an object (a 3x1 corpse on a stake) at 57..59, the player themselves at 61.
        var grid = new MapGrid(Town, Moor);
        var cells = new ushort[10];
        cells[2] = cells[3] = cells[4] = CollisionMap.Object;
        cells[6] = 0x1080; // the player's own subtile
        cells[7] = 0x0080;

        var differ = grid.Overlay(new Rect(55, 103, 10, 1), cells);

        Assert.Equal([new Point(57, 103), new Point(58, 103), new Point(59, 103)], differ);
        Assert.False(grid.IsWalkable(new Point(58, 103)));
        Assert.True(grid.IsWalkable(new Point(61, 103)));
        Assert.True(grid.IsWalkable(new Point(62, 103)));
        Assert.Equal((ushort)CollisionMap.Object, grid.LiveFlags(new Point(57, 103)));
        Assert.Null(grid.LiveFlags(new Point(57, 102)));
    }

    [Fact]
    public void Origin_AndConversions_AreInSubtiles()
    {
        Assert.Equal(new Point(50, 100), Town.Origin);
        Assert.Equal(new Point(52, 103), Town.ToWorld(new Point(2, 3)));
        Assert.Equal(new Point(2, 3), Town.ToLocal(new Point(52, 103)));
    }

    [Fact]
    public void IsWalkable_AndLevelAt_LookAcrossLevels()
    {
        var grid = new MapGrid(Town, Moor);
        Assert.Equal(new Rect(50, 100, 15, 5), grid.Bounds);
        Assert.True(grid.IsWalkable(new Point(50, 100)));
        Assert.False(grid.IsWalkable(new Point(51, 101))); // a town wall
        Assert.True(grid.IsWalkable(new Point(60, 100)));  // the moor
        Assert.False(grid.IsWalkable(new Point(55, 104))); // uncovered in the moor
        Assert.False(grid.IsWalkable(new Point(49, 100))); // outside every level
        Assert.Same(Moor, grid.LevelAt(new Point(62, 102)));
        Assert.Null(grid.LevelAt(new Point(55, 104)));
    }

    [Fact]
    public void FindPath_CrossesLevels_AroundWalls_WithoutCuttingCorners()
    {
        // The town and the moor with each subtile drawn three wide, so there is room to stand in the middle of every passage.
        static MapLevel Wide(MapLevel of, int tileX) => new()
        {
            Id = of.Id,
            Bounds = new Rect(tileX, 20, of.Bounds.Width * 3, of.Bounds.Height * 3),
            Collision = new CollisionMap(of.Collision!.Width * 3, of.Collision.Height * 3,
                [.. Enumerable.Range(0, of.Collision.Width * of.Collision.Height * 9).Select(i => of.Collision[i % (of.Collision.Width * 3) / 3, i / (of.Collision.Width * 3) / 3])]),
        };
        var grid = new MapGrid(Wide(Town, 10), Wide(Moor, 13));
        var path = grid.FindPath(new Point(57, 110), new Point(81, 101))!;

        Assert.Equal(new Point(57, 110), path[0]);
        Assert.Equal(new Point(81, 101), path[^1]);
        Assert.All(path, p => Assert.True(grid.IsWalkable(p), $"{p} is not walkable"));
        for (var i = 1; i < path.Count; i++)
        {
            var (a, b) = (path[i - 1], path[i]);
            Assert.True(Math.Max(Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y)) == 1, $"{a} -> {b} is not one step");
            if (a.X != b.X && a.Y != b.Y)
                Assert.True(grid.IsWalkable(new Point(b.X, a.Y)) && grid.IsWalkable(new Point(a.X, b.Y)), $"{a} -> {b} cuts a corner");
        }

        // The short way climbs the town's right column and follows the top row into the moor, rather than going round
        // the moor's wall on its far side, in the middle of each passage.
        Assert.InRange(path.Count, 25, 34);
        Assert.Contains(new Point(63, 104), path);
        Assert.Contains(new Point(66, 101), path);
        Assert.All(path.Skip(4).SkipLast(4), p => Assert.True(grid.HasRoomToStand(p), $"{p} has no room")); // (at the ends it is not asked)
    }

    [Fact]
    public void FindPath_MovesBlockedEnds_AndIsNullWhenNothingJoins()
    {
        var grid = new MapGrid(Town, Moor);
        var path = grid.FindPath(new Point(52, 101), new Point(50, 104))!; // starts in a wall
        Assert.Equal(grid.NearestWalkable(new Point(52, 101)), path[0]);
        Assert.NotEqual(new Point(52, 101), path[0]);

        var island = new MapGrid(Level(AreaId.DenOfEvil, 0, 0,
            ".#...",
            "##...",
            ".....",
            ".....",
            "....."));
        Assert.Null(island.FindPath(new Point(0, 0), new Point(4, 4)));
        Assert.Null(island.NearestWalkable(new Point(100, 100), radius: 3));
    }

    /// <summary>Looked for in the strip along the line only, a blocked cell is found exactly where a look through the whole rectangle round it finds one.</summary>
    [Theory]
    [InlineData(0.5f)]
    [InlineData(1f)]
    [InlineData(1.5f)]
    [InlineData(2.7f)]
    public void A_wide_line_is_clear_exactly_when_no_blocked_cell_lies_within_its_width(float halfWidth)
    {
        const int Side = 60;
        var random = new Random(27);
        var flags = new ushort[Side * Side];
        for (var i = 0; i < 90; i++)
            flags[random.Next(flags.Length)] = CollisionMap.MissileFlight;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, Side / 5, Side / 5), Collision = new CollisionMap(Side, Side, flags) });
        var clear = 0;
        for (var i = 0; i < 5000; i++)
        {
            Point from = new(random.Next(5, Side - 5), random.Next(5, Side - 5)), to = new(random.Next(5, Side - 5), random.Next(5, Side - 5));
            double dx = to.X - from.X, dy = to.Y - from.Y, length = Math.Sqrt(dx * dx + dy * dy);
            var blocked = !grid.IsLineClear(from, to);
            for (var cell = 0; cell < flags.Length && !blocked && length >= 1; cell++)
            {
                var at = new Point(cell % Side, cell / Side);
                double ox = at.X - from.X, oy = at.Y - from.Y, along = (ox * dx + oy * dy) / length;
                blocked = flags[cell] != 0 && at != from && at != to && along > 0 && along < length && Math.Abs(ox * dy - oy * dx) / length <= halfWidth;
            }

            Assert.Equal(!blocked, grid.IsLineClear(from, to, halfWidth));
            clear += blocked ? 0 : 1;
        }

        Assert.InRange(clear, 100, 4900);
    }

    [Fact]
    public void IsLineClear_StopsAtWallsAndBarriers_NotAtTheEnds()
    {
        var grid = new MapGrid(Town, Moor);
        Assert.False(grid.IsLineClear(new Point(52, 100), new Point(52, 102))); // the town wall at (52,101)
        Assert.True(grid.IsLineClear(new Point(54, 100), new Point(54, 104)));  // the town's open right column
        Assert.True(grid.IsLineClear(new Point(50, 100), new Point(60, 100)));  // along the top row, into the moor
        Assert.False(grid.IsLineClear(new Point(57, 100), new Point(57, 103))); // the moor's wall
        Assert.True(grid.IsLineClear(new Point(51, 101), new Point(51, 101)));  // the same cell: nothing between
        Assert.True(grid.IsLineClear(new Point(52, 100), new Point(52, 101)));  // next to each other: nothing between
        Assert.False(grid.IsLineClear(new Point(56, 103), new Point(56, 106))); // off the levels

        var barrier = new MapGrid(Level(AreaId.DenOfEvil, 0, 0,
            ".....",
            "..m..",
            ".....",
            ".....",
            "....."));
        Assert.True(barrier.IsWalkable(new Point(2, 1)));
        Assert.False(barrier.IsLineClear(new Point(2, 0), new Point(2, 3)));                         // a missile stops
        Assert.True(barrier.IsLineClear(new Point(2, 0), new Point(2, 3), CollisionMap.BlockPlayer)); // a walker does not
        Assert.False(barrier.IsLineClear(new Point(0, 0), new Point(4, 2)));                          // a diagonal through it
    }

    [Fact]
    public void IsLineClear_OverTheGamesOwnRooms_FliesOverLavaButNotThroughWalls()
    {
        var grid = new MapGrid(Level(AreaId.ChaosSanctuary, 0, 0,
            ".....",
            ".....",
            ".....",
            ".....",
            "....."));
        // The running game's room: row 1 lava (0x0001, walking only), row 3 a wall (0x0007), at column 2.
        var cells = new ushort[25];
        cells[1 * 5 + 2] = 0x0001;
        cells[3 * 5 + 2] = 0x0007;
        grid.Overlay(new Rect(0, 0, 5, 5), cells);

        Assert.False(grid.IsWalkable(new Point(2, 1)));
        Assert.True(grid.IsLineClear(new Point(2, 0), new Point(2, 2)));  // over the lava
        Assert.False(grid.IsLineClear(new Point(2, 2), new Point(2, 4))); // into the wall

        // Without the game's room, the generated map's lava is taken to stop it.
        var generated = new MapGrid(Level(AreaId.ChaosSanctuary, 0, 0,
            ".....",
            "..#..",
            "....."));
        Assert.False(generated.IsLineClear(new Point(2, 0), new Point(2, 2)));
    }

    [Fact]
    public void IsLineClear_WithAWidth_CatchesTheCornerAThinLineSlipsPast()
    {
        var grid = new MapGrid(Level(AreaId.ColdPlains, 0, 0,
            "..........",
            "....#.....",
            "..........",
            "..........",
            ".....#...."));

        // The thin line from (0,0) to (9,4) passes (4,2), under the wall's end at (4,1); a bolt 1.5 wide clips it.
        Assert.True(grid.IsLineClear(new Point(0, 0), new Point(9, 4)));
        Assert.False(grid.IsLineClear(new Point(0, 0), new Point(9, 4), halfWidth: 0.75f));
        Assert.True(grid.IsLineClear(new Point(0, 0), new Point(9, 4), halfWidth: 0.5f));

        // A wall beside the target, or behind it, does not count.
        Assert.True(grid.IsLineClear(new Point(0, 3), new Point(5, 3), halfWidth: 0.75f));
        Assert.True(grid.IsLineClear(new Point(0, 2), new Point(4, 2), halfWidth: 1f));
        Assert.True(grid.IsLineClear(new Point(2, 1), new Point(3, 1), halfWidth: 0.75f));
    }

    [Fact]
    public void Constructor_RejectsNoLevels_AndLevelsWithoutCollision()
    {
        Assert.Throws<ArgumentException>(() => new MapGrid());
        Assert.Throws<ArgumentException>(() => new MapGrid(new MapLevel { Id = AreaId.BloodMoor }));
    }

    [Fact]
    public void Reaches_AnswersAsThePathSearchDoes_AlsoAfterTheGridChanged()
    {
        var random = new Random(7);
        string Row() => new([.. Enumerable.Range(0, 80).Select(_ => random.Next(100) < 20 ? '#' : '.')]);
        var grid = new MapGrid(Level(AreaId.BloodMoor, 0, 0, [.. Enumerable.Range(0, 80).Select(_ => Row())]));
        Point Any() => new(random.Next(80), random.Next(80));
        var (reached, not) = (0, 0);
        for (var round = 0; round < 60; round++)
        {
            var from = Any();
            for (var i = 0; i < 10; i++)
            {
                var to = Any();
                if (i % 3 == 1)
                    grid.Block(new Point(from.X + random.Next(-6, 7), from.Y + random.Next(-6, 7)), radius: 1);
                else if (i % 3 == 2)
                    grid.Overlay(new Rect(Math.Clamp(from.X, 1, 76), Math.Clamp(from.Y, 1, 76), 3, 1), [0, CollisionMap.BlockPlayer, 0]);
                var found = grid.FindPathTo(from, p => p.DistanceTo(to) <= 2, maxLength: 36) is not null;
                Assert.Equal(found, grid.Reaches(from, to, within: 2, maxLength: 36));
                (reached, not) = found ? (reached + 1, not) : (reached, not + 1);
            }
        }

        Assert.True(reached > 50 && not > 50, $"{reached} reached, {not} not");
    }
}

/// <summary>Routes across an act's levels, on hand-made levels.</summary>
public sealed class RouteTests
{
    private static MapLevel L(AreaId id, params (AreaId To, ExitKind Kind)[] exits) => new()
    {
        Id = id,
        Exits = [.. exits.Select((e, i) => new LevelExit(e.To, new Point(i, i), e.Kind))],
    };

    private static readonly GeneratedAct Act = new()
    {
        Act = ActId.Act1,
        Levels =
        [
            L(AreaId.RogueEncampment, (AreaId.BloodMoor, ExitKind.Seam), (AreaId.BloodMoor, ExitKind.Seam)),
            L(AreaId.BloodMoor, (AreaId.RogueEncampment, ExitKind.Seam), (AreaId.ColdPlains, ExitKind.Seam), (AreaId.DenOfEvil, ExitKind.Warp)),
            L(AreaId.ColdPlains, (AreaId.BloodMoor, ExitKind.Seam), (AreaId.BurialGrounds, ExitKind.Seam), (AreaId.CaveLevel1, ExitKind.Warp)),
            L(AreaId.DenOfEvil, (AreaId.BloodMoor, ExitKind.Warp)),
            L(AreaId.BurialGrounds, (AreaId.ColdPlains, ExitKind.Seam)),
            L(AreaId.CaveLevel1),
            L(AreaId.StonyField),
        ],
    };

    [Fact]
    public void FindRoute_CrossesTheFewestLevels_WithEveryExitOfEachStep()
    {
        var route = Act.FindRoute(AreaId.RogueEncampment, AreaId.BurialGrounds)!;
        Assert.Equal([AreaId.BloodMoor, AreaId.ColdPlains, AreaId.BurialGrounds], route.Select(s => s.To.Id));
        Assert.Equal([AreaId.RogueEncampment, AreaId.BloodMoor, AreaId.ColdPlains], route.Select(s => s.From.Id));
        Assert.Equal(2, route[0].Exits.Count); // both points of the town's border with the moor
        Assert.All(route, s => Assert.All(s.Exits, e => Assert.Equal(s.To.Id, e.Destination)));

        Assert.Equal([AreaId.BloodMoor, AreaId.RogueEncampment], Act.FindRoute(AreaId.DenOfEvil, AreaId.RogueEncampment)!.Select(s => s.To.Id));
    }

    [Fact]
    public void FindRoute_IsEmptyForTheSameLevel_AndNullWithoutAWay()
    {
        Assert.Empty(Act.FindRoute(AreaId.BloodMoor, AreaId.BloodMoor)!);
        Assert.Null(Act.FindRoute(AreaId.CaveLevel1, AreaId.RogueEncampment)); // the cave has no exit back
        Assert.Null(Act.FindRoute(AreaId.RogueEncampment, AreaId.StonyField)); // nothing leads there
        Assert.Null(Act.FindRoute(AreaId.RogueEncampment, AreaId.LutGholein)); // not in the act
    }
}

/// <summary>Paths to the nearest subtile a goal accepts.</summary>
public sealed class PathToGoalTests
{
    [Fact]
    public void FindPathTo_ReachesTheNearestGoal_AroundWalls_OrNull()
    {
        var level = new MapLevel
        {
            Id = AreaId.RogueEncampment,
            Bounds = new Rect(0, 0, 1, 1),
            Collision = new CollisionMap(5, 5,
            [
                0, 1, 0, 0, 0,
                0, 1, 0, 1, 0,
                0, 1, 0, 1, 0,
                0, 1, 0, 1, 0,
                0, 0, 0, 1, 0,
            ]),
        };
        var grid = new MapGrid(level);

        // From the left column to the right one: down, through the gap at the bottom, up the middle, over the top.
        var path = grid.FindPathTo(new Point(0, 0), p => p.X == 4)!;
        Assert.Equal(new Point(0, 0), path[0]);
        Assert.Equal(4, path[^1].X);
        Assert.All(path, p => Assert.True(grid.IsWalkable(p)));
        Assert.Contains(new Point(1, 4), path);

        Assert.Equal([new Point(0, 0)], grid.FindPathTo(new Point(0, 0), p => p.X == 0)); // already there
        Assert.Null(grid.FindPathTo(new Point(0, 0), p => p.X == 5)); // no such subtile

        // The way round is 12 steps: a search limited to 10 gives up, one limited to 12 finds it.
        Assert.Null(grid.FindPathTo(new Point(0, 0), p => p.X == 4, maxLength: 10));
        Assert.NotNull(grid.FindPathTo(new Point(0, 0), p => p.X == 4, maxLength: 12));
    }
}

/// <summary>Obstacles added to a grid.</summary>
public sealed class BlockTests
{
    [Fact]
    public void Block_MakesSubtilesUnwalkable_AndPathsGoRound_UntilCleared()
    {
        var level = new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 1, 1), Collision = new CollisionMap(5, 5, new ushort[25]) };
        var grid = new MapGrid(level);
        Assert.Equal(5, grid.FindPath(new Point(0, 2), new Point(4, 2))!.Count); // straight across

        grid.Block(new Point(2, 2), radius: 1);
        Assert.Equal(9, grid.Blocked.Count);
        Assert.False(grid.IsWalkable(new Point(3, 3)));
        var path = grid.FindPath(new Point(0, 2), new Point(4, 2))!;
        Assert.DoesNotContain(path, p => Math.Abs(p.X - 2) <= 1 && Math.Abs(p.Y - 2) <= 1);

        grid.ClearBlocks();
        Assert.True(grid.IsWalkable(new Point(2, 2)));
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Block(new Point(0, 0), -1));
    }

    // (The gap of a rampart with a tower in it was walked into, four times on one level; run4116 22:07:51-22:11:49, 25 December 2026.)
    [Fact]
    public void ARampartsTower_IsAWall_AndPathsGoRoundIt()
    {
        var level = new MapLevel
        {
            Id = AreaId.FrozenTundra, Bounds = new Rect(2, 2, 2, 2), Collision = new CollisionMap(10, 10, new ushort[100]),
            Presets = [new PresetUnit(PresetKind.Npc, (int)MonsterId.BarricadeTower, new Point(5, 4)), new PresetUnit(PresetKind.Npc, (int)MonsterId.BarricadeDoor, new Point(5, 8))],
        };
        var grid = new MapGrid(level);
        Point tower = new(15, 14), door = new(15, 18);

        grid.ClearBlocks();
        grid.Overlay(new Rect(10, 10, 10, 10), new ushort[100]);

        Assert.False(grid.IsWalkable(tower));
        Assert.False(grid.IsWalkable(new Point(16, 15)));
        Assert.True(grid.IsWalkable(new Point(17, 14)));
        Assert.True(grid.IsWalkable(door)); // (It is broken down on the way.)
        var path = grid.FindPath(new Point(11, 14), new Point(19, 14))!;
        Assert.DoesNotContain(path, p => Math.Abs(p.X - tower.X) <= 1 && Math.Abs(p.Y - tower.Y) <= 1);
    }

    [Fact]
    public void Open_MakesASolidDoorwayWalkable_SoPathsGoThroughIt()
    {
        // A wall down the middle (x 2) with the doorway at (2, 2) held as solid, as the map holds a closed door.
        var cells = new ushort[25];
        for (var y = 0; y < 5; y++)
            cells[y * 5 + 2] = CollisionMap.BlockPlayer;
        var level = new MapLevel { Id = AreaId.JailLevel1, Bounds = new Rect(0, 0, 1, 1), Collision = new CollisionMap(5, 5, cells) };
        var grid = new MapGrid(level);
        Assert.Null(grid.FindPath(new Point(0, 2), new Point(4, 2)));

        grid.Open(new Point(2, 2));
        Assert.True(grid.IsWalkable(new Point(2, 2)));
        Assert.Contains(new Point(2, 2), grid.FindPath(new Point(0, 2), new Point(4, 2))!);

        grid.Block(new Point(2, 2));
        Assert.False(grid.IsWalkable(new Point(2, 2))); // a block still wins
        Assert.Throws<ArgumentOutOfRangeException>(() => grid.Open(new Point(0, 0), -1));
    }
}

/// <summary>Paths with an extra cost per subtile.</summary>
public sealed class CostlyPathTests
{
    [Fact]
    public void FindPath_WithAnExtraCost_GoesRoundTheCostlySubtiles()
    {
        var level = new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 2, 2), Collision = new CollisionMap(10, 10, new ushort[100]) };
        var grid = new MapGrid(level);
        Point from = new(0, 5), to = new(9, 5);
        Assert.All(grid.FindPath(from, to)!, p => Assert.Equal(5, p.Y)); // straight along the middle

        // A monster at (5, 5): subtiles within 2 of it cost 50 more, so the path goes above or below them.
        var path = grid.FindPath(from, to, p => Math.Max(Math.Abs(p.X - 5), Math.Abs(p.Y - 5)) <= 2 ? 50 : 0)!;
        Assert.Equal(from, path[0]);
        Assert.Equal(to, path[^1]);
        Assert.DoesNotContain(path, p => Math.Max(Math.Abs(p.X - 5), Math.Abs(p.Y - 5)) <= 2);
        Assert.Equal(grid.FindPath(from, to), grid.FindPath(from, to, null));
    }
}

/// <summary>Paths by teleport: over walls, a hop at a time.</summary>
public sealed class TeleportPathTests
{
    // 40 by 15 subtiles: a wall down the middle (x 19 to 21) from the top to row 11, the way round it along rows 12 to 14.
    private static MapGrid Walled()
    {
        var cells = new ushort[40 * 15];
        for (var y = 0; y < 12; y++)
            for (var x = 19; x <= 21; x++)
                cells[y * 40 + x] = CollisionMap.BlockPlayer;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 8, 3), Collision = new CollisionMap(40, 15, cells) });
    }

    [Fact]
    public void FindTeleportPath_GoesOverAWallThatTheWalkGoesRound()
    {
        var grid = Walled();
        var walk = grid.FindPath(new Point(10, 2), new Point(30, 2))!;
        var hops = grid.FindTeleportPath(new Point(10, 2), new Point(30, 2), maxHop: 25)!;

        Assert.True(walk.Count > 24); // straight across would be 21
        Assert.Equal([new Point(30, 2)], hops);
    }

    [Fact]
    public void FindTeleportPath_TakesTheFewestHopsItsReachAllows()
    {
        var grid = Walled();
        // Hops of up to 12 along x only (on a row of landings): 30 subtiles across, over the wall, is three of them.
        var hops = grid.FindTeleportPath(new Point(5, 6), new Point(35, 6), maxHop: 30, canHop: (dx, dy) => Math.Abs(dx) <= 12 && dy == 0)!;

        Assert.Equal(3, hops.Count);
        Assert.Equal(new Point(35, 6), hops[^1]);
        Assert.All(hops, h => Assert.True(grid.IsWalkable(h)));
    }

    [Fact]
    public void FindTeleportPath_IsNullWhenNoHopCanBeCast()
    {
        var grid = Walled();

        Assert.Null(grid.FindTeleportPath(new Point(5, 7), new Point(35, 7), maxHop: 30, canHop: (_, _) => false));
    }

    [Fact]
    public void Trace_DrawsEverySubtileOnTheWay()
    {
        var points = MapGrid.Trace(new Point(0, 0), [new Point(4, 0), new Point(4, 3)]);

        Assert.Equal([new Point(0, 0), new Point(1, 0), new Point(2, 0), new Point(3, 0), new Point(4, 0), new Point(4, 1), new Point(4, 2), new Point(4, 3)], points);
    }

    [Fact]
    public void FindPath_GoesStraightAtTheTargetOverOpenGround()
    {
        var grid = Walled();
        // 20 across and 6 down: the straight line, not 6 diagonal steps and then 14 straight ones.
        var path = grid.FindPath(new Point(0, 0), new Point(17, 6))!;

        Assert.Equal(18, path.Count);
        Assert.All(path.Select((p, n) => (p, n)), t => Assert.True(Math.Abs(t.p.Y - t.n * 6 / 17.0) <= 1, $"{t.p} strays from the line"));
    }

    [Fact]
    public void IsWalkable_OnceLookedUp_FollowsWhatIsLaidOpenedAndBlockedLater()
    {
        var grid = Walled();
        Point open = new(3, 3), wall = new(20, 2);
        Assert.True(grid.IsWalkable(open));
        Assert.False(grid.IsWalkable(wall));

        grid.Open(wall);
        Assert.True(grid.IsWalkable(wall));
        grid.Block(open, radius: 1);
        Assert.False(grid.IsWalkable(open));
        grid.ClearBlocks();
        Assert.True(grid.IsWalkable(open));

        grid.Overlay(new Rect(3, 3, 1, 1), [CollisionMap.BlockPlayer]);
        Assert.False(grid.IsWalkable(open));
        grid.Overlay(new Rect(3, 3, 1, 1), [0]);
        Assert.True(grid.IsWalkable(open));
    }

    [Fact]
    public void FindPath_DearerThanWanted_IsNull()
    {
        var grid = Walled();
        Point from = new(10, 2), to = new(30, 2);
        var length = grid.FindPath(from, to)!.Count;

        Assert.Null(grid.FindPath(from, to, null, maxCost: 20));
        Assert.NotNull(grid.FindPath(from, to, null, maxCost: length * 1.4143f));
        // What a subtile costs besides its step is asked once, however often the search comes by.
        var asked = new Dictionary<Point, int>();
        grid.FindPath(from, to, p =>
        {
            asked[p] = asked.GetValueOrDefault(p) + 1;
            return 0.5f;
        });
        Assert.All(asked.Values, n => Assert.Equal(1, n));
    }

    [Fact]
    public void FindPath_Straightened_StillGoesRoundTheWall()
    {
        var grid = Walled();
        var path = grid.FindPath(new Point(10, 2), new Point(30, 2))!;

        Assert.All(path, p => Assert.True(grid.IsWalkable(p)));
        Assert.Contains(path, p => p.Y == 13);
        Assert.All(path.Zip(path.Skip(1)), s => Assert.True(Math.Max(Math.Abs(s.First.X - s.Second.X), Math.Abs(s.First.Y - s.Second.Y)) == 1));
    }
}
