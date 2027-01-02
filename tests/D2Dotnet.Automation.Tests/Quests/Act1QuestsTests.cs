using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act1;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 54 of the architecture's migration: Act 1's quests in the library (Quests.Act1: the Den of Evil, the Burial Grounds, the
/// Search for Cain, the Forgotten Tower, Tools of the Trade, Andariel; the ClearAreaQuest and TravelEast shapes; the
/// rewards, waypoints and respec activities), each step the old quest's, over a <see cref="FakeGameState"/> the fake bot
/// reads and answers each step in.
/// </summary>
public sealed class Act1QuestsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    [Fact]
    public async Task Den_of_Evil_explores_the_den_and_goes_back_to_Akara_for_the_quest_log()
    {
        var (bot, services, log) = World();
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.RewardPending);
        var den = new DenOfEvil(services);

        Assert.False(den.IsDone(Context));
        Assert.Equal(1, den.MinimumLevel(Context));
        Assert.Equal([MonsterId.Akara], den.RewardGivers);
        await den.RunAsync(Context);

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
    public async Task Den_of_Evil_met_on_the_way_needs_no_talk()
    {
        var (bot, services, log) = World();
        bot.OnExplore = () => bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.PrimaryGoalCompleted);

        await new DenOfEvil(services).RunAsync(Context);

        Assert.Equal(["TravelTo DenOfEvil", "ExploreLevel", "Proof Act1DenOfEvil goal met"], bot.Calls);
        Assert.Equal("Act1DenOfEvil: the goal is met.", log.Lines[^1]);
    }

    [Fact]
    public async Task Burial_Grounds_go_where_Blood_Raven_is_placed_fight_them_and_tell_Kashya()
    {
        var (bot, services, log) = World();
        bot.MonsterPresets[MonsterId.BloodRaven] = new Point(1300, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Boss(MonsterId.BloodRaven, new Point(1310, 1200)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1SistersBurialGrounds, npc == MonsterId.Kashya ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new SistersBurialGrounds(services);

        Assert.Equal(1, quest.MinimumLevel(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo BurialGrounds", "GoTo (1300, 1200) within 20", "ExploreLevel", "FightBoss BloodRaven", "Proof BloodRaven killed",
            "WalkTo (1310, 1200) within 6", "FightNearby 20", "PickUpNearby 30", "TravelTo RogueEncampment",
            "TalkTo Kashya 6", "Proof talked to Kashya", "Proof Act1SistersBurialGrounds goal met",
        ], bot.Calls);
        Assert.Contains($"BloodRaven is placed at {new Point(1300, 1200)}: going there.", log.Lines);
        Assert.Equal("Act1SistersBurialGrounds: to BurialGrounds for BloodRaven.", log.Lines[0]);
    }

    // (Blood Raven left at 52 % of their life was exchanged for a new one: run4414 09:34:48, 29 December 2026.)
    [Fact]
    public async Task A_boss_left_alive_is_gone_back_to_in_the_same_game()
    {
        var (bot, services, _) = World();
        var raven = Boss(MonsterId.BloodRaven, new Point(1310, 1200));
        bot.MonsterPresets[MonsterId.BloodRaven] = new Point(1300, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { raven });
        bot.Undying.Add(raven.Id);

        await new SistersBurialGrounds(services).RunAsync(Context);

        Assert.Contains("FightBoss BloodRaven", bot.Calls);
        Assert.DoesNotContain("NewGame", bot.Calls);
    }

    [Fact]
    public async Task A_quest_log_that_does_not_move_on_is_said()
    {
        var (bot, services, log) = World();

        await new SistersToTheSlaughter(services).RunAsync(Context);

        Assert.Contains("Act1SistersToTheSlaughter: the quest log has not moved on.", log.Lines);
        Assert.Contains("TalkTo Akara 6", bot.Calls);
        // (Andariel is not there again in this game: a new one. Radament's emptied sewers were searched five times over; run4161, 26 December 2026.)
        Assert.Equal(["Proof Act1SistersToTheSlaughter not done", "NewGame"], bot.Calls[^2..]);
    }

    [Fact]
    public async Task A_level_not_yet_cleared_is_gone_on_with_in_the_same_game()
    {
        var (bot, services, _) = World();

        await new DenOfEvil(services).RunAsync(Context);

        Assert.Equal("Proof Act1DenOfEvil not done", bot.Calls[^1]);
        Assert.DoesNotContain("NewGame", bot.Calls);
    }

    [GoldenFact]
    public async Task Forgotten_Tower_goes_where_the_map_places_the_Countess()
    {
        var (bot, services, log) = World(data: Data);
        var countess = Data.SuperUniques.First(s => s.Code.Replace(" ", "") == "TheCountess");
        bot.Npcs.Add((Data.Monsters.Count + countess.Index, new Point(1500, 1400)));
        bot.Npcs.Add((12, new Point(1200, 1200)));
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { SuperUnique(countess.Index, new Point(1505, 1400)) });
        var quest = new ForgottenTower(services);

        Assert.Equal(1, quest.MinimumLevel(Context));
        await quest.RunAsync(Context);

        Assert.Equal(["TravelTo TowerCellarLevel5", "GoTo (1500, 1400) within 20", "ExploreLevel", "FightBoss TheCountess"], bot.Calls.Take(4));
        Assert.Contains($"TheCountess is placed at {new Point(1500, 1400)}: going there.", log.Lines);
        Assert.Empty(bot.ReadMonsters());
    }

    [GoldenFact]
    public async Task A_super_unique_no_preset_places_is_explored_for_and_the_presets_named()
    {
        var (bot, services, log) = World(data: Data);
        bot.Npcs.Add((Data.Monsters.Count + 3, new Point(1500, 1400)));

        await new ForgottenTower(services).RunAsync(Context);

        Assert.Equal(["TravelTo TowerCellarLevel5", "ExploreLevel", "FightBoss TheCountess"], bot.Calls.Take(3));
        Assert.Contains("TheCountess: no preset places it (super unique presets here: 3).", log.Lines);
    }

    [GoldenFact]
    public async Task An_unknown_super_unique_warns_and_takes_any()
    {
        var (bot, services, log) = World(data: Data);

        await new D2Dotnet.Automation.Quests.ClearAreaQuest(services, QuestId.Act5SiegeOnHarrogath, AreaId.BloodyFoothills, MonsterId.Larzuk, superUnique: "Nobody Here").RunAsync(Context);

        Assert.Contains("Warning: no super unique named Nobody Here in superuniques.txt: any super unique counts as the boss.", log.Lines);
    }

    [Fact]
    public async Task Search_for_Cain_with_the_scroll_has_Akara_read_it_opens_the_stones_and_frees_Cain()
    {
        var (bot, services, log) = World();
        var progress = new QuestProgress(bot.Reader);
        CairnWorld(bot);
        bot.Carry(ItemId.ScrollOfInifuss);
        var quest = new SearchForCain(services, progress);

        Assert.Equal([MonsterId.Akara], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(["KeepQuestItem ScrollOfInifuss", "ReturnThroughPortal Tristram", "TravelTo RogueEncampment", "TalkTo Akara 4", "TravelTo StonyField", "WalkTo (1200, 1200) within 8", "FightNearby 25"],
            bot.Calls.Take(7));
        Assert.Equal(5, bot.Calls.Count(c => c.StartsWith("UseObject CairnStone", StringComparison.Ordinal)));
        Assert.Equal(
        [
            "UseObject PermanentTownPortal", "WaitForArea Tristram 10", "WalkTo (1400, 1400) within 8", "FightNearby 25",
            "UseObject CainGibbet", "TravelTo RogueEncampment",
        ], bot.Calls.TakeLast(6));
        Assert.True(progress.CairnStonesOpened("Ayla", Difficulty.Normal));
        Assert.Contains("Entering the portal to Tristram.", log.Lines);
        Assert.True(quest.IsDone(Context));
        // (The portal's rising, and Cain stepping out of the cage and leaving: nothing else is waited for.)
        Assert.All(bot.Clock.Waits, w => Assert.Contains(w, new[] { "SearchForCainQuest.OpenThePortal", "SearchForCain.CainStepsOut", "SearchForCain.CainLeaves" }));
    }

    [Fact]
    public async Task Search_for_Cain_touches_each_dark_stone_once_a_round_while_they_light_in_their_order()
    {
        var (bot, services, log) = World();
        CairnWorld(bot, order: [ObjectId.CairnStoneLambda, ObjectId.CairnStoneDelta, ObjectId.CairnStoneGamma, ObjectId.CairnStoneBeta, ObjectId.CairnStoneAlpha]);
        bot.Carry(ItemId.KeyToTheCairnStones);

        await new SearchForCain(services, new QuestProgress(bot.Reader)).RunAsync(Context);

        // In reverse order, one stone lights a round: 5 + 4 + 3 + 2 + 1 touches, the portal up after the fifth round.
        Assert.Equal(15, bot.Calls.Count(c => c.StartsWith("UseObject CairnStone", StringComparison.Ordinal)));
        Assert.Contains("Entering the portal to Tristram.", log.Lines);
    }

    [Fact]
    public async Task Search_for_Cain_without_scroll_or_key_goes_to_the_tree_first_and_again_in_a_new_game()
    {
        var (bot, services, log) = World();
        var progress = new QuestProgress(bot.Reader);
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = new Point(900, 900);
        // The tree gives nothing in this game; in the next it gives the scroll.
        bot.OnNewGame = () => bot.Drops[ObjectId.InifussTree] = ItemId.ScrollOfInifuss;

        await new SearchForCain(services, progress).RunAsync(Context);

        Assert.Contains("The Tree of Inifuss gave nothing (used in this game): a new game, and the tree again.", log.Lines);
        Assert.Equal(2, bot.Calls.Count(c => c == "UseObject InifussTree"));
        // The stones are not gone to before the key is in hand: one round of five.
        Assert.DoesNotContain(log.Lines, l => l.Contains("Cairn Stones, round 2", StringComparison.Ordinal));
        Assert.Equal(5, bot.Calls.Count(c => c.StartsWith("UseObject CairnStone", StringComparison.Ordinal)));
        Assert.Contains("NewGame", bot.Calls);
        Assert.Contains("TalkTo Akara 4", bot.Calls);
        Assert.True(bot.HasItem(ItemId.KeyToTheCairnStones));
        Assert.Equal("TravelTo RogueEncampment", bot.Calls[^1]);
        Assert.True(progress.CairnStonesOpened("Ayla", Difficulty.Normal));
    }

    // (A trip to sell what lay about the tree, a word with Akara for potions, and the bot stopped for want of the scroll: run4563 02:42:03-02:42:21, 31 December 2026.)
    [Fact]
    public async Task The_scroll_read_by_Akara_on_a_trip_to_sell_loot_is_the_key_already()
    {
        var (bot, services, _) = World();
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = new Point(900, 900);
        bot.Drops[ObjectId.InifussTree] = ItemId.ScrollOfInifuss;
        bot.OnPickedUp = bot.ReadTheScroll;

        await new SearchForCain(services, new QuestProgress(bot.Reader)).RunAsync(Context);

        Assert.DoesNotContain("TalkTo Akara 4", bot.Calls);
        Assert.DoesNotContain("NewGame", bot.Calls);
        Assert.Equal(5, bot.Calls.Count(c => c.StartsWith("UseObject CairnStone", StringComparison.Ordinal)));
    }

    // (Six fights with Treehead Woodfist's Brutes, immune to cold, for one click on the tree they stood about; run4189 22:20-22:27, 26 December 2026.)
    [Theory]
    [InlineData(6, 1)]
    [InlineData(0, 0)] // none about it: straight there
    public async Task The_tree_s_scroll_is_taken_while_its_guards_are_led_off(int guards, int fewestHops)
    {
        var bot = new FakeQuestBot(AreaId.BloodMoor) { Sizes = { [ItemId.ScrollOfInifuss] = (2, 2) } };
        var tree = new Point(60, 60);
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = tree;
        bot.Drops[ObjectId.InifussTree] = ItemId.ScrollOfInifuss;
        bot.StandAt(new Point(100, 100));
        bot.Put("Monsters", Enumerable.Range(0, guards).Select(i => new Monster
        {
            Id = new UnitId((uint)(500 + i)), Class = MonsterId.Brute, Position = new Point(tree.X + i % 3, tree.Y + 2 + i / 3), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
        }).ToList());
        bot.Lead = new D2Dotnet.Automation.Combat.LeadOff(new D2Dotnet.Automation.World.MonsterQueries(bot.Reader, bot.Database, bot, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => bot)), bot.Heart, bot,
            new Act3QuestsTests.Mover(bot) { Hops = true }, new Diagnostics.TellingReporter(), bot.Clock);
        // The walks end near the tree, then at it; the guards run after the character, one step at each look.
        bot.OnWalkWithoutFighting = () => bot.StandAt(bot.Calls[^1].EndsWith("within 4", StringComparison.Ordinal) ? tree : new Point(79, 79));
        bot.Clock.OnWait = () =>
        {
            var me = bot.Player().Position;
            bot.Put("Monsters", bot.ReadMonsters().Select(m => m.Position.DistanceTo(me) <= 2 ? m
                : m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) }).ToList());
        };
        var used = bot.OnUse;
        var nearest = 0.0;
        bot.OnUse = o =>
        {
            if (o == ObjectId.InifussTree)
                nearest = bot.ReadMonsters().Select(m => m.Position.DistanceTo(tree)).DefaultIfEmpty(100).Min();
            used?.Invoke(o);
        };

        await new SearchForCain(bot.Services(), new QuestProgress(bot.Reader)).RunAsync(Context);

        var before = bot.Calls.TakeWhile(c => c != "UseObject InifussTree").ToList();
        Assert.DoesNotContain(before, c => c.StartsWith("FightNearby", StringComparison.Ordinal));
        Assert.InRange(before.Count(c => c == "Hop"), fewestHops, guards == 0 ? 0 : 10);
        Assert.True(nearest > 15, $"{nearest}");

        Assert.True(bot.HasItem(ItemId.KeyToTheCairnStones));
    }

    // (Five archers that stayed about Cain's cage were fought for half a minute before the one click; run4191 22:45:39, 26 December 2026.)
    [Theory]
    [InlineData(12, false)]
    [InlineData(4, true)] // beside it: in the way of the click
    public async Task Those_that_stay_about_the_tree_are_fought_only_when_they_stand_beside_it(int off, bool fought)
    {
        var bot = new FakeQuestBot(AreaId.BloodMoor);
        var tree = new Point(60, 60);
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = tree;
        bot.Drops[ObjectId.InifussTree] = ItemId.ScrollOfInifuss;
        bot.StandAt(new Point(100, 100));
        bot.Put("Monsters", new List<Monster>
        {
            new() { Id = new UnitId(500), Class = MonsterId.SkeletonArcher, Position = new Point(tree.X, tree.Y - off), Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]) },
        });
        bot.Lead = new D2Dotnet.Automation.Combat.LeadOff(new D2Dotnet.Automation.World.MonsterQueries(bot.Reader, bot.Database, bot, new Lazy<D2Dotnet.Automation.World.IHurtCheck>(() => bot)), bot.Heart, bot,
            new Act3QuestsTests.Mover(bot) { Hops = true }, new Diagnostics.TellingReporter(), bot.Clock);
        bot.OnWalkWithoutFighting = () => bot.StandAt(bot.Calls[^1].EndsWith("within 4", StringComparison.Ordinal) ? tree : new Point(79, 79));

        await new SearchForCain(bot.Services(), new QuestProgress(bot.Reader)).RunAsync(Context);

        Assert.Equal(fought, bot.Calls.TakeWhile(c => c != "UseObject InifussTree").Any(c => c.StartsWith("FightNearby", StringComparison.Ordinal)));
        Assert.True(bot.HasItem(ItemId.KeyToTheCairnStones));
    }

    // (Broken off a step from the scroll, and led 50 off by the fight: the game told of no scroll there, and the bot stopped; run4189 22:31:45-22:32:01, 26 December 2026.)
    [Fact]
    public async Task A_quest_s_item_the_fight_led_away_from_is_gone_back_for()
    {
        var (bot, services, _) = World();
        var at = new Point(1000, 1000);
        bot.StandAt(new Point(at.X - 9, at.Y)); // (farther than what is taken before anything is fought)
        bot.DropOnGround(ItemId.ScrollOfInifuss, at);
        var scroll = bot.ReadItems().Single(i => i.Class == ItemId.ScrollOfInifuss);
        // The fight ends 60 off, where the game tells nothing of it; the walk back brings it in sight.
        bot.OnFight = _ =>
        {
            bot.OnFight = null;
            bot.StandAt(new Point(1060, 1000));
            bot.SetItemsTo([]);
        };
        bot.OnWalk = () =>
        {
            bot.StandAt(at);
            bot.SetItemsTo([scroll]);
        };

        Assert.True(await services.PickUpQuestItemAsync(ItemId.ScrollOfInifuss));
        Assert.Contains(bot.Calls, c => c.StartsWith("WalkTo (1000, 1000)", StringComparison.Ordinal));
        // One that is not there where it lay is gone.
        bot.SetItemsTo([]);
        Assert.False(await services.PickUpQuestItemAsync(ItemId.ScrollOfInifuss));
    }

    [Fact]
    public async Task Search_for_Cain_goes_straight_to_the_stones_when_the_quest_log_says_they_were_opened()
    {
        var (bot, services, _) = World();
        CairnWorld(bot, openWithoutKey: true);
        bot.Presets[ObjectId.InifussTree] = new Point(900, 900);
        bot.SetQuest(QuestId.Act1TheSearchForCain, QuestStatus.QuestInitiated | QuestStatus.LeaveTown | QuestStatus.EnterFirstArea);

        await new SearchForCain(services, new QuestProgress(bot.Reader)).RunAsync(Context);

        Assert.DoesNotContain("UseObject InifussTree", bot.Calls);
        Assert.Contains("UseObject CainGibbet", bot.Calls);
    }

    [Fact]
    public async Task Search_for_Cain_tries_the_stones_when_the_tree_gives_nothing_in_the_new_game_either()
    {
        var (bot, services, _) = World();
        CairnWorld(bot);
        bot.Presets[ObjectId.InifussTree] = new Point(900, 900);

        var stop = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await new SearchForCain(services, new QuestProgress(bot.Reader)).RunAsync(Context));

        Assert.Equal("Touched the Cairn Stones, but no portal opened.", stop.Message);
        Assert.Equal(2, bot.Calls.Count(c => c == "UseObject InifussTree"));
        Assert.Equal(5, bot.Calls.Count(c => c.StartsWith("UseObject CairnStone", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Search_for_Cain_once_the_stones_opened_goes_straight_to_them_and_in_Tristram_frees_Cain()
    {
        var (bot, services, _) = World();
        var progress = new QuestProgress(bot.Reader);
        progress.MarkCairnStonesOpened("Ayla", Difficulty.Normal);
        CairnWorld(bot, openWithoutKey: true);

        await new SearchForCain(services, progress).RunAsync(Context);

        Assert.Equal(["KeepQuestItem ScrollOfInifuss", "ReturnThroughPortal Tristram", "TravelTo StonyField"], bot.Calls.Take(3));

        var (inTristram, tristramServices, _) = World(AreaId.Tristram);
        CairnWorld(inTristram);
        await new SearchForCain(tristramServices, progress).RunAsync(Context);
        Assert.Equal(["KeepQuestItem ScrollOfInifuss", "WalkTo (1400, 1400) within 8", "FightNearby 25", "UseObject CainGibbet", "TravelTo RogueEncampment"],
            inTristram.Calls);
    }

    // (Thornwyn left Tristram two seconds after the cage opened, and the camp had no Cain for that game: run3849.)
    [Fact]
    public async Task Cain_has_left_Tristram_before_the_character_does()
    {
        var (bot, services, log) = World(AreaId.Tristram);
        CairnWorld(bot);
        var (moveOn, opened, walksOff) = (bot.OnUse!, DateTimeOffset.MaxValue, 6.0);
        bot.OnUse = used =>
        {
            moveOn(used);
            opened = bot.Clock.Time.GetUtcNow();
            bot.Put("Monsters", new List<Monster> { Boss(MonsterId.DeckardCain, new Point(1402, 1402)) with { Type = default } });
        };
        bot.Clock.OnWait = () =>
        {
            if ((bot.Clock.Time.GetUtcNow() - opened).TotalSeconds >= walksOff)
                bot.Put("Monsters", new List<Monster>());
        };

        await new SearchForCain(services, new QuestProgress(bot.Reader)).RunAsync(Context);

        Assert.Equal("TravelTo RogueEncampment", bot.Calls[^1]);
        Assert.Contains(log.Lines, l => l.StartsWith("Cain left for the camp after 6", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Tools_of_the_Trade_fetches_the_Malus_and_takes_it_to_Charsi()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.Malus] = new Point(1100, 1050);
        bot.Drops[ObjectId.Malus] = ItemId.HoradricMalus;
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        var quest = new ToolsOfTheTrade(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem HoradricMalus", "TravelTo Barracks", "KeepQuestItem HoradricMalus", "WalkTo (1100, 1050) within 8", "FightNearby 25",
            "Proof at the Malus", "UseObject Malus", "PickUpNearby 8", "Proof got the HoradricMalus",
            "TravelTo RogueEncampment", "TalkTo Charsi 5", "Proof talked to Charsi",
        ], bot.Calls);
        Assert.Equal(["Fetching the Horadric Malus from the Barracks.", "Act1ToolsOfTheTrade: the HoradricMalus from the Malus in Barracks.",
            "Act1ToolsOfTheTrade: got the HoradricMalus.", "Taking the Horadric Malus to Charsi.", "Act1ToolsOfTheTrade: to Charsi."], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task Tools_of_the_Trade_with_the_Malus_carried_only_delivers_it_and_stops_when_it_never_drops()
    {
        var (bot, services, _) = World();
        bot.Carry(ItemId.HoradricMalus);
        await new ToolsOfTheTrade(services).RunAsync(Context);
        Assert.Equal(["KeepQuestItem HoradricMalus", "TravelTo RogueEncampment", "TalkTo Charsi 5", "Proof talked to Charsi"], bot.Calls);

        var (empty, emptyServices, _) = World();
        empty.Presets[ObjectId.Malus] = new Point(1100, 1050);
        var stop = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await new ToolsOfTheTrade(emptyServices).RunAsync(Context));
        Assert.IsNotType<NavigationStuckException>(stop);
        Assert.Equal("No HoradricMalus after the Malus.", stop.Message);
        Assert.DoesNotContain("TalkTo Charsi 5", empty.Calls);
    }

    [Fact]
    public async Task Travel_East_picks_Warrivs_way_and_waits_through_the_cinematic()
    {
        var (bot, services, log) = World(AreaId.RogueEncampment);
        bot.OnChoose = (npc, option) => bot.MoveTo(AreaId.LutGholein);
        var east = new TravelEast(services, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein);

        Assert.Equal("To LutGholein with Warriv", east.Title);
        Assert.Equal(QuestId.Act1SistersToTheSlaughter, east.Quest);
        Assert.False(east.WaitsForGuideLevel);
        await east.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo RogueEncampment", "ChooseOption Warriv 1 settle 3", "WaitThroughCinematic LutGholein 300",
            "WaitForArea LutGholein 20", "Proof in LutGholein",
        ], bot.Calls);
        Assert.Equal(["To LutGholein with Warriv."], log.Lines);
    }

    [Fact]
    public async Task Travel_East_goes_through_a_portal_by_the_guide_and_skips_the_arrival()
    {
        var (bot, services, log) = World(AreaId.PandemoniumFortress);
        bot.Put("Monsters", new List<Monster> { new() { Id = new UnitId(9), Class = MonsterId.Tyrael2, Position = new Point(1010, 1000) } });
        bot.Show(new GameObject { Id = new UnitId(77), Class = ObjectId.PermanentTownPortal, Position = new Point(1015, 1005) },
            new GameObject { Id = new UnitId(78), Class = ObjectId.TownPortal, Position = new Point(1012, 1000) });
        bot.OnWalkWithoutFighting = () => bot.MoveTo(AreaId.Harrogath);

        await new TravelEast(services, QuestId.Act4TerrorsEnd, MonsterId.Tyrael2, AreaId.Harrogath).RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo PandemoniumFortress", "WalkWithoutFighting (1015, 1005) within 2", "SkipArrival", "WaitThroughCinematic Harrogath 300",
            "WaitForArea Harrogath 20", "Proof in Harrogath",
        ], bot.Calls);
        Assert.Contains($"Tyrael2's PermanentTownPortal (60) at {new Point(1015, 1005)}: through it to Harrogath.", log.Lines);
    }

    [Fact]
    public async Task Travel_East_is_stuck_when_the_way_cannot_be_picked()
    {
        var (bot, services, _) = World(AreaId.RogueEncampment);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new TravelEast(services, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein).RunAsync(Context));

        Assert.Equal("Could not pick Warriv's way to LutGholein.", stuck.Message);
    }

    [Fact]
    public async Task Travel_East_by_portal_only_asks_no_menu_and_takes_the_quest_up_again_when_none_stands()
    {
        // (Tyrael's menu never offers Harrogath: 40 s of tries every new game, run3781.)
        var (bot, services, log) = World(AreaId.PandemoniumFortress);
        bot.Put("Monsters", new List<Monster> { new() { Id = new UnitId(9), Class = MonsterId.Tyrael2, Position = new Point(1010, 1000) } });

        await Assert.ThrowsAsync<NavigationStuckException>(async () =>
            await new TravelEast(services, QuestId.Act4TerrorsEnd, MonsterId.Tyrael2, AreaId.Harrogath) { OnlyByPortal = true }.RunAsync(Context));

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("ChooseOption", StringComparison.Ordinal));
        Assert.Contains("No portal by Tyrael2 to Harrogath in this game: Act4TerrorsEnd taken up again first.", log.Lines);
        Assert.Contains(QuestId.Act4TerrorsEnd, services.Reopened);
    }

    [GoldenFact]
    public void Travel_East_is_done_once_the_character_has_been_in_the_next_act()
    {
        var (bot, services, _) = World(data: Data);
        var east = new TravelEast(services, QuestId.Act1SistersToTheSlaughter, MonsterId.Warriv, AreaId.LutGholein);

        Assert.False(east.IsDone(Context));
        bot.ActsBeen.Add(ActId.Act2);
        Assert.True(east.IsDone(Context));
    }

    [Fact]
    public async Task Respec_resets_at_Akara_with_Enter_on_the_confirmation_and_is_marked_used()
    {
        var (bot, services, log) = World();
        var progress = new QuestProgress(bot.Reader);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.UpdateQuestLogCompleted);
        bot.SetStats(energy: 60, statPoints: 0);
        bot.OnKey = key => bot.SetStats(energy: 10, statPoints: 140);
        var respec = new RespecActivity(services, progress);

        Assert.Equal("Respec at Akara", respec.Title);
        Assert.False(respec.IsDone(Context));
        await respec.RunAsync(Context);

        Assert.Equal(["TravelTo RogueEncampment", "ChooseOptionByKeys Akara 2 settle 5", "PressKey 13", "CloseDialog", "Proof respec"], bot.Calls);
        Assert.Equal("Respec: 140 stat and  skill points to spend again.", log.Lines[^1]);
        Assert.True(progress.RespecUsed("Ayla", Difficulty.Normal));
        Assert.True(respec.IsDone(Context));
    }

    [Fact]
    public async Task Respec_that_does_not_reset_is_a_failure_and_never_tried_again()
    {
        var (bot, services, _) = World();
        var progress = new QuestProgress(bot.Reader);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.UpdateQuestLogCompleted);
        bot.SetStats(energy: 60, statPoints: 0);
        var respec = new RespecActivity(services, progress);

        await respec.RunAsync(Context);

        Assert.Equal("Failure Akara's respec did not reset the points.", bot.Calls[^1]);
        Assert.True(respec.IsDone(Context));
    }

    [Fact]
    public void Respec_is_done_while_the_build_does_not_ask_for_it()
    {
        var (bot, services, _) = World();
        bot.SetStats(energy: 30, statPoints: 0);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.UpdateQuestLogCompleted);
        Assert.True(new RespecActivity(services, new QuestProgress(bot.Reader)).IsDone(Context));

        bot.SetStats(energy: 60, statPoints: 0);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.None);
        Assert.True(new RespecActivity(services, new QuestProgress(bot.Reader)).IsDone(Context));
    }

    [GoldenFact]
    public async Task Rewards_talk_to_each_giver_in_the_acts_town_and_take_Charsis_imbue_on_the_anvil()
    {
        var (bot, services, log) = World(AreaId.LutGholein, Data);
        bot.SetQuest(QuestId.Act1SistersBurialGrounds, QuestStatus.RewardPending);
        bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act1SistersBurialGrounds, QuestStatus.RewardGranted);
        bot.CarryItem(new Item { Id = new UnitId(500), Class = ItemId.HardLeatherArmor, Quality = ItemQuality.Normal, Location = ItemLocation.Inventory });
        bot.AnvilWorks = true;
        var rewards = new RewardsActivity(services, new Wearable(), ActId.Act1);

        Assert.Equal("Act 1: every reward", rewards.Title);
        Assert.Equal(QuestId.Act1SistersToTheSlaughter, rewards.Quest);
        Assert.False(rewards.IsDone(Context));
        await rewards.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo RogueEncampment", "TalkTo Kashya 5", "ProofQuestLog Act1SistersBurialGrounds reward", "Anvil Act1ToolsOfTheTrade Charsi Charsi's imbue",
            "ProofQuestLog Act1ToolsOfTheTrade reward",
        ], bot.Calls);
        Assert.Equal("Act1's rewards waiting: Act1SistersBurialGrounds, Act1ToolsOfTheTrade.", log.Lines[0]);
        // (What the game shows at once is not waited for: the waits end on it, no fixed time after.)
        Assert.DoesNotContain("RewardsQuest.Talk", bot.Clock.Waits);
        Assert.True(rewards.IsDone(Context));
    }

    [GoldenFact]
    public async Task A_point_given_is_the_reward_collected_whatever_the_quest_log_says()
    {
        var (bot, services, _) = World(data: Data);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.RewardPending);
        bot.OnTalk = _ => bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.SkillPoints, 1)]) });
        var rewards = new RewardsActivity(services, new Wearable(), ActId.Act1);

        await rewards.RunAsync(Context);

        Assert.Equal(["TravelTo RogueEncampment", "TalkTo Akara 5", "ProofQuestLog Act1DenOfEvil reward"], bot.Calls);
        Assert.DoesNotContain("RewardsQuest.Talk", bot.Clock.Waits);
        Assert.True(rewards.IsDone(Context));
    }

    [GoldenFact]
    public async Task A_reward_not_collected_is_a_failure_not_tried_again_and_the_imbue_waits_for_an_item()
    {
        var (bot, services, _) = World(data: Data);
        bot.SetQuest(QuestId.Act1DenOfEvil, QuestStatus.RewardPending);
        bot.SetQuest(QuestId.Act1ToolsOfTheTrade, QuestStatus.RewardPending);
        var failed = new HashSet<QuestId>();
        var rewards = new RewardsActivity(services, new Wearable(), ActId.Act1, failed);

        await rewards.RunAsync(Context);

        Assert.Equal(["TravelTo RogueEncampment", "TalkTo Akara 5", "Failure The Act1DenOfEvil reward could not be collected (RewardPending)."], bot.Calls);
        Assert.Equal([QuestId.Act1DenOfEvil], failed);
        Assert.True(rewards.IsDone(Context));
        Assert.True(new RewardsActivity(services, new Wearable(), ActId.Act1, failed).IsDone(Context));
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
    public async Task A_waypoint_that_the_first_menu_shows_to_be_theirs_is_not_travelled_to()
    {
        var (bot, services, _) = World();
        bot.Waypoints[ActId.Act1] = [AreaId.ColdPlains, AreaId.StonyField, AreaId.DarkWood];
        bot.OnTravel = _ => bot.Have.UnionWith([AreaId.ColdPlains, AreaId.StonyField]);

        await new CollectWaypointsActivity(services, ActId.Act1, new HashSet<AreaId>()).RunAsync(Context);

        Assert.Equal(["TravelTo ColdPlains", "TravelTo DarkWood"], bot.Calls.Where(c => c.StartsWith("TravelTo", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Waypoints_are_travelled_to_and_activated_in_the_acts_order_and_one_that_fails_is_not_tried_again()
    {
        var (bot, services, log) = World();
        bot.Waypoints[ActId.Act1] = [AreaId.ColdPlains, AreaId.StonyField, AreaId.DarkWood];
        bot.Have.Add(AreaId.StonyField);
        bot.FailWaypoint = AreaId.DarkWood;
        var failed = new HashSet<AreaId>();
        var waypoints = new CollectWaypointsActivity(services, ActId.Act1, failed);

        Assert.Equal("Act 1: every waypoint", waypoints.Title);
        Assert.False(waypoints.IsDone(Context));
        await waypoints.RunAsync(Context);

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
        var all = Act1Quests.All(services, new QuestProgress(bot.Reader), new Wearable());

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
        Assert.All(all.Where(q => !q.IsErrand), q => Assert.Equal(q.Quest.ToString(), q.LogName));
    }

    private static GameDatabase Data => GoldenGame.Install!.Data;

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World(AreaId area = AreaId.BloodMoor, D2Dotnet.Data.GameDatabase? data = null)
    {
        var bot = new FakeQuestBot(area);
        if (data is not null)
            bot.Database = data;
        var log = new ListLogger();
        return (bot, bot.Services(log), log);
    }

    // The Cairn Stones by the Stony Field's preset, lit by a touch while the key is carried (or always); the red portal once
    // all are lit, to Tristram; Cain's cage there, the quest moved on by its click; Akara reading the scroll into the key.
    // (In order: a stone lights only when the ones before it in the order are lit, as in the game.)
    private static void CairnWorld(FakeQuestBot bot, bool openWithoutKey = false, ObjectId[]? order = null)
    {
        ObjectId[] stones =
        [
            ObjectId.CairnStoneAlpha, ObjectId.CairnStoneBeta, ObjectId.CairnStoneGamma,
            ObjectId.CairnStoneDelta, ObjectId.CairnStoneLambda,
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
                if ((openWithoutKey || bot.HasItem(ItemId.KeyToTheCairnStones))
                    && (order is null || order.TakeWhile(o => o != used).All(lit.Contains)))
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

}
