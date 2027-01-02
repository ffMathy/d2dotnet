using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using System.Runtime.CompilerServices;

namespace D2Dotnet.Automation.Tests.Movement;

/// <summary>
/// Stage 28 of the architecture's migration: the movement moved out of the SampleBot (Bot.Teleport.cs's NextTeleport and
/// CanTeleportBy into <see cref="TeleportPlanner"/>, TeleportTo and TimedTeleport into <see cref="TeleportMobility"/>,
/// Bot.Walk.cs's FollowPath and MoveTo into <see cref="WalkMobility"/>), and the <see cref="DefaultMovement"/> stage 29
/// swaps the copies of "teleport, else walk" for. The golden test of NextTeleport over the recorded moments is
/// DecisionGoldenTests.Teleport_decisions (Golden/Teleport.txt, unchanged by the move).
/// </summary>
public sealed class MovementTests
{
    private const int ForceMoveKey = 0x46;

    // ---- Options ----

    // (Cast at the last landing of a broken path, 106 off up the screen; run4008 14:58:48, 24 December 2026.)
    [Theory]
    [InlineData(-28, -28, true)]
    [InlineData(-88, -60, false)]
    [InlineData(-64, -52, false)]
    public void A_landing_farther_than_a_cast_goes_is_out_of_reach_up_the_screen_too(int dx, int dy, bool reaches) =>
        Assert.Equal(reaches, Planner().Planner.CanTeleportBy(dx, dy, halfWidth: 640));

    [Fact]
    public void The_options_are_the_bots_numbers()
    {
        var options = new TeleportOptions();
        Assert.Equal((18, 40f, 34, 4, 8), (options.Hop, options.Reach, options.Across, options.AtLandingWithin, options.WalkLastHopUnder));
        Assert.Equal(TimeSpan.FromSeconds(10), options.NoPathMemory);
        Assert.Equal(TimeSpan.FromMilliseconds(550), new CastTiming().Cast);
        Assert.Equal((5, 10), (WalkMobility.TileSubtiles, WalkMobility.StepLength));
    }

    // ---- TeleportPlanner ----

    [Theory]
    [InlineData(0, -20, true)] // straight up the screen
    [InlineData(34, 0, true)] // as far across as a cast reaches
    [InlineData(35, 0, false)] // further across: short
    [InlineData(-18, 17, false)] // 35 across the other way
    [InlineData(12, 12, false)] // down into the bottom panel's band (237 reference pixels below them)
    [InlineData(8, 8, true)] // above the band (158)
    [InlineData(20, 20, false)] // below the window's bottom (396), in the middle: nothing, as over the panel
    [InlineData(35, 14, false)] // (a landing of the Sewers' first level, tried in every run: 485 down, 416 across)
    [InlineData(36, 4, true)] // below the window's bottom, past the panel's side (396 down, 634 across)
    [InlineData(32, 8, false)] // (not yet past it: 475 across)
    public void A_cast_reaches_within_34_across_and_not_over_the_bottom_panel(int dx, int dy, bool reaches) =>
        Assert.Equal(reaches, Planner().Planner.CanTeleportBy(dx, dy, halfWidth: 640));

    [Theory]
    [InlineData(-30, -4, false)] // run 2654, 03:28:57: the mercenary's portrait, their panel opened by the click
    [InlineData(-26, -4, true)] // beside it
    [InlineData(-30, 4, true)] // below it
    [InlineData(1, 17, false)] // the quest log's button, over the health orb's statue (178 down, 317 left)
    [InlineData(17, 1, false)] // the new skills' button, over the mana orb's
    [InlineData(5, 15, true)] // between them
    public void A_cast_is_never_aimed_at_a_button_over_the_world(int dx, int dy, bool reaches) =>
        Assert.Equal(reaches, Planner().Planner.CanTeleportBy(dx, dy, halfWidth: 360.0 * 1459 / 924));

    [Fact]
    public void The_bottom_panel_only_blocks_the_middle_of_the_screen()
    {
        // (24 down, 10 across: in the panel's band, 198 pixels across, within 640 + 30; with a half width of 150, beyond 180.)
        var planner = Planner().Planner;
        Assert.False(planner.CanTeleportBy(17, 7, halfWidth: 640));
        Assert.True(planner.CanTeleportBy(17, 7, halfWidth: 150));
    }

