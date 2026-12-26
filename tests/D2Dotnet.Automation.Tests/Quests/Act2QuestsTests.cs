using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act2;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 55 of the architecture's migration: Act 2's quests in the library (Quests.Act2: Radament, the Horadric Cube, the Staff of
/// Kings, the Tainted Sun, the Horadric Staff, the Summoner and the Arcane Sanctuary's way to the canyon, the Seven Tombs
/// with the staff placed and the way down to Duriel), each step the old quest's, over a <see cref="FakeGameState"/> the
/// fake bot reads and answers each step in.
/// </summary>
public sealed class Act2QuestsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    [Fact]
    public async Task Radament_is_found_where_the_sewers_place_them_and_Atma_told()
    {
        var (bot, services, log) = World(AreaId.LutGholein);
        bot.MonsterPresets[MonsterId.Radament] = new Point(1300, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Radament, new Point(1305, 1200)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act2RadamentsLair, npc == MonsterId.Atma ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new RadamentsLair(services);

        Assert.Equal(1, quest.MinimumLevel(Context));
        Assert.Equal([MonsterId.Atma], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo SewersLevel3Act2", "GoTo (1300, 1200) within 20", "ExploreLevel", "FightBoss Radament", "Proof Radament killed",
            "FightNearby 20", "PickUpNearby 30", "TravelTo LutGholein",
            "TalkTo Atma 6", "Proof talked to Atma", "Proof Act2RadamentsLair goal met",
        ], bot.Calls);
        Assert.Equal("Act2RadamentsLair: to SewersLevel3Act2 for Radament.", log.Lines[0]);
        Assert.False(quest.IsDone(Context)); // (the character left without the book: killed once more for it)

        // The second one brings it; read, while the quest log says nothing yet of the reward granted.
        bot.Carry(ItemId.BookOfSkill);
        await quest.RunAsync(Context);
        bot.Put("Inventory", new Inventory());
        Assert.True(quest.IsDone(Context));
    }

    // (Brakka read the book and left the game in the same second: the log never said granted, and the bot started again killed Radament once more
    // for it; run4148 05:29:58, 26 December 2026.)
    [Fact]
    public async Task A_bot_started_again_knows_that_the_Book_of_Skill_was_had()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        bot.Kept = new Memory();
        services = bot.Services();
        bot.MonsterPresets[MonsterId.Radament] = new Point(1300, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Radament, new Point(1305, 1200)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act2RadamentsLair, npc == MonsterId.Atma ? QuestStatus.RewardPending : QuestStatus.None);
        bot.Carry(ItemId.BookOfSkill);
        await new RadamentsLair(services).RunAsync(Context);
        bot.Put("Inventory", new Inventory());

        Assert.True(new RadamentsLair(services).IsDone(Context));
        bot.Kept = null;
        Assert.False(new RadamentsLair(bot.Services()).IsDone(Context));
    }

    private sealed class Memory : D2Dotnet.Automation.Persistence.IPersistentStore
    {
        private readonly Dictionary<string, object?> _values = [];

        public T? Get<T>(D2Dotnet.Automation.Persistence.StoreKey key) => _values.TryGetValue(key.FileStem, out var value) ? (T?)value : default;

        public void Set<T>(D2Dotnet.Automation.Persistence.StoreKey key, T value) => _values[key.FileStem] = value;

        public bool Remove(D2Dotnet.Automation.Persistence.StoreKey key) => _values.Remove(key.FileStem);
    }

    [Fact]
    public void Radaments_Lair_is_not_done_while_their_Book_of_Skill_is_neither_read_nor_carried()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        var quest = new RadamentsLair(services);

        bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardPending | QuestStatus.PrimaryGoalCompleted);
        Assert.False(quest.IsDone(Context));

        // (In the next game: completed, with nothing said of the reward.)
        bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.EnterFirstArea | QuestStatus.UpdateQuestLogCompleted);
        Assert.False(quest.IsDone(Context));

        bot.SetQuest(QuestId.Act2RadamentsLair, QuestStatus.RewardGranted);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task The_Horadric_Cube_is_fetched_from_its_chest_in_the_Halls_of_the_Dead()
    {
        var (bot, services, log) = World(AreaId.LutGholein);
        bot.Presets[ObjectId.HoradricCubeChest] = new Point(1200, 1300);
        bot.Drops[ObjectId.HoradricCubeChest] = ItemId.HoradricCube;
        var quest = new FetchHoradricCube(services);

        Assert.False(quest.IsDone(Context));
        Assert.Equal(QuestId.Act2TheHoradricStaff, quest.Quest);
        Assert.Equal(ItemId.HoradricCube, quest.Item);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem HoradricCube", "TravelTo HallsOfTheDeadLevel3", "KeepQuestItem HoradricCube", "WalkTo (1200, 1300) within 8",
            "FightNearby 25", "Proof at the HoradricCubeChest", "UseObject HoradricCubeChest", "FightNearby 15", "PickUpNearby 15",
            "Proof got the HoradricCube",
        ], bot.Calls);
        Assert.Equal(
            ["Act2TheHoradricStaff: the HoradricCube from the HoradricCubeChest in HallsOfTheDeadLevel3.", "Act2TheHoradricStaff: got the HoradricCube."],
            log.Lines);
        // (The cube lies at once in the fake: no wait for it to land, and none of a fixed length.)
        Assert.Empty(bot.Clock.Waits);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task A_fetch_whose_level_has_no_container_or_gives_nothing_fails_stuck()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        var none = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new TaintedSun(services).RunAsync(Context));
        Assert.Equal("ClawViperTempleLevel2 has no TaintedSunAltar.", none.Message);

        bot.Presets[ObjectId.TaintedSunAltar] = new Point(1100, 1100);
        var nothing = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new TaintedSun(services).RunAsync(Context));
        Assert.Equal("No AmuletOfTheViper after the TaintedSunAltar.", nothing.Message);
    }

    [Fact]
    public async Task With_the_amulet_in_hand_Drognan_is_told_so_that_the_palace_opens()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        bot.Presets[ObjectId.TaintedSunAltar] = new Point(1100, 1100);
        bot.Drops[ObjectId.TaintedSunAltar] = ItemId.AmuletOfTheViper;
        await new TaintedSun(services).RunAsync(Context);
        Assert.Equal(["Proof got the AmuletOfTheViper", "TravelTo LutGholein", "TalkTo Drognan 6", "Proof talked to Drognan"], bot.Calls.TakeLast(4));
    }

    [Fact]
    public void The_staff_s_pieces_are_wanted_until_carried_or_the_staff_is_made_or_placed()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        var staff = new FetchStaffOfKings(services);
        var amulet = new TaintedSun(services);

        Assert.False(staff.IsDone(Context));
        Assert.False(amulet.IsDone(Context));
        Assert.Equal(QuestId.Act2TaintedSun, amulet.Quest);

        bot.Carry(ItemId.StaffOfKings);
        Assert.True(staff.IsDone(Context));
        Assert.False(amulet.IsDone(Context));

        // The staff made: neither is wanted (its pieces went into it).
        var (made, madeServices, _) = World(AreaId.LutGholein);
        made.Carry(ItemId.HoradricStaff);
        Assert.True(StaffProgress.HasStaff(madeServices));
        Assert.True(new FetchStaffOfKings(madeServices).IsDone(Context));
        Assert.True(new TaintedSun(madeServices).IsDone(Context));
        Assert.False(StaffProgress.StaffPlaced(madeServices));

        // The staff in the orifice: gone, the quest log granting its reward.
        var (placed, placedServices, _) = World(AreaId.LutGholein);
        placed.SetQuest(QuestId.Act2TheHoradricStaff, QuestStatus.RewardGranted | QuestStatus.InProgress7);
        Assert.True(StaffProgress.StaffPlaced(placedServices));
        Assert.True(StaffProgress.StaffDone(placedServices));
        Assert.True(new TaintedSun(placedServices).IsDone(Context));
        // (The cube is wanted for itself, whatever became of the staff.)
        Assert.False(new FetchHoradricCube(placedServices).IsDone(Context));
    }

    [Fact]
    public async Task The_Horadric_Staff_is_the_shaft_and_the_amulet_transmuted_in_town()
    {
        var (bot, services, log) = World(AreaId.FarOasis);
        bot.Carry(ItemId.HoradricCube);
        bot.Carry(ItemId.StaffOfKings);
        bot.Carry(ItemId.AmuletOfTheViper);
        var quest = new HoradricStaff(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(["TravelTo LutGholein", "Transmute StaffOfKings, AmuletOfTheViper into HoradricStaff", "Proof HoradricStaff"], bot.Calls);
        Assert.Equal(["Act2TheHoradricStaff: StaffOfKings, AmuletOfTheViper into the cube.", "HoradricStaff is made."], log.Lines);
        Assert.True(quest.IsDone(Context));
        Assert.Equal("The Horadric Staff", quest.Title);
    }

    [Fact]
    public async Task A_transmute_that_makes_no_staff_is_stuck()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        bot.TransmuteFails = true;

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new HoradricStaff(services).RunAsync(Context));

        Assert.Equal("No HoradricStaff after the transmute.", stuck.Message);
    }

    [Fact]
    public async Task The_Summoner_is_killed_by_the_journal_whose_portal_leads_to_the_canyon_and_its_waypoint()
    {
        var (bot, services, log) = World(AreaId.LutGholein);
        SanctuaryWorld(bot);
        var quest = new TheSummoner(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo PalaceCellarLevel3", "WalkTo (700, 700) within 6", "UseObject ArcaneSanctuaryPortal", "WaitForArea ArcaneSanctuary 10",
            "ActivateWaypointHere", "WalkTo (1500, 1500) within 12", "Proof the Summoner found", "Fight 9 120", "Proof the Summoner killed",
            "WalkTo (1510, 1500) within 6", "FightNearby 20", "PickUpNearby 30", "FightNearby 20",
            "UseObject YetAnotherTome", "UseObject PermanentTownPortal", "WaitForArea CanyonOfTheMagi 10", "ActivateWaypointHere",
            "Proof in the Canyon of the Magi",
        ], bot.Calls);
        Assert.Equal([$"To Horazon's Journal at {new Point(1500, 1500)}.", "The Summoner found.", "The Summoner killed.", "Looted the Summoner: nothing lay there."], log.Lines);
        Assert.Equal(["Act2.ToCanyon"], bot.Clock.Waits);

        // Done once the log moved on and the canyon's waypoint is theirs.
        bot.SetQuest(QuestId.Act2TheSummoner, QuestStatus.RewardPending);
        Assert.False(quest.IsDone(Context));
        bot.Have.Add(AreaId.CanyonOfTheMagi);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task The_sanctuary_is_reached_by_its_waypoint_once_that_is_theirs()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        SanctuaryWorld(bot);
        bot.Have.Add(AreaId.ArcaneSanctuary);
        await new TheSummoner(services).RunAsync(Context);
        Assert.Equal(["TravelTo ArcaneSanctuary", "ActivateWaypointHere"], bot.Calls.Take(2));
    }

    [Fact]
    public async Task In_the_sanctuary_already_the_character_goes_on_to_the_journal_and_without_it_the_character_is_stuck()
    {
        var (bot, services, _) = World(AreaId.ArcaneSanctuary);
        SanctuaryWorld(bot);
        await new TheSummoner(services).RunAsync(Context);
        Assert.Equal(["ActivateWaypointHere", "WalkTo (1500, 1500) within 12"], bot.Calls.Take(2));

        var (empty, emptyServices, _) = World(AreaId.ArcaneSanctuary);
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new TheSummoner(emptyServices).RunAsync(Context));
        Assert.Equal("The Arcane Sanctuary has no journal.", stuck.Message);
    }

    [Fact]
    public async Task A_journal_portal_that_does_not_take_them_is_stuck()
    {
        var (bot, services, _) = World(AreaId.ArcaneSanctuary);
        SanctuaryWorld(bot);
        bot.PortalsTo.Remove(ObjectId.PermanentTownPortal);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new TheSummoner(services).RunAsync(Context));

        Assert.Equal("Could not take the journal's portal to the Canyon of the Magi.", stuck.Message);
    }

    [Fact]
    public void The_true_tomb_is_the_one_whose_level_places_the_orifice()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        Assert.Null(SevenTombs.TrueTomb(services));
        bot.Placed[AreaId.TalRashasTomb5] = ObjectId.HoradricOrifice;
        bot.Placed[AreaId.TalRashasTomb2] = ObjectId.HoradricCubeChest;
        Assert.Equal(AreaId.TalRashasTomb5, SevenTombs.TrueTomb(services));
    }

    [Fact]
    public async Task The_Seven_Tombs_put_the_staff_in_the_orifice_go_down_kill_Duriel_and_tell_Tyrael_and_Jerhyn()
    {
        var (bot, services, log) = World(AreaId.LutGholein);
        TombWorld(bot);
        bot.Have.Add(AreaId.CanyonOfTheMagi);
        var quest = new SevenTombs(services);

        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "ReturnThroughPortal DurielsLair", "TravelTo TalRashasTomb3", "WalkTo (1200, 1200) within 5", "FightNearby 20", "UseObject HoradricOrifice",
            "OpenInventory", "ImbuePickUp HoradricStaff SevenTombsQuest.PlaceStaff", "ImbueDrop SevenTombsQuest.PlaceStaff",
            "Proof the staff dropped on the orifice", "ImbueAccept SevenTombsQuest.PlaceStaff", "Proof the orifice's button", "ClosePanels",
            "ClearCursor", "Proof the staff in the orifice", "TopUpMana 70", "UseObject DurielsLairPortal", "WaitForArea DurielsLair 10", "OpenPortalHere",
            "Proof Duriel found", "Fight 12 180", "Proof Duriel killed",
            "WalkTo (1250, 1250) within 6", "FightNearby 20", "PickUpNearby 30", "TalkTo Tyrael 6", "TravelTo LutGholein", "TalkTo Jerhyn 6",
            "ProofQuestLog after Duriel",
        ], bot.Calls);
        Assert.Equal(
        [
            "The Seven Tombs: the true tomb is TalRashasTomb3.", "The Horadric Staff is in the orifice.", "Duriel found (life 100%); the quest's flags 0x0000.",
            "Duriel killed.", "Looted Duriel: nothing lay there.", "After Duriel: the quest's flags 0x0000.",
            $"After Tyrael: {QuestStatus.InProgress4 | QuestStatus.InProgress5} (0x0300); Tyrael not in sight; no portal.", $"After Jerhyn: {QuestStatus.PrimaryGoalCompleted}.",
        ], log.Lines);
        Assert.Equal(["SevenTombsQuest.PlaceStaff", "SevenTombs.TyraelsPortal"], bot.Clock.Waits.Distinct());
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task Without_the_canyon_s_waypoint_the_character_goes_through_the_sanctuary_first_leaving_the_Summoner()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        TombWorld(bot);
        SanctuaryWorld(bot);

        await new SevenTombs(services).RunAsync(Context);

        Assert.Equal(["ReturnThroughPortal DurielsLair", "TravelTo PalaceCellarLevel3"], bot.Calls.Take(2));
        Assert.DoesNotContain("Proof the Summoner found", bot.Calls);
        Assert.Equal("TravelTo TalRashasTomb3", bot.Calls[bot.Calls.IndexOf("WaitForArea CanyonOfTheMagi 10") + 2]);
    }

    // (Osmund went down to Duriel with 15 % mana and no potion, 23 December 2026.)
    [Fact]
    public void Little_mana_and_no_potion_for_it_wants_a_trip_to_town_before_a_boss()
    {
        var potion = new Item { Class = ItemId.LightManaPotion, Location = ItemLocation.Inventory,
            Info = new D2Dotnet.Data.ItemInfo(ItemId.LightManaPotion, D2Dotnet.Data.ItemKind.Misc, "mp2", "", "", "", "", "", ItemTypeCode.ManaPotion, 1, 1, 0, 0) };
        Assert.True(QuestServices.WantsManaFirst(15, new Inventory()));
        Assert.False(QuestServices.WantsManaFirst(QuestServices.LeastManaForABoss, new Inventory()));
        Assert.False(QuestServices.WantsManaFirst(15, new Inventory { Items = [potion] }));
    }

    // (The Infector of Souls called with 100 mana and two Minor Mana Potions: dry 5 s later, run4004 13:56:36, 24 December 2026.)
    [Theory]
    [InlineData(CharacterClass.Sorceress, 100, 0, 100)]
    [InlineData(CharacterClass.Sorceress, 100, 2, 260)] // 40 points each, twice that for a Sorceress
    [InlineData(CharacterClass.Barbarian, 20, 2, 100)]
    public void The_mana_in_hand_counts_what_the_potions_give_the_class(CharacterClass @class, int mana, int potions, double inHand)
    {
        var potion = new Item { Class = ItemId.LightManaPotion, Location = ItemLocation.Inventory,
            Info = new D2Dotnet.Data.ItemInfo(ItemId.LightManaPotion, D2Dotnet.Data.ItemKind.Misc, "mp2", "", "", "", "", "", ItemTypeCode.ManaPotion, 1, 1, 0, 0) };
        var player = new MainPlayer { Class = @class, Stats = new StatList([new Stat(StatId.Mana, mana)]) };
        Assert.Equal(inHand, QuestServices.ManaInHand(player, new Inventory { Items = [.. Enumerable.Repeat(potion, potions)] }, D2Dotnet.Automation.Survival.PotionEffects.BuiltIn));
    }

    [Fact]
    public async Task The_staff_placed_before_the_character_walks_to_the_orifice_and_goes_down()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        TombWorld(bot);
        bot.Have.Add(AreaId.CanyonOfTheMagi);
        bot.SetItemsTo([]);
        bot.SetQuest(QuestId.Act2TheHoradricStaff, QuestStatus.RewardGranted | QuestStatus.InProgress7);

        await new SevenTombs(services).RunAsync(Context);

        Assert.DoesNotContain("UseObject HoradricOrifice", bot.Calls);
        Assert.Equal(
            ["TravelTo TalRashasTomb3", "WalkTo (1200, 1200) within 6", "FightNearby 20", "TopUpMana 70", "UseObject DurielsLairPortal"],
            bot.Calls.Skip(1).Take(5));
    }

    [Fact]
    public async Task Back_through_their_portal_the_character_fights_Duriel_where_the_character_left_them()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        TombWorld(bot);
        bot.PortalBackTo = AreaId.DurielsLair;
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Duriel, new Point(1250, 1250), id: 12) });

        await new SevenTombs(services).RunAsync(Context);

        Assert.Equal(["ReturnThroughPortal DurielsLair", "OpenPortalHere", "Proof Duriel found", "Fight 12 180"], bot.Calls.Take(4));
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("TravelTo TalRashas", StringComparison.Ordinal));
    }

    [Fact]
    public async Task From_another_act_the_character_goes_to_Lut_Gholein_first_and_with_no_tomb_placing_the_orifice_the_character_stops()
    {
        var (bot, services, _) = World(AreaId.RogueEncampment);
        bot.Act = ActId.Act1;

        var stop = await Assert.ThrowsAsync<AutomationStoppedException>(async () => await new SevenTombs(services).RunAsync(Context));

        Assert.Equal("No tomb of the act places the Horadric Orifice.", stop.Message);
        Assert.Equal(["TravelTo LutGholein"], bot.Calls);
    }

    [Fact]
    public async Task An_orifice_whose_panel_does_not_open_and_a_lair_portal_that_never_shows_are_stuck()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        TombWorld(bot);
        bot.Have.Add(AreaId.CanyonOfTheMagi);
        bot.OnUse = null;
        var shut = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new SevenTombs(services).RunAsync(Context));
        Assert.Equal("The orifice's panel did not open.", shut.Message);

        var (placed, placedServices, _) = World(AreaId.LutGholein);
        TombWorld(placed);
        placed.Have.Add(AreaId.CanyonOfTheMagi);
        placed.SetItemsTo([]);
        placed.SetQuest(QuestId.Act2TheHoradricStaff, QuestStatus.UpdateQuestLogCompleted);
        placed.PortalsTo.Remove(ObjectId.DurielsLairPortal);
        var down = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new SevenTombs(placedServices).RunAsync(Context));
        Assert.Equal("Could not go down to Duriel.", down.Message);
        // (Fifteen seconds of looking for the way down, in one wait on the portal.)
        Assert.Equal(1, placed.Clock.Waits.Count(w => w == "SevenTombsQuest.EnterLair"));
    }

    [Theory]
    [InlineData(QuestStatus.None, false)]
    [InlineData(QuestStatus.InProgress4, false)]
    [InlineData(QuestStatus.InProgress4 | QuestStatus.InProgress5, true)]
    [InlineData(QuestStatus.PrimaryGoalCompleted, true)]
    [InlineData(QuestStatus.RewardPending, true)]
    [InlineData(QuestStatus.UpdateQuestLogCompleted, true)]
    // (Before Duriel, the canyon and the tomb entered: not done. After Jerhyn, the quest log reading "Talk to Meshif.":
    // done; the Warlock's flags, 19 December 2026.)
    [InlineData(QuestStatus.QuestInitiated | QuestStatus.InProgress1, false)]
    [InlineData(QuestStatus.QuestInitiated | QuestStatus.EnterFirstArea | QuestStatus.InProgress1, true)]
    public void The_Seven_Tombs_are_done_once_the_goal_is_met_or_Tyrael_sends_them_to_Meshif(QuestStatus status, bool done)
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        bot.SetQuest(QuestId.Act2TheSevenTombs, status);
        Assert.Equal(done, new SevenTombs(services).IsDone(Context));
    }

    [Fact]
    public void Act2Quests_All_is_the_act_s_part_of_the_list_in_its_order()
    {
        var (bot, services, _) = World(AreaId.LutGholein);
        var all = Act2Quests.All(services, new Wearable());

        Assert.Equal(
        [
            "RadamentsLair", "FetchHoradricCube", "FetchStaffOfKings", "TaintedSun", "HoradricStaff", "TheSummoner", "SevenTombs",
            "RewardsActivity", "CollectWaypointsActivity", "TravelEast",
        ], all.Select(q => q.GetType().Name));
        Assert.Equal(
        [
            QuestId.Act2RadamentsLair, QuestId.Act2TheHoradricStaff, QuestId.Act2TheHoradricStaff, QuestId.Act2TaintedSun,
            QuestId.Act2TheHoradricStaff, QuestId.Act2TheSummoner, QuestId.Act2TheSevenTombs, QuestId.Act2TheSevenTombs, QuestId.Act2TheSevenTombs,
            QuestId.Act2TheSevenTombs,
        ], all.Select(q => q.Quest));
        Assert.Equal(["The Horadric Cube", "The Staff of Kings"], all.OfType<FetchQuest>().Take(2).Select(q => q.Title));
        Assert.All(all.Where(q => !q.IsErrand), q => Assert.Equal(q.Quest.ToString(), q.LogName));
    }

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World(AreaId area)
    {
        var bot = new FakeQuestBot(area);
        var log = new ListLogger();
        return (bot, bot.Services(log), log);
    }

    // The palace cellars' portal to the sanctuary; the journal, the Summoner by it; the journal read opens the red portal
    // to the canyon.
    private static void SanctuaryWorld(FakeQuestBot bot)
    {
        bot.Presets[ObjectId.ArcaneSanctuaryPortal] = new Point(700, 700);
        bot.PortalsTo[ObjectId.ArcaneSanctuaryPortal] = AreaId.ArcaneSanctuary;
        bot.Presets[ObjectId.YetAnotherTome] = new Point(1500, 1500);
        bot.PortalsTo[ObjectId.PermanentTownPortal] = AreaId.CanyonOfTheMagi;
        var previous = bot.OnUse;
        bot.OnUse = used =>
        {
            previous?.Invoke(used);
            if (used == ObjectId.YetAnotherTome)
                bot.Show(new GameObject { Id = new UnitId(91), Class = ObjectId.PermanentTownPortal, Position = new Point(1505, 1505) });
        };
        // (The Summoner stands by the journal.)
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Summoner, new Point(1510, 1500)) });
    }

    // Tal Rasha's third tomb places the orifice; the character carries the staff; its click opens the panel, the button takes the
    // staff (the quest log moves on), the way down shows and takes them to Duriel, who waits there; Tyrael and Jerhyn move
    // the Seven Tombs on.
    private static void TombWorld(FakeQuestBot bot)
    {
        bot.Placed[AreaId.TalRashasTomb3] = ObjectId.HoradricOrifice;
        bot.Presets[ObjectId.HoradricOrifice] = new Point(1200, 1200);
        bot.Carry(ItemId.HoradricStaff);
        bot.PortalsTo[ObjectId.DurielsLairPortal] = AreaId.DurielsLair;
        bot.OnUse = used =>
        {
            if (used == ObjectId.HoradricOrifice)
                bot.ImbueOpen = true;
            if (used == ObjectId.DurielsLairPortal)
                bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Duriel, new Point(1250, 1250), id: 12) });
        };
        bot.OnImbueAccept = () =>
        {
            bot.SetQuest(QuestId.Act2TheHoradricStaff, QuestStatus.RewardGranted | QuestStatus.InProgress7 | QuestStatus.PrimaryGoalCompleted);
            bot.Show(new GameObject { Id = new UnitId(92), Class = ObjectId.DurielsLairPortal, Position = new Point(1210, 1210) });
        };
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act2TheSevenTombs,
            npc == MonsterId.Tyrael ? QuestStatus.InProgress4 | QuestStatus.InProgress5 : QuestStatus.PrimaryGoalCompleted);
    }

    private static Monster Unit(MonsterId kind, Point at, uint id = 9) => new()
    {
        Id = new UnitId(id),
        Class = kind,
        Position = at,
        Type = MonsterType.Unique,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };
}
