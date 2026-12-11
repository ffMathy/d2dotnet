using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act1;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 54 of docs/architecture.md: Act 1's quests in the library (Quests.Act1: the Den of Evil, the Burial Grounds, the
/// Search for Cain, the Forgotten Tower, Tools of the Trade, Andariel; the ClearAreaQuest and TravelEast shapes; the
/// rewards, waypoints and respec activities), each step the old quest's, over a <see cref="FakeGameState"/> the fake bot
/// reads and answers each step in.
/// </summary>
public sealed class Act1QuestsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    [Fact]
    public void Den_of_Evil_explores_the_den_and_goes_back_to_Akara_for_the_quest_log()
    {
        var (bot, services, log) = World();
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.RewardPending);
        var den = new DenOfEvil(services, bot);

        Assert.False(den.IsDone(Context));
        Assert.Equal(3, den.MinimumLevel(Context));
        Assert.Equal([MonsterId.Akara], den.RewardGivers);
        den.Run(Context);

        Assert.Equal(
        [
            "TravelTo DenOfEvil", "ExploreLevel", "TravelTo RogueEncampment", "TalkTo Akara 6", "Proof talked to Akara",
            "Proof Act1DenOfEvil goal met",
        ], bot.Calls);
        Assert.Equal(
        [
            "Act1DenOfEvil: to DenOfEvil.", "Act1DenOfEvil: explored DenOfEvil; back to Akara for the quest log.",
            "Act1DenOfEvil: the goal is met.",
        ], log.Lines);
        Assert.True(den.IsDone(Context));
    }

    [Fact]
    public void Den_of_Evil_met_on_the_way_needs_no_talk()
    {
        var (bot, services, log) = World();
        bot.OnExplore = () => bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.PrimaryGoalCompleted);

        new DenOfEvil(services, bot).Run(Context);

        Assert.Equal(["TravelTo DenOfEvil", "ExploreLevel", "Proof Act1DenOfEvil goal met"], bot.Calls);
        Assert.Equal("Act1DenOfEvil: the goal is met.", log.Lines[^1]);
    }

    [Fact]
    public void Burial_Grounds_go_where_Blood_Raven_is_placed_fight_her_and_tell_Kashya()
    {
        var (bot, services, log) = World();
        bot.MonsterPresets[MonsterId.BloodRaven] = new Point(1300, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Boss(MonsterId.BloodRaven, new Point(1310, 1200)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1SistersBurialGrounds, npc == MonsterId.Kashya ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new SistersBurialGrounds(services, bot);

        Assert.Equal(7, quest.MinimumLevel(Context));
        quest.Run(Context);

        Assert.Equal(
        [
            "TravelTo BurialGrounds", "GoTo (1300, 1200) within 20", "ExploreLevel", "FightBoss BloodRaven", "TravelTo RogueEncampment",
            "TalkTo Kashya 6", "Proof talked to Kashya", "Proof Act1SistersBurialGrounds goal met",
        ], bot.Calls);
        Assert.Contains($"BloodRaven is placed at {new Point(1300, 1200)}: going there.", log.Lines);
        Assert.Equal("Act1SistersBurialGrounds: to BurialGrounds for BloodRaven.", log.Lines[0]);
    }

    [Fact]
    public void A_quest_log_that_does_not_move_on_is_said()
    {
        var (bot, services, log) = World();

        new SistersToTheSlaughter(services, bot).Run(Context);

        Assert.Equal("Act1SistersToTheSlaughter: the quest log has not moved on.", log.Lines[^1]);
        Assert.Equal("Proof Act1SistersToTheSlaughter not done", bot.Calls[^1]);
        Assert.Contains("TalkTo Akara 6", bot.Calls);
    }

    [GoldenFact]
    public void Forgotten_Tower_goes_where_the_map_places_the_Countess()
    {
        var (bot, services, log) = World();
        bot.Database = Data;
        var countess = Data.SuperUniques.First(s => s.Code.Replace(" ", "") == "TheCountess");
        bot.Npcs.Add((Data.Monsters.Count + countess.Index, new Point(1500, 1400)));
        bot.Npcs.Add((12, new Point(1200, 1200)));
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { SuperUnique(countess.Index, new Point(1505, 1400)) });
        var quest = new ForgottenTower(services, bot);

        Assert.Equal(10, quest.MinimumLevel(Context));
        quest.Run(Context);

        Assert.Equal(["TravelTo TowerCellarLevel5", "GoTo (1500, 1400) within 20", "ExploreLevel", "FightBoss TheCountess"], bot.Calls.Take(4));
        Assert.Contains($"TheCountess is placed at {new Point(1500, 1400)}: going there.", log.Lines);
        Assert.Empty(bot.ReadMonsters());
    }

    [GoldenFact]
    public void A_super_unique_no_preset_places_is_explored_for_and_the_presets_named()
    {
        var (bot, services, log) = World();
        bot.Database = Data;
        bot.Npcs.Add((Data.Monsters.Count + 3, new Point(1500, 1400)));

        new ForgottenTower(services, bot).Run(Context);

        Assert.Equal(["TravelTo TowerCellarLevel5", "ExploreLevel", "FightBoss TheCountess"], bot.Calls.Take(3));
        Assert.Contains("TheCountess: no preset places it (super unique presets here: 3).", log.Lines);
    }

    [GoldenFact]
    public void An_unknown_super_unique_warns_and_takes_any()
    {
        var (bot, services, log) = World();
        bot.Database = Data;

        new D2Dotnet.Automation.Quests.ClearAreaQuest(services, bot, QuestId.Act5SiegeOnHarrogath, AreaId.BloodyFoothills, 1, MonsterId.Larzuk, superUnique: "Nobody Here").Run(Context);

        Assert.Contains("Warning: no super unique named Nobody Here in superuniques.txt: any super unique counts as the boss.", log.Lines);
    }

    [Fact]
    public void Search_for_Cain_with_the_scroll_has_Akara_read_it_opens_the_stones_and_frees_Cain()
    {
        var (bot, services, log) = World();
        var progress = new MemoryQuestProgress();
        CairnWorld(bot);
        bot.Carry(ItemId.ScrollOfInifuss);
        var quest = new SearchForCain(services, bot, progress);

        Assert.Equal(MonsterQueries.DeadlyBelowLevel, quest.MinimumLevel(Context));
        Assert.Equal([MonsterId.Akara], quest.RewardGivers);
        quest.Run(Context);

        Assert.Equal(["KeepQuestItem ScrollOfInifuss", "TravelTo RogueEncampment", "TalkTo Akara 4", "TravelTo StonyField", "WalkTo (1200, 1200) within 8", "FightNearby 25"],
            bot.Calls.Take(6));
        Assert.Equal(6, bot.Calls.Count(c => c.StartsWith("UseObject CairnStone", StringComparison.Ordinal)));
        Assert.Equal(
        [
            "UseObject PermanentTownPortal", "WaitForArea Tristram 10", "WalkTo (1400, 1400) within 8", "FightNearby 25",
            "UseObject CainGibbet", "TravelTo RogueEncampment",
        ], bot.Calls.TakeLast(6));
        Assert.True(progress.CairnStonesOpened("Her", Difficulty.Normal));
        Assert.Contains("Entering the portal to Tristram.", log.Lines);
        Assert.True(quest.IsDone(Context));
        Assert.Equal(["SearchForCainQuest.OpenThePortal"], bot.Clock.Waits.Distinct());
    }

    [Fact]
    public void Search_for_Cain_without_scroll_or_key_tries_the_stones_then_the_tree_in_a_new_game()
    {
        var (bot, services, log) = World();
        var progress = new MemoryQuestProgress();
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = new Point(900, 900);
        // The tree gives nothing in this game; in the next it gives the scroll.
        bot.OnNewGame = () => bot.Drops[ObjectId.InifussTree] = ItemId.ScrollOfInifuss;

        new SearchForCain(services, bot, progress).Run(Context);

        Assert.Contains("Neither the scroll nor the key: trying the Cairn Stones without them first.", log.Lines);
        Assert.Contains("Touched the Cairn Stones, but no portal opened. The scroll, then.", log.Lines);
        Assert.Contains("The Tree of Inifuss gave nothing (used in this game): a new game, and the tree again.", log.Lines);
        Assert.Equal(2, bot.Calls.Count(c => c == "UseObject InifussTree"));
        Assert.Contains("NewGame", bot.Calls);
        Assert.Contains("TalkTo Akara 4", bot.Calls);
        Assert.True(bot.HasItem(ItemId.KeyToTheCairnStones));
        Assert.Equal("TravelTo RogueEncampment", bot.Calls[^1]);
        Assert.True(progress.CairnStonesOpened("Her", Difficulty.Normal));
    }

    [Fact]
    public void Search_for_Cain_stops_when_the_tree_gives_nothing_in_the_new_game_either()
    {
        var (bot, services, _) = World();
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = new Point(900, 900);

        var stop = Assert.Throws<AutomationStoppedException>(() => new SearchForCain(services, bot, new MemoryQuestProgress()).Run(Context));

        Assert.Equal("Could not use the Tree of Inifuss, in a new game too.", stop.Message);
    }

    [Fact]
    public void Search_for_Cain_once_the_stones_opened_goes_straight_to_them_and_in_Tristram_frees_Cain()
    {
        var (bot, services, _) = World();
        var progress = new MemoryQuestProgress();
        progress.MarkCairnStonesOpened("Her", Difficulty.Normal, "");
        CairnWorld(bot, openWithoutKey: true);

        new SearchForCain(services, bot, progress).Run(Context);

        Assert.Equal(["KeepQuestItem ScrollOfInifuss", "TravelTo StonyField"], bot.Calls.Take(2));

        var (inTristram, tristramServices, _) = World(AreaId.Tristram);
        CairnWorld(inTristram);
        new SearchForCain(tristramServices, inTristram, progress).Run(Context);
        Assert.Equal(["KeepQuestItem ScrollOfInifuss", "WalkTo (1400, 1400) within 8", "FightNearby 25", "UseObject CainGibbet", "TravelTo RogueEncampment"],
            inTristram.Calls);
    }

    [Fact]
    public void Tools_of_the_Trade_fetches_the_Malus_and_takes_it_to_Charsi()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.Malus] = new Point(1100, 1050);
        bot.Drops[ObjectId.Malus] = ItemId.HoradricMalus;
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        var quest = new ToolsOfTheTrade(services);

        Assert.False(quest.IsDone(Context));
        quest.Run(Context);

        Assert.Equal(
        [
            "KeepQuestItem HoradricMalus", "TravelTo Barracks", "KeepQuestItem HoradricMalus", "WalkTo (1100, 1050) within 8", "FightNearby 25",
            "Proof at the Malus", "UseObject Malus", "FightNearby 15", "PickUpNearby 15", "Proof got the HoradricMalus",
            "TravelTo RogueEncampment", "TalkTo Charsi 5", "Proof talked to Charsi",
        ], bot.Calls);
        Assert.Equal(["Fetching the Horadric Malus from the Barracks.", "Act1ToolsOfTheTrade: the HoradricMalus from the Malus in Barracks.",
            "Act1ToolsOfTheTrade: got the HoradricMalus.", "Taking the Horadric Malus to Charsi.", "Act1ToolsOfTheTrade: to Charsi."], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public void Tools_of_the_Trade_with_the_Malus_carried_only_delivers_it_and_stops_when_it_never_drops()
    {
        var (bot, services, _) = World();
        bot.Carry(ItemId.HoradricMalus);
        new ToolsOfTheTrade(services).Run(Context);
        Assert.Equal(["KeepQuestItem HoradricMalus", "TravelTo RogueEncampment", "TalkTo Charsi 5", "Proof talked to Charsi"], bot.Calls);

        var (empty, emptyServices, _) = World();
        empty.Presets[ObjectId.Malus] = new Point(1100, 1050);
        var stop = Assert.Throws<AutomationStoppedException>(() => new ToolsOfTheTrade(emptyServices).Run(Context));
        Assert.IsNotType<NavigationStuckException>(stop);
        Assert.Equal("No HoradricMalus after the Malus.", stop.Message);
        Assert.DoesNotContain("TalkTo Charsi 5", empty.Calls);
    }

    [Fact]
    public void Travel_East_picks_Warrivs_way_and_waits_through_the_cinematic()
    {
        var (bot, services, log) = World(AreaId.RogueEncampment);
        bot.OnChoose = (npc, option) => bot.MoveTo(AreaId.LutGholein);
        var east = new TravelEast(services, bot, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein);

        Assert.Equal("To LutGholein with Warriv", east.Title);
        Assert.Equal(QuestId.Act1SistersToTheSlaughter, east.Quest);
        Assert.False(east.WaitsForGuideLevel);
        east.Run(Context);

        Assert.Equal(
        [
            "TravelTo RogueEncampment", "WaitThroughCinematic LutGholein 3", "ChooseOption Warriv 1 settle 3", "WaitThroughCinematic LutGholein 300",
            "WaitForArea LutGholein 20", "Proof in LutGholein",
        ], bot.Calls);
        Assert.Equal(["To LutGholein with Warriv."], log.Lines);
    }

    [Fact]
    public void Travel_East_goes_through_a_portal_by_the_guide_and_skips_the_arrival()
    {
        var (bot, services, log) = World(AreaId.PandemoniumFortress);
        bot.Put("Monsters", new List<Monster> { new() { Id = new UnitId(9), Class = MonsterId.Tyrael2, Position = new Point(1010, 1000) } });
        bot.Show(new GameObject { Id = new UnitId(77), Class = ObjectId.PermanentTownPortal, Position = new Point(1015, 1005) },
            new GameObject { Id = new UnitId(78), Class = ObjectId.TownPortal, Position = new Point(1012, 1000) });
        bot.OnWalkWithoutFighting = () => bot.MoveTo(AreaId.Harrogath);

        new TravelEast(services, bot, QuestId.Act4TerrorsEnd, MonsterId.Tyrael2, AreaId.Harrogath).Run(Context);

        Assert.Equal(
        [
            "TravelTo PandemoniumFortress", "WalkWithoutFighting (1015, 1005) within 2", "SkipArrival", "WaitThroughCinematic Harrogath 300",
            "WaitForArea Harrogath 20", "Proof in Harrogath",
        ], bot.Calls);
        Assert.Contains($"Tyrael2's PermanentTownPortal (60) at {new Point(1015, 1005)}: through it to Harrogath.", log.Lines);
    }

    [Fact]
    public void Travel_East_is_stuck_when_the_way_cannot_be_picked()
    {
        var (bot, services, _) = World(AreaId.RogueEncampment);

        var stuck = Assert.Throws<NavigationStuckException>(() =>
            new TravelEast(services, bot, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein).Run(Context));

        Assert.Equal("Could not pick Warriv's way to LutGholein.", stuck.Message);
    }

    [GoldenFact]
    public void Travel_East_is_done_once_she_has_been_in_the_next_act()
    {
        var (bot, services, _) = World();
        bot.Database = Data;
        var east = new TravelEast(services, bot, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein);

        Assert.False(east.IsDone(Context));
        bot.ActsBeen.Add(ActId.Act2);
        Assert.True(east.IsDone(Context));
    }

    [Fact]
    public void Respec_resets_at_Akara_with_Enter_on_the_confirmation_and_is_marked_used()
    {
        var (bot, services, log) = World();
        var progress = new MemoryQuestProgress();
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.UpdateQuestLogCompleted);
        bot.SetStats(energy: 60, statPoints: 0);
        bot.OnKey = key => bot.SetStats(energy: 10, statPoints: 140);
        var respec = new RespecActivity(services, bot, progress);

        Assert.Equal("Respec at Akara", respec.Title);
        Assert.False(respec.IsDone(Context));
        respec.Run(Context);

        Assert.Equal(["TravelTo RogueEncampment", "ChooseOptionByKeys Akara 2 settle 5", "PressKey 13", "CloseDialog", "Proof respec"], bot.Calls);
        Assert.Equal("Respec: 140 stat and  skill points to spend again.", log.Lines[^1]);
        Assert.True(progress.RespecUsed(Difficulty.Normal));
        Assert.EndsWith(" reset", progress.Notes.Single());
        Assert.True(respec.IsDone(Context));
    }

    [Fact]
    public void Respec_that_does_not_reset_is_a_failure_and_never_tried_again()
    {
        var (bot, services, _) = World();
        var progress = new MemoryQuestProgress();
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.UpdateQuestLogCompleted);
        bot.SetStats(energy: 60, statPoints: 0);
        var respec = new RespecActivity(services, bot, progress);

        respec.Run(Context);

        Assert.Equal("Failure Akara's respec did not reset the points.", bot.Calls[^1]);
        Assert.EndsWith(" not reset", progress.Notes.Single());
        Assert.True(respec.IsDone(Context));
    }

    [Fact]
    public void Respec_is_done_while_the_build_does_not_ask_for_it()
    {
        var (bot, services, _) = World();
        bot.SetStats(energy: 30, statPoints: 0);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.UpdateQuestLogCompleted);
        Assert.True(new RespecActivity(services, bot, new MemoryQuestProgress()).IsDone(Context));

        bot.SetStats(energy: 60, statPoints: 0);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.None);
        Assert.True(new RespecActivity(services, bot, new MemoryQuestProgress()).IsDone(Context));
    }

    [GoldenFact]
    public void Rewards_talk_to_each_giver_in_the_acts_town_and_take_Charsis_imbue_on_the_anvil()
    {
        var (bot, services, log) = World(AreaId.LutGholein);
        bot.Database = Data;
        bot.SetQuest(QuestId.Act1SistersBurialGrounds, QuestStatus.RewardPending);
        bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1SistersBurialGrounds, QuestStatus.RewardGranted);
        bot.CarryItem(new Item { Id = new UnitId(500), Class = ItemId.HardLeatherArmor, Quality = ItemQuality.Normal, Location = ItemLocation.Inventory });
        bot.AnvilWorks = true;
        var rewards = new RewardsActivity(services, bot, new Wearable(), ActId.Act1);

        Assert.Equal("Act1: every reward", rewards.Title);
        Assert.Equal(QuestId.Act1SistersToTheSlaughter, rewards.Quest);
        Assert.False(rewards.IsDone(Context));
        rewards.Run(Context);

        Assert.Equal(
        [
            "TravelTo RogueEncampment", "TalkTo Kashya 5", "ProofQuestLog Act1SistersBurialGrounds reward", "Anvil Act1ToolsOfTheTrade Charsi Charsi's imbue",
            "ProofQuestLog Act1ToolsOfTheTrade reward",
        ], bot.Calls);
        Assert.Equal("Act1's rewards waiting: Act1SistersBurialGrounds, Act1ToolsOfTheTrade.", log.Lines[0]);
        Assert.Contains("RewardsQuest.Talk", bot.Clock.Waits);
        Assert.True(rewards.IsDone(Context));
    }

    [GoldenFact]
    public void A_reward_not_collected_is_a_failure_not_tried_again_and_the_imbue_waits_for_an_item()
    {
        var (bot, services, _) = World();
        bot.Database = Data;
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.RewardPending);
        bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        var failed = new HashSet<QuestId>();
        var rewards = new RewardsActivity(services, bot, new Wearable(), ActId.Act1, failed);

        rewards.Run(Context);

        Assert.Equal(["TravelTo RogueEncampment", "TalkTo Akara 5", "Failure The Act1DenOfEvil reward could not be collected (RewardPending)."], bot.Calls);
        Assert.Equal([QuestId.Act1DenOfEvil], failed);
        Assert.True(rewards.IsDone(Context));
        Assert.True(new RewardsActivity(services, bot, new Wearable(), ActId.Act1, failed).IsDone(Context));
    }

    [Fact]
    public void Imbuable_items_are_normal_or_superior_without_sockets()
    {
        Assert.True(RewardsActivity.Imbuable(new Item { Class = ItemId.HardLeatherArmor, Quality = ItemQuality.Superior }));
        Assert.False(RewardsActivity.Imbuable(new Item { Class = ItemId.HardLeatherArmor, Quality = ItemQuality.Magic }));
        Assert.False(RewardsActivity.Imbuable(new Item
        {
            Class = ItemId.HardLeatherArmor,
            Quality = ItemQuality.Normal,
            Stats = new StatList([new Stat(StatId.NumSockets, 2)]),
        }));
    }

    [Fact]
    public void Waypoints_are_travelled_to_and_activated_in_the_acts_order_and_one_that_fails_is_not_tried_again()
    {
        var (bot, services, log) = World();
        bot.Waypoints[ActId.Act1] = [AreaId.ColdPlains, AreaId.StonyField, AreaId.DarkWood];
        bot.Have.Add(AreaId.StonyField);
        bot.FailWaypoint = AreaId.DarkWood;
        var failed = new HashSet<AreaId>();
        var waypoints = new CollectWaypointsActivity(services, bot, ActId.Act1, failed);

        Assert.Equal("Act1: every waypoint", waypoints.Title);
        Assert.False(waypoints.IsDone(Context));
        waypoints.Run(Context);

        Assert.Equal(
        [
            "TravelTo ColdPlains", "ActivateWaypoint", "Proof ColdPlains waypoint", "TravelTo DarkWood", "ActivateWaypoint",
            "Failure The DarkWood waypoint could not be activated.",
        ], bot.Calls);
        Assert.Equal(["Act1's waypoints: ColdPlains, DarkWood not activated yet.", "The ColdPlains waypoint is activated."], log.Lines);
        Assert.Equal([AreaId.DarkWood], failed);
        Assert.True(waypoints.IsDone(Context));
    }

    [Fact]
    public void Act1_quests_are_listed_in_the_bots_order()
    {
        var (bot, services, _) = World();
        var all = Act1Quests.All(services, bot, new MemoryQuestProgress(), new Wearable());

        Assert.Equal(
        [
            "DenOfEvil", "RespecActivity", "SistersBurialGrounds", "SearchForCain", "ForgottenTower", "ToolsOfTheTrade",
            "SistersToTheSlaughter", "RewardsActivity", "CollectWaypointsActivity", "TravelEast",
        ], all.Select(q => q.GetType().Name));
        Assert.Equal(
        [
            QuestId.Act1DenOfEvil, QuestId.Act1DenOfEvil, QuestId.Act1SistersBurialGrounds, QuestId.Act1TheSearchForCain,
            QuestId.Act1TheForgottenTower, QuestId.Act1ToolsOfTheTrade, QuestId.Act1SistersToTheSlaughter,
            QuestId.Act1SistersToTheSlaughter, QuestId.Act1SistersToTheSlaughter, QuestId.Act1SistersToTheSlaughter,
        ], all.Select(q => q.Quest));
        Assert.All(all.Take(7).Where(q => q is not RespecActivity), q => Assert.Equal(QuestTitles.Of(q.Quest), q.Title));
        Assert.All(all, q => Assert.Equal(q.Quest.ToString(), q.LogName));
    }

    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static (FakeActBot Bot, QuestServices Services, ListLogger Log) World(AreaId area = AreaId.BloodMoor)
    {
        var bot = new FakeActBot(area);
        var log = new ListLogger();
        return (bot, new QuestServices(bot, bot.Clock, new EquipmentService(bot, bot.Store), log), log);
    }

    // The Cairn Stones by the Stony Field's preset, lit by a touch while the key is carried (or always); the red portal once
    // all are lit, to Tristram; Cain's cage there, the quest moved on by its click; Akara reading the scroll into the key.
    private static void CairnWorld(FakeActBot bot, bool openWithoutKey = false)
    {
        ObjectId[] stones =
        [
            ObjectId.CairnStoneAlpha, ObjectId.CairnStoneBeta, ObjectId.CairnStoneGamma,
            ObjectId.CairnStoneDelta, ObjectId.CairnStoneLambda, ObjectId.CairnStoneTheta,
        ];
        bot.Presets[ObjectId.CairnStoneAlpha] = new Point(1200, 1200);
        bot.Presets[ObjectId.CainGibbet] = new Point(1400, 1400);
        bot.Show([.. stones.Select((s, i) => new GameObject { Id = new UnitId((uint)(60 + i)), Class = s, Position = new Point(1200 + i, 1200) })]);
        bot.PortalsTo[ObjectId.PermanentTownPortal] = AreaId.Tristram;
        var lit = new HashSet<ObjectId>();
        bot.OnUse = used =>
        {
            if (stones.Contains(used))
            {
                if (openWithoutKey || bot.HasItem(ItemId.KeyToTheCairnStones))
                    lit.Add(used);
                // (The fake's click opens whatever it clicks: the stones stay dark unless lit.)
                bot.Put("Objects", bot.ReadObjects().Select(o => stones.Contains(o.Class) ? o with { Mode = lit.Contains(o.Class) ? 2u : 0u } : o).ToList());
                if (lit.Count == stones.Length && !bot.ReadObjects().Any(o => o.IsRedPortal))
                    bot.Show(new GameObject { Id = new UnitId(90), Class = ObjectId.PermanentTownPortal, Position = new Point(1205, 1205) });
            }
            else if (used == ObjectId.CainGibbet)
            {
                bot.SetQuest(QuestId.Act1TheSearchForCain, QuestStatus.RewardPending);
            }
        };
        bot.OnTalk = npc =>
        {
            if (npc == MonsterId.Akara && bot.HasItem(ItemId.ScrollOfInifuss))
                bot.ReadTheScroll();
        };
    }

    private static Monster Boss(MonsterId kind, Point at) => new()
    {
        Id = new UnitId(7),
        Class = kind,
        Position = at,
        Type = MonsterType.Unique,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };

    private static Monster SuperUnique(int index, Point at) => new()
    {
        Id = new UnitId(8),
        Class = MonsterId.DarkStalker,
        Position = at,
        Type = MonsterType.SuperUnique,
        SuperUniqueId = index,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };

    /// <summary>Every item but potions has a slot and can be worn.</summary>
    private sealed class Wearable : IItemEvaluator
    {
        public GearSlot SlotOf(Item item) => GearSlot.Torso;

        public bool CanWear(MainPlayer player, Item item) => true;

        public double? Score(Item item, CharacterClass characterClass) => 1;

        public double? Gain(Item item, MainPlayer player, IReadOnlyList<Item> equipped) => 0;

        public bool IsUpgrade(Item item, MainPlayer player, IReadOnlyList<Item> equipped, double margin = 1) => false;
    }

    private sealed class MemoryQuestProgress : IQuestProgressStore
    {
        private readonly HashSet<(string, Difficulty)> _stones = [];
        private readonly HashSet<Difficulty> _respec = [];

        public List<string> Notes { get; } = [];

        public bool CairnStonesOpened(string character, Difficulty difficulty) => _stones.Contains((character, difficulty));

        public void MarkCairnStonesOpened(string character, Difficulty difficulty, string questState) => _stones.Add((character, difficulty));

        public bool RespecUsed(Difficulty difficulty) => _respec.Contains(difficulty);

        public void MarkRespecUsed(Difficulty difficulty, string note)
        {
            _respec.Add(difficulty);
            Notes.Add(note);
        }
    }

    /// <summary>The quest steps' fake with what the moved act quests borrow besides (<see cref="ILegacyActQuests"/>).</summary>
    private sealed class FakeActBot(AreaId area) : FakeQuestBot(area), ILegacyActQuests
    {
        public GameDatabase? Database { get; set; }

        public List<(int ClassId, Point Position)> Npcs { get; } = [];

        public HashSet<ActId> ActsBeen { get; } = [];

        public Dictionary<ActId, AreaId[]> Waypoints { get; } = [];

        public HashSet<AreaId> Have { get; } = [];

        public AreaId? FailWaypoint { get; set; }

        public bool AnvilWorks { get; set; }

        public Action? OnNewGame { get; set; }

        public Action? OnWalkWithoutFighting { get; set; }

        public Action<MonsterId, int>? OnChoose { get; set; }

        public Action<int>? OnKey { get; set; }

        // (Read by the boss quests before they need it, as bot.Data was: null where a test needs none.)
        public GameDatabase Data => Database!;

        public Difficulty Difficulty => Difficulty.Normal;

        public CharacterProfile Profile => Profiles.FireSorceress;

        public void SetQuest(QuestId quest, QuestStatus status) =>
            Put("Quests", new Dictionary<QuestId, QuestStatus>(Game.Snapshot.Quests) { [quest] = status });

        public void SetStats(int energy, int statPoints) => Put("MainPlayer", Her with
        {
            Stats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.StatPoints, statPoints), new Stat(StatId.Energy, energy)]),
            BaseStats = new StatList([new Stat(StatId.Level, 30), new Stat(StatId.Energy, energy)]),
        });

        public void MoveTo(AreaId to) => Put("MainPlayer", Her with { Area = to });

        public void CarryItem(Item item) => SetItems([.. Items, item]);

        public void ReadTheScroll() =>
            SetItems([.. Items.Select(i => i.Class == ItemId.ScrollOfInifuss ? i with { Class = ItemId.KeyToTheCairnStones } : i)]);

        public OpenMenus ReadMenus() => default;

        public IReadOnlyList<(int ClassId, Point Position)> NpcPresets() => Npcs;

        public void WalkWithoutFighting(Point target, int arriveWithin, Func<bool>? until = null)
        {
            Calls.Add($"WalkWithoutFighting ({target.X}, {target.Y}) within {arriveWithin}");
            OnWalkWithoutFighting?.Invoke();
        }

        public bool UseObjectUnit(ObjectId objectClass, UnitId only, Func<bool>? until = null)
        {
            Calls.Add($"UseObjectUnit {objectClass} {only}");
            return until?.Invoke() ?? true;
        }

        public void NewGame()
        {
            Calls.Add("NewGame");
            OnNewGame?.Invoke();
        }

        public bool HasBeenInAct(ActId act) => ActsBeen.Contains(act);

        public bool WaitThroughCinematic(AreaId area, int seconds)
        {
            Calls.Add($"WaitThroughCinematic {area} {seconds}");
            return ReadPlayer()?.Area == area;
        }

        public void SkipArrival() => Calls.Add("SkipArrival");

        public bool ChooseOption(MonsterId npc, Func<bool> done, double settle, int option)
        {
            Calls.Add($"ChooseOption {npc} {option} settle {settle}");
            OnChoose?.Invoke(npc, option);
            return done();
        }

        public bool ChooseOptionByKeys(MonsterId npc, Func<bool> done, double settle, int option)
        {
            Calls.Add($"ChooseOptionByKeys {npc} {option} settle {settle}");
            // The menu waits: a second on, the confirmation's Enter goes.
            for (var i = 0; i < 4; i++)
            {
                if (done())
                    return true;
                Clock.Sleep(TimeSpan.FromMilliseconds(600), "ChooseOptionByKeys");
            }

            return done();
        }

        public void PressKey(int virtualKey)
        {
            Calls.Add($"PressKey {virtualKey}");
            OnKey?.Invoke(virtualKey);
        }

        public void CloseDialog() => Calls.Add("CloseDialog");

        public void Failure(string message) => Calls.Add($"Failure {message}");

        public void ProofQuestLog(string moment) => Calls.Add($"ProofQuestLog {moment}");

        public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Waypoints.GetValueOrDefault(act, []);

        public bool HasWaypoint(MainPlayer player, AreaId area) => Have.Contains(area);

        public bool ActivateWaypoint(bool force)
        {
            Calls.Add("ActivateWaypoint");
            if (ReadPlayer()?.Area is not { } here || here == FailWaypoint)
                return false;
            Have.Add(here);
            return true;
        }

        public bool Anvil(QuestId quest, MonsterId giver, string what, Func<Item, bool> fits)
        {
            Calls.Add($"Anvil {quest} {giver} {what}");
            if (!AnvilWorks)
                return false;
            SetQuest(quest, QuestStatus.RewardGranted);
            return true;
        }
    }
}
