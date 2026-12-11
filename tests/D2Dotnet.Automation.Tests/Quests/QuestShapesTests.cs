using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 53 of docs/architecture.md: the quest shapes. QuestActivity's template (the quest items kept before the quest's
/// steps; the old IQuest's defaults; the goal met from the quest log), QuestSteps' shapes (Travel, Locate, ClearAround,
/// Interact, PickUp, FetchFrom merging FetchQuestItem, KhalimPartQuest and Act3.FetchFrom, VisitAllPresets as Terror's
/// End's seals, Transmute, KillBoss, TakeObjectPortal, DeliverTo) and the quest weapon worn for a moment (WieldScope,
/// its id kept on disk). The game is a <see cref="FakeGameState"/> the fake bot reads and answers each step in.
/// </summary>
public sealed class QuestShapesTests
{
    private static readonly Point Start = new(1000, 1000);

    [Fact]
    public void Steps_wait_for_Run_and_go_in_order()
    {
        var (bot, services, _) = World();
        var steps = new QuestSteps(services, "Act2TheHoradricStaff").Travel(AreaId.HallsOfTheDeadLevel3).TravelToTown().PickUp(20);
        Assert.Equal(3, steps.Count);
        Assert.Empty(bot.Calls);

        steps.Run();

        Assert.Equal(["TravelTo HallsOfTheDeadLevel3", "TravelTo LutGholein", "PickUpNearby 20"], bot.Calls);
    }

    [Fact]
    public void FetchFrom_after_ClearAround_clicks_the_chest_once_and_picks_up_the_item()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        bot.Show(new GameObject { Id = new UnitId(40), Class = ObjectId.HoradricCubeChest, Position = new Point(1100, 1040) });
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;

