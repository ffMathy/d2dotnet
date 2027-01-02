using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Movement;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Tests.Navigation;

/// <summary>
/// Stage 32 of the architecture's migration: the SampleBot's Travel loop as the <see cref="Traveler"/> and its
/// <see cref="ITravelLeg"/>s in the same precedence, the waypoints as the <see cref="WaypointTraveler"/> and what the
/// character has of them as the <see cref="WaypointRegistry"/>, each as the SampleBot had it.
/// </summary>
public sealed class TravelerTests
{
    // ---- The traveller's loop ----

    [Fact]
    public void The_legs_are_tried_in_Travel_s_precedence()
    {
        // (The order is each leg's constant: read without building their services.)
        Type[] precedence =
        [
            typeof(HeldUpLeg), typeof(CrossActLeg), typeof(ArcaneSanctuaryLeg), typeof(ActivatePassingWaypointLeg), typeof(TownPortalHomeLeg),
            typeof(PortalBackLeg), typeof(WaypointShortcutLeg), typeof(RouteLeg), typeof(RedPortalLeg), typeof(NoRoutePortalHomeLeg),
            typeof(WaypointHomeLeg), typeof(NewGameLeg),
        ];
        var legs = precedence.Reverse().Select(t => (ITravelLeg)RuntimeHelpers.GetUninitializedObject(t)).ToList();
        var traveler = new Traveler((new MoveWorld()).Heart, new FakeNavigation { Act = Act() }, legs);
        Assert.Equal(precedence, traveler.Legs.Select(l => l.GetType()).ToArray());
    }

