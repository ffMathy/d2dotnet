using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>
/// Stage 27 of the architecture's migration: the town portals (Bot.Portals.cs moved verbatim into <see cref="TownPortalService"/>),
/// the area of the portal left standing (<see cref="PortalTracker"/>, was Bot._portalArea, forgotten with every new game)
/// and the arrival's rules (<see cref="ArrivalOptions"/>: the step clear of the portal).
/// </summary>
public sealed class TownPortalTests
{
    // ---- PortalTracker ----

    [Fact]
    public void The_tracker_remembers_the_portal_until_forgotten()
    {
        var tracker = new PortalTracker();
        Assert.Null(tracker.Area);
        tracker.Remember(AreaId.BlackMarsh);
        Assert.Equal(AreaId.BlackMarsh, tracker.Area);
        tracker.Forget();
        Assert.Null(tracker.Area);
    }

    [Fact]
    public async Task Every_new_game_forgets_the_portal_first_of_all()
    {
        var tracker = new PortalTracker();
        Assert.Equal(0, tracker.Order);
        var context = new GameLifecycleContext(GameEntryKind.NewGame, Difficulty.Normal);
        tracker.Remember(AreaId.BlackMarsh);
        await tracker.BeforeLeavingAsync(context);
        Assert.Null(tracker.Area);
        tracker.Remember(AreaId.BlackMarsh);
        await tracker.AfterEnteringAsync(context with { Kind = GameEntryKind.FromCharacterSelection });
        Assert.Null(tracker.Area);
    }

    // ---- ArrivalOptions ----

    [Fact]
    public void The_default_ambush_bosses_are_the_bots_act_bosses()
    {
        var options = new ArrivalOptions();
        // Bot.ActBosses as it was (Bot.Tables.cs, deleted at stage 69's step 5, the bot's tables now these defaults).
        Assert.True(options.AmbushBosses.SetEquals([MonsterId.Andariel, MonsterId.Duriel, MonsterId.Mephisto, MonsterId.Diablo, MonsterId.BaalCrab]));
        Assert.Equal((15, 8, 4, 30, 18, 8), (options.BossRange, options.PackRange, options.PackSize, options.ThreatRange, options.BossKeep, options.MonsterKeep));
        Assert.Equal((24, 40, 12), (options.MaxHop, options.MaxPath, options.WalkSteps));
    }

    [Theory]
    [InlineData(0, 0, false)]
    [InlineData(0, 3, false)]
    [InlineData(0, 4, true)]
    [InlineData(1, 0, true)]
    public void The_arrival_is_cleared_of_a_boss_or_four(int bosses, int pack, bool clear) =>
        Assert.Equal(clear, new ArrivalOptions().NeedsClearing(bosses, pack));

    // ---- Is the portal back worth it ----

    [Theory]
    [InlineData(AreaId.BlackMarsh, AreaId.BlackMarsh, 0, 3, true)]
    [InlineData(AreaId.BlackMarsh, AreaId.TamoeHighland, 1, 4, true)]
    [InlineData(AreaId.BlackMarsh, AreaId.ColdPlains, 3, 1, false)]
    [InlineData(AreaId.BlackMarsh, AreaId.ColdPlains, 2, 2, false)]
    [InlineData(AreaId.ThroneOfDestruction, AreaId.WorldstoneChamber, 1, 9, false)]
    [InlineData(AreaId.ThroneOfDestruction, AreaId.ThroneOfDestruction, 0, 9, true)]
    public void The_portal_back_is_taken_only_when_nearer_and_not_through_a_lair(AreaId there, AreaId destination, int fromThere,
        int fromTown, bool worth)
    {
        var read = false;
        Assert.Equal(worth, TownPortalService.WorthTakingBack(there, destination, fromThere, fromTown, new RetreatOptions().HitAndRunAreas,
            () => read = true));
        // (The portal in town is read last, and only when the rest holds.)
        Assert.Equal(worth, read);
    }

    [Fact]
    public void No_portal_standing_in_town_is_not_worth_it() =>
        Assert.False(TownPortalService.WorthTakingBack(AreaId.BlackMarsh, AreaId.BlackMarsh, 0, 3, new RetreatOptions().HitAndRunAreas, () => false));

    // (Shut in by Black Locusts with a unique one among them, 76 clicks at the portal and not a blow struck: run4653 04:14:47, 2 January 2027.)
    [Theory]
    [InlineData(null, 3, false)]
    [InlineData(1.0, 3, false)]
    [InlineData(1.5, 3, true)]
    [InlineData(5.0, 0, false)] // (only the boss: its blow loses the clicks, and it is not fought on the way home)
    public void Those_who_shut_the_character_in_beside_a_boss_are_fought_once_no_click_got_them_nearer(double? held, int plain, bool fought) =>
        Assert.Equal(fought, TownPortalService.FightsBesideALeader(held is { } s ? TimeSpan.FromSeconds(s) : null, plain));

    // ---- The service ----

