using Wolverine;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 53 of the architecture's migration: the quest shapes. QuestActivity's template (the quest items kept before the quest's
/// steps; the old IQuest's defaults; the goal met from the quest log), QuestSteps' shapes (Travel, Locate, ClearAround,
/// Interact, PickUp, FetchFrom merging FetchQuestItem, KhalimPartQuest and Act3.FetchFrom, VisitAllPresets as Terror's
/// End's seals, Transmute, KillBoss, TakeObjectPortal, DeliverTo) and the quest weapon worn for a moment (WieldScope,
/// its id kept on disk). The game is a <see cref="FakeGameState"/> the fake bot reads and answers each step in.
/// </summary>
public sealed class QuestShapesTests
{
    private static readonly Point Start = new(1000, 1000);

    [Fact]
    public async Task Steps_wait_for_Run_and_go_in_order()
    {
        var (bot, services, _) = World();
        var steps = new QuestSteps(services, "Act2TheHoradricStaff").Travel(AreaId.HallsOfTheDeadLevel3).TravelToTown().PickUp(20);
        Assert.Equal(3, steps.Count);
        Assert.Empty(bot.Calls);

        await steps.RunAsync();

        Assert.Equal(["TravelTo HallsOfTheDeadLevel3", "TravelTo LutGholein", "PickUpNearby 20"], bot.Calls);
    }

    [Fact]
    public async Task FetchFrom_after_ClearAround_clicks_the_chest_once_and_picks_up_the_item()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        bot.Show(new GameObject { Id = new UnitId(40), Class = ObjectId.HoradricCubeChest, Position = new Point(1100, 1040) });
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;

        await new QuestSteps(services, "Act2TheHoradricStaff")
            .Travel(AreaId.HallsOfTheDeadLevel3)
            .ClearAround(ObjectId.HoradricCubeChest, radius: 15)
            .FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube)
            .RunAsync();

        Assert.Equal(
        [
            "TravelTo HallsOfTheDeadLevel3", "WalkTo (1100, 1040) within 8", "FightNearby 15", "KeepQuestItem HoradricCube",
            "Proof at the HoradricCubeChest", "UseObject HoradricCubeChest", "PickUpNearby 8",
            "Proof got the HoradricCube",
        ], bot.Calls);
        Assert.True(bot.HasItem(ItemId.HoradricCube));
        // (The cube lies at once in the fake: no wait for it to land, and none of a fixed length.)
        Assert.Empty(bot.Clock.Waits);
        Assert.Contains("Act2TheHoradricStaff: got the HoradricCube.", log.Lines);
    }

    // (Lam Esen's Tome fell a few steps off among 28, and the first step to it came 1.3 s after the click, half a second of it once it lay: run4657 07:43:17, 2 January 2027.)
    [Theory]
    [InlineData(6, true)]
    [InlineData(2, false)] // at their feet: no step
    public async Task A_quest_s_item_that_falls_a_few_steps_off_is_gone_to_while_it_falls(int off, bool goes)
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        bot.Show(new GameObject { Id = new UnitId(40), Class = ObjectId.HoradricCubeChest, Position = new Point(1100, 1040) });
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;
        var fell = default(Point);
        bot.OnUse = _ =>
        {
            fell = new Point(bot.Player().Position.X + off, bot.Player().Position.Y);
            bot.SetItemsTo([.. bot.ReadItems().Select(i => i.Class == ItemId.HoradricCube ? i with { Position = fell, IsDropping = true } : i)]);
        };

        await new QuestSteps(services, "Act2TheHoradricStaff").Travel(AreaId.HallsOfTheDeadLevel3).ClearAround(ObjectId.HoradricCubeChest, radius: 15)
            .FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube).RunAsync();

        var used = bot.Calls.IndexOf("UseObject HoradricCubeChest");
        Assert.Equal(goes ? $"WalkWithoutFighting ({fell.X}, {fell.Y}) within 2" : "PickUpNearby 8", bot.Calls[used + 1]);
        Assert.True(bot.HasItem(ItemId.HoradricCube));
    }

    [Fact]
    public async Task FetchFrom_alone_locates_walks_up_and_fights_round_first()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;

        await new QuestSteps(services, "Act2TheHoradricStaff").FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube).RunAsync();

        Assert.Equal(["KeepQuestItem HoradricCube", "WalkTo (1100, 1040) within 8", "FightNearby 25", "Proof at the HoradricCubeChest"], bot.Calls.Take(4));
        Assert.Contains("Act2TheHoradricStaff: the HoradricCube from the HoradricCubeChest in BloodMoor.", log.Lines);
    }

    [Fact]
    public async Task FetchFrom_takes_the_class_the_level_places_and_the_one_the_game_shows()
    {
        // The three Khalim chests (KhalimPartQuest): the level places the second; the game shows the third there.
        var (bot, services, log) = World();
        bot.Presets[ObjectId.KhalimChest2] = new Point(1050, 1000);
        bot.Show(new GameObject { Id = new UnitId(41), Class = ObjectId.KhalimChest3, Position = new Point(1050, 1001) });
        bot.Drops[ObjectId.KhalimChest3] = ItemId.KhalimsEye;

        await new QuestSteps(services, "Act3KhalimsWill")
            .FetchFrom(ObjectId.KhalimChest1, ItemId.KhalimsEye, new FetchOptions { AlsoPlacedAs = [ObjectId.KhalimChest2, ObjectId.KhalimChest3] })
            .RunAsync();

        Assert.Contains("UseObject KhalimChest3", bot.Calls);
        Assert.Contains("At the KhalimChest3 (the map places a KhalimChest2).", log.Lines);
        Assert.True(bot.HasItem(ItemId.KhalimsEye));
    }

    [Fact]
    public async Task FetchFrom_fails_when_the_item_never_comes_and_when_nothing_is_placed()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new QuestSteps(services, "Act2TheHoradricStaff").FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube).RunAsync());
        Assert.Equal("No HoradricCube after the HoradricCubeChest.", stuck.Message);

        // The Act 1 quests stopped with BotStopped (AutomationStoppedException) rather than Stuck.
        var stopped = await Assert.ThrowsAsync<AutomationStoppedException>(async () =>
            await new QuestSteps(services, "Act1ToolsOfTheTrade").FailingWith(r => new AutomationStoppedException(r))
                .FetchFrom(ObjectId.Malus, ItemId.HoradricMalus).RunAsync());
        Assert.Equal("BloodMoor has no Malus.", stopped.Message);
        Assert.IsNotType<NavigationStuckException>(stopped);
    }

    [Fact]
    public async Task FetchFrom_fights_what_the_altar_calls_until_the_item_is_carried()
    {
        // Act3.FetchFrom: the Gidbinn's altar calls Flayers; one of them drops the Gidbinn after two rounds.
        var (bot, services, _) = World();
        bot.Presets[ObjectId.GidbinnAltarDecoy] = new Point(1020, 1000);
        bot.Show(new GameObject { Id = new UnitId(42), Class = ObjectId.GidbinnAltarDecoy, Position = new Point(1020, 1000) });
        bot.Put("Monsters", new List<Monster> { Flayer(1, new Point(1030, 1000)) });
        var rounds = 0;
        bot.OnFight = range =>
        {
            if (range == 30 && ++rounds == 2)
            {
                bot.Put("Monsters", new List<Monster>());
                bot.DropOnGround(ItemId.TheGidbinn, new Point(1025, 1000));
            }
        };

        await new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn,
                new FetchOptions { AlsoPlacedAs = [ObjectId.GidbinnAltarDecoy], ArriveWithin = 6, FightWhatItCalls = true })
            .RunAsync();

        Assert.Contains("WalkTo (1020, 1000) within 6", bot.Calls);
        Assert.Contains("UseObject GidbinnAltarDecoy", bot.Calls);
        Assert.Equal(2, bot.Calls.Count(c => c == "PickUpNearby 30"));
        Assert.True(bot.HasItem(ItemId.TheGidbinn));
    }

    [Fact]
    public async Task FetchFrom_gives_up_on_the_called_once_they_had_time_to_come_and_it_stays_quiet()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.GidbinnAltar] = new Point(1020, 1000);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, new FetchOptions { FightWhatItCalls = true }).RunAsync());

        Assert.Equal("No TheGidbinn after the GidbinnAltar.", stuck.Message);
        // (The altar's Flayers are there some 8 s after it opens: run3960 22:59:40, left after 2.4 s three times.)
        Assert.Equal(25, bot.Calls.Count(c => c == "PickUpNearby 30"));
        Assert.Equal(TimeSpan.FromSeconds(20), bot.Clock.Fake.GetUtcNow() - Noon);
    }

    // (They came up two or three hops off while the character waited beside the altar; run4025 20:52:18, 24 December 2026.)
    [Fact]
    public async Task What_the_altar_calls_is_gone_to_when_it_comes_up_far_off()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.GidbinnAltar] = new Point(1020, 1000);
        bot.Show(new GameObject { Id = new UnitId(42), Class = ObjectId.GidbinnAltar, Position = new Point(1020, 1000) });
        var old = Flayer(1, new Point(1080, 1000));
        bot.Put("Monsters", new List<Monster> { old });
        var ranges = new List<int>();
        var opened = false;
        bot.OnFight = range =>
        {
            if (!opened && bot.Calls.Contains("UseObject GidbinnAltar"))
            {
                opened = true;
                bot.Put("Monsters", new List<Monster> { old, Flayer(2, new Point(bot.Player().Position.X + 50, 1000)) });
                return;
            }

            if (!opened)
                return;
            ranges.Add(range);
            if (range >= 50)
                bot.DropOnGround(ItemId.TheGidbinn, new Point(1025, 1000));
        };

        await new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, new FetchOptions { ArriveWithin = 6, FightWhatItCalls = true }).RunAsync();

        Assert.Equal([50], ranges); // (the one new since it opened, not the nearest of what stood there)
        Assert.True(bot.HasItem(ItemId.TheGidbinn));
    }

    // (Lam Esen's Tome left lying a step away for a mage 20 off, and the game left six seconds later: run4349 13:44:23-13:44:29, 28 December 2026.)
    [Theory]
    [InlineData(ObjectId.LamEsensTome, ItemId.LamEsensTome, true, 0)]
    [InlineData(ObjectId.Malus, ItemId.HoradricMalus, false, 0)]
    [InlineData(ObjectId.LamEsensTome, ItemId.LamEsensTome, true, 25)] // fallen far off: what stands about is fought first
    [InlineData(ObjectId.Malus, ItemId.HoradricMalus, false, 12)]
    public async Task A_quest_s_item_at_their_feet_is_taken_before_anything_is_fought(ObjectId container, ItemId item, bool calls, int off)
    {
        var (bot, services, _) = World();
        bot.Presets[container] = new Point(1020, 1000);
        bot.Show(new GameObject { Id = new UnitId(42), Class = container, Position = new Point(1020, 1000) });
        var fought = 0;
        bot.OnFight = _ => fought += bot.Calls.Contains($"UseObject {container}") ? 1 : 0;
        bot.Put("Monsters", new List<Monster> { Flayer(1, new Point(1035, 1000)) });
        var steps = new QuestSteps(services, "Quest").Locate(container).ClearAroundLocated().InteractWithLocated(until: () =>
        {
            if (!bot.ReadItems().Any(i => i.Class == item))
                bot.DropOnGround(item, new Point(bot.Player().Position.X + off, bot.Player().Position.Y));
            return true;
        }).FetchFrom(container, item, new FetchOptions { ArriveWithin = 6, FightWhatItCalls = calls });

        await steps.RunAsync();

        Assert.True(bot.HasItem(item));
        Assert.Equal(off > 8, fought > 0);
    }

    [Fact]
    public async Task FetchFrom_gives_up_on_the_called_after_a_minute()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.GidbinnAltar] = new Point(1020, 1000);
        bot.Put("Monsters", new List<Monster> { Flayer(1, new Point(1030, 1000)) });

        await Assert.ThrowsAsync<NavigationStuckException>(() => new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, new FetchOptions { FightWhatItCalls = true }).RunAsync());

        // With one 30 off to fight, a round every 100 ms, not every 800: the next would start past the minute.
        Assert.Equal(600, bot.Calls.Count(c => c == "PickUpNearby 30"));
        Assert.Equal(TimeSpan.FromMinutes(1), bot.Clock.Fake.GetUtcNow() - Noon);
    }

    [Fact]
    public async Task Interact_with_what_Locate_found_and_its_failure()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.Malus] = new Point(1010, 1010);
        bot.Show(new GameObject { Id = new UnitId(43), Class = ObjectId.Malus, Position = new Point(1010, 1010) });
        bot.Drops[ObjectId.Malus] = ItemId.HoradricMalus;

        await new QuestSteps(services, "Act1ToolsOfTheTrade")
            .Locate(ObjectId.Malus).ClearAroundLocated().InteractWithLocated(until: () => bot.ReadItems().Any(i => i.Class == ItemId.HoradricMalus))
            .PickUp().RunAsync();
        Assert.True(bot.HasItem(ItemId.HoradricMalus));

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new QuestSteps(services, "Act1TheSearchForCain")
            .Interact(ObjectId.InifussTree, until: () => false, failure: "Could not use the Tree of Inifuss.").RunAsync());
        Assert.Equal("Could not use the Tree of Inifuss.", stuck.Message);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await new QuestSteps(services, "x").ClearAroundLocated().RunAsync());
    }

    [Fact]
    public async Task VisitAllPresets_goes_nearest_first_opens_each_and_acts_at_each()
    {
        // Terror's End's seals: placed at 300, 100 and 200 from them; the nearest each time.
        var (bot, services, log) = World();
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1300, 1000);
        bot.Presets[ObjectId.DiabloSeal2] = new Point(1100, 1000);
        bot.Presets[ObjectId.DiabloSeal3] = new Point(1200, 1000);
        bot.Show(
            new GameObject { Id = new UnitId(51), Class = ObjectId.DiabloSeal1, Position = new Point(1300, 1000) },
            new GameObject { Id = new UnitId(52), Class = ObjectId.DiabloSeal2, Position = new Point(1100, 1000), Mode = 2 },
            new GameObject { Id = new UnitId(53), Class = ObjectId.DiabloSeal3, Position = new Point(1200, 1000) });
        var visited = new List<ObjectId>();

        await new QuestSteps(services, "Act4TerrorsEnd")
            .VisitAllPresets([ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4], (seal, _) =>
            {
                visited.Add(seal);
                return Task.CompletedTask;
            })
            .RunAsync();

        Assert.Equal([ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal1], visited);
        Assert.Equal(["UseObject DiabloSeal3", "UseObject DiabloSeal1"], bot.Calls.Where(c => c.StartsWith("UseObject", StringComparison.Ordinal)));
        Assert.Equal(3, bot.Calls.Count(c => c == "FightNearby 30"));
        Assert.Contains("DiabloSeal1 is open.", log.Lines);
        Assert.Equal(new Point(1300, 1000), bot.ReadPlayer()!.Position);

        var none = await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal4, ObjectId.DiabloSeal5]).RunAsync());
        Assert.Equal("BloodMoor places no DiabloSeal4 or DiabloSeal5.", none.Message);
    }

    // The Grand Vizier met on the way to the next seal, whom only the blasts of the guards' bodies hurt, was left for later until none were left: run4512, 30 December 2026.
    [Fact]
    public async Task VisitAllPresets_leaves_the_way_for_what_it_meets_and_goes_on_with_it_after()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1100, 1000);
        var met = 0;
        await new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal1], options: new VisitOptions
        {
            Operate = false,
            StopsFor = () => met == 0,
            WhenMet = _ =>
            {
                Assert.DoesNotContain("FightNearby 30", bot.Calls);
                met++;
                return Task.CompletedTask;
            },
        }).RunAsync();
        Assert.Equal(1, met);
        Assert.Equal(new Point(1100, 1000), bot.ReadPlayer()!.Position);
        Assert.Contains("FightNearby 30", bot.Calls);
    }

    // Gold at the Chaos Sanctuary's edge took the character into the River of Flame: "No DiabloSeal3 in sight" (run3872, 22 December 2026).
    [Fact]
    public async Task VisitAllPresets_goes_back_when_the_walk_led_over_the_levels_edge()
    {
        var (bot, services, log) = World();
        var level = bot.Player().Area;
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1100, 1000);
        bot.OnWalk = () =>
        {
            bot.OnWalk = null;
            bot.Put("MainPlayer", bot.Player() with { Area = AreaId.RiverOfFlame });
        };

        await new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal1], options: new VisitOptions { Operate = false, ArriveWithin = 8 }).RunAsync();

        Assert.Equal(["WalkTo (1100, 1000) within 8", $"TravelTo {level}", "WalkTo (1100, 1000) within 8", "FightNearby 30"], bot.Calls);
        Assert.Contains("Act4TerrorsEnd: over the edge into RiverOfFlame: back for DiabloSeal1.", log.Lines);
    }

    // Driven over it twice, the seal was taken for visited without having been seen (run3921, 23 December 2026).
    [Fact]
    public async Task VisitAllPresets_goes_back_over_the_levels_edge_each_time_and_gives_up_in_the_end()
    {
        var (bot, services, _) = World();
        var level = bot.Player().Area;
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1100, 1000);
        var crossings = 2;
        bot.OnWalk = () =>
        {
            if (crossings-- > 0)
                bot.Put("MainPlayer", bot.Player() with { Area = AreaId.RiverOfFlame });
        };
        var options = new VisitOptions { Operate = false, ArriveWithin = 8 };

        await new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal1], options: options).RunAsync();
        Assert.Equal(2, bot.Calls.Count(c => c == $"TravelTo {level}"));
        Assert.Equal("FightNearby 30", bot.Calls[^1]);

        crossings = int.MaxValue;
        await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal1], options: options).RunAsync());
    }

    [Fact]
    public async Task VisitAllPresets_without_operating_only_goes_there()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1100, 1000);
        await new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal1], options: new VisitOptions { Operate = false, ArriveWithin = 8 }).RunAsync();
        Assert.Equal(["WalkTo (1100, 1000) within 8", "FightNearby 30"], bot.Calls);
    }

    [Fact]
    public async Task Transmute_goes_to_town_and_checks_what_came_out()
    {
        var (bot, services, log) = World(area: AreaId.Travincal);
        foreach (var part in CubeRecipes.KhalimsWill.Inputs)
            bot.Carry(part);

        await new QuestSteps(services, "Act3KhalimsWill").Transmute(CubeRecipes.KhalimsWill).RunAsync();

        Assert.Equal(["TravelTo KurastDocks", "Transmute KhalimsFlail, KhalimsEye, KhalimsBrain, KhalimsHeart into KhalimsWill", "Proof KhalimsWill"], bot.Calls);
        Assert.True(bot.HasItem(ItemId.KhalimsWill));
        Assert.False(bot.HasItem(ItemId.KhalimsEye));
        Assert.Contains("KhalimsWill is made.", log.Lines);

        bot.TransmuteFails = true;
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new QuestSteps(services, "Act2TheHoradricStaff").Transmute([ItemId.StaffOfKings, ItemId.AmuletOfTheViper], ItemId.HoradricStaff).RunAsync());
        Assert.Equal("No HoradricStaff after the transmute.", stuck.Message);
    }

    [Fact]
    public async Task KillBoss_goes_where_the_level_places_it_and_fights_it()
    {
        // Izual: placed; seen on the way there.
        var (bot, services, log) = World(area: AreaId.PlainsOfDespair);
        bot.MonsterPresets[MonsterId.Izual] = new Point(1400, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Boss(MonsterId.Izual, new Point(1390, 1190)) });

        await new QuestSteps(services, "Act4TheFallenAngel").KillBoss(MonsterId.Izual).RunAsync();

        Assert.Equal(["GoTo (1400, 1200) within 20", "FightBoss Izual", "Proof Izual killed", "WalkTo (1390, 1190) within 6", "FightNearby 20", "PickUpNearby 30"], bot.Calls);
        Assert.Contains("Izual killed.", log.Lines);
    }

    [Fact]
    public async Task KillBoss_explores_until_in_sight_and_fails_when_required_and_alive()
    {
        var (bot, services, log) = World(area: AreaId.BurialGrounds);
        bot.OnExplore = () => bot.Put("Monsters", new List<Monster> { Boss(MonsterId.BloodRaven, new Point(1100, 1100)) });
        await new QuestSteps(services, "Act1SistersBurialGrounds").KillBoss(MonsterId.BloodRaven, "Blood Raven").RunAsync();
        Assert.Equal(["ExploreLevel", "FightBoss Blood Raven", "Proof Blood Raven killed", "WalkTo (1100, 1100) within 6", "FightNearby 20", "PickUpNearby 30"], bot.Calls);

        // Not found: not killed, a line; with required, a failure.
        bot.Calls.Clear();
        bot.OnExplore = null;
        await new QuestSteps(services, "Act1SistersBurialGrounds").KillBoss(MonsterId.BloodRaven, "Blood Raven").RunAsync();
        Assert.Contains("Blood Raven not killed.", log.Lines);
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new QuestSteps(services, "Act1SistersBurialGrounds").KillBoss(MonsterId.BloodRaven, "Blood Raven", required: true).RunAsync());
        Assert.Equal("Blood Raven is not killed: still alive, or not found.", stuck.Message);
    }

    [Fact]
    public async Task TakeObjectPortal_walks_up_takes_it_and_the_waypoint()
    {
        var (bot, services, _) = World(area: AreaId.PalaceCellarLevel3);
        bot.Presets[ObjectId.ArcaneSanctuaryPortal] = new Point(1060, 1000);
        bot.PortalsTo[ObjectId.ArcaneSanctuaryPortal] = AreaId.ArcaneSanctuary;

        await new QuestSteps(services, "Act2TheSummoner").TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary, takeWaypoint: true).RunAsync();

        Assert.Equal(["WalkTo (1060, 1000) within 6", "UseObject ArcaneSanctuaryPortal", "WaitForArea ArcaneSanctuary 10", "ActivateWaypointHere"], bot.Calls);
        Assert.Equal(AreaId.ArcaneSanctuary, bot.ReadPlayer()!.Area);

        // Already there: nothing; a portal that leads nowhere: a failure.
        bot.Calls.Clear();
        await new QuestSteps(services, "Act2TheSummoner").TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary).RunAsync();
        Assert.Empty(bot.Calls);
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new QuestSteps(services, "Act2TheSummoner").TakeObjectPortal(ObjectId.PermanentTownPortal, AreaId.CanyonOfTheMagi).RunAsync());
        Assert.Equal("Could not take the PermanentTownPortal to CanyonOfTheMagi.", stuck.Message);
    }

    [Fact]
    public async Task DeliverTo_goes_to_the_npcs_own_town()
    {
        var (bot, services, log) = World(area: AreaId.KurastDocks);
        bot.OnTalk = npc => bot.Put("Quests", new Dictionary<QuestId, QuestStatus> { [QuestId.Act1ToolsOfTheTrade] = QuestStatus.RewardPending });

        await new QuestSteps(services, "Act1ToolsOfTheTrade")
            .DeliverTo(MonsterId.Charsi, speech: 5, done: () => bot.QuestState(QuestId.Act1ToolsOfTheTrade).IsGoalMet()).RunAsync();
        await new QuestSteps(services, "Act2TaintedSun").DeliverTo(MonsterId.Drognan, done: () => false).RunAsync();

        Assert.Equal(
        [
            "TravelTo RogueEncampment", "TalkTo Charsi 5", "Proof talked to Charsi",
            "TravelTo LutGholein", "TalkTo Drognan 2", "Proof talked to Drognan",
        ], bot.Calls);
        Assert.DoesNotContain("Act1ToolsOfTheTrade: the quest log has not moved on.", log.Lines);
        Assert.Contains("Act2TaintedSun: the quest log has not moved on.", log.Lines);
    }

    [Fact]
    public async Task Wield_puts_the_old_weapon_back_at_the_end_and_keeps_it_when_interrupted()
    {
        var (bot, services, _) = World(area: AreaId.Travincal);
        bot.Wear(new UnitId(9), ItemId.ShortSword);
        bot.Carry(ItemId.KhalimsWill, new UnitId(10));

        await new QuestSteps(services, "Act3KhalimsWill").Wield(ItemId.KhalimsWill)
            .Do(() => Assert.Equal(ItemId.KhalimsWill, bot.Worn()))
            .Do(() => Assert.True(services.Equipment!.HasOldWeapon))
            .RunAsync();
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.False(services.Equipment!.HasOldWeapon);

        // An interrupt (the orb not smashed): the will stays in hand, the sword's id kept; PutBack later wears it.
        await Assert.ThrowsAsync<NavigationStuckException>(() => new QuestSteps(services, "Act3KhalimsWill").Wield(ItemId.KhalimsWill)
            .Do(() => throw new NavigationStuckException("The Compelling Orb is not smashed.")).RunAsync());
        Assert.Equal(ItemId.KhalimsWill, bot.Worn());
        await services.Equipment!.PutBackAsync(ItemId.KhalimsWill);
        Assert.Equal("WearOldWeapon KhalimsWill 9", bot.Calls[^1]);
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.False(services.Equipment!.HasOldWeapon);
    }

    [Fact]
    public async Task Wield_after_a_restart_puts_a_weapon_of_theirs_back()
    {
        // The bot restarted with the hammer in hand: nothing came off, and nothing is known of what did; what they carry goes back in it.
        var (bot, services, _) = World(area: AreaId.RiverOfFlame);
        bot.Carry(ItemId.ShortSword, new UnitId(9));
        bot.Wear(new UnitId(11), ItemId.HellforgeHammer);
        Assert.True(services.Equipment!.HasOldWeapon);

        await using (var scope = await services.Equipment!.WieldAsync(ItemId.HellforgeHammer))
        {
            Assert.Null(scope.Replaced);
            Assert.False(scope.IsDisposed);
        }

        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.Equal(["WearInHand HellforgeHammer", "WearOldWeapon HellforgeHammer "], bot.Calls);
    }

    [Fact]
    public void The_seams_the_quest_steps_and_the_quest_weapons_borrowed_through_are_gone()
    {
        // (Stage 69, step 15: the QuestServices hold the library's roles; the quest weapons' clicks are the QuestWeapons'.)
        var library = typeof(QuestServices).Assembly;
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyQuestSteps"));
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyEquipment"));
        Assert.True(typeof(global::D2Dotnet.Automation.Navigation.IWalker).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Navigation.Walker)));
        Assert.True(typeof(global::D2Dotnet.Automation.Navigation.ILevelExplorer).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Navigation.LevelExplorer)));
        Assert.True(typeof(global::D2Dotnet.Automation.Navigation.IWaypointActivation).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Navigation.WaypointTraveler)));
        Assert.True(typeof(global::D2Dotnet.Automation.Combat.IBossFight).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Combat.BossFighter)));
        Assert.True(typeof(ILevelPresets).IsAssignableFrom(typeof(ActMapCache)));
        Assert.True(typeof(global::D2Dotnet.Automation.Interaction.IQuestLoot).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Interaction.LootCollector)));
        Assert.True(typeof(global::D2Dotnet.Automation.Interaction.INpcTalk).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Interaction.NpcInteractor)));
        Assert.True(typeof(global::D2Dotnet.Automation.Town.ITransmuter).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Town.HoradricCube)));
        Assert.True(typeof(IWeaponSwap).IsAssignableFrom(typeof(QuestWeapons)));
    }

    [Fact]
    public void The_act_quests_seam_is_retired_and_the_library_s_roles_do_its_steps()
    {
        // (Stage 69, step 16: what the acts' quests asked the SampleBot's bot for is the ActQuestRoles'.)
        Assert.Null(typeof(QuestServices).Assembly.GetType("D2Dotnet.Automation.Migration.ILegacyActQuests"));
        Assert.True(typeof(global::D2Dotnet.Automation.World.IActMap).IsAssignableFrom(typeof(global::D2Dotnet.Automation.World.ActMapCache)));
        Assert.True(typeof(global::D2Dotnet.Automation.World.IWalkableGround).IsAssignableFrom(typeof(global::D2Dotnet.Automation.World.WorldGrid)));
        Assert.True(typeof(global::D2Dotnet.Automation.World.IWaypointRegistry).IsAssignableFrom(typeof(global::D2Dotnet.Automation.World.WaypointRegistry)));
        Assert.True(typeof(global::D2Dotnet.Automation.Session.INewGames).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Session.GameSessionManager)));
        Assert.True(typeof(global::D2Dotnet.Automation.Interaction.ICinematics).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Interaction.Cinematics)));
        Assert.True(typeof(global::D2Dotnet.Automation.Town.INpcMenu).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Town.ShopService)));
        Assert.True(typeof(global::D2Dotnet.Automation.Steps.Panels.INpcDialogOpener).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Interaction.NpcInteractor)));
        Assert.True(typeof(global::D2Dotnet.Automation.Steps.Panels.IQuestLogProof).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Steps.Panels.QuestLogProof)));
        Assert.True(typeof(global::D2Dotnet.Automation.Items.IRewardAnvil).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Items.QuestWeapons)));
        Assert.True(typeof(global::D2Dotnet.Automation.Combat.IMonsterFight).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Combat.FightEngine)));
        Assert.True(typeof(global::D2Dotnet.Automation.Town.ITownPortalHere).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Town.TownPortalService)));
        Assert.True(typeof(global::D2Dotnet.Automation.Quests.IQuestPanels).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Quests.QuestPanels)));
        Assert.True(typeof(global::D2Dotnet.Automation.Items.ICursorClearer).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Items.InventoryKeeper)));
        Assert.True(typeof(global::D2Dotnet.Automation.Survival.IManaTopUp).IsAssignableFrom(typeof(global::D2Dotnet.Automation.Survival.FieldUpkeep)));
    }

    [Fact]
    public async Task The_act_quests_steps_go_through_the_act_roles()
    {
        var bot = new FakeQuestBot(AreaId.LutGholein) { PortalBackTo = AreaId.DurielsLair, On = Difficulty.Nightmare };
        bot.Inputs.Record();
        bot.Waypoints[ActId.Act2] = [AreaId.CanyonOfTheMagi];
        bot.Put("Monsters", new List<Monster>
        {
            new() { Id = new UnitId(8), Class = MonsterId.POW, Position = new Point(1001, 1000), Mode = 1 },
        });
        var services = bot.Services();
        var potion = new Item { Id = new UnitId(5), Class = ItemId.PotionOfLife, Location = ItemLocation.Inventory };

        Assert.Equal((ActId.Act2, Difficulty.Nightmare, 1), (services.CurrentAct, services.Difficulty, services.InputCount));
        Assert.Same(bot.Database, services.Data);
        Assert.True(services.IsInGame());
        Assert.False(services.IsInCharacterSelection());
        // (A barbarian freed from their cage is no enemy: the monster reads' rule.)
        Assert.Empty(services.Enemies(FakeQuestBot.Start, 80));
        Assert.Equal([AreaId.CanyonOfTheMagi], services.WaypointsOf(ActId.Act2));
        Assert.False(services.HasWaypoint(services.Player(), AreaId.CanyonOfTheMagi));

        await services.Bus.InvokeAsync(new WalkTo(services.Grid.GridHere(), new Point(1010, 1000), ArriveWithin: 2, Fight: false));
        await services.Bus.InvokeAsync<bool>(new UseObject(ObjectId.CagedWussie, Only: new UnitId(9)));
        await services.Bus.InvokeAsync(new D2Dotnet.Automation.Combat.FightMonster(new UnitId(7), Seconds: 60));
        await services.Bus.InvokeAsync(new D2Dotnet.Automation.Combat.ClearAround(40, m => m.Class != MonsterId.BaalThrone));
        await services.Bus.InvokeAsync(new D2Dotnet.Automation.Combat.ClearAround(40));
        await services.Bus.InvokeAsync<bool>(new ActivateWaypoint(Force: true));
        await services.OpenPortalHereAsync();
        await services.OpenInventoryAsync();
        services.RightClickInInventory(potion);
        services.ClosePanels();
        await services.ClearCursorAsync();
        await services.TopUpManaAsync(80);
        services.PressKey(13);
        await services.CloseDialogAsync();
        await services.ProofQuestLogAsync("after Duriel");
        services.Failure("It went wrong.");
        await services.SkipArrivalAsync();
        await services.SkipEndCinematicAsync(TimeSpan.FromMinutes(6));
        await services.NewGameAsync();
        Assert.True(await services.ReturnThroughPortalAsync(AreaId.DurielsLair));
        Assert.True(await services.WaitThroughCinematicAsync(AreaId.DurielsLair, seconds: 3));
        Assert.True(await services.NewGameOnAsync(Difficulty.Hell));
        Assert.Equal(Difficulty.Hell, services.Difficulty);

        Assert.Equal(
        [
            "WalkWithoutFighting (1010, 1000) within 2", "UseObjectUnit CagedWussie 9", "Fight 7 60", "FightNearbyWorth 40", "FightNearby 40",
            "ActivateWaypoint", "OpenPortalHere", "OpenInventory", "RightClickInInventory PotionOfLife", "ClosePanels", "ClearCursor", "TopUpMana 80",
            "PressKey 13", "CloseDialog", "ProofQuestLog after Duriel", "Failure It went wrong.", "SkipArrival", "SkipEndCinematic 6", "NewGame",
            "ReturnThroughPortal DurielsLair", "WaitThroughCinematic DurielsLair 3", "NewGameOn Hell",
        ], bot.Calls);
    }

    [Fact]
    public async Task The_quest_steps_go_through_the_services_roles()
    {
        // The real QuestServices over the fake's roles: each step sent on its bus reaches the role's call, as the seam's members made it.
        var (bot, services, _) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1000);
        bot.MonsterPresets[MonsterId.Andariel] = new Point(1200, 1000);
        Assert.Equal(AreaId.RogueEncampment, services.Town);
        Assert.Equal("Ayla", services.Player().Name);
        Assert.Equal(AreaId.BloodMoor, services.ReadPlayer()?.Area);
        Assert.Equal(new Point(1100, 1000), services.PresetPosition(ObjectId.HoradricCubeChest));
        Assert.Equal(new Point(1200, 1000), services.PresetMonster(MonsterId.Andariel));
        await services.Bus.InvokeAsync(new TravelTo(AreaId.ColdPlains));
        await services.Bus.InvokeAsync(new WalkTo(services.Grid.GridHere(), new Point(1010, 1000), 5, Fight: true));
        await services.Bus.InvokeAsync(new GoTo(new Point(1020, 1000), 6));
        await services.Bus.InvokeAsync(new ExploreLevel());
        await services.Bus.InvokeAsync(new D2Dotnet.Automation.Combat.ClearAround(20));
        await services.Bus.InvokeAsync(new PickUpNearby(15));
        services.KeepQuestItem(ItemId.HoradricCube);
        await services.Bus.InvokeAsync<bool>(new TalkTo(MonsterId.Akara, 3));
        await services.WaitForAreaAsync(AreaId.ColdPlains, 5);
        await services.Bus.InvokeAsync(new ActivateWaypointHere());
        services.Proof("at the chest");
        Assert.Equal(
        [
            "TravelTo ColdPlains", "WalkTo (1010, 1000) within 5", "GoTo (1020, 1000) within 6", "ExploreLevel", "FightNearby 20",
            "PickUpNearby 15", "KeepQuestItem HoradricCube", "TalkTo Akara 3", "WaitForArea ColdPlains 5", "ActivateWaypointHere",
            "Proof at the chest",
        ], bot.Calls);
    }

    [Fact]
    public async Task Wield_without_an_equipment_service_says_so()
    {
        var (bot, _, _) = World();
        var bare = bot.Services(equipment: false);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await new QuestSteps(bare, "Act3KhalimsWill").Wield(ItemId.KhalimsWill).RunAsync());
    }

    // (Ysmira's Blizzard and the Gargantuan Beasts of Hell's Den of Evil; run4188, 26 December 2026.)
    [Fact]
    public void A_level_to_be_emptied_is_put_off_while_it_holds_what_the_character_cannot_kill_and_a_boss_is_not()
    {
        var (bot, services, _) = World();
        var context = new ActivityContext(new ActivityReporter());
        var den = new D2Dotnet.Automation.Quests.Act1.DenOfEvil(services);
        Assert.True(den.Readiness(context).IsReady);

        bot.Beyond[AreaId.DenOfEvil] = [MonsterId.GargantuanBeast];
        bot.Beyond[AreaId.BurialGrounds] = [MonsterId.GargantuanBeast];
        var readiness = den.Readiness(context);
        Assert.Equal(ReadinessKind.PutOff, readiness.Kind);
        Assert.Contains("GargantuanBeast", readiness.Reason, StringComparison.Ordinal);
        Assert.True(new D2Dotnet.Automation.Quests.Act1.SistersBurialGrounds(services).Readiness(context).IsReady);

        // A boss immune to all the character has: that quest too comes after everything else.
        var tower = new D2Dotnet.Automation.Quests.Act1.ForgottenTower(services);
        Assert.True(tower.Readiness(context).IsReady);
        bot.BossBeyond = AreaId.TowerCellarLevel5;
        Assert.Equal(ReadinessKind.PutOff, tower.Readiness(context).Kind);
    }

    // (Gone to the Countess of Hell twice with the mercenary dead since Baal; run4305 04:05:05 and 04:07:37, 28 December 2026.)
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)] // alive
    [InlineData(true, false, false)] // the character's own skills kill the boss
    public void Before_a_boss_the_character_cannot_kill_a_dead_mercenary_is_asked_for(bool dead, bool beyond, bool needed)
    {
        var (bot, services, _) = World();
        bot.Profile = D2Dotnet.Automation.Characters.Profiles.FireSorceress;
        bot.Mercenary.MercenaryDead = dead;
        if (beyond)
            bot.BossBeyond = AreaId.TowerCellarLevel5;
        new D2Dotnet.Automation.Quests.Act1.ForgottenTower(services).BeforeTown();
        Assert.Equal((needed, needed), (bot.Mercenary.BossNeedsThem, bot.Mercenary.NeededAgainstImmunes));
    }

    [Fact]
    public async Task QuestActivity_keeps_its_items_then_runs_its_steps_with_the_old_defaults()
    {
        var (bot, services, _) = World();
        var quest = new FetchTheCube(services);
        var context = new ActivityContext(new ActivityReporter());

        Assert.Equal("The Horadric Staff", quest.Title);
        Assert.Equal("Act2TheHoradricStaff", quest.LogName);
        Assert.Equal(1, quest.MinimumLevel(context));
        Assert.True(quest.Readiness(context).IsReady);
        Assert.True(quest.WaitsForGuideLevel);
        Assert.Empty(quest.RewardGivers);
        Assert.False(quest.IsDone(context));

        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;
        await quest.RunAsync(context);

        Assert.Equal(["KeepQuestItem HoradricCube", "KeepQuestItem StaffOfKings", "TravelTo HallsOfTheDeadLevel3"], bot.Calls.Take(3));
        Assert.Equal(ItemId.HoradricCube, quest.Seen!.Value);

        bot.Put("Quests", new Dictionary<QuestId, QuestStatus> { [QuestId.Act2TheHoradricStaff] = QuestStatus.PrimaryGoalCompleted });
        Assert.True(quest.IsDone(context));
    }

    [Fact]
    public void Every_quest_has_a_name_as_the_quest_log_shows_it()
    {
        foreach (var quest in Enum.GetValues<QuestId>())
            Assert.NotEqual(quest.ToString(), QuestTitles.Of(quest));
        Assert.Equal("Sisters' Burial Grounds", QuestTitles.Of(QuestId.Act1SistersBurialGrounds));
        Assert.Equal("Eve of Destruction", QuestTitles.Of(QuestId.Act5EveOfDestruction));
    }

    private static readonly DateTimeOffset Noon = new(2026, 12, 11, 12, 0, 0, TimeSpan.Zero);

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World(AreaId area = AreaId.BloodMoor)
    {
        var bot = new FakeQuestBot(area);
        var log = new ListLogger();
        var services = bot.Services(log);
        return (bot, services, log);
    }

    private static Monster Flayer(uint id, Point at) => new()
    {
        Id = new UnitId(id),
        Class = MonsterId.Fetish2,
        Position = at,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };

    private static Monster Boss(MonsterId kind, Point at) => new()
    {
        Id = new UnitId(7),
        Class = kind,
        Position = at,
        Type = MonsterType.Unique,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };

    /// <summary>A quest of the shape of section 4.3's example.</summary>
    private sealed class FetchTheCube(QuestServices services) : QuestActivity(services)
    {
        public override QuestId Quest => QuestId.Act2TheHoradricStaff;

        public ItemId? Seen { get; private set; }

        protected override IReadOnlyList<ItemId> QuestItems => [ItemId.HoradricCube, ItemId.StaffOfKings];

        protected override async Task RunQuestAsync(QuestContext q, CancellationToken cancellationToken)
        {
            await q.Steps
                .Travel(AreaId.HallsOfTheDeadLevel3)
                .ClearAround(ObjectId.HoradricCubeChest, radius: 15)
                .FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube)
                .RunAsync(cancellationToken);
            Seen = q.Services.ReadItems().FirstOrDefault(i => i.Class == ItemId.HoradricCube)?.Class;
            Assert.Equal(QuestId.Act2TheHoradricStaff, q.Quest);
            Assert.False(q.Status.IsGoalMet());
        }
    }
}