    [Fact]
    public async Task GoTo_walks_with_the_fight_in_their_level_s_grid_as_a_traveller()
    {
        // (Stage 69, step 15: the SampleBot's Bot.GoToAsync, moved onto the Traveler: the walk under the travel flag.)
        var world = new MoveWorld();
        Traveler? traveler = null;
        var walk = new RecordingWalk(() => traveler!.Travelling);
        traveler = new Traveler(world.Heart, new FakeNavigation { Act = Act() }, [], new Lazy<IWalker>(walk), world);
        await traveler.GoToAsync(new Point(120, 130), 6);
        Assert.Equal([(world.Grid, new Point(120, 130), 6, true, true)], walk.Walks);
        Assert.False(traveler.Travelling);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            new Traveler(world.Heart, new FakeNavigation { Act = Act() }, []).GoToAsync(new Point(1, 1), 6));
    }

    [Fact]
    public async Task Each_hop_tries_the_legs_in_order_until_one_takes_them_on()
    {
        var movement = new MoveWorld { Area = AreaId.BloodMoor };
        var calls = new List<string>();
        var traveler = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [
            new Leg(20, s => { calls.Add($"second {s.Here} hop {s.Hop}"); movement.Area = s.Here == AreaId.BloodMoor ? AreaId.ColdPlains : AreaId.StonyField; return true; }),
            new Leg(10, s => { calls.Add($"first {s.Here}"); return false; }),
            new Leg(30, s => { calls.Add("never"); return true; }),
        ]);
        await traveler.TravelToAsync(AreaId.StonyField);
        Assert.Equal(["first BloodMoor", "second BloodMoor hop 1", "first ColdPlains", "second ColdPlains hop 2"], calls);
    }

    [Fact]
    public async Task A_leg_that_awaits_ends_the_hop_before_the_next_leg_is_tried_and_gets_the_journeys_token()
    {
        // (Stage 61: each leg awaited in turn; the first that takes them on ends the hop, as Any did.)
        var movement = new MoveWorld { Area = AreaId.BloodMoor };
        var calls = new List<string>();
        var tokens = new List<CancellationToken>();
        var traveler = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [
            new AwaitingLeg(10, async (s, token) =>
            {
                await Task.Yield();
                calls.Add($"first {s.Here}");
                tokens.Add(token);
                movement.Area = s.Area;
                return true;
            }),
            new Leg(20, _ => { calls.Add("never"); return true; }),
        ]);
        using var source = new CancellationTokenSource();
        await traveler.TravelToAsync(AreaId.ColdPlains, cancellationToken: source.Token);
        Assert.Equal(["first BloodMoor"], calls);
        Assert.Equal([source.Token], tokens);
        Assert.False(traveler.Travelling);
    }

    // (Passed at the way into the Frigid Highlands, and gone back to through the whole level nine minutes later: run4403 04:42-04:55, 29 December 2026.)
    [Theory]
    [InlineData(AreaId.ColdPlains, 40, 1)]
    [InlineData(AreaId.ColdPlains, 400, 0)] // (far off: on the way out)
    [InlineData(AreaId.StonyField, 40, 0)] // (this one has none)
    public async Task A_waypoint_near_the_way_into_the_level_gone_to_is_activated_on_arrival(AreaId to, int off, int activated)
    {
        var movement = new MoveWorld { Area = AreaId.BloodMoor };
        var act = Act();
        var spot = act[to].ToWorld(new Point(5, 5));
        var waypoints = new Lit();
        var traveler = new Traveler(movement.Heart, new FakeNavigation { Act = act },
            [new Leg(10, _ => { movement.Area = to; movement.At = new Point(spot.X + off, spot.Y); return true; })]) { Waypoints = waypoints };
        await traveler.TravelToAsync(to);
        Assert.Equal(activated, waypoints.Times);
        // (There already, no journey: nothing.)
        await traveler.TravelToAsync(to);
        Assert.Equal(activated, waypoints.Times);
    }

    private sealed class Lit : IWaypointActivation
    {
        public int Times { get; private set; }

        public Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default)
        {
            Times++;
            return Task.CompletedTask;
        }

        public Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task A_journey_where_the_character_stands_takes_no_hop()
    {
        var traveler = new Traveler((new MoveWorld { Area = AreaId.BloodMoor }).Heart, new FakeNavigation { Act = Act() },
            [new Leg(10, _ => throw new InvalidOperationException("A hop."))]);
        await traveler.TravelToAsync(AreaId.BloodMoor);
    }

    [Fact]
    public async Task A_hop_no_leg_takes_is_no_route()
    {
        var traveler = new Traveler((new MoveWorld { Area = AreaId.BloodMoor }).Heart, new FakeNavigation { Act = Act() },
            [new Leg(10, _ => false)]);
        var error = await Assert.ThrowsAsync<AutomationStoppedException>(() => traveler.TravelToAsync(AreaId.StonyField));
        Assert.Equal("No route from BloodMoor to StonyField.", error.Message);
    }

    [Fact]
    public async Task Forty_hops_at_most()
    {
        var hops = 0;
        var traveler = new Traveler((new MoveWorld { Area = AreaId.BloodMoor }).Heart, new FakeNavigation { Act = Act() },
            [new Leg(10, _ => ++hops > 0)]);
        var error = await Assert.ThrowsAsync<AutomationStoppedException>(() => traveler.TravelToAsync(AreaId.StonyField));
        Assert.Equal("Travelling to StonyField takes too many steps.", error.Message);
        Assert.Equal(Traveler.MaxHops, hops);
    }

    [Fact]
    public async Task Each_hop_knows_where_the_character_came_into_the_level_and_the_act_s_town()
    {
        var movement = new MoveWorld { Area = AreaId.BloodMoor, At = new Point(120, 130) };
        TravelState? seen = null;
        var traveler = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [new Leg(10, s =>
        {
            seen = s;
            movement.Area = AreaId.ColdPlains;
            return true;
        })]);
        await traveler.TravelToAsync(AreaId.ColdPlains, fight: false);
        Assert.NotNull(seen);
        Assert.Equal((AreaId.ColdPlains, false, AreaId.BloodMoor, new Point(120, 130), AreaId.RogueEncampment),
            (seen.Area, seen.Fight, seen.Here, seen.Entry, seen.Town));
    }

    [Fact]
    public async Task A_journey_is_a_task_of_the_panel_s_tree_and_one_inside_it_a_task_under_it()
    {
        // (The user, 17 December 2026: "a dynamic tree of tasks ... nested tasks in the UI".)
        var movement = new MoveWorld { Area = AreaId.ColdPlains };
        var reporter = new ActivityReporter();
        var seen = new List<string>();
        var traveler = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [new AsyncLeg(10, async s =>
        {
            seen.Add(string.Join(" > ", reporter.Reasons));
            if (s.Area == AreaId.CatacombsLevel1 && s.Here != s.Town)
            {
                await s.TravelFirstToAsync(s.Town);
                return true;
            }

            movement.Area = s.Area;
            return true;
        })]) { Reporter = reporter };

        await traveler.TravelToAsync(AreaId.CatacombsLevel1);

        Assert.Equal(["going to CatacombsLevel1", "going to CatacombsLevel1 > going to RogueEncampment", "going to CatacombsLevel1"], seen);
        Assert.Empty(reporter.Reasons);
    }

    [Fact]
    public async Task A_leg_can_go_somewhere_else_first_inside_the_journey()
    {
        var movement = new MoveWorld { Area = AreaId.ColdPlains };
        var calls = new List<string>();
        var traveler = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [new AsyncLeg(10, async s =>
        {
            calls.Add($"{s.Here} to {s.Area}");
            if (s.Area == AreaId.CatacombsLevel1 && s.Here != s.Town)
            {
                // (The journey inside the leg awaited, as every caller's is since stage 64.)
                await s.TravelFirstToAsync(s.Town);
                return true;
            }

            movement.Area = s.Area;
            return true;
        })]);
        await traveler.TravelToAsync(AreaId.CatacombsLevel1);
        Assert.Equal(["ColdPlains to CatacombsLevel1", "ColdPlains to RogueEncampment", "RogueEncampment to CatacombsLevel1"], calls);
    }

    [Fact]
    public async Task The_character_is_a_traveller_while_travelling_and_as_before_after()
    {
        var movement = new MoveWorld { Area = AreaId.BloodMoor };
        Traveler? traveler = null;
        var during = new List<bool>();
        traveler = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [new Leg(10, _ =>
        {
            during.Add(traveler!.Travelling);
            movement.Area = AreaId.ColdPlains;
            return true;
        })]);
        Assert.False(traveler.Travelling);
        await traveler.TravelToAsync(AreaId.ColdPlains);
        Assert.Equal([true], during);
        Assert.False(traveler.Travelling);

        using (traveler.AsTraveller())
        {
            using (traveler.AsTraveller())
                Assert.True(traveler.Travelling);
            Assert.True(traveler.Travelling);
        }

        Assert.False(traveler.Travelling);

        // (A journey that fails leaves them as the character was.)
        movement.Area = AreaId.BloodMoor;
        var failing = new Traveler(movement.Heart, new FakeNavigation { Act = Act() }, [new Leg(10, _ => false)]);
        await Assert.ThrowsAsync<AutomationStoppedException>(() => failing.TravelToAsync(AreaId.StonyField));
        Assert.False(failing.Travelling);
    }

    // ---- The legs ----

    [Theory]
    [InlineData(AreaId.ColdPlains, 3, false, true)]
    [InlineData(AreaId.ColdPlains, 2, false, false)]
    [InlineData(AreaId.ColdPlains, 3, true, false)]
    public async Task Home_by_town_portal_from_more_than_a_level_away_keeping_three_scrolls(AreaId here, int scrolls, bool retreating, bool taken)
    {
        var f = new Fixture();
        f.Movement.Area = here;
        f.Navigation.Retreating = retreating;
        f.Portals.Scrolls = scrolls;
        var leg = new TownPortalHomeLeg(f.Navigation, f.Navigation, f.Portals, RecordingBus.Over(f.Portals), f.PortalLines);
        Assert.Equal(taken, await leg.TryTravelAsync(f.State(AreaId.RogueEncampment)));
        Assert.Equal(taken ? new[] { $"home: to town from {here} for {AreaId.RogueEncampment}: a portal is quicker than the walk" } : [], f.Portals.Calls);
        Assert.Equal(taken ? new[] { $"{here} -> RogueEncampment by town portal." } : [], f.PortalLines.Lines);
    }

    // (Home from Shenk through all of the Bloody Foothills on foot: run4402 04:25:20-04:26:30, 29 December 2026.)
    [Theory]
    [InlineData(20, 10, false)] // (near its gate the walk is as quick)
    [InlineData(20, 3, false)]
    [InlineData(200, 3, true)]
    [InlineData(200, 2, false)] // (the scrolls kept for flight)
    public async Task Home_from_the_level_beside_town_by_portal_where_its_gate_is_far(int off, int scrolls, bool taken)
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.BloodMoor;
        f.Portals.Scrolls = scrolls;
        var moor = f.Navigation.Act[AreaId.BloodMoor];
        var gate = moor.ToWorld(moor.Exits.First(e => e.Destination == AreaId.RogueEncampment).Position);
        var state = new TravelState(new Traveler(f.Movement.Heart, f.Navigation, []), AreaId.RogueEncampment, true, AreaId.BloodMoor, new Point(gate.X + off, gate.Y), 1);
        Assert.Equal(taken, await new TownPortalHomeLeg(f.Navigation, f.Navigation, f.Portals, RecordingBus.Over(f.Portals), f.PortalLines).TryTravelAsync(state));
    }

    [Fact]
    public async Task A_portal_home_that_does_not_open_falls_through_to_the_next_leg()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.StonyField;
        f.Portals.Home = false;
        Assert.False(await new TownPortalHomeLeg(f.Navigation, f.Navigation, f.Portals, RecordingBus.Over(f.Portals), f.PortalLines).TryTravelAsync(f.State(AreaId.RogueEncampment)));
        Assert.Equal(["StonyField -> RogueEncampment by town portal."], f.PortalLines.Lines);
    }

    // (From Khalim's Brain up three levels of the Flayer Dungeon on foot, the Flayer Jungle's waypoint theirs; run3865, 22 December 2026.)
    [Theory]
    [InlineData(AreaId.BloodMoor, AreaId.DarkWood, 10, false, true)]    // 4 levels on foot, none by the Dark Wood's waypoint
    [InlineData(AreaId.BloodMoor, AreaId.BlackMarsh, 3, false, true)]   // 5 levels, 1
    [InlineData(AreaId.BloodMoor, AreaId.BlackMarsh, 2, false, false)]  // the scrolls kept for flight
    [InlineData(AreaId.BloodMoor, AreaId.BlackMarsh, 10, true, false)]  // fleeing: not on to anywhere
    [InlineData(AreaId.StonyField, AreaId.BlackMarsh, 10, false, false)] // no two levels saved
    public async Task On_to_another_level_by_way_of_town_when_a_waypoint_saves_two_levels(AreaId here, AreaId to, int scrolls, bool retreating, bool taken)
    {
        var f = new Fixture();
        f.Movement.Area = here;
        f.Navigation.Retreating = retreating;
        f.Portals.Scrolls = scrolls;
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.DarkWood]);
        // The town they pass through is a visit: shopped and healed there.
        var inTown = new List<object>();
        var portals = RecordingBus.Over(f.Portals);
        var bus = RecordingBus.Of((command, token) =>
        {
            if (command is TakePortalHome home)
                return portals.InvokeAsync<bool>(home, token).GetAwaiter().GetResult();
            inTown.Add(command);
            return null;
        });
        var leg = new TownPortalHomeLeg(f.Navigation, f.Navigation, f.Portals, bus, f.PortalLines) { Waypoints = f.Waypoints };
        Assert.Equal(taken, await leg.TryTravelAsync(f.State(to)));
        Assert.Equal(taken ? [new VisitTown(Automation.Town.TownVisitProfile.Full), new HealInTown()] : [], inTown);
        Assert.Equal(taken, f.Portals.Calls.Any(c => c.StartsWith("home: on to", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task The_portal_back_is_asked_for_the_journey_s_end()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Portals.Back = true;
        Assert.True(await new PortalBackLeg(RecordingBus.Over(f.Portals)).TryTravelAsync(f.State(AreaId.StonyField)));
        Assert.Equal(["back towards StonyField"], f.Portals.Calls);
    }

    // (A tomb of the Canyon of the Magi: its spot 8 deep in the rock, its way in dropped out of the game's units by a fight on the way;
    // five tries in 0.1 s without a step, and the bot stopped: run3860 17:32:23, 22 December 2026.)
    [Golden.GoldenFact]
    public async Task A_way_in_not_loaded_whose_spot_lies_in_rock_is_walked_towards_until_the_game_has_loaded_it()
    {
        var f = new Fixture();
        var spot = new Point(20, 100);
        var cells = new ushort[200 * 200];
        for (var y = 0; y < 200; y++)
            for (var x = 0; x < 30; x++)
                cells[y * 200 + x] = CollisionMap.BlockPlayer;
        f.Movement.Grid = new MapGrid(new MapLevel { Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        var walks = new List<Point>();
        var bus = RecordingBus.Of(command =>
        {
            if (command is not WalkTo walk)
                return null;
            walks.Add(walk.Target);
            f.Movement.At = new Point(36, 100);
            if (f.World.Warps.Count == 0)
                f.World.Warps.Add(new LevelWarp(new UnitId(5), 40, new Point(31, 100)));
            return null;
        });
        f.Navigation.OnClick = _ =>
        {
            f.Movement.Area = AreaId.DenOfEvil;
            return true;
        };
        var warps = new WarpTraveler(f.Movement.Heart, f.Movement,
            new AroundClearer(f.Navigation, f.Movement.Heart, new Lazy<D2Dotnet.Automation.Survival.IFieldUpkeep>(f.Movement), f.Movement.Monsters, bus),
            f.Navigation, f.Navigation.Proof, bus, f.World.Reader, Golden.GoldenGame.Install!.Data, f.Transitions, new ActivityReporter(f.Clock.Time), []);

        await warps.EnterWarpAsync(spot, AreaId.DenOfEvil);

        Assert.Equal(spot, walks[0]);
        Assert.Equal(AreaId.DenOfEvil, f.Movement.Area);
    }

    // (The stairs in Travincal, the High Council about them: a journey without a fight had one at the way in all the same.)
    // (But a crowd round it is not run into: Pindleskin's nine, run4666 10:58:13, 2 January 2027.)
    [Golden.GoldenTheory]
    [InlineData(true, 0, true)]
    [InlineData(false, 0, false)]
    [InlineData(false, 5, false)]
    [InlineData(false, 9, true)]
    public async Task A_journey_without_a_fight_has_none_at_its_way_in_but_with_a_crowd_there(bool fight, int guards, bool fights)
    {
        var f = new Fixture();
        for (var i = 0; i < guards; i++)
            f.Movement.More.Add(new Monster { Id = new UnitId((uint)(500 + i)), Class = MonsterId.Zombie, Position = new Point(18 + i % 5, 100 + i / 5), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) });
        var warp = new Point(20, 100);
        var from = new MapLevel
        {
            Id = AreaId.BloodMoor, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]),
            Exits = [new LevelExit(AreaId.DenOfEvil, warp, ExitKind.Warp)],
        };
        f.Movement.Grid = new MapGrid(from);
        f.Movement.At = new Point(60, 100);
        f.World.Warps.Add(new LevelWarp(new UnitId(5), 40, warp));
        var walks = new List<WalkTo>();
        var bus = RecordingBus.Of(command =>
        {
            if (command is WalkTo walk)
            {
                walks.Add(walk);
                f.Movement.At = walk.Target;
            }

            return null;
        });
        f.Navigation.OnClick = _ =>
        {
            f.Movement.Area = AreaId.DenOfEvil;
            return true;
        };
        var warps = new WarpTraveler(f.Movement.Heart, f.Movement,
            new AroundClearer(f.Navigation, f.Movement.Heart, new Lazy<D2Dotnet.Automation.Survival.IFieldUpkeep>(f.Movement), f.Movement.Monsters, bus)
            {
                // (Out of reach behind walls: whatever is fought from here, they stand there still.)
                Engagement = new D2Dotnet.Automation.Combat.Engagement(new GuardedWayInTests.Judge(() => guards > 0 ? D2Dotnet.Automation.World.ThreatGrade.Deadly : D2Dotnet.Automation.World.ThreatGrade.Harmless),
                    f.Movement.Monsters, new D2Dotnet.Automation.Survival.FieldMode(), new WalkErrands()),
            },
            f.Navigation, f.Navigation.Proof, bus, f.World.Reader, Golden.GoldenGame.Install!.Data, f.Transitions, new ActivityReporter(f.Clock.Time), []);

        await warps.TakeAsync(new RouteStep(from, new MapLevel { Id = AreaId.DenOfEvil, Bounds = new Rect(100, 100, 40, 40) }, from.Exits), fight);

        Assert.NotEmpty(walks);
        Assert.All(walks, w => Assert.Equal(fights, w.Fight));
        Assert.Equal(AreaId.DenOfEvil, f.Movement.Area);
    }

    [Fact]
    public void A_seam_no_walk_crosses_is_noted_and_gone_round()
    {
        var f = new Fixture();
        var lines = new ListLogger<RouteLeg>();
        var (c, d) = (Level(AreaId.StonyField, 0, wallAtRight: true), Level(AreaId.UndergroundPassageLevel1, 10));
        var e = new MapLevel { Id = AreaId.DarkWood, Bounds = new Rect(40, 0, 10, 10), Exits = [new LevelExit(AreaId.UndergroundPassageLevel1, new Point(5, 5), ExitKind.Warp)] };
        c = With(c, new LevelExit(AreaId.UndergroundPassageLevel1, new Point(49, 25), ExitKind.Seam), new LevelExit(AreaId.DarkWood, new Point(10, 10), ExitKind.Warp));
        f.Navigation.Act = new GeneratedAct { Seed = 8, Levels = [c, d, e] };
        var leg = new RouteLeg(f.Navigation, f.Seams, f.Warps, f.Memory, f.Portals, RecordingBus.Over(f.Portals), lines);
        var route = leg.Route(AreaId.StonyField, AreaId.UndergroundPassageLevel1);
        Assert.Equal([AreaId.DarkWood, AreaId.UndergroundPassageLevel1], route!.Select(s => s.To.Id).ToList());
        Assert.Equal(["The map joins StonyField and UndergroundPassageLevel1, but no walkable way leads from one into the other: round it."], lines.Lines);
        Assert.Contains((8u, AreaId.StonyField, AreaId.UndergroundPassageLevel1), f.Memory.FailedSeams);

        // (Next time it is gone round at once, and only on this map.)
        lines.Lines.Clear();
        Assert.Equal(2, leg.Route(AreaId.StonyField, AreaId.UndergroundPassageLevel1)!.Count);
        Assert.Empty(lines.Lines);
        Assert.Equal([(AreaId.StonyField, AreaId.UndergroundPassageLevel1)], f.Memory.FailedSeamsOf(8));
        Assert.Empty(f.Memory.FailedSeamsOf(9));
    }

    // (To town and back by waypoint twenty times instead, until the journey's limit stopped the bot: River of Flame, run3877.)
    [Fact]
    public async Task The_only_way_failed_as_often_as_it_is_worth_is_stuck_until_a_new_game()
    {
        var f = new Fixture();
        var (c, d) = (Level(AreaId.StonyField, 0), Level(AreaId.UndergroundPassageLevel1, 10));
        c = With(c, new LevelExit(AreaId.UndergroundPassageLevel1, new Point(10, 10), ExitKind.Warp));
        f.Navigation.Act = new GeneratedAct { Seed = 8, Levels = [c, d, Level(AreaId.RogueEncampment, 40)] };
        f.Movement.Area = AreaId.StonyField;
        var leg = new RouteLeg(f.Navigation, f.Seams, f.Warps, f.Memory, f.Portals, RecordingBus.Over(f.Portals));
        var key = (8u, AreaId.StonyField, AreaId.UndergroundPassageLevel1);
        for (var i = 0; i < NavigationMemory.OnlyWayRetryLimit; i++)
        {
            f.Memory.FailedSeams.Add(key);
            Assert.NotNull(leg.Route(AreaId.StonyField, AreaId.UndergroundPassageLevel1));
        }

        f.Memory.FailedSeams.Add(key);
        Assert.Null(leg.Route(AreaId.StonyField, AreaId.UndergroundPassageLevel1));
        await Assert.ThrowsAsync<NavigationStuckException>(() => leg.TryTravelAsync(f.State(AreaId.UndergroundPassageLevel1)));
        f.Memory.ForgetGame();
        Assert.NotNull(leg.Route(AreaId.StonyField, AreaId.UndergroundPassageLevel1));
    }

    [Theory]
    [InlineData(AreaId.RogueEncampment, 1)]
    [InlineData(AreaId.StonyField, 0)]
    public async Task What_can_be_cast_in_town_is_cast_before_the_walk_out_of_it(AreaId from, int casts)
    {
        var f = new Fixture();
        var c = With(Level(from, 0), new LevelExit(AreaId.UndergroundPassageLevel1, new Point(10, 10), ExitKind.Warp));
        f.Navigation.Act = new GeneratedAct { Seed = 8, Levels = [c, Level(AreaId.UndergroundPassageLevel1, 10), .. from == AreaId.StonyField ? new[] { Level(AreaId.RogueEncampment, 40) } : []] };
        f.Movement.Area = from;
        var cast = 0;
        using var over = new CancellationTokenSource();
        var leg = new RouteLeg(f.Navigation, f.Seams, f.Warps, f.Memory, f.Portals, RecordingBus.Over(f.Portals))
        {
            Ready = _ =>
            {
                cast++;
                return Task.CompletedTask;
            },
        };
        await over.CancelAsync();
        await Record.ExceptionAsync(() => leg.TryTravelAsync(f.State(AreaId.UndergroundPassageLevel1), over.Token));
        Assert.Equal(casts, cast);
    }

    [Fact]
    public async Task No_route_is_left_to_the_fallbacks()
    {
        var f = new Fixture();
        var leg = new RouteLeg(f.Navigation, f.Seams, f.Warps, f.Memory, f.Portals, RecordingBus.Over(f.Portals));
        Assert.False(await leg.TryTravelAsync(f.State(AreaId.ArcaneSanctuary)));
    }

    [Fact]
    public async Task With_no_way_on_foot_the_red_portal_is_taken()
    {
        var f = new Fixture();
        var lines = new ListLogger<RedPortalLeg>();
        f.Movement.Area = AreaId.Tristram;
        var leg = new RedPortalLeg(f.Movement.Heart, RecordingBus.Over(f.Navigation.Objects), f.World.Reader, f.Transitions, lines);
        Assert.False(await leg.TryTravelAsync(f.State(AreaId.RogueEncampment)));

        f.World.Objects.Add(new GameObject { Id = new UnitId(9), Class = ObjectId.PermanentTownPortal, Position = new Point(110, 100) });
        f.Navigation.OnUseObject = (_, _) =>
        {
            f.Movement.Area = AreaId.StonyField;
            return true;
        };
        Assert.True(await leg.TryTravelAsync(f.State(AreaId.RogueEncampment)));
        Assert.Equal(["No way from Tristram to RogueEncampment on foot: taking the red portal."], lines.Lines);
        Assert.Equal(["use PermanentTownPortal"], f.Navigation.Calls);
        Assert.Equal([AreaId.StonyField], f.Transitions.Areas);
    }

    [Theory]
    [InlineData(AreaId.LostCity, AreaId.CanyonOfTheMagi, 1, true)]
    [InlineData(AreaId.LostCity, AreaId.CanyonOfTheMagi, 0, false)]
    [InlineData(AreaId.RogueEncampment, AreaId.CanyonOfTheMagi, 1, false)]
    [InlineData(AreaId.LostCity, AreaId.RogueEncampment, 1, false)]
    public async Task With_no_way_on_foot_a_portal_home_to_the_waypoints(AreaId here, AreaId area, int scrolls, bool taken)
    {
        var f = new Fixture();
        var lines = new ListLogger<NoRoutePortalHomeLeg>();
        f.Movement.Area = here;
        f.Portals.Scrolls = scrolls;
        Assert.Equal(taken, await new NoRoutePortalHomeLeg(f.Portals, RecordingBus.Over(f.Portals), lines).TryTravelAsync(f.State(area)));
        Assert.Equal(taken ? new[] { $"No way from {here} to {area} on foot: to town by town portal first." } : [], lines.Lines);
        Assert.Equal(taken ? new[] { $"home: no way on foot from {here} to {area}: a town portal to the waypoints" } : [], f.Portals.Calls);
    }

    [Fact]
    public async Task The_new_game_for_want_of_a_route_is_once_a_process_and_never_from_town()
    {
        var f = new Fixture();
        var budget = new NewGameFallbackBudget();
        // (The session is never reached here: in town, or the one new game already taken.)
        var leg = new NewGameLeg(budget, (GameSessionManager)RuntimeHelpers.GetUninitializedObject(typeof(GameSessionManager)));
        f.Movement.Area = AreaId.RogueEncampment;
        Assert.False(await leg.TryTravelAsync(f.State(AreaId.CanyonOfTheMagi)));
        Assert.False(budget.Used);
        Assert.True(budget.TryTake());
        f.Movement.Area = AreaId.LostCity;
        Assert.False(await leg.TryTravelAsync(f.State(AreaId.CanyonOfTheMagi)));
    }

    [Fact]
    public async Task The_waypoint_of_a_level_passed_never_ends_the_hop()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        Assert.False(await new ActivatePassingWaypointLeg(f.Waypoints).TryTravelAsync(f.State(AreaId.StonyField)));
        Assert.Empty(f.Navigation.Calls);
    }

    // ---- The waypoints ----

    [Fact]
    public void The_waypoint_taken_leaves_the_fewest_levels_to_walk()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.DarkWood]);
        Assert.Equal(new WaypointChoice(AreaId.DarkWood, 1, 5), f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
        Assert.Equal(new WaypointChoice(AreaId.ColdPlains, 1, 3), f.Waypoints.WaypointTowards(AreaId.StonyField));
    }

    [Fact]
    public void No_waypoint_that_saves_fewer_than_two_levels()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.DarkWood]);
        Assert.Null(f.Waypoints.WaypointTowards(AreaId.BloodMoor));
        // (Two levels saved from town is enough.)
        Assert.Equal(new WaypointChoice(AreaId.ColdPlains, 0, 2), f.Waypoints.WaypointTowards(AreaId.ColdPlains));
    }

    [Theory]
    [InlineData(500, true)] // (halfway to the marsh; run4445 17:13:41, 29 December 2026)
    [InlineData(900, false)] // (by the way in: the walk is as long)
    public void From_town_the_next_level_s_waypoint_is_taken_when_it_lies_nearer_the_way_on(int at, bool taken)
    {
        var f = new Fixture();
        PresetUnit Stone(int y) => new(PresetKind.Object, (int)ObjectId.Act1WildernessWaypoint, new Point(200, y));
        f.Navigation.Act = new GeneratedAct
        {
            Act = ActId.Act3, Seed = 7,
            Levels =
            [
                new MapLevel { Id = AreaId.KurastDocks, Bounds = new Rect(1000, 1000, 64, 40), Waypoints = [Stone(50)], Exits = [new LevelExit(AreaId.SpiderForest, new Point(200, 20), ExitKind.Seam)] },
                new MapLevel
                {
                    Id = AreaId.SpiderForest, Bounds = new Rect(1000, 808, 64, 192), Waypoints = [Stone(at)],
                    Exits = [new LevelExit(AreaId.KurastDocks, new Point(200, 940), ExitKind.Seam), new LevelExit(AreaId.GreatMarsh, new Point(200, 20), ExitKind.Seam)],
                },
                new MapLevel { Id = AreaId.GreatMarsh, Bounds = new Rect(1000, 616, 64, 192), Exits = [new LevelExit(AreaId.SpiderForest, new Point(200, 940), ExitKind.Seam)] },
            ],
        };
        f.Movement.Area = AreaId.KurastDocks;
        f.Registry.Areas.Add(AreaId.SpiderForest);
        Assert.Equal(taken ? new WaypointChoice(AreaId.SpiderForest, 1, 2) : null, f.Waypoints.WaypointTowards(AreaId.GreatMarsh));
        Assert.Null(f.Waypoints.WaypointTowards(AreaId.SpiderForest));
    }

    [Fact]
    public void A_waypoint_that_failed_is_not_taken_nor_one_that_leads_to_a_stuck_warp_while_another_leads_round_it()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.DarkWood]);
        f.Memory.FailedWaypoints.Add(AreaId.DarkWood);
        Assert.Equal(new WaypointChoice(AreaId.ColdPlains, 3, 5), f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
        f.Memory.FailedWaypoints.Clear();
        // (Every way leads through it: the shortest. The Durance's own waypoint, not Travincal's; run4370 19:04:37, 28 December 2026.)
        f.Memory.StuckWarps.Add((7, AreaId.DarkWood, AreaId.BlackMarsh));
        Assert.Equal(new WaypointChoice(AreaId.DarkWood, 1, 5), f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
    }

    [Theory]
    [InlineData(false, AreaId.BlackMarsh, 1)]
    [InlineData(true, AreaId.ColdPlains, 2)]
    public void Past_a_stuck_warp_the_waypoint_on_its_other_side_is_taken(bool stuck, AreaId from, int left)
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.BlackMarsh]);
        if (stuck)
            f.Memory.StuckWarps.Add((7, AreaId.BlackMarsh, AreaId.DarkWood));
        Assert.Equal(new WaypointChoice(from, left, 4), f.Waypoints.WaypointTowards(AreaId.DarkWood));
    }

    // (Home from the Maggot Lair's lane and by the Far Oasis's waypoint to the same lane, all to do again; run4428 12:50:56-12:51:29, 29 December 2026.)
    [Theory]
    [InlineData(AreaId.ColdPlains, true)]
    [InlineData(AreaId.BlackMarsh, false)]
    [InlineData(null, true)]
    public void A_waypoint_that_leads_to_the_same_way_again_is_told(AreaId? waypoint, bool again)
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.DarkWood;
        if (waypoint is { } has)
            f.Registry.Areas.Add(has);
        Assert.Equal(again, f.Waypoints.LeadsBackTo(AreaId.DarkWood, AreaId.BlackMarsh, AreaId.BlackMarsh));
    }

    [Fact]
    public void Out_of_town_only_a_waypoint_close_enough_for_what_it_saves()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.ColdPlains;
        f.Registry.Areas.Add(AreaId.DarkWood);
        // (The Cold Plains' waypoint is at 65,5, its way into the Stony Field at 69,95; two levels saved: as far as that way and 60
        // subtiles more at most.)
        var act = Act();
        var plains = act[AreaId.ColdPlains];
        f.Navigation.Act = new GeneratedAct
        {
            Act = act.Act, Seed = act.Seed,
            Levels = [.. act.Levels.Select(l => l.Id != AreaId.ColdPlains ? l : new MapLevel
            {
                Id = l.Id, Bounds = l.Bounds, Waypoints = plains.Waypoints,
                Exits = [.. plains.Exits.Select(e => e.Destination == AreaId.StonyField ? e with { Position = new Point(9, 95) } : e)],
            })],
        };
        f.Movement.At = new Point(65, 65);
        Assert.Equal(new WaypointChoice(AreaId.DarkWood, 1, 3), f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
        f.Movement.At = new Point(65, 85);
        Assert.Null(f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
    }

    // (The Halls of Pain, for the Arreat Summit: run3976 01:52:44, 24 December 2026.)
    [Fact]
    public void Where_no_walk_leads_on_the_level_s_waypoint_is_taken_however_far_off_it_is()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.ColdPlains;
        f.Registry.Areas.Add(AreaId.DarkWood);
        var act = Act();
        f.Navigation.Act = new GeneratedAct
        {
            Act = act.Act, Seed = act.Seed,
            Levels = [.. act.Levels.Select(l => l.Id != AreaId.ColdPlains ? l : new MapLevel { Id = l.Id, Bounds = l.Bounds, Waypoints = l.Waypoints, Exits = [] })],
        };
        f.Movement.At = new Point(65, 95);
        Assert.Equal(new WaypointChoice(AreaId.DarkWood, 1, int.MaxValue), f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
    }

    [Fact]
    public void No_waypoint_from_a_level_with_none_but_one_on_a_retreat_too()
    {
        var f = new Fixture();
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.DarkWood]);
        f.Movement.Area = AreaId.BloodMoor;
        Assert.Null(f.Waypoints.WaypointTowards(AreaId.BlackMarsh));
        // (With no portal, the waypoint is the quickest way: the user, 19 December 2026.)
        f.Movement.Area = AreaId.RogueEncampment;
        f.Navigation.Retreating = true;
        Assert.Equal(AreaId.DarkWood, f.Waypoints.WaypointTowards(AreaId.BlackMarsh)?.Area);
    }

    // (The user, 19 December 2026: "the fastest way home is not walking all the way back, but just walking to the nearest
    // waypoint and then taking it to town.")
    [Fact]
    public void From_a_level_with_no_waypoint_the_way_goes_first_to_a_level_with_one_when_it_saves_walking()
    {
        var f = new Fixture();
        f.Registry.Areas.UnionWith([AreaId.ColdPlains, AreaId.DarkWood, AreaId.RogueEncampment]);
        // Here the Black Marsh has no waypoint; the Dark Wood's, one level back, takes them to town at once.
        f.Movement.Area = AreaId.BlackMarsh;
        Assert.Equal(AreaId.DarkWood, f.Waypoints.WaypointLevelTowards(AreaId.RogueEncampment));
        // Next door to where the character goes: walked.
        f.Movement.Area = AreaId.BloodMoor;
        Assert.Null(f.Waypoints.WaypointLevelTowards(AreaId.RogueEncampment));
    }

    [Fact]
    public async Task A_waypoint_used_is_recorded()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.RogueEncampment;
        f.World.Objects.Add(Waypoint());
        f.Navigation.OnUseObject = (_, _) => true;
        Assert.True(await f.Waypoints.UseWaypointAsync(AreaId.DarkWood));
        Assert.Equal(["use Act1WildernessWaypoint"], f.Navigation.Calls);
        Assert.Equal(["choose DarkWood"], f.Menu.Calls);
        Assert.Equal([AreaId.DarkWood], f.Transitions.Areas);
        Assert.Equal(["remember DarkWood"], f.Registry.Calls);
    }

    // (The one played before had the Black Marsh, and the game's memory still held it until the panel opened; run4155 08:48:24, 26 December 2026.)
    [Fact]
    public async Task A_waypoint_of_the_character_played_before_is_not_chosen_once_the_panel_shows_theirs()
    {
        var f = new Fixture();
        var lines = new ListLogger<WaypointTraveler>();
        var waypoints = f.MakeWaypoints(lines);
        f.Movement.Area = AreaId.RogueEncampment;
        f.Movement.Waypoints = [AreaId.BlackMarsh];
        f.World.Objects.Add(Waypoint());
        f.Navigation.OnUseObject = (_, _) =>
        {
            f.Movement.Waypoints = [];
            return true;
        };
        Assert.False(await waypoints.UseWaypointAsync(AreaId.BlackMarsh));
        Assert.Equal(["The BlackMarsh waypoint is not theirs: it was the character's played before."], lines.Lines);
        Assert.Equal(["close if open"], f.Menu.Calls);
        Assert.Empty(f.Transitions.Areas);
        // Theirs all along: chosen.
        f.Movement.Waypoints = [AreaId.BlackMarsh];
        f.Navigation.OnUseObject = (_, _) => true;
        Assert.True(await waypoints.UseWaypointAsync(AreaId.BlackMarsh));
    }

    [Fact]
    public async Task A_waypoint_that_does_not_take_them_is_forgotten_and_not_tried_again()
    {
        var f = new Fixture();
        var lines = new ListLogger<WaypointTraveler>();
        var waypoints = f.MakeWaypoints(lines);
        f.Movement.Area = AreaId.RogueEncampment;
        f.World.Objects.Add(Waypoint());
        f.Transitions.Arrives = false;
        f.Registry.Areas.Add(AreaId.DarkWood);
        Assert.False(await waypoints.UseWaypointAsync(AreaId.DarkWood));
        Assert.Contains(AreaId.DarkWood, f.Memory.FailedWaypoints);
        Assert.Equal(["forget DarkWood"], f.Registry.Calls);
        Assert.Equal(["The waypoint did not take the player to DarkWood.", "Forgetting the DarkWood waypoint."], lines.Lines);
        Assert.Equal(["use Act1WildernessWaypoint", "close dialog"], f.Navigation.Calls);
        Assert.Equal(["choose DarkWood", "close if open"], f.Menu.Calls);

        // Activated after all (or a new game, perhaps on another difficulty): taken again.
        f.Transitions.Arrives = true;
        Assert.True(await waypoints.UseWaypointAsync(AreaId.DarkWood));
        Assert.Empty(f.Memory.FailedWaypoints);
        f.Memory.FailedWaypoints.Add(AreaId.DarkWood);
        f.Memory.ForgetGame();
        Assert.Empty(f.Memory.FailedWaypoints);
    }

    // (The panel showed the Black Marsh as theirs and the game refused it; run4324 07:24:40, 28 December 2026.)
    [Fact]
    public async Task A_waypoint_of_theirs_the_game_refuses_is_tried_once_more_and_not_forgotten()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.StonyField;
        f.Movement.Waypoints = [AreaId.DarkWood];
        f.World.Objects.Add(Waypoint());
        f.Transitions.Arrives = false;
        f.Registry.Areas.Add(AreaId.DarkWood);
        Assert.False(await f.Waypoints.UseWaypointAsync(AreaId.DarkWood));
        Assert.Equal(["choose DarkWood", "close if open", "choose DarkWood", "close if open"], f.Menu.Calls);
        Assert.Contains(AreaId.DarkWood, f.Memory.FailedWaypoints);
        Assert.Empty(f.Registry.Calls);
    }

    [Fact]
    public async Task No_waypoint_object_and_none_on_the_map_is_a_failure()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.BloodMoor;
        Assert.False(await f.Waypoints.UseWaypointAsync(AreaId.DarkWood));
        Assert.Equal(["failure: Could not open the waypoint."], f.Navigation.Calls);
        Assert.False(await f.Waypoints.UseWaypointAsync(AreaId.BloodMoor));
    }

    // (Champion Maulers fought on the way to the Durance's second level's, and the way past the High Council to go again; run4365 18:06:14-18:06:20, 28 December 2026.)
    [Theory]
    [InlineData(true, 100, false, "False True")]
    [InlineData(true, 40, false, "True")] // hurt: fought for
    [InlineData(true, 100, true, "True")] // cursed
    [InlineData(false, 100, false, "True")]
    public async Task The_first_waypoint_behind_a_boss_is_run_for_past_the_monsters(bool runs, int life, bool cursed, string fights)
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.ColdPlains;
        f.Movement.At = new Point(65, 5);
        f.Movement.Life = life;
        f.Movement.States = cursed ? [StateId.AmplifyDamage] : [];
        f.World.Objects.Add(Waypoint());
        var walk = new RecordingWalk(() => false);
        await f.MakeWaypoints(runs: runs, walk: walk).ActivateWaypointHereAsync();
        Assert.Equal(fights, string.Join(' ', walk.Walks.Select(w => w.Fight)));
        Assert.Equal(fights.StartsWith('F') ? 1 : 0, f.PortalsBrought); // (a way home along on the run)
    }

    [Fact]
    public async Task A_waypoint_passed_is_activated_once_and_recorded()
    {
        var f = new Fixture();
        f.Movement.Area = AreaId.ColdPlains;
        f.Movement.At = new Point(65, 5);
        f.World.Objects.Add(Waypoint());
        await f.Waypoints.ActivateWaypointHereAsync();
        Assert.Equal(["use Act1WildernessWaypoint"], f.Navigation.Calls);
        Assert.Equal(["remember ColdPlains"], f.Registry.Calls);
        // (Activated once its menu is up, closed at once: no wait after it.)
        Assert.DoesNotContain("ActivateWaypointHereOnce", f.Clock.Waits);

        // (On record now, in town, on a retreat: left alone.)
        f.Navigation.Calls.Clear();
        await f.Waypoints.ActivateWaypointHereAsync();
        f.Registry.Areas.Clear();
        f.Navigation.Retreating = true;
        await f.Waypoints.ActivateWaypointHereAsync();
        Assert.Empty(f.Navigation.Calls);
    }

    // ---- The waypoints the character has ----

    [Fact]
    public void The_character_has_a_town_s_waypoint_memory_s_and_the_save_s()
    {
        var (registry, _) = Registry(AreaId.DarkWood);
        var player = FakeGame.Alive(AreaId.BloodMoor) with { AvailableWaypoints = [AreaId.ColdPlains] };
        Assert.True(registry.Has(player, AreaId.LutGholein));
        Assert.True(registry.Has(player, AreaId.ColdPlains));
        Assert.True(registry.Has(player, AreaId.DarkWood));
        Assert.False(registry.Has(player, AreaId.BlackMarsh));
    }

    [Fact]
    public void A_waypoint_remembered_is_known_at_once()
    {
        var (registry, _) = Registry();
        registry.Remember(AreaId.DarkWood);
        registry.Remember(AreaId.DarkWood);
        Assert.Contains(AreaId.DarkWood, registry.Known(FakeGame.Alive(AreaId.BloodMoor)));
    }

    [Fact]
    public void A_waypoint_is_forgotten_only_when_on_record()
    {
        var (registry, _) = Registry(AreaId.DarkWood);
        var player = FakeGame.Alive(AreaId.BloodMoor);
        Assert.False(registry.Forget(AreaId.BlackMarsh));
        Assert.True(registry.Has(player, AreaId.DarkWood));
        // (It did not take them there, whatever the save says; not before it is seen to.)
        Assert.True(registry.Forget(AreaId.DarkWood));
        Assert.False(registry.Has(player, AreaId.DarkWood));
        Assert.False(registry.Forget(AreaId.DarkWood));
        registry.Remember(AreaId.DarkWood);
        Assert.True(registry.Has(player, AreaId.DarkWood));
    }

    [Fact]
    public void The_record_is_per_difficulty()
    {
        var (registry, world) = Registry(AreaId.DarkWood);
        var player = FakeGame.Alive(AreaId.BloodMoor);
        Assert.True(registry.Has(player, AreaId.DarkWood));
        world.Map = new MapContext(1, Difficulty.Nightmare, AreaId.BloodMoor);
        Assert.False(registry.Has(player, AreaId.DarkWood));
    }

    // ---- Fakes ----

    // The act: the Rogue Encampment, then the Blood Moor, the Cold Plains, the Stony Field, the Dark Wood and the Black
    // Marsh one after the other by warps (the route's length is all that counts here), with waypoints in the town, the
    // Cold Plains and the Dark Wood (5,5 from each level's corner); the Catacombs off the town.
    private static GeneratedAct Act()
    {
        AreaId[] chain = [AreaId.RogueEncampment, AreaId.BloodMoor, AreaId.ColdPlains, AreaId.StonyField, AreaId.DarkWood, AreaId.BlackMarsh];
        AreaId[] withWaypoint = [AreaId.RogueEncampment, AreaId.ColdPlains, AreaId.DarkWood];
        var levels = new List<MapLevel>();
        for (var i = 0; i < chain.Length; i++)
        {
            var exits = new List<LevelExit>();
            if (i > 0)
                exits.Add(new LevelExit(chain[i - 1], new Point(1, 1), ExitKind.Warp));
            if (i < chain.Length - 1)
                exits.Add(new LevelExit(chain[i + 1], new Point(9, 9), ExitKind.Warp));
            if (chain[i] == AreaId.RogueEncampment)
                exits.Add(new LevelExit(AreaId.CatacombsLevel1, new Point(8, 1), ExitKind.Warp));
            levels.Add(new MapLevel
            {
                Id = chain[i], Bounds = new Rect(i * 6, 0, 6, 6), Exits = exits,
                Waypoints = withWaypoint.Contains(chain[i]) ? [new PresetUnit(PresetKind.Object, (int)ObjectId.Act1WildernessWaypoint, new Point(5, 5))] : [],
            });
        }

        levels.Add(new MapLevel { Id = AreaId.CatacombsLevel1, Bounds = new Rect(60, 0, 6, 6), Exits = [new LevelExit(AreaId.RogueEncampment, new Point(1, 1), ExitKind.Warp)] });
        return new GeneratedAct { Act = ActId.Act1, Seed = 7, Levels = levels };
    }

    private static GameObject Waypoint() =>
        new() { Id = new UnitId(3), Class = ObjectId.Act1WildernessWaypoint, Position = new Point(100, 100), IsSelectable = true };

    private static MapLevel Level(AreaId id, int tileX, int size = 50, bool wallAtRight = false)
    {
        var cells = new ushort[size * size];
        if (wallAtRight)
            for (var y = 0; y < size; y++)
                cells[y * size + size - 1] = CollisionMap.BlockPlayer;
        return new MapLevel { Id = id, Bounds = new Rect(tileX, 0, size / MapLevel.SubtilesPerTile, size / MapLevel.SubtilesPerTile), Collision = new CollisionMap(size, size, cells) };
    }

    private static MapLevel With(MapLevel level, params LevelExit[] exits) =>
        new() { Id = level.Id, Bounds = level.Bounds, Collision = level.Collision, Exits = exits };

    private static (WaypointRegistry Registry, NavWorld World) Registry(params AreaId[] kept)
    {
        var movement = new MoveWorld();
        var world = new NavWorld(movement);
        world.Save = Saves.Of("Ayla").With(Difficulty.Normal, progress => progress with { Waypoints = kept });
        return (new WaypointRegistry(world.Reader, new GameDatabase(new NoFiles()), movement.Player), world);
    }

    private sealed class AwaitingLeg(int order, Func<TravelState, CancellationToken, Task<bool>> travel) : ITravelLeg
    {
        public int Order => order;

        public Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default) => travel(state, cancellationToken);
    }

    // A leg whose travel is awaited (stage 64: a journey inside it).
    private sealed class AsyncLeg(int order, Func<TravelState, Task<bool>> travel) : ITravelLeg
    {
        public int Order => order;

        public Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default) => travel(state);
    }

    private sealed class Leg(int order, Func<TravelState, bool> travel) : ITravelLeg
    {
        public int Order => order;

        public Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default) => Task.FromResult(TryTravel(state));

        public bool TryTravel(TravelState state) => travel(state);
    }

    private sealed class Fixture
    {
        public Fixture()
        {
            Navigation.Act = Act();
            World = new NavWorld(Movement);
            var reader = World.Reader;
            var input = new MovementTests.Input();
            var keys = new KeyBindings { ForceMove = new KeyBinding(new Key(0x46, 0), default) };
            var reporter = new ActivityReporter(Clock.Time);
            var teleport = Movement.Teleport(new Caster(), input, reader, Clock);
            var walking = Movement.Walk(input, () => keys, reader, Clock, reporter);
            var doors = new DoorService(Movement.Heart, Movement, RecordingBus.Over(Navigation.Objects), reader, Clock);
            // (Stage 69, step 11: the walk's seam is retired; the errands the walk asks, recorded, the spot named "the waypoint".)
            var errands = new WalkErrands("the waypoint");
            Walker = new Walker(Movement.Heart, Movement.Monsters, Movement.Panels, reader, Clock, reporter, Movement.Planner(new Window(), Clock),
                teleport, walking, new InterjectionRunner([]), doors, new StuckChain([new GiveUpStuckHandler(Movement.Heart, errands)]),
                errands.Roles(Movement, () => Walker!, Clock));
            Movement.Walker = Walker;
            Seams = new SeamCrosser(Movement.Heart, Navigation, RecordingBus.Over(Walker), Transitions);
            // (Stage 69, step 12: the potion and fight before each attempt at a warp are the AroundClearer's, over the movement's
            // upkeep and the errands' fight; the click and the failure the navigation fake's.)
            Warps = new WarpTraveler(Movement.Heart, Movement,
                new AroundClearer(Navigation, Movement.Heart, new Lazy<D2Dotnet.Automation.Survival.IFieldUpkeep>(Movement), Movement.Monsters,
                    RecordingBus.Over(errands)),
                Navigation, Navigation.Proof, RecordingBus.Over(Walker), reader, new GameDatabase(new NoFiles()), Transitions, reporter, []);
            Waypoints = MakeWaypoints();
        }

        public MoveWorld Movement { get; } = new();

        public FakeNavigation Navigation { get; } = new();

        public FakeClock Clock { get; } = new();

        public Transitions Transitions { get; } = new();

        public NavWorld World { get; }

        public Walker Walker { get; }

        public SeamCrosser Seams { get; }

        public WarpTraveler Warps { get; }

        public NavigationMemory Memory { get; } = new();

        public Portals Portals { get; } = new();

        public Menu Menu { get; } = new();

        public FakeRegistry Registry { get; } = new();

        public WaypointTraveler Waypoints { get; }

        public ListLogger<TownPortalHomeLeg> PortalLines { get; } = new();

        public int PortalsBrought { get; private set; }

        public WaypointTraveler MakeWaypoints(ListLogger<WaypointTraveler>? lines = null, bool runs = false, IWalker? walk = null) =>
            new(Movement.Heart, Movement, Movement.Panels, Navigation, Navigation, RecordingBus.Over(Navigation.Objects, walk ?? Walker), Navigation.Dialogs, Navigation.Proof, World.Reader, Clock, Menu, Transitions, Registry, Memory, lines) { Past = new RunPast(Movement.Heart, RecordingBus.Over(Navigation.Objects, walk ?? Walker), _ => runs, _ => { PortalsBrought++; return Task.CompletedTask; }) };

        // A hop towards <paramref name="area"/> from where the character stands.
        public TravelState State(AreaId area) =>
            new(new Traveler(Movement.Heart, Navigation, []), area, true, Movement.Area, Movement.At, 1);
    }

    internal sealed class Transitions : IAreaTransitionWaiter
    {
        public bool Arrives { get; set; } = true;

        public List<AreaId> Areas { get; } = [];

        public Task WaitWhileInAsync(AreaId start, int seconds, double? stillFor = null, CancellationToken cancellationToken = default)
        {
            WaitWhileIn(start, seconds, stillFor);
            return Task.CompletedTask;
        }

        public Task<bool> WaitForAreaAsync(AreaId area, int seconds, CancellationToken cancellationToken = default) => Task.FromResult(WaitForArea(area, seconds));

        public Task WaitWhileLoadingAsync(CancellationToken cancellationToken = default)
        {
            WaitWhileLoading();
            return Task.CompletedTask;
        }

        public void WaitWhileIn(AreaId start, int seconds, double? stillFor = null)
        {
        }

        public bool WaitForArea(AreaId area, int seconds)
        {
            Areas.Add(area);
            return Arrives;
        }

        public void WaitWhileLoading()
        {
        }
    }

    internal sealed class Portals : ITownPortalTrips
    {
        public int Scrolls { get; set; } = 10;

        public bool Home { get; set; } = true;

        public bool Back { get; set; }

        public List<string> Calls { get; } = [];

        public int ScrollsCarried() => Scrolls;

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TownPortalHome(why));
        }

        public bool TownPortalHome(string why)
        {
            Calls.Add($"home: {why}");
            return Home;
        }

        public Task<bool> TakePortalBackAsync(AreaId destination, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(TakePortalBack(destination));
        }

        public bool TakePortalBack(AreaId destination)
        {
            Calls.Add($"back towards {destination}");
            return Back;
        }

        public void ForgetPortal() => Calls.Add("forget portal");
    }

    internal sealed class Menu : IWaypointMenu
    {
        public List<string> Calls { get; } = [];

        public Task<bool> ChooseAsync(AreaId destination, CancellationToken cancellationToken = default)
        {
            Calls.Add($"choose {destination}");
            return Task.FromResult(true);
        }

        public Task CloseIfOpenAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("close if open");
            return Task.CompletedTask;
        }
    }

    internal sealed class FakeRegistry : IWaypointRegistry
    {
        public HashSet<AreaId> Areas { get; } = [];

        public List<string> Calls { get; } = [];

        public IReadOnlySet<AreaId> Known(MainPlayer player) => Areas;

        public bool Has(MainPlayer player, AreaId area) => area.IsTown() || Areas.Contains(area);

        public bool HasBeenInAct(ActId act, ActId current) => current >= act;

        public IReadOnlyList<AreaId> WaypointsOf(ActId act) => [];

        public void Remember(AreaId area)
        {
            Calls.Add($"remember {area}");
            Areas.Add(area);
        }

        public bool Forget(AreaId area)
        {
            Calls.Add($"forget {area}");
            return Areas.Remove(area);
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

    // The walk, each noted with the grid, the spot, the reach, the fight and whether the character travelled as it went.
    private sealed class RecordingWalk(Func<bool> travelling) : IWalker
    {
        public List<(MapGrid Grid, Point Target, int Within, bool Fight, bool Travelling)> Walks { get; } = [];

        public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null,
            CancellationToken cancellationToken = default)
        {
            Walks.Add((grid, target, arriveWithin, fight, travelling()));
            return Task.CompletedTask;
        }
    }
}