    [Fact]
    public async Task Without_a_portal_remembered_nothing_is_taken()
    {
        var (service, legacy, _) = Make();
        Assert.False(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, default));
        Assert.Empty(legacy.Calls);
    }

    // (An errand's portal is taken back all the same: run4100 16:13:44, 25 December 2026.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_area_fled_from_twice_is_gone_back_to_by_portal_only_after_an_errand(bool errand)
    {
        var (service, _, game) = Make(fledTwice: AreaId.BlackMarsh);
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.Equal(errand, await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh) { Errand = errand }, service, default));
    }

    [Fact]
    public async Task Back_through_the_portal_into_a_quiet_level()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, default));
        Assert.Null(service.Tracker.Area);
        Assert.Equal(["use TownPortal", "loading", "blind the crowd"], legacy.Calls);
        Assert.Equal(AreaId.BlackMarsh, game.Player!.Area);
    }

    // (Izual dead beside it, Hell's Forge two levels on, and the whole way walked from town: run4026 21:16:58, 24 December 2026.)
    [Theory]
    [InlineData(false, null, true)]
    [InlineData(true, null, false)] // (the boss lives and stood at it)
    [InlineData(false, 1, true)] // (a waypoint in it: the River of Flame on the way to the Chaos Sanctuary, run4395 01:21:55, 29 December 2026)
    public async Task A_boss_s_level_the_way_leads_through_anyway_is_gone_back_to(bool bossBeside, int? leftByWaypoint, bool taken)
    {
        var (service, _, game) = Make(lairs: new RetreatOptions { HitAndRunAreas = new HashSet<AreaId> { AreaId.BlackMarsh } });
        (game.LeftByWaypoint, game.OneBefore) = (leftByWaypoint, AreaId.BlackMarsh);
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        if (bossBeside)
            service.Tracker.CameOut(AreaId.BlackMarsh, MonsterId.Izual);
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.Equal(taken, await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.TamoeHighland), service, default));
    }

    [Fact]
    public async Task A_portal_out_of_sight_in_town_is_walked_back_to()
    {
        var (service, legacy, game) = Make();
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.RogueEncampment, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        service.Tracker.Remember(AreaId.BlackMarsh, new Point(160, 104));
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, default));
        Assert.Equal(["use TownPortal", "loading", "blind the crowd"], legacy.Calls);
        Assert.Equal(new Point(160, 104), Assert.Single(game.Objects).Position);
    }

    // The walk back to where the portal stands: it comes in sight there.
    private sealed class PortalInSight(Game game) : IWalker
    {
        public Task WalkToAsync(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null,
            CancellationToken cancellationToken = default)
        {
            game.Objects.Add(Portal(1, target, "Ayla"));
            Assert.True(until!());
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task The_trip_back_hands_its_token_to_the_portal_s_click()
    {
        // (Stage 63: the portal trips are asynchronous; the click on the portal awaited with the trip's token.)
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        using var source = new CancellationTokenSource();
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, source.Token));
        Assert.Equal([source.Token], legacy.Tokens);
    }

    // (Run3867 18:50:59, 22 December 2026: back to the Flayer Jungle, three levels from the Ruined Temple, with the Kurast
    // Bazaar's waypoint one level from it.)
    [Theory]
    [InlineData(null, true)]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task The_portal_back_is_left_when_a_waypoint_leads_as_near(int? leftByWaypoint, bool taken)
    {
        var (service, _, game) = Make();
        game.LeftByWaypoint = leftByWaypoint;
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.Equal(taken, await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.DarkWood), service, default));
    }

    [Fact]
    public async Task A_portal_not_worth_taking_is_forgotten()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        // (The act's levels in a row: three from the Black Marsh to the Cold Plains, one from town.)
        Assert.Equal(3, legacy.Act.FindRoute(AreaId.BlackMarsh, AreaId.ColdPlains)?.Count);
        Assert.Equal(1, legacy.Act.FindRoute(AreaId.RogueEncampment, AreaId.ColdPlains)?.Count);
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.False(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.ColdPlains), service, default));
        Assert.Null(service.Tracker.Area);
        Assert.Empty(legacy.Calls);
    }

    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, false, true)]
    [InlineData(false, true, false)] // a level run through: on at once
    public async Task Beside_a_boss_alone_a_character_who_fights_at_arms_length_or_runs_through_stays(bool atArmsLength, bool runsThrough, bool walksClear)
    {
        var (service, legacy, game) = Make();
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.DurielsLair, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        game.Monsters = [Monster(0, MonsterId.Duriel, MonsterType.Unique)];
        game.FightsBesideBosses = atArmsLength;
        if (runsThrough)
            service.Tracker.BehindABoss(AreaId.DurielsLair);
        service.Tracker.Remember(AreaId.DurielsLair);
        await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.DurielsLair), service, default);
        Assert.Equal(walksClear, legacy.Calls.Contains("proof: away from the portal"));
    }

    [Fact]
    public async Task A_pack_waiting_at_the_portal_is_stepped_clear_of_and_the_closed_portal_not_looked_for()
    {
        var (service, legacy, game) = Make();
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.DurielsLair, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        game.Monsters = Enumerable.Range(0, 5).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal)).ToList();
        service.Tracker.Remember(AreaId.DurielsLair);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.DurielsLair), service, default));
        Assert.Equal(["use TownPortal", "loading", "blind the crowd", "proof: away from the portal"], legacy.Calls);
    }

    [Theory]
    [InlineData(true, true, 5, MonsterId.Zombie, 50, false)]
    [InlineData(true, true, 2, MonsterId.Zombie, 50, true)]
    [InlineData(false, false, 5, MonsterId.Zombie, 50, true)]
    [InlineData(false, true, 5, MonsterId.Zombie, 50, true)] // (two levels walked anew from the throne room, and the game lost: run4712 20:08:43-20:09:54, 2 January 2027)
    [InlineData(false, true, 7, MonsterId.Zombie, 50, false)]
    [InlineData(true, true, 5, MonsterId.Diablo, 50, true)]
    // (Five that had taken next to nothing closed the way back from a sale: run4336 10:37:44, 28 December 2026.)
    [InlineData(true, true, 5, MonsterId.Zombie, 87, true)]
    // (Three that none of their skills hurts are a pack: run4426 12:30:51, 29 December 2026.)
    [InlineData(true, true, 3, MonsterId.Zombie, 50, false, true)]
    [InlineData(true, true, 2, MonsterId.Zombie, 50, true, true)]
    public async Task A_portal_with_a_pack_round_it_that_hurt_them_is_not_taken_back_to_with_a_waypoint_in_the_level(bool nothingBetween, bool waypointNear, int pack, MonsterId who, int life, bool remembered, bool immune = false)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary, life);
        game.NothingBetween = nothingBetween;
        game.WaypointNear = waypointNear;
        legacy.Unhurt = immune;
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, who, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);
        // (No errand is begun among them whether the way back would be taken or not: Coldworm's chamber left for a bow, run4330 09:23:49, 28 December 2026.)
        Assert.Equal(pack >= (immune || nothingBetween ? 3 : 5) && who != MonsterId.Diablo, service.BesetHere());
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(remembered ? AreaId.ChaosSanctuary : null, service.Tracker.Area);
        // (Where in town it stands is kept too: Duriel's was not found again from the shops, run3906 09:55:22, 23 December 2026.)
        Assert.Equal(remembered ? game.Player.Position : null, service.Tracker.CameOutAt);
    }

    // (Five Gloams round a portal 10 off, upon the character already: another opened under their lightning, out of the game at 12 %; run4406 06:03:22, 29 December 2026.)
    [Theory]
    [InlineData(false, 2, true)]
    [InlineData(false, 14, false)]
    [InlineData(true, 2, false)]
    // (Eleven round a portal 4 off, some of them at the character: the sooner way out; run4584 11:08:06, 31 December 2026.)
    [InlineData(false, 14, true, 1)]
    [InlineData(true, 14, false, 1)]
    public async Task One_who_walks_takes_their_portal_where_those_round_it_are_upon_them_already(bool hops, int from, bool taken, int beside = 0)
    {
        var (service, legacy, game) = Make(hops: hops ? new Hopping() : null);
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.FrozenRiver, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Player = FakeGame.Alive(AreaId.FrozenRiver, 55);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X + 7, at.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, 5 + beside).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + (i < 5 ? from : 2), at.Y) }).ToList();
        Assert.Equal(!taken, service.OwnPortalBeset(game.Player));
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);

        await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default);

        Assert.Equal(!taken, game.Objects.Exists(o => o.Id == new UnitId(99)));
    }

    // (Thirteen off, the fight counting on it: another opened after a walk clear of the pack, and dead before it; run4408 06:24:30, 29 December 2026.)
    [Theory]
    [InlineData(15, true)]
    [InlineData(20, false)]
    public async Task One_who_walks_goes_to_their_portal_where_the_way_takes_no_longer_than_opening_another(int off, bool taken)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.CanyonOfTheMagi, 42);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + off, game.Player.Position.Y), game.Player.Name));
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);

        await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default);

        Assert.Equal(!taken, game.Objects.Exists(o => o.Id == new UnitId(99)));
    }

    // (Among eleven of the Chaos Sanctuary's at the portal, and back among them twice more, once out at 16 % life: run4395 01:55:50-01:56:21, 29 December 2026.)
    [Theory]
    [InlineData(false, null)]
    [InlineData(true, AreaId.BlackMarsh)] // (gone for the mercenary's life, not driven out: run4722 22:04:37, 2 January 2027)
    public async Task A_pack_that_drives_the_character_straight_out_again_closes_the_portal_whatever_life_they_leave_with(bool errand, AreaId? back)
    {
        var (service, legacy, game) = Make();
        game.WaypointNear = true;
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, default));
        game.Objects.Clear();
        game.Objects.Add(Portal(2, new Point(game.Player!.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, 8).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low.") { Errand = errand }, service, default));
        Assert.Equal(back, service.Tracker.Area);
    }

    // (Six round it at the Hellforge, the River of Flame's waypoint theirs: left at 63 %, back among them three times, and out of the game; run4475 00:35:15-00:36:23, 30 December 2026.)
    [Theory]
    [InlineData(true, 63, 6, false)]
    [InlineData(false, 63, 6, true)]
    [InlineData(true, 87, 6, true)]
    [InlineData(true, 51, 3, false)] // (four Pit Lords, and 41 % of their life gone within 2 s of coming back: run4479 01:30:37-01:30:59, the same day)
    [InlineData(true, 51, 2, true)]
    [InlineData(false, 51, 3, true)]
    [InlineData(false, 68, 7, false)] // (so many are all about them as they come out, wherever the waypoint is: run4512 10:54:18, the same day)
    [InlineData(false, 87, 9, true)] // (left for mana, not driven)
    public async Task With_a_waypoint_in_the_level_a_pack_that_hurt_them_a_little_closes_the_portal(bool nothingBetween, int life, int pack, bool remembered)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.RiverOfFlame, life);
        (game.WaypointNear, game.NothingBetween) = (true, nothingBetween);
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.PandemoniumFortress);
        // (No trip to sell is begun where the portal would be given up: run4601 16:01:31, 31 December 2026.)
        Assert.True(remembered || service.BesetHere());
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(remembered ? AreaId.RiverOfFlame : null, service.Tracker.Area);
    }

    // (The one Duriel's death leaves in town, nearer than theirs; run4571 05:47:16, 31 December 2026.)
    [Fact]
    public async Task Of_two_portals_in_town_the_one_that_leads_back_is_taken()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(game.Player!.Position.X + 1, game.Player.Position.Y), "") with { InteractType = (InteractType)AreaId.DurielsLair });
        game.Objects.Add(Portal(2, new Point(game.Player.Position.X + 9, game.Player.Position.Y), game.Player.Name) with { InteractType = (InteractType)AreaId.BlackMarsh });
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, default));
        Assert.Equal(new UnitId(2), legacy.Only);
    }

    // (Seven Ghosts by the Countess: back among them twice, and dead; run4570 05:36:42-05:38:06, 31 December 2026.)
    [Theory]
    [InlineData(7, 65, false)]
    [InlineData(6, 55, true)]
    [InlineData(7, 90, true)]
    public async Task A_ring_that_hurt_them_closes_the_portal_with_no_waypoint_near(int pack, int life, bool remembered)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.TowerCellarLevel5, life);
        game.WaypointNear = false;
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(remembered ? AreaId.TowerCellarLevel5 : null, service.Tracker.Area);
    }

    // (Burning Souls round the portal in the Plains of Despair: run4584 11:10:10-11:10:24, 31 December 2026.)
    [GoldenTheory]
    [InlineData(MonsterId.BurningSoul, false)]
    [InlineData(MonsterId.Zombie, true)]
    public async Task Those_that_shoot_close_the_portal_from_as_far_as_they_reach(MonsterId who, bool remembered)
    {
        var (service, legacy, game) = Make(data: GoldenGame.Install!.Data);
        game.Player = FakeGame.Alive(AreaId.PlainsOfDespair, 25);
        game.WaypointNear = false;
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, 7).Select(i => Monster(i, who, MonsterType.Normal) with { Position = new Point(game.Player.Position.X + 21, game.Player.Position.Y) }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.PandemoniumFortress);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(remembered ? AreaId.PlainsOfDespair : null, service.Tracker.Area);
    }

    // (Five Black Souls 21 to 25 from it, come back to under the same lightning: run4692 16:03:26-16:03:39, 2 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.BlackSoul2, 5, 24, false)]
    [InlineData(MonsterId.BlackSoul2, 2, 24, true)]
    [InlineData(MonsterId.BlackSoul2, 5, 60, true)]
    [InlineData(MonsterId.Zombie, 5, 24, true)]
    public async Task Those_whose_shots_hit_hard_close_the_portal_from_where_their_shots_come(MonsterId who, int pack, int off, bool remembered)
    {
        var (service, legacy, game) = Make(data: GoldenGame.Install!.Data);
        game.Player = FakeGame.Alive(AreaId.WorldstoneKeepLevel2, 50);
        (game.WaypointNear, game.NothingBetween) = (true, true);
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, who, MonsterType.Normal) with { Position = new Point(game.Player.Position.X + off, game.Player.Position.Y) }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.Harrogath);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(remembered ? AreaId.WorldstoneKeepLevel2 : null, service.Tracker.Area);
    }

    // (The River of Flame's waypoint 6 from the portal, and 63 % to 22 % among the same four on coming by it: run4480 01:59:41, 30 December 2026.)
    [Theory]
    [InlineData(6, 44, 4, 4)]
    [InlineData(18, 58, 4, 4)] // they are there before the level has loaded
    [InlineData(40, 44, 4, 0)] // the waypoint out of their reach: over the ground from it
    [InlineData(6, 70, 4, 0)] // not badly hurt: back through the portal
    [InlineData(6, 44, 2, 0)]
    public async Task With_the_waypoint_beside_the_portal_the_portal_is_kept_and_a_pack_round_both_leaves_no_way_back(int waypointOff, int life, int pack, int among)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.RiverOfFlame, life);
        (game.WaypointNear, game.NothingBetween) = (true, true);
        var here = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(here.X + 3, here.Y), game.Player.Name));
        game.Objects.Add(new() { Id = new UnitId(9), Class = ObjectId.PandamoniumFortressWaypoint, Position = new Point(here.X, here.Y + waypointOff) });
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = here }).ToList();
        Assert.Equal(among, service.NoWayBackAmong());
        legacy.OnInteract = () => game.MoveTo(AreaId.PandemoniumFortress);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(waypointOff < 15 || pack < 3 ? AreaId.RiverOfFlame : null, service.Tracker.Area);
    }

    [Theory]
    [InlineData(true, 3, false)]
    [InlineData(true, 2, true)]
    [InlineData(false, 3, true)]
    public async Task Three_that_drive_the_character_straight_out_again_are_a_pack_with_a_waypoint_in_the_level(bool nothingBetween, int pack, bool remembered)
    {
        var (service, legacy, game) = Make();
        (game.WaypointNear, game.NothingBetween) = (true, nothingBetween);
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.BlackMarsh), service, default));
        game.Objects.Clear();
        game.Objects.Add(Portal(2, new Point(game.Player!.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(remembered ? AreaId.BlackMarsh : null, service.Tracker.Area);
    }

    // (Six round it halfway to the Great Marsh's waypoint, and two levels to run anew: run4441 16:23:34, 29 December 2026.)
    [Theory]
    // (With no other level between, right outside the town, not among them again: run4468 22:55:52, the same day.)
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    // (Nor among a ring of them, by the life they left or though potions gave it back: run4529 17:48:54-17:49:29, 30 December 2026.)
    [InlineData(false, false, 7)]
    [InlineData(false, false, 7, 100, true)]
    [InlineData(false, false, 7, 100, false, true)]
    [InlineData(false, false, 6, 100, true, true)]
    public async Task Where_they_ran_past_what_stands_there_the_portal_is_taken_back_unless_a_ring_stands_round_it(bool nextGame, bool nothingBetween, int pack = 6, int life = 50,
        bool rejuvenated = false, bool back = false)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.GreatMarsh, life);
        (game.WaypointNear, game.NothingBetween, game.Rejuvenated) = (true, nothingBetween, rejuvenated);
        service.Tracker.RunsPast(AreaId.GreatMarsh);
        if (nextGame)
            await service.Tracker.BeforeLeavingAsync(null!);
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, pack).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.KurastDocks);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(!back && (nothingBetween || pack > 6) ? null : AreaId.GreatMarsh, service.Tracker.Area);
    }

    // (The Durance of Hate behind the High Council, whose nearest waypoint is Travincal's; run4363 17:31:50, 28 December 2026.)
    [Fact]
    public async Task A_level_behind_a_boss_is_come_back_to_through_the_portal_whoever_stands_round_it_and_before_gold_is_farmed()
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.DuranceOfHateLevel2, 50);
        (game.NothingBetween, game.WaypointNear) = (true, true);
        service.Tracker.BehindABoss(AreaId.DuranceOfHateLevel2);
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, 8).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.KurastDocks);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(AreaId.DuranceOfHateLevel2, service.Tracker.Area);
        Assert.True(new Automation.Goals.GameWorthKeeping(service.Tracker, new Automation.Survival.RetreatOptions(), new Automation.Quests.Act4.ChaosSanctuaryProgress()).BossBeforeGold(onlyMercenaryHurts: false));
    }

    [Theory]
    [InlineData(AreaId.ArreatSummit, true)] // the way up is behind the character in this game alone
    [InlineData(AreaId.AncientsWay, false)]
    [InlineData(AreaId.Harrogath, false)]
    public void The_game_is_kept_while_the_character_stands_at_the_Ancients_altar(AreaId area, bool kept)
    {
        var tracker = new PortalTracker();
        tracker.Entered(area);
        Assert.Equal(kept, new Automation.Goals.GameWorthKeeping(tracker, new Automation.Survival.RetreatOptions(), new Automation.Quests.Act4.ChaosSanctuaryProgress()).Now);
    }

    [Theory]
    [InlineData(ThreatGrade.Nuisance, 0.1, true)]
    [InlineData(ThreatGrade.Nuisance, 0.3, false)] // no danger one after the other, but all of them at once
    [InlineData(ThreatGrade.Danger, 0.1, false)]
    public async Task A_pack_that_is_no_danger_to_them_does_not_close_their_portal(ThreatGrade grade, double metAtOnce, bool remembered)
    {
        var (service, legacy, game) = Make(new Combat.EngagementTests.Says(() => grade, metAtOnce));
        game.Player = FakeGame.Alive(AreaId.DisusedReliquary, life: 50); // (hurt by them: else no pack closes it)
        (game.WaypointNear, game.NothingBetween) = (true, true);
        game.Objects.Add(Portal(1, new Point(game.Player.Position.X + 3, game.Player.Position.Y), game.Player.Name));
        game.Monsters = Enumerable.Range(0, 5).Select(i => Monster(i, MonsterId.Zombie, MonsterType.Normal) with { Position = game.Player.Position }).ToList();
        legacy.OnInteract = () => game.MoveTo(AreaId.RogueEncampment);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("No room: to sell"), service, default));
        Assert.Equal(remembered ? AreaId.DisusedReliquary : null, service.Tracker.Area);
    }

    [Fact]
    public async Task Back_in_a_boss_s_level_another_portal_is_opened_at_once()
    {
        var (service, _, game) = Make();
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.Objects.Add(Portal(1, new Point(100, 115), "Another"));
        service.Tracker.Remember(AreaId.DurielsLair);
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalBack(AreaId.DurielsLair), service, default));
        Assert.Contains(game.Objects, o => o.Id == new UnitId(99));
    }

    // (An old one 3 off, beyond the bars of a Bone Prison, was taken for the new one and none was cast: run3879 22:24:10.)
    [Fact]
    public async Task A_portal_already_standing_beside_them_is_not_taken_for_the_one_being_opened()
    {
        var (service, _, game) = Make();
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.MoveTo(AreaId.DurielsLair);
        game.Objects.Add(Portal(1, game.Player!.Position, "Another"));
        await TownPortalTripHandler.Handle(new TakePortalHome("for a test"), service, default);
        Assert.Contains(game.Objects, o => o.Id == new UnitId(99));
    }

    // (Run3970 01:04:24: the prison closed round the portal opened a moment before, and another was cast.)
    [Theory]
    [InlineData(101, 100, true)]
    [InlineData(103, 100, false)] // a step beyond the bars
    [InlineData(102, 102, false)] // out between two of them
    public void A_portal_the_bars_closed_round_with_them_is_the_way_out(int x, int y, bool inside) =>
        Assert.Equal(inside, TownPortalService.Inside(new Point(x, y), [new Point(102, 100), new Point(98, 100), new Point(100, 102), new Point(100, 98)]));

    [Fact]
    public async Task Back_through_their_portal_only_to_its_own_area()
    {
        var (service, legacy, game) = Make();
        game.Objects.Add(Portal(1, new Point(100, 104), "Ayla"));
        service.Tracker.Remember(AreaId.BlackMarsh);
        Assert.False(await service.ReturnThroughPortalAsync(AreaId.ColdPlains));
        Assert.Empty(legacy.Calls);
        Assert.True(await service.ReturnThroughPortalAsync(AreaId.BlackMarsh));
        Assert.Equal(AreaId.BlackMarsh, game.Player!.Area);
    }

    [Fact]
    public void Their_own_portal_is_the_nearest_of_theirs_within_reach()
    {
        var (service, _, game) = Make();
        game.Objects.Add(Portal(1, new Point(103, 100), "Another"));
        game.Objects.Add(Portal(2, new Point(110, 100), "Ayla"));
        game.Objects.Add(Portal(3, new Point(106, 100), "Ayla"));
        var character = FakeGame.Alive(AreaId.BlackMarsh);
        Assert.Equal(new UnitId(3), service.OwnPortalHere(character, 12)?.Id);
        Assert.Null(service.OwnPortalHere(character, 5));
    }

    [Fact]
    public async Task Their_portal_comes_along_in_a_boss_s_level_when_nothing_is_near_and_it_is_more_than_three_teleports_behind()
    {
        async Task<bool> BroughtAsync(AreaId area, int behind, bool monster, int scrolls, bool onFoot = false, int away = 10, int pack = 3, MonsterType type = MonsterType.Normal,
            bool running = false, bool trapper = false, bool hard = false)
        {
            var (service, legacy, game) = Make(hops: onFoot ? null : new Hopping());
            if (hard)
                legacy.Queries!.HitHard(MonsterId.Zombie);
            game.TrapsFirst = trapper;
            game.Player = FakeGame.Alive(area);
            game.TomeKey = 5;
            game.Inventory = new Inventory
            {
                Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, scrolls)]) }],
            };
            var at = game.Player.Position;
            game.Objects.Add(Portal(1, new Point(at.X - behind, at.Y), game.Player.Name));
            if (monster)
                game.Monsters = [.. Enumerable.Range(1, pack).Select(n => Monster(n, MonsterId.Zombie, type) with { Position = new Point(at.X + away, at.Y), Mode = running ? 2u : 1u })];
            await service.BringPortalAlongAsync();
            return game.Objects.Single().Id == new UnitId(99);
        }

        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 130, monster: false, scrolls: 10));
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: false, scrolls: 10));
        // (Some hops behind is still the way out: at 35 the character opened six in 30 s, run2777; five in 7 s with it out of sight, run2780.)
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 100, monster: false, scrolls: 10));
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 130, monster: true, scrolls: 10));
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 130, monster: false, scrolls: 3));
        Assert.False(await BroughtAsync(AreaId.BlackMarsh, 130, monster: false, scrolls: 10));
        // On foot it is a way out only a run away, for the fight in sight: none through ground already cleared.
        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30));
        // Not yet with the pack still far: the character runs on to it, and the portal is too far behind again (41 steps, run4400 03:51:47).
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 42));
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: false, scrolls: 10, onFoot: true));
        // Not by a trapper with the pack running up: the traps come first (run4489 03:39:57). One that stands leaves the time for it.
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, running: true, trapper: true));
        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, running: true));
        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, trapper: true));
        // Nor for a straggler, unless it is a champion or a unique.
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, pack: 1));
        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, pack: 1, type: MonsterType.Champion));
        // Or one that strikes hard: no portal can be opened once it is in reach (run4509 09:43:28).
        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, pack: 1, hard: true));
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 20, monster: true, scrolls: 10, onFoot: true, away: 30));
        // For two only where the last one is too far to flee to, and never for one.
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 30, monster: true, scrolls: 10, onFoot: true, away: 30, pack: 2));
        Assert.True(await BroughtAsync(AreaId.ChaosSanctuary, 45, monster: true, scrolls: 10, onFoot: true, away: 30, pack: 2));
        Assert.False(await BroughtAsync(AreaId.ChaosSanctuary, 45, monster: true, scrolls: 10, onFoot: true, away: 30, pack: 1));
    }

    // Monsters no danger to a passer-by that take the share of their life the test says.
    private sealed class Taking(double share) : IThreatAssessment
    {
        private readonly ThreatReport _report = ThreatReport.None with { Grade = ThreatGrade.Nuisance, LifeShare = share };

        public ThreatReport Assess(MainPlayer character, Point spot, IReadOnlyCollection<Monster> monsters, ThreatStay stay) => monsters.Count == 0 ? ThreatReport.None : _report;

        public AreaThreat AssessArea(MainPlayer character, AreaId area) => new(_report, ThreatReport.None);

        public bool IsBeyond(MainPlayer character, Monster monster) => false;
    }

    // (36 opened in six minutes before Devilkin that take 0 to 2 % of a life; run4583 10:27:57, 31 December 2026.)
    [Theory]
    [InlineData(0.01, MonsterType.Normal, false, false)]
    [InlineData(0.01, MonsterType.Normal, true, false)] // nor for Imps whose one blow is hard, but who take next to nothing (run4660 09:01:38, 2 January 2027)
    [InlineData(0.01, MonsterType.Champion, false, true)]
    [InlineData(0.2, MonsterType.Normal, false, true)]
    public async Task No_portal_is_brought_along_for_a_pack_that_can_do_nothing_to_them(double share, MonsterType type, bool hard, bool opened)
    {
        var (service, legacy, game) = Make(new Taking(share));
        if (hard)
            legacy.Queries!.HitHard(MonsterId.Zombie);
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - 30, at.Y), game.Player.Name));
        game.Monsters = [.. Enumerable.Range(1, 3).Select(n => Monster(n, MonsterId.Zombie, type) with { Position = new Point(at.X + 30, at.Y) })];

        await service.BringPortalAlongAsync();

        Assert.Equal(new UnitId(opened ? 99u : 1u), game.Objects.Single().Id);
    }

    // (A Horadrim Ancient 13 off, no portal opened for it, and the game left three seconds later with the last one 54 behind; run4702 18:10:32, 2 January 2027.)
    [Theory]
    [InlineData(12, true)]
    [InlineData(8, false)] // upon the character before it stands
    public async Task On_foot_another_portal_is_opened_with_those_near_still_a_short_run_off(int off, bool opened)
    {
        var (service, _, game) = Make(new Taking(0.2));
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - 30, at.Y), game.Player.Name));
        game.Monsters = [.. Enumerable.Range(1, 3).Select(n => Monster(n, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + off, at.Y) })];
        await service.BringPortalAlongAsync();
        Assert.Equal(new UnitId(opened ? 99u : 1u), game.Objects.Single().Id);
    }

    // (Four Soul Killers met with the last portal 27 behind, within 25 as they came in sight; run4704 18:19:49, 2 January 2027.)
    [Theory]
    [InlineData(20, 3, true, 24, true)]
    [InlineData(20, 3, false, 24, false)] // these do not strike hard
    [InlineData(20, 2, true, 24, false)] // no pack
    [InlineData(14, 3, true, 24, false)] // near enough to flee to
    [InlineData(10, 3, true, 16, true)] // about to be met (run4707 18:56:49)
    [InlineData(10, 2, true, 16, false)]
    [InlineData(7, 3, true, 16, false)] // as soon walked to as another is open
    public async Task Before_a_pack_that_strikes_hard_another_portal_is_opened_sooner(int behind, int about, bool hard, int off, bool opened)
    {
        var (service, legacy, game) = Make(new Taking(0.2));
        if (hard)
            legacy.Queries!.HitHard(MonsterId.Zombie);
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - behind, at.Y), game.Player.Name));
        game.Monsters = [.. Enumerable.Range(1, about).Select(n => Monster(n, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + off, at.Y) })];
        await service.BringPortalAlongAsync();
        Assert.Equal(new UnitId(opened ? 99u : 1u), game.Objects.Single().Id);
    }

    // (Nineteen met 21 steps past the portal just opened for them; run4712 19:59:15, 2 January 2027.)
    [Theory]
    [InlineData(20, 3, true, true, 12, false, true)]
    [InlineData(20, 3, false, true, 12, false, false)] // these do not strike hard
    [InlineData(20, 2, true, true, 12, false, false)] // no pack
    [InlineData(20, 3, true, false, 12, false, false)] // standing: they have not seen the character
    [InlineData(6, 3, true, true, 12, false, false)] // beside it already
    [InlineData(20, 3, true, true, -12, false, false)] // on the way to it
    [InlineData(20, 3, true, true, 12, true, false)] // one who hops opens it clear of them
    public async Task A_walker_meets_a_pack_that_strikes_hard_beside_the_portal_behind_them(int behind, int about, bool hard, bool coming, int off, bool hops, bool back)
    {
        var stepping = new Stepping();
        var (service, legacy, game) = Make(new Taking(0.2), hops: hops ? new Hopping() : stepping);
        if (hard)
            legacy.Queries!.HitHard(MonsterId.Zombie);
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        stepping.OnMove = to => game.Player = game.Player with { Position = to };
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.ChaosSanctuary, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - behind, at.Y), game.Player.Name));
        game.Monsters = [.. Enumerable.Range(1, about).Select(n => Monster(n, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + off, at.Y + n), Mode = coming ? 2u : 1u })];

        Assert.Equal(back, await service.MeetAtPortalAsync());
        if (back)
            Assert.InRange(game.Player.Position.DistanceTo(new Point(at.X - behind, at.Y)), 0, 5);
        else if (!hops)
            Assert.Equal(at, game.Player.Position);
        Assert.False(await service.MeetAtPortalAsync()); // once for a pack
    }

    // (A dozen dead in one fight, and out of the game with their portal 27 steps off; run4407 06:11:57, 29 December 2026.)
    [Theory]
    [InlineData(false, 27, 2, 10, true)]
    [InlineData(false, 20, 2, 10, true)] // more than a second's run
    [InlineData(false, 14, 2, 10, false)] // near enough
    [InlineData(false, 27, 1, 10, false)] // a straggler
    [InlineData(false, 27, 2, 3, false)] // the last scrolls are for the flight
    [InlineData(true, 27, 2, 10, false)] // one who hops opens it clear of them
    public async Task A_fight_that_leads_a_walker_away_from_their_portal_gets_another_among_the_monsters(bool hops, int behind, int about, int scrolls, bool opened)
    {
        var (service, _, game) = Make(hops: hops ? new Hopping() : null);
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, scrolls)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - behind, at.Y), game.Player.Name));
        game.Monsters = [.. Enumerable.Range(1, about).Select(n => Monster(n, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + 5, at.Y) })];

        Assert.Equal(opened, await service.BringPortalIntoFightAsync());

        Assert.Equal(new UnitId(opened ? 99u : 1u), game.Objects.Single().Id);
    }

    [Theory]
    [InlineData(0.01, false)]
    [InlineData(0.2, true)]
    public async Task A_fight_with_those_who_can_do_nothing_to_them_gets_no_other_portal(double share, bool opened)
    {
        var (service, _, game) = Make(new Taking(share));
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - 27, at.Y), game.Player.Name));
        game.Monsters = [.. Enumerable.Range(1, 2).Select(n => Monster(n, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + 15, at.Y) })];

        Assert.Equal(opened, await service.BringPortalIntoFightAsync());
    }

    // (Opened among Venom Lords, 93 % of their life to 52 in 3 s: run4471 23:24:02, 29 December 2026.)
    [Theory]
    [InlineData(5, true, 0, false)]
    [InlineData(5, false, 0, true)] // none of them strikes hard
    [InlineData(15, true, 0, true)] // out of their reach
    [InlineData(5, true, 6, true)] // it keeps up: not waited for any longer
    public async Task A_way_out_among_monsters_waits_until_those_that_strike_hard_are_out_of_reach(int off, bool hard, int waited, bool opened)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Monsters = [.. Enumerable.Range(1, 2).Select(n => Monster(n, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X + off, at.Y) })];
        if (hard)
            legacy.Queries!.HitHard(MonsterId.Zombie);
        if (waited > 0)
        {
            Assert.False(await service.BringPortalIntoFightAsync());
            legacy.Clock!.Fake.Advance(TimeSpan.FromSeconds(waited));
        }

        Assert.Equal(opened, await service.BringPortalIntoFightAsync());
    }

    // (13 of 29 opened in sight of Black Souls were followed by a loss of 15 % of the character's life or more within 6 s: runs 4650 to 4693, 2 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.BlackSoul2, false)] // in their line, no wall near: a way out counts for more than what its cast costs (run4700 17:28:04)
    [InlineData(MonsterId.BlackSoul2, true)] // behind the wall, and opened there
    [InlineData(MonsterId.Zombie, false)] // these do not shoot
    public async Task A_way_out_is_opened_behind_a_wall_from_those_whose_shots_hit_hard_where_one_is_near(MonsterId who, bool wall)
    {
        var movement = new Stepping();
        var (service, legacy, game) = Make(hops: movement, data: GoldenGame.Install!.Data,
            lairs: new RetreatOptions { HitAndRunAreas = new HashSet<AreaId> { AreaId.WorldstoneKeepLevel2 } });
        game.Player = FakeGame.Alive(AreaId.WorldstoneKeepLevel2);
        var at = game.Player.Position;
        var cells = new ushort[200 * 200];
        for (var y = at.Y + 3; wall && y < at.Y + 20; y++)
            cells[y * 200 + at.X + 3] = CollisionMap.BlockWalking | CollisionMap.MissileFlight;
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.WorldstoneKeepLevel2, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        movement.OnMove = to =>
        {
            game.Player = game.Player with { Position = to };
            legacy.Clock!.Fake.Advance(TimeSpan.FromSeconds(0.5)); // (a walk takes a while)
        };
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.Monsters = [.. Enumerable.Range(1, 3).Select(n => Monster(n, who, MonsterType.Normal) with { Position = new Point(at.X + 24, at.Y) })];
        await service.BringPortalAlongAsync();

        Assert.NotEmpty(game.Objects);
        Assert.Equal(!wall, game.Player.Position == at);
    }

    // (Round a corner from nine Black Souls within 10, and no way out opened there: run4699 17:19:03, 2 January 2027.)
    [GoldenTheory]
    [InlineData(MonsterId.BlackSoul2, 8, true, true, true)]
    [InlineData(MonsterId.BlackSoul2, 8, false, false, false)]
    [InlineData(MonsterId.BlackSoul2, 4, true, false, true)] // at arm's length, if behind a wall
    [InlineData(MonsterId.BloodLord6, 8, true, true, false)] // these walk round it and strike
    public async Task Round_a_corner_from_those_that_shoot_a_way_out_is_opened(MonsterId who, int off, bool wall, bool unseen, bool opened)
    {
        var (service, legacy, game) = Make(data: GoldenGame.Install!.Data, lairs: new RetreatOptions { HitAndRunAreas = new HashSet<AreaId> { AreaId.WorldstoneKeepLevel2 } });
        game.Player = FakeGame.Alive(AreaId.WorldstoneKeepLevel2);
        var at = game.Player.Position;
        var cells = new ushort[200 * 200];
        for (var y = at.Y - 20; wall && y < at.Y + 20; y++)
            cells[y * 200 + at.X + 2] = CollisionMap.BlockWalking | CollisionMap.MissileFlight;
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.WorldstoneKeepLevel2, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, cells) });
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.Monsters = [.. Enumerable.Range(1, 3).Select(n => Monster(n, who, MonsterType.Normal) with { Position = new Point(at.X + off, at.Y) })];
        Assert.Equal(unseen, service.SeenByNone());
        Assert.Equal(opened, await service.BringPortalIntoFightAsync());
    }

    // (43 steps behind a walker among four of the High Council: run4355 14:37:49, 28 December 2026.)
    [Theory]
    [InlineData(true, 43, true)]
    [InlineData(true, 20, false)]
    [InlineData(false, 43, false)]
    public async Task A_portal_to_stand_for_a_fight_is_opened_anew_where_the_last_is_farther_than_a_walker_gets_back_to(bool onFoot, int behind, bool anew)
    {
        var (service, _, game) = Make(hops: onFoot ? null : new Hopping());
        game.Player = FakeGame.Alive(AreaId.Travincal);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(1, new Point(at.X - behind, at.Y), game.Player.Name));

        Assert.True(await service.OpenPortalHereAsync());

        Assert.Equal(new UnitId(anew ? 99u : 1u), game.Objects.Single().Id);
    }

    [Fact]
    public async Task The_portal_the_character_left_behind_counts_where_it_was_opened_when_the_game_no_longer_shows_it()
    {
        // (run2780-2781: the game drops a portal a hop or two behind from its objects; each was taken for none, 5 in 7 s.)
        var (service, _, game) = Make(hops: new Hopping());
        game.Player = FakeGame.Alive(AreaId.ChaosSanctuary);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        await service.BringPortalAlongAsync();
        Assert.Single(game.Objects);
        game.Objects.Clear();
        game.Player = game.Player with { Position = new Point(game.Player.Position.X + 80, game.Player.Position.Y) };
        await service.BringPortalAlongAsync();
        Assert.Empty(game.Objects);
    }

    // (Diablo's lightning, stood in beside the portal opened in it: 81 % to 37 %; run3873, 22 December 2026.)
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_way_home_steps_out_of_lightning_before_the_portal_is_cast_and_while_it_rises(bool rising)
    {
        var movement = new Stepping();
        var (service, legacy, game) = Make(movement: movement);
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.BlackMarsh, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        var at = game.Player.Position;
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.PortalRises = rising;
        game.Monsters = [Monster(1, MonsterId.Diablo, MonsterType.Unique) with { Position = new Point(at.X - 10, at.Y) }];
        var bolt = new Missile { Id = new UnitId(1), Name = "diablight", Position = at, Element = "ltng", Velocity = 20 };
        game.Missiles = () => (game.Objects.Count > 0) == rising && movement.Escapes.Count == 0 ? [bolt] : [];
        movement.OnEscape = () =>
        {
            Assert.Equal(rising ? 1 : 0, game.Objects.Count);
            for (var i = 0; i < game.Objects.Count; i++)
                game.Objects[i] = game.Objects[i] with { Mode = 2 };
        };
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        var to = Assert.Single(movement.Escapes);
        Assert.True(HazardService.FromRay(new Point(at.X - 10, at.Y), at, to) >= 6);
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    // (Two steps aside from the bolts of Black Souls, the portal risen at their feet, and dead; run4706 18:35:21, 2 January 2027.)
    [Fact]
    public async Task On_foot_no_step_out_of_the_bolts_of_others_leads_away_from_a_portal_that_rises()
    {
        var movement = new Stepping();
        var (service, legacy, game) = Make(movement: movement);
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.BlackMarsh, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        var at = game.Player.Position;
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.PortalRises = true;
        game.Monsters = [Monster(1, MonsterId.Zombie, MonsterType.Normal) with { Position = new Point(at.X - 10, at.Y) }];
        var bolt = new Missile { Id = new UnitId(1), Name = "willowisplightningbolt2", Position = at, Element = "ltng", Velocity = 20 };
        var looks = 0;
        game.Missiles = () =>
        {
            if (game.Objects.Count == 0)
                return [];
            if (++looks > 3)
                game.Objects[0] = game.Objects[0] with { Mode = 2 };
            return [bolt];
        };
        await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default);
        Assert.Empty(movement.Escapes);
    }

    // (Six of the High Council, whose hydras reach far, at arm's length: the portal cast among them, 71 % of their life in 0.7 s; run4229 07:06:50, 27 December 2026.)
    [Theory]
    [InlineData(2, true)]
    [InlineData(14, false)] // (one that only shoots is not outrun by a hop)
    [InlineData(14, true, true)] // (but would close the way back: Baal's cold mages, run4297 02:17:04, 28 December 2026)
    public async Task The_way_home_hops_clear_of_those_at_arms_length_however_far_they_shoot(int off, bool hops, bool waypointNear = false)
    {
        var movement = new Hopping();
        var (service, legacy, game) = Make(hops: movement, reach: 30);
        game.WaypointNear = waypointNear;
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.BlackMarsh, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Player = FakeGame.Alive(AreaId.BlackMarsh, life: 54);
        var at = game.Player.Position;
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.Monsters = [.. Enumerable.Range(0, 6).Select(i => Monster(i, MonsterId.CouncilMember, MonsterType.Minion) with { Position = new Point(at.X + off, at.Y) })];

        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("To Cain."), service, default));

        Assert.Equal(hops ? 1 : 0, movement.Hops.Count);
        Assert.All(movement.Hops, to => Assert.True(to.DistanceTo(new Point(at.X + off, at.Y)) > 15));
    }

    // (Nine Flayers round Kessra, thrown back one by one and each replaced at once, the portal never opened: run4447 17:57:31, 29 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Hemmed_in_on_foot_the_ring_is_stunned_and_the_portal_opened_where_the_character_stands(bool stuns)
    {
        var (movement, steps) = (new Hopping { OnFoot = true }, new Stepping());
        var (service, legacy, game) = Make(hops: movement, movement: steps);
        legacy.Stuns = stuns;
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.BlackMarsh, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Player = FakeGame.Alive(AreaId.BlackMarsh, life: 54);
        var at = game.Player.Position;
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        game.Monsters = [.. Enumerable.Range(0, 6).Select(i => Monster(i, MonsterId.Flayer, MonsterType.Normal) with { Position = new Point(at.X + 2, at.Y + i - 3) })];

        game.Missiles = () => [new Missile { Id = new UnitId(1), Name = "lightunique", Position = at, Element = "ltng", Velocity = 20 }];

        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));

        Assert.Equal(stuns, steps.Escapes.Count == 0); // (No step out of a bolt while the ring is held: run4487 03:12:50, 30 December 2026.)
        Assert.Equal(1, legacy.Calls.Count(c => c == "stun the crowd"));
        Assert.Equal(stuns ? 0 : 1, movement.Hops.Count); // (Walked clear only where the ring is not held.)
    }

    // (At their own portal, the step out of the beam took the time of the click home: run3969 00:46:37, 24 December 2026.)
    [Fact]
    public async Task The_way_home_through_a_portal_that_stands_already_is_the_way_out_of_the_lightning()
    {
        var movement = new Stepping();
        var (service, legacy, game) = Make(movement: movement);
        legacy.Grid = new MapGrid(new MapLevel { Id = AreaId.BlackMarsh, Bounds = new Rect(0, 0, 40, 40), Collision = new CollisionMap(200, 200, new ushort[200 * 200]) });
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        var at = game.Player.Position;
        game.Objects.Add(Portal(50, new Point(at.X + 2, at.Y), game.Player.Name) with { Mode = 1 });
        game.Monsters = [Monster(1, MonsterId.Diablo, MonsterType.Unique) with { Position = new Point(at.X - 10, at.Y) }];
        game.Missiles = () => [new Missile { Id = new UnitId(1), Name = "diablight", Position = at, Element = "ltng", Velocity = 20 }];
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Empty(movement.Escapes);
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    // (Stunned by Duriel 4 from the portal, turned to fight Duriel and out of the game at 20 % life: run4096 14:48:18, 25 December 2026.)
    [Theory]
    [InlineData(MonsterType.Normal, true)]
    [InlineData(MonsterType.Unique, false)]
    [InlineData(MonsterType.Normal, false, true)] // (Two Scarabs immune to lightning, 42 % to 19 % life: run4422 11:35:10, 29 December 2026.)
    public async Task Clicks_lost_at_the_portal_are_no_reason_to_fight_the_boss_the_character_leaves(MonsterType type, bool fights, bool immune = false)
    {
        var (service, legacy, game) = Make();
        legacy.Unhurt = immune;
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        var at = game.Player.Position;
        game.Objects.Add(Portal(50, new Point(at.X + 5, at.Y), game.Player.Name) with { Mode = 2 });
        game.Monsters = [Monster(1, MonsterId.Duriel, type) with { Position = new Point(at.X - 4, at.Y) }];
        legacy.ClicksLost = 3;
        // (And it is no quick way out meanwhile, but for a boss alone: dead 5 off it, run4708 19:24:22, 2 January 2027.)
        var kept = false;
        legacy.OnInteract = () => kept |= service.KeptFromPortal;
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(type == MonsterType.Normal, kept);
        Assert.Equal(fights, legacy.Calls.Contains("fight"));
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    // (Two clicks lost to Hephasto's blow 7 from the portal, another one opened, and dead 2 s later: run4491 04:15:48-04:15:51, 30 December 2026.)
    [Theory]
    [InlineData(MonsterType.SuperUnique, false)]
    [InlineData(MonsterType.Normal, true)] // it may well stand in the way
    public async Task A_lone_boss_whose_blows_lose_the_clicks_is_no_reason_to_open_another_portal(MonsterType type, bool another)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        game.TomeKey = 5;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Objects.Add(Portal(50, new Point(at.X + 5, at.Y), game.Player.Name) with { Mode = 2 });
        game.Monsters = [Monster(1, MonsterId.Hephasto, type) with { Position = new Point(at.X - 4, at.Y) }];
        legacy.ClicksLost = 4;
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(another, game.Objects.Exists(o => o.Id == new UnitId(99)));
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    // (An Urdar at the portal fought for 25 s, 23 off it in the end, and out of the game: run4493 04:43:00-04:43:26, 30 December 2026.)
    [Theory]
    [InlineData(0, true, 1, 1)] // gone after a few seconds, the portal beside the character: into it
    [InlineData(22, true, 1, 2)] // led away, nobody near: another
    [InlineData(0, false, 12, 1)] // still there: some seconds at a time, and the portal tried again in between
    public async Task The_way_to_the_portal_is_fought_for_a_few_seconds_at_a_time(int ledAway, bool gone, int fights, int portals)
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        (game.TomeKey, game.PortalAway) = (5, 5);
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        var at = game.Player.Position;
        game.Monsters = [Monster(1, MonsterId.Urdar, MonsterType.Normal) with { Position = new Point(at.X + 4, at.Y + 3) }];
        legacy.ClicksLost = gone ? 2 : 8;
        legacy.OnFight = () =>
        {
            game.Player = game.Player! with { Position = new Point(at.X - ledAway, at.Y) };
            if (gone)
                game.Monsters = [];
        };
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal((fights, portals), (legacy.Calls.Count(c => c == "fight"), game.PortalsOpened));
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    // (Struck out of the cast by Scarabs, the charge gone, and 3 s of waiting for a portal: run4423 11:52:53, 29 December 2026.)
    [Fact]
    public async Task A_portal_cast_struck_short_is_cast_again_at_once()
    {
        var (service, _, game) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        game.TomeKey = 5;
        game.CastsStruckShort = 1;
        game.Inventory = new Inventory
        {
            Items = [new Item { Id = new UnitId(7), Class = ItemId.TomeOfTownPortal, Location = ItemLocation.Inventory, Stats = new StatList([new Stat(StatId.Quantity, 10)]) }],
        };
        Assert.True(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Equal(0, game.CastsStruckShort);
        Assert.Contains(game.Objects, o => o.Id == new UnitId(99));
        Assert.Equal(AreaId.RogueEncampment, game.Player!.Area);
    }

    [Fact]
    public async Task No_scroll_and_no_portal_standing_is_no_way_home()
    {
        var (service, legacy, game) = Make();
        game.Player = FakeGame.Alive(AreaId.BlackMarsh);
        Assert.False(await TownPortalTripHandler.Handle(new TakePortalHome("Life is low."), service, default));
        Assert.Empty(legacy.Calls);
        Assert.Null(service.Tracker.Area);
    }

    // ---- Fixture ----

    // (Alive, so the monster reads count it among the enemies: stage 69, step 13.)
    private static Monster Monster(int id, MonsterId kind, MonsterType type) =>
        new() { Id = new UnitId((uint)(100 + id)), Class = kind, Type = type, Position = new Point(102, 100), Stats = new StatList([new Stat(StatId.Life, 100)]) };

    private static GameObject Portal(uint id, Point at, string owner) =>
        new() { Id = new UnitId(id), Class = ObjectId.TownPortal, Position = at, Owner = owner, Mode = 2 };

    private static (TownPortalService Service, Legacy Legacy, Game Game) Make(IThreatAssessment? threats = null, IMovement? movement = null, RetreatOptions? lairs = null,
        AreaId? fledTwice = null, IMovement? hops = null, int reach = 0, GameDatabase? data = null)
    {
        var game = new Game { Player = FakeGame.Alive(AreaId.RogueEncampment) };
        var legacy = new Legacy(game);
        var clock = new FakeClock();
        var input = new KeptInput();
        var reader = game.Reader;
        var none = new NoRetreat();
        var retreat = new Retreat(lairs ?? new RetreatOptions(), clock, none.Player, RecordingBus.Over(none),
            new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(none));
        if (fledTwice is { } fled)
        {
            none.Where = fled;
            Assert.True(retreat.ToTownAsync("Hurt.").IsCompletedSuccessfully);
            Assert.True(retreat.ToTownAsync("Hurt.").IsCompletedSuccessfully);
        }

        var ui = new GameUi(reader, new GameDatabase(new NoFiles()), input, new Area(), () => throw new InvalidOperationException("No player read."),
            () => throw new InvalidOperationException("No keys read."), clock, message => throw new InvalidOperationException(message), HdLayout.Default);
        var inventory = new D2Dotnet.Automation.Steps.Panels.InventoryPanel(reader, input, () => throw new InvalidOperationException("No keys read."), clock, HdLayout.Default);
        // (Stage 69, step 13: the ILegacyTownPortal seam is retired; the roles it forwarded to, faked by Legacy as the seam was,
        // over the game's monsters, panels and a real ProofTrail whose pictures Legacy notes.)
        var reporter = new ActivityReporter(clock.Time);
        var heart = FakeGame.Heart(() => game.Player!);
        var roles = new TownPortalRoles(heart, legacy, legacy, new Lazy<IFieldUpkeep>(legacy), legacy,
            new PanelCloser(reader, input, clock), new MonsterQueries(reader, data ?? new GameDatabase(new NoFiles()), legacy, new Lazy<IHurtCheck>(() => legacy)), legacy,
            new HazardService(reader, heart, legacy, movement ?? new NoMovement(), reporter, clock),
            new Lazy<TeleportMobility>(() => throw new InvalidOperationException("No teleport in this fixture.")), legacy, legacy.Proof) { TrapsFirst = (_, _) => game.TrapsFirst, BlindCrowd = legacy.BlindCrowd, StunCrowd = legacy.StunCrowd, Bus = RecordingBus.Over(new PortalInSight(game), legacy), WaypointNear = _ => game.WaypointNear, NothingBetween = _ => game.NothingBetween, Rejuvenated = () => game.Rejuvenated, LeftByWaypoint = area => game.LeftByWaypoint + (area == game.OneBefore ? -1 : 0), FightsBesideBosses = () => game.FightsBesideBosses, Threats = threats, ReachOf = _ => reach, Reaches = (from, to) => from.DistanceTo(to) <= 25 };
        var service = new TownPortalService(reader, clock, new FakeTransitions { OnLoading = legacy.WaitWhileLoading, OnArea = legacy.WaitForArea }, new TomeCaster(game), inventory, ui, reporter, new PortalTracker(),
            new ArrivalOptions(), retreat, hops ?? new NoMovement(), roles);
        (legacy.Queries, legacy.Clock) = (roles.Monsters, clock);
        return (service, legacy, game);
    }

    internal sealed class Game : IGameReadSource
    {
        public MainPlayer? Player { get; set; }

        public List<GameObject> Objects { get; } = [];

        public bool TrapsFirst { get; set; }

        // (The monsters at the portal, as the monster reads read them.)
        public List<Monster> Monsters { get; set; } = [];

        public Inventory Inventory { get; set; } = new();

        public int? TomeKey { get; set; }

        /// <summary>The portal cast is seen rising first (mode 1), not open at once.</summary>
        public bool PortalRises { get; set; }

        // How many casts of the tome are struck short: the charge gone, and no portal.
        public int CastsStruckShort { get; set; }

        public Func<List<Missile>> Missiles { get; set; } = static () => [];

        /// <summary>The portals opened with the tome's key, and how far from the character each rises.</summary>
        public int PortalsOpened { get; set; }

        public int PortalAway { get; set; } = 2;

        public bool WaypointNear { get; set; }

        public bool NothingBetween { get; set; }

        public bool Rejuvenated { get; set; }

        public int? LeftByWaypoint { get; set; }

        /// <summary>The level the waypoint's way comes to one before the others.</summary>
        public AreaId? OneBefore { get; set; }

        public bool FightsBesideBosses { get; set; }

        public GameReader Reader { get; }

        public Game() =>
            Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => Player,
            "Objects" => (object)Objects.ToList(),
            "Monsters" => Monsters.ToList(),
            "Missiles" => Missiles(),
            "Inventory" => Inventory,
            "Menus" => default(OpenMenus),
            "IsInGame" or "PlayerInWorld" => Player is not null,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;

        public void MoveTo(AreaId area) => Player = Player! with { Area = area };
    }

    // (Stage 69, step 13: was the ILegacyTownPortal seam's fake; now fakes of the roles it forwarded to: the act's map, its
    // town and routes (an act of Rogue Encampment, Cold Plains, Stony Field, Dark Wood and Black Marsh in a row), the object
    // click, the click through memory, the survival check, the cursor, the fight, the grid, the aim and the pictures, each
    // call noted as before.)
    private sealed class Legacy : IActMap, IObjectUse, IUnitClicks, IFieldUpkeep, ICursorClearer, INearbyFight, IPlayerGrid, IScreenAim, IScreenshots, IHurtCheck
    {
        private readonly Game _game;

        public MonsterQueries? Queries { get; set; }

        public FakeClock? Clock { get; set; }

        public Legacy(Game game)
        {
            _game = game;
            var events = new AutomationEventBus();
            Proof = new ProofTrail(this, events, new AreaArrivalGuard(events));
            events.Subscribe<KeyMoment>(e => Calls.Add($"proof: {e.Moment}"));
        }

        public List<string> Calls { get; } = [];

        // Whether none of the character's skills hurts the monsters.
        public bool Unhurt { get; set; }

        public bool CanHurt(MainPlayer player, Monster monster) => !Unhurt;

        /// <summary>The failures and moments pictured: noted as "failure: ..." and "proof: ...".</summary>
        public ProofTrail Proof { get; }

        public AreaId Town => AreaId.RogueEncampment;

        // ---- IActMap (the town and the routes) ----

        public GeneratedAct Act { get; } = new()
        {
            Act = ActId.Act1,
            Levels = [.. Chain(AreaId.RogueEncampment, AreaId.ColdPlains, AreaId.StonyField, AreaId.DarkWood, AreaId.BlackMarsh, AreaId.TamoeHighland)],
        };

        public GeneratedAct? KnownAct => Act;

        private static IEnumerable<MapLevel> Chain(params AreaId[] areas) =>
            areas.Select((area, i) => new MapLevel
            {
                Id = area,
                Bounds = new Rect(i * 10, 0, 10, 10),
                Exits = [.. new[] { i - 1, i + 1 }.Where(j => j >= 0 && j < areas.Length).Select(j => new LevelExit(areas[j], new Point(1, 1), ExitKind.Seam))],
            });

        // ---- IObjectUse ----

        // (The fixture's portal leads to whichever area the caller waits for: the Black Marsh or Duriel's lair.)
        public List<CancellationToken> Tokens { get; } = [];

        public UnitId? Only { get; private set; }

        public Task<bool> UseObjectAsync(ObjectId objectClass, Func<bool>? until = null, UnitId? only = null, CancellationToken cancellationToken = default)
        {
            Tokens.Add(cancellationToken);
            Only = only;
            return Task.FromResult(UseObject(objectClass, until!));
        }

        public bool UseObject(ObjectId objectClass, Func<bool> until)
        {
            Calls.Add($"use {objectClass}");
            foreach (var area in new[] { AreaId.BlackMarsh, AreaId.DurielsLair })
            {
                _game.MoveTo(area);
                if (until())
                    return true;
            }

            _game.MoveTo(Town);
            return false;
        }

        // ---- IUnitClicks ----

        public Task<bool> ClickAsync(UnitRef unit, bool onScreen = false, CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("No click on a unit by the portals.");

        public Action? OnInteract { get; set; }

        /// <summary>The clicks that do nothing before one is taken.</summary>
        public int ClicksLost { get; set; }

        public Task InteractAsync(UnitRef unit, bool right = false, (int X, int Y)? aim = null, CancellationToken cancellationToken = default)
        {
            Interact(unit.Type, unit.Id, unit.Position);
            return Task.CompletedTask;
        }

        public void Interact(UnitType type, UnitId id, Point position)
        {
            Calls.Add($"click {type} {id.Value}");
            OnInteract?.Invoke();
            if (ClicksLost-- > 0)
                return;
            _game.MoveTo(Town);
        }

        public void WaitWhileLoading() => Calls.Add("loading");

        public bool Stuns { get; set; }

        public Task<bool> StunCrowd(CancellationToken cancellationToken)
        {
            Calls.Add("stun the crowd");
            return Task.FromResult(Stuns);
        }

        public Task BlindCrowd(CancellationToken cancellationToken)
        {
            Calls.Add("blind the crowd");
            return Task.CompletedTask;
        }

        public bool WaitForArea(AreaId area, int seconds) => _game.Player!.Area == area;

        // ---- IFieldUpkeep ----

        public Task DrinkIfNeededAsync(MainPlayer player, CancellationToken cancellationToken = default) => Task.CompletedTask;

        // ---- ICursorClearer ----

        public Task ClearCursorAsync(CancellationToken cancellationToken = default)
        {
            Calls.Add("clear cursor");
            return Task.CompletedTask;
        }

        // ---- INearbyFight ----

        public Task FightNearbyAsync(int range, Func<Monster, bool>? worth = null, CancellationToken cancellationToken = default)
        {
            Calls.Add("fight");
            return Task.CompletedTask;
        }

        // ---- IMonsterFight ----

        public Action? OnFight { get; set; }

        public Task FightAsync(UnitId id, int seconds, CancellationToken cancellationToken = default)
        {
            Calls.Add("fight");
            OnFight?.Invoke();
            return Task.CompletedTask;
        }

        // ---- IPlayerGrid ----

        public MapGrid? Grid { get; set; }

        public MapGrid GridHere() => Grid ?? throw new InvalidOperationException("No grid in this fixture.");

        public string StallFlags(Point from, Point to) => throw new InvalidOperationException("No grid in this fixture.");

        public MapGrid? KnownGrid => null;

        // ---- IScreenAim ----

        public (int X, int Y) Aim(Point player, Point target, int aimHeight) => default;

        public (int X, int Y) ToScreen(Point player, Point target, int aimHeight = 0) => default;

        public int AimHeightFor(Monster monster) => 0;

        // ---- IScreenshots (the ProofTrail's failures) ----

        public string Folder => "";

        public string? Screenshot(string reason)
        {
            Calls.Add($"failure: {reason}");
            return null;
        }

        public string? Save(string folder, string prefix, string reason, bool log) => null;

        public void KeepWithinBudget()
        {
        }

        public void Flush()
        {
        }
    }

    // (The steps aside, noted.)
    private sealed class Stepping : IMovement
    {
        public List<Point> Escapes { get; } = [];

        public Action? OnEscape { get; set; }

        public Action<Point>? OnMove { get; set; }

        public bool Can(MobilityKind kind) => false;

        public bool Can(MobilityKind kind, MoveContext context) => false;

        public bool Has(MobilityKind kind) => false;

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default)
        {
            Escapes.Add(to);
            OnEscape?.Invoke();
            return Task.FromResult(true);
        }

        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default)
        {
            OnMove?.Invoke(request.To);
            return Task.FromResult<MobilityKind?>(null);
        }
    }

    // (A character who teleports: the hops, noted.)
    private sealed class Hopping : IMovement
    {
        public List<Point> Hops { get; } = [];

        public bool OnFoot { get; init; }

        public bool Can(MobilityKind kind) => !OnFoot;

        public bool Can(MobilityKind kind, MoveContext context) => !OnFoot;

        public bool Has(MobilityKind kind) => !OnFoot;

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(true);

        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default)
        {
            Hops.Add(request.CastTo ?? request.To);
            return Task.FromResult<MobilityKind?>(OnFoot ? MobilityKind.Walk : MobilityKind.Blink);
        }
    }

    private sealed class NoMovement : IMovement
    {
        public bool Can(MobilityKind kind) => false;

        public bool Can(MobilityKind kind, MoveContext context) => false;

        public bool Has(MobilityKind kind) => false;

        public IReadOnlyList<SkillId> RequiredSkills => [];

        public Task<bool> MoveToAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(MoveTo(to));
        public Task<bool> EscapeAsync(Point to, CancellationToken cancellationToken = default) => Task.FromResult(Escape(to));
        public Task<MobilityKind?> MoveAsync(MoveRequest request, CancellationToken cancellationToken = default) => Task.FromResult(Move(request));

        public bool MoveTo(Point to) => false;

        public bool Escape(Point to) => false;

        public MobilityKind? Move(MoveRequest request) => null;
    }

    // (Stage 69, step 7: was the ILegacyRetreat seam's fake; the retreat's portal home, travel and healer, doing nothing.)
    private sealed class NoRetreat : D2Dotnet.Automation.Navigation.ITraveler
    {
        public AreaId Town => AreaId.RogueEncampment;

        public AreaId Where { get; set; } = AreaId.RogueEncampment;

        public MainPlayer Player() => FakeGame.Alive(Where);

        public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default) => Task.FromResult(false);

        public bool HasRouteToTown(AreaId from) => true;

        public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException("No walk as a traveller is asked here.");

        public Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default) => Task.CompletedTask;
    }

    // (The tome's key, when the game has one: their portal opens beside them, their old one closed, a scroll less.)
    private sealed class TomeCaster(Game game) : ISkillCaster
    {
        public int? KeyFor(SkillId skill) => game.TomeKey;

        public Task<RightSkillSelection> SelectRightAsync(MainPlayer player, SkillId skill, SkillSelectTiming timing, string why,
            CancellationToken cancellationToken = default) => Task.FromResult(RightSkillSelection.NoKey);

        public Task<bool> PressOrCastAsync(MainPlayer player, SkillId skill, int key, Action aim, string why,
            CancellationToken cancellationToken = default)
        {
            if (game.CastsStruckShort > 0)
            {
                game.CastsStruckShort--;
                game.Inventory = game.Inventory with { Items = [.. game.Inventory.Items.Select(i => i.Class == ItemId.TomeOfTownPortal
                    ? i with { Stats = new StatList([new Stat(StatId.Quantity, (i.GetStat(StatId.Quantity) ?? 0) - 1)]) } : i)] };
                return Task.FromResult(true);
            }

            game.Objects.RemoveAll(o => o.Owner == player.Name);
            game.Objects.Add(Portal(99 + (uint)game.PortalsOpened++, new Point(player.Position.X + game.PortalAway, player.Position.Y), player.Name) with { Mode = game.PortalRises ? 1u : 2u });
            return Task.FromResult(true);
        }
    }

    private sealed class Area : IClientArea
    {
        public (int X, int Y, int Width, int Height) ClientArea() => (0, 0, 1280, 720);
    }

    private sealed class NoFiles : IGameFileProvider
    {
        public bool Exists(string path) => false;

        public byte[]? ReadFile(string path) => null;

        public IEnumerable<string> EnumerateFiles(string directory) => [];
    }

    [Fact]
    public void A_boss_waits_at_the_portal_only_after_two_arrivals_between_which_it_lost_no_life()
    {
        var tracker = new PortalTracker();
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 78);
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 69);
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 61);
        Assert.False(tracker.BossWaitsAt(AreaId.DurielsLair));
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 61);
        Assert.True(tracker.BossWaitsAt(AreaId.DurielsLair));

        // Another opened a few steps from it is waited at as well; one well away from it is not.
        tracker.Open(AreaId.DurielsLair, new Point(100, 100));
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 61);
        tracker.Open(AreaId.DurielsLair, new Point(105, 100));
        Assert.True(tracker.BossWaitsAt(AreaId.DurielsLair));
        tracker.Open(AreaId.DurielsLair, new Point(130, 100));
        Assert.False(tracker.BossWaitsAt(AreaId.DurielsLair));
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 61);
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 61);
        Assert.True(tracker.BossWaitsAt(AreaId.DurielsLair));

        // In on foot: the next portal is another one.
        tracker.WalksInstead();
        Assert.False(tracker.BossWaitsAt(AreaId.DurielsLair));
        tracker.CameOut(AreaId.DurielsLair, MonsterId.Duriel, 61);
        Assert.False(tracker.BossWaitsAt(AreaId.DurielsLair));
    }

    [Theory]
    [InlineData(41, true)]
    [InlineData(600, false)]
    [InlineData(null, false)]
    public void A_mercenary_who_died_soon_after_they_were_brought_back_is_no_help_at_the_boss(int? secondsLived, bool atOnce)
    {
        var back = new DateTime(2026, 12, 23, 10, 0, 0, DateTimeKind.Utc);
        Assert.Equal(atOnce, MercenaryService.DiedAtOnce((back, secondsLived is { } s ? back.AddSeconds(s) : null)));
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