        new QuestSteps(services, "Act2TheHoradricStaff")
            .Travel(AreaId.HallsOfTheDeadLevel3)
            .ClearAround(ObjectId.HoradricCubeChest, radius: 15)
            .FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube)
            .Run();

        Assert.Equal(
        [
            "TravelTo HallsOfTheDeadLevel3", "WalkTo (1100, 1040) within 8", "FightNearby 15", "KeepQuestItem HoradricCube",
            "Proof at the HoradricCubeChest", "UseObject HoradricCubeChest", "FightNearby 15", "PickUpNearby 15",
            "Proof got the HoradricCube",
        ], bot.Calls);
        Assert.True(bot.HasItem(ItemId.HoradricCube));
        Assert.Equal(["QuestSteps.FetchFrom"], bot.Clock.Waits);
        Assert.Contains("Act2TheHoradricStaff: got the HoradricCube.", log.Lines);
    }

    [Fact]
    public void FetchFrom_alone_locates_walks_up_and_fights_round_first()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;

        new QuestSteps(services, "Act2TheHoradricStaff").FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube).Run();

        Assert.Equal(["KeepQuestItem HoradricCube", "WalkTo (1100, 1040) within 8", "FightNearby 25", "Proof at the HoradricCubeChest"], bot.Calls.Take(4));
        Assert.Contains("Act2TheHoradricStaff: the HoradricCube from the HoradricCubeChest in BloodMoor.", log.Lines);
    }

    [Fact]
    public void FetchFrom_takes_the_class_the_level_places_and_the_one_the_game_shows()
    {
        // The three Khalim chests (KhalimPartQuest): the level places the second; the game shows the third there.
        var (bot, services, log) = World();
        bot.Presets[ObjectId.KhalimChest2] = new Point(1050, 1000);
        bot.Show(new GameObject { Id = new UnitId(41), Class = ObjectId.KhalimChest3, Position = new Point(1050, 1001) });
        bot.Drops[ObjectId.KhalimChest3] = ItemId.KhalimsEye;

        new QuestSteps(services, "Act3KhalimsWill")
            .FetchFrom(ObjectId.KhalimChest1, ItemId.KhalimsEye, new FetchOptions { AlsoPlacedAs = [ObjectId.KhalimChest2, ObjectId.KhalimChest3] })
            .Run();

        Assert.Contains("UseObject KhalimChest3", bot.Calls);
        Assert.Contains("At the KhalimChest3 (the map places a KhalimChest2).", log.Lines);
        Assert.True(bot.HasItem(ItemId.KhalimsEye));
    }

    [Fact]
    public void FetchFrom_fails_when_the_item_never_comes_and_when_nothing_is_placed()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1100, 1040);
        var stuck = Assert.Throws<NavigationStuckException>(() =>
            new QuestSteps(services, "Act2TheHoradricStaff").FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube).Run());
        Assert.Equal("No HoradricCube after the HoradricCubeChest.", stuck.Message);

        // The Act 1 quests stopped with BotStopped (AutomationStoppedException) rather than Stuck.
        var stopped = Assert.Throws<AutomationStoppedException>(() =>
            new QuestSteps(services, "Act1ToolsOfTheTrade").FailingWith(r => new AutomationStoppedException(r))
                .FetchFrom(ObjectId.Malus, ItemId.HoradricMalus).Run());
        Assert.Equal("BloodMoor has no Malus.", stopped.Message);
        Assert.IsNotType<NavigationStuckException>(stopped);
    }

    [Fact]
    public void FetchFrom_fights_what_the_altar_calls_until_the_item_is_carried()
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

        new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn,
                new FetchOptions { AlsoPlacedAs = [ObjectId.GidbinnAltarDecoy], ArriveWithin = 6, FightWhatItCalls = true })
            .Run();

        Assert.Contains("WalkTo (1020, 1000) within 6", bot.Calls);
        Assert.Contains("UseObject GidbinnAltarDecoy", bot.Calls);
        Assert.Equal(2, bot.Calls.Count(c => c == "PickUpNearby 30"));
        Assert.True(bot.HasItem(ItemId.TheGidbinn));
    }

    [Fact]
    public void FetchFrom_gives_up_on_the_called_after_three_quiet_rounds()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.GidbinnAltar] = new Point(1020, 1000);

        var stuck = Assert.Throws<NavigationStuckException>(() => new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, new FetchOptions { FightWhatItCalls = true }).Run());

        Assert.Equal("No TheGidbinn after the GidbinnAltar.", stuck.Message);
        Assert.Equal(3, bot.Calls.Count(c => c == "PickUpNearby 30"));
        Assert.Equal(TimeSpan.FromMilliseconds(2400), bot.Clock.Fake.GetUtcNow() - Noon);
    }

    [Fact]
    public void FetchFrom_gives_up_on_the_called_after_a_minute()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.GidbinnAltar] = new Point(1020, 1000);
        bot.Put("Monsters", new List<Monster> { Flayer(1, new Point(1030, 1000)) });

        Assert.Throws<NavigationStuckException>(() => new QuestSteps(services, "Act3BladeOfTheOldReligion")
            .FetchFrom(ObjectId.GidbinnAltar, ItemId.TheGidbinn, new FetchOptions { FightWhatItCalls = true }).Run());

        // 75 rounds of 800 ms: the 76th would start past the minute.
        Assert.Equal(75, bot.Calls.Count(c => c == "PickUpNearby 30"));
    }

    [Fact]
    public void Interact_with_what_Locate_found_and_its_failure()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.Malus] = new Point(1010, 1010);
        bot.Show(new GameObject { Id = new UnitId(43), Class = ObjectId.Malus, Position = new Point(1010, 1010) });
        bot.Drops[ObjectId.Malus] = ItemId.HoradricMalus;

        new QuestSteps(services, "Act1ToolsOfTheTrade")
            .Locate(ObjectId.Malus).ClearAroundLocated().InteractWithLocated(until: () => bot.ReadItems().Any(i => i.Class == ItemId.HoradricMalus))
            .PickUp().Run();
        Assert.True(bot.HasItem(ItemId.HoradricMalus));

        var stuck = Assert.Throws<NavigationStuckException>(() => new QuestSteps(services, "Act1TheSearchForCain")
            .Interact(ObjectId.InifussTree, until: () => false, failure: "Could not use the Tree of Inifuss.").Run());
        Assert.Equal("Could not use the Tree of Inifuss.", stuck.Message);
        Assert.Throws<InvalidOperationException>(() => new QuestSteps(services, "x").ClearAroundLocated().Run());
    }

    [Fact]
    public void VisitAllPresets_goes_nearest_first_opens_each_and_acts_at_each()
    {
        // Terror's End's seals: placed at 300, 100 and 200 from her; the nearest each time.
        var (bot, services, log) = World();
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1300, 1000);
        bot.Presets[ObjectId.DiabloSeal2] = new Point(1100, 1000);
        bot.Presets[ObjectId.DiabloSeal3] = new Point(1200, 1000);
        bot.Show(
            new GameObject { Id = new UnitId(51), Class = ObjectId.DiabloSeal1, Position = new Point(1300, 1000) },
            new GameObject { Id = new UnitId(52), Class = ObjectId.DiabloSeal2, Position = new Point(1100, 1000), Mode = 2 },
            new GameObject { Id = new UnitId(53), Class = ObjectId.DiabloSeal3, Position = new Point(1200, 1000) });
        var visited = new List<ObjectId>();

        new QuestSteps(services, "Act4TerrorsEnd")
            .VisitAllPresets([ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4], visited.Add)
            .Run();

        Assert.Equal([ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal1], visited);
        Assert.Equal(["UseObject DiabloSeal3", "UseObject DiabloSeal1"], bot.Calls.Where(c => c.StartsWith("UseObject", StringComparison.Ordinal)));
        Assert.Equal(3, bot.Calls.Count(c => c == "FightNearby 30"));
        Assert.Contains("DiabloSeal1 is open.", log.Lines);
        Assert.Equal(new Point(1300, 1000), bot.ReadPlayer()!.Position);

        var none = Assert.Throws<NavigationStuckException>(() =>
            new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal4, ObjectId.DiabloSeal5]).Run());
        Assert.Equal("BloodMoor places no DiabloSeal4 or DiabloSeal5.", none.Message);
    }

    [Fact]
    public void VisitAllPresets_without_operating_only_goes_there()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1100, 1000);
        new QuestSteps(services, "Act4TerrorsEnd").VisitAllPresets([ObjectId.DiabloSeal1], options: new VisitOptions { Operate = false, ArriveWithin = 8 }).Run();
        Assert.Equal(["WalkTo (1100, 1000) within 8", "FightNearby 30"], bot.Calls);
    }

    [Fact]
    public void Transmute_goes_to_town_and_checks_what_came_out()
    {
        var (bot, services, log) = World(area: AreaId.Travincal);
        foreach (var part in CubeRecipes.KhalimsWill.Inputs)
            bot.Carry(part);

        new QuestSteps(services, "Act3KhalimsWill").Transmute(CubeRecipes.KhalimsWill).Run();

        Assert.Equal(["TravelTo KurastDocks", "Transmute KhalimsFlail, KhalimsEye, KhalimsBrain, KhalimsHeart into KhalimsWill", "Proof KhalimsWill"], bot.Calls);
        Assert.True(bot.HasItem(ItemId.KhalimsWill));
        Assert.False(bot.HasItem(ItemId.KhalimsEye));
        Assert.Contains("KhalimsWill is made.", log.Lines);

        bot.TransmuteFails = true;
        var stuck = Assert.Throws<NavigationStuckException>(() =>
            new QuestSteps(services, "Act2TheHoradricStaff").Transmute([ItemId.StaffOfKings, ItemId.AmuletOfTheViper], ItemId.HoradricStaff).Run());
        Assert.Equal("No HoradricStaff after the transmute.", stuck.Message);
    }

    [Fact]
    public void KillBoss_goes_where_the_level_places_it_and_fights_it()
    {
        // Izual: placed; seen on the way there.
        var (bot, services, log) = World(area: AreaId.PlainsOfDespair);
        bot.MonsterPresets[MonsterId.Izual] = new Point(1400, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Boss(MonsterId.Izual, new Point(1390, 1190)) });

        new QuestSteps(services, "Act4TheFallenAngel").KillBoss(MonsterId.Izual).Run();

        Assert.Equal(["GoTo (1400, 1200) within 20", "FightBoss Izual", "Proof Izual killed"], bot.Calls);
        Assert.Contains("Izual killed.", log.Lines);
    }

    [Fact]
    public void KillBoss_explores_until_in_sight_and_fails_when_required_and_alive()
    {
        var (bot, services, log) = World(area: AreaId.BurialGrounds);
        bot.OnExplore = () => bot.Put("Monsters", new List<Monster> { Boss(MonsterId.BloodRaven, new Point(1100, 1100)) });
        new QuestSteps(services, "Act1SistersBurialGrounds").KillBoss(MonsterId.BloodRaven, "Blood Raven").Run();
        Assert.Equal(["ExploreLevel", "FightBoss Blood Raven", "Proof Blood Raven killed"], bot.Calls);

        // Not found: not killed, a line; with required, a failure.
        bot.Calls.Clear();
        bot.OnExplore = null;
        new QuestSteps(services, "Act1SistersBurialGrounds").KillBoss(MonsterId.BloodRaven, "Blood Raven").Run();
        Assert.Contains("Blood Raven not killed.", log.Lines);
        var stuck = Assert.Throws<NavigationStuckException>(() =>
            new QuestSteps(services, "Act1SistersBurialGrounds").KillBoss(MonsterId.BloodRaven, "Blood Raven", required: true).Run());
        Assert.Equal("Blood Raven is still alive.", stuck.Message);
    }

    [Fact]
    public void TakeObjectPortal_walks_up_takes_it_and_the_waypoint()
    {
        var (bot, services, _) = World(area: AreaId.PalaceCellarLevel3);
        bot.Presets[ObjectId.ArcaneSanctuaryPortal] = new Point(1060, 1000);
        bot.PortalsTo[ObjectId.ArcaneSanctuaryPortal] = AreaId.ArcaneSanctuary;

        new QuestSteps(services, "Act2TheSummoner").TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary, takeWaypoint: true).Run();

        Assert.Equal(["WalkTo (1060, 1000) within 6", "UseObject ArcaneSanctuaryPortal", "WaitForArea ArcaneSanctuary 10", "ActivateWaypointHere"], bot.Calls);
        Assert.Equal(AreaId.ArcaneSanctuary, bot.ReadPlayer()!.Area);

        // Already there: nothing; a portal that leads nowhere: a failure.
        bot.Calls.Clear();
        new QuestSteps(services, "Act2TheSummoner").TakeObjectPortal(ObjectId.ArcaneSanctuaryPortal, AreaId.ArcaneSanctuary).Run();
        Assert.Empty(bot.Calls);
        var stuck = Assert.Throws<NavigationStuckException>(() =>
            new QuestSteps(services, "Act2TheSummoner").TakeObjectPortal(ObjectId.PermanentTownPortal, AreaId.CanyonOfTheMagi).Run());
        Assert.Equal("Could not take the PermanentTownPortal to CanyonOfTheMagi.", stuck.Message);
    }

    [Fact]
    public void DeliverTo_goes_to_the_npcs_own_town()
    {
        var (bot, services, log) = World(area: AreaId.KurastDocks);
        bot.OnTalk = npc => bot.Put("Quests", new Dictionary<QuestId, QuestStatus> { [QuestId.Act1ToolsOfTheTrade] = QuestStatus.RewardPending });

        new QuestSteps(services, "Act1ToolsOfTheTrade")
            .DeliverTo(MonsterId.Charsi, speech: 5, done: () => bot.QuestState(QuestId.Act1ToolsOfTheTrade).IsGoalMet()).Run();
        new QuestSteps(services, "Act2TaintedSun").DeliverTo(MonsterId.Drognan, done: () => false).Run();

        Assert.Equal(
        [
            "TravelTo RogueEncampment", "TalkTo Charsi 5", "Proof talked to Charsi",
            "TravelTo LutGholein", "TalkTo Drognan 2", "Proof talked to Drognan",
        ], bot.Calls);
        Assert.DoesNotContain("Act1ToolsOfTheTrade: the quest log has not moved on.", log.Lines);
        Assert.Contains("Act2TaintedSun: the quest log has not moved on.", log.Lines);
    }

    [Fact]
    public void Wield_puts_the_old_weapon_back_at_the_end_and_keeps_it_when_interrupted()
    {
        var (bot, services, _) = World(area: AreaId.Travincal);
        bot.Wear(new UnitId(9), ItemId.ShortSword);
        bot.Carry(ItemId.KhalimsWill, new UnitId(10));

        new QuestSteps(services, "Act3KhalimsWill").Wield(ItemId.KhalimsWill)
            .Do(() => Assert.Equal(ItemId.KhalimsWill, bot.Worn()))
            .Do(() => Assert.Equal(new UnitId(9), bot.Store.OldWeapon("Her")))
            .Run();
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.Null(bot.Store.OldWeapon("Her"));

        // An interrupt (the orb not smashed): the will stays in hand, the sword's id kept; PutBack later wears it.
        Assert.Throws<NavigationStuckException>(() => new QuestSteps(services, "Act3KhalimsWill").Wield(ItemId.KhalimsWill)
            .Do(() => throw new NavigationStuckException("The Compelling Orb is not smashed.")).Run());
        Assert.Equal(ItemId.KhalimsWill, bot.Worn());
        Assert.Equal(new UnitId(9), bot.Store.OldWeapon("Her"));
        services.Equipment!.PutBack(ItemId.KhalimsWill);
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.Null(bot.Store.OldWeapon("Her"));
    }

    [Fact]
    public void Wield_after_a_restart_puts_back_the_weapon_kept_on_disk()
    {
        // The bot restarted with the hammer in hand: the game says nothing came off, the store says the sword did.
        var (bot, services, _) = World(area: AreaId.RiverOfFlame);
        bot.Carry(ItemId.ShortSword, new UnitId(9));
        bot.Wear(new UnitId(11), ItemId.HellforgeHammer);
        bot.Store.RememberOldWeapon("Her", new UnitId(9));

        using (var scope = services.Equipment!.Wield(ItemId.HellforgeHammer))
        {
            Assert.Equal(new UnitId(9), scope.Replaced);
            Assert.False(scope.IsDisposed);
        }

        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.Equal(["WearInHand HellforgeHammer", "WearOldWeapon HellforgeHammer 9"], bot.Calls);
    }

    [Fact]
    public void Wield_without_an_equipment_service_says_so()
    {
        var (bot, _, _) = World();
        var bare = new QuestServices(bot, bot.Clock);
        Assert.Throws<InvalidOperationException>(() => new QuestSteps(bare, "Act3KhalimsWill").Wield(ItemId.KhalimsWill).Run());
    }

    [Fact]
    public void The_wield_store_keeps_the_id_on_disk_per_character()
    {
        var folder = Path.Combine(Path.GetTempPath(), "D2Dotnet-wield", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var store = new WieldFileStore(new DataFolder(folder));
            Assert.Null(store.OldWeapon("Her"));
            store.RememberOldWeapon("Her", new UnitId(4242));
            Assert.Equal(new UnitId(4242), new WieldFileStore(new DataFolder(folder)).OldWeapon("Her"));
            Assert.Null(store.OldWeapon("Another"));
            store.ForgetOldWeapon("Her");
            Assert.Null(store.OldWeapon("Her"));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void QuestActivity_keeps_its_items_then_runs_its_steps_with_the_old_defaults()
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
        quest.Run(context);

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
        var services = new QuestServices(bot, bot.Clock, new EquipmentService(bot, bot.Store), log);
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

        protected override void RunQuest(QuestContext q)
        {
            q.Steps
                .Travel(AreaId.HallsOfTheDeadLevel3)
                .ClearAround(ObjectId.HoradricCubeChest, radius: 15)
                .FetchFrom(ObjectId.HoradricCubeChest, ItemId.HoradricCube)
                .Run();
            Seen = q.Bot.ReadItems().FirstOrDefault(i => i.Class == ItemId.HoradricCube)?.Class;
            Assert.Equal(QuestId.Act2TheHoradricStaff, q.Quest);
            Assert.False(q.Status.IsGoalMet());
        }
    }

    private sealed class ListLogger : ILogger
    {
        public List<string> Lines { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Add(formatter(state, exception));
    }

    /// <summary>
    /// The SampleBot's steps over a <see cref="FakeGameState"/>: each read is the state's last snapshot; each step is kept
    /// in <see cref="Calls"/> and answered in the state as the game would (a container clicked drops its item, a pick-up
    /// carries what lies within reach, a portal takes her, the cube makes its output).
    /// </summary>
    private sealed class FakeQuestBot : ILegacyQuestSteps, ILegacyEquipment
    {
        private double _seconds;
        private uint _nextItem = 100;

        public FakeQuestBot(AreaId area)
        {
            Put("MainPlayer", new MainPlayer
            {
                Class = CharacterClass.Sorceress,
                IsMainPlayer = true,
                Name = "Her",
                Area = area,
                Position = Start,
                Stats = new StatList([new Stat(StatId.Level, 30)]),
                BaseStats = new StatList([new Stat(StatId.Level, 30)]),
            });
            Put("Inventory", new Inventory());
        }

        public FakeGameState Game { get; } = new();

        public FakeClock Clock { get; } = new();

        public InMemoryWieldStore Store { get; } = new();

        public List<string> Calls { get; } = [];

        public Dictionary<ObjectId, Point> Presets { get; } = [];

        public Dictionary<MonsterId, Point> MonsterPresets { get; } = [];

        public Dictionary<ObjectId, ItemId> Drops { get; } = [];

        public Dictionary<ObjectId, AreaId> PortalsTo { get; } = [];

        public Action<int>? OnFight { get; set; }

        public Action? OnGoTo { get; set; }

        public Action? OnExplore { get; set; }

        public Action<MonsterId>? OnTalk { get; set; }

        public bool TransmuteFails { get; set; }

        // (Each act's areas are numbered from its town on.)
        public AreaId Town => TownNpcs.All.Last(t => t.Town <= Her.Area).Town;

        public string CharacterName => Her.Name;

        private MainPlayer Her => Game.Snapshot.Player!;

        private List<Item> Items => Game.Snapshot.Inventory.Items.ToList();

        public void Put(string read, object? value) => Game.Apply(new RecordedRead(_seconds += 0.1, 1, read, value));

        public void Show(params GameObject[] objects) => Put("Objects", Game.Snapshot.Objects.Concat(objects).ToList());

        public void Carry(ItemId item, UnitId? id = null) => SetItems([.. Items, new Item { Id = id ?? new UnitId(_nextItem++), Class = item, Location = ItemLocation.Inventory }]);

        public void Wear(UnitId id, ItemId item) => SetItems([.. Items, new Item { Id = id, Class = item, Location = ItemLocation.Equipped }]);

        public void DropOnGround(ItemId item, Point at) =>
            SetItems([.. Items, new Item { Id = new UnitId(_nextItem++), Class = item, Location = ItemLocation.Ground, Position = at }]);

        public ItemId? Worn() => Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped)?.Class;

        public MainPlayer Player() => Her;

        public MainPlayer? ReadPlayer() => Game.Snapshot.Player;

        public IReadOnlyList<Item> ReadItems() => Game.Snapshot.Inventory.Items;

        public IReadOnlyList<GameObject> ReadObjects() => Game.Snapshot.Objects;

        public IReadOnlyList<Monster> ReadMonsters() => Game.Snapshot.Monsters;

        public QuestStatus QuestState(QuestId quest) => Game.Snapshot.Quests.GetValueOrDefault(quest);

        public void TravelTo(AreaId area)
        {
            Calls.Add($"TravelTo {area}");
            Put("MainPlayer", Her with { Area = area });
        }

        public Point? PresetPosition(ObjectId objectClass, AreaId? area = null) => Presets.TryGetValue(objectClass, out var at) ? at : null;

        public Point? PresetMonster(MonsterId monster) => MonsterPresets.TryGetValue(monster, out var at) ? at : null;

        public void WalkTo(Point target, int arriveWithin, Func<bool>? until = null)
        {
            Calls.Add($"WalkTo ({target.X}, {target.Y}) within {arriveWithin}");
            Put("MainPlayer", Her with { Position = target });
        }

        public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
        {
            Calls.Add($"GoTo ({target.X}, {target.Y}) within {arriveWithin}");
            Put("MainPlayer", Her with { Position = target });
            OnGoTo?.Invoke();
        }

        public void ExploreLevel(Func<bool>? until = null)
        {
            Calls.Add("ExploreLevel");
            OnExplore?.Invoke();
        }

        public void FightNearby(int range)
        {
            Calls.Add($"FightNearby {range}");
            OnFight?.Invoke(range);
        }

        public bool FightBoss(Func<Monster, bool> isBoss, string name)
        {
            Calls.Add($"FightBoss {name}");
            if (!ReadMonsters().Any(isBoss))
                return false;
            Put("Monsters", ReadMonsters().Where(m => !isBoss(m)).ToList());
            return true;
        }

        public bool UseObject(ObjectId objectClass, Func<bool>? until = null)
        {
            Calls.Add($"UseObject {objectClass}");
            if (Drops.TryGetValue(objectClass, out var drop))
                DropOnGround(drop, Her.Position);
            if (PortalsTo.TryGetValue(objectClass, out var to))
                Put("MainPlayer", Her with { Area = to });
            Put("Objects", ReadObjects().Select(o => o.Class == objectClass ? o with { Mode = 2 } : o).ToList());
            return until?.Invoke() ?? true;
        }

        public void PickUpNearby(int range)
        {
            Calls.Add($"PickUpNearby {range}");
            SetItems(Items.Select(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(Her.Position) <= range
                ? i with { Location = ItemLocation.Inventory } : i).ToList());
        }

        public bool HasItem(ItemId item) =>
            Items.Any(i => i.Class == item && i.Location is ItemLocation.Inventory or ItemLocation.Cursor or ItemLocation.Equipped);

        public void KeepQuestItem(ItemId item) => Calls.Add($"KeepQuestItem {item}");

        public bool TalkTo(MonsterId npc, int speech)
        {
            Calls.Add($"TalkTo {npc} {speech}");
            OnTalk?.Invoke(npc);
            return true;
        }

        public bool WaitForArea(AreaId area, int seconds)
        {
            Calls.Add($"WaitForArea {area} {seconds}");
            return Her.Area == area;
        }

        public void ActivateWaypointHere() => Calls.Add("ActivateWaypointHere");

        public void Transmute(IReadOnlyList<ItemId> inputs, ItemId output)
        {
            Calls.Add($"Transmute {string.Join(", ", inputs)} into {output}");
            if (TransmuteFails)
                return;
            SetItems(Items.Where(i => !inputs.Contains(i.Class)).ToList());
            Carry(output);
        }

        public void Proof(string moment) => Calls.Add($"Proof {moment}");

        public UnitId? WearInHand(ItemId item)
        {
            Calls.Add($"WearInHand {item}");
            var items = Items;
            if (items.Any(i => i.Class == item && i.Location == ItemLocation.Equipped))
                return null;
            var old = items.FirstOrDefault(i => i.Location == ItemLocation.Equipped);
            SetItems(items.Select(i => i.Class == item ? i with { Location = ItemLocation.Equipped }
                : i == old ? i with { Location = ItemLocation.Inventory } : i).ToList());
            return old?.Id;
        }

        public void WearOldWeapon(ItemId instead, UnitId? old)
        {
            Calls.Add($"WearOldWeapon {instead} {old}");
            var items = Items;
            if (!items.Any(i => i.Class == instead && i.Location == ItemLocation.Equipped))
                return;
            var weapon = items.FirstOrDefault(i => i.Id == old && i.Location == ItemLocation.Inventory)
                ?? items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && i.Class != instead);
            if (weapon is null)
                return;
            SetItems(items.Select(i => i == weapon ? i with { Location = ItemLocation.Equipped }
                : i.Class == instead && i.Location == ItemLocation.Equipped ? i with { Location = ItemLocation.Inventory } : i).ToList());
        }

        private void SetItems(List<Item> items) => Put("Inventory", Game.Snapshot.Inventory with { Items = items });
    }
}