    [Fact]
    public void The_next_landing_is_the_first_hop_of_the_path_and_shows_the_route()
    {
        var (planner, legacy, clock, log) = Planner();
        legacy.At = new Point(10, 100);
        var next = planner.NextTeleport(Open(), new Point(150, 100), walkSteps: 140, out var ahead);
        Assert.NotNull(next);
        var path = planner.Path!;
        Assert.True(path.Count >= 4);
        Assert.Equal(path[0], next!.Value);
        Assert.Equal(new Point(150, 100), path[^1]);
        Assert.Equal(new[] { new Point(10, 100) }.Concat(path).ToList(), planner.Route.ToList());
        Assert.Equal(clock.Time.GetUtcNow().UtcDateTime, planner.RouteAt);
        Assert.NotNull(ahead);
        Assert.Equal(new Point(10, 100), ahead![0]);
        Assert.Equal(new Point(150, 100), ahead[^1]);
        Assert.Single(log.Lines, l => l.StartsWith("Teleport path to", StringComparison.Ordinal));
        Assert.Contains("the walk 140 steps", log.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public void At_a_landing_the_path_is_followed_on_not_looked_for_again()
    {
        var (planner, legacy, _, log) = Planner();
        legacy.At = new Point(10, 100);
        var first = planner.NextTeleport(Open(), new Point(150, 100), 0, out _)!.Value;
        var path = planner.Path;
        legacy.At = new Point(first.X + 1, first.Y);
        var second = planner.NextTeleport(Open(), new Point(150, 100), 0, out _);
        Assert.Same(path, planner.Path);
        Assert.Equal(path![1], second!.Value);
        Assert.Single(log.Lines);
    }

    [Fact]
    public void A_fire_fallen_on_a_landing_ahead_has_the_path_looked_for_again_once()
    {
        var (planner, legacy, _, log) = Planner();
        legacy.At = new Point(10, 100);
        var first = planner.NextTeleport(Open(), new Point(150, 100), 0, out _)!.Value;
        var burns = GroundCosts.Of([new DearPatch("the fire", planner.Path![1], 4, 20)])!;
        legacy.At = first;
        planner.NextTeleport(Open().With(burns), new Point(150, 100), 0, out _);
        Assert.Equal(0, burns.Sum(planner.Path!));
        planner.NextTeleport(Open().With(burns), new Point(150, 100), 0, out _);
        Assert.Equal(2, log.Lines.Count);
    }

    [Fact]
    public void The_next_landing_is_one_a_cast_reaches_from_where_the_character_is_now()
    {
        // (Run 2658, 04:16:56: the path worked out on the run, two steps on its first landing lay under the bottom panel.)
        for (var x = -2; x <= 2; x++)
            for (var y = -2; y <= 2; y++)
            {
                var (planner, legacy, _, _) = Planner();
                legacy.At = new Point(60, 60);
                Assert.NotNull(planner.NextTeleport(Open(), new Point(150, 160), 0, out _));
                legacy.At = new Point(60 + x, 60 + y);
                Assert.True(planner.Reaches(legacy.At, planner.NextTeleport(Open(), new Point(150, 160), 0, out _)!.Value), $"{x},{y}");
            }
    }

    // (Four times to and fro between the first two landings of the Frozen River's path, under a gloam's lightning: run4250 12:10:27, 27 December 2026.)
    [Fact]
    public void On_a_winding_way_the_character_is_never_sent_back_to_a_landing_passed()
    {
        // (Up one arm, along the top and down the other: the start is nearer the target, as the crow flies, than the landings after it.)
        var cells = Enumerable.Repeat((ushort)CollisionMap.BlockPlayer, 200 * 200).ToArray();
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 200; x++)
                if (y is >= 10 and <= 110 && x is >= 15 and <= 25 or >= 125 and <= 135 || y is >= 10 and <= 20 && x is >= 15 and <= 135)
                    cells[y * 200 + x] = 0;
        var grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var (start, target) = (new Point(20, 100), new Point(130, 100));
        var hops = Hops(start).Count;
        Assert.True(hops >= 5);
        for (var i = 1; i < hops - 1; i++)
            for (var x = -2; x <= 2; x++)
                for (var y = -2; y <= 2; y++)
                {
                    var (planner, legacy, _, _) = Planner();
                    legacy.At = start;
                    planner.NextTeleport(grid, target, 0, out _);
                    var path = planner.Path!.ToList();
                    legacy.At = new Point(path[i].X + x, path[i].Y + y);
                    if (grid.IsWalkable(legacy.At) && planner.NextTeleport(grid, target, 0, out _) is { } next && planner.Path!.SequenceEqual(path))
                        Assert.True(path.IndexOf(next) > i, $"From {legacy.At}, {x},{y} off landing {i + 1}, back to {next}.");
                }

        List<Point> Hops(Point from)
        {
            var (planner, legacy, _, _) = Planner();
            legacy.At = from;
            planner.NextTeleport(grid, target, 0, out _);
            return [.. planner.Path!];
        }
    }

    // (Duriel's Lair: eight casts at the passage behind the chamber's wall moved nobody, 5.2 s; run4206 02:09:12, 27 December 2026.)
    [Fact]
    public void Where_a_wall_stops_teleport_the_path_goes_round_it()
    {
        var grid = Walled(100, 103, gapFrom: 130);
        bool Open(Point from, Point to) => grid.IsLineClear(from, to, CollisionMap.BlockPlayer);
        var (at, to) = (new Point(80, 100), new Point(150, 100));
        var over = Planner();
        over.Legacy.At = at;
        over.Planner.NextTeleport(grid, to, 0, out _);
        Assert.Contains(over.Planner.Path!.Prepend(at).Zip(over.Planner.Path!), hop => !Open(hop.First, hop.Second));
        var legacy = new MoveWorld { At = at };
        var round = legacy.Planner(new Window(), new FakeClock(), wayOpen: Open);
        round.NextTeleport(grid, to, 0, out _);
        Assert.Equal(to, round.Path![^1]);
        Assert.All(round.Path!.Prepend(at).Zip(round.Path!), hop => Assert.True(Open(hop.First, hop.Second), $"{hop}"));
    }

    // (A first landing a step off, or the one they stood at given again by the repair: nine casts at their own feet in two hours; 27 December 2026.)
    [Fact]
    public void No_hop_goes_at_the_spot_the_character_stands_at()
    {
        for (var x = -4; x <= 4; x++)
            for (var y = -4; y <= 4; y++)
            {
                var (planner, legacy, _, _) = Planner();
                legacy.At = new Point(60, 60);
                var first = planner.NextTeleport(Open(), new Point(150, 160), 0, out _)!.Value;
                legacy.At = new Point(first.X + x, first.Y + y);
                var next = planner.NextTeleport(Open(), new Point(150, 160), 0, out _)!.Value;
                Assert.True(next.DistanceTo(legacy.At) >= 5, $"{legacy.At} to {next}");
                // (And from where it was worked out.)
                legacy.At = new Point(60 + x, 60 + y);
                next = planner.NextTeleport(Open(), new Point(150, 160), 0, out _)!.Value;
                Assert.True(next.DistanceTo(legacy.At) >= 5, $"{legacy.At} to {next}");
            }
    }

    [Fact]
    public void A_short_last_hop_is_walked()
    {
        var (planner, legacy, _, _) = Planner();
        legacy.At = new Point(100, 100);
        Assert.Null(planner.NextTeleport(Open(), new Point(106, 100), 0, out var ahead));
        // (What lies ahead is still the teleport path.)
        Assert.NotNull(ahead);
    }

    [Fact]
    public void No_way_by_teleport_is_not_looked_for_again_for_10_seconds()
    {
        var (planner, legacy, clock, log) = Planner();
        legacy.At = new Point(10, 100);
        // (A wall 80 wide: no cast reaches over it.)
        var grid = Walled(60, 140);
        Assert.Null(planner.NextTeleport(grid, new Point(180, 100), 0, out var ahead));
        Assert.Null(ahead);
        Assert.Single(log.Lines, l => l.StartsWith("No teleport path from", StringComparison.Ordinal));
        clock.Fake.Advance(TimeSpan.FromSeconds(9));
        Assert.Null(planner.NextTeleport(grid, new Point(180, 100), 0, out _));
        Assert.Single(log.Lines);
        clock.Fake.Advance(TimeSpan.FromSeconds(2));
        Assert.Null(planner.NextTeleport(grid, new Point(180, 100), 0, out _));
        Assert.Equal(2, log.Lines.Count);
    }

    [Fact]
    public void The_hops_go_round_the_monsters_in_sight_when_few_more_take_them_past()
    {
        var (planner, legacy, _, _) = Planner();
        legacy.At = new Point(10, 100);
        Point target = new(150, 100);
        var first = planner.NextTeleport(Open(), target, 0, out _)!.Value;
        var hops = planner.Path!.Count;
        Assert.True(planner.RouteRound(Open(), target, [first]));
        Assert.All(planner.Path!, p => Assert.True(p.DistanceTo(first) > 12));
        Assert.True(planner.Path!.Count <= hops + 4);
        Assert.Equal(planner.Path![0], planner.NextTeleport(Open(), target, 0, out _));
        // None when it takes too many hops more, nor for another target: the path as it was.
        var path = planner.Path;
        Assert.False(planner.RouteRound(Open(), target, [planner.Path![0]], atMostMore: -1));
        Assert.False(planner.RouteRound(Open(), new Point(60, 60), [first]));
        Assert.Same(path, planner.Path);
    }

    // (Laid eight times in a second beside three Abyss Knights, each time thrown away for the monsters it was laid round; run4246 11:01:02, 27 December 2026.)
    [Fact]
    public void The_way_round_is_kept_with_the_monsters_it_was_laid_round_still_there()
    {
        var legacy = new MoveWorld { At = new Point(10, 100) };
        var log = new ListLogger<TeleportPlanner>();
        IReadOnlyList<(Point At, double Comes)> known = [];
        var planner = new TeleportPlanner(legacy.Heart, new Window(), new FakeClock(), new TeleportOptions(), log) { Enemies = () => known };
        Point target = new(150, 100);
        var first = planner.NextTeleport(Open(), target, 0, out _)!.Value;
        // (Fast ones: they can be at the landings round them too.)
        known = [(first, 10), (new Point(first.X, first.Y + 1), 10), (new Point(first.X, first.Y - 1), 10)];
        Assert.True(planner.RouteRound(Open(), target, [.. known.Select(k => k.At)]));
        var round = planner.Path;
        planner.NextTeleport(Open(), target, 0, out _);
        Assert.Same(round, planner.Path);
    }

    // (Stormtree at the way into Lower Kurast: "round" them was one hop, onto them; run4206 02:15:42, 27 December 2026.)
    [Fact]
    public void A_hop_onto_the_goal_among_them_is_no_way_round()
    {
        var (planner, legacy, _, _) = Planner();
        legacy.At = new Point(80, 100);
        // (Across the screen, one hop off.)
        Point target = new(95, 85);
        planner.NextTeleport(Open(), target, 0, out _);
        Assert.Single(planner.Path!);
        Assert.False(planner.RouteRound(Open(), target, [new Point(101, 85)]));
    }

    [Fact]
    public void Up_to_a_monster_the_hop_lands_short_of_it_away_from_the_others()
    {
        var (planner, legacy, _, _) = Planner();
        legacy.At = new Point(100, 100);
        Point boss = new(130, 100);
        var spot = planner.LandingShortOf(Open(), legacy.At, boss, 15, 20, [boss, new Point(112, 100)])!.Value;
        Assert.InRange(spot.DistanceTo(boss), 15, 20);
        Assert.True(spot.DistanceTo(new Point(112, 100)) > 10);
        Assert.Null(planner.LandingShortOf(Open(), legacy.At, new Point(190, 100), 15, 20, []));
    }

    [Theory]
    [InlineData(100, 112, false)] // this hop and two out of where it lands, the fight's 40 kept
    [InlineData(100, 111, true)]
    [InlineData(64, 200, true)] // hurt
    [InlineData(65, 200, false)]
    public void The_character_fills_up_before_a_hop_the_character_could_not_leave_again(int life, int mana, bool wanted) =>
        Assert.Equal(wanted, Automation.Survival.HopRest.Wanted(life, mana, hopCost: 24, reserve: 40));

    [Fact]
    public void A_landing_that_did_not_move_them_is_left_out()
    {
        var (planner, legacy, _, _) = Planner();
        legacy.At = new Point(10, 100);
        var first = planner.NextTeleport(Open(), new Point(150, 100), 0, out _)!.Value;
        planner.RejectLanding(AreaId.BloodMoor, first);
        Assert.Null(planner.Path);
        var again = planner.NextTeleport(Open(), new Point(150, 100), 0, out _);
        Assert.NotNull(again);
        Assert.DoesNotContain(first, planner.Path!);
    }

    // ---- TeleportMobility ----

    [Fact]
    public async Task No_teleport_in_town()
    {
        var (teleport, legacy, input, _) = Teleport();
        legacy.Area = AreaId.RogueEncampment;
        Assert.False(teleport.CanUse(new MoveContext(legacy.Player())));
        Assert.False(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Empty(input.Clicks);
    }

    [Fact]
    public async Task No_teleport_without_the_mana_or_a_key()
    {
        var (teleport, legacy, input, log) = Teleport();
        legacy.Mana = false;
        Assert.False(teleport.CanUse(new MoveContext(legacy.Player())));
        Assert.False(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.StartsWith("No Teleport: not the mana for it", log.Lines[^1], StringComparison.Ordinal);
        legacy.Mana = true;
        var (keyless, _, _, keylessLog) = Teleport(new Caster { Key = null });
        Assert.False(await keyless.TeleportToAsync(new Point(120, 100)));
        Assert.Equal("No Teleport: it has no key.", keylessLog.Lines[^1]);
        Assert.Empty(input.Clicks);
    }

    [Fact]
    public void Fleeing_spends_the_fights_mana_too()
    {
        var (teleport, legacy, _, _) = Teleport();
        legacy.Mana = false;
        legacy.ManaFleeing = true;
        Assert.False(teleport.CanUse(new MoveContext(legacy.Player())));
        Assert.True(teleport.CanUse(new MoveContext(legacy.Player(), Fleeing: true)));
    }

    [Fact]
    public async Task A_key_that_does_not_select_teleport_binds_the_keys_again()
    {
        var (teleport, legacy, input, _) = Teleport(new Caster { Selection = RightSkillSelection.NotSelected });
        Assert.False(await teleport.TeleportToAsync(new Point(120, 100)));
        // (A failed key binds the keys anew: the SkillKeyBinder's bind, counted.)
        Assert.Equal(1, legacy.KeyFailures.Binds);
        Assert.Empty(input.Clicks);
    }

    [Fact]
    public async Task A_teleport_aims_and_right_clicks_and_is_done_once_the_character_moved()
    {
        var (teleport, legacy, input, _) = Teleport();
        input.OnRightClick = () => legacy.At = new Point(118, 100);
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Equal(["aim 120,100"], legacy.Calls);
        Assert.Single(input.Clicks);
        // (Raw: the cursor where the point is, as the window puts it.)
        legacy.Calls.Clear();
        input.OnRightClick = () => legacy.At = new Point(140, 100);
        Assert.True(await teleport.TeleportToAsync(new Point(140, 100), raw: true));
        Assert.Equal(["screen 140,100"], legacy.Calls);
    }

    // (Cast at the monster under the cursor, the hop goes nowhere: the hop away at 54 % life, run4033 22:36:56, 24 December 2026.)
    [Theory]
    [InlineData(true, true, true)] // held as hovering nothing: goes at the ground
    [InlineData(true, false, false)] // no hook to hold it: at the monster
    [InlineData(false, true, true)] // nothing hovered: nothing held
    public async Task A_hop_with_a_monster_under_the_cursor_goes_at_the_ground(bool hovered, bool hook, bool goes)
    {
        var world = new MoveWorld { Hover = hovered ? new HoveredUnit(UnitType.Monster, new UnitId(7)) : null };
        var (input, held) = (new Input(), 0);
        world.HoverNone = () =>
        {
            if (!hook)
                return null;
            held++;
            world.Hover = null;
            return new CancellationTokenSource();
        };
        var teleport = world.Teleport(new Caster(), input, Reads.Reader(world), new FakeClock());
        input.OnRightClick = () => world.At = world.Hover is null ? new Point(120, 100) : world.At;
        Assert.Equal(goes, await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Equal(hovered && hook ? 1 : 0, held);
    }

    // (In the middle of an attack whose hold was not written yet: a hop out of Baal's second wave went among its mummies, run4294 01:45:47, 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_hop_in_the_middle_of_an_attack_goes_at_the_ground_and_not_at_the_monster_the_attack_holds(bool attacking)
    {
        var held = 0;
        var world = new MoveWorld { UnitHeld = () => attacking && held == 0 };
        world.HoverNone = () =>
        {
            held++;
            return new CancellationTokenSource();
        };
        var input = new Input();
        var teleport = world.Teleport(new Caster(), input, Reads.Reader(world), new FakeClock());
        input.OnRightClick = () => world.At = attacking && held == 0 ? new Point(80, 100) : new Point(120, 100);
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Equal((new Point(120, 100), attacking ? 1 : 0), (world.At, held));
    }

    // (Held as hovering nothing, and the game had picked the monster again between two writes: run4215 03:46:37, 27 December 2026.)
    [Fact]
    public async Task A_hop_that_went_at_the_monster_under_the_cursor_all_the_same_is_cast_again()
    {
        var clock = new FakeClock();
        var world = new MoveWorld { Hover = new HoveredUnit(UnitType.Monster, new UnitId(7)), HoverNone = static () => new CancellationTokenSource() };
        var input = new Input();
        var teleport = world.Teleport(new Caster(), input, Reads.Reader(world), clock);
        var thrownAt = clock.Time.GetUtcNow();
        world.ModeNow = () => clock.Time.GetUtcNow() - thrownAt < TimeSpan.FromMilliseconds(200) ? 10u : 1u;
        input.OnRightClick = () => (thrownAt, world.At) = (clock.Time.GetUtcNow(), input.Clicks.Count == 2 ? new Point(120, 100) : new Point(102, 100));
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Equal(2, input.Clicks.Count);
    }

    // (Four and seven steps from where they stood, for hops of 36 and 24: run4297 02:11:09 and 02:11:48, 28 December 2026.)
    [Theory]
    [InlineData(95, 95, 2)] // beside a monster near them: cast again
    [InlineData(116, 100, 1)] // near enough to the point
    public async Task A_hop_that_ended_beside_a_monster_near_its_start_is_cast_again(int x, int y, int casts)
    {
        var (world, input, held) = (new MoveWorld(), new Input(), 0);
        world.HoverNone = () =>
        {
            held++;
            return new CancellationTokenSource();
        };
        var teleport = world.Teleport(new Caster(), input, Reads.Reader(world), new FakeClock());
        input.OnRightClick = () => world.At = input.Clicks.Count == 1 ? new Point(x, y) : new Point(120, 100);
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Equal((casts, casts - 1), (input.Clicks.Count, held));
    }

    /// <summary>
    /// A short hop, out of the fire: 3 off, landed where aimed (run2735 05:33:27) or one beside it (05:33:41), is a hop made, not
    /// one that did not move them and is cast again in the fire (465 of 531 such in runs 2700 to 2739 were under 5).
    /// </summary>
    [Theory]
    [InlineData(103, 100, true)]
    [InlineData(103, 101, true)]
    [InlineData(101, 100, false)]
    public async Task A_short_hop_that_landed_is_done(int x, int y, bool done)
    {
        var (teleport, legacy, input, _) = Teleport(clock: new FakeClock());
        input.OnRightClick = () => legacy.At = new Point(x, y);
        Assert.Equal(done, await teleport.TeleportToAsync(new Point(103, 100)));
        if (done)
            Assert.Single(input.Clicks);
    }

    [Theory]
    [InlineData(false, 1500)]
    [InlineData(true, 810)]
    public async Task A_cast_that_does_not_move_their_fails_after_the_wait(bool quick, int waitedMs)
    {
        var clock = new FakeClock();
        var (teleport, _, _, log) = Teleport(clock: clock);
        Assert.False(await teleport.TeleportToAsync(new Point(120, 100), quick: quick));
        Assert.StartsWith("No Teleport: cast at", log.Lines[^1], StringComparison.Ordinal);
        // (15 ms at a time until the deadline: 1.5 s, or 0.8 s travelling.)
        Assert.Equal(TimeSpan.FromMilliseconds(waitedMs), clock.Time.GetUtcNow() - FakeClockStart);
    }

    [Fact]
    public async Task A_cast_whose_click_was_lost_is_clicked_again_at_once_and_given_up_soon()
    {
        // (The character only stood: 1.5 s waited on it beside Hephasto, and beside a champion in the Sewers, half their life each time.)
        var clock = new FakeClock();
        var (teleport, legacy, input, log) = Teleport(clock: clock);
        legacy.Mode = 1;
        Assert.False(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Equal(3, input.Clicks.Count);
        Assert.True(clock.Time.GetUtcNow() - FakeClockStart < TimeSpan.FromMilliseconds(1300));
        Assert.Contains(log.Lines, l => l.StartsWith("Teleport: the click was not taken in 400 ms", StringComparison.Ordinal));
        input.OnRightClick = () => legacy.At = input.Clicks.Count == 5 ? new Point(120, 100) : legacy.At;
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100)));
    }

    [Fact]
    public async Task A_cast_broken_off_by_a_blow_is_cast_again_once_the_character_stands()
    {
        // (Run 2655, 03:37:01: casting (10), struck (4), standing again after 0.28 s; the wait went on to 0.8 s, and the
        // landing was left out of the path for it.)
        var clock = new FakeClock();
        var (teleport, legacy, input, log) = Teleport(clock: clock);
        var start = clock.Time.GetUtcNow();
        legacy.ModeNow = () => input.Clicks.Count == 1 && clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(250) ? 4u : 1u;
        input.OnRightClick = () => legacy.At = input.Clicks.Count == 2 ? new Point(120, 100) : legacy.At;
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100), quick: true));
        Assert.Equal(2, input.Clicks.Count);
        Assert.True(clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(400));
        Assert.Contains("Teleport: a blow broke the cast off: cast again.", log.Lines);
    }

    [Fact]
    public async Task A_click_waits_for_the_last_moments_of_another_cast_and_is_taken_once()
    {
        // (Run 2657, 04:05:56: a Fire Bolt's last moments took the click, and 0.4 s went by before the next. Run3541
        // 13:12:33: a lost click and the second one cost a hop 650 ms instead of 330 with Hephasto at their heels; the click now
        // waits for the cast's end, read from their mode, and goes once.)
        var clock = new FakeClock();
        var (teleport, legacy, input, _) = Teleport(clock: clock);
        var start = clock.Time.GetUtcNow();
        legacy.ModeNow = () => clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(30) ? 10u : 1u;
        TimeSpan? clickedAt = null;
        input.OnRightClick = () => (clickedAt, legacy.At) = (clock.Time.GetUtcNow() - start, new Point(120, 100));
        Assert.True(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Single(input.Clicks);
        Assert.True(clickedAt >= TimeSpan.FromMilliseconds(30));
        Assert.True(clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(350));
    }

    [Fact]
    public async Task A_cast_that_ends_where_the_character_stood_is_a_landing_refused_and_given_up_at_once()
    {
        var clock = new FakeClock();
        var (teleport, legacy, input, _) = Teleport(clock: clock);
        var start = clock.Time.GetUtcNow();
        legacy.ModeNow = () => input.Clicks.Count == 1 && clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(300) ? 10u : 1u;
        Assert.False(await teleport.TeleportToAsync(new Point(120, 100)));
        Assert.Single(input.Clicks);
        Assert.True(clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(700));
    }

    [Fact]
    public async Task The_next_hop_waits_out_the_last_casts_animation()
    {
        var clock = new FakeClock();
        var (teleport, legacy, input, log) = Teleport(clock: clock);
        input.OnRightClick = () => legacy.At = new Point(legacy.At.X + 10, 100);
        var ms = new TripCastTime();
        Assert.True(await teleport.TimedTeleportAsync(new Point(110, 100), ms));
        Assert.DoesNotContain("TimedTeleport", clock.Waits);
        Assert.True(await teleport.TimedTeleportAsync(new Point(120, 100), ms));
        // (The first cast's 15 ms waited for them to move: 535 ms more of its animation, a Sorceress at 0% faster cast rate.)
        Assert.Contains("TimedTeleport", clock.Waits);
        Assert.Equal(teleport.LastCastStart, clock.Time.GetUtcNow().UtcDateTime - TimeSpan.FromMilliseconds(15));
        Assert.Equal(30, ms.Ms);
        teleport.EndTrip(new Point(120, 100), hops: 2, teleportMs: ms.Ms);
        Assert.Equal($"Teleported 2 times on the way to {new Point(120, 100)}: a cast {0.015:F2} s, between hops {0.535:F2} s, 0 casts that did not move them ({0.0:F1} s)"
            + "; between them, ms: the last cast's end 535.", log.Lines[^1]);
    }

    [Fact]
    public async Task A_gap_with_a_stop_in_it_is_told_apart_from_the_pause_between_hops()
    {
        var clock = new FakeClock();
        var (teleport, legacy, input, log) = Teleport(clock: clock);
        input.OnRightClick = () => legacy.At = new Point(legacy.At.X + 10, 100);
        var ms = new TripCastTime();
        await teleport.TimedTeleportAsync(new Point(110, 100), ms);
        clock.Fake.Advance(TimeSpan.FromSeconds(3));
        teleport.NotePart("a fight", stop: true);
        await teleport.TimedTeleportAsync(new Point(120, 100), ms);
        await teleport.TimedTeleportAsync(new Point(130, 100), ms);
        teleport.EndTrip(new Point(130, 100), hops: 3, teleportMs: ms.Ms);
        Assert.Contains($"between hops {0.535:F2} s", log.Lines[^1], StringComparison.Ordinal);
        Assert.Contains($", 1 stops of {3.0:F1} s; between them, ms: a fight 3000, the last cast's end 535.", log.Lines[^1], StringComparison.Ordinal);
    }

    // ---- LeapMobility (stage 46) ----

    [Fact]
    public void A_leap_reaches_farther_with_each_point_less_each_time()
    {
        Assert.Equal(0, LeapMobility.Reach(0));
        // (4.6 yards at a point, about 7 at two, 9 at three, 11.4 at five: at two thirds of a yard a subtile, less one.)
        Assert.Equal(5, LeapMobility.Reach(1));
        Assert.Equal(9, LeapMobility.Reach(2));
        Assert.Equal(12, LeapMobility.Reach(3));
        Assert.Equal(16, LeapMobility.Reach(5));
        var reaches = Enumerable.Range(1, 20).Select(LeapMobility.Reach).ToList();
        Assert.Equal(reaches.Order(), reaches);
        Assert.True(reaches[^1] <= 29);
    }

    [Fact]
    public void A_leap_lands_within_its_reach_on_the_walking_way_never_beyond_a_wall()
    {
        var at = new Point(100, 100);
        // Within reach: the spot itself.
        Assert.Equal(new Point(104, 100), LeapMobility.Landing(Open(), at, new Point(104, 100), 5));
        // Farther: as far as it reaches along the line.
        Assert.Equal(new Point(105, 100), LeapMobility.Landing(Open(), at, new Point(130, 100), 5));
        Assert.Equal(new Point(100, 91), LeapMobility.Landing(Open(), at, new Point(100, 60), 9));
        // A wall across the line with a way round it: on the walking way, on their side of the wall, never beyond it.
        var round = LeapMobility.Landing(Walled(104, 106, gapFrom: 108), at, new Point(130, 100), 9);
        Assert.NotNull(round);
        Assert.True(round!.Value.X < 104 && round.Value.Y > 100, $"{round}");
        // A wall with no way round: none (a leap does not cross a wall).
        Assert.Null(LeapMobility.Landing(Walled(104, 106), at, new Point(130, 100), 9));
        // Too near to be worth a leap, or no reach: none.
        Assert.Null(LeapMobility.Landing(Open(), at, new Point(102, 100), 9));
        Assert.Null(LeapMobility.Landing(Open(), at, new Point(130, 100), 0));
        Assert.Null(LeapMobility.Landing(Walled(102, 106), at, new Point(130, 100), 9));
    }

    [Fact]
    public void Leap_is_a_dash_that_crosses_no_hidden_wall_and_needs_a_point_and_its_mana_out_of_town()
    {
        var (leap, legacy, _) = Leap();
        Assert.Equal(MobilityKind.Dash, leap.Kind);
        Assert.False(leap.CanCrossHiddenWalls);
        Assert.Equal([SkillId.Leap], leap.RequiredSkills);
        legacy.Skills = null;
        Assert.False(leap.CanUse(new MoveContext(legacy.Player())));
        Assert.False(leap.Has(legacy.Player()));
        legacy.Skills = LeapPoints(1);
        Assert.True(leap.CanUse(new MoveContext(legacy.Player())));
        legacy.Mana = false;
        Assert.False(leap.CanUse(new MoveContext(legacy.Player())));
        Assert.True(leap.CanUse(new MoveContext(legacy.Player(), Fleeing: true)));
        legacy.Mana = true;
        legacy.Area = AreaId.RogueEncampment;
        Assert.False(leap.CanUse(new MoveContext(legacy.Player())));
        Assert.True(leap.Has(legacy.Player()));
    }

    [Fact]
    public void Fleeing_a_leap_beats_the_run_otherwise_the_walk_comes_first()
    {
        var (leap, legacy, _) = Leap();
        var walk = Walk().Walk;
        var to = new Point(120, 100);
        Assert.True(leap.Score(new MoveContext(legacy.Player(), Fleeing: true), to) > walk.Score(new MoveContext(legacy.Player(), Fleeing: true), to));
        Assert.True(leap.Score(new MoveContext(legacy.Player()), to) < walk.Score(new MoveContext(legacy.Player()), to));
        // Neither takes a teleport's place.
        Assert.True(leap.Score(new MoveContext(legacy.Player(), Fleeing: true), to) < 2);
    }

    [Fact]
    public async Task A_leap_aims_at_its_landing_right_clicks_and_is_done_once_the_character_moved()
    {
        var (leap, legacy, input) = Leap();
        input.OnRightClick = () => legacy.At = new Point(105, 100);
        Assert.True(await leap.LeapToAsync(new Point(130, 100)));
        Assert.Equal(["first move leaping", "aim 105,100"], legacy.Calls);
        Assert.Single(input.Clicks);
        // A leap that does not move them fails; none is cast in a town or where there is no landing.
        input.OnRightClick = null;
        Assert.False(await leap.LeapToAsync(new Point(140, 100)));
        legacy.Area = AreaId.RogueEncampment;
        Assert.False(await leap.LeapToAsync(new Point(140, 100)));
        legacy.Area = AreaId.BloodMoor;
        Assert.False(await leap.LeapToAsync(new Point(legacy.At.X + 1, legacy.At.Y)));
    }

    [Fact]
    public async Task A_leap_whose_key_does_not_select_it_rebinds_the_keys()
    {
        var legacy = new MoveWorld { Skills = LeapPoints(1) };
        var input = new Input();
        var leap = legacy.Leap(new Caster { Selection = RightSkillSelection.NotSelected }, input, new FakeClock());
        Assert.False(await leap.LeapToAsync(new Point(130, 100)));
        Assert.Equal(1, legacy.KeyFailures.Binds);
        Assert.Empty(input.Clicks);
    }

    [Fact]
    public async Task An_escape_leaps_out_when_the_character_has_leap_and_runs_without()
    {
        var legacy = new MoveWorld { Skills = LeapPoints(1) };
        var input = new Input();
        var clock = new FakeClock();
        var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(ForceMoveKey, 0), default) };
        var walk = legacy.Walk(input, () => keys, Reads.Reader(legacy), clock, new ActivityReporter(clock.Time));
        var leap = legacy.Leap(new Caster(), input, clock);
        var movement = legacy.Movement([leap, walk]);
        input.OnRightClick = () => legacy.At = new Point(105, 100);
        Assert.True(await movement.EscapeAsync(new Point(130, 100)));
        Assert.Single(input.Clicks);
        // Not a blink: the rules that need one do not take it.
        Assert.False(movement.Can(MobilityKind.Blink));
        Assert.True(movement.Can(MobilityKind.Dash));
        Assert.Equal([SkillId.Leap], movement.RequiredSkills);
    }

    // ---- BladeWarpMobility (stage 50) ----

    [Fact]
    public void Blade_warp_is_a_blink_below_teleport_that_crosses_no_hidden_wall()
    {
        var (warp, legacy, _, _) = BladeWarp();
        var to = new Point(120, 100);
        Assert.Equal(MobilityKind.Blink, warp.Kind);
        Assert.False(warp.CanCrossHiddenWalls);
        Assert.Equal([SkillId.BladeWarp], warp.RequiredSkills);
        Assert.Equal(SkillId.BladeWarp, warp.Skill);
        // skills.txt's localdelay of 20 frames.
        Assert.Equal(TimeSpan.FromMilliseconds(800), warp.Cooldown);
        // Below Teleport (which crosses walls and has no cooldown), above the walk and a leap.
        var (teleport, _, _, _) = Teleport();
        var context = new MoveContext(legacy.Player());
        Assert.True(warp.Score(context, to) < teleport.Score(context, to));
        Assert.True(warp.Score(context, to) > Walk().Walk.Score(context, to));
        Assert.True(warp.Score(new MoveContext(legacy.Player(), Fleeing: true), to) > Leap().Leap.Score(new MoveContext(legacy.Player(), Fleeing: true), to));
        Assert.Equal(TimeSpan.Zero, teleport.Cooldown);
    }

    [Fact]
    public async Task Blade_warp_needs_its_mana_a_melee_weapon_and_to_be_out_of_town()
    {
        var weapon = true;
        var (warp, legacy, input, log) = BladeWarp(weaponCasts: s => s != SkillId.BladeWarp || weapon);
        Assert.True(warp.CanUse(new MoveContext(legacy.Player())));
        Assert.True(warp.Has(legacy.Player()));
        // No melee weapon in their hand (a bow): neither.
        weapon = false;
        Assert.False(warp.CanUse(new MoveContext(legacy.Player())));
        Assert.False(warp.Has(legacy.Player()));
        weapon = true;
        legacy.Mana = false;
        Assert.False(warp.CanUse(new MoveContext(legacy.Player())));
        Assert.True(warp.CanUse(new MoveContext(legacy.Player(), Fleeing: true)));
        Assert.False(await warp.CastToAsync(new Point(120, 100)));
        Assert.StartsWith("No Blade Warp: not the mana for it", log.Lines[^1], StringComparison.Ordinal);
        legacy.Mana = true;
        legacy.Area = AreaId.RogueEncampment;
        Assert.False(warp.CanUse(new MoveContext(legacy.Player())));
        Assert.True(warp.Has(legacy.Player()));
        Assert.False(await warp.CastToAsync(new Point(120, 100)));
        Assert.Empty(input.Clicks);
    }

    [Fact]
    public async Task A_blade_warp_aims_right_clicks_and_waits_out_its_cooldown_before_the_next()
    {
        var clock = new FakeClock();
        var (warp, legacy, input, log) = BladeWarp(clock: clock);
        input.OnRightClick = () => legacy.At = new Point(legacy.At.X + 10, 100);
        Assert.True(await warp.CastToAsync(new Point(110, 100)));
        Assert.Equal(["aim 110,100"], legacy.Calls);
        Assert.DoesNotContain("BladeWarpMobility.Cooldown", clock.Waits);
        // At once again: the rest of the 0.8 s cooldown waited out first.
        Assert.True(await warp.CastToAsync(new Point(120, 100)));
        Assert.Contains("BladeWarpMobility.Cooldown", clock.Waits);
        Assert.Equal(warp.LastCastStart, FakeClockStart.UtcDateTime + TimeSpan.FromMilliseconds(800));
        // On a trip, a hop waits out the cooldown (longer than the cast's animation), and the trip's line says the character warped.
        var ms = new TripCastTime();
        Assert.True(await warp.TimedHopAsync(new Point(130, 100), ms));
        Assert.Equal(warp.LastCastStart, FakeClockStart.UtcDateTime + TimeSpan.FromMilliseconds(1600));
        Assert.Contains("first move warping", legacy.Calls);
        warp.EndTrip(new Point(130, 100), hops: 1, teleportMs: ms.Ms);
        Assert.StartsWith("Warped once on the way to", log.Lines[^1], StringComparison.Ordinal);
    }

    // (A blade thrown at a wall moves nobody: 37 such casts in three minutes, 1.1 s each; run4156, 26 December 2026.)
    [Fact]
    public async Task A_blade_warp_is_not_thrown_at_a_landing_behind_a_wall()
    {
        var legacy = new MoveWorld();
        var input = new Input();
        var log = new ListLogger<BladeWarpMobility>();
        var warp = legacy.BladeWarp(new Caster(), input, Reads.Reader(legacy), new FakeClock(), logger: log, wayOpen: (from, to) => to.X < 115);
        input.OnRightClick = () => legacy.At = new Point(legacy.At.X + 10, 100);
        Assert.False(await warp.CastToAsync(new Point(120, 100)));
        Assert.Empty(input.Clicks);
        Assert.StartsWith("No Blade Warp: a wall between", log.Lines[^1], StringComparison.Ordinal);
        Assert.True(await warp.CastToAsync(new Point(110, 100)));
        // Teleport crosses it: it has no such question to ask.
        Assert.Null(Teleport().Teleport.WayOpen);
    }

    [Fact]
    public void What_blink_the_character_has_is_asked_once_per_read_of_the_game_not_per_landing()
    {
        var (asked, stopped) = (0, true);
        var generation = new D2Dotnet.Automation.World.GameStateGeneration();
        // (Asking reads them afresh, which moves the generation on, as in the game.)
        var way = new BlinkWay(() => { asked++; generation.Advance(); return stopped; }, (_, to) => to.X < 115, generation);
        for (var x = 101; x < 130; x++)
            Assert.Equal(x < 115, way.Open(new Point(100, 100), new Point(x, 100)));
        Assert.Equal(1, asked);
        // Teleport since: over the wall.
        stopped = false;
        generation.Advance();
        Assert.True(way.Open(new Point(100, 100), new Point(120, 100)));
        Assert.Equal(2, asked);
    }

    // (The state still on after the table's 0.8 s: the click waits for its end, 14 of them lost in 17 s before; run4155, 26 December 2026.)
    [GoldenFact]
    public async Task A_blade_warp_is_clicked_only_once_the_game_shows_it_cooled()
    {
        var clock = new FakeClock();
        var legacy = new MoveWorld();
        var input = new Input();
        var traits = GoldenGame.Install!.Data.SkillTraits;
        DateTimeOffset cooled = default;
        var casts = new SkillCooldowns(clock.Time, () => traits) { StateShown = () => clock.Time.GetUtcNow() < cooled };
        var warp = legacy.BladeWarp(new Caster(), input, Reads.Reader(legacy), clock, casts: casts);
        var clicks = new List<DateTimeOffset>();
        input.OnRightClick = () =>
        {
            clicks.Add(clock.Time.GetUtcNow());
            cooled = clicks[^1] + TimeSpan.FromMilliseconds(1200);
            legacy.At = new Point(legacy.At.X + 10, 100);
        };
        Assert.False(warp.IsCooling);
        Assert.True(await warp.CastToAsync(new Point(110, 100)));
        Assert.True(warp.IsCooling);
        // While it cools a step is run and a long way warped: 5 off and 40 off.
        var context = new MoveContext(legacy.Player(), Fleeing: true);
        Assert.True(warp.Score(context, new Point(legacy.At.X + 5, 100)) < Walk().Walk.Score(context, legacy.At));
        Assert.True(warp.Score(context, new Point(legacy.At.X + 40, 100)) > Walk().Walk.Score(context, legacy.At));
        Assert.True(await warp.CastToAsync(new Point(120, 100)));
        Assert.Equal(2, clicks.Count);
        Assert.InRange((clicks[1] - clicks[0]).TotalMilliseconds, 1200, 1260);
    }

    [Theory]
    [InlineData(false, 2010)]
    [InlineData(true, 1305)]
    public async Task A_blade_warp_that_does_not_move_their_fails_after_its_longer_wait(bool quick, int waitedMs)
    {
        var clock = new FakeClock();
        var (warp, _, _, log) = BladeWarp(clock: clock);
        Assert.False(await warp.CastToAsync(new Point(120, 100), quick: quick));
        Assert.StartsWith("No Blade Warp: cast at", log.Lines[^1], StringComparison.Ordinal);
        // (The blade flies before the character warps: 2 s, or 1.3 s travelling, 15 ms at a time.)
        Assert.Equal(TimeSpan.FromMilliseconds(waitedMs), clock.Time.GetUtcNow() - FakeClockStart);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_blade_warp_is_waited_for_until_its_blade_has_landed(bool lands)
    {
        // (Run4167 12:35:02: called failed 0.15 s after the cast, with the blade 17 off still flying; the next hop went back from where it landed.)
        var clock = new FakeClock();
        var legacy = new MoveWorld { BladeFlight = (_, distance) => TimeSpan.FromSeconds(distance / 42) };
        var input = new Input();
        var log = new ListLogger<BladeWarpMobility>();
        var warp = legacy.BladeWarp(new Caster(), input, Reads.Reader(legacy), clock, logger: log);
        DateTimeOffset? clicked = null;
        input.OnRightClick = () => clicked ??= clock.Time.GetUtcNow();
        legacy.ModeNow = () =>
        {
            var since = clicked is { } at ? clock.Time.GetUtcNow() - at : TimeSpan.Zero;
            if (lands && since >= TimeSpan.FromMilliseconds(400 + 400))
                legacy.At = new Point(117, 100);
            return clicked is not null && since < TimeSpan.FromMilliseconds(400) ? 10u : 1u;
        };
        Assert.Equal(lands, await warp.CastToAsync(new Point(117, 100), quick: true));
        Assert.Single(input.Clicks);
        Assert.InRange(clock.Time.GetUtcNow() - clicked!.Value, TimeSpan.FromMilliseconds(800), TimeSpan.FromMilliseconds(1050));
        Assert.StartsWith(lands ? "Blade Warp went" : "No Blade Warp: cast at", log.Lines[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_teleport_the_blinks_are_blade_warps_and_the_keys_bound_have_it()
    {
        var (warp, legacy, input, _) = BladeWarp();
        var clock = new FakeClock();
        var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(ForceMoveKey, 0), default) };
        var walk = legacy.Walk(input, () => keys, Reads.Reader(legacy), clock, new ActivityReporter(clock.Time));
        var movement = legacy.Movement([warp, walk]);
        Assert.True(movement.Can(MobilityKind.Blink));
        Assert.Equal([SkillId.BladeWarp], movement.RequiredSkills);
        input.OnRightClick = () => legacy.At = new Point(118, 100);
        Assert.Equal(MobilityKind.Blink, await movement.MoveAsync(new MoveRequest(new Point(120, 100)) { Only = MobilityKind.Blink, Quick = true }));
        Assert.Single(input.Clicks);
    }

    private static (BladeWarpMobility Warp, MoveWorld Legacy, Input Input, ListLogger<BladeWarpMobility> Log) BladeWarp(
        Func<SkillId, bool>? weaponCasts = null, FakeClock? clock = null)
    {
        var legacy = new MoveWorld();
        var input = new Input();
        var log = new ListLogger<BladeWarpMobility>();
        var warp = legacy.BladeWarp(new Caster(), input, Reads.Reader(legacy), clock ?? new FakeClock(), weaponCasts, log);
        return (warp, legacy, input, log);
    }

    private static System.Collections.Frozen.FrozenDictionary<SkillId, SkillPoints> LeapPoints(int points) =>
        System.Collections.Frozen.FrozenDictionary.ToFrozenDictionary(new Dictionary<SkillId, SkillPoints> { [SkillId.Leap] = new((ushort)points, 0, 0) });

    private static (LeapMobility Leap, MoveWorld Legacy, Input Input) Leap()
    {
        var legacy = new MoveWorld { Skills = LeapPoints(1) };
        var input = new Input();
        return (legacy.Leap(new Caster(), input, new FakeClock()), legacy, input);
    }

    // ---- WalkMobility ----

    [Fact]
    public async Task A_straight_run_reaches_the_spot()
    {
        var (walk, legacy, input, clock, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(3);
        };
        Assert.True(await walk.MoveToAsync(new Point(110, 100), default));
        Assert.All(clock.Waits, w => Assert.Equal("MoveTo", w));
        Assert.Contains("drink", legacy.Calls);
    }

    // (Slayers behind a rampart, the way to them through its gate: 7.5 s of five runs against the stones, run3973 01:34:57, 24 December 2026.)
    [Fact]
    public async Task A_straight_run_to_a_spot_round_a_corner_goes_round_it()
    {
        var (walk, legacy, input, _, _) = Walk();
        // A wall across their way at column 102, open from row 103 on.
        var cells = new ushort[200 * 200];
        for (var y = 90; y < 103; y++)
            cells[y * 200 + 102] = CollisionMap.BlockPlayer;
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        input.OnKey = key =>
        {
            var before = legacy.At;
            if (key == ForceMoveKey)
                legacy.StepTowardAim(1);
            if (!legacy.Grid.IsWalkable(legacy.At))
                legacy.At = before;
        };
        Assert.True(await walk.MoveToAsync(new Point(106, 100), default));
        Assert.True(legacy.At.X > 102);
    }

    // (Every step of three subtiles or less was no step: a Hammerdin beside Diablo, one step off their hammers' way, run3963 23:49:48.)
    [Fact]
    public async Task A_short_straight_step_to_a_chosen_spot_is_taken_to_the_spot_itself()
    {
        var (walk, legacy, input, _, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(1);
        };
        var spot = new Point(legacy.At.X + 2, legacy.At.Y);
        Assert.True(await walk.MoveToAsync(new MoveContext(legacy.Player(), Straight: true), spot));
        Assert.True(legacy.At.DistanceTo(spot) <= 1);
    }

    // (Behind a wall, and three steps short of it, in the line of those it was to hide them from; run4694 16:27:32, 2 January 2027.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_straight_run_ends_on_the_very_spot_where_that_is_asked_and_near_it_else(bool onTheSpot)
    {
        var (walk, legacy, input, _, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(1);
        };
        var spot = new Point(legacy.At.X + 7, legacy.At.Y);
        Assert.True(await walk.MoveToAsync(new MoveContext(legacy.Player(), Straight: true) { OnTheSpot = onTheSpot }, spot));
        Assert.InRange(legacy.At.DistanceTo(spot), onTheSpot ? 0 : 2, onTheSpot ? 1.9 : 3);
    }

    // (A throw ends the walk where they are: seven of twelve steps onto the hammers' way ended 1 to 1.4 off it; run4695 16:50:03-16:53:44, 2 January 2027.)
    [Theory]
    [InlineData(3)]
    [InlineData(7)]
    public async Task A_step_to_the_very_spot_is_over_only_once_the_character_is_on_it(int off)
    {
        var (walk, legacy, input, clock, _) = Walk();
        var spot = new Point(legacy.At.X + off, legacy.At.Y);
        var moved = clock.Time.GetUtcNow();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.Mode = 3;
        };
        // (They walk on by themselves once the key is pressed, a subtile each tenth of a second, and stand on the spot.)
        legacy.ModeNow = () =>
        {
            if (legacy.Mode == 3 && clock.Time.GetUtcNow() - moved >= TimeSpan.FromMilliseconds(100))
            {
                moved = clock.Time.GetUtcNow();
                legacy.At = new Point(Math.Min(legacy.At.X + 1, spot.X), legacy.At.Y);
                legacy.Mode = legacy.At == spot ? 1u : 3u;
            }

            return legacy.Mode ?? 1u;
        };
        Assert.True(await walk.MoveToAsync(new MoveContext(legacy.Player(), Straight: true) { OnTheSpot = true }, spot));
        Assert.Equal(spot, legacy.At);
    }

    // (A step of two ran them four to six, straight past the spot; run4698 17:09:51, 2 January 2027.)
    [Fact]
    public async Task A_step_that_runs_past_its_spot_is_over_as_soon_as_it_goes_away_from_it()
    {
        var (walk, legacy, input, clock, _) = Walk();
        var start = legacy.At;
        var moved = clock.Time.GetUtcNow();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.Mode = 3;
        };
        // (They pass a subtile beside it, and run on.)
        legacy.ModeNow = () =>
        {
            if (legacy.Mode == 3 && clock.Time.GetUtcNow() - moved >= TimeSpan.FromMilliseconds(100))
            {
                moved = clock.Time.GetUtcNow();
                legacy.At = new Point(legacy.At.X + 1, legacy.At.Y);
            }

            return legacy.Mode ?? 1u;
        };
        var spot = new Point(start.X + 2, start.Y + 1);
        Assert.True(await walk.MoveToAsync(new MoveContext(legacy.Player(), Straight: true) { OnTheSpot = true }, spot));
        Assert.InRange(legacy.At.DistanceTo(spot), 0, 1.5);
    }

    // (The whole 0.6 s of a step went by in one throw, and the next 16 flew from the same spot; run4176 14:43:50, 26 December 2026.)
    // (An Arctic Blast blows for 35 frames at one press; run4410 07:26:44, 29 December 2026.)
    [Theory]
    [InlineData(700, 11u)]
    [InlineData(1500, 18u)]
    public async Task A_step_asked_in_the_middle_of_a_throw_or_a_blast_is_taken_once_it_ends(int lasts, uint mode)
    {
        var (walk, legacy, input, clock, _) = Walk();
        var start = clock.Time.GetUtcNow();
        bool Throwing() => clock.Time.GetUtcNow() - start < TimeSpan.FromMilliseconds(lasts);
        legacy.ModeNow = () => Throwing() ? mode : 1u;
        input.OnKey = key =>
        {
            if (key == ForceMoveKey && !Throwing())
                legacy.StepTowardAim(1);
        };
        var spot = new Point(legacy.At.X + 2, legacy.At.Y);
        Assert.True(await walk.MoveToAsync(new MoveContext(legacy.Player(), Straight: true), spot));
        Assert.True(legacy.At.DistanceTo(spot) <= 1);
    }

    // (Pressed again as they ran, each aim that much further on: one step off the spot, six past it, run3966 00:13:34, 24 December 2026.)
    [Fact]
    public async Task A_short_step_is_not_pressed_again_while_they_still_run()
    {
        var (walk, legacy, input, _, _) = Walk();
        var presses = 0;
        input.OnKey = key =>
        {
            if (key != ForceMoveKey)
                return;
            presses++;
            legacy.Mode = 3;
        };
        await walk.MoveToAsync(new MoveContext(legacy.Player(), Straight: true), new Point(legacy.At.X + 3, legacy.At.Y));
        Assert.Equal(1, presses);
    }

    // ---- Stage 61: the moves are asynchronous, their token passed down to the waits ----

    [Fact]
    public async Task A_straight_run_ends_at_its_first_wait_when_its_token_is_cancelled()
    {
        var (walk, _, input, clock, _) = Walk();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => walk.MoveToAsync(new Point(110, 100), cancelled.Token));
        // (One press, then the wait that took the token: nothing pressed after it.)
        Assert.Equal("MoveTo", Assert.Single(clock.Waits));
        Assert.Single(input.Keys);
    }

    [Fact]
    public async Task A_step_along_a_path_ends_at_its_first_wait_when_its_token_is_cancelled()
    {
        var (walk, _, _, clock, _) = Walk();
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        var path = Enumerable.Range(0, 30).Select(i => new Point(100 + i, 100)).ToList();
        await Assert.ThrowsAsync<OperationCanceledException>(() => walk.FollowPathAsync(path, 10, cancellationToken: cancelled.Token));
        Assert.Equal("FollowPath", Assert.Single(clock.Waits));
    }

    [Fact]
    public async Task A_teleport_ends_at_its_first_wait_when_its_token_is_cancelled()
    {
        var clock = new FakeClock();
        var (teleport, _, _, _) = Teleport(clock: clock);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => teleport.TeleportToAsync(new Point(110, 100), cancellationToken: cancelled.Token));
        Assert.Equal("TeleportTo", Assert.Single(clock.Waits));
    }

    [Fact]
    public async Task The_moves_hand_their_token_to_the_mobility_that_moves_them()
    {
        var (movement, _, walk) = Movement(teleportUsable: false);
        using var source = new CancellationTokenSource();
        Assert.True(await movement.MoveToAsync(new Point(130, 100), source.Token));
        Assert.Equal(source.Token, walk.LastToken);
        using var escape = new CancellationTokenSource();
        Assert.True(await movement.EscapeAsync(new Point(130, 100), escape.Token));
        Assert.Equal(escape.Token, walk.LastToken);
        using var move = new CancellationTokenSource();
        Assert.Equal(MobilityKind.Walk, await movement.MoveAsync(new MoveRequest(new Point(130, 100)), move.Token));
        Assert.Equal(move.Token, walk.LastToken);
    }

    [Fact]
    public async Task A_straight_run_against_an_urn_goes_on_once_it_is_out_of_the_way()
    {
        var world = new MoveWorld();
        var input = new Input();
        var clock = new FakeClock();
        var urns = 1;
        var walk = new WalkMobility(world.Heart, world, world, world.Monsters, world.Walkers, world.Upkeep, world.Arrival, world, world.Panels, input,
            () => new KeyBindings { ForceMove = new KeyBinding(new Key(ForceMoveKey, 0), default) }, Reads.Reader(world), clock, new ActivityReporter(clock.Time))
        {
            ClearTheWay = (way, _, _) =>
            {
                Assert.Equal(new Point(110, 100), way.Last());
                return Task.FromResult(urns-- > 0);
            },
        };
        input.OnKey = _ =>
        {
            if (urns <= 0)
                world.StepTowardAim(3);
        };
        Assert.True(await walk.MoveToAsync(new Point(110, 100), default));
        Assert.Equal(0, urns);
    }

    [Fact]
    public async Task A_straight_run_throws_back_who_stands_in_its_way_and_goes_on()
    {
        var world = new MoveWorld();
        static Monster At(uint id, int x, int y) => new()
        {
            Id = new UnitId(id), Class = MonsterId.SoulKiller, Position = new Point(x, y), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        };
        world.More.AddRange([At(71, 98, 100), At(72, 102, 100), At(73, 100, 103)]);
        var input = new Input();
        var clock = new FakeClock();
        List<uint> thrown = [];
        var walk = new WalkMobility(world.Heart, world, world, world.Monsters, world.Walkers, world.Upkeep, world.Arrival, world, world.Panels, input,
            () => new KeyBindings { ForceMove = new KeyBinding(new Key(ForceMoveKey, 0), default) }, Reads.Reader(world), clock, new ActivityReporter(clock.Time))
        {
            ThrowBack = (who, _) =>
            {
                thrown.Add(who.Id.Value);
                return Task.FromResult(true);
            },
        };
        input.OnKey = _ =>
        {
            if (thrown.Count > 0)
                world.StepTowardAim(3);
        };
        Assert.True(await walk.MoveToAsync(new Point(110, 100), default));
        Assert.Equal([72u], thrown); // (Not the one behind, nor the one beside the way.)
    }

    [Fact]
    public async Task A_straight_run_that_does_not_move_gives_up_after_0_4_seconds()
    {
        var (walk, _, input, clock, _) = Walk();
        Assert.False(await walk.MoveToAsync(new Point(110, 100), default));
        Assert.Equal(4, input.Keys.Count);
        Assert.Equal(TimeSpan.FromMilliseconds(480), clock.Time.GetUtcNow() - FakeClockStart);
    }

    [Fact]
    public async Task Following_a_path_to_its_end_shows_it_as_the_route()
    {
        var (walk, legacy, input, clock, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(3);
        };
        var path = Enumerable.Range(0, 21).Select(i => new Point(100 + i, 100)).ToList();
        Assert.True(await walk.FollowPathAsync(path, 30));
        Assert.Same(path, walk.Route);
        Assert.Equal(FakeClockStart.UtcDateTime, walk.RouteAt);
        Assert.Contains("first move walking", legacy.Calls);
        Assert.All(clock.Waits, w => Assert.Equal("FollowPath", w));
    }

    [Fact]
    public async Task The_step_before_a_bend_ends_with_a_move_on_to_the_bend_so_that_they_run_on_while_the_path_is_looked_for()
    {
        var (walk, legacy, input, _, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(3);
        };
        for (var x = 100; x <= 110; x++)
        {
            for (var y = 103; y <= 120; y++)
                legacy.Grid.Block(new Point(x, y), radius: 0);
        }

        var path = Enumerable.Range(100, 14).Select(x => new Point(x, 100)).Concat(Enumerable.Range(101, 19).Select(y => new Point(113, y))).ToList();
        Assert.True(await walk.FollowPathAsync(path, 10));
        // (The point a whole step on is behind the wall, seen from here.)
        Assert.Equal(113, legacy.Aimed.X);
    }

    [Fact]
    public async Task While_the_next_way_is_worked_out_the_character_runs_on_along_the_one_walked()
    {
        var (walk, legacy, input, clock, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(3);
        };
        var path = Enumerable.Range(0, 41).Select(i => new Point(100 + i, 100)).ToList();
        Assert.True(await walk.FollowPathAsync(path, 10));
        var (pressed, from) = (input.Keys.Count, legacy.At.X);
        walk.RunOn(path[^1]);
        Assert.Equal(pressed, input.Keys.Count); // (Just pressed.)
        for (var i = 0; i < 3; i++)
        {
            clock.Fake.Advance(TimeSpan.FromMilliseconds(120));
            walk.RunOn(path[^1]);
        }

        Assert.Equal(pressed + 3, input.Keys.Count);
        Assert.True(legacy.At.X > from);
    }

    [Theory]
    [InlineData(true, 20)] // another way walked since, as on a retreat
    [InlineData(false, 0)] // off it
    [InlineData(false, 39)] // at its end
    public async Task The_character_runs_on_along_no_way_but_the_one_they_are_on(bool another, int at)
    {
        var (walk, legacy, input, clock, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(3);
        };
        var path = Enumerable.Range(0, 41).Select(i => new Point(100 + i, 100)).ToList();
        Assert.True(await walk.FollowPathAsync(path, 10));
        if (another)
            walk.ShowRoute([.. path.AsEnumerable().Reverse()]);
        legacy.At = at == 0 ? new Point(110, 110) : path[at];
        var pressed = input.Keys.Count;
        clock.Fake.Advance(TimeSpan.FromMilliseconds(200));
        walk.RunOn(path[^1]);
        Assert.Equal(pressed, input.Keys.Count);
    }

    // (Catacombs Level 2, run3671: the step's goal 3.6 off round a corner counted as reached before a move, and the walk
    // looked again from the same spot for five minutes, never waiting.)
    [Fact]
    public async Task A_step_whose_goal_is_already_near_them_walks_on_to_a_farther_one()
    {
        var (walk, legacy, input, clock, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(3);
        };
        var path = Enumerable.Range(0, 21).Select(i => new Point(100 + i, 100)).ToList();
        Assert.True(await walk.FollowPathAsync(path, 3));
        Assert.True(legacy.At.X > 100);
        Assert.NotEmpty(clock.Waits);
    }

    [Fact]
    public async Task A_fight_in_range_ends_the_step_once_the_character_moved()
    {
        var (walk, legacy, input, _, _) = Walk();
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
                legacy.StepTowardAim(2);
        };
        var path = Enumerable.Range(0, 41).Select(i => new Point(100 + i, 100)).ToList();
        var asked = 0;
        Assert.True(await walk.FollowPathAsync(path, 40, () => ++asked > 0));
        Assert.True(legacy.At.X is >= 102 and < 140);
    }

    [Fact]
    public async Task A_stalled_step_logs_why_and_presses_space()
    {
        var (walk, legacy, input, _, log) = Walk();
        var path = Enumerable.Range(0, 21).Select(i => new Point(100 + i, 100)).ToList();
        Assert.False(await walk.FollowPathAsync(path, 20));
        Assert.Equal(0x20, input.Keys[^1]);
        Assert.StartsWith("Walk stalled at", log.Lines[^2], StringComparison.Ordinal);
        Assert.Contains("monsters within 5: Zombie 7 mode 1 at 2,-1,", log.Lines[^2], StringComparison.Ordinal);
        Assert.Equal("Walk stalled: the input watched.", log.Lines[^1]);
        Assert.Contains("watch input", legacy.Calls);
    }

    // (Run3871: one subtile on and then something in the way, the move key was pressed for the rest of the 2.5 s.)
    [Fact]
    public async Task A_walk_blocked_on_its_way_ends_as_soon_as_one_blocked_at_its_start()
    {
        foreach (var straight in new[] { false, true })
        {
            var (walk, legacy, input, clock, _) = Walk();
            var steps = 0;
            input.OnKey = key =>
            {
                if (key == ForceMoveKey && steps++ < 1)
                    legacy.StepTowardAim(1);
            };
            var path = Enumerable.Range(0, 21).Select(i => new Point(100 + i, 100)).ToList();
            var began = clock.Time.GetUtcNow();
            Assert.False(straight ? await walk.MoveToAsync(new Point(120, 100), CancellationToken.None) : await walk.FollowPathAsync(path, 20));
            Assert.InRange((clock.Time.GetUtcNow() - began).TotalMilliseconds, 400, 900);
        }
    }

    [Fact]
    public async Task Hit_on_the_way_is_noted_for_the_walk()
    {
        var (walk, legacy, input, clock, _) = Walk();
        // (Stage 69, step 8: the hit is noted on the walker the walk walks through, as the seam's NoteHitWhileWalking did.)
        var reader = Reads.Reader(legacy);
        // (Stage 69, step 12: the navigation's seam is retired; the doors' object click, never asked here.)
        var navigation = new Lazy<D2Dotnet.Automation.Interaction.IObjectUse>(() => throw new InvalidOperationException("No door here."));
        // (Stage 69, step 11: the walk's seam is retired; the errands the walk asks, nothing of them looked at here.)
        var errands = new D2Dotnet.Automation.Tests.Navigation.WalkErrands();
        legacy.Walker = new D2Dotnet.Automation.Navigation.Walker(legacy.Heart, legacy.Monsters, legacy.Panels, reader, clock,
            new ActivityReporter(clock.Time), legacy.Planner(new Window(), clock), legacy.Teleport(new Caster(), input, reader, clock), walk,
            new D2Dotnet.Automation.Navigation.InterjectionRunner([]),
            new D2Dotnet.Automation.Navigation.DoorService(legacy.Heart, legacy, RecordingBus.Over(navigation), reader, clock), new D2Dotnet.Automation.Navigation.StuckChain([]),
            errands.Roles(legacy, () => legacy.Walker!, clock));
        legacy.Enemy = true;
        input.OnKey = key =>
        {
            if (key == ForceMoveKey)
            {
                legacy.Life = 80;
                legacy.StepTowardAim(3);
            }
        };
        var path = Enumerable.Range(0, 21).Select(i => new Point(100 + i, 100)).ToList();
        Assert.True(await walk.FollowPathAsync(path, 20));
        Assert.True(legacy.Walker.HitWhileWalking);
    }

    // ---- DefaultMovement ----

    [Fact]
    public async Task Already_there_nothing_moves()
    {
        var (movement, teleport, walk) = Movement(teleportUsable: true);
        Assert.True(await movement.MoveToAsync(new Point(102, 101)));
        Assert.Empty(teleport.Moves);
        Assert.Empty(walk.Moves);
    }

    [Fact]
    public async Task A_teleport_when_one_can_be_cast_else_a_walk()
    {
        var (movement, teleport, walk) = Movement(teleportUsable: true);
        Assert.True(await movement.MoveToAsync(new Point(130, 100)));
        Assert.Equal(["130,100 False"], teleport.Moves);
        Assert.Empty(walk.Moves);

        (movement, teleport, walk) = Movement(teleportUsable: false);
        Assert.True(await movement.MoveToAsync(new Point(130, 100)));
        Assert.Empty(teleport.Moves);
        Assert.Equal(["130,100 False"], walk.Moves);
    }

    [Fact]
    public async Task A_teleport_that_does_not_move_them_is_walked()
    {
        var (movement, teleport, walk) = Movement(teleportUsable: true, teleportMoves: false);
        Assert.True(await movement.MoveToAsync(new Point(130, 100)));
        Assert.Single(teleport.Moves);
        Assert.Single(walk.Moves);
    }

    [Fact]
    public async Task An_escape_is_fleeing()
    {
        var (movement, teleport, _) = Movement(teleportUsable: true);
        Assert.True(await movement.EscapeAsync(new Point(110, 100)));
        Assert.Equal(["110,100 True"], teleport.Moves);
    }

    [Fact]
    public void Can_tells_the_usable_kinds()
    {
        var (movement, _, _) = Movement(teleportUsable: true);
        Assert.True(movement.Can(MobilityKind.Blink));
        Assert.True(movement.Can(MobilityKind.Walk));
        Assert.False(movement.Can(MobilityKind.Dash));
        (movement, _, _) = Movement(teleportUsable: false);
        Assert.False(movement.Can(MobilityKind.Blink));
    }

    [Fact]
    public void The_mobilities_say_what_they_are()
    {
        var (teleport, _, _, _) = Teleport();
        var (walk, _, _, _, _) = Walk();
        Assert.Equal((MobilityKind.Blink, true), (teleport.Kind, teleport.CanCrossHiddenWalls));
        Assert.Equal(new[] { SkillId.Teleport }, teleport.RequiredSkills);
        Assert.Equal((MobilityKind.Walk, false), (walk.Kind, walk.CanCrossHiddenWalls));
        Assert.Empty(walk.RequiredSkills);
        var context = new MoveContext(FakeGame.Alive(AreaId.BloodMoor));
        Assert.True(teleport.Score(context, default) > walk.Score(context, default));
        Assert.True(walk.CanUse(context with { Player = FakeGame.Alive(AreaId.RogueEncampment) }));
    }

    // ---- DefaultMovement.Move (stage 29: the fight's shapes of "teleport, else walk") ----

    [Fact]
    public async Task Move_says_which_kind_moved_them()
    {
        var (movement, _, _) = Movement(teleportUsable: true);
        Assert.Equal(MobilityKind.Blink, await movement.MoveAsync(new MoveRequest(new Point(130, 100))));
        (movement, _, _) = Movement(teleportUsable: false);
        Assert.Equal(MobilityKind.Walk, await movement.MoveAsync(new MoveRequest(new Point(130, 100))));
        (movement, _, _) = Movement(teleportUsable: false, walkMoves: false);
        Assert.Null(await movement.MoveAsync(new MoveRequest(new Point(130, 100))));
    }

    [Fact]
    public async Task Every_teleport_away_from_monsters_is_told_of_whoever_made_it()
    {
        // (run4030 22:06:31: hopped clear of ten, and to town in the same second for what they had struck before it.)
        var told = 0;
        DefaultMovement With(bool teleport) => new MoveWorld { Fled = () => told++ }
            .Movement([new Mobility(MobilityKind.Blink, 2, teleport, true), new Mobility(MobilityKind.Walk, 1, usable: true, moves: true)]);
        var to = new Point(130, 100);
        await With(teleport: true).MoveAsync(new MoveRequest(to));
        await With(teleport: false).MoveAsync(new MoveRequest(to) { Fleeing = true });
        Assert.Equal(0, told);
        await With(teleport: true).MoveAsync(new MoveRequest(to) { Fleeing = true });
        Assert.Equal(1, told);
    }

    [Fact]
    public async Task The_boss_kite_teleports_far_off_but_walks_to_the_near_spot()
    {
        // Bot.Fight's boss kite: TeleportTo(far, fleeing) else MoveTo(escape), the walk said before it goes.
        var (movement, teleport, walk) = Movement(teleportUsable: true, teleportMoves: false);
        var told = new List<MobilityKind>();
        var kind = await movement.MoveAsync(new MoveRequest(new Point(111, 100)) { CastTo = new Point(124, 100), Fleeing = true, Quick = false, Trying = m => told.Add(m.Kind) });
        Assert.Equal(MobilityKind.Walk, kind);
        Assert.Equal(["124,100 True"], teleport.Moves);
        Assert.Equal(["111,100 True"], walk.Moves);
        Assert.Equal([MobilityKind.Blink, MobilityKind.Walk], told);
        Assert.Equal((false, true), (teleport.Contexts[0].IsQuick, walk.Contexts[0].IsStraight));
    }

    [Fact]
    public async Task The_step_back_hops_only_when_asked_to_cast()
    {
        // Bot.Fight's step back from a pack: a hop for more than 4 steps, quick and not fleeing, else a straight run.
        var (movement, teleport, walk) = Movement(teleportUsable: true);
        Assert.Equal(MobilityKind.Walk, await movement.MoveAsync(new MoveRequest(new Point(104, 100)) { Quick = true, Straight = true, Cast = false }));
        Assert.Empty(teleport.Moves);
        Assert.Equal((false, true), (walk.Contexts[0].Fleeing, walk.Contexts[0].IsStraight));

        Assert.Equal(MobilityKind.Blink, await movement.MoveAsync(new MoveRequest(new Point(112, 100)) { CastTo = new Point(110, 100), Quick = true, Straight = true }));
        Assert.Equal(["110,100 False"], teleport.Moves);
        Assert.Equal((true, false), (teleport.Contexts[0].IsQuick, teleport.Contexts[0].Fleeing));
    }

    [Fact]
    public async Task On_foot_first_teleports_only_when_the_walk_did_not_get_them_there()
    {
        // Bot.Fight's way to a clear shot and round a wall: MoveTo, else (held behind a pillar) a teleport.
        var (movement, teleport, walk) = Movement(teleportUsable: true);
        Assert.Equal(MobilityKind.Walk, await movement.MoveAsync(new MoveRequest(new Point(108, 100)) { CastTo = new Point(115, 100), OnFootFirst = true, Quick = true, Straight = true }));
        Assert.Empty(teleport.Moves);

        walk.Moving = false;
        Assert.Equal(MobilityKind.Blink, await movement.MoveAsync(new MoveRequest(new Point(108, 100)) { CastTo = new Point(115, 100), OnFootFirst = true, Quick = true, Straight = true }));
        Assert.Equal(["115,100 False"], teleport.Moves);
        Assert.Equal(2, walk.Moves.Count);
    }

    // (Walked to within a step of a clear shot and teleported to it all the same; run4004 14:13:12, 24 December 2026.)
    [Fact]
    public async Task No_teleport_is_cast_at_the_ground_the_character_stands_on()
    {
        var (movement, teleport, walk) = Movement(teleportUsable: true);
        walk.Moving = false;
        Assert.Equal(MobilityKind.Walk, await movement.MoveAsync(new MoveRequest(new Point(101, 100)) { OnFootFirst = true, Quick = true, Straight = true }));
        Assert.Null(await movement.MoveAsync(new MoveRequest(new Point(100, 100)) { Only = MobilityKind.Blink }));
        Assert.Empty(teleport.Moves);
    }

    [Fact]
    public void The_move_context_takes_quick_and_straight_from_fleeing_unless_told()
    {
        var player = FakeGame.Alive(AreaId.BloodMoor);
        Assert.Equal((true, true), (new MoveContext(player, true).IsQuick, new MoveContext(player, true).IsStraight));
        Assert.Equal((false, false), (new MoveContext(player).IsQuick, new MoveContext(player).IsStraight));
        Assert.Equal((true, false), (new MoveContext(player, Quick: true).IsQuick, new MoveContext(player, Quick: true).IsStraight));
        Assert.False(new MoveContext(player, true, Quick: false).IsQuick);
    }

    [Fact]
    public void A_request_sends_a_walk_to_its_spot_and_a_cast_to_its_cast_spot()
    {
        var walk = new Mobility(MobilityKind.Walk, 1, true, true);
        var blink = new Mobility(MobilityKind.Blink, 2, true, true);
        var dash = new Mobility(MobilityKind.Dash, 2, true, true);
        var request = new MoveRequest(new Point(1, 1)) { CastTo = new Point(2, 2) };
        Assert.Equal((new Point(1, 1), new Point(2, 2), new Point(2, 2)), (request.TargetFor(walk), request.TargetFor(blink), request.TargetFor(dash)));
        Assert.Equal(new Point(1, 1), new MoveRequest(new Point(1, 1)).TargetFor(blink));
    }

    // ---- Fixture ----

    private static readonly DateTimeOffset FakeClockStart = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    // An open level of 200 by 200 subtiles (40 by 40 tiles) at the world's origin.
    // (The guides: Leap crosses rivers, ledges and obstacles, not what blocks sight. The user, 19 December 2026: "some
    // things can be jumped over but not walked on. For instance a crate.")
    [Theory]
    [InlineData(CollisionMap.BlockPlayer, true)] // water, the void: not walked on, leapt over
    [InlineData(CollisionMap.Object, true)] // a crate, a barrel
    [InlineData(CollisionMap.BlockPlayer | CollisionMap.BlockSight | CollisionMap.MissileBarrier, false)] // a wall
    [InlineData(CollisionMap.BlockPlayer | CollisionMap.MissileBarrier, false)] // a wall the game holds as 0x0005
    public void A_leap_goes_over_what_only_stops_walking_and_never_through_a_wall(ushort across, bool leapt)
    {
        var grid = Open();
        var (at, to) = (new Point(100, 100), new Point(110, 100));
        // The game's own collision of a room round them: a band across the way, from top to bottom.
        var room = new Rect(90, 0, 30, 200);
        var cells = new ushort[room.Width * room.Height];
        for (var y = 0; y < room.Height; y++)
            for (var x = 104 - room.X; x < 106 - room.X; x++)
                cells[y * room.Width + x] = across;
        grid.Overlay(room, cells);
        Assert.Null(grid.FindPath(at, to, null, 60));
        Assert.Equal(leapt, LeapMobility.Landing(grid, at, to, 12) == to);
    }

    private static MapGrid Open() => Walled(0, 0);

    // The same with a wall from column <paramref name="from"/> to <paramref name="to"/> (exclusive), top to bottom.
    private static MapGrid Walled(int from, int to, int gapFrom = int.MaxValue)
    {
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            for (var x = from; x < to && (y < gapFrom || y >= gapFrom + 3); x++)
                cells[y * 200 + x] = CollisionMap.BlockPlayer;
        return new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
    }

    private static (TeleportPlanner Planner, MoveWorld Legacy, FakeClock Clock, ListLogger<TeleportPlanner> Log) Planner()
    {
        var legacy = new MoveWorld();
        var clock = new FakeClock();
        var log = new ListLogger<TeleportPlanner>();
        return (legacy.Planner(new Window(), clock, log), legacy, clock, log);
    }

    // ---- Stage 41: the Teleport branches as capability questions ----

    [Fact]
    public void With_teleport_a_blink_can_go_out_of_town_and_is_had_in_town_too()
    {
        var (movement, legacy, _) = Mover(teleport: true);
        Assert.True(movement.Can(MobilityKind.Blink, new MoveContext(legacy.Player())));
        Assert.Equal(new[] { SkillId.Teleport }, movement.RequiredSkills);
        // In town nothing is cast, but the character has it (the moat's question, asked before the character leaves town).
        legacy.Area = AreaId.KurastDocks;
        Assert.False(movement.Can(MobilityKind.Blink, new MoveContext(legacy.Player())));
        Assert.True(movement.Has(MobilityKind.Blink));
        // Without the mana for a cast with the fight's kept: neither; fleeing, the fight's mana is spent too.
        legacy.Area = AreaId.BloodMoor;
        legacy.Mana = false;
        Assert.False(movement.Has(MobilityKind.Blink));
        Assert.False(movement.Can(MobilityKind.Blink, new MoveContext(legacy.Player())));
        Assert.True(movement.Can(MobilityKind.Blink, new MoveContext(legacy.Player(), Fleeing: true)));
    }

    [Fact]
    public async Task Without_teleport_no_blink_is_had_nor_bound_and_a_blink_only_move_does_nothing()
    {
        var (movement, legacy, input) = Mover(teleport: false);
        Assert.False(movement.Can(MobilityKind.Blink, new MoveContext(legacy.Player(), Fleeing: true)));
        Assert.False(movement.Has(MobilityKind.Blink));
        Assert.True(movement.Has(MobilityKind.Walk));
        Assert.Empty(movement.RequiredSkills);
        // (The curse's and Diablo's beam's hops: only a blink, no walk after it.)
        Assert.Null(await movement.MoveAsync(new MoveRequest(new Point(110, 100)) { Only = MobilityKind.Blink, Quick = true, Fleeing = true }));
        Assert.Empty(input.Clicks);
        Assert.Empty(input.Keys);
    }

    [Fact]
    public async Task A_character_without_teleport_walks_the_route_one_without_the_mana_for_it_walks()
    {
        // The same move, by a Sorceress whose Teleport cannot be paid for and by a character with no Teleport at all.
        var (withTeleport, noMana, noManaInput) = Mover(teleport: true);
        noMana.Mana = noMana.ManaFleeing = false;
        var (walkOnly, walker, walkerInput) = Mover(teleport: false);
        foreach (var (legacy, input) in new[] { (noMana, noManaInput), (walker, walkerInput) })
        {
            input.OnKey = key =>
            {
                if (key == ForceMoveKey)
                    legacy.StepTowardAim(3);
            };
        }

        var request = new MoveRequest(new Point(112, 100)) { CastTo = new Point(130, 100), Straight = true };
        Assert.Equal(MobilityKind.Walk, await withTeleport.MoveAsync(request));
        Assert.Equal(MobilityKind.Walk, await walkOnly.MoveAsync(request));
        Assert.Equal(noMana.At, walker.At);
        Assert.Equal(noManaInput.Keys, walkerInput.Keys);
        Assert.Equal(noMana.Aimed, walker.Aimed);
        Assert.Empty(noManaInput.Clicks);
    }

    [Fact]
    public void The_keys_bound_are_the_old_list_with_teleport_and_without_it_when_the_character_only_walks()
    {
        var (withTeleport, _, _) = Mover(teleport: true);
        var (walkOnly, _, _) = Mover(teleport: false);
        Assert.Equal(D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(CharacterClass.Sorceress),
            D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(CharacterClass.Sorceress, withTeleport.RequiredSkills));
        var walking = D2Dotnet.Automation.Combat.SkillTableAttack.SkillsToBind(CharacterClass.Sorceress, walkOnly.RequiredSkills);
        Assert.DoesNotContain(SkillId.Teleport, walking);
        Assert.Contains(SkillId.TomeOfTownPortal, walking);
    }

    // A movement over one legacy and one input: Teleport (when asked) and the walk, as the bot builds it.
    private static (DefaultMovement Movement, MoveWorld Legacy, Input Input) Mover(bool teleport)
    {
        var legacy = new MoveWorld();
        var input = new Input();
        var clock = new FakeClock();
        var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(ForceMoveKey, 0), default) };
        var walk = legacy.Walk(input, () => keys, Reads.Reader(legacy), clock, new ActivityReporter(clock.Time));
        IMobility[] mobilities = teleport
            ? [legacy.Teleport(new Caster(), input, Reads.Reader(legacy), clock), walk]
            : [walk];
        return (legacy.Movement(mobilities), legacy, input);
    }

    private static (TeleportMobility Teleport, MoveWorld Legacy, Input Input, ListLogger<TeleportMobility> Log) Teleport(Caster? caster = null,
        FakeClock? clock = null)
    {
        var legacy = new MoveWorld();
        var input = new Input();
        var log = new ListLogger<TeleportMobility>();
        var teleport = legacy.Teleport(caster ?? new Caster(), input, Reads.Reader(legacy), clock ?? new FakeClock(), log);
        return (teleport, legacy, input, log);
    }

    private static (WalkMobility Walk, MoveWorld Legacy, Input Input, FakeClock Clock, ListLogger<WalkMobility> Log) Walk()
    {
        var legacy = new MoveWorld();
        var input = new Input();
        var clock = new FakeClock();
        var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(ForceMoveKey, 0), default) };
        var log = new ListLogger<WalkMobility>();
        var walk = legacy.Walk(input, () => keys, Reads.Reader(legacy), clock, new ActivityReporter(clock.Time), log);
        return (walk, legacy, input, clock, log);
    }

    private static (DefaultMovement Movement, Mobility Teleport, Mobility Walk) Movement(bool teleportUsable, bool teleportMoves = true,
        bool walkMoves = true)
    {
        var legacy = new MoveWorld();
        var teleport = new Mobility(MobilityKind.Blink, 2, teleportUsable, teleportMoves);
        var walk = new Mobility(MobilityKind.Walk, 1, usable: true, moves: walkMoves);
        return (legacy.Movement([walk, teleport]), teleport, walk);
    }

    private sealed class Mobility(MobilityKind kind, double score, bool usable, bool moves) : IMobility
    {
        public List<string> Moves { get; } = [];

        public List<MoveContext> Contexts { get; } = [];

        public bool Moving { get; set; } = moves;

        public MobilityKind Kind => kind;

        public IReadOnlyList<SkillId> RequiredSkills => kind == MobilityKind.Blink ? [SkillId.Teleport] : [];

        public bool CanCrossHiddenWalls => kind == MobilityKind.Blink;

        public bool CanUse(MoveContext context) => usable;

        /// <summary>The character has it wherever the character stands (a town aside): as usable here.</summary>
        public bool Has(MainPlayer player) => usable;

        public double Score(MoveContext context, Point to) => score;

        /// <summary>The token the last move was given.</summary>
        public CancellationToken LastToken { get; private set; }

        public Task<bool> MoveToAsync(MoveContext context, Point to, CancellationToken cancellationToken = default)
        {
            LastToken = cancellationToken;
            return Task.FromResult(MoveTo(context, to));
        }

        public bool MoveTo(MoveContext context, Point to)
        {
            Moves.Add($"{to.X},{to.Y} {context.Fleeing}");
            Contexts.Add(context);
            return Moving;
        }
    }

    private sealed class Caster : ISkillCaster
    {
        public int? Key { get; init; } = 0x74;

        public RightSkillSelection Selection { get; init; } = RightSkillSelection.Selected;

        public int? KeyFor(SkillId skill) => Key;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(Selection);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(false);
    }

    private sealed class Window : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
    }

    internal sealed class Input : IGameInput
    {
        public List<int> Keys { get; } = [];

        public List<(int X, int Y)> Clicks { get; } = [];

        public Action<int>? OnKey { get; set; }

        public Action? OnRightClick { get; set; }

        private (int X, int Y) _aim;

        public void AimAt((int X, int Y) screen) => _aim = screen;

        public void LeftClick()
        {
        }

        public void RightClick()
        {
            Clicks.Add(_aim);
            OnRightClick?.Invoke();
        }

        public void ShiftLeftClick()
        {
        }

        public void RightClickStandingStill()
        {
        }

        public void PressKey(int virtualKey)
        {
            Keys.Add(virtualKey);
            OnKey?.Invoke(virtualKey);
        }

        public void ShiftPressKey(int virtualKey) => PressKey(virtualKey);

        public void TypeText(string text)
        {
        }

        public T Peek<T>((int X, int Y) screen, Func<T> read) => read();
    }

    // The reads the movement makes of the game: them, the hover, the panels and the objects.
    private sealed class Reads(MoveWorld legacy) : IGameReadSource
    {
        public static GameReader Reader(MoveWorld legacy) =>
            new(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = new Reads(legacy) };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => legacy.Player(),
            "Hover" => legacy.Hover,
            "Menus" => default(OpenMenus),
            "Objects" => (object)new List<GameObject>(),
            "Monsters" => new List<Monster> { new() { Id = new UnitId(7), Class = MonsterId.Zombie, Position = new Point(102, 99), Mode = 1 } },
            "IsInGame" or "PlayerInWorld" => true,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    private sealed class NoMemory : IProcessMemory
    {
        public uint ProcessId => 0;

        public nuint ModuleBaseAddress => 0;

        public uint ModuleSize => 0;

        public bool TryRead(nuint address, Span<byte> buffer) => throw new InvalidOperationException($"A read of the process at {address:X}.");

        public void Dispose()
        {
        }
    }
}

/// <summary>The lines logged, kept.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    public List<string> Lines { get; } = [];

    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Add(formatter(state, exception));
}
