using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act5;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
// (The SampleBot's forwarder of the same name was global until stage 69; the alias is what the tests still say.)
using EndOfDifficulty = D2Dotnet.Automation.Quests.Act5.TheEnd;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 58 of the architecture's migration: Act 5's quests in the library (Quests.Act5: Shenk, the cages, Anya, Nihlathak, the
/// Ancients through the AncientsTactic, Baal's waves and Baal through the BaalWavesTactic), the end of a difficulty
/// (TheEnd) and the next one (NextDifficulty), each step the old code's, over a <see cref="FakeGameState"/> the fake bot
/// reads and answers each step in.
/// </summary>
public sealed class Act5QuestsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    private static readonly Point Anya = new(1200, 1000);
    private static readonly Point Altar = new(1200, 1200);
    private static readonly Point Throne = new(1500, 1000);

    // ---- The Siege on Harrogath ----

    [Fact]
    public void The_Siege_on_Harrogath_is_the_clear_area_shape_for_Shenk_with_Larzuk_s_reward()
    {
        var (bot, services, _) = World();
        var quest = new SiegeOnHarrogath(services);

        Assert.Equal(QuestId.Act5SiegeOnHarrogath, quest.Quest);
        Assert.Equal(1, quest.MinimumLevel(Context));
        Assert.Equal([MonsterId.Larzuk], quest.RewardGivers);
        Assert.IsAssignableFrom<D2Dotnet.Automation.Quests.ClearAreaQuest>(quest);
    }

    [GoldenFact]
    public async Task Larzuk_s_sockets_wait_for_a_base_and_go_to_it_alone()
    {
        var bases = new OneBase();
        var bot = new FakeQuestBot(AreaId.Harrogath) { Database = GoldenGame.Install!.Data, SocketBases = bases, AnvilWorks = true };
        bot.SetQuest(QuestId.Act5SiegeOnHarrogath, QuestStatus.RewardPending);
        // Worn and carried without sockets, but no base: handed over once, both were as good as any.
        bot.CarryItem(new Item { Id = new UnitId(70), Class = ItemId.Mask, Quality = ItemQuality.Rare, Location = ItemLocation.Equipped });
        var sword = new Item { Id = new UnitId(71), Class = ItemId.BroadSword, Quality = ItemQuality.Normal, Location = ItemLocation.Inventory };
        bot.CarryItem(sword);
        var rewards = new RewardsActivity(bot.Services(), new Wearable(), ActId.Act5);
        Assert.True(rewards.IsDone(Context));

        bases.Base = sword;
        Assert.False(rewards.IsDone(Context));
        await rewards.RunAsync(Context);
        Assert.Contains("Anvil Act5SiegeOnHarrogath Larzuk Larzuk's sockets", bot.Calls);
        Assert.True(rewards.IsDone(Context));
        Assert.True(bot.AnvilFits!(sword));
        Assert.False(bot.AnvilFits(sword with { Id = new UnitId(72) }));
    }

    // (A Bill for the mercenary's Insight lay in the stash while the reward waited for one carried: run4271 18:42:33, 27 December 2026.)
    [GoldenTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Larzuk_s_base_comes_out_of_the_stash_first_and_the_reward_waits_where_the_bag_has_no_room(bool room)
    {
        var bill = new Item { Id = new UnitId(71), Class = ItemId.Bill, Quality = ItemQuality.Normal, Location = ItemLocation.Stash };
        var asked = new List<string>();
        var bot = new FakeQuestBot(AreaId.Harrogath)
        {
            Database = GoldenGame.Install!.Data, SocketBases = new OneBase { Base = bill }, AnvilWorks = true,
            Bus = RecordingBus.Of(command =>
            {
                asked.Add(command.GetType().Name);
                return (object?)(command is not ParkInStash || room);
            }),
        };
        bot.SetQuest(QuestId.Act5SiegeOnHarrogath, QuestStatus.RewardPending);
        var rewards = new RewardsActivity(bot.Services(), new Wearable(), ActId.Act5);
        await rewards.RunAsync(Context);
        Assert.Equal(room ? ["ParkInStash", "TakeFromStash"] : ["ParkInStash"], asked.Where(a => a.EndsWith("Stash", StringComparison.Ordinal)));
        Assert.Equal(room, bot.Calls.Contains("Anvil Act5SiegeOnHarrogath Larzuk Larzuk's sockets"));
        Assert.True(rewards.IsDone(Context));
    }

    // (The gloves named in Normal were handed to Anya twice in Nightmare: run4116 22:21:40, run4117 22:33:32.)
    [GoldenFact]
    public async Task Anya_s_name_goes_on_an_item_without_one_and_waits_until_there_is_one()
    {
        var bot = new FakeQuestBot(AreaId.Harrogath) { Database = GoldenGame.Install!.Data, AnvilWorks = true };
        bot.SetQuest(QuestId.Act5BetrayalOfHarrogath, QuestStatus.RewardPending);
        var named = new Item
        {
            Id = new UnitId(70), Class = ItemId.LeatherGloves, Quality = ItemQuality.Unique, Location = ItemLocation.Equipped, IsIdentified = true,
            IsPersonalized = true,
        };
        bot.CarryItem(named);
        var rewards = new RewardsActivity(bot.Services(), new Wearable(), ActId.Act5);
        Assert.True(rewards.IsDone(Context));

        var plain = named with { Id = new UnitId(71), Class = ItemId.Mask, IsPersonalized = false };
        bot.CarryItem(plain);
        Assert.False(rewards.IsDone(Context));
        await rewards.RunAsync(Context);
        Assert.Contains("Anvil Act5BetrayalOfHarrogath Drehya Anya's personalizing", bot.Calls);
        Assert.True(bot.AnvilFits!(plain));
        Assert.False(bot.AnvilFits(named));
        Assert.False(bot.AnvilFits(plain with { Location = ItemLocation.Inventory }));
    }

    private sealed class OneBase : ISocketBases
    {
        public Item? Base { get; set; }

        public Item? ForLarzuk() => Base;
    }

    // ---- The Rescue on Mount Arreat ----

    [Fact]
    public async Task The_Rescue_breaks_the_door_of_each_cage_nearest_first_then_tells_Qual_Kehk()
    {
        var (bot, services, log) = World();
        CagesWorld(bot);
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act5RescueOnMountArreat, npc == MonsterId.QualKehk ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new RescueOnMountArreat(services);

        Assert.Equal([MonsterId.QualKehk], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo FrigidHighlands", "GoTo (1100, 1000) within 8", "FightNearby 20", "Fight 71 20", "Proof cage 1 opened",
            "GoTo (1300, 1000) within 8", "FightNearby 20", "Fight 72 20", "Proof cage 2 opened", "TravelTo Harrogath",
            "TalkTo QualKehk 5", "ProofQuestLog Act5RescueOnMountArreat (RewardPending)",
        ], bot.Calls);
        Assert.Equal(
        [
            "Rescue on Mount Arreat: 2 cages in the Frigid Highlands.",
            $"Rescue on Mount Arreat: to the cage at {new Point(1100, 1000)} (1 left after it).",
            $"Rescue on Mount Arreat: to the cage at {new Point(1300, 1000)} (0 left after it).",
            "Rescue on Mount Arreat: 2 cages opened; to Qual-Kehk.",
            "Qual-Kehk gave nothing.",
        ], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    // (The Barbarians in the cage were clicked, 25 times at three cages, though the fight had broken its door: run3883 23:40:59.)
    [Fact]
    public async Task A_cage_whose_door_the_fight_broke_needs_nothing_more()
    {
        var (bot, services, log) = World();
        CagesWorld(bot);
        bot.OnFight = _ => bot.Put("Monsters", new List<Monster>());

        await new RescueOnMountArreat(services).RunAsync(Context);

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("Fight ", StringComparison.Ordinal) || c.StartsWith("UseObject", StringComparison.Ordinal));
        Assert.Contains("Rescue on Mount Arreat: 2 cages opened; to Qual-Kehk.", log.Lines);
    }

    // (The second of three cages in Hell stood at 17 % of its life with no shot at it, and Qual-Kehk was gone to first; run4247 11:35:16, 27 December 2026.)
    [Theory]
    [InlineData(2, 2)] // open at the second go: 3 visits in all
    [InlineData(9, 1)] // never: 3 goes at it, and home
    public async Task A_cage_still_shut_is_gone_back_to_after_the_others(int fightsItTakes, int opened)
    {
        var (bot, services, log) = World();
        CagesWorld(bot);
        // (Each fight breaks one door: as many of them one behind the other at the first cage.)
        bot.Put("Monsters", bot.ReadMonsters().Concat(Enumerable.Range(0, fightsItTakes - 1)
            .Select(i => new Monster { Id = new UnitId(80 + (uint)i), Class = MonsterId.PrisonDoor, Position = new Point(1108, 1000), Stats = Alive })).ToList());

        await new RescueOnMountArreat(services).RunAsync(Context);

        var goes = bot.Calls.Where(c => c.StartsWith("GoTo ", StringComparison.Ordinal)).ToList();
        Assert.Equal(["GoTo (1100, 1000) within 8", "GoTo (1300, 1000) within 8", .. Enumerable.Repeat("GoTo (1100, 1000) within 8", Math.Min(fightsItTakes, 3) - 1)], goes);
        Assert.Contains($"Rescue on Mount Arreat: {opened} cages opened; to Qual-Kehk.", log.Lines);
    }

    [Fact]
    public async Task The_Rescue_stops_at_the_cage_that_met_the_goal()
    {
        var (bot, services, log) = World();
        CagesWorld(bot);
        bot.OnFight = _ => bot.SetQuest(QuestId.Act5RescueOnMountArreat, QuestStatus.RewardPending);

        await new RescueOnMountArreat(services).RunAsync(Context);

        Assert.DoesNotContain("GoTo (1300, 1000) within 8", bot.Calls);
        Assert.Contains("Rescue on Mount Arreat: 1 cages opened; to Qual-Kehk.", log.Lines);
    }

    // ---- The Prison of Ice ----

    [Fact]
    public async Task The_Prison_of_Ice_sees_Anya_gets_Malah_s_potion_thaws_them_and_takes_the_scroll()
    {
        var (bot, services, log) = World();
        PrisonWorld(bot);
        var quest = new PrisonOfIce(services);

        Assert.Equal([MonsterId.Malah, MonsterId.Drehya], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem MalahsPotion", "KeepQuestItem ScrollOfResistance", "TravelTo FrozenRiver", "WalkTo (1200, 1000) within 6",
            "FightNearby 25", "WalkTo (1200, 1000) within 6", "UseObject FrozenAnya", "TravelTo Harrogath", "TalkTo Malah 5", "TravelTo FrozenRiver",
            "WalkTo (1200, 1000) within 6", "FightNearby 25", "WalkTo (1200, 1000) within 6", "UseObject FrozenAnya", "Proof Anya thawed", "TravelTo Harrogath",
            "TalkTo Malah 5", "TalkTo Drehya 5", "ProofQuestLog Act5PrisonOfIce (RewardPending)",
        ], bot.Calls);
        Assert.Equal(
        [
            "Prison of Ice: to Anya in the Frozen River.", $"Prison of Ice: Anya is placed at {Anya}.", "Malah gave MalahsPotion.",
            "Prison of Ice: Anya thawed with Malah's potion.", $"Prison of Ice: Anya is placed at {Anya}.",
            "Malah gave ScrollOfResistance.", "Anya gave Targe.",
        ], log.Lines);
        // (A click Anya answered is waited for no longer: the quest log never moves there, run3975 01:46:18, 24 December 2026.)
        Assert.Empty(bot.Clock.Waits);
        // (Not done while Malah's scroll is carried: the town's routine reads it.)
        Assert.False(quest.IsDone(Context));
        bot.SetItemsTo(bot.ReadItems().Where(i => i.Class != ItemId.ScrollOfResistance).ToList());
        Assert.True(quest.IsDone(Context));
    }

    // (Fought for step by step, and out of the game twice within a quarter of the way: run4520 15:24:55-15:31:35, 30 December 2026.)
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task Anya_is_run_to_past_what_stands_about_by_one_who_walks_where_the_level_is_run_through_or_one_run_is_enough(bool runThrough, bool forGood)
    {
        var (bot, _, _) = World();
        PrisonWorld(bot);
        bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.Life, 100 << 8), new Stat(StatId.MaxLife, 100 << 8)]) });
        var ran = new List<D2Dotnet.Automation.Navigation.WalkTo>();
        bot.Past = new D2Dotnet.Automation.Navigation.RunPast(bot.Heart, RecordingBus.Of(command =>
        {
            if (command is not D2Dotnet.Automation.Navigation.WalkTo walk)
                return;
            ran.Add(walk);
            bot.StandAt(walk.Target);
        }), _ => runThrough, _ => Task.CompletedTask) { ForGood = _ => forGood };

        await new PrisonOfIce(bot.Services()).RunAsync(Context);

        Assert.Equal(runThrough || forGood, ran.Count > 0);
        Assert.All(ran, run => Assert.Equal((Anya, false), (run.Target, run.Fight)));
        Assert.Equal(!runThrough && !forGood, bot.Calls.Contains("FightNearby 25"));
        Assert.Equal(2, bot.Calls.Count(c => c == "UseObject FrozenAnya"));
        Assert.True(bot.QuestState(QuestId.Act5PrisonOfIce).IsGoalMet());
    }

    // (Frozenstein and seven yetis by them, 356 % of a level 76 Sorceress's life foreseen for the fight, and two clicks are all of it: 27 December 2026.)
    [Fact]
    public async Task Anya_is_clicked_with_the_guards_led_off_by_a_character_who_can_teleport()
    {
        var (bot, _, _) = World();
        PrisonWorld(bot);
        var anya = new Point(60, 60); // (on the fake's ground)
        bot.Presets[ObjectId.FrozenAnya] = anya;
        bot.StandAt(new Point(180, 180));
        List<Monster> guards = [.. Enumerable.Range(0, 7).Select(i => Unit(MonsterId.Brute, new Point(anya.X + i % 3, anya.Y + 2 + i / 3), MonsterType.Normal, id: (uint)(500 + i)))];
        bot.Put("Monsters", guards);
        bot.Lead = new LeadOff(new MonsterQueries(bot.Reader, bot.Database, bot, new Lazy<IHurtCheck>(() => bot)), bot.Heart, bot, new Act3QuestsTests.Mover(bot) { Hops = true }, new Diagnostics.TellingReporter(), bot.Clock);
        bot.OnWalkWithoutFighting = () => bot.StandAt(bot.Calls[^1].EndsWith("within 4", StringComparison.Ordinal) ? anya : new Point(anya.X + 19, anya.Y + 19));
        bot.Clock.OnWait = () =>
        {
            var me = bot.Player().Position;
            bot.Put("Monsters", bot.ReadMonsters().Select(m => m.Position.DistanceTo(me) <= 2 ? m
                : m with { Position = new Point(m.Position.X + Math.Sign(me.X - m.Position.X), m.Position.Y + Math.Sign(me.Y - m.Position.Y)) }).ToList());
        };
        await new PrisonOfIce(bot.Services()).RunAsync(Context);

        Assert.Equal(2, bot.Calls.Count(c => c == "UseObject FrozenAnya"));
        Assert.True(bot.Calls.Contains("Proof Anya thawed") && bot.Calls.Contains("Hop"), string.Join("; ", bot.Calls));
        Assert.Contains($"WalkTo ({anya.X}, {anya.Y}) within 60", bot.Calls); // (across the level a trip, past its packs)
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("FightNearby", StringComparison.Ordinal));
    }

    // (Out of the portal beside them with Malah's potion, 13 about them and no landing to lead them to: 73 s of fighting; run4255 13:18:43, 27 December 2026.)
    [Theory]
    [InlineData(ThreatGrade.Danger, false)] // a moment beside them is borne: clicked at once
    [InlineData(ThreatGrade.Deadly, true)] // it is not: fought for
    public async Task Anya_close_by_is_clicked_among_guards_who_cannot_be_led_off_unless_the_moment_is_deadly(ThreatGrade moment, bool fought)
    {
        var (bot, _, _) = World();
        PrisonWorld(bot);
        var anya = new Point(60, 60);
        bot.Presets[ObjectId.FrozenAnya] = anya;
        bot.Carry(ItemId.MalahsPotion);
        bot.StandAt(new Point(68, 60));
        bot.Put("Monsters", (List<Monster>)[.. Enumerable.Range(0, 7).Select(i => Unit(MonsterId.Brute, new Point(anya.X + i % 3, anya.Y + 2 + i / 3), MonsterType.Normal, id: (uint)(500 + i)))]);
        var monsters = new MonsterQueries(bot.Reader, bot.Database, bot, new Lazy<IHurtCheck>(() => bot));
        bot.Lead = new LeadOff(monsters, bot.Heart, bot, new Act3QuestsTests.Mover(bot), new Diagnostics.TellingReporter(), bot.Clock); // (hopped away from by nobody)
        bot.Danger = new Engagement(new Combat.EngagementTests.Says(() => moment), monsters, bot.Field, new Navigation.FakeNavigation());

        await new PrisonOfIce(bot.Services()).RunAsync(Context);

        Assert.Equal(fought, bot.Calls.Contains("FightNearby 25"));
        Assert.Contains("Proof Anya thawed", bot.Calls);
    }

    [Fact]
    public async Task The_Prison_of_Ice_with_the_potion_carried_goes_by_Drehya_s_start_where_the_map_places_Anya()
    {
        var (bot, services, _) = World();
        PrisonWorld(bot);
        bot.Presets.Remove(ObjectId.FrozenAnya);
        bot.Presets[ObjectId.DrehyaWildernessStartPosition] = new Point(1250, 1000);
        bot.Carry(ItemId.MalahsPotion);

        await new PrisonOfIce(services).RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem MalahsPotion", "KeepQuestItem ScrollOfResistance", "TravelTo FrozenRiver", "WalkTo (1250, 1000) within 6",
            "FightNearby 25", "WalkTo (1250, 1000) within 6", "UseObject FrozenAnya", "Proof Anya thawed", "TravelTo Harrogath", "TalkTo Malah 5",
            "TalkTo Drehya 5", "ProofQuestLog Act5PrisonOfIce (RewardPending)",
        ], bot.Calls);
    }

    // (Anya's answer is kept, the way home from them seldom clear of Yetis.)
    [Fact]
    public async Task Once_Anya_has_answered_Malah_is_asked_first_should_the_way_home_have_failed()
    {
        var (bot, services, _) = World();
        PrisonWorld(bot);
        var quest = new PrisonOfIce(services);
        var talk = bot.OnTalk;
        bot.OnTalk = _ =>
        {
            bot.OnTalk = talk;
            throw new LowLifeException("the Yetis");
        };
        await Assert.ThrowsAsync<LowLifeException>(() => quest.RunAsync(Context));
        bot.Calls.Clear();
        await quest.RunAsync(Context);
        Assert.True(bot.Calls.IndexOf("TalkTo Malah 5") is >= 0 and var malah && malah < bot.Calls.IndexOf("TravelTo FrozenRiver"), string.Join("; ", bot.Calls));
        Assert.Equal(1, bot.Calls.Count(c => c == "UseObject FrozenAnya"));
    }

    [Fact]
    public async Task The_Prison_of_Ice_stops_when_Malah_gives_no_potion_or_no_Anya_is_placed()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.FrozenAnya] = Anya;
        Assert.Equal("Malah gave no thawing potion.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new PrisonOfIce(services).RunAsync(Context))).Message);

        var (nowhere, nowhereServices, _) = World();
        Assert.Equal("The Frozen River places no Anya.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new PrisonOfIce(nowhereServices).RunAsync(Context))).Message);
    }

    // ---- The Betrayal of Harrogath ----

    [Fact]
    public async Task The_Betrayal_goes_through_Anya_s_red_portal_kills_Nihlathak_and_tells_Anya()
    {
        var (bot, services, log) = World();
        var talks = 0;
        bot.OnTalk = npc =>
        {
            if (npc != MonsterId.Drehya)
                return;
            if (++talks == 1)
                bot.Show(new GameObject { Id = new UnitId(61), Class = ObjectId.PermanentTownPortal, Position = new Point(1010, 1000) });
            else
                bot.SetQuest(QuestId.Act5BetrayalOfHarrogath, QuestStatus.RewardPending);
        };
        bot.PortalsTo[ObjectId.PermanentTownPortal] = AreaId.NihlathaksTemple;
        bot.Presets[ObjectId.NihlathakWildernessStartPositionName] = new Point(1400, 1000);
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Nihlathak, new Point(1405, 1000), MonsterType.SuperUnique) });
        var quest = new BetrayalOfHarrogath(services);

        Assert.Equal([MonsterId.Drehya], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "ReturnThroughPortal NihlathaksTemple", "ReturnThroughPortal HallsOfAnguish", "TravelTo Harrogath", "TalkTo Drehya 6", "UseObject PermanentTownPortal", "TravelTo HallsOfVaught", "WalkTo (1400, 1000) within 20",
            "FightBoss Nihlathak", "Proof Nihlathak killed", "FightNearby 20", "PickUpNearby 30", "TravelTo Harrogath", "TalkTo Drehya 6",
        ], bot.Calls);
        Assert.Equal(
        [
            "Betrayal of Harrogath: to Nihlathak in the Halls of Vaught.", "Betrayal of Harrogath: through Anya's red portal to Nihlathak's Temple.",
            "Nihlathak killed.", "Looted Nihlathak: nothing lay there.", "Act5BetrayalOfHarrogath: the goal is met.",
        ], log.Lines);
    }

    [Fact]
    public async Task The_Betrayal_from_the_halls_explores_for_Nihlathak_and_says_so_when_the_log_has_not_moved_on()
    {
        var (bot, services, log) = World(AreaId.HallsOfPain);

        await new BetrayalOfHarrogath(services).RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo HallsOfVaught", "ExploreLevel", "FightBoss Nihlathak", "TravelTo Harrogath", "TalkTo Drehya 6",
        ], bot.Calls);
        Assert.Equal("Act5BetrayalOfHarrogath: the quest log has not moved on.", log.Lines[^1]);
    }

    [Fact]
    public async Task With_the_waypoint_of_the_Halls_of_Pain_the_red_portal_is_left_alone()
    {
        var (bot, services, _) = World();
        bot.Have.Add(AreaId.HallsOfPain);
        await new BetrayalOfHarrogath(services).RunAsync(Context);
        Assert.Equal("TravelTo HallsOfVaught", bot.Calls[0]);
        Assert.DoesNotContain("UseObject PermanentTownPortal", bot.Calls);
    }

    [Fact]
    public async Task Anya_is_talked_to_again_on_the_spot_until_the_red_portal_is_there()
    {
        var (bot, services, _) = World();
        var talks = 0;
        bot.OnTalk = _ =>
        {
            if (++talks == 3)
                bot.Show(new GameObject { Id = new UnitId(61), Class = ObjectId.PermanentTownPortal, Position = new Point(1010, 1000) });
        };
        bot.PortalsTo[ObjectId.PermanentTownPortal] = AreaId.NihlathaksTemple;

        await new BetrayalOfHarrogath(services).RunAsync(Context);

        Assert.Equal(["TravelTo Harrogath", "TalkTo Drehya 6", "TalkTo Drehya 6", "TalkTo Drehya 6", "UseObject PermanentTownPortal", "TravelTo HallsOfVaught"],
            bot.Calls.Skip(2).Take(6));
    }

    // (Seven seconds to Anya's portal, their own standing in town; run4667 11:11:47, 2 January 2027.)
    [Fact]
    public async Task Home_from_the_temple_the_character_goes_back_through_their_own_portal()
    {
        var (bot, services, _) = World();
        bot.PortalBackTo = AreaId.NihlathaksTemple;

        await new BetrayalOfHarrogath(services).RunAsync(Context);

        Assert.Equal(["ReturnThroughPortal NihlathaksTemple", "TravelTo HallsOfVaught"], bot.Calls.Take(2));
    }

    // (Harrogath searched for Anya, who was still in the Frozen River: run4520 15:36:25-15:38:25, 30 December 2026.)
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(false, true, true)]
    public void The_Betrayal_waits_until_Anya_is_freed_or_the_waypoint_beyond_is_known(bool freed, bool waypoint, bool ready)
    {
        var (bot, services, _) = World();
        if (freed)
            bot.SetQuest(QuestId.Act5PrisonOfIce, QuestStatus.RewardPending);
        if (waypoint)
            bot.Have.Add(AreaId.HallsOfPain);

        Assert.Equal(ready, new BetrayalOfHarrogath(services).Readiness(Context).IsReady);
    }

    [Fact]
    public async Task The_Betrayal_stops_when_Anya_opens_no_red_portal()
    {
        var (bot, services, _) = World();

        Assert.Equal("Anya opened no red portal to Nihlathak's Temple.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new BetrayalOfHarrogath(services).RunAsync(Context))).Message);
    }

    // (Seven Hell Witches immune to cold in the throne room; run4071 07:47:17, 25 December 2026.)
    [Theory]
    [InlineData(7, 0, true)]
    [InlineData(3, 0, false)]
    [InlineData(7, 5, false)]
    public void Another_game_is_asked_for_other_monsters_in_the_throne_room_a_few_times(int immune, int tried, bool asked) =>
        Assert.Equal(asked, BaalWavesTactic.WantsOtherMonsters(immune, tried));

    // (A wave's last mage, 23 off: run4617 18:26:08, 1 January 2027.)
    [Theory]
    [InlineData(true, 23, 1)]
    [InlineData(true, 12, 8)] // within a cast: the fight's own business for a while
    [InlineData(false, 23, 8)]
    public void One_that_stepped_out_of_reach_is_gone_up_to_soon_by_who_fights_from_afar(bool fromAfar, int off, int seconds) =>
        Assert.Equal(TimeSpan.FromSeconds(seconds), BaalWavesTactic.StandsAtMost(fromAfar, off));

    // (Achmel's four mummies, the mercenary dead: run4617 18:29:43, 1 January 2027.)
    [Theory]
    [InlineData(4, 0, false, true)]
    [InlineData(4, 0, true, false)] // the mercenary's to kill
    [InlineData(4, 1, false, false)] // a mage left to fight
    [InlineData(0, 0, false, false)] // none left: the next wave comes
    public void A_wave_of_which_only_the_immune_are_left_with_no_mercenary_is_given_up(int immune, int others, bool mercenary, bool givenUp) =>
        Assert.Equal(givenUp, BaalWavesTactic.OnlyTheUnhurt([.. Enumerable.Repeat(true, immune), .. Enumerable.Repeat(false, others)], mercenary));

    // (Achmel's mummies raised the cold mages as fast as the hammers felled them, the mercenary dead three times: run4679 13:44:02-13:48:40, 2 January 2027.)
    [Theory]
    [InlineData(6, 1, false, 0, true)] // hardly any other left
    [InlineData(6, 8, false, 5, false)] // the others fought first
    [InlineData(6, 8, false, 21, true)]
    [InlineData(6, 8, false, 0, true, true)] // but not where they are raised again all the while (run4706 18:50:05)
    [InlineData(6, 0, true, 21, false)] // the mercenary's to kill
    [InlineData(6, 0, true, 61, true)] // who does not get them
    [InlineData(6, 8, true, 15, false, true)]
    [InlineData(6, 8, true, 21, false, true)] // the mercenary's, as long as they get on with it
    [InlineData(6, 8, true, 61, true, true)]
    [InlineData(6, 8, true, 5, true, true, 3)] // home with them three times, and next to nothing taken off
    [InlineData(6, 8, true, 5, false, true, 2)]
    [InlineData(0, 2, false, 100, false)]
    public void A_wave_that_no_skill_hurts_is_led_out_of_the_throne_room(int immune, int others, bool mercenary, int seconds, bool led, bool raised = false, int inVain = 0) =>
        Assert.Equal(led, BaalWavesTactic.LedAway(immune, others, mercenary, TimeSpan.FromSeconds(seconds), raised, inVain));

    // (Nine mercenaries of nine lost to Achmel's mummies, from 51 % within two seconds: run4709 19:34:37, 2 January 2027.)
    [Theory]
    [InlineData(50, 6, 6, 5, true)]
    [InlineData(70, 6, 6, 5, false)] // well yet
    [InlineData(40, 6, 0, 5, false)] // the character's own to kill too: not yet
    [InlineData(35, 6, 0, 5, true)]
    [InlineData(35, 0, 0, 5, false)] // nobody about
    [InlineData(40, 6, 6, 0, false)] // no portal to go by
    [InlineData(0, 6, 6, 5, false)] // dead
    [InlineData(null, 6, 6, 5, false)]
    public void The_mercenary_is_taken_home_before_they_die_in_the_throne_room(int? life, int about, int unhurt, int portals, bool home) =>
        Assert.Equal(home, BaalWavesTactic.SavesMercenary(life, about, unhurt, portals));

    // (Two visits of ten and three seconds to seven Serpent Magi by the portal, none killed: run4717 21:02:22-21:02:52, 2 January 2027.)
    [Theory]
    [InlineData(false, 3, 0, false)] // the first time
    [InlineData(true, 3, 0, true)]
    [InlineData(true, 15, 0, false)] // fought on for a while meanwhile
    [InlineData(true, 3, 6, false)] // those only the mercenary hurts
    public void The_mercenary_is_not_taken_home_again_at_once_from_monsters_the_character_kills(bool tookThemHome, int stayed, int unhurt, bool stays) =>
        Assert.Equal(stays, BaalWavesTactic.StaysAllTheSame(tookThemHome, TimeSpan.FromSeconds(stayed), unhurt));

    [Theory]
    [InlineData(null, 600, false)] // the first time
    [InlineData(600, 595, true)]
    [InlineData(560, 600, true)] // healed meanwhile
    [InlineData(600, 560, false)]
    public void A_trip_was_in_vain_when_next_to_nothing_was_taken_off_them(int? before, int left, bool vain) =>
        Assert.Equal(vain, BaalWavesTactic.InVain(before, left));

    [Fact]
    public void A_wave_is_led_down_one_lane_and_passed_by_the_other()
    {
        var throne = new Point(15090, 5011);
        var out1 = BaalWavesTactic.LedTo(throne);
        var back = BaalWavesTactic.BackFrom(throne);

        // A few steps at a time, never out of their sight, and in the end well beyond the 64 within which Baal counts them.
        Assert.All(out1.Zip(out1.Skip(1)), s => Assert.InRange(s.First.DistanceTo(s.Second), 10, 20));
        Assert.True(out1[^1].DistanceTo(throne) > 64 + 45);
        Assert.True(back[0].X - out1[^1].X > 20);
        Assert.Equal(back[0].X, back[1].X);
        Assert.True(back[^1].DistanceTo(throne) < 45);
    }

    // (Run 70 off at once, they stayed at the throne: run4694 16:38:39, 2 January 2027.)
    [Theory]
    [InlineData(new double[0], false)] // none in sight: waited for
    [InlineData(new double[] { 18, 30 }, false)] // the last of them still far behind
    [InlineData(new double[] { 12, 19 }, true)]
    [InlineData(new double[] { 5, 30 }, true)] // the first upon the character
    public void Those_led_are_waited_for_until_all_have_come_up_or_the_first_is_upon_the_character(double[] off, bool goesOn) =>
        Assert.Equal(goesOn, BaalWavesTactic.GoesOn(off));

    // (Lost in the corridor, and the short way back led through them: run4713 20:28:21, 2 January 2027.)
    [Theory]
    [InlineData(70, 0, true)]
    [InlineData(70, 3, false)] // gone back for often enough
    [InlineData(24, 0, true)] // on their way, slowly
    [InlineData(16, 0, false)] // still where they came out
    [InlineData(null, 0, false)]
    public void Those_led_and_lost_on_the_way_are_gone_back_for(int? south, int fetched, bool again)
    {
        var throne = new Point(15090, 5011);
        Assert.Equal(again, BaalWavesTactic.FetchedAgain(throne, south is { } s ? new Point(throne.X, throne.Y + s) : null, fetched));
    }

    // (Twelve seconds of standing at each spot with the mummies staying by the bodies: run4709 19:37:17-19:38:39, 2 January 2027.)
    [Theory]
    [InlineData(true, 3, 3, false)]
    [InlineData(true, 3, 20, false)] // they come, slowly
    [InlineData(true, 9, 9, true)] // none comes nearer
    [InlineData(true, 1, 41, true)]
    [InlineData(false, 0, 0, true)] // out of sight
    public void Those_led_that_do_not_come_are_given_up(bool inSight, int sinceNearer, int waited, bool given) =>
        Assert.Equal(given, BaalWavesTactic.GivenUp(inSight, TimeSpan.FromSeconds(sinceNearer), TimeSpan.FromSeconds(waited)));

    // (A Pit Lord 25 off, outside the room, neither fought nor left alone: run4617 18:17:45, 1 January 2027.)
    [Theory]
    [InlineData(25, true)]
    [InlineData(31, false)]
    public void One_outside_the_throne_room_is_fought_from_as_far_off_as_it_holds_up_the_wait_for_a_wave(int off, bool fought) =>
        Assert.Equal(fought, BaalWavesTactic.StandsBy(new Point(15092, 5041), new Point(15092, 5041 + off)));

    // (A charging Assailant beside a Paladin at the portal left behind them: run4683 14:21:19, 2 January 2027.)
    [Theory]
    [InlineData(false, 14, true)]
    [InlineData(false, 16, false)]
    [InlineData(true, 16, true)]
    public void On_the_way_to_the_throne_one_who_fights_close_by_fights_those_beside_them_alone(bool fromAfar, int off, bool fought) =>
        Assert.Equal(fought, BaalWavesTactic.StandsBeside(fromAfar, new Point(15107, 5184), new Point(15107, 5184 + off)));

    // (Into the middle of the room past the corridor's Blood Lords: run4297 02:10:12-02:10:19, 28 December 2026.)
    [Theory]
    [InlineData(true, 5085, true)] // at the doorway, the room's first 30 off
    [InlineData(true, 5120, false)] // still in the corridor
    [InlineData(false, 5085, false)] // one who fights hand to hand goes in
    public void One_who_fights_from_afar_stops_at_the_doorway_with_the_throne_room_s_monsters_in_sight(bool fromAfar, int y, bool stops) =>
        Assert.Equal(stops, BaalWavesTactic.StopsOnTheWayIn(fromAfar, new Point(15090, y), [new Point(15092, 5055), new Point(15080, 5030)]));

    // (From the corridor into the middle of the room in one hop of 39: run4299 02:39:54, 28 December 2026.)
    [Theory]
    [InlineData(5202, 5081)] // from the level's entrance: the doorway
    [InlineData(5081, 5067)] // from there a step at a time
    [InlineData(5052, 5043)] // to the waiting spot
    public void The_way_into_the_throne_room_goes_to_the_doorway_first_and_then_a_short_step_at_a_time(int from, int to) =>
        Assert.Equal(new Point(15092, to), BaalWavesTactic.NextStepIn(new Point(15090, 5011), new Point(15092, 5043), new Point(15092, from)));

    // (Black Souls and Hell Witches beside a Sorceress of 1,010 life; run4292 to run4295, 28 December 2026.)
    [Theory]
    [InlineData(668, 1010, 0, true)]
    [InlineData(540, 1010, 0, false)]
    [InlineData(668, 1010, 5, false)]
    [InlineData(668, 2000, 0, false)]
    public void Another_game_is_asked_for_when_those_in_the_throne_room_took_most_of_a_life_before(double expected, double life, int tried, bool asked) =>
        Assert.Equal(asked, BaalWavesTactic.TooHard(expected, life, tried));

    // ---- The Rite of Passage and the AncientsTactic ----

    [Fact]
    public async Task The_Rite_of_Passage_touches_the_altar_and_fights_the_Ancients_nearest_first()
    {
        var (bot, services, log) = World();
        AncientsWorld(bot);
        var quest = new RiteOfPassage(services, new AncientsTactic(services));

        Assert.Equal([MonsterId.QualKehk], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo ArreatSummit", "WalkTo (1200, 1200) within 6", "TopUpMana 70", "UseObject AncientsAltar", "Proof the Ancients",
            "FightBoss AncientBarbarian", "CloseDialog", "FightBoss AncientBarbarian2", "CloseDialog", "FightBoss AncientBarbarian3",
            "CloseDialog", "Proof the Ancients beaten",
        ], bot.Calls);
        Assert.Equal(["Rite of Passage: to the Ancients on Arreat Summit.", "Act5RiteOfPassage: the goal is met."], log.Lines);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task The_mercenary_is_fetched_before_the_altar_is_touched()
    {
        var (bot, services, _) = World();
        AncientsWorld(bot);
        bot.BringBack = "their mercenary is dead";

        Assert.Equal("their mercenary is dead; the Ancients are next",
            (await Assert.ThrowsAsync<NeedTownException>(async () => await new RiteOfPassage(services, new AncientsTactic(services)).RunAsync(Context))).Message);
        Assert.DoesNotContain("UseObject AncientsAltar", bot.Calls);
    }

    [Theory]
    [InlineData(AreaId.ArreatSummit, false, 60, true)] // awake, and each of them hurt by the character: leaving brings the dead ones back
    [InlineData(AreaId.ArreatSummit, true, 60, false)] // one that only the mercenary hurts
    [InlineData(AreaId.ArreatSummit, false, 0, false)] // on their pedestals still
    [InlineData(AreaId.HallsOfVaught, false, 60, false)]
    public void The_summit_is_not_left_for_the_mercenary_once_the_Ancients_are_awake(AreaId area, bool immune, int life, bool lost)
    {
        var (bot, _, _) = World(area);
        Assert.Equal(lost, AncientsTactic.FightLostByLeaving(bot.Player(), Ancients().Select(m => m with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * life / 100)]) }), m => immune && m.Class == MonsterId.AncientBarbarian2));
    }

    [Fact]
    public async Task The_Ancients_awake_already_are_fought_without_the_altar()
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.Put("Monsters", Ancients());

        Assert.True(await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player())));

        Assert.DoesNotContain("UseObject AncientsAltar", bot.Calls);
        Assert.Equal(3, bot.Calls.Count(c => c.StartsWith("FightBoss", StringComparison.Ordinal)));
    }

    // (Stone 2 s after they woke, and the try given up 18 s later; run4410 07:37:11-07:37:29, 29 December 2026.)
    [Fact]
    public async Task The_Ancients_turned_to_stone_in_the_midst_of_the_fight_are_woken_again()
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        var (woken, done) = (0, bot.Clock.OnWait);
        bot.OnUse = _ =>
        {
            woken++;
            bot.Put("Monsters", Ancients());
        };
        bot.OnFightBoss = _ => bot.Put("Monsters", woken > 1 ? bot.ReadMonsters() : new List<Monster>());
        bot.Clock.OnWait = () =>
        {
            if (woken > 1)
                done!();
        };

        Assert.True(await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player())));

        Assert.Equal(2, woken);
    }

    // (Run4255 13:30:01 and 13:31:11, 27 December 2026: Korlic Magic Resistant, no skill hurting them, and Extra Strong the second time.)
    [Theory]
    [InlineData(MonsterMod.ExtraStrong, MonsterMod.SpectralHit, Difficulty.Hell, false, 0)] // one hard one over the three: fought
    [InlineData(MonsterMod.ExtraFast, MonsterMod.SpectralHit, Difficulty.Hell, false, 0)]
    [InlineData(MonsterMod.Cursed, MonsterMod.SpectralHit, Difficulty.Hell, false, 1)] // all three strike twice as hard: not
    [InlineData(MonsterMod.ExtraStrong, MonsterMod.ExtraFast, Difficulty.Hell, false, 1)] // two: not
    [InlineData(MonsterMod.ExtraFast, MonsterMod.Cursed, Difficulty.Hell, false, 1)]
    [InlineData(MonsterMod.Cursed, MonsterMod.ExtraStrong, Difficulty.Hell, false, 1)]
    [InlineData(MonsterMod.ExtraFast, MonsterMod.Cursed, Difficulty.Nightmare, false, 0)] // Hell alone gives them two each: elsewhere fought as they are
    [InlineData(MonsterMod.ManaBurn, MonsterMod.SpectralHit, Difficulty.Hell, false, 1)]
    [InlineData(MonsterMod.ExtraStrong, MonsterMod.Cursed, Difficulty.Hell, true, 0)] // begun on already
    public async Task The_Ancients_are_woken_anew_by_a_town_portal_when_they_rolled_what_cannot_be_fought(MonsterMod mod, MonsterMod other, Difficulty on, bool begun, int portals)
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.On = on;
        for (var scroll = 0; scroll < 3; scroll++)
            bot.Carry(ItemId.ScrollOfTownPortal);
        var rolls = 0;
        List<Monster> Roll() => [.. Ancients().Select(m => rolls == 0 && m.Class == MonsterId.AncientBarbarian3 ? m with { Id = new UnitId(93), Mods = [22, (int)mod, (int)other, 22] } : m)];
        if (begun)
            bot.Put("Monsters", (List<Monster>)[.. Roll().Select(m => m with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife / 2)]) })]);
        bot.OnUse = _ => bot.Put("Monsters", Roll());
        bot.OnOpenPortal = () =>
        {
            rolls++;
            bot.Put("Monsters", new List<Monster>());
        };

        await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player()));

        // (At once, no step clear of them first: run4532 18:32:38-18:32:40, 30 December 2026.)
        Assert.Equal(portals, bot.Calls.Count(c => c == "OpenPortalAtOnce"));
        Assert.Equal(begun ? 0 : portals + 1, bot.Calls.Count(c => c == "UseObject AncientsAltar"));
        Assert.Equal(3, bot.Calls.Count(c => c.StartsWith("FightBoss", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_altar_that_woke_none_of_the_Ancients_is_touched_again()
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        var touches = 0;
        bot.OnUse = _ =>
        {
            if (++touches == 2)
                bot.Put("Monsters", Ancients());
        };
        var killed = bot.Clock.OnWait;
        bot.Clock.OnWait = () =>
        {
            if (touches == 2)
                killed?.Invoke();
        };

        await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player()));

        Assert.Equal(2, touches);
        Assert.Equal(3, bot.Calls.Count(c => c.StartsWith("FightBoss", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(2, true)] // on it: the statue would stand round the character
    [InlineData(12, false)]
    public async Task The_character_is_off_the_pedestals_before_the_Ancients_turn_to_stone(int off, bool steps)
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.On = Difficulty.Hell;
        for (var scroll = 0; scroll < 3; scroll++)
            bot.Carry(ItemId.ScrollOfTownPortal);
        var pedestal = new Point(Altar.X, Altar.Y - 40);
        bot.Presets[ObjectId.AncientStatue2] = pedestal;
        var rolls = 0;
        bot.OnUse = _ =>
        {
            bot.Put("Monsters", (List<Monster>)[.. Ancients().Select(m => rolls == 0 ? m with { Mods = [22, (int)MonsterMod.Cursed, 22] } : m)]);
            if (rolls == 0)
                bot.StandAt(new Point(pedestal.X, pedestal.Y + off));
        };
        bot.OnOpenPortal = () =>
        {
            rolls++;
            bot.Put("Monsters", new List<Monster>());
        };

        await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player()));

        var portal = bot.Calls.ToList().IndexOf("OpenPortalAtOnce");
        Assert.True(portal > 0);
        Assert.Equal(steps, bot.Calls[portal - 1].StartsWith("WalkTo", StringComparison.Ordinal));
    }

    // (Dead at the altar with 17 and 32 % at the wakings before: run4532 18:28:39-18:28:48, 30 December 2026.)
    [Theory]
    [InlineData(20, 60, true)] // healed by a potion meanwhile
    [InlineData(20, 0, false)] // none for them: the healer
    [InlineData(80, 0, true)] // well enough as they are
    public async Task The_mercenary_heals_before_the_Ancients_are_woken_anew(int life, int healed, bool woken)
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.On = Difficulty.Hell;
        for (var scroll = 0; scroll < 3; scroll++)
            bot.Carry(ItemId.ScrollOfTownPortal);
        Monster Them(int percent) => Unit(MonsterId.Guard, bot.Player().Position, MonsterType.Normal, id: 77) with { Stats = new StatList([new Stat(StatId.Life, Monster.FullLife * percent / 100)]) };
        var rolls = 0;
        List<Monster> Roll() => [.. Ancients().Select(m => rolls == 0 ? m with { Mods = [22, (int)MonsterMod.Cursed, 22] } : m), Them(life)];
        bot.OnUse = _ => bot.Put("Monsters", Roll());
        bot.OnOpenPortal = () =>
        {
            rolls++;
            bot.Put("Monsters", (List<Monster>)[Them(life)]);
        };
        var done = bot.Clock.OnWait;
        bot.Clock.OnWait = () =>
        {
            if (healed > 0 && !bot.ReadMonsters().Any(m => m.IsEnemy))
                bot.Put("Monsters", (List<Monster>)[Them(life + healed)]);
            done?.Invoke();
        };

        var fight = new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player()));
        if (woken)
            await fight;
        else
            await Assert.ThrowsAsync<NeedTownException>(() => fight);

        Assert.Equal(woken ? 2 : 1, bot.Calls.Count(c => c == "UseObject AncientsAltar"));
    }

    // (Fought under the curse of a roll refused before, 100 % to 13 % in a second; run4535 19:09:21, 30 December 2026.)
    [Theory]
    [InlineData(StateId.AmplifyDamage, false)]
    [InlineData(StateId.Fade, true)]
    public async Task The_Ancients_are_not_woken_anew_while_the_character_is_cursed(StateId state, bool woken)
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.On = Difficulty.Hell;
        for (var scroll = 0; scroll < 3; scroll++)
            bot.Carry(ItemId.ScrollOfTownPortal);
        var rolls = 0;
        bot.OnUse = _ => bot.Put("Monsters", (List<Monster>)[.. Ancients().Select(m => rolls == 0 ? m with { Mods = [22, (int)MonsterMod.Cursed, 22] } : m)]);
        bot.OnOpenPortal = () =>
        {
            rolls++;
            bot.Put("Monsters", new List<Monster>());
            bot.Put("MainPlayer", bot.Player() with { States = [state] });
        };

        var fight = new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player()));
        if (woken)
            await fight;
        else
            await Assert.ThrowsAsync<NeedTownException>(() => fight);

        Assert.Equal(woken ? 2 : 1, bot.Calls.Count(c => c == "UseObject AncientsAltar"));
    }

    [Fact]
    public async Task With_one_town_portal_left_after_a_refused_roll_more_are_fetched_first()
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.On = Difficulty.Hell;
        bot.Carry(ItemId.ScrollOfTownPortal);
        bot.OnUse = _ => bot.Put("Monsters", (List<Monster>)[.. Ancients().Select(m => m with { Mods = [22, (int)MonsterMod.Cursed, 22] })]);
        bot.OnOpenPortal = () => bot.Put("Monsters", new List<Monster>());

        await Assert.ThrowsAsync<NeedTownException>(async () => await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player())));

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("FightBoss", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, Difficulty.Nightmare, 1, true)] // immune by its roll: refused in any difficulty
    [InlineData(true, Difficulty.Hell, AncientsTactic.RollsForImmune + 1, false)]
    [InlineData(false, Difficulty.Hell, AncientsTactic.RollsForHard, true)] // Extra Strong
    [InlineData(false, Difficulty.Hell, AncientsTactic.RollsForHard + 1, false)]
    [InlineData(false, Difficulty.Normal, 1, false)]
    public void An_Ancient_no_skill_hurts_by_its_roll_is_refused_and_a_hard_one_in_Hell_only_so_often(bool immune, Difficulty difficulty, int rolls, bool refused)
    {
        List<Monster> awake = [.. Ancients().Select(m => m with { Mods = [22, (int)MonsterMod.ExtraStrong, 22] })];
        Assert.Equal(refused, AncientsTactic.Refused(awake, _ => immune, _ => 1, difficulty, rolls) is not null);
    }

    // (None allowed, one roll in 200 passed and the scrolls took all the gold; run4263 15:17-15:21, 27 December 2026.)
    [Theory]
    [InlineData(new[] { MonsterMod.ExtraFast }, new MonsterMod[0], true, false)]
    [InlineData(new[] { MonsterMod.ExtraFast }, new[] { MonsterMod.ExtraStrong }, true, true)] // one each on two of them
    [InlineData(new[] { MonsterMod.ExtraStrong, MonsterMod.ExtraFast }, new MonsterMod[0], true, true)] // both on one
    [InlineData(new[] { MonsterMod.Cursed }, new MonsterMod[0], true, true)] // upon all three
    [InlineData(new[] { MonsterMod.ManaBurn }, new MonsterMod[0], true, true)]
    [InlineData(new[] { MonsterMod.AuraEnchanted }, new MonsterMod[0], false, true)] // upon all three as well
    [InlineData(new[] { MonsterMod.Teleport }, new[] { MonsterMod.ExtraStrong }, true, false)] // one that teleports is got away from
    [InlineData(new[] { MonsterMod.Teleport }, new[] { MonsterMod.Teleport }, false, true)] // two are not
    [InlineData(new[] { MonsterMod.ManaBurn }, new MonsterMod[0], false, false)] // a fighter without mana to lose
    public void One_hard_modifier_over_the_three_is_fought_in_Hell_and_two_are_not(MonsterMod[] first, MonsterMod[] second, bool usesMana, bool refused)
    {
        var three = Ancients().ToList();
        List<Monster> awake = [three[0] with { Mods = [.. first.Select(m => (int)m)] }, three[1] with { Mods = [.. second.Select(m => (int)m)] }, three[2] with { Mods = [] }];
        Assert.Equal(refused, AncientsTactic.Refused(awake, _ => false, _ => 1, Difficulty.Hell, 1, usesMana) is not null);
    }

    // (43 rolls of 787 were refused for it with a trapper, whose traps shoot on without mana; 30 December 2026.)
    [Theory]
    [InlineData(new[] { MonsterMod.ManaBurn }, true, false)]
    [InlineData(new[] { MonsterMod.ManaBurn }, false, true)] // a caster is dry within seconds
    [InlineData(new[] { MonsterMod.ManaBurn, MonsterMod.ExtraFast }, true, true)] // one hard one, no more
    public void One_that_burns_mana_is_fought_by_those_whose_traps_or_minions_strike_on(MonsterMod[] mods, bool strikesOn, bool refused)
    {
        var three = Ancients().ToList();
        List<Monster> awake = [three[0] with { Mods = [.. mods.Select(m => (int)m)] }, three[1] with { Mods = [] }, three[2] with { Mods = [] }];
        Assert.Equal(refused, AncientsTactic.Refused(awake, _ => false, _ => 1, Difficulty.Hell, 1, usesMana: true, strikesOn) is not null);
    }

    // (Their states at two rolls refused, run4278 21:01:21 and 21:03:16, 27 December 2026: Blessed Aim, and Holy Freeze with Holy Fire of two of them.)
    [Theory]
    [InlineData(1, StateId.BlessedAim, false)]
    [InlineData(1, StateId.HolyFire, true)]
    [InlineData(2, StateId.BlessedAim, true)] // the other's is not told
    public void An_aura_is_refused_but_for_the_one_that_only_makes_their_blows_land(int auras, StateId state, bool refused)
    {
        List<Monster> awake = [.. Ancients().Select((m, i) => m with { Mods = i < auras ? [(int)MonsterMod.AuraEnchanted] : [], States = i == 2 ? [state] : [] })];
        Assert.Equal(refused, AncientsTactic.Refused(awake, _ => false, _ => 1, Difficulty.Hell, 1) is not null);
    }

    // (Korlic, nearest and hardest, for 30 s and 3 % of the life with Talic beside them; run4257 13:54:54, 27 December 2026.)
    [Fact]
    public async Task The_Ancient_killed_soonest_is_fought_first()
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        AncientsWorld(bot);
        bot.Put("Monsters", Ancients());
        bot.KillTakes = m => m.Class switch { MonsterId.AncientBarbarian => 80, MonsterId.AncientBarbarian2 => 200, _ => 30 };

        Assert.True(await new AncientsTactic(services).FightAsync(RiteOfPassage.TheAncients(bot.Player())));

        Assert.Equal(["FightBoss AncientBarbarian3", "FightBoss AncientBarbarian", "FightBoss AncientBarbarian2"], bot.Calls.Where(c => c.StartsWith("FightBoss", StringComparison.Ordinal)));
    }

    [Theory]
    [InlineData(1.4, 1, 1, false)]
    [InlineData(1.7, 1, 1, false)] // one of them a little longer: fought
    [InlineData(1.7, 1.7, 1, true)] // two: not
    [InlineData(1.7, 1.4, 1, false)]
    [InlineData(2, 1, 1, true)]
    [InlineData(double.PositiveInfinity, 1, 30, true)]
    [InlineData(double.PositiveInfinity, 1, AncientsTactic.RollsForImmune + 1, false)]
    public void An_Ancient_whose_roll_makes_the_kill_much_longer_is_refused(double times, double another, int rolls, bool refused)
    {
        var awake = Ancients().ToList();
        Assert.Equal(refused, AncientsTactic.Refused(awake, _ => false, m => m.Id == awake[^1].Id ? times : m.Id == awake[0].Id ? another : 1, Difficulty.Nightmare, rolls) is not null);
    }

    [Fact]
    public async Task The_Ancients_not_waking_are_given_up_on_after_twenty_seconds_with_none_to_fight()
    {
        var (bot, services, log) = World();
        bot.Presets[ObjectId.AncientsAltar] = Altar;
        var quest = new RiteOfPassage(services, new AncientsTactic(services));

        await quest.RunAsync(Context);

        // The wake: 20 s of a second each (20 waits); the rounds: thirty of half a second (15 s, short of the 20 s idle);
        // then the final pause. A dialog closed before each wait but the last.
        Assert.Equal(51, bot.Clock.Waits.Count);
        Assert.All(bot.Clock.Waits, w => Assert.Equal("RiteOfPassageQuest.Run", w));
        Assert.Equal(50, bot.Calls.Count(c => c == "CloseDialog"));
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("FightBoss", StringComparison.Ordinal));
        Assert.Equal("Proof the Ancients not beaten", bot.Calls[^1]);
        Assert.Equal("Act5RiteOfPassage: the quest log has not moved on.", log.Lines[^1]);
    }

    [Fact]
    public async Task The_Ancients_tactic_stops_on_a_summit_with_no_altar_and_fits_only_Arreat_Summit()
    {
        var (bot, services, _) = World(AreaId.ArreatSummit);
        var tactic = new AncientsTactic(services);

        Assert.Equal("Arreat Summit places no altar.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await tactic.FightAsync(RiteOfPassage.TheAncients(bot.Player())))).Message);
        Assert.Equal(20, tactic.Priority);
        Assert.True(tactic.CanUse(RiteOfPassage.TheAncients(bot.Player())));
        Assert.False(tactic.CanUse(RiteOfPassage.TheAncients(bot.Player() with { Area = AreaId.Harrogath })));
        var context = RiteOfPassage.TheAncients(bot.Player());
        Assert.True(context.IsBoss(Unit(MonsterId.AncientBarbarian2, Altar)));
        Assert.False(context.IsBoss(Unit(MonsterId.BaalCrab, Altar)));
    }

    // ---- The Eve of Destruction and the BaalWavesTactic ----

    // (Lister's eight fought 27 from the throne, cursed: none killed; 58 from it: all of them; run4413 09:01-09:05, 29 December 2026.)
    [Theory]
    [InlineData(27, false, true, null, true)]
    [InlineData(27, false, false, 13, true)]
    [InlineData(27, false, false, null, false)]
    [InlineData(27, false, true, 22, false)]
    [InlineData(58, false, true, 40, false)]
    [InlineData(32, true, true, null, false)]
    [InlineData(32, true, false, 13, true)]
    public void A_wave_is_drawn_out_of_Baals_curse_unless_it_is_on_the_character_already(int south, bool fromAfar, bool called, int? wave, bool back)
    {
        var throne = new Point(15090, 5011);
        Assert.Equal(back, BaalWavesTactic.FallsBack(throne, new Point(throne.X, throne.Y + south), fromAfar, called, wave is { } off ? [new Point(throne.X, throne.Y + off)] : []));
    }

    // (Three curses and four blasts on Achmel's mummies as they came out among the dead, run4618 19:19:04; the dead left behind, run4624 20:43:14, 1 January 2027.)
    [Theory]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void The_dead_among_a_wave_are_blown_up_before_it_is_drawn_away(bool ready, bool back)
    {
        var throne = new Point(15090, 5011);
        Assert.Equal(back, BaalWavesTactic.FallsBack(throne, new Point(throne.X, throne.Y + 32), true, false, [new Point(throne.X, throne.Y + 13)], ready));
    }

    // (The mercenary held Lister's eight at the throne while the character waited down the aisle; run4553 00:13:04, 31 December 2026.)
    [Theory]
    [InlineData(12, 14, true)]
    [InlineData(null, 14, false)] // nobody up there: they come
    [InlineData(48, 14, false)] // the mercenary came along
    [InlineData(12, 40, false)] // some of them on their way down
    public void A_wave_the_character_s_own_hold_at_the_throne_is_not_waited_for(int? ours, int wave, bool held)
    {
        var throne = new Point(15090, 5011);
        Point South(int off) => new(throne.X, throne.Y + off);
        Assert.Equal(held, BaalWavesTactic.IsHeldThere(South(50), ours is { } off ? [South(off)] : [], [South(14), South(wave)]));
    }

    [Fact]
    public async Task The_Eve_of_Destruction_waits_beside_the_throne_through_the_waves_then_takes_the_portal_and_kills_Baal()
    {
        var (bot, services, log) = World();
        ThroneWorld(bot, leader: true);
        var quest = new EveOfDestruction(services, new BaalWavesTactic(services));

        Assert.Empty(quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "ReturnThroughPortal WorldstoneChamber", "TravelTo ThroneOfDestruction", "OpenPortalHere", "WalkTo (1502, 1070) within 3", "FightNearbyWorth 40",
            "WalkTo (1500, 1000) within 15", "Proof the waves beaten", "PickUpNearby 40", "UseObject BaalsPortal", "WaitForArea WorldstoneChamber 20", "ExploreLevel",
            "FightBoss Baal", "Proof Baal killed", "WalkTo (1100, 1000) within 6", "FightNearby 20", "PickUpNearby 30",
        ], bot.Calls);
        Assert.Equal(
        [
            "Eve of Destruction: to Baal's throne.", $"Eve of Destruction: Baal's throne at {Throne}.",
            $"Eve of Destruction: no monster about and Baal not in sight; up to their throne at {Throne}.",
            "Baal killed.", "Looted Baal: nothing lay there.",
            "Eve of Destruction: Baal is dead; waiting in the chamber while the worldstone breaks, for the quest to be counted.",
            "Act5EveOfDestruction: the goal is met.",
        ], log.Lines);
        // (What the game shows at once is not waited for: the waits end on it, no fixed time after.)
        Assert.Equal(["Eve.WorldstoneBreaks"], bot.Clock.Waits);
    }

    [Fact]
    public async Task The_Eve_of_Destruction_in_the_Worldstone_Chamber_goes_straight_for_Baal()
    {
        var (bot, services, log) = World(AreaId.WorldstoneChamber);
        bot.OnExplore = () =>
        {
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.BaalCrab, new Point(1100, 1000)) });
            bot.SetQuest(QuestId.Act5EveOfDestruction, QuestStatus.UpdateQuestLogCompleted);
        };

        await new EveOfDestruction(services, new BaalWavesTactic(services)).RunAsync(Context);

        Assert.Equal(["ExploreLevel", "FightBoss Baal", "Proof Baal killed", "WalkTo (1100, 1000) within 6", "FightNearby 20", "PickUpNearby 30"], bot.Calls);
        Assert.Equal("Baal killed.", log.Lines[0]);
    }

    // (The portal in the chamber refused and the keep walked again, run3885 00:22:51.)
    [Fact]
    public async Task Back_from_town_the_portal_left_beside_Baal_is_taken_not_the_way_through_the_keep()
    {
        var (bot, services, _) = World();
        bot.PortalBackTo = AreaId.WorldstoneChamber;
        bot.OnExplore = () =>
        {
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.BaalCrab, new Point(1100, 1000)) });
            bot.SetQuest(QuestId.Act5EveOfDestruction, QuestStatus.UpdateQuestLogCompleted);
        };

        await new EveOfDestruction(services, new BaalWavesTactic(services)).RunAsync(Context);

        Assert.Equal(["ReturnThroughPortal WorldstoneChamber", "ExploreLevel", "FightBoss Baal"], bot.Calls.Take(3));
    }

    [Fact]
    public async Task Baal_dead_and_the_quest_not_counted_in_the_Worldstone_Chamber_the_character_goes_home_where_it_is()
    {
        var (bot, services, log) = World(AreaId.WorldstoneChamber);
        bot.OnExplore = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.BaalCrab, new Point(1100, 1000)) });

        await Assert.ThrowsAnyAsync<Exception>(() => new EveOfDestruction(services, new BaalWavesTactic(services)).RunAsync(Context));

        Assert.Contains("Eve of Destruction: Baal is dead and the quest log has not moved on: home, to hear of it from Malah.", log.Lines);
    }

    [Fact]
    public async Task The_waves_stay_begun_for_the_same_tactic_after_a_trip_to_town_but_not_for_a_new_one()
    {
        var (bot, services, log) = World();
        var tactic = new BaalWavesTactic(services);
        ThroneWorld(bot, leader: true);
        await tactic.FightAsync(EveOfDestruction.Baal(bot.Player()));

        // Back from town: no leader in sight, and still begun (the throne room not cleared first; from their spot beside it,
        // within 30 of the throne, the portal is seen open).
        log.Lines.Clear();
        bot.MoveTo(AreaId.ThroneOfDestruction);
        ThroneWorld(bot, leader: false);
        await tactic.FightAsync(EveOfDestruction.Baal(bot.Player()));
        Assert.DoesNotContain("Eve of Destruction: no wave yet; clearing the throne room.", log.Lines);
        Assert.Contains("Baal killed.", log.Lines);

        // A new game: forgotten.
        Assert.NotNull(services.BaalWaves.BegunAt);
        services.BaalWaves.ForgetGame();
        Assert.Null(services.BaalWaves.BegunAt);

        // A new tactic: not begun, so never up to the throne; Baal gone from it in sight of their spot beside it is a game
        // whose waves are beaten, their portal open. (From 26 east of it, out of 30, the throne room was cleared first.)
        var (fresh, freshServices, freshLog) = World(AreaId.ThroneOfDestruction);
        ThroneWorld(fresh, leader: false);
        await new BaalWavesTactic(freshServices).FightAsync(EveOfDestruction.Baal(fresh.Player()));
        Assert.DoesNotContain(freshLog.Lines, l => l.Contains("up to their throne", StringComparison.Ordinal));
        Assert.Contains("Baal killed.", freshLog.Lines);
    }

    // (Dead in the third wave, and the fifth fought without them: driven out of the game at 12% life; run4011 16:02:47-16:05:21.)
    [Fact]
    public async Task Between_two_waves_the_character_goes_to_town_for_their_dead_mercenary_and_once_only()
    {
        var (bot, services, _) = World(AreaId.ThroneOfDestruction);
        ThroneWorld(bot, leader: true, baalLeaves: false);
        bot.BringBack = "their mercenary is dead";
        // The wave's leader dead, Baal still on their throne.
        bot.OnFightWorth = _ => bot.Put("Monsters", new List<Monster>());
        var tactic = new BaalWavesTactic(services);

        var trip = await Assert.ThrowsAsync<NeedTownException>(() => tactic.FightAsync(EveOfDestruction.Baal(bot.Player())));
        Assert.Contains("Baal's next wave", trip.Message, StringComparison.Ordinal);

        // Back, and no other wave out yet: not to town again.
        bot.MoveTo(AreaId.ThroneOfDestruction);
        ThroneWorld(bot, leader: false, baalLeaves: true);
        await tactic.FightAsync(EveOfDestruction.Baal(bot.Player()));
        Assert.Contains("FightBoss Baal", bot.Calls);
    }

    [Fact]
    public async Task Baal_s_portal_not_opening_in_twelve_minutes_stops_the_quest()
    {
        var (bot, services, _) = World(AreaId.ThroneOfDestruction);
        ThroneWorld(bot, leader: false, baalLeaves: false);

        Assert.Equal("Baal's portal did not open.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new BaalWavesTactic(services).FightAsync(EveOfDestruction.Baal(bot.Player())))).Message);
        Assert.DoesNotContain("UseObject BaalsPortal", bot.Calls);
    }

    // (The first wave died in a Blizzard laid ahead, its leader never seen, and the throne room was walked into as before any: run4285 23:46:31-23:46:43.)
    [Theory]
    [InlineData("baal spawn monsters", true)]
    [InlineData("blizzard4", false)]
    public async Task What_Baal_throws_for_a_wave_tells_that_the_waves_have_begun(string thrown, bool begun)
    {
        var (bot, services, _) = World(AreaId.ThroneOfDestruction);
        ThroneWorld(bot, leader: false, baalLeaves: false);
        bot.Put("Missiles", new List<Missile> { new() { Id = new UnitId(77), Class = 550, Name = thrown, Position = Throne } });

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new BaalWavesTactic(services).FightAsync(EveOfDestruction.Baal(bot.Player())));

        Assert.Equal(begun, services.BaalWaves.BegunAt is not null);
    }

    [Fact]
    public async Task A_walk_to_their_waiting_spot_that_ends_short_is_told_and_not_started_again_from_there()
    {
        var (bot, services, log) = World(AreaId.ThroneOfDestruction);
        ThroneWorld(bot, leader: false, baalLeaves: false);
        bot.WalksGoNowhere = true;

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new BaalWavesTactic(services).FightAsync(EveOfDestruction.Baal(bot.Player())));

        // (Every 200 ms loop of twelve minutes walked to it again before.)
        Assert.Single(bot.Calls, c => c == "WalkTo (1502, 1070) within 3");
        Assert.Single(log.Lines, l => l.StartsWith("Eve of Destruction: the walk to their waiting spot", StringComparison.Ordinal) && l.Contains("not walked again from here", StringComparison.Ordinal));
    }

    // (The leaders came out 10 to 16 south of the throne, up to 3 to either side.)
    [Fact]
    public void Hammers_thrown_ahead_fly_over_where_a_wave_comes_out()
    {
        var throne = new Point(15090, 5011);
        var from = BaalWavesTactic.HammersFrom(throne);
        Assert.All(HammerPositioning.FirstTurn, way => Assert.InRange(from.Y + way.Y - throne.Y, 10, 16));
        Assert.All(HammerPositioning.FirstTurn, way => Assert.InRange(from.X + way.X - throne.X, -3, 3));
    }

    // (Nine off as the second wave's cold mages came out, 10 to 16 south of the throne: run4281 22:36:16, 27 December 2026.)
    [Theory]
    [InlineData(true, 16)]
    [InlineData(false, 11)]
    public void One_who_fights_from_afar_waits_a_cast_off_from_where_the_waves_come_out(bool fromAfar, int least)
    {
        var throne = new Point(15090, 5011);
        var (spot, within) = BaalWavesTactic.WaitsAt(throne, fromAfar);
        Assert.True(spot.DistanceTo(BaalWavesTactic.ComeOut(throne)) >= least);
        if (!fromAfar)
            return;
        // Out of reach of the middle by a step, the area skill is laid as near it as it reaches.
        var stood = new Point(spot.X, spot.Y + within);
        Assert.InRange(stood.DistanceTo(BaalWavesTactic.LaidAt(throne, stood)), 0, RangedPositioning.CastRange);
        Assert.InRange(BaalWavesTactic.LaidAt(throne, stood).DistanceTo(BaalWavesTactic.ComeOut(throne)), 0, 5);
    }

    [Fact]
    public void The_waves_tactic_fits_the_throne_and_the_chamber()
    {
        var (bot, services, _) = World(AreaId.ThroneOfDestruction);
        var tactic = new BaalWavesTactic(services);

        Assert.Equal(20, tactic.Priority);
        Assert.True(tactic.CanUse(EveOfDestruction.Baal(bot.Player())));
        Assert.True(tactic.CanUse(EveOfDestruction.Baal(bot.Player() with { Area = AreaId.WorldstoneChamber })));
        Assert.False(tactic.CanUse(EveOfDestruction.Baal(bot.Player() with { Area = AreaId.ArreatSummit })));
        Assert.True(EveOfDestruction.Baal(bot.Player()).IsBoss(Unit(MonsterId.BaalCrab, Throne)));
        Assert.False(EveOfDestruction.Baal(bot.Player()).IsBoss(Unit(MonsterId.BaalThrone, Throne)));
    }

    // ---- The end and the next difficulty ----

    [Fact]
    public async Task The_end_talks_to_Tyrael_and_takes_their_red_portal_to_the_character_selection()
    {
        var (bot, services, log) = EndWorld();

        Assert.True(await new EndOfDifficulty(services).EnterAsync());

        Assert.Equal(["Proof Tyrael", "TalkTo Tyrael3 6", "Proof the red portal", "UseObjectUnit LastPortal 91", "SkipEndCinematic 6"], bot.Calls);
        Assert.Equal(
        [
            "The end: talking to Tyrael.", $"The end: into the red portal (LastPortal) at {new Point(1100, 1000)}.",
            "The end: at the character selection.",
        ], log.Lines);
    }

    [Fact]
    public async Task The_end_is_not_entered_outside_the_chamber_or_with_no_red_portal()
    {
        var (bot, services, log) = World();
        Assert.False(await new EndOfDifficulty(services).EnterAsync());
        Assert.Equal("The end: not in the Worldstone Chamber, so no Tyrael and no red portal here.", log.Lines[0]);

        var (chamber, chamberServices, chamberLog) = World(AreaId.WorldstoneChamber);
        chamber.Show(new GameObject { Id = new UnitId(92), Class = ObjectId.BaalsPortal, Position = Throne });
        Assert.False(await new EndOfDifficulty(chamberServices).EnterAsync());
        Assert.Equal(["The end: no Tyrael in sight.", "The end: no red portal in sight (objects: BaalsPortal)."], chamberLog.Lines);
    }

    [Fact]
    public async Task The_next_difficulty_starts_from_the_character_selection_after_the_end()
    {
        var (bot, services, log) = EndWorld();
        var next = new NextDifficulty(services, []);

        Assert.Equal("On to Nightmare", next.Title);
        Assert.False(next.IsDone(Context));
        Assert.True(await next.AdvanceAsync());

        Assert.Equal(Difficulty.Nightmare, bot.On);
        Assert.Equal(["StartFromCharacterSelection Nightmare", "Proof Nightmare begun"], bot.Calls.TakeLast(2));
        Assert.Equal("Normal is done: on to Nightmare.", log.Lines[0]);
    }

    [Fact]
    public async Task The_next_difficulty_by_a_new_game_when_the_end_was_not_entered()
    {
        var (bot, services, _) = World();
        bot.On = Difficulty.Nightmare;

        await new NextDifficulty(services, []).RunAsync(Context);

        Assert.Equal(["NewGameOn Hell", "Proof Hell begun"], bot.Calls);
        Assert.Equal(Difficulty.Hell, bot.On);
    }

    [Fact]
    public async Task Nothing_is_beyond_Hell()
    {
        var (bot, services, log) = World();
        bot.On = Difficulty.Hell;
        var next = new NextDifficulty(services, []);

        Assert.False(await next.AdvanceAsync());
        Assert.True(next.IsDone(Context));
        Assert.Equal("Hell is done", next.Title);
        Assert.Empty(bot.Calls);
        Assert.Equal(["Hell is done: there is no difficulty beyond it."], log.Lines);
    }

    [Fact]
    public async Task A_game_not_started_on_the_next_difficulty_stops_the_bot()
    {
        var (bot, services, _) = World();
        bot.OnStart = _ => false;

        Assert.Equal("Could not start a game on Nightmare: in a game on Normal.",
            (await Assert.ThrowsAsync<AutomationStoppedException>(async () => await new NextDifficulty(services, []).AdvanceAsync())).Message);
    }

    [Fact]
    public void The_next_difficulty_is_ready_only_once_every_quest_is_done()
    {
        var (bot, services, _) = World();
        var rescue = new RescueOnMountArreat(services);
        var next = new NextDifficulty(services, [rescue]);

        var readiness = next.Readiness(Context);
        Assert.Equal(ReadinessKind.NotYet, readiness.Kind);
        Assert.Contains(rescue.Title, readiness.Reason, StringComparison.Ordinal);

        bot.SetQuest(QuestId.Act5RescueOnMountArreat, QuestStatus.RewardGranted);
        Assert.True(next.Readiness(Context).IsReady);
        Assert.Equal(nameof(NextDifficulty), next.LogName);
        Assert.Empty(next.RewardGivers);
    }

    // ---- The act's list ----

    [Fact]
    public void Act5Quests_lists_the_act_in_the_bot_s_order()
    {
        var (bot, services, _) = World();
        var all = Act5Quests.All(services, new Wearable());

        Assert.Equal(
        [
            typeof(SiegeOnHarrogath), typeof(RewardsActivity), typeof(RescueOnMountArreat), typeof(PrisonOfIce), typeof(BetrayalOfHarrogath),
            typeof(RiteOfPassage), typeof(CollectWaypointsActivity), typeof(EveOfDestruction),
        ], all.Select(q => q.GetType()));
        Assert.Equal(QuestId.Act5EveOfDestruction, all[^1].Quest);
        Assert.All(all.Where(q => !q.IsErrand), q => Assert.Equal(q.Quest.ToString(), q.LogName));
    }

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World(AreaId area = AreaId.Harrogath)
    {
        var bot = new FakeQuestBot(area) { Act = ActId.Act5 };
        var log = new ListLogger();
        return (bot, bot.Services(log), log);
    }

    private static readonly StatList Alive = new([new Stat(StatId.Life, Monster.FullLife)]);

    // Two cages placed in the Frigid Highlands, the door of each standing.
    private static void CagesWorld(FakeQuestBot bot)
    {
        bot.Placements[(AreaId.FrigidHighlands, ObjectId.CagedWussie)] = [new Point(1300, 1000), new Point(1100, 1000)];
        bot.Put("Monsters", new List<Monster>
        {
            new() { Id = new UnitId(71), Class = MonsterId.PrisonDoor, Position = new Point(1106, 1000), Stats = Alive },
            new() { Id = new UnitId(72), Class = MonsterId.PrisonDoor, Position = new Point(1307, 1000), Stats = Alive },
        });
    }

    // Anya placed in the Frozen River; Malah gives the potion before and the scroll after; the potion thaws them.
    private static void PrisonWorld(FakeQuestBot bot)
    {
        bot.Presets[ObjectId.FrozenAnya] = Anya;
        bot.OnTalk = npc =>
        {
            if (npc == MonsterId.Drehya)
                bot.SetItemsTo([.. bot.ReadItems(), new Item { Id = new UnitId(990), Class = ItemId.Targe, Quality = ItemQuality.Rare, Location = ItemLocation.Inventory }]);
            if (npc != MonsterId.Malah)
                return;
            if (bot.QuestState(QuestId.Act5PrisonOfIce).IsGoalMet())
                bot.Carry(ItemId.ScrollOfResistance);
            else if (!bot.HasItem(ItemId.MalahsPotion))
                bot.Carry(ItemId.MalahsPotion);
        };
        bot.OnUse = used =>
        {
            if (used != ObjectId.FrozenAnya || !bot.HasItem(ItemId.MalahsPotion))
                return;
            bot.SetItemsTo(bot.ReadItems().Where(i => i.Class != ItemId.MalahsPotion).ToList());
            bot.SetQuest(QuestId.Act5PrisonOfIce, QuestStatus.RewardPending);
        };
    }

    private static List<Monster> Ancients() =>
    [
        Unit(MonsterId.AncientBarbarian3, new Point(Altar.X + 30, Altar.Y), MonsterType.SuperUnique, id: 83),
        Unit(MonsterId.AncientBarbarian, new Point(Altar.X + 10, Altar.Y), MonsterType.SuperUnique, id: 81),
        Unit(MonsterId.AncientBarbarian2, new Point(Altar.X + 20, Altar.Y), MonsterType.SuperUnique, id: 82),
    ];

    // The altar on the summit wakes the three; the quest log moves on once none is left alive.
    private static void AncientsWorld(FakeQuestBot bot)
    {
        bot.Presets[ObjectId.AncientsAltar] = Altar;
        bot.OnUse = used =>
        {
            if (used == ObjectId.AncientsAltar)
                bot.Put("Monsters", Ancients());
        };
        bot.Clock.OnWait = () =>
        {
            if (bot.Player().Area == AreaId.ArreatSummit && !bot.ReadMonsters().Any(m => RiteOfPassage.Ancients.Contains(m.Class)))
                bot.SetQuest(QuestId.Act5RiteOfPassage, QuestStatus.RewardPending);
        };
    }

    // Baal on their throne with their portal there (shut until they leave); with a leader, a wave's super unique beside the
    // spot the character waits at. Their first fight there kills the wave and (unless not) sends Baal through their portal; the portal
    // takes them to the chamber, where Baal is found and killed, which moves the quest log on.
    private static void ThroneWorld(FakeQuestBot bot, bool leader, bool baalLeaves = true)
    {
        bot.StandAt(FakeQuestBot.Start);
        // (Baal on their throne is only in the game's whole monster table: the monster read leaves them out, as they give no
        // experience.)
        bot.Put("MonsterUnits", new List<(int Class, uint Mode, Point Position)> { ((int)MonsterId.BaalThrone, 1, Throne) });
        var monsters = new List<Monster>();
        if (leader)
            monsters.Add(Unit(MonsterId.BaalSubjectMummy, new Point(Throne.X + 30, Throne.Y + 15), MonsterType.SuperUnique, id: 96));
        bot.Put("Monsters", monsters);
        bot.Put("Objects", new List<GameObject> { new() { Id = new UnitId(94), Class = ObjectId.BaalsPortal, Position = new Point(Throne.X, Throne.Y - 10) } });
        bot.PortalsTo[ObjectId.BaalsPortal] = AreaId.WorldstoneChamber;
        bot.OnFightWorth = _ =>
        {
            if (baalLeaves)
            {
                bot.Put("Monsters", new List<Monster>());
                bot.Put("MonsterUnits", new List<(int Class, uint Mode, Point Position)>());
            }
        };
        bot.OnExplore = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.BaalCrab, new Point(1100, 1000), id: 97) });
        bot.Clock.OnWait = () =>
        {
            if (bot.Player().Area == AreaId.WorldstoneChamber && !bot.ReadMonsters().Any())
                bot.SetQuest(QuestId.Act5EveOfDestruction, QuestStatus.RewardGranted);
        };
    }

    // In the Worldstone Chamber with Tyrael and their red portal; the portal leaves them at the character selection.
    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) EndWorld()
    {
        var world = World(AreaId.WorldstoneChamber);
        world.Bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Tyrael3, new Point(1050, 1000)) });
        world.Bot.Show(new GameObject { Id = new UnitId(91), Class = ObjectId.LastPortal, Position = new Point(1100, 1000) });
        world.Bot.AtCharacterSelection = true;
        return world;
    }

    private static Monster Unit(MonsterId kind, Point at, MonsterType type = MonsterType.Unique, uint id = 9) => new()
    {
        Id = new UnitId(id),
        Class = kind,
        Position = at,
        Type = type,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };
}
