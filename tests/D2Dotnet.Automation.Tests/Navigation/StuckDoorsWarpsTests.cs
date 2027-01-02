using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>
/// Stage 31 of the architecture's migration: the way out of a stall (WalkToCore's else-ifs) as the <see cref="StuckChain"/>'s
/// handlers, the doors as the <see cref="DoorService"/>, what is in the way of a warp as the
/// <see cref="IWarpObstacleHandler"/>s, the seams' and the exploring's pure parts, and the waits between areas
/// (<see cref="AreaTransitionWaiter"/>), each as the SampleBot had it.
/// </summary>
public sealed class StuckDoorsWarpsTests
{
    // ---- The stuck chain ----

    [Fact]
    public void The_stuck_handlers_are_tried_door_hidden_wall_mercenary_side_step_give_up()
    {
        var f = new Fixture();
        Assert.Equal([typeof(NoRoomStuckHandler), typeof(BreakableStuckHandler), typeof(DoorStuckHandler), typeof(HiddenWallStuckHandler), typeof(MercenaryInWayStuckHandler),
            typeof(SidestepStuckHandler), typeof(GiveUpStuckHandler)], f.Chain.Handlers.Select(h => h.GetType()).ToList());
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    public async Task Only_every_third_failed_step_does_anything(int failures)
    {
        var f = new Fixture();
        var grid = Corridor();
        var session = new WalkSession(new Point(140, 100), "the way into the Tower Cellar") { Failures = failures };
        Assert.Equal(StuckResolution.NotMine, await f.Chain.ResolveAsync(new StuckContext(grid, session, PathAhead())));
        Assert.Empty(f.BlockedLines.Lines.Concat(f.WallLines.Lines).Concat(f.MercenaryLines.Lines).Concat(f.SideLines.Lines));
        Assert.True(grid.IsWalkable(new Point(103, 100)));
    }

    // (Diagonally past a chest's corner, three times 1.2 s at the same step: run4365 18:05:16-18:05:21, 28 December 2026.)
    [Theory]
    [InlineData(CollisionMap.Object, true)]
    [InlineData((ushort)0x10, false)] // a door
    public async Task A_step_beside_an_object_with_no_room_for_the_character_is_gone_round_at_the_first_failure(ushort beside, bool round)
    {
        var f = new Fixture();
        var grid = Open();
        var cells = new ushort[10 * 10];
        cells[3 * 10 + 2] = beside; // (102, 103) in the room at (100, 100)
        grid.Overlay(new Rect(100, 100, 10, 10), cells);
        List<Point> path = [new(101, 101), new(102, 102), new(103, 103), new(104, 104), new(110, 110)];
        var session = new WalkSession(path[^1], "the Chest") { Failures = 1 };
        Assert.Equal(round ? StuckResolution.Handled : StuckResolution.NotMine, await f.Chain.ResolveAsync(new StuckContext(grid, session, path)));
        Assert.Equal(!round, grid.IsWalkable(new Point(102, 102)));
        Assert.True(grid.IsWalkable(new Point(101, 101)));
    }

    [Fact]
    public async Task The_tenth_failed_step_gives_up_with_a_screenshot()
    {
        var f = new Fixture();
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = GiveUpStuckHandler.MaxFailures };
        var error = await Assert.ThrowsAsync<NavigationStuckException>(() => f.Chain.ResolveAsync(new StuckContext(Corridor(), session, PathAhead())));
        Assert.Equal($"Stuck at {new Point(100, 100)} on the way to {new Point(140, 100)}.", error.Message);
        Assert.Equal(["screenshot stuck"], f.Walk.Shots);
    }

