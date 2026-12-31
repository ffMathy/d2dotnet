using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act4;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Quests;

/// <summary>
/// Stage 57 of the architecture's migration: Act 4's quests in the library (Quests.Act4: the Fallen Angel, Hell's Forge with the
/// hammer worn for the strikes, Terror's End through the DiabloSealsTactic), each step the old quest's, over a
/// <see cref="FakeGameState"/> the fake bot reads and answers each step in.
/// </summary>
public sealed partial class Act4QuestsTests
{
    private static readonly ActivityContext Context = new(new ActivityReporter());

    private static readonly Point Forge = new(1300, 1300);
    private static readonly Point Star = new(1500, 1500);

    // (A run to where a boss has to be fought brings the crowd along; run4383 21:59:11-22:04:55, 28 December 2026.)
    [Fact]
    public async Task In_a_level_that_is_run_through_a_boss_is_not_run_to()
    {
        var (bot, _, _) = World();
        bot.MonsterPresets[MonsterId.Izual] = new Point(1300, 1200);
        bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.Life, 100 << 8), new Stat(StatId.MaxLife, 100 << 8)]) });
        var ran = new List<D2Dotnet.Automation.Navigation.WalkTo>();
        bot.Past = new D2Dotnet.Automation.Navigation.RunPast(bot.Heart, RecordingBus.Of(command => ran.AddRange(command is D2Dotnet.Automation.Navigation.WalkTo walk ? [walk] : [])), _ => true, _ => Task.CompletedTask);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Izual, new Point(1305, 1200)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act4TheFallenAngel, npc == MonsterId.Tyrael2 ? QuestStatus.RewardPending : QuestStatus.None);

        await new TheFallenAngel(bot.Services()).RunAsync(Context);

        Assert.Empty(ran);
        Assert.Contains("FightBoss Izual", bot.Calls);
    }

    [Fact]
    public async Task Izual_is_found_where_the_plains_place_them_and_Tyrael_told()
    {
        var (bot, services, log) = World();
        bot.MonsterPresets[MonsterId.Izual] = new Point(1300, 1200);
        bot.OnGoTo = () => bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Izual, new Point(1305, 1200)) });
        bot.OnTalk = npc => bot.SetQuest(QuestId.Act4TheFallenAngel, npc == MonsterId.Tyrael2 ? QuestStatus.RewardPending : QuestStatus.None);
        var quest = new TheFallenAngel(services);

        Assert.Equal(1, quest.MinimumLevel(Context));
        Assert.Equal([MonsterId.Tyrael2], quest.RewardGivers);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo PlainsOfDespair", "GoTo (1300, 1200) within 20", "ExploreLevel", "FightBoss Izual", "Proof Izual killed",
            "FightNearby 20", "PickUpNearby 30", "TravelTo PandemoniumFortress",
            "TalkTo Tyrael2 6", "Proof talked to Tyrael2", "Proof Act4TheFallenAngel goal met",
        ], bot.Calls);
        Assert.Equal("Act4TheFallenAngel: to PlainsOfDespair for Izual.", log.Lines[0]);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task Hell_s_Forge_gets_the_soulstone_from_Cain_the_hammer_from_Hephasto_and_strikes_it_with_the_hammer_in_hand()
    {
        var (bot, services, log) = World();
        ForgeWorld(bot);
        bot.OnTalk = npc =>
        {
            if (npc == MonsterId.DeckardCain4)
                bot.Carry(ItemId.MephistosSoulstone);
        };
        var quest = new HellsForge(services);

        Assert.Equal(QuestId.Act4HellForge, quest.Quest);
        Assert.Equal([MonsterId.DeckardCain4], quest.RewardGivers);
        Assert.False(quest.IsDone(Context));
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "KeepQuestItem MephistosSoulstone", "KeepQuestItem HellforgeHammer", "TravelTo PandemoniumFortress", "TalkTo DeckardCain4 6",
            "TravelTo RiverOfFlame", "WalkTo (1300, 1300) within 8", "FightBoss Hephasto", "FightNearby 30", "PickUpNearby 30",
            "Proof got the Hellforge Hammer", "WalkTo (1300, 1300) within 6", "FightNearby 20", "UseObject HellForge",
            "WearInHand HellforgeHammer", "TopUpMana 50", "StrikeObject HellForge", "WearOldWeapon HellforgeHammer 7", "Proof the soulstone smashed",
            "FightNearby 20", "PickUpNearby 30", "Proof the forge's reward",
        ], bot.Calls);
        Assert.Equal(
        [
            "Hell's Forge: Mephisto's Soulstone from Cain.", "Hell's Forge: to the Hellforge in the River of Flame.",
            "Hell's Forge: the soulstone is smashed.", $"Hell's Forge: the forge gave its rune after {0.0:0.0} s.", "Looted the Hellforge: 1 thing taken (LemRune), 0 left.",
        ], log.Lines);
        Assert.True(bot.HasItem(ItemId.LemRune));
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.False(services.Equipment!.HasOldWeapon);
        Assert.Empty(bot.Clock.Waits);
        Assert.True(quest.IsDone(Context));
    }

    [Fact]
    public async Task Hell_s_Forge_with_the_soulstone_carried_goes_straight_to_the_forge()
    {
        var (bot, services, log) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);

        await new HellsForge(services).RunAsync(Context);

        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("TalkTo", StringComparison.Ordinal));
        Assert.Equal("TravelTo RiverOfFlame", bot.Calls[2]);
        Assert.Equal("Hell's Forge: to the Hellforge in the River of Flame.", log.Lines[0]);
    }

    [Fact]
    public async Task The_forge_s_reward_is_waited_for_until_the_souls_have_risen()
    {
        var (bot, services, log) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);
        // (The quest log is done with the strike; the rune falls later, here at the third look.)
        var strike = bot.OnUse!;
        bot.OnUse = used =>
        {
            strike(used);
            bot.SetItemsTo(bot.ReadItems().Where(i => i.Class != ItemId.LemRune).ToList());
        };
        bot.Clock.OnWait = () =>
        {
            if (bot.Clock.Waits[^1] == "HellForgeQuest.Reward" && bot.Clock.Waits.Count(w => w == "HellForgeQuest.Reward") == 3)
                bot.DropOnGround(ItemId.LemRune, Forge);
        };

        await new HellsForge(services).RunAsync(Context);

        Assert.Equal(3, bot.Clock.Waits.Count(w => w == "HellForgeQuest.Reward"));
        Assert.Contains(log.Lines, l => l.StartsWith("Hell's Forge: the forge gave its rune after", StringComparison.Ordinal));
        Assert.True(bot.HasItem(ItemId.LemRune));
    }

    [Fact]
    public async Task The_forge_is_struck_only_once_the_stone_is_set_on_it()
    {
        var (bot, services, _) = World();
        ForgeWorld(bot);
        bot.Carry(ItemId.MephistosSoulstone);
        bot.Show(new GameObject { Id = new UnitId(80), Class = ObjectId.HellForge, Position = Forge });
        uint? mode = null;
        var strike = bot.OnUse!;
        bot.OnUse = used =>
        {
            var setsTheStone = bot.HasItem(ItemId.MephistosSoulstone);
            strike(used);
            if (setsTheStone) // (Opening: the game takes no blow until it is open.)
                bot.Put("Objects", bot.ReadObjects().Select(o => o with { Mode = 1 }).ToList());
            else
                mode ??= bot.ReadObjects().Single(o => o.Class == ObjectId.HellForge).Mode;
        };
        // (Opened 200 ms after it began to: the wait is on its mode, and ends then.)
        var since = bot.Clock.Time.GetUtcNow();
        bot.Clock.OnWait = () =>
        {
            if (bot.Clock.Waits.Contains("HellForgeQuest.Opens") && bot.Clock.Time.GetUtcNow() - since >= TimeSpan.FromMilliseconds(200))
                bot.Put("Objects", bot.ReadObjects().Select(o => o with { Mode = 2 }).ToList());
        };

        await new HellsForge(services).RunAsync(Context);

        Assert.Equal(2u, mode);
        Assert.Equal(1, bot.Clock.Waits.Count(w => w == "HellForgeQuest.Opens"));
    }

    [Fact]
    public void Their_own_weapon_is_worn_again_when_the_forge_took_the_hammer()
    {
        static Item Worn(ItemId item, int hand) => new() { Class = item, Location = ItemLocation.Equipped, Position = new Point(hand, 0) };
        static GearSlot SlotOf(Item item) => item.Class == ItemId.Buckler ? GearSlot.Shield : GearSlot.Weapon;

        Assert.True(QuestWeapons.NeedsOwnWeapon([Worn(ItemId.HellforgeHammer, 4)], ItemId.HellforgeHammer, SlotOf));
        Assert.True(QuestWeapons.NeedsOwnWeapon([], ItemId.HellforgeHammer, SlotOf));
        Assert.True(QuestWeapons.NeedsOwnWeapon([Worn(ItemId.Buckler, 5), Worn(ItemId.ShortSword, 11)], ItemId.HellforgeHammer, SlotOf));
        Assert.False(QuestWeapons.NeedsOwnWeapon([Worn(ItemId.GnarledStaff, 4)], ItemId.HellforgeHammer, SlotOf));
    }

    [Fact]
    public async Task Cain_giving_no_soulstone_and_a_river_with_no_forge_are_stuck()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.HellForge] = Forge;

        Assert.Equal("Cain gave no Mephisto's Soulstone.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new HellsForge(services).RunAsync(Context))).Message);
        Assert.Equal("TalkTo DeckardCain4 6", bot.Calls[^3]);

        var (none, noneServices, _) = World();
        none.Carry(ItemId.MephistosSoulstone);
        Assert.Equal("The River of Flame has no Hellforge.",
            (await Assert.ThrowsAsync<NavigationStuckException>(async () => await new HellsForge(noneServices).RunAsync(Context))).Message);
    }

    [Fact]
    public async Task No_hammer_after_four_rounds_with_Hephasto_is_stuck()
    {
        var (bot, services, _) = World();
        bot.Presets[ObjectId.HellForge] = Forge;
        bot.Carry(ItemId.MephistosSoulstone);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new HellsForge(services).RunAsync(Context));

        Assert.Equal("No Hellforge Hammer after Hephasto.", stuck.Message);
        Assert.Equal(4, bot.Calls.Count(c => c == "FightBoss Hephasto"));
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("UseObject", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_forge_that_does_not_take_the_strike_is_stuck_with_their_weapon_worn_again()
    {
        var (bot, services, _) = World();
        ForgeWorld(bot, smashes: false);
        bot.Carry(ItemId.MephistosSoulstone);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new HellsForge(services).RunAsync(Context));

        Assert.Equal("The Hellforge did not take the strike.", stuck.Message);
        Assert.Equal(["UseObject HellForge", "StrikeObject HellForge"], bot.Calls.Where(c => c.EndsWith("Object HellForge", StringComparison.Ordinal)));
        Assert.Contains("Proof the soulstone not smashed", bot.Calls);
        Assert.Equal(ItemId.ShortSword, bot.Worn());
        Assert.True(bot.Calls.IndexOf("WearOldWeapon HellforgeHammer 7") < bot.Calls.IndexOf("Proof the soulstone not smashed"));
    }

    // (Until 2026-12-14 the nearest first: the seals are 1, 3, 2 from the entrance here.)
    [Fact]
    public async Task The_seals_are_opened_a_side_at_a_time_their_bosses_fought_then_Diablo_at_the_star()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        var clearing = new List<bool>();
        bot.OnUse += _ => clearing.Add(bot.Field.Clearing && bot.Field.Passing);
        bot.OnTopUpMana = _ =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
                bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Diablo, new Point(1505, 1500), id: 99) });
        };
        var quest = new TerrorsEnd(services, new DiabloSealsTactic(services));

        Assert.Equal(QuestId.Act4TerrorsEnd, quest.Quest);
        await quest.RunAsync(Context);

        Assert.Equal(
        [
            "TravelTo ChaosSanctuary", "OpenPortalHere",
            "WalkTo (1200, 1000) within 6", "FightNearby 30", "TopUpMana 70", "UseObject DiabloSeal3", "FightBoss Lord De Seis", "Proof Lord De Seis killed", "FightNearby 30", "PickUpNearby 30",
            "WalkTo (1100, 1000) within 6", "FightNearby 30", "TopUpMana 70", "UseObject DiabloSeal1", "FightBoss the Infector of Souls", "Proof The Infector of Souls killed", "FightNearby 30", "PickUpNearby 30",
            "WalkTo (1300, 1000) within 6", "FightNearby 30", "TopUpMana 70", "UseObject DiabloSeal5", "FightBoss the Grand Vizier of Chaos", "Proof The Grand Vizier of Chaos killed", "FightNearby 30", "PickUpNearby 30",
            "Proof the seals open", "TopUpMana 70", "WalkTo (1500, 1500) within 10", "FightBoss Diablo", "Proof Diablo killed", "FightNearby 20", "PickUpNearby 30", "TravelTo PandemoniumFortress", "TalkTo Tyrael2 6",
        ], bot.Calls);
        Assert.Equal(
        [
            "Terror's End: to the Chaos Sanctuary.", "Terror's End: to DiabloSeal3.", "DiabloSeal3 is open.",
            "Lord De Seis is 5 away: fighting them.", "Terror's End: to DiabloSeal1.", "DiabloSeal1 is open.",
            "The Infector of Souls is 5 away: fighting them.", "Terror's End: to DiabloSeal5.", "DiabloSeal5 is open.",
            "The Grand Vizier of Chaos is 5 away: fighting them.", "Diablo killed.", "Looted Diablo: nothing lay there.", "Terror's End: Diablo is dead; to Tyrael for the quest.", "Terror's End: the quest log has not moved on.",
        ], log.Lines);
        // (No wait after a seal: the watch for its boss begins at once, run2737.)
        Assert.DoesNotContain(bot.Clock.Waits, w => w != "Quest.Counted");
        // The way to the seals is fought clear, as a level is for its monsters; after them no longer.
        // (And the packs on it gone round: only the seals' three are needed.)
        Assert.Equal([true, true, true], clearing);
        Assert.False(bot.Field.Clearing);
        Assert.False(bot.Field.Passing);
    }

    [GoldenFact]
    public void The_seals_that_call_a_boss_are_those_with_an_opening_of_their_own_in_the_game_s_table()
    {
        var objects = GoldenGame.Install!.Data.Objects;
        ObjectId[] seals = [ObjectId.DiabloSeal1, ObjectId.DiabloSeal2, ObjectId.DiabloSeal3, ObjectId.DiabloSeal4, ObjectId.DiabloSeal5];
        Assert.Equal(seals.GroupBy(s => objects.Find(s)!.OperateFn).Where(g => g.Count() == 1).SelectMany(g => g).Order(), DiabloSealsTactic.Callers.Order());
    }

    [Fact]
    public async Task A_seal_that_calls_no_boss_is_walked_on_from_at_once()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        bot.Presets[ObjectId.DiabloSeal2] = new Point(1110, 1000);
        bot.Show([.. bot.ReadObjects(), new GameObject { Id = new UnitId(54), Class = ObjectId.DiabloSeal2, Position = new Point(1110, 1000) }]);
        var called = bot.OnUse!;
        bot.OnUse = seal =>
        {
            bot.Put("Monsters", new List<Monster>());
            if (seal != ObjectId.DiabloSeal2)
                called(seal);
        };
        bot.OnTopUpMana = _ =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
                bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Diablo, Star, id: 99) });
        };
        Assert.True(await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));
        Assert.Contains("UseObject DiabloSeal2", bot.Calls);
        Assert.DoesNotContain("TerrorsEndQuest.FightSealBosses", bot.Clock.Waits);
    }

    // (They came up 2 steps from the character, whose life went from 95 % to 29 % in half a second: run4042 00:07:30, 25 December 2026.)
    [Fact]
    public async Task With_a_blink_Diablo_is_waited_for_beside_the_star_the_way_out_open()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        var star = new Point(150, 150); // (on the fake's ground)
        bot.Presets[ObjectId.DiabloStartPoint] = star;
        bot.Clock.OnWait = () =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
                bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Diablo, star, id: 99) });
        };
        Assert.True(await new DiabloSealsTactic(services, new Act3QuestsTests.Mover(bot)).FightAsync(TerrorsEnd.Diablo(bot.Player())));
        var after = bot.Calls.SkipWhile(c => c != "Proof the seals open").ToList();
        var walk = after.FindIndex(c => c.StartsWith("WalkTo ", StringComparison.Ordinal));
        Assert.DoesNotContain("(150, 150)", after[walk], StringComparison.Ordinal);
        Assert.EndsWith("within 1", after[walk], StringComparison.Ordinal);
        Assert.Equal("OpenPortalHere", after[walk + 1]);
        Assert.Contains("FightBoss Diablo", after);
    }

    [Fact]
    public async Task Diablo_lying_dead_when_the_character_comes_back_ends_the_wait_for_them()
    {
        // (run3780: Diablo died at 3 % while the character was in town; back, the character waited and hunted the seals for them 14 minutes.)
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.OnTopUpMana = _ =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
            {
                if (services.ReadItems().All(i => i.Class != ItemId.Gold))
                    bot.DropOnGround(ItemId.Gold, new Point(1506, 1500));
                bot.Put("Corpses", new List<Monster> { Unit(MonsterId.Diablo, new Point(1505, 1500), id: 99) with { Mode = 12 } });
            }
        };
        var quest = new TerrorsEnd(services, new DiabloSealsTactic(services));

        await quest.RunAsync(Context);

        Assert.DoesNotContain("FightBoss Diablo", bot.Calls);
        Assert.Contains("Diablo lies dead already.", log.Lines);
        Assert.DoesNotContain(log.Lines, l => l.Contains("did not come", StringComparison.Ordinal));
        // (Their drop picked up first; run4597 15:06:42, 31 December 2026.)
        Assert.Contains("Looted Diablo: 1 thing taken (Gold), 0 left.", log.Lines);
        Assert.Null(services.Acts.Owed.Drop);
        Assert.True(bot.Calls.IndexOf("PickUpNearby 30") < bot.Calls.IndexOf("TalkTo Tyrael2 6"), string.Join(", ", bot.Calls));
    }

    [Fact]
    public async Task Diablo_killed_earlier_in_the_game_ends_the_wait_though_their_corpse_is_gone()
    {
        // (run3782 14:21: killed on the way round the seals, then waited for at the star 4 minutes, their corpse no longer read.)
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.OnTopUpMana = _ =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
                bot.Killed.Add((AreaId.ChaosSanctuary, MonsterId.Diablo));
        };

        await new TerrorsEnd(services, new DiabloSealsTactic(services)).RunAsync(Context);

        Assert.DoesNotContain("FightBoss Diablo", bot.Calls);
        Assert.Contains("Diablo lies dead already.", log.Lines);
        Assert.Contains("Looted Diablo: nothing lay there.", log.Lines);
    }

    [Fact]
    public async Task A_seal_boss_not_met_at_its_seal_is_hunted_there_and_Diablo_waited_for_again()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        var called = bot.OnUse!;
        // (Lord De Seis comes out late, by their seal; Diablo only once they are dead.)
        bot.OnUse = seal =>
        {
            called(seal);
            if (seal == ObjectId.DiabloSeal3)
                bot.Put("Monsters", new List<Monster>());
        };
        var waits = 0;
        bot.OnTopUpMana = _ =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
                bot.Put("Monsters", ++waits == 1
                    ? new List<Monster> { Unit(MonsterId.OblivionKnight, new Point(1210, 1000), MonsterType.SuperUnique, id: 77, superUnique: 37) }
                    : new List<Monster> { Unit(MonsterId.Diablo, Star, id: 99) });
        };
        var tactic = new DiabloSealsTactic(services);

        Assert.True(await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Contains("Diablo did not come: hunting the seal bosses still alive round the seals.", log.Lines);
        Assert.Equal(40, bot.Clock.Waits.Count(w => w == "TerrorsEndQuest.WaitForDiablo"));
        // (Not met at their seal when it opened: where Lord De Seis comes out, then their seal.)
        Assert.Equal(["WalkTo (7798, 5186) within 8", "WalkTo (1200, 1000) within 8"], bot.Calls.Where(c => c.EndsWith("within 8", StringComparison.Ordinal)));
        Assert.Single(bot.Calls, "FightBoss Lord De Seis");
        Assert.Equal("Proof Diablo killed", bot.Calls[^3]);
    }

    [Fact]
    public async Task Diablo_not_coming_after_two_hunts_is_stuck()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        var tactic = new DiabloSealsTactic(services);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Equal("Diablo did not come (a seal boss still alive?).", stuck.Message);
        Assert.Equal(6, bot.Calls.Count(c => c == "TopUpMana 70")); // (each side's, and each wait's)
        Assert.DoesNotContain("FightBoss Diablo", bot.Calls);
    }

    [Fact]
    public async Task A_seal_boss_a_fight_leaves_alive_is_gone_back_to_before_Diablo_is_waited_for_and_named_when_they_stay_so()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.Undying.Add(new UnitId(96)); // (the Infector)
        var tactic = new DiabloSealsTactic(services);

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Equal("The Infector of Souls is still alive: Diablo does not come while they are.", stuck.Message);
        Assert.Equal(2, log.Lines.Count(l => l == "The Infector of Souls is still alive: back to them before Diablo."));
        Assert.DoesNotContain("TerrorsEndQuest.WaitForDiablo", bot.Clock.Waits);
    }

    // (Lord De Seis dead unseen, five seals open, six tries at their empty spots: run4164 12:06:45-12:13:40, 26 December 2026.)
    [Fact]
    public async Task A_seal_boss_that_is_nowhere_to_be_found_does_not_keep_the_character_from_the_star()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        services.Acts.Sanctuary.Open.Add(ObjectId.DiabloSeal3);
        bot.Put("Objects", bot.ReadObjects().Select(o => o.Class == ObjectId.DiabloSeal3 ? o with { Mode = 2 } : o).ToList());
        services.Acts.Sanctuary.Alive.Add(37);

        // (Diablo does not come in this world: another test's.)
        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Equal("Diablo did not come (a seal boss still alive?).", stuck.Message);
        Assert.Single(log.Lines, l => l == "Lord De Seis is still alive: back to them before Diablo.");
        Assert.Contains("Lord De Seis is nowhere to be found: to the star, to see whether Diablo comes.", log.Lines);
        Assert.Contains("TerrorsEndQuest.WaitForDiablo", bot.Clock.Waits);
    }

    // (The Grand Vizier called with one healing potion left, the last trip 4 min 52 s before, for the Infector: run4040 23:49:32, 24 December 2026.)
    [Theory]
    [InlineData("the Grand Vizier of Chaos", 1, true)]
    [InlineData("the Infector of Souls", 1, false)]
    [InlineData("the Infector of Souls", 6, true)]
    public void Potions_are_fetched_again_for_another_boss_and_for_the_same_only_after_a_while(string boss, int minutes, bool due) =>
        Assert.Equal(due, QuestServices.TripDue(boss, "the Infector of Souls", TimeSpan.FromMinutes(minutes), QuestServices.ManaTripEvery));

    // (To town for the mercenary with Lord De Seis out, then on to the next seal with them alive: run4040 23:34:08, 24 December 2026.)
    [Fact]
    public async Task A_seal_boss_left_for_a_trip_to_town_is_gone_back_to_before_the_next_seal()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        services.Acts.Sanctuary.Open.Add(ObjectId.DiabloSeal3);
        bot.Put("Objects", bot.ReadObjects().Select(o => o.Class == ObjectId.DiabloSeal3 ? o with { Mode = 2 } : o).ToList());
        services.Acts.Sanctuary.Alive.Add(37);
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.OblivionKnight, new Point(1205, 1000), MonsterType.SuperUnique, id: 77, superUnique: 37) });

        try
        {
            await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player()));
        }
        catch (NavigationStuckException)
        {
            // (Whether Diablo comes is another test's.)
        }

        Assert.Contains("Lord De Seis was left alive for the trip to town: back to them before the next seal.", log.Lines);
        var fought = bot.Calls.ToList().IndexOf("FightBoss Lord De Seis");
        Assert.True(fought >= 0 && fought < bot.Calls.ToList().FindIndex(c => c.StartsWith("UseObject", StringComparison.Ordinal)), string.Join("; ", bot.Calls));
    }

    // (The Infector of Souls looked for by their seals alone, 100 from where the fight had ended: run4049 01:57:10, 25 December 2026.)
    [Fact]
    public async Task A_seal_boss_left_alive_is_looked_for_where_they_were_last_seen_first()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        services.Acts.Sanctuary.Open.Add(ObjectId.DiabloSeal3);
        bot.Put("Objects", bot.ReadObjects().Select(o => o.Class == ObjectId.DiabloSeal3 ? o with { Mode = 2 } : o).ToList());
        services.Acts.Sanctuary.Alive.Add(37);
        services.Acts.Sanctuary.Seen[37] = new Point(1400, 1080);
        var walks = bot.Calls.Count;
        try
        {
            await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player()));
        }
        catch (NavigationStuckException)
        {
            // (Whether Diablo comes is another test's.)
        }

        Assert.Contains("(1400, 1080)", bot.Calls.Skip(walks).First(c => c.EndsWith("within 8", StringComparison.Ordinal)), StringComparison.Ordinal);
    }

    // (The Grand Vizier at 71 %, 63 off after their guards were led off, taken for dead and Diablo waited for: run4053 02:56:09, 25 December 2026.)
    [Fact]
    public async Task A_seal_boss_that_goes_out_of_sight_with_much_life_left_is_not_taken_for_dead()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.Vanishing.Add(new UnitId(98)); // (the Grand Vizier)

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Contains("The Grand Vizier of Chaos is still alive: back to them before Diablo.", log.Lines);
        Assert.DoesNotContain(38, services.Acts.Sanctuary.Dead);
        Assert.Contains(37, services.Acts.Sanctuary.Dead);
    }

    // (The Infector of Souls not found, and the Grand Vizier at 4 % of their life not gone to: run4049 02:01:04, 25 December 2026.)
    [Fact]
    public async Task One_seal_boss_that_is_not_got_does_not_keep_the_character_from_another()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.Undying.Add(new UnitId(96)); // (the Infector)
        services.Acts.Sanctuary.Alive.Add(38);
        services.Acts.Sanctuary.LifeLeft[38] = 4;
        services.Acts.Sanctuary.Returns[38] = 3; // (gone back to as often as they are before the next seal)
        services.Acts.Sanctuary.LifeCounted[38] = 4;
        services.Acts.Sanctuary.Open.Add(ObjectId.DiabloSeal5);
        bot.Put("Objects", bot.ReadObjects().Select(o => o.Class == ObjectId.DiabloSeal5 ? o with { Mode = 2 } : o).ToList());

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Contains("The Grand Vizier of Chaos is still alive: back to them before Diablo.", log.Lines);
    }

    // (Trips that get a boss down are not counted: 84 %, 21 %, 4 %; run4049 02:00:56, 25 December 2026.)
    [GoldenFact]
    public async Task A_boss_that_loses_life_is_worth_another_trip_for_the_mercenary()
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = 99;
        var services = bot.Services(new ListLogger());
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        services.Acts.Sanctuary.MercenaryTrips = 2;
        services.Acts.Sanctuary.LifeCounted[38] = 84;
        services.Acts.Sanctuary.LifeLeft[38] = 21;

        await Assert.ThrowsAsync<NeedTownException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Equal(1, services.Acts.Sanctuary.MercenaryTrips);
    }

    // (At 2 % when the trips were counted last, at 93 % when the character came back, at 61 % when the mercenary died: run4060 05:11:10, 25 December 2026.)
    [GoldenFact]
    public async Task A_boss_whose_life_came_back_is_worth_the_trips_that_get_it_down_again()
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = 99;
        var services = bot.Services(new ListLogger());
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        var sanctuary = services.Acts.Sanctuary;
        sanctuary.Open.Add(ObjectId.DiabloSeal5);
        bot.Put("Objects", bot.ReadObjects().Select(o => o.Class == ObjectId.DiabloSeal5 ? o with { Mode = 2 } : o).ToList());
        sanctuary.Alive.Add(38);
        (sanctuary.LifeLeft[38], sanctuary.LifeCounted[38]) = (2, 2);
        Monster Vizier(int life) => Unit(MonsterId.StormCaster, new Point(1305, 1000), MonsterType.SuperUnique, id: 98, superUnique: 38) with
            { Stats = new StatList([new Stat(StatId.Life, (life * 32_768 + 99) / 100)]) };
        var mercenary = Unit(MonsterId.Guard, new Point(1300, 1000), MonsterType.Normal, id: 7);
        bot.Put("Monsters", new List<Monster> { Vizier(93), mercenary });
        bot.Undying.Add(new UnitId(98));
        bot.OnFightBoss = _ =>
        {
            Assert.Equal(93, sanctuary.LifeCounted[38]);
            bot.Put("Monsters", new List<Monster> { Vizier(61) });
        };

        sanctuary.MercenaryTrips = 2;
        await Assert.ThrowsAsync<NeedTownException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        // (Counted anew from 61 %, and to town for the mercenary once more.)
        Assert.Equal((61, 1), (sanctuary.LifeCounted[38], sanctuary.MercenaryTrips));
    }

    // (The Infector of Souls, resistant to magic in that game, fought alone after the two others: out of the game, their deaths gone with it; run4059 04:23:37,
    // 25 December 2026.)
    [GoldenFact]
    public async Task A_seal_boss_immune_in_this_game_only_is_left_to_the_mercenary_fetched_first()
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = 99;
        var services = bot.Services(new ListLogger());
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        bot.Mercenary.MercenaryDead = true;
        bot.Unhurt.Add(new UnitId(96)); // (the Infector)
        services.Acts.Sanctuary.Dead.Add(37);
        services.Acts.Sanctuary.Dead.Add(38);
        services.Acts.Sanctuary.Open.Add(ObjectId.DiabloSeal3);
        services.Acts.Sanctuary.Open.Add(ObjectId.DiabloSeal5);

        await Assert.ThrowsAsync<NeedTownException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Contains("UseObject DiabloSeal1", bot.Calls);
        Assert.DoesNotContain("FightBoss the Infector of Souls", bot.Calls);
        Assert.Contains(36, services.Acts.Sanctuary.Alive);
    }

    // (Gone back to alone at once, sixteen guards about: out of the game at 38 % life, run4057 03:53:19-03:53:31, 25 December 2026.)
    [GoldenTheory]
    [InlineData(0, true)]
    [InlineData(2, false)] // (no trip left, and no life off the boss: on to the other seals)
    public async Task A_boss_whose_fight_ends_with_the_mercenary_dead_is_not_fought_again_alone(int trips, bool toTown)
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = 99;
        var services = bot.Services(new ListLogger());
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        bot.Undying.Add(new UnitId(98)); // (the Grand Vizier)
        bot.Put("Monsters", bot.ReadMonsters().Append(Unit(MonsterId.Guard, bot.Player().Position, MonsterType.Normal, id: 7)).ToList());
        services.Acts.Sanctuary.MercenaryTrips = trips;
        services.Acts.Sanctuary.LifeCounted[38] = 1;
        bot.OnFightBoss = _ =>
        {
            bot.Put("Monsters", bot.ReadMonsters().Where(m => !m.IsMercenary).ToList());
            bot.Mercenary.MercenaryDead = true;
        };

        var ended = await Record.ExceptionAsync(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        var fights = bot.Calls.Where(c => c.StartsWith("FightBoss", StringComparison.Ordinal)).ToList();
        Assert.Equal("FightBoss the Grand Vizier of Chaos", fights[0]);
        if (toTown)
            Assert.IsType<NeedTownException>(ended);
        Assert.True(toTown ? fights.Count == 1 : fights[1] != fights[0], string.Join(", ", fights));
    }

    // (Dead at the first spot, and the next was walked to and watched for 5 s: run3880 22:37:38, 22 December 2026.)
    [Fact]
    public async Task A_seal_boss_gone_back_to_and_killed_is_not_looked_for_at_the_next_spot()
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.Undying.Add(new UnitId(96)); // (the Infector, until the character is back)
        bot.Presets[ObjectId.DiabloSeal2] = new Point(1150, 1000); // (their side's other seal: the next spot)
        bot.Show([.. bot.ReadObjects(), new GameObject { Id = new UnitId(54), Class = ObjectId.DiabloSeal2, Position = new Point(1150, 1000), Mode = 2 }]);
        bot.OnTopUpMana = _ =>
        {
            if (!services.Acts.Sanctuary.Alive.Contains(36) || !services.Acts.Sanctuary.Dead.Contains(38))
                return;
            bot.Undying.Clear();
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.VenomLord, new Point(1105, 1000), MonsterType.SuperUnique, id: 96, superUnique: 36) });
        };

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Single(log.Lines, l => l == "The Infector of Souls is still alive: back to them before Diablo.");
        var after = bot.Calls.SkipWhile(c => c != "FightBoss the Infector of Souls").Skip(1).SkipWhile(c => c != "FightBoss the Infector of Souls").Skip(1);
        Assert.DoesNotContain(after.TakeWhile(c => !c.Contains("the seals open", StringComparison.Ordinal)), c => c.EndsWith("within 8", StringComparison.Ordinal));
    }

    // The Infector's own fight ended for a trip to town, an ordinary fight killed them on the way back, and the character looked for
    // them round their seals until the game was left (run3871, 20:28:04 to 20:49:23, 22 December 2026).
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_seal_boss_killed_in_another_fight_or_lying_dead_in_sight_is_not_gone_back_to(bool byTheirFight)
    {
        var (bot, services, log) = World();
        SealsWorld(bot);
        bot.Undying.Add(new UnitId(96)); // (the Infector's own fight ends with them alive)
        bot.OnFight = _ =>
        {
            if (!services.Acts.Sanctuary.Alive.Contains(36))
                return;
            if (byTheirFight)
                bot.SuperUniquesKilled.Add(36);
            else
                bot.Put("Corpses", new List<Monster> { Unit(MonsterId.VenomLord, bot.Player().Position, MonsterType.SuperUnique, id: 96, superUnique: 36) });
        };

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Contains("The Infector of Souls is dead: killed on the way.", log.Lines);
        Assert.DoesNotContain(log.Lines, l => l.Contains("still alive: back to them", StringComparison.Ordinal));
        Assert.Contains("TerrorsEndQuest.WaitForDiablo", bot.Clock.Waits);
    }

    // (Ready 28 off the seal, 55 % life back at it among fourteen Doom Knights, and it was opened: run4060 05:11:43, 25 December 2026.)
    [Fact]
    public async Task Hurt_on_the_way_back_to_the_seal_the_character_is_healed_before_it_is_opened()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        var opened = false;
        bot.OnUse = _ => opened = true;
        // (Led off as they get ready, and hurt on the way back.)
        var steps = new QuestSteps(services, "Terror's End").VisitAllPresets([ObjectId.DiabloSeal3], null, new VisitOptions
        {
            BeforeOpening = (_, _) =>
            {
                if (bot.Player().LifePercent < 70)
                    throw new NeedTownException("healed first");
                bot.Put("MainPlayer", bot.Player() with { Position = new Point(1228, 1000), Stats = new StatList([new Stat(StatId.Life, 55 * 256), new Stat(StatId.MaxLife, 100 * 256)]) });
                return Task.CompletedTask;
            },
        });

        await Assert.ThrowsAsync<NeedTownException>(async () => await steps.RunAsync());

        Assert.False(opened);
    }

    [Fact]
    public async Task Hurt_the_character_is_healed_in_town_before_a_seal_that_calls_a_boss_is_opened()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        bot.Put("MainPlayer", bot.Player() with { Stats = new StatList([new Stat(StatId.Life, 40 * 256), new Stat(StatId.MaxLife, 100 * 256)]) });
        var tactic = new DiabloSealsTactic(services);
        var need = await Assert.ThrowsAsync<NeedTownException>(async () => await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));
        Assert.Equal("40% life, too little for Lord De Seis: healed in town before their seal is opened.", need.Message);
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("UseObject", StringComparison.Ordinal));
        Assert.Equal(1, services.Acts.Sanctuary.HealingTrips);
    }

    [Fact]
    public async Task Back_from_town_the_seals_open_and_their_dead_are_not_gone_to_again()
    {
        var (bot, services, _) = World();
        SealsWorld(bot);
        var called = bot.OnUse!;
        bot.OnUse = seal =>
        {
            called(seal);
            if (seal == ObjectId.DiabloSeal5)
                throw new NeedTownException("Their belt is empty.");
        };
        var tactic = new DiabloSealsTactic(services);
        await Assert.ThrowsAsync<NeedTownException>(async () => await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));
        Assert.False(bot.Field.Clearing);
        bot.Calls.Clear();
        bot.OnUse = called;
        bot.OnTopUpMana = _ =>
        {
            if (bot.Calls.Contains("Proof the seals open"))
                bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Diablo, Star, id: 99) });
        };

        Assert.True(await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Equal(["OpenPortalHere", "WalkTo (1300, 1000) within 6", "FightNearby 30"], bot.Calls.Take(3));
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("WalkTo (1100", StringComparison.Ordinal) || c.StartsWith("WalkTo (1200", StringComparison.Ordinal));
        // A new game: all of it again.
        services.Acts.Sanctuary.ForgetGame();
        Assert.Empty(services.Acts.Sanctuary.Open);
        Assert.Empty(services.Acts.Sanctuary.Dead);
    }

    // Nightmare's Grand Vizier is immune to fire (monstats.txt's 75, fire enchanted): a Fire Sorceress needs their mercenary.
    [GoldenFact]
    public async Task Before_the_Grand_Vizier_the_character_goes_to_town_for_a_dead_mercenary_twice_at_most()
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = 99;
        var log = new ListLogger();
        var services = bot.Services(log);
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        var tactic = new DiabloSealsTactic(services);
        for (var trip = 0; trip < 2; trip++)
        {
            var need = await Assert.ThrowsAsync<NeedTownException>(async () => await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));
            Assert.Equal("Only their mercenary can hurt the Grand Vizier of Chaos, and they are not with them: to town for them.", need.Message);
            // (Or the town leaves them dead after a short life: run4002 13:30:51, 24 December 2026.)
            Assert.True(bot.Mercenary.NeededAgainstImmunes);
        }

        // (Before any seal is open: nothing is lost by the trip.)
        Assert.DoesNotContain(bot.Calls, c => c.StartsWith("UseObject", StringComparison.Ordinal));
        // (No gold for them: on without them, rather than to town for ever.)
        await Assert.ThrowsAsync<NavigationStuckException>(async () => await tactic.FightAsync(TerrorsEnd.Diablo(bot.Player())));
        Assert.Contains("UseObject DiabloSeal1", bot.Calls);
        Assert.Contains("UseObject DiabloSeal5", bot.Calls);
        Assert.Contains("Only a mercenary can hurt the Grand Vizier of Chaos, and the character has none: on without them.", log.Lines);
    }

    // (Out to the Sanctuary and home again for them, 40 s at each new game: run4056 03:36:57-03:37:44, 25 December 2026.)
    [GoldenTheory]
    [InlineData(true, 0, 99, true)]
    [InlineData(null, 0, 99, true)] // not known yet as a run starts
    [InlineData(false, 0, 99, false)] // alive
    [InlineData(true, 2, 99, false)] // fetched twice already
    [InlineData(true, 0, 1000, false)] // the character's own fire hurts them all
    public void The_town_visit_before_Diablo_is_told_of_the_mercenary_the_Grand_Vizier_needs(bool? dead, int trips, int fireHurtsUpTo, bool needed)
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = fireHurtsUpTo;
        var services = bot.Services(new ListLogger());
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        bot.Mercenary.MercenaryDead = dead;
        services.Acts.Sanctuary.MercenaryTrips = trips;
        new TerrorsEnd(services, new DiabloSealsTactic(services)).BeforeTown();
        Assert.Equal((needed, needed), (bot.Mercenary.NeededAgainstImmunes, bot.Mercenary.NextPricedToo));
    }

    // (Dead at Lord De Seis, whom the character kills without them, and paid for again for the Grand Vizier: run4053 02:38:44, 25 December 2026.)
    [GoldenTheory]
    [InlineData(true, ObjectId.DiabloSeal5)]
    [InlineData(false, ObjectId.DiabloSeal3)]
    public async Task With_the_mercenary_alive_the_seal_boss_only_they_can_hurt_is_called_first(bool alive, ObjectId first)
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        bot.On = Difficulty.Nightmare;
        bot.FireHurtsUpTo = 99;
        var services = bot.Services(new ListLogger());
        SealsWorld(bot);
        bot.Profile = Profiles.FireSorceress;
        if (alive)
            bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Guard, bot.Player().Position, MonsterType.Normal, id: 7) });
        else
            services.Acts.Sanctuary.MercenaryTrips = 2; // (none to be had)

        await Assert.ThrowsAnyAsync<Exception>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Equal($"UseObject {first}", bot.Calls.First(c => c.StartsWith("UseObject", StringComparison.Ordinal)));
    }

    // (Both hunts for the Infector went on the Vizier standing beside the character: run4004 13:59:38-14:00:23, 24 December 2026.)
    [GoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Going_back_to_a_seal_boss_one_beside_them_that_only_a_dead_mercenary_could_hurt_is_left_be(bool mercenary)
    {
        var (bot, _, _) = World();
        bot.Database = GoldenGame.Install!.Data;
        var log = new ListLogger();
        var services = bot.Services(log);
        SealsWorld(bot);
        bot.Undying.Add(new UnitId(96)); // (the Infector)
        var immune = Unit(MonsterId.StormCaster, new Point(1101, 1000), MonsterType.SuperUnique, id: 97, superUnique: 38);
        List<Monster> them = mercenary ? [Unit(MonsterId.Guard, new Point(1100, 1000), id: 98)] : [];
        var fought = 0;
        bot.OnTopUpMana = _ =>
        {
            if (!services.Acts.Sanctuary.Alive.Contains(36) || !services.Acts.Sanctuary.Dead.Contains(38))
                return;
            fought = Math.Max(fought, 1);
            bot.Unhurt.Add(immune.Id);
            bot.Put("Monsters", new List<Monster> { immune, Unit(MonsterId.VenomLord, new Point(1110, 1000), MonsterType.SuperUnique, id: 96, superUnique: 36) }.Concat(them).ToList());
        };

        await Assert.ThrowsAsync<NavigationStuckException>(async () => await new DiabloSealsTactic(services).FightAsync(TerrorsEnd.Diablo(bot.Player())));

        Assert.Contains("The Infector of Souls is still alive: back to them before Diablo.", log.Lines);
        Assert.Equal(mercenary, bot.Calls.Count(c => c == "FightBoss the Grand Vizier of Chaos") > fought);
    }

    [Fact]
    public async Task A_sanctuary_with_no_seals_is_stuck()
    {
        var (bot, services, _) = World();

        var stuck = await Assert.ThrowsAsync<NavigationStuckException>(async () => await new TerrorsEnd(services, new DiabloSealsTactic(services)).RunAsync(Context));

        Assert.Equal("The Chaos Sanctuary places no seals.", stuck.Message);
        Assert.Equal(["TravelTo ChaosSanctuary"], bot.Calls);
    }

    [Fact]
    public void The_seals_tactic_holds_in_the_Chaos_Sanctuary_and_tells_Diablo()
    {
        var (bot, services, _) = World();
        var tactic = new DiabloSealsTactic(services);
        var diablo = TerrorsEnd.Diablo(bot.Player() with { Area = AreaId.ChaosSanctuary });

        Assert.True(tactic.CanUse(diablo));
        Assert.False(tactic.CanUse(TerrorsEnd.Diablo(bot.Player())));
        Assert.Equal(20, tactic.Priority);
        Assert.True(diablo.IsBoss(Unit(MonsterId.Diablo, Star)));
        Assert.False(diablo.IsBoss(Unit(MonsterId.VenomLord, Star)));
        Assert.Equal(5, DiabloSealsTactic.Seals.Count);
    }

    [Fact]
    public void Act_4_s_quests_are_in_the_bot_s_order()
    {
        var (bot, services, _) = World();

        var all = Act4Quests.All(services, new Wearable());

        Assert.Equal(
        [
            typeof(TheFallenAngel), typeof(HellsForge), typeof(TerrorsEnd), typeof(RewardsActivity), typeof(CollectWaypointsActivity),
            typeof(TravelEast),
        ], all.Select(q => q.GetType()));
        Assert.Equal(QuestId.Act4TerrorsEnd, all[^1].Quest);
        Assert.All(all.Where(q => !q.IsErrand), q => Assert.Equal(q.Quest.ToString(), q.LogName));
    }

    private static (FakeQuestBot Bot, QuestServices Services, ListLogger Log) World()
    {
        var bot = new FakeQuestBot(AreaId.PandemoniumFortress) { Act = ActId.Act4 };
        var log = new ListLogger();
        return (bot, bot.Services(log), log);
    }

    // The Hellforge and Hephasto by it; their fight drops the hammer at their feet; the forge takes the stone, and (with
    // smashes) the strike with the hammer in hand.
    private static void ForgeWorld(FakeQuestBot bot, bool smashes = true)
    {
        bot.Presets[ObjectId.HellForge] = Forge;
        bot.Wear(new UnitId(7), ItemId.ShortSword);
        bot.Put("Monsters", new List<Monster> { Unit(MonsterId.Hephasto, Forge, MonsterType.SuperUnique) });
        bot.OnFight = _ =>
        {
            if (!bot.HasItem(ItemId.HellforgeHammer) && !bot.ReadItems().Any(i => i.Class == ItemId.HellforgeHammer))
                bot.DropOnGround(ItemId.HellforgeHammer, bot.Player().Position);
        };
        bot.OnUse = used =>
        {
            if (used != ObjectId.HellForge)
                return;
            if (bot.HasItem(ItemId.MephistosSoulstone))
                bot.SetItemsTo(bot.ReadItems().Where(i => i.Class != ItemId.MephistosSoulstone).ToList());
            else if (smashes && bot.Worn() == ItemId.HellforgeHammer)
            {
                bot.SetQuest(QuestId.Act4HellForge, QuestStatus.RewardPending);
                bot.DropOnGround(ItemId.LemRune, Forge);
            }
        };
    }

    // Three of the five seals placed, one of each side (and in sight, idle), the star; each seal opened calls its boss beside it.
    private static void SealsWorld(FakeQuestBot bot)
    {
        // (Whom their spells do not hurt is not asked: no game's tables here.)
        bot.Profile = Profiles.FireSorceress with { Immunity = ImmunityFallback.Default };
        bot.Presets[ObjectId.DiabloSeal1] = new Point(1100, 1000);
        bot.Presets[ObjectId.DiabloSeal5] = new Point(1300, 1000);
        bot.Presets[ObjectId.DiabloSeal3] = new Point(1200, 1000);
        bot.Presets[ObjectId.DiabloStartPoint] = Star;
        bot.Show(
            new GameObject { Id = new UnitId(51), Class = ObjectId.DiabloSeal1, Position = new Point(1100, 1000) },
            new GameObject { Id = new UnitId(52), Class = ObjectId.DiabloSeal5, Position = new Point(1300, 1000) },
            new GameObject { Id = new UnitId(53), Class = ObjectId.DiabloSeal3, Position = new Point(1200, 1000) });
        bot.OnUse = used =>
        {
            var (kind, superUnique) = used switch
            {
                ObjectId.DiabloSeal1 => (MonsterId.VenomLord, 36),
                ObjectId.DiabloSeal5 => (MonsterId.StormCaster, 38),
                _ => (MonsterId.OblivionKnight, 37),
            };
            // (One still alive stays where it is.)
            bot.Put("Monsters", new List<Monster>
            {
                Unit(kind, new Point(bot.Player().Position.X + 5, bot.Player().Position.Y), MonsterType.SuperUnique, id: (uint)(60 + superUnique), superUnique: superUnique),
            }.Concat(bot.ReadMonsters().Where(m => m.SuperUniqueId is { } row && row != superUnique)).ToList());
        };
    }

    private static Monster Unit(MonsterId kind, Point at, MonsterType type = MonsterType.Unique, uint id = 9, int? superUnique = null) => new()
    {
        Id = new UnitId(id),
        Class = kind,
        Position = at,
        Type = type,
        SuperUniqueId = superUnique,
        Stats = new StatList([new Stat(StatId.Life, Monster.FullLife)]),
    };

    [Fact]
    public void A_seals_boss_is_waited_for_with_the_dead_between_the_character_and_the_seal()
    {
        var seal = new Point(100, 100);
        // (Two dead together, one far from them: the two; one alone is no ground to wait behind.)
        Point heart = new(110, 100);
        Assert.Equal(heart, DiabloSealsTactic.AmongTheDead([new Point(140, 140), heart, new Point(112, 102)]));
        Assert.Null(DiabloSealsTactic.AmongTheDead([heart]));
        Assert.Null(DiabloSealsTactic.AmongTheDead([]));
        // Behind them, seen from the seal; neither beside the seal nor among them nor out of a cast's reach.
        Assert.True(DiabloSealsTactic.BehindTheDead(new Point(120, 100), heart, seal));
        Assert.False(DiabloSealsTactic.BehindTheDead(new Point(100, 100), heart, seal));
        Assert.False(DiabloSealsTactic.BehindTheDead(new Point(114, 100), heart, seal));
        Assert.False(DiabloSealsTactic.BehindTheDead(new Point(130, 100), heart, seal));
    }

    [Fact]
    public void A_seal_boss_immune_to_all_the_character_casts_and_to_lightning_is_not_fought()
    {
        Assert.True(D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic.NotToFight(true, 100, 0));
        Assert.False(D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic.NotToFight(true, 75, 2)); // (Static Field takes them down, the mercenary kills)
        Assert.False(D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic.NotToFight(false, 100, 6));
        Assert.True(D2Dotnet.Automation.Quests.Act4.DiabloSealsTactic.NotToFight(true, 75, 6)); // (six guards as immune: run4039 23:23:10)
    }

    // (Off to Normal's shops with Diablo dead and Tyrael's portal not taken: Diablo to kill again; run4069 07:22:45, 25 December 2026.)
    [Fact]
    public void The_game_Diablo_died_in_is_kept_until_the_character_has_been_in_Harrogath()
    {
        var reached = false;
        var progress = new ChaosSanctuaryProgress { HarrogathReached = () => reached };
        Assert.False(progress.KeepsGame);
        progress.Open.Add(ObjectId.DiabloSeal3);
        progress.DiabloDead = true;
        Assert.True(progress.KeepsGame);
        reached = true;
        Assert.False(progress.KeepsGame);
    }

    // (Off to the Countess with Mephisto dead and the Hell Gate not taken: Mephisto to kill again; run4181 16:51:35, 26 December 2026.)
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void The_game_Mephisto_died_in_is_kept_until_the_Hell_Gate_is_taken(bool dead, bool beenThere, bool kept)
    {
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(new D2Dotnet.Automation.Town.PortalTracker(),
            new D2Dotnet.Automation.Survival.RetreatOptions(), new ChaosSanctuaryProgress())
            { MephistoDead = () => dead, PandemoniumFortressReached = () => beenThere };
        // (Nor is gold farmed first: off to Nightmare for the mercenary's price 34 s after Mephisto fell; run4373 19:39:35, 28 December 2026.)
        Assert.Equal((kept, kept), (worth.Now, worth.BossBeforeGold(onlyMercenaryHurts: false)));
    }

    // (Off for gold with the second of Baal's waves half beaten, the portal back given up: run4286 00:21:43, 28 December 2026.)
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_game_is_kept_while_Baal_s_waves_are_under_way(bool waves)
    {
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(new D2Dotnet.Automation.Town.PortalTracker(),
            new D2Dotnet.Automation.Survival.RetreatOptions(), new ChaosSanctuaryProgress()) { WavesUnderWay = () => waves };
        Assert.Equal((waves, waves, waves), (worth.Now, worth.BossWaits, worth.BossBeforeGold(onlyMercenaryHurts: true)));
    }

    // (Off for gold and then to the Countess with all but two of the High Council dead: run4582 09:48:27-09:54:02, 31 December 2026.)
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)] // none of them dead: a new game loses nothing
    [InlineData(true, false, false)] // nobody left
    public void The_game_is_kept_while_some_of_the_High_Council_are_dead_and_others_live(bool fell, bool lives, bool kept)
    {
        var (killed, sightings) = (new D2Dotnet.Automation.World.TargetBlacklist(new FakeQuestBot(AreaId.Travincal).Clock), new D2Dotnet.Automation.World.MonsterSightings());
        if (fell)
            killed.NoteKilled(AreaId.Travincal, MonsterId.CouncilMember2);
        if (lives)
            sightings.Read([new Monster { Id = new UnitId(7), Class = MonsterId.CouncilMember, Position = new Point(100, 100), Stats = new StatList([new Stat(StatId.Life, 1000)]) }]);
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(new D2Dotnet.Automation.Town.PortalTracker(), new D2Dotnet.Automation.Survival.RetreatOptions(),
            new ChaosSanctuaryProgress()) { SomeOfThemFell = () => D2Dotnet.Automation.Quests.Act3.CouncilTactic.SomeFell(killed, sightings) };
        Assert.Equal((kept, kept, kept, false), (worth.Now, worth.BossWaits, worth.BossBeforeGold(onlyMercenaryHurts: false), worth.BossBeforeGold(onlyMercenaryHurts: true)));
        // (A fight in which none falls any more may still be drawn anew.)
        Assert.False(worth.FightUnderWay);
    }

    // (Off to Normal's shops with Andariel at 56 % and the portal to it open; run4076 09:11:11, 25 December 2026.)
    [Theory]
    [InlineData(AreaId.CatacombsLevel4, true)]
    [InlineData(AreaId.DurielsLair, true)]
    [InlineData(AreaId.BlackMarsh, false)]
    public void The_game_is_kept_while_a_portal_stands_by_a_boss(AreaId left, bool kept)
    {
        var portal = new D2Dotnet.Automation.Town.PortalTracker();
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(portal, new D2Dotnet.Automation.Survival.RetreatOptions(), new ChaosSanctuaryProgress());
        Assert.False(worth.Now);
        portal.Remember(left);
        Assert.Equal(kept, worth.Now);
        portal.Forget();
        Assert.False(worth.Now);
    }

    private sealed class Errand() : Goals.GoalFakes.StepActivity("Tyrael's reward", QuestId.Act4TerrorsEnd), D2Dotnet.Automation.Activities.IQuestActivity
    {
        bool D2Dotnet.Automation.Activities.IQuestActivity.IsErrand => true;
    }

    // (Out of the River of Flame for mana and off to the Countess, its cleared way lost with the game; run4114 20:58:22, 25 December 2026.)
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task The_game_is_kept_while_a_portal_leads_back_to_a_quest_broken_off(bool quest, bool kept)
    {
        var portal = new D2Dotnet.Automation.Town.PortalTracker();
        var worth = new D2Dotnet.Automation.Goals.GameWorthKeeping(portal, new D2Dotnet.Automation.Survival.RetreatOptions(), new ChaosSanctuaryProgress());
        var preparation = new GameAgentFakes.FakePreparation();
        var handler = new D2Dotnet.Automation.Goals.NeedTownInterruptHandler(preparation, preparation) { Portal = portal };
        D2Dotnet.Automation.Activities.IActivity activity = quest ? new Goals.GoalFakes.StepActivity("Terror's End", QuestId.Act4TerrorsEnd) : new Errand();
        portal.Remember(AreaId.CityOfTheDamned); // (a level no boss is fought in by coming back)
        await handler.HandleAsync(new D2Dotnet.Automation.World.NeedTownException("Mana is at 4%"),
            new D2Dotnet.Automation.Goals.InterruptContext(activity, null!, null!));
        Assert.Equal(kept, worth.Now);
        // Home by another portal, the quest done, or back through this one: free to leave.
        portal.Remember(AreaId.CityOfTheDamned);
        Assert.False(worth.Now);
    }

    // (Off to the tombs for a sword's gold with four seals open; run4007 14:48:13, 24 December 2026.)
    [Fact]
    public void The_way_to_Diablo_is_under_way_from_the_first_seal_to_their_death_or_the_next_game()
    {
        var progress = new ChaosSanctuaryProgress();
        Assert.False(progress.UnderWay);
        progress.Open.Add(ObjectId.DiabloSeal3);
        Assert.True(progress.UnderWay);
        progress.DiabloDead = true;
        Assert.False(progress.UnderWay);
        Assert.False(progress.KeepsGame);
        progress.ForgetGame();
        progress.Open.Add(ObjectId.DiabloSeal1);
        Assert.True(progress.UnderWay);
    }
}