    [Fact]
    public async Task A_closed_door_beside_them_is_opened_and_said()
    {
        var f = new Fixture();
        f.World.Objects.Add(Door(5, new Point(104, 100)));
        var opening = false;
        f.Navigation.OnUseObject = (_, _) => opening = f.Doors.Opening;
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = 3 };
        Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(new StuckContext(Corridor(), session, PathAhead())));
        Assert.Equal(["Blocked by a DoorCathedralLeft: opening it."], f.BlockedLines.Lines);
        Assert.Equal(["use DoorCathedralLeft 5"], f.Navigation.Calls);
        Assert.True(opening);
        Assert.False(f.Doors.Opening);
    }

    // (run3947 19:58:54-19:59:48, 23 December 2026: a doorway with two barrels behind it in Jail Level 3.)
    [Fact]
    public async Task A_barrel_in_the_way_is_broken_at_the_first_failed_step_once_each_and_an_exploding_one_last()
    {
        var f = new Fixture();
        f.World.Objects.Add(Door(5, new Point(101, 101)) with { Class = ObjectId.BarrelExploding });
        f.World.Objects.Add(Door(6, new Point(102, 99)) with { Class = ObjectId.Barrel });
        f.World.Objects.Add(Door(7, new Point(101, 99)) with { Class = ObjectId.LargeChestRight });
        f.World.Objects.Add(Door(8, new Point(96, 100)) with { Class = ObjectId.Barrel, Position = new Point(92, 100) });
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = 1 };
        var context = new StuckContext(Corridor(), session, PathAhead());
        Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(context));
        Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(context));
        Assert.Equal(StuckResolution.NotMine, await f.Chain.ResolveAsync(context));
        Assert.Equal(["use Barrel 6", "use BarrelExploding 5"], f.Navigation.Calls);
        Assert.Equal("A Barrel is in their way: getting it out of it.", f.BreakableLines.Lines[0]);
    }

    [Fact]
    public async Task A_door_further_than_6_is_not_what_is_in_the_way()
    {
        var f = new Fixture();
        f.World.Objects.Add(Door(5, new Point(108, 100)));
        var grid = Corridor();
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = 3 };
        await f.Chain.ResolveAsync(new StuckContext(grid, session, PathAhead()));
        Assert.Empty(f.Navigation.Calls);
        Assert.Equal([$"Blocked at {new Point(100, 100)}: going round."], f.SideLines.Lines);
    }

    // (One Scarab in a lane of the Maggot Lair taken for a wall: no path, and all to do again; run4428 12:50:54-12:51:29, 29 December 2026.)
    [Theory]
    [InlineData(1, 1, 3, 1)] // in the only way on: cleared
    [InlineData(1, 1, 1, 1)] // at the first failed step
    [InlineData(3, 1, 3, 1)] // two subtiles beside it overlap the two, the third is against the wall, where nobody stands
    [InlineData(4, 1, 3, 0)] // room beside it: round it
    [InlineData(3, 2, 1, 1)] // two side by side fill a wider lane; run4430 13:30:00-13:30:03
    [InlineData(20, 1, 3, 0)]
    [InlineData(1, 0, 3, 0)] // nobody there: something the map does not show
    public async Task A_monster_in_the_only_way_on_is_cleared_and_not_taken_for_a_wall(int halfWidth, int enemies, int failures, int cleared)
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        f.Movement.More.AddRange(Enumerable.Range(0, enemies).Select(i => new Monster
        {
            Id = new UnitId((uint)(20 + i)), Class = MonsterId.Scarab, Position = new Point(104, enemies == 1 ? 100 : 98 + 4 * i), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }));
        var fights = 0;
        var handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1))
        {
            Monsters = f.Movement.Queries(true), Bus = RecordingBus.Of(command => fights += command is D2Dotnet.Automation.Combat.ClearAround ? 1 : 0),
        };
        var grid = WalkerTests.Corridor(100 - halfWidth, 100 + halfWidth);
        var session = new WalkSession(new Point(140, 100), "the way down") { Failures = failures };
        Assert.Equal(StuckResolution.Handled, await handler.TryAsync(new StuckContext(grid, session, PathAhead())));
        Assert.Equal(cleared, fights);
        Assert.Equal(cleared == 1, grid.IsWalkable(new Point(104, 100)));
    }

    // (A lone Black Locusts where no hammer comes, fought for the way four and a half minutes; run4640 01:45:38-01:50:11, 2 January 2027.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)] // each fight's own walk to it is blocked by it again
    public async Task One_in_the_only_way_on_that_no_fight_hurts_is_drawn_back_and_then_ends_the_walk(bool within)
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        f.Movement.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.Scarab, Position = new Point(104, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var (fights, ended) = (0, 0);
        SidestepStuckHandler handler = null!;
        var grid = WalkerTests.Corridor(99, 101);
        async Task WalkAsync()
        {
            var session = new WalkSession(new Point(140, 100), "the way down");
            for (var step = 1; step <= 20; step++)
            {
                session.Failures = step;
                await handler.TryAsync(new StuckContext(grid, session, PathAhead()));
            }
        }

        handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1))
        {
            Monsters = f.Movement.Queries(true), Bus = RecordingBus.Of(command =>
            {
                fights++;
                if (within && Record.ExceptionAsync(WalkAsync).GetAwaiter().GetResult() is NavigationStuckException)
                    ended++;
            }),
        };
        await Assert.ThrowsAsync<NavigationStuckException>(WalkAsync);
        Assert.Equal(within ? 12 : 3, fights);
        Assert.Equal(within ? 12 : 0, ended);
    }

    // (The character's own bones in a lane of the Maggot Lair, taken for a wall, and the way given up for the town three times; run4567 04:17:44-04:20:22, 31 December 2026.)
    [Theory]
    [InlineData(MonsterId.BoneWall, 103, 0, true, 0)]
    [InlineData(MonsterId.BonePrison, 103, 0, true, 0)]
    [InlineData(MonsterId.BoneWall, 103, 108, true, 1)] // those beyond are fought over them
    [InlineData(MonsterId.BoneWall, 103, 117, true, 1)] // as far as a shot flies
    [InlineData(MonsterId.BoneWall, 112, 0, false, 0)] // too far ahead to be what is in the way
    public async Task Bones_in_the_way_are_waited_for_and_not_taken_for_a_wall(MonsterId bones, int x, int enemy, bool waited, int fights)
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        f.Movement.More.Add(new Monster { Id = new UnitId(20), Class = bones, Position = new Point(x, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        if (enemy > 0)
            f.Movement.More.Add(new Monster { Id = new UnitId(21), Class = MonsterId.Scarab, Position = new Point(enemy, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var fought = 0;
        var handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1))
        {
            Monsters = f.Movement.Queries(true), Clock = f.Clock,
            Bus = RecordingBus.Of(command => fought += command is D2Dotnet.Automation.Combat.ClearAround ? 1 : 0),
        };
        var grid = WalkerTests.Corridor(99, 101);
        var session = new WalkSession(new Point(140, 100), "the way down") { Failures = 3 };
        Assert.Equal(StuckResolution.Handled, await handler.TryAsync(new StuckContext(grid, session, PathAhead())));
        Assert.Equal(waited, grid.IsWalkable(new Point(104, 100)));
        Assert.Equal(waited ? 0 : 3, session.Failures);
        Assert.Equal(fights, fought);
    }

    // (21 s behind the character's own bones with open ground beside them; run4588 12:11:17-12:11:38, 31 December 2026.)
    [Theory]
    [InlineData(20, true)]
    [InlineData(1, false)]
    public async Task Bones_with_room_beside_them_are_walked_round_and_not_waited_for(int halfWidth, bool round)
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        for (var piece = 0; piece < 3; piece++)
            f.Movement.More.Add(new Monster { Id = new UnitId((uint)(20 + piece)), Class = MonsterId.BoneWall, Position = new Point(104, 97 + 3 * piece), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1)) { Monsters = f.Movement.Queries(true), Clock = f.Clock };
        var grid = WalkerTests.Corridor(100 - halfWidth, 100 + halfWidth);
        var session = new WalkSession(new Point(140, 100), "the way down") { Failures = 3, LastPath = PathAhead() };
        var before = f.Clock.Time.GetUtcNow();
        Assert.Equal(StuckResolution.Handled, await handler.TryAsync(new StuckContext(grid, session, PathAhead())));
        Assert.Equal(round, f.Clock.Time.GetUtcNow() - before < TimeSpan.FromSeconds(1));
        Assert.Equal(round, session.LastPath is null);
        // (And the walk's own search keeps off them where there is room.)
        var bones = Walker.Across(grid, [new Point(104, 97), new Point(104, 100), new Point(104, 103)], new Point(100, 100), new Point(140, 100));
        var way = grid.FindPath(new Point(100, 100), new Point(140, 100), p => bones.Contains(p) ? Walker.OverBones : 0);
        Assert.Equal(round, way is not null && !way.Any(bones.Contains));
    }

    // (Right behind the bones as they fell, a unique Death Beetle 3 steps off; run4569 04:38:25, 31 December 2026.)
    [Fact]
    public void Bones_with_a_pack_beyond_are_waited_for_well_back_from_them()
    {
        var lane = WalkerTests.Corridor(98, 102);
        var back = SidestepStuckHandler.BackFrom(lane, new Point(100, 100), new Point(103, 100));
        Assert.NotNull(back);
        Assert.InRange(back.Value.DistanceTo(new Point(103, 100)), 10, 14);
        Assert.Null(SidestepStuckHandler.BackFrom(Corridor(), new Point(98, 100), new Point(103, 100)));
        // (Little room behind and much beyond them: the little is taken. Run4646 02:41:24, 2 January 2027.)
        Assert.InRange(SidestepStuckHandler.BackFrom(lane, new Point(6, 100), new Point(7, 99))!.Value.X, 0, 3);
    }

    // (A queue in a tunnel that no hammer reaches: 55 steps back for nothing in five runs; runs 4642 to 4646, 2 January 2027.)
    [Fact]
    public void A_hop_past_those_in_the_way_ends_on_the_way_beyond_them_and_clear_of_the_rest()
    {
        var grid = WalkerTests.Corridor(98, 102);
        Point[] path = [.. Enumerable.Range(101, 60).Select(x => new Point(x, 100))];
        var (here, one) = (new Point(100, 100), new Point(103, 100));
        Assert.Equal(new Point(118, 100), SidestepStuckHandler.Beyond(grid, path, here, [one], [one]));
        Assert.Equal(new Point(111, 100), SidestepStuckHandler.Beyond(grid, path, here, [one], [one, new Point(115, 100)]));
        Assert.Null(SidestepStuckHandler.Beyond(grid, path, here, [one], [one, new Point(108, 100), new Point(113, 100), new Point(118, 100)]));
    }

    // (Between two Jungle Hunters whom lightning does not hurt, "cleared from here" 40 times in 53 s; run4443 16:47:25-16:48:18, 29 December 2026.)
    [Theory]
    [InlineData(true, false, "pushed", 1, StuckResolution.Handled)]
    [InlineData(false, true, "fought", 1, StuckResolution.Handled)] // (their mercenary kills it)
    [InlineData(false, false, "", 1, StuckResolution.NotMine)] // (the walk's tenth failed step ends it)
    [InlineData(false, false, "", 3, StuckResolution.Handled)]
    public async Task One_in_the_only_way_on_that_nothing_hurts_is_thrown_back(bool pushes, bool mercenary, string does, int failures, StuckResolution said)
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        f.Movement.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.JungleHunter, Position = new Point(104, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var done = "";
        var handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1))
        {
            Monsters = f.Movement.Queries(false), MercenaryLives = () => mercenary,
            Bus = RecordingBus.Of(command => done += command is D2Dotnet.Automation.Combat.ClearAround ? "fought" : ""),
            Push = (_, _) =>
            {
                done += pushes ? "pushed" : "";
                return Task.FromResult(pushes);
            },
        };
        var session = new WalkSession(new Point(140, 100), "the way down") { Failures = failures };
        Assert.Equal(said, await handler.TryAsync(new StuckContext(WalkerTests.Corridor(99, 101), session, PathAhead())));
        Assert.Equal(does, done);
    }

    // (Left alone by the fight and cleared first all the same, 2.4 to 3.9 s before each hop: run4653 04:14:15-04:14:37, 2 January 2027.)
    [Theory]
    [InlineData(true, "hopped")]
    [InlineData(false, "fought")]
    public async Task One_in_the_only_way_on_that_the_fight_leaves_alone_is_hopped_past_at_once(bool left, string does)
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        f.Movement.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.JungleHunter, Position = new Point(104, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var done = "";
        var handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1))
        {
            Monsters = f.Movement.Queries(true), HopReady = () => true, LeftAlone = (_, _) => left,
            Bus = RecordingBus.Of(command => done += command is D2Dotnet.Automation.Combat.ClearAround ? "fought" : ""),
            Hop = (_, _) =>
            {
                done += "hopped";
                return Task.FromResult(true);
            },
        };
        var session = new WalkSession(new Point(140, 100), "the way down") { Failures = 1 };
        Point[] path = [.. Enumerable.Range(101, 40).Select(x => new Point(x, 100))];
        Assert.Equal(StuckResolution.Handled, await handler.TryAsync(new StuckContext(WalkerTests.Corridor(99, 101), session, path)));
        Assert.Equal(does, done);
    }

    // (A hundred seconds at one bend, each monster losing a per cent at a time and none dying: run4653 04:19:48-04:21:36, 2 January 2027.)
    [Fact]
    public async Task With_a_hop_at_hand_those_in_the_way_are_fought_only_while_some_die()
    {
        var f = new Fixture();
        f.Movement.Enemy = false;
        f.Movement.More.Add(new Monster { Id = new UnitId(20), Class = MonsterId.JungleHunter, Position = new Point(104, 100), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var (worth, hops) = (new List<bool>(), 0);
        var handler = new SidestepStuckHandler(f.Movement.Heart, f.Walking, new Random(1))
        {
            Monsters = f.Movement.Queries(true), HopReady = () => true, Clock = f.Clock,
            Bus = RecordingBus.Of(command =>
            {
                if (command is not D2Dotnet.Automation.Combat.ClearAround { Worth: { } still })
                    return;
                worth.Add(still(f.Movement.More[^1]));
                f.Clock.Fake.Advance(TimeSpan.FromSeconds(5));
                worth.Add(still(f.Movement.More[^1]));
            }),
            Hop = (_, _) => Task.FromResult(++hops > 0),
        };
        var session = new WalkSession(new Point(140, 100), "the way down") { Failures = 1 };
        Point[] path = [.. Enumerable.Range(101, 40).Select(x => new Point(x, 100))];
        await handler.TryAsync(new StuckContext(WalkerTests.Corridor(99, 101), session, path));
        Assert.Equal([true, false], worth);
        Assert.Equal(0, hops);
        await handler.TryAsync(new StuckContext(WalkerTests.Corridor(99, 101), session, path));
        Assert.Equal(1, hops);
    }

    [Fact]
    public async Task Without_the_mana_for_a_teleport_no_wall_is_hopped_and_something_unseen_is_gone_round()
    {
        var f = new Fixture();
        f.Movement.Mana = false;
        var grid = Corridor();
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = 6 };
        Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(new StuckContext(grid, session, PathAhead())));
        // (The spot 3 ahead blocked on the map; no free side to step to in a corridor 1 wide.)
        Assert.False(grid.IsWalkable(new Point(104, 100)));
        Assert.Equal([$"Blocked at {new Point(100, 100)}: going round."], f.SideLines.Lines);
        Assert.Empty(f.WallLines.Lines);
        Assert.Empty(session.OverWalls);
    }

    [Fact]
    public async Task Without_teleport_at_all_no_wall_is_hopped_and_something_unseen_is_gone_round_the_same()
    {
        // (Stage 41: the hidden wall's handler asks for a mobility that crosses hidden walls; a character with none walks
        // round as one without the mana for a teleport does.)
        var f = new Fixture(teleport: false);
        var grid = Corridor();
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = 6 };
        Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(new StuckContext(grid, session, PathAhead())));
        Assert.False(grid.IsWalkable(new Point(104, 100)));
        Assert.Equal([$"Blocked at {new Point(100, 100)}: going round."], f.SideLines.Lines);
        Assert.Empty(f.WallLines.Lines);
        Assert.Empty(session.OverWalls);
    }

    // (Alkor in the doorway of their hut: the doorway blocked on the map, and no way led out of it; run4215 03:40:34, 27 December 2026.)
    [Theory]
    [InlineData(MonsterId.Act5Hireling1Hand)]
    [InlineData(MonsterId.Alkor)]
    public async Task Their_mercenary_or_one_of_the_townsfolk_in_the_way_is_not_blocked_on_the_map(MonsterId inTheWay)
    {
        var f = new Fixture();
        f.Movement.Mana = false;
        f.World.Monsters.Add(new Monster { Id = new UnitId(40), Class = inTheWay, Position = new Point(102, 100) });
        var grid = Corridor();
        var session = new WalkSession(new Point(140, 100), "Akara") { Failures = 3 };
        Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(new StuckContext(grid, session, PathAhead())));
        Assert.True(grid.IsWalkable(new Point(104, 100)));
        Assert.Equal([$"Blocked at {new Point(100, 100)}: going round."], f.MercenaryLines.Lines);
        Assert.Empty(f.SideLines.Lines);
    }

    // (Atma in the doorway of their tavern, the character three steps behind it for five minutes; run4566 04:01:35, 31 December 2026.)
    [Theory]
    [InlineData(MonsterId.Atma)]
    [InlineData(MonsterId.Alkor)]
    public async Task One_of_the_townsfolk_who_stays_in_the_way_is_given_room_to_come_in_and_then_given_up_on(MonsterId inTheWay)
    {
        var f = new Fixture();
        f.Movement.Mana = false;
        f.World.Monsters.Add(new Monster { Id = new UnitId(40), Class = inTheWay, Position = new Point(102, 100) });
        var session = new WalkSession(new Point(140, 100), "the waypoint");
        for (var times = 1; times <= 3; times++)
        {
            session.Failures = 3;
            Assert.Equal(StuckResolution.Handled, await f.Chain.ResolveAsync(new StuckContext(Open(), session, PathAhead())));
        }

        Assert.Contains($"{inTheWay} still stands in the way: well aside, for them to come through.", f.MercenaryLines.Lines);
        session.Failures = 3;
        await Assert.ThrowsAsync<NavigationStuckException>(() => f.Chain.ResolveAsync(new StuckContext(Open(), session, PathAhead())));
    }

    [Fact]
    public void Aside_is_well_beside_the_way_in_where_there_is_room()
    {
        var aside = MercenaryInWayStuckHandler.Aside(Open(), new Point(100, 100), new Point(103, 100));
        Assert.NotNull(aside);
        Assert.InRange(Math.Abs(aside.Value.Y - 100), 5, 12);
        Assert.True(aside.Value.DistanceTo(new Point(103, 100)) > 5, $"{aside} is no farther from the doorway");
        Assert.Null(MercenaryInWayStuckHandler.Aside(Corridor(), new Point(100, 100), new Point(103, 100)));
    }

    [Fact]
    public void Backing_off_for_the_mercenary_is_straight_back_else_the_side_farthest_from_them()
    {
        var open = Open();
        Assert.Equal(new Point(92, 100), MercenaryInWayStuckHandler.BackOff(open, new Point(100, 100), new Point(103, 100)));
        // (Straight back walled: the free side step farthest from the way ahead, the first of two as far.)
        var walledBehind = Open();
        walledBehind.Block(new Point(92, 100));
        Assert.Equal(new Point(95, 95), MercenaryInWayStuckHandler.BackOff(walledBehind, new Point(100, 100), new Point(103, 100)));
        Assert.Equal(default, MercenaryInWayStuckHandler.BackOff(Corridor(), new Point(100, 100), new Point(103, 100)));
    }

    // ---- The doors ----

    [Fact]
    public async Task A_door_on_the_way_ahead_is_opened()
    {
        var f = new Fixture();
        f.World.Objects.Add(Door(7, new Point(106, 101)));
        await f.Doors.OpenInWayAsync(PathAhead());
        Assert.Equal(["use DoorCathedralLeft 7"], f.Navigation.Calls);
        Assert.Equal([$"Opening a DoorCathedralLeft at {new Point(106, 101)}."], f.DoorLines.Lines);
        Assert.False(f.Doors.IsStuck(AreaId.BloodMoor, new Point(106, 101)));
    }

    // (Pressed against a Slime Door for 12 s with Black Locusts behind it: run4126 00:32:15, 26 December 2026.)
    [Fact]
    public async Task A_fight_on_the_way_up_to_a_door_opens_it_itself()
    {
        var f = new Fixture();
        var door = Door(7, new Point(106, 101));
        f.World.Objects.Add(door);
        List<bool> tries = [];
        f.Navigation.OnUseObject = (_, _) =>
        {
            tries.Add(f.Doors.CanTry(AreaId.BloodMoor, door));
            if (tries.Count == 1)
                f.Doors.OpenBetweenAsync(door, "BlackLocusts", AreaId.BloodMoor, Open()).GetAwaiter().GetResult();
            Assert.True(f.Doors.Opening);
            return true;
        };
        await f.Doors.OpenInWayAsync(PathAhead());
        Assert.Equal([true, false], tries);
        Assert.False(f.Doors.Opening);
    }

    [Fact]
    public async Task A_door_that_does_not_open_is_a_wall_from_then_on_and_the_walk_is_stuck()
    {
        var f = new Fixture();
        f.World.Objects.Add(Door(7, new Point(106, 101)));
        f.Navigation.OnUseObject = (_, _) => false;
        var error = await Assert.ThrowsAsync<NavigationStuckException>(() => f.Doors.OpenInWayAsync(PathAhead()));
        Assert.Equal($"The DoorCathedralLeft at {new Point(106, 101)} does not open.", error.Message);
        Assert.True(f.Doors.IsStuck(AreaId.BloodMoor, new Point(106, 101)));
        Assert.False(f.Doors.Opening);
        Assert.Equal($"The DoorCathedralLeft at {new Point(106, 101)} does not open: going round it.", f.DoorLines.Lines[^1]);

        // (Not tried again.)
        f.Navigation.Calls.Clear();
        await f.Doors.OpenInWayAsync(PathAhead());
        Assert.Empty(f.Navigation.Calls);
    }

    [Fact]
    public async Task A_door_off_the_way_or_open_already_is_left_alone()
    {
        var f = new Fixture();
        f.World.Objects.Add(Door(7, new Point(106, 110)));
        f.World.Objects.Add(Door(8, new Point(104, 100)) with { IsSelectable = false });
        await f.Doors.OpenInWayAsync(PathAhead());
        Assert.Empty(f.Navigation.Calls);
    }

    [Fact]
    public async Task A_door_between_them_and_a_monster_that_is_not_clicked_blocks_the_line()
    {
        var f = new Fixture();
        var door = Door(9, new Point(110, 100));
        f.World.Objects.Add(door);
        f.Navigation.OnUseObject = (_, _) => false;
        var grid = Open();
        Assert.True(f.Doors.CanTry(AreaId.BloodMoor, door));
        await f.Doors.OpenBetweenAsync(door, "Zombie", AreaId.BloodMoor, grid);
        Assert.Equal([$"A closed DoorCathedralLeft at {door.Position} is between them and Zombie: opening it.",
            $"The DoorCathedralLeft at {door.Position}: not clicked, mode now 0."], f.DoorLines.Lines);
        // (Not clicked: nothing opens, and nothing is waited for.)
        Assert.DoesNotContain("Fight", f.Clock.Waits);
        Assert.False(grid.IsWalkable(door.Position));
        Assert.False(f.Doors.CanTry(AreaId.BloodMoor, door));
    }

    [Fact]
    public void A_closed_door_counts_on_the_line_within_2()
    {
        GameObject[] objects = [Door(1, new Point(110, 102)), Door(2, new Point(120, 104)), Door(3, new Point(105, 100)) with { IsSelectable = false }];
        Assert.Equal(1u, DoorService.ClosedDoorOnLine(objects, new Point(100, 100), new Point(130, 100))!.Id.Value);
        Assert.Null(DoorService.ClosedDoorOnLine(objects.Skip(1), new Point(100, 100), new Point(130, 100)));
        // (The Worldstone Keep's, shut until the Ancients are beaten, is between nobody: run4274 19:59:01, 27 December 2026.)
        Assert.Null(DoorService.ClosedDoorOnLine(objects.Select(o => o with { Class = ObjectId.ArreatSummitDoorToWorldstone }), new Point(100, 100), new Point(130, 100)));
    }

    // ---- What is in the way of a warp ----

    [Fact]
    public void The_warp_obstacles_are_tried_lever_cover_standing_on_it_portal_over_it()
    {
        var f = new Fixture();
        var obstacles = f.Obstacles();
        Assert.Equal([typeof(LeverWarpObstacle), typeof(CoverWarpObstacle), typeof(StandingOnWarpObstacle), typeof(PortalOverWarpObstacle)],
            obstacles.OrderBy(o => o.Order).Select(o => o.GetType()).ToList());
    }

    [Fact]
    public async Task A_lever_in_sight_is_pulled_and_the_stairs_given_their_time()
    {
        var f = new Fixture();
        var lever = f.Obstacles().OfType<LeverWarpObstacle>().Single();
        var context = new WarpContext(AreaId.SewersLevel1Act3, AreaId.SewersLevel2Act3, new LevelWarp(new UnitId(3), 12, new Point(120, 100)), 0);
        Assert.False(lever.Applies(context));
        f.World.Objects.Add(new GameObject { Id = new UnitId(11), Class = ObjectId.Act3SewerStairsToLevel3, Position = new Point(90, 90), IsSelectable = true });
        Assert.True(lever.Applies(context));
        Assert.Equal(WarpObstacleOutcome.Cleared, await lever.ClearAsync(context));
        Assert.Equal(["use Act3SewerStairsToLevel3 11"], f.Navigation.Calls);
        // (The stairs open already: the wait on their mode ends at once.)
        Assert.Empty(f.Clock.Waits);
    }

    [Fact]
    public void A_trap_door_over_the_warp_covers_it_and_a_door_on_it_only_after_a_click_that_did_nothing()
    {
        var warp = new Point(100, 100);
        var trapDoor = new GameObject { Id = new UnitId(1), Class = ObjectId.TrappDoor, Position = new Point(104, 100) };
        var door = Door(2, new Point(102, 100));
        Assert.Equal(trapDoor, CoverWarpObstacle.Cover([trapDoor], warp, attempt: 0));
        Assert.Null(CoverWarpObstacle.Cover([trapDoor with { Position = new Point(108, 100) }], warp, attempt: 0));
        Assert.Null(CoverWarpObstacle.Cover([door], warp, attempt: 0));
        Assert.Equal(door, CoverWarpObstacle.Cover([door], warp, attempt: 1));
        // (The Worldstone Keep's is the way in itself: at the first click too.)
        var keep = door with { Class = ObjectId.ArreatSummitDoorToWorldstone };
        Assert.Equal(keep, CoverWarpObstacle.Cover([keep], warp, attempt: 0));
    }

    // (From 5 off the click walked them up to it and no further; from 2 to 3 off it took them in.)
    [Theory]
    [InlineData(ObjectId.ArreatSummitDoorToWorldstone, 5, true)]
    [InlineData(ObjectId.ArreatSummitDoorToWorldstone, 3, false)]
    [InlineData(ObjectId.TrappDoor, 5, false)]
    public void A_door_that_is_the_way_in_is_walked_up_to_before_its_click(ObjectId cover, int off, bool walkedUpTo) =>
        Assert.Equal(walkedUpTo, CoverWarpObstacle.WalksUpTo(new GameObject { Id = new UnitId(12), Class = cover, Position = new Point(100, 100) }, new Point(100 + off, 100)));

    [Fact]
    public void A_trap_door_opened_from_close_up_is_clicked_from_a_few_steps_off()
    {
        // (The sewers' in Lut Gholein: from 3 away no click took them down, from 4 and more each did.)
        var me = new Point(100, 100);
        Assert.InRange(CoverWarpObstacle.StepsOff(Open(), me, new Point(97, 100))![^1].DistanceTo(new Point(97, 100)), 5, 7);
        Assert.Null(CoverWarpObstacle.StepsOff(Open(), me, new Point(104, 100)));
        Assert.Null(CoverWarpObstacle.StepsOff(Corridor(), me, new Point(100, 100)));
    }

    [Fact]
    public async Task A_town_portal_over_the_warp_moves_the_aim_past_it()
    {
        var f = new Fixture();
        var portal = f.Obstacles().OfType<PortalOverWarpObstacle>().Single();
        var context = new WarpContext(AreaId.WorldstoneKeepLevel1, AreaId.WorldstoneKeepLevel2, new LevelWarp(new UnitId(3), 12, new Point(100, 100)), 1);
        Assert.False(portal.Applies(context));
        f.World.Objects.Add(new GameObject { Id = new UnitId(1), Class = ObjectId.TownPortal, Position = new Point(99, 101) });
        Assert.True(portal.Applies(context));
        Assert.Equal(WarpObstacleOutcome.Cleared, await portal.ClearAsync(context));
        Assert.Equal(new Point(102, 98), context.AimAt);
        Assert.Equal(new Point(100, 98), PortalOverWarpObstacle.AimPast(new Point(100, 100), new Point(100, 101)));
    }

    [Fact]
    public void After_a_click_that_took_them_nowhere_five_from_the_warp_is_too_near()
    {
        var f = new Fixture();
        var off = f.Obstacles().OfType<StandingOnWarpObstacle>().Single();
        WarpContext At(int attempt) => new(AreaId.SewersLevel2Act2, AreaId.SewersLevel3Act2, new LevelWarp(new UnitId(3), 23, new Point(100, 95)), attempt);
        Assert.False(off.Applies(At(0)));
        Assert.True(off.Applies(At(1)));
    }

    [Fact]
    public void The_path_after_a_hop_is_the_one_before_joined_again()
    {
        var path = Enumerable.Range(20, 100).Select(x => new Point(x, 100)).ToList();
        var joined = Walker.BackOnto(Open(), new Point(60, 110), path)!;
        Assert.Equal(new Point(60, 110), joined[0]);
        Assert.Equal(path[^1], joined[^1]);
        Assert.All(joined.Zip(joined.Skip(1)), s => Assert.True(s.First.DistanceTo(s.Second) < 1.5));
        // Far off it: searched anew.
        Assert.Null(Walker.BackOnto(Open(), new Point(60, 150), path));
    }

    [Fact]
    public void A_warp_is_clicked_from_where_a_straight_walk_leads_to_it()
    {
        // (The stairs down from the City of the Damned, as the game's own collision had them, the warp at W: from @, 8 off
        // behind the pit's edge, no click of 35 moved them.)
        string[] rows =
        [
            "......................",
            "...................@..",
            "...................#..",
            "..................###.",
            "...............#######",
            "...............#######",
            "..............########",
            "..............########",
            "................W#####",
            "................######",
            "...............#######",
            "...............#######",
            "................######",
            "......................",
            "......................",
        ];
        var cells = new ushort[200 * 200];
        Point me = default, warp = default;
        for (var y = 0; y < rows.Length; y++)
        {
            for (var x = 0; x < rows[y].Length; x++)
            {
                if (rows[y][x] == '#')
                    cells[(y + 50) * 200 + x + 50] = CollisionMap.BlockPlayer;
                if (rows[y][x] == '@')
                    me = new Point(x + 50, y + 50);
                if (rows[y][x] == 'W')
                    warp = new Point(x + 50, y + 50);
            }
        }

        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        Assert.False(WarpStand.Reaches(grid, me, warp));
        var stand = WarpStand.PathTo(grid, me, warp, 5, 7, maxLength: 300)![^1];
        Assert.InRange(stand.DistanceTo(warp), 5, 7);
        Assert.True(WarpStand.Reaches(grid, stand, warp));
    }

    [Fact]
    public async Task Their_life_is_looked_at_before_every_hop()
    {
        // (The hops went on from 100% life to none, not a potion drunk: the check was the walk on foot's alone.)
        var f = new Fixture(rest: new LowLife());
        var left = await Assert.ThrowsAsync<NavigationStuckException>(() => f.Walker.WalkToAsync(Open(), new Point(180, 100), arriveWithin: 5, fight: true));
        Assert.Equal("out, their life low", left.Message);
    }

    private sealed class LowLife : D2Dotnet.Automation.Survival.IHopRest
    {
        public Task CheckAsync(CancellationToken cancellationToken = default) => throw new NavigationStuckException("out, their life low");

        public Task<bool> RestBeforeHopAsync(SkillId hop, Func<CancellationToken, Task<bool>>? onFoot = null, CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    // ---- Seams and exploring ----

    [Fact]
    public void The_distance_to_the_next_level_is_along_the_four_axes_up_to_20()
    {
        var (a, b) = (Level(AreaId.BloodMoor, 0), Level(AreaId.ColdPlains, 10));
        var grid = new MapGrid(a, b);
        Assert.Equal(1, SeamCrosser.DistanceToOtherLevel(grid, a, new Point(49, 25)));
        Assert.Equal(5, SeamCrosser.DistanceToOtherLevel(grid, a, new Point(45, 25)));
        Assert.Equal(20, SeamCrosser.DistanceToOtherLevel(grid, a, new Point(25, 25)));
    }

    [Fact]
    public void A_seam_is_walkable_when_the_main_parts_of_both_levels_join_and_the_answer_is_kept()
    {
        var f = new Fixture();
        var (a, b) = (Level(AreaId.BloodMoor, 0), Level(AreaId.ColdPlains, 10));
        f.Navigation.Act = new GeneratedAct { Seed = 7, Levels = [a, b] };
        var seams = new SeamCrosser(f.Movement.Heart, f.Navigation, RecordingBus.Over(f.Walker), f.Transitions);
        Assert.True(seams.IsWalkable(new RouteStep(a, b, [])));
        Assert.Equal(50 * 50, seams.MainRegion(a).Count);

        // (A wall all along the border: no way from one into the other.)
        var (c, d) = (Level(AreaId.StonyField, 0, wallAtRight: true), Level(AreaId.UndergroundPassageLevel1, 10));
        f.Navigation.Act = new GeneratedAct { Seed = 8, Levels = [c, d] };
        Assert.False(seams.IsWalkable(new RouteStep(c, d, [])));
    }

    // (The Outer Steppes fought through again after they had driven the character out; run4377 20:24:28-20:26:29, 28 December 2026.)
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_border_of_a_level_run_through_is_run_to_past_what_stands_about(bool runThrough, bool fought)
    {
        var f = new Fixture();
        var (a, b) = (Level(AreaId.BloodMoor, 0), Level(AreaId.ColdPlains, 10));
        f.Navigation.Act = new GeneratedAct { Seed = 9, Levels = [a, b] };
        (f.Movement.At, f.Movement.Area, f.Movement.Enemy) = (new Point(20, 25), AreaId.BloodMoor, false);
        var walks = new List<WalkTo>();
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk || walk.Until?.Invoke() == true)
                return;
            walks.Add(walk);
            (f.Movement.At, f.Movement.Area) = (walk.Target, AreaId.ColdPlains);
        });
        var past = new RunPast(f.Movement.Heart, bus, _ => runThrough, _ => Task.CompletedTask);

        await new SeamCrosser(f.Movement.Heart, f.Navigation, bus, f.Transitions) { Past = past }.CrossAsync(new RouteStep(a, b, []), fight: true);

        Assert.Equal(fought, Assert.Single(walks).Fight);
    }

    // (A step back over the border by which they had come, and home from a crossing just begun; run4471 23:31:17-23:31:20, 29 December 2026.)
    [Fact]
    public async Task A_crossing_goes_on_after_a_step_back_over_the_border_behind()
    {
        var f = new Fixture();
        var (z, a, b) = (Level(AreaId.RogueEncampment, 0), Level(AreaId.BloodMoor, 10), Level(AreaId.ColdPlains, 20));
        f.Navigation.Act = new GeneratedAct { Seed = 9, Levels = [z, a, b] };
        (f.Movement.At, f.Movement.Area, f.Movement.Enemy) = (new Point(55, 25), AreaId.BloodMoor, false);
        var walks = 0;
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return;
            // (The first ends a step into the level behind.)
            (f.Movement.At, f.Movement.Area) = ++walks == 1 ? (new Point(47, 25), AreaId.RogueEncampment)
                : (walk.Target, walk.Target.X < 100 ? AreaId.BloodMoor : AreaId.ColdPlains);
        });

        await new SeamCrosser(f.Movement.Heart, f.Navigation, bus, f.Transitions).CrossAsync(new RouteStep(a, b, []), fight: true);

        Assert.Equal((3, AreaId.ColdPlains), (walks, f.Movement.Area));
    }

    [Fact]
    public void A_rooms_middle_is_in_subtiles_from_the_levels_corner()
    {
        var level = new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(10, 20, 40, 40) };
        Assert.Equal(new Point(20, 25), LevelExplorer.RoomCentre(level, new MapRoom(new Rect(12, 22, 4, 6), 0, 0, 0)));
    }

    [Fact]
    public void The_spots_passed_are_noted_only_while_exploring()
    {
        var f = new Fixture();
        var explorer = new LevelExplorer(f.Movement.Heart, f.Movement.Monsters, f.Navigation, new Lazy<D2Dotnet.Automation.Town.IMercenaryKindCheck>(f.Navigation),
            new Lazy<D2Dotnet.Automation.Town.TownTripCheck>(() => throw new InvalidOperationException("No repairs trip here.")),
            RecordingBus.Over(f.Walker, f.Walk), f.Clock);
        explorer.NotePassing(new Point(1, 1));
        Assert.False(explorer.Exploring);
    }

    // ---- The waits between areas ----

    [Fact]
    public async Task Waiting_for_an_area_the_character_is_in_gives_its_units_a_moment()
    {
        var player = FakeGame.Alive(AreaId.ColdPlains);
        var world = new NavWorld(() => player);
        var clock = new FakeClock();
        Assert.True(await new AreaTransitionWaiter(world.Reader, clock).WaitForAreaAsync(AreaId.ColdPlains, seconds: 3));
        // (No loading screen: 150 ms steadily there, then 300 for units that do not come.)
        Assert.Equal(TimeSpan.FromMilliseconds(475), clock.Time.GetUtcNow() - Start);
    }

    [Fact]
    public async Task Once_the_loading_screen_is_gone_and_the_levels_units_are_there_the_character_goes_on_at_once()
    {
        var world = new NavWorld(() => FakeGame.Alive(AreaId.LutGholein)) { Menus = new OpenMenus { LoadingScreen = true } };
        world.Objects.Add(Door(1, new Point(105, 100)));
        var clock = new FakeClock();
        clock.OnWait = () =>
        {
            if (clock.Time.GetUtcNow() - Start >= TimeSpan.FromSeconds(5))
                world.Menus = default;
        };
        var waiter = new AreaTransitionWaiter(world.Reader, clock);
        Assert.True(await waiter.WaitForAreaAsync(AreaId.LutGholein, seconds: 10));
        // The same load is not waited for twice (the travel to another act does both).
        await waiter.WaitWhileLoadingAsync();
        Assert.InRange((clock.Time.GetUtcNow() - Start).TotalMilliseconds, 5000, 5030);
    }

    [Fact]
    public async Task Units_left_over_from_the_last_level_are_no_arrival()
    {
        var world = new NavWorld(() => FakeGame.Alive(AreaId.LutGholein));
        world.Objects.Add(Door(1, new Point(5105, 5100)));
        var clock = new FakeClock();
        Assert.True(await new AreaTransitionWaiter(world.Reader, clock).WaitForAreaAsync(AreaId.LutGholein, seconds: 10));
        Assert.Equal(TimeSpan.FromMilliseconds(475), clock.Time.GetUtcNow() - Start);
    }

    // (A portal that took them nowhere, the flag up for a moment again and again: 119 s waited in front of it; run4585 11:40:24, 31 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Moments_of_the_loading_flag_do_not_keep_a_wait_going(bool forTown)
    {
        var world = new NavWorld(() => FakeGame.Alive(AreaId.TalRashasTomb1));
        var clock = new FakeClock();
        var from = clock.Time.GetUtcNow();
        clock.OnWait = () =>
        {
            Assert.True(clock.Time.GetUtcNow() - from < TimeSpan.FromSeconds(30), "still waiting");
            world.Menus = new OpenMenus { LoadingScreen = (clock.Time.GetUtcNow() - from).TotalMilliseconds % 1000 < 300 };
        };
        var waiter = new AreaTransitionWaiter(world.Reader, clock);
        if (forTown)
            Assert.False(await waiter.WaitForAreaAsync(AreaId.LutGholein, seconds: 3));
        else
            await waiter.WaitWhileInAsync(AreaId.TalRashasTomb1, seconds: 3);
        Assert.InRange((clock.Time.GetUtcNow() - from).TotalSeconds, 3, 4);
    }

    [Fact]
    public async Task Waiting_for_an_area_the_character_never_reaches_ends_after_its_seconds_and_a_loading_screen_adds_three()
    {
        var player = FakeGame.Alive(AreaId.BloodMoor);
        var world = new NavWorld(() => player);
        var clock = new FakeClock();
        var log = new D2Dotnet.Automation.Tests.Movement.ListLogger<AreaTransitionWaiter>();
        var waiter = new AreaTransitionWaiter(world.Reader, clock, log);
        Assert.False(await waiter.WaitForAreaAsync(AreaId.ColdPlains, seconds: 3));
        var plain = clock.Time.GetUtcNow() - Start;
        Assert.InRange(plain.TotalSeconds, 3, 3.2);
        Assert.StartsWith("Not into ColdPlains after 3", Assert.Single(log.Lines), StringComparison.Ordinal);
        log.Lines.Clear();

        // (A loading screen for the first second: the deadline is three seconds after it, then the character is there.)
        var loads = 0;
        world.Menus = new OpenMenus { LoadingScreen = true };
        clock.OnWait = () =>
        {
            if (++loads == 60)
                (world.Menus, player) = (default, player with { Area = AreaId.ColdPlains });
        };
        Assert.True(await waiter.WaitForAreaAsync(AreaId.ColdPlains, seconds: 1));
        Assert.Equal(["Into ColdPlains: until the loading screen 25 ms, the loading screen 1475 ms, its units 300 ms."], log.Lines);
    }

    [Fact]
    public async Task Waiting_while_in_an_area_ends_when_the_character_leaves_or_has_stood_still_after_a_click_that_did_nothing()
    {
        var player = FakeGame.Alive(AreaId.BloodMoor);
        var world = new NavWorld(() => player);
        var clock = new FakeClock();
        var waiter = new AreaTransitionWaiter(world.Reader, clock);
        await waiter.WaitWhileInAsync(AreaId.BloodMoor, seconds: 8, stillFor: 1.2);
        Assert.InRange((clock.Time.GetUtcNow() - Start).TotalSeconds, 1.2, 1.4);

        // With monsters beside them, sooner: the character sees to them.
        var beside = FakeGame.NoCombatQueries(world.Reader);
        world.Monsters.Add(new Monster { Id = new UnitId(7), Class = MonsterId.Zombie, Position = player.Position, Stats = new StatList([new Stat(StatId.Life, 100)]) });
        var from = clock.Time.GetUtcNow();
        await new AreaTransitionWaiter(world.Reader, clock) { Monsters = new(beside) }.WaitWhileInAsync(AreaId.BloodMoor, seconds: 8, stillFor: 1.2);
        Assert.InRange((clock.Time.GetUtcNow() - from).TotalSeconds, 0.4, 0.6);

        var waits = 0;
        clock.OnWait = () =>
        {
            if (++waits == 3)
                player = player with { Area = AreaId.DenOfEvil };
        };
        await waiter.WaitWhileInAsync(AreaId.BloodMoor, seconds: 8);
        Assert.Equal(3, waits);
    }

    [Fact]
    public async Task Waiting_while_loading_ends_as_the_screen_goes()
    {
        var world = new NavWorld(() => FakeGame.Alive(AreaId.BloodMoor)) { Menus = new OpenMenus { LoadingScreen = true } };
        var clock = new FakeClock();
        var waits = 0;
        clock.OnWait = () =>
        {
            if (++waits == 3)
                world.Menus = default;
        };
        await new AreaTransitionWaiter(world.Reader, clock).WaitWhileLoadingAsync();
        Assert.Equal(["WaitWhileLoading", "WaitWhileLoading", "WaitWhileLoading"], clock.Waits);
        Assert.Equal(TimeSpan.FromMilliseconds(75), clock.Time.GetUtcNow() - Start);
    }

    // ---- Fixture ----

    private static readonly DateTimeOffset Start = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private static GameObject Door(uint id, Point at) =>
        new() { Id = new UnitId(id), Class = ObjectId.DoorCathedralLeft, Position = at, IsSelectable = true };

    // Along the row y = 100, from where the character stands (100, 100) on.
    private static List<Point> PathAhead() => Enumerable.Range(1, 40).Select(i => new Point(100 + i, 100)).ToList();

    // An open level of 200 by 200 subtiles at the world's origin.
    private static MapGrid Open() => new(Level(AreaId.BloodMoor, 0, size: 200));

    // Only the row y = 100 from x = 97 to 104 is open: no side to step to, nothing straight back.
    private static MapGrid Corridor()
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 200; x++)
                if (y != 100 || x < 97 || x > 104)
                    cells[y * 200 + x] = CollisionMap.BlockPlayer;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    // A square level, open, size subtiles a side, its corner at tile x (wallAtRight: its last column a wall).
    private static MapLevel Level(AreaId id, int tileX, int size = 50, bool wallAtRight = false)
    {
        var cells = new ushort[size * size];
        if (wallAtRight)
            for (var y = 0; y < size; y++)
                cells[y * size + size - 1] = CollisionMap.BlockPlayer;
        return new MapLevel { Id = id, Bounds = new Rect(tileX, 0, size / MapLevel.SubtilesPerTile, size / MapLevel.SubtilesPerTile), Collision = new CollisionMap(size, size, cells) };
    }

    private sealed class Fixture
    {
        // (Stage 41: teleport false, a character with no Teleport: no mobility that crosses hidden walls.)
        public Fixture(bool teleport = true, D2Dotnet.Automation.Survival.IHopRest? rest = null)
        {
            World = new NavWorld(Movement);
            var reader = World.Reader;
            var input = new MovementTests.Input();
            var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(0x46, 0), default) };
            var reporter = new ActivityReporter(Clock.Time);
            Teleport = Movement.Teleport(new Caster(), input, reader, Clock);
            Walking = Movement.Walk(input, () => keys, reader, Clock, reporter);
            Doors = new DoorService(Movement.Heart, Movement, RecordingBus.Over(Navigation.Objects), reader, Clock, DoorLines);
            Chain = new StuckChain([
                new GiveUpStuckHandler(Movement.Heart, Walk),
                new NoRoomStuckHandler(Movement.Heart),
                new SidestepStuckHandler(Movement.Heart, Walking, new Random(1), SideLines),
                new HiddenWallStuckHandler(Movement.Heart, Walk, teleport ? [Teleport, Walking] : [Walking], WallLines),
                new DoorStuckHandler(Doors, Movement.Heart, reader, BlockedLines),
                new BreakableStuckHandler(new WayClearer(Movement.Heart, reader, RecordingBus.Over(Navigation.Objects), id => id is ObjectId.Barrel or ObjectId.BarrelExploding, BreakableLines)),
                new MercenaryInWayStuckHandler(Movement.Heart, reader, Walking, Clock, MercenaryLines),
            ]);
            Walker = new Walker(Movement.Heart, Movement.Monsters, Movement.Panels, reader, Clock, reporter, Movement.Planner(new Window(), Clock),
                Teleport, Walking, new InterjectionRunner([]), Doors, Chain, Walk.Roles(Movement, () => Walker!, Clock, rest is null ? null : [Teleport], rest));
            Movement.Walker = Walker;
        }

        public MoveWorld Movement { get; } = new();

        public FakeNavigation Navigation { get; } = new();

        // (Stage 69, step 11: the walk's seam is retired; the errands the walk asks, recorded: only the screenshot is asked
        // here, and the fight by the explorer.)
        public WalkErrands Walk { get; } = new();

        public FakeClock Clock { get; } = new();

        public FakeTransitions Transitions { get; } = new();

        public NavWorld World { get; }

        public TeleportMobility Teleport { get; }

        public WalkMobility Walking { get; }

        public DoorService Doors { get; }

        public StuckChain Chain { get; }

        public Walker Walker { get; }

        public ListLogger<DoorService> DoorLines { get; } = new();

        public ListLogger<WayClearer> BreakableLines { get; } = new();

        public ListLogger<DoorStuckHandler> BlockedLines { get; } = new();

        public ListLogger<SidestepStuckHandler> SideLines { get; } = new();

        public ListLogger<HiddenWallStuckHandler> WallLines { get; } = new();

        public ListLogger<MercenaryInWayStuckHandler> MercenaryLines { get; } = new();

        public List<IWarpObstacleHandler> Obstacles()
        {
            var reader = World.Reader;
            var data = new D2Dotnet.Data.GameDatabase(new NoFiles());
            return
            [
                new PortalOverWarpObstacle(reader),
                new StandingOnWarpObstacle(Movement.Heart, Movement, RecordingBus.Over(Walker)),
                new CoverWarpObstacle(Movement.Heart, RecordingBus.Over(Navigation.Objects, Walker), Navigation, reader, data, Transitions, Movement, Clock),
                new LeverWarpObstacle(RecordingBus.Over(Navigation.Objects), reader, Clock),
            ];
        }
    }

    private sealed class Caster : ISkillCaster
    {
        public int? KeyFor(SkillId skill) => 0x74;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(RightSkillSelection.Selected);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Window : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
    }

    private sealed class NoFiles : D2Dotnet.Files.IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }
}
