using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.World;
using D2Dotnet.Maps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Data;
using D2Dotnet.Files;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>
/// Stage 38 of the architecture's migration: the town's services moved into <c>D2Dotnet.Automation.Town</c> (Shop.cs,
/// StashPanel.cs, TownChores' gold, repair and identify, HoradricCube and RuneUpgrades, verbatim). The decisions they
/// make without a click are pinned here: what the restock plan wants (the belt's layout by class and the boss ahead, the
/// spares, the mana missing, the antidotes and thawings, the surplus column, a rejuvenation to make), the gold moved at
/// the stash and the gold a purchase needs, when a repair is tried, the next rune upgrade and the stash's room, what is
/// identified and where Cain is, and that the SampleBot's old members forward to the moved ones with the same numbers.
/// </summary>
public sealed class TownServicesTests
{
    // ---- ProfileRestockPlan ----

    [Theory]
    [InlineData(CharacterClass.Sorceress, "Healing Healing Mana Mana")]
    [InlineData(CharacterClass.Necromancer, "Healing Healing Mana Mana")]
    [InlineData(CharacterClass.Warlock, "Healing Healing Mana Mana")]
    // (Stage 44: the Paladin's Hammerdin lives on mana, HammerdinProfileTests; stage 48: the Druid's Wind Druid too,
    // WindDruidProfileTests; stage 49: the Assassin's Trap Assassin too, TrapsinProfileTests; 20 December 2026: the War Cry
    // Barbarian too, WarCryBarbProfileTests.)
    [InlineData(CharacterClass.Barbarian, "Healing Healing Mana Mana")]
    public void The_belt_gives_a_caster_two_mana_columns(CharacterClass characterClass, string layout)
    {
        var (plan, _, _) = Plan(characterClass, AreaId.KurastDocks);
        Assert.Equal(layout, string.Join(" ", plan.BeltLayout()));
        Assert.True(plan.UsesMana(characterClass));
    }

    [Fact]
    public void Andariel_ahead_gives_the_last_column_to_antidotes_and_four_of_them()
    {
        var (plan, game, _) = Plan(CharacterClass.Sorceress, AreaId.RogueEncampment);
        // (Not before the quest before them is done: the column is mana's until then.)
        Assert.Equal("Healing Healing Mana Mana", string.Join(" ", plan.BeltLayout()));
        game.Quests[QuestId.Act1ToolsOfTheTrade] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(4, plan.Antidotes());
        Assert.Equal(0, plan.Thawings());
        // (The column theirs while any is carried, in the bag or the belt.)
        Assert.Equal("Healing Healing Mana Mana", string.Join(" ", plan.BeltLayout()));
        game.Inventory = new Inventory { Items = [Carried(ItemId.AntidotePotion, ItemTypeCode.AntidotePotion, 0, 0)] };
        Assert.Equal("Healing Healing Mana Antidote", string.Join(" ", plan.BeltLayout()));
    }

    // (Five full rejuvenations bought and then off for gold: run4288 00:36:50, 28 December 2026.)
    [Theory]
    [InlineData(39_000, 17_419, 13_000)]
    [InlineData(21_000, 17_419, 3_581)]
    [InlineData(12_568, 17_419, 0)]
    [InlineData(12_000, 0, 4_000)]
    public void The_cube_s_potions_leave_the_next_visit_its_gold(int purse, int kept, int spent) => Assert.Equal(spent, RestockService.GoldForTheCube(purse, kept));

    [Fact]
    public void Andariel_dead_is_two_antidotes_and_the_class_s_layout()
    {
        var (plan, game, _) = Plan(CharacterClass.Sorceress, AreaId.RogueEncampment);
        game.Quests[QuestId.Act1SistersToTheSlaughter] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(2, plan.Antidotes());
        Assert.Equal("Healing Healing Mana Mana", string.Join(" ", plan.BeltLayout()));
    }

    [Fact]
    public void Duriel_next_gives_the_last_column_to_thawings_and_four_of_them()
    {
        var (plan, game, _) = Plan(CharacterClass.Sorceress, AreaId.LutGholein);
        game.Quests[QuestId.Act2RadamentsLair] = QuestStatus.UpdateQuestLogCompleted;
        // (Not before the Summoner is done: carried for all of Act 2 they took a column and four cells.)
        Assert.Equal(0, plan.Thawings());
        game.Quests[QuestId.Act2TheSummoner] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(4, plan.Thawings());
        // (Drunk, their column stayed empty in the fight: run4230 07:28:28, 27 December 2026.)
        Assert.Equal("Healing Healing Mana Mana", string.Join(" ", plan.BeltLayout()));
        game.Inventory = new Inventory { Belt = new Belt { Items = [InBelt(ItemId.ThawingPotion, ItemTypeCode.ThawingPotion, 3)] } };
        Assert.Equal("Healing Healing Mana Thawing", string.Join(" ", plan.BeltLayout()));
    }

    // (Mephisto's freezing bolt took 72 % of Kessra's life at 17 % cold resistance: run4098 15:42:16, 25 December 2026.)
    [Theory]
    [InlineData(17, 4, AreaId.KurastDocks, QuestId.Act3TheBlackenedTemple, QuestId.Act3TheGuardian)]
    [InlineData(60, 0, AreaId.KurastDocks, QuestId.Act3TheBlackenedTemple, QuestId.Act3TheGuardian)]
    [InlineData(17, 4, AreaId.Harrogath, QuestId.Act5RescueOnMountArreat, QuestId.Act5PrisonOfIce)]
    [InlineData(60, 0, AreaId.Harrogath, QuestId.Act5RescueOnMountArreat, QuestId.Act5PrisonOfIce)]
    public void Cold_ahead_gives_the_last_column_to_thawings_while_it_still_bites(int coldResistance, int thawings, AreaId town, QuestId before, QuestId cold)
    {
        var (plan, game, _) = Plan(CharacterClass.Assassin, town);
        game.Player = game.Player! with { Stats = new StatList([.. game.Player!.Stats.Where(s => s.Id != StatId.ColdResist), new Stat(StatId.ColdResist, coldResistance)]) };
        Assert.Equal(0, plan.Thawings());
        game.Quests[before] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(thawings, plan.Thawings());
        game.Quests[cold] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(0, plan.Thawings());
    }

    // (A Heirophant's Blizzards at Travincal in Hell killed Ysmira at -37 %: run4218 04:37:01, 27 December 2026.)
    [Theory]
    // (And Baal's cold mages at -13 %: run4281 22:36:17, the same day.)
    [InlineData(-37, 4, AreaId.KurastDocks, QuestId.Act3LamEsensTome)]
    [InlineData(17, 0, AreaId.KurastDocks, QuestId.Act3LamEsensTome)]
    [InlineData(-13, 4, AreaId.Harrogath, QuestId.Act5RiteOfPassage)]
    [InlineData(17, 0, AreaId.Harrogath, QuestId.Act5RiteOfPassage)]
    // (One drunk gives 50 for half a minute: the rest of their column was drunk empty in town; run4286 00:20:54, 28 December 2026.)
    [InlineData(37, 4, AreaId.Harrogath, QuestId.Act5RiteOfPassage, true)]
    public void Travincal_or_Baal_ahead_asks_for_thawings_only_where_cold_does_more_than_it_should(int coldResistance, int thawings, AreaId town, QuestId before, bool drunk = false)
    {
        var (plan, game, _) = Plan(CharacterClass.Sorceress, town);
        game.Player = game.Player! with { Stats = new StatList([.. game.Player!.Stats.Where(s => s.Id != StatId.ColdResist), new Stat(StatId.ColdResist, coldResistance)]), States = drunk ? [StateId.Thawing] : [] };
        Assert.Equal(0, plan.Thawings());
        game.Quests[before] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(thawings, plan.Thawings());
    }

    [Theory]
    [InlineData(2, 1, false)] // one left of two: with the next walk there
    [InlineData(2, 0, true)]
    [InlineData(4, 2, true)] // a boss ahead asks for four
    [InlineData(4, 3, false)] // and three are left (run4578 08:45:03, 31 December 2026)
    [InlineData(4, 4, false)]
    [InlineData(0, 0, false)]
    public void A_second_seller_is_walked_to_only_for_what_has_run_out_or_a_boss_ahead_asks_for(int planned, int had, bool worth) =>
        Assert.Equal(worth, RestockService.WorthTheWalk(planned, had));

    // (Ormus never has any, and Alkor in the same town does.)
    [GoldenFact]
    public void What_the_towns_potion_seller_never_has_is_bought_from_another_there()
    {
        var supply = GoldenGame.Install!.Data.ShopSupply;
        foreach (var kind in new[] { ItemId.ThawingPotion, ItemId.AntidotePotion, ItemId.StaminaPotion })
        {
            Assert.Equal(MonsterId.Alkor, RestockService.AnotherSeller(supply, AreaId.KurastDocks, kind));
            foreach (var town in new[] { AreaId.RogueEncampment, AreaId.LutGholein, AreaId.PandemoniumFortress, AreaId.Harrogath })
                Assert.Null(RestockService.AnotherSeller(supply, town, kind)); // (their potion sellers have them)
        }
    }

    [GoldenFact]
    public void Who_casts_cold_is_read_from_the_skills_and_what_their_missiles_break_into()
    {
        var monsters = GoldenGame.Install!.Data.Monsters;
        Assert.True(monsters.Find(MonsterId.Mephisto)!.CastsCold);
        // (Who stuns: by Smite, by the blow's own element; a Zealot does not.)
        Assert.True(monsters.Find(MonsterId.Mauler)!.Stuns);
        Assert.True(monsters.Find(MonsterId.Duriel)!.Stuns);
        Assert.All(monsters.Where(m => m.Code.StartsWith("zealot", StringComparison.Ordinal)), m => Assert.False(m.Stuns));
        Assert.All(monsters.Where(m => m.Code.StartsWith("cantor", StringComparison.Ordinal)), m => Assert.True(m.CastsCold));
        Assert.All(monsters.Where(m => m.Code.StartsWith("zealot", StringComparison.Ordinal)), m => Assert.False(m.CastsCold));
    }

    // (What the potions of 20 to 150 give a Sorceress, and a Barbarian.)
    [Theory]
    [InlineData(93, 200, 2)] // a young pool: the plain one fills it
    [InlineData(113, 200, 2)]
    [InlineData(150, 200, 3)]
    [InlineData(600, 200, 3)] // none is too strong
    [InlineData(12, 200, 0)]
    [InlineData(93, 100, 3)]
    public void No_stronger_mana_potion_is_bought_than_the_pool_has_use_for(int pool, int share, int kind) =>
        Assert.Equal(kind, RestockService.EnoughFor([.. new[] { 20, 40, 80, 150 }.Select(a => a * share / 100.0)], pool));

    // (Three missing beside Diablo with 5,977 gold: Light ones were bought, priced as a whole belt; run3879 22:24:02.)
    [Theory]
    [InlineData(3, 5977, 3)]
    [InlineData(11, 5977, 2)]
    [InlineData(11, 3000, 1)]
    [InlineData(11, 300, 0)]
    [InlineData(0, 100, 0)]
    public void The_strongest_potion_is_bought_whose_missing_ones_cost_a_third_of_the_gold(int missing, int gold, int kind) =>
        Assert.Equal(kind, RestockService.StrongestFor([30, 75, 125, 250], missing, gold));

    // (Nine mana potions bought for the cube counted as the trip's eight spares, and the cube took them all: Thornwyn was out of
    // mana three and a half minutes later, run3858 17:08:58-17:12:02, 22 December 2026.)
    [Fact]
    public void The_cube_takes_only_what_is_carried_beyond_the_trip_s_spares_the_cheapest_first()
    {
        Item Mana(ItemId kind, uint id) => new() { Id = new UnitId(id), Class = kind, Location = ItemLocation.Inventory, Info = new ItemInfo(kind, ItemKind.Misc, "", "", "", "", "", "", ItemTypeCode.ManaPotion, 1, 1, 0, 0) };
        List<Item> carried = [Mana(ItemId.LightManaPotion, 1), Mana(ItemId.MinorManaPotion, 2), Mana(ItemId.LightManaPotion, 3), Mana(ItemId.MinorManaPotion, 4), Mana(ItemId.LightManaPotion, 5)];
        Assert.Empty(RestockService.BeyondTheSpares(carried, PotionType.Mana, 8));
        Assert.Equal([ItemId.MinorManaPotion, ItemId.MinorManaPotion, ItemId.LightManaPotion], RestockService.BeyondTheSpares(carried, PotionType.Mana, 2).Select(i => i.Class));
        Assert.Equal(5, RestockService.BeyondTheSpares(carried, PotionType.Mana, 0).Count);
        Assert.Empty(RestockService.BeyondTheSpares(carried, PotionType.Healing, 0));
    }

    [Theory]
    [InlineData(3200, 16, 100, false)] // potions first
    [InlineData(4800, 16, 100, true)]
    [InlineData(8700, 16, 200, false)] // Harrogath, its siege not lifted; run4009 15:10:07
    public void A_whole_tome_of_scrolls_takes_a_third_of_the_gold_at_most(int gold, int scrolls, int price, bool filled) =>
        Assert.Equal(filled, ShopService.FillsTome(gold, scrolls, price));

    // (Five portals opened in 20 s of the Durance, and none for the fight after; run4362 17:18:12-17:19:03, 28 December 2026.)
    [Theory]
    [InlineData(false, false, 8, 4, 8)]
    [InlineData(false, true, 8, 4, 20)]
    [InlineData(true, false, 16, 8, 20)]
    public void The_tome_is_kept_full_where_the_portal_is_brought_along(bool along, bool usedUp, int filledBelow, int goneForBelow, int filledTo) =>
        Assert.Equal((filledBelow, goneForBelow, filledTo), (RestockService.FilledBelow(along), RestockService.GoneForBelow(along), RestockService.FilledTo(along, usedUp)));

    // (Eight portals, five of them opened in half a minute of the Jail, and none for the fight that ended the hunt; run4379 21:20:59, 28 December 2026.)
    [Theory]
    [InlineData(6500, 3, true, 17)]
    [InlineData(6500, 8, true, 0)]
    [InlineData(900, 3, true, 5)]
    [InlineData(6500, 3, false, 5)]
    [InlineData(6500, 4, false, 0)]
    public void A_hunt_for_gold_sets_out_with_a_full_tome_where_the_portal_is_brought_along(int gold, int carried, bool along, int bought) =>
        Assert.Equal(bought, RestockService.ForTheHunt(gold, carried, along));

    // (Misc.txt's costs. A way home to the healer costs a scroll of 100.)
    [Theory]
    [InlineData(Difficulty.Normal, false)]
    [InlineData(Difficulty.Nightmare, true)]
    [InlineData(Difficulty.Hell, true)]
    public void A_hunt_for_gold_buys_no_potion_dearer_than_the_way_home_to_the_healer(Difficulty difficulty, bool tooDear) =>
        Assert.Equal(tooDear, RestockService.TooDearForAHunt(difficulty, id => id switch
        {
            ItemId.SuperHealingPotion => 500,
            ItemId.GreaterHealingPotion => 250,
            ItemId.HealingPotion => 125,
            _ => 30,
        }));

    // (One potion in eight trips from Baal's throne room, all the gold kept for a repair just made: run4280 22:09:00, 27 December 2026.)
    [Theory]
    [InlineData(1, 0)]
    [InlineData(0.75, 2265)]
    [InlineData(0, 9060)]
    public void Potions_leave_as_much_of_a_repair_s_price_as_what_is_worn_is_worn_down(double lowestDurability, int kept) =>
        Assert.Equal(kept, ShopService.KeptFor(9060, lowestDurability));

    [Theory]
    // Room for all: every spare kept.
    [InlineData(8, 0, 0, 16, 0)]
    // The spares in the bag already: three of them go into the cube.
    [InlineData(8, 8, 0, 5, 3)]
    // None carried and ten cells: two spares kept, six cells for the cube, its gem and one over.
    [InlineData(8, 0, 0, 10, 6)]
    // No room even so: the spares, as ever.
    [InlineData(8, 8, 0, 4, 0)]
    public void Spares_make_room_for_a_rejuvenation_from_the_cube(int spares, int healing, int mana, int cells, int without) =>
        Assert.Equal((without, 0), RestockService.SparesForTheCube((spares, healing), (0, mana), cells, manaToo: false));

    [Theory]
    // (Before Duriel, run4021 19:50:12, 24 December 2026.) Room for ten, four healing spares and the cube's eight cells to come: a column.
    [InlineData(12, 10, 0, 12, 4)]
    // Nothing for the cube: the healing spares keep their column.
    [InlineData(12, 15, 0, 4, 11)]
    // Nothing else to come, or room for all: every one.
    [InlineData(12, 15, 0, 0, 12)]
    [InlineData(8, 30, 0, 12, 8)]
    // A column carried already, and no room beside the others: none.
    [InlineData(8, 6, 4, 12, 0)]
    // Less room than a column.
    [InlineData(8, 2, 0, 4, 2)]
    [InlineData(8, -1, 0, 0, 0)]
    public void Mana_spares_leave_room_for_the_healing_ones_and_the_cube_s(int wanted, int room, int carried, int others, int bought) =>
        Assert.Equal(bought, RestockService.ManaSpares(wanted, room, carried, others));

    [Theory]
    // (Between two rounds with Diablo: run3970 00:55:53, 24 December 2026.) Ten cells, one mana potion carried of eight spares.
    [InlineData(1, 10, true, 8, 5)]
    // On a trip of its own the mana spares stay.
    [InlineData(1, 10, false, 0, 0)]
    // Those carried go into the cube, and none is bought.
    [InlineData(8, 5, true, 8, 3)]
    // Room for all.
    [InlineData(8, 20, true, 0, 0)]
    public void Between_two_rounds_mana_spares_make_room_for_it_too(int mana, int cells, bool back, int healingLess, int manaLess) =>
        Assert.Equal((healingLess, manaLess), RestockService.SparesForTheCube((8, 0), (8, mana), cells, back));

    [Theory]
    [InlineData(4, 40000, 0, 4000, 4)]
    // A third of what is left each time, and nothing of what the next visit needs.
    [InlineData(4, 20000, 0, 4000, 3)]
    [InlineData(4, 40000, 33000, 4000, 1)]
    [InlineData(4, 11000, 0, 4000, 0)]
    [InlineData(0, 40000, 0, 4000, 0)]
    public void As_many_gems_are_fetched_at_once_as_there_is_gold_for_the_potions(int wanted, int purse, int kept, int price, int brews) =>
        Assert.Equal(brews, RestockService.BrewsAffordable(wanted, purse, kept, price));

    [Theory]
    [InlineData(4, 3, 1, 3)] // (two mana potions carried: all three healing ones fit)
    [InlineData(6, 3, 3, 3)]
    [InlineData(5, 3, 3, 2)]
    [InlineData(2, 3, 3, 0)]
    public void The_cube_s_healing_potions_leave_room_for_its_mana_potions(int cells, int healing, int mana, int bought) =>
        Assert.Equal(bought, RestockService.HealingForTheCube(cells, healing, mana));

    [Fact]
    public void The_potions_wanted_are_the_belt_s_free_slots_and_none_for_the_inventory()
    {
        var (plan, game, _) = Plan(CharacterClass.Sorceress, AreaId.KurastDocks);
        game.Inventory = new Inventory { Belt = new Belt { Equipped = ItemId.Belt, Items = [InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 0)] } };
        // A belt of 3 rows (12 slots) with one potion.
        Assert.Equal((11, 0), plan.PotionsWanted());
    }

    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void A_mercenary_with_them_has_a_belt_column_of_healing_potions_carried_for_them(CharacterClass characterClass)
    {
        // (run2783: the belt alone fed them both, and in the Chaos Sanctuary it was empty with their life at 46%.)
        var (plan, game, _) = Plan(characterClass, AreaId.PandemoniumFortress);
        game.Inventory = new Inventory { Belt = new Belt { Equipped = ItemId.Belt } };
        // (A melee build carries a column of its own besides: ProfileRestockPlan.MeleeSpareHealing.)
        var own = ((IRestockPlan)plan).SpareHealing;
        game.Monsters.Add(new Monster { Id = new UnitId(9), Class = MonsterId.Act5Hireling1Hand, Position = new Point(1, 1) });
        Assert.Equal(own + ProfileRestockPlan.MercenarySpareHealing, plan.PotionsWanted().Spare);
        Assert.Equal(own + ProfileRestockPlan.MercenarySpareHealing, ((IRestockPlan)plan).SpareHealing);
        game.Inventory = game.Inventory with { Items = [Carried(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 0, 0)] };
        Assert.Equal(own + ProfileRestockPlan.MercenarySpareHealing - 1, plan.PotionsWanted().Spare);
        game.Monsters.Clear();
        Assert.Equal(Math.Max(0, own - 1), plan.PotionsWanted().Spare);
    }

    /// <summary>
    /// The belt's mana columns follow what the character drinks: back full while the healing ran out, one turns to healing (one always
    /// stays); back nearly empty of mana, it turns back. (run3536 12:54:20: 8 Super Mana Potions untouched, no healing left.)
    /// </summary>
    [Theory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Necromancer)]
    public void Mana_columns_that_come_back_full_while_the_healing_ran_out_turn_to_healing_and_back(CharacterClass characterClass)
    {
        var (plan, _, _) = Plan(characterClass, AreaId.PandemoniumFortress);
        var rows = new Belt { Equipped = ItemId.Belt }.Rows;
        static IEnumerable<int> Slots(int rows, params int[] columns) => Enumerable.Range(0, rows).SelectMany(r => columns.Select(c => r * 4 + c));
        Belt With(int healing, int mana) => new()
        {
            Equipped = ItemId.Belt,
            Items = [.. Slots(rows, 2, 3).Take(mana).Select(s => InBelt(ItemId.SuperManaPotion, ItemTypeCode.ManaPotion, s)),
                .. Slots(rows, 0, 1).Take(healing).Select(s => InBelt(ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion, s))],
        };
        Assert.Null(plan.Observe(With(healing: 2 * rows, mana: 2 * rows)));
        Assert.Null(plan.Observe(With(healing: 2 * rows - 1, mana: 2 * rows)));
        Assert.NotNull(plan.Observe(With(healing: 0, mana: 2 * rows)));
        Assert.Equal("Healing Healing Healing Mana", string.Join(" ", plan.BeltLayout()));
        Assert.Null(plan.Observe(With(healing: 0, mana: 2 * rows)));
        Assert.Equal(1, plan.ManaColumnsSpared);
        Assert.NotNull(plan.Observe(With(healing: 2 * rows, mana: 0)));
        Assert.Equal("Healing Healing Mana Mana", string.Join(" ", plan.BeltLayout()));
    }

    /// <summary>
    /// The visits weighed together: one fight that burned the mana does not take a healing column from a character who drinks healing all day, and a mana potion
    /// now and then does not keep two columns for mana. (run4393 00:45:09: one healing column beside two of mana, 296 healing potions drunk to 58 of mana.)
    /// </summary>
    [Theory]
    [InlineData(CharacterClass.Druid, 2, 0, "Healing Healing Healing Mana")]
    [InlineData(CharacterClass.Sorceress, 3, 1, "Healing Healing Mana Mana")]
    public void One_fight_that_burned_the_mana_does_not_turn_the_belt_round(CharacterClass characterClass, int healingEachVisit, int manaEachVisit, string layout)
    {
        var (plan, _, _) = Plan(characterClass, AreaId.PandemoniumFortress);
        var rows = new Belt { Equipped = ItemId.Belt }.Rows;
        Belt Back(int healingDrunk, int manaDrunk) => new()
        {
            Equipped = ItemId.Belt,
            Items = [.. Enumerable.Range(manaDrunk, 2 * rows - manaDrunk).Select(s => InBelt(ItemId.SuperManaPotion, ItemTypeCode.ManaPotion, s / 2 * 4 + 2 + s % 2)),
                .. Enumerable.Range(healingDrunk, 2 * rows - healingDrunk).Select(s => InBelt(ItemId.SuperHealingPotion, ItemTypeCode.HealingPotion, s / 2 * 4 + s % 2))],
        };
        for (var visit = 0; visit < 6; visit++)
            plan.Observe(Back(healingEachVisit, manaEachVisit));
        Assert.Equal(PotionType.Mana, plan.LessDrunk);
        Assert.Equal(layout, string.Join(" ", plan.BeltLayout()));
        if (manaEachVisit > 0)
            plan.Observe(Back(0, rows));
        Assert.Equal(PotionType.Mana, plan.LessDrunk);
    }

    /// <summary>
    /// What the character drank, not how full the belt comes back, says which kind gives a column to rejuvenations: a belt refilled
    /// from the bag on the way comes back full of mana after a trip of drinking it (run3644, 17:09 to 17:13: a Warlock with one
    /// column of mana at 1 to 7 % mana through the Ancients' Way).
    /// </summary>
    [Theory]
    [InlineData(CharacterClass.Warlock)]
    [InlineData(CharacterClass.Sorceress)]
    public void The_rejuvenation_column_is_taken_from_what_the_character_drank_less_of_not_what_came_back_fuller(CharacterClass characterClass)
    {
        var scene = new Steps.PanelScene();
        scene.Game.Player = scene.Game.Player! with { Class = characterClass };
        var keys = new KeyBindings { UseBelt = [.. Enumerable.Range(0x31, 4).Select(k => new KeyBinding(new Key((byte)k, 0), default))] };
        var drinker = new PotionDrinker(scene.Game.Reader, scene.Input, () => keys, scene.Clock,
            new InventoryPanel(scene.Game.Reader, scene.Input, () => new KeyBindings(), scene.Clock, HdLayout.Default), scene.Ui);
        var (plain, game, legacy) = Plan(characterClass, AreaId.Harrogath);
        var plan = new ProfileRestockPlan(game.Reader, FakeGame.Heart(() => game.Player!), legacy, legacy.Field, legacy) { Drinker = drinker };
        game.Inventory = game.Inventory with { Items = [Carried(ItemId.FullRejuvenationPotion, ItemTypeCode.RejuvPotion, 0, 0)] };
        for (var i = 0; i < 6; i++)
            drinker.DrinkFromBelt(InBelt(ItemId.GreaterManaPotion, ItemTypeCode.ManaPotion, 3));
        var rows = new Belt { Equipped = ItemId.Belt }.Rows;
        // The belt comes back full of both: refilled from the bag on the way.
        var full = new Belt
        {
            Equipped = ItemId.Belt,
            Items = [.. Enumerable.Range(0, rows * 4).Select(s => s % 4 < 2
                ? InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, s) : InBelt(ItemId.GreaterManaPotion, ItemTypeCode.ManaPotion, s))],
        };
        plan.Observe(full);
        Assert.Equal(PotionType.Healing, plan.LessDrunk);
        Assert.Equal(2, plan.BeltLayout().Count(t => t == PotionType.Mana));
        Assert.Null(plain.LessDrunk);
        // A rejuvenation drunk for its mana says nothing of their life.
        var now = new DateTime(2026, 12, 28, 5, 33, 1, DateTimeKind.Utc);
        drinker.RejuvenatedForMana(now);
        Assert.Equal((now, 0), (drinker.LastRejuvenation, drinker.RejuvenationsDrunkLately(now)));
        drinker.Rejuvenated(now);
        Assert.Equal(1, drinker.RejuvenationsDrunkLately(now));
    }

    private static readonly PotionType[] TwoAndTwo = [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana];

    [Fact]
    public void An_empty_belt_needs_its_layout_and_a_begun_one_more_of_what_its_columns_hold()
    {
        // (3 rows.)
        var needs = BeltNeeds.Of(new Belt { Equipped = ItemId.Belt }, TwoAndTwo);
        Assert.Equal((6, 6), (needs[PotionType.Healing], needs[PotionType.Mana]));

        // A healing column of one, a rejuvenation's of one, a mana column of two in the first place: with the rejuvenations in
        // a mana column (healing, healing, mana, rejuvenation) the empty column is the healing one still missing: 5 healing,
        // 2 rejuvenations, 1 mana.
        var begun = new Belt
        {
            Equipped = ItemId.Belt,
            Items =
            [
                InBelt(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion, 0), InBelt(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion, 4),
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 1), InBelt(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 3),
            ],
        };
        var layout = ProfileRestockPlan.WithRejuvenations(TwoAndTwo);
        needs = BeltNeeds.Of(begun, layout);
        Assert.Equal((5, 2, 1), (needs[PotionType.Healing], needs[PotionType.Rejuvenation], needs[PotionType.Mana]));
        Assert.Equal(begun.Rows * 4 - begun.Items.Count, needs.Values.Sum());
        Assert.Null(BeltNeeds.ColumnToFree(begun, layout));
    }

    [Fact]
    public void A_column_of_a_kind_too_many_is_drunk_empty_for_the_kind_that_lacks_one()
    {
        // Healing in three columns, mana in one, two and two wanted: the shortest healing column goes.
        var belt = new Belt
        {
            Equipped = ItemId.Belt,
            Items =
            [
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 0), InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 4),
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 1), InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 5),
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 2), InBelt(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion, 3),
            ],
        };
        Assert.Equal(2, BeltNeeds.ColumnToFree(belt, TwoAndTwo));
        Assert.Null(BeltNeeds.ColumnToFree(belt, [PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana]));
    }

    // (A rejuvenation drunk at full life for a second column of mana, the first just drunk empty: run4564 02:46:11, 31 December 2026.)
    [Theory]
    [InlineData(true, 3)] // (the healing column too many goes for mana)
    [InlineData(false, null)] // (it is empty now: mana has its column, and the rejuvenations stay)
    public void A_rejuvenation_is_not_drunk_for_a_second_column_of_mana(bool full, int? freed)
    {
        var belt = new Belt
        {
            Equipped = ItemId.Belt,
            Items =
            [
                InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 0), InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 4),
                InBelt(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 1), InBelt(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 2),
                .. full ? new[] { InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 3) } : [],
            ],
        };
        PotionType[] layout = [PotionType.Healing, PotionType.Rejuvenation, PotionType.Mana, PotionType.Mana];
        Assert.Equal(freed, BeltNeeds.ColumnToFree(belt, layout));
        Item mana = Carried(ItemId.GreaterManaPotion, ItemTypeCode.ManaPotion, 0, 0);
        Assert.Equal(full ? [3] : [], D2Dotnet.Automation.Survival.BeltRefiller.ToClear(belt.Items, layout, full ? new HashSet<int> { 2, 3 } : new HashSet<int> { 2 }, [mana]));
    }

    // (run3648 18:10, 19 December 2026: healing in three columns, the fourth empty, no mana bought for Baal's waves.)
    [Fact]
    public void A_column_of_a_kind_too_many_is_drunk_empty_also_beside_an_empty_one_too_few_for_what_lacks()
    {
        var belt = new Belt
        {
            Equipped = ItemId.Belt,
            Items =
            [
                InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 0), InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 4),
                InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 1), InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 2),
                InBelt(ItemId.GreaterHealingPotion, ItemTypeCode.HealingPotion, 6),
            ],
        };
        Assert.Equal(2, BeltNeeds.ColumnsLacking(belt, TwoAndTwo));
        Assert.Equal(1, BeltNeeds.ColumnToFree(belt, TwoAndTwo));
        // One mana column lacking, one empty: the empty one takes it, nothing is drunk.
        Assert.Null(BeltNeeds.ColumnToFree(belt, [PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana]));
        // Two potions drunk for two of mana: only with the gold for both. (A new character with none, run3890, 23 December 2026.)
        int Price(PotionType kind) => kind == PotionType.Mana ? 20 : 30;
        Assert.False(BeltNeeds.PaysToFree(belt, TwoAndTwo, 0, 0, Price));
        Assert.False(BeltNeeds.PaysToFree(belt, TwoAndTwo, 0, 39, Price));
        Assert.True(BeltNeeds.PaysToFree(belt, TwoAndTwo, 0, 40, Price));
        Assert.True(BeltNeeds.PaysToFree(belt, TwoAndTwo, 1, 20, Price));
    }

    [Fact]
    public void A_caster_short_of_mana_potions_with_gold_has_mana_missing()
    {
        var (plan, game, legacy) = Plan(CharacterClass.Sorceress, AreaId.KurastDocks);
        game.Inventory = new Inventory { Gold = 400, StashGold = [100, 0, 0, 0] };
        Assert.True(plan.ManaMissing());
        legacy.NoPotions = true;
        Assert.False(plan.ManaMissing());
        legacy.NoPotions = false;
        game.Inventory = new Inventory { Gold = 499 };
        Assert.False(plan.ManaMissing());
        game.Inventory = new Inventory
        {
            Gold = 5000,
            Items = [],
            Belt = new Belt { Equipped = ItemId.Belt, Items = [.. new[] { 2, 3, 6, 7, 10, 11 }.Select(x => InBelt(ItemId.MinorManaPotion, ItemTypeCode.ManaPotion, x))] },
        };
        Assert.False(plan.ManaMissing());
        // (A War Cry Barbarian lives on mana too, as the Paladin's Hammerdin: short of it with gold.)
        var (barbarian, barbarianGame, _) = Plan(CharacterClass.Barbarian, AreaId.KurastDocks);
        barbarianGame.Inventory = new Inventory { Gold = 5000 };
        Assert.True(barbarian.ManaMissing());
    }

    [Fact]
    public void A_column_of_healing_beyond_the_layout_is_the_surplus_the_shortest_first()
    {
        var (plan, _, _) = Plan(CharacterClass.Sorceress, AreaId.KurastDocks);
        // Healing in all four columns (the layout plans two): the shortest column's bottom potion.
        var belt = new Belt
        {
            Equipped = ItemId.Belt,
            Items =
            [
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 0), InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 4),
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 1), InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 5),
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 2),
                InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 3), InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 7),
            ],
        };
        Assert.Equal(2, plan.Surplus(belt, PotionType.Healing)!.Position.X);
        Assert.Null(plan.Surplus(belt, PotionType.Mana));
        var planned = new Belt { Equipped = ItemId.Belt, Items = [InBelt(ItemId.MinorHealingPotion, ItemTypeCode.HealingPotion, 0)] };
        Assert.Null(plan.Surplus(planned, PotionType.Healing));
    }

    [Fact]
    public void A_rejuvenation_is_wanted_with_the_cube_a_gem_and_room()
    {
        var (plan, game, legacy) = Plan(CharacterClass.Sorceress, AreaId.KurastDocks);
        game.Inventory = new Inventory { Items = [Carried(ItemId.ChippedRuby, "gem0", 0, 0)] };
        Assert.False(plan.WantsCubeRejuvenation());
        legacy.Carried.Add(ItemId.HoradricCube);
        Assert.True(plan.WantsCubeRejuvenation());
        game.Inventory = new Inventory
        {
            Items = [Carried(ItemId.ChippedRuby, "gem0", 0, 0), .. Enumerable.Range(0, 4).Select(i => Carried(ItemId.RejuvenationPotion, ItemTypeCode.RejuvPotion, 1 + i, 0))],
        };
        Assert.Equal(4, plan.RejuvenationsCarried());
        Assert.False(plan.WantsCubeRejuvenation());
        game.Inventory = new Inventory { Items = [Carried(ItemId.Key, "key", 0, 0)] };
        Assert.False(plan.WantsCubeRejuvenation());
    }

    [Fact]
    public void A_gem_in_the_stash_s_stacks_makes_a_rejuvenation_too_and_it_has_a_column_of_the_belt()
    {
        var (plan, game, legacy) = Plan(CharacterClass.Sorceress, AreaId.KurastDocks);
        legacy.Carried.Add(ItemId.HoradricCube);
        PotionType[] plain = [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana];
        PotionType[] kept = [PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Rejuvenation];
        Assert.Equal(plain, plan.BeltLayout());
        game.Inventory = new Inventory { Items = [Carried(ItemId.ChippedRuby, "gem0", 0, 0) with { Location = ItemLocation.StackedStash }] };
        Assert.True(plan.WantsCubeRejuvenation());
        Assert.Equal(plain, plan.BeltLayout()); // (not before it is made: the potions bought for the cube would go into an empty column)
        game.Inventory = new Inventory { Items = [Carried(ItemId.FullRejuvenationPotion, ItemTypeCode.RejuvPotion, 0, 0)] };
        Assert.Equal(kept, plan.BeltLayout());
        Assert.False(InventoryRoom.FitsColumn(game.Inventory.Items[0], PotionType.Healing));
        // With antidotes in the last column a healing one goes as well; one column of each is left alone.
        Assert.Equal([PotionType.Healing, PotionType.Rejuvenation, PotionType.Mana, PotionType.Antidote],
            ProfileRestockPlan.WithRejuvenations([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Antidote]));
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Rejuvenation, PotionType.Mana],
            ProfileRestockPlan.WithRejuvenations([PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana]));
        // The kind the character drank less of gives its column: a caster whose mana ran dry keeps both mana columns.
        Assert.Equal([PotionType.Healing, PotionType.Rejuvenation, PotionType.Mana, PotionType.Mana],
            ProfileRestockPlan.WithRejuvenations([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], PotionType.Healing));
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Rejuvenation],
            ProfileRestockPlan.WithRejuvenations([PotionType.Healing, PotionType.Healing, PotionType.Mana, PotionType.Mana], PotionType.Mana));
        // (One column of a kind is never given.)
        Assert.Equal([PotionType.Healing, PotionType.Healing, PotionType.Rejuvenation, PotionType.Mana],
            ProfileRestockPlan.WithRejuvenations([PotionType.Healing, PotionType.Healing, PotionType.Healing, PotionType.Mana], PotionType.Mana));
        // The carried gem before a stacked one, a chipped one before a standard one.
        Item[] gems = [Carried(ItemId.Ruby, "gem2", 0, 0), Carried(ItemId.ChippedRuby, "gem0", 1, 0) with { Location = ItemLocation.StackedStash }, Carried(ItemId.ChippedTopaz, "gem0", 2, 0)];
        Assert.Equal([ItemId.ChippedTopaz, ItemId.Ruby, ItemId.ChippedRuby], ProfileRestockPlan.RejuvenationGems(gems, null).Select(g => g.Class));
        // Those of a colour kept for a base's sockets last, not never: with nothing else there they make the rejuvenation.
        Assert.Equal([ItemId.ChippedTopaz, ItemId.Ruby, ItemId.ChippedRuby], ProfileRestockPlan.RejuvenationGems(gems, new KeepsRubies()).Select(g => g.Class));
        Assert.Equal([ItemId.Ruby, ItemId.ChippedRuby], ProfileRestockPlan.RejuvenationGems(gems[..2], new KeepsRubies()).Select(g => g.Class));
    }

    private sealed class KeepsRubies : D2Dotnet.Automation.Items.ISocketBases
    {
        public Item? ForLarzuk() => null;

        public bool KeepsGem(ItemId gem) => gem is ItemId.ChippedRuby or ItemId.Ruby;
    }

    [Fact]
    public void A_flight_with_the_mana_gone_buys_a_column_more_for_an_hour()
    {
        var scene = new Steps.PanelScene();
        var after = new PotionDrinker(scene.Game.Reader, scene.Input, () => new KeyBindings(), scene.Clock,
            new InventoryPanel(scene.Game.Reader, scene.Input, () => new KeyBindings(), scene.Clock, HdLayout.Default), scene.Ui);
        var at = new DateTime(2026, 12, 22, 18, 31, 10, DateTimeKind.Utc);
        Assert.Equal(0, after.RanDryLately(PotionType.Mana, at));
        after.RanDry(PotionType.Mana, at);
        Assert.Equal((1, 0), (after.RanDryLately(PotionType.Mana, at.AddMinutes(5)), after.RanDryLately(PotionType.Healing, at.AddMinutes(5))));
        Assert.Equal(0, after.RanDryLately(PotionType.Mana, at.AddMinutes(61)));

        var (_, game, legacy) = Plan(CharacterClass.Druid, AreaId.KurastDocks);
        game.Player = game.Player! with { Stats = new StatList([new Stat(StatId.MaxMana, 90)]) };
        IRestockPlan plan = new ProfileRestockPlan(game.Reader, FakeGame.Heart(() => game.Player!), legacy, legacy.Field, legacy)
        {
            RanDryLately = kind => after.RanDryLately(kind, at.AddMinutes(5)),
        };
        Assert.Equal((8, 8), (plan.SpareMana, plan.MinimumSpareMana));

        // A pool that pays for few casts is a tiny one however much mana it is: eight always, and the dry column where the bag has room.
        IRestockPlan costly = new ProfileRestockPlan(game.Reader, FakeGame.Heart(() => game.Player!), legacy, legacy.Field, legacy)
        {
            RanDryLately = kind => after.RanDryLately(kind, at.AddMinutes(5)), CastsOfAFullPool = _ => 9,
        };
        Assert.Equal((12, 8), (costly.SpareMana, costly.MinimumSpareMana));

        // With an attack that costs no mana beside it, no spares for the small pool, and one column of the belt.
        var mixed = new ProfileRestockPlan(game.Reader, FakeGame.Heart(() => game.Player!), legacy, legacy.Field, legacy) { HasFreeAttack = _ => true };
        Assert.Equal((0, 0), (((IRestockPlan)mixed).SpareMana, ((IRestockPlan)mixed).MinimumSpareMana));
        Assert.Equal(1, mixed.BeltLayout().Count(t => t == PotionType.Mana));

        // Dry twice: a second column where the bag has room.
        after.RanDry(PotionType.Mana, at.AddMinutes(4));
        Assert.Equal((12, 8), (plan.SpareMana, plan.MinimumSpareMana));

        // Ysmira's 152 at level 42 is a small pool still; one over the limit keeps the column for having run dry, room or not.
        // Over the limit too, a build that drank two columns of mana potions lately keeps its spares; one that did not has none.
        foreach (var (drunk, spares) in new[] { (7, (0, 0)), (8, (4, 4)) })
        {
            game.Player = game.Player! with { Stats = new StatList([new Stat(StatId.MaxMana, 250)]) };
            IRestockPlan thirsty = new ProfileRestockPlan(game.Reader, FakeGame.Heart(() => game.Player!), legacy, legacy.Field, legacy) { ManaDrunkLately = () => drunk };
            Assert.Equal(spares, (thirsty.SpareMana, thirsty.MinimumSpareMana));
        }

        foreach (var (mana, spares) in new[] { (152, (12, 8)), (250, (8, 4)) })
        {
            game.Player = game.Player! with { Stats = new StatList([new Stat(StatId.MaxMana, mana)]) };
            Assert.Equal(spares, (plan.SpareMana, plan.MinimumSpareMana));
        }
    }

    // (Met with none beside the belt, and left with Korlic at 17 %: run4274 19:53:50-19:59:23, 27 December 2026.)
    [Theory]
    // (And with every potion gone after four minutes, Korlic at 23 %: run4279 21:17:51-21:22:17, the same day.)
    [InlineData(CharacterClass.Sorceress, true, false, ProfileRestockPlan.SpareHealingForTheAncients, ProfileRestockPlan.SpareManaForTheAncients)]
    [InlineData(CharacterClass.Barbarian, true, false, ProfileRestockPlan.SpareHealingForTheAncients, ProfileRestockPlan.SpareManaForTheAncients)] // their War Cry is paid in mana too
    [InlineData(CharacterClass.Sorceress, false, false, 0, 0)] // Nihlathak first
    [InlineData(CharacterClass.Sorceress, true, true, 0, 0)] // beaten
    public void Columns_of_potions_are_carried_to_the_Ancients_whatever_room_is_left(CharacterClass characterClass, bool next, bool beaten, int spares, int mana)
    {
        var (plan, game, _) = Plan(characterClass, AreaId.Harrogath);
        if (next)
            game.Quests[QuestId.Act5BetrayalOfHarrogath] = QuestStatus.UpdateQuestLogCompleted;
        if (beaten)
            game.Quests[QuestId.Act5RiteOfPassage] = QuestStatus.UpdateQuestLogCompleted;
        Assert.Equal(spares, ((IRestockPlan)plan).MinimumSpareHealing);
        Assert.True(((IRestockPlan)plan).SpareHealing >= spares);
        Assert.Equal(mana, ((IRestockPlan)plan).MinimumSpareMana);
        Assert.True(((IRestockPlan)plan).SpareMana >= mana);
    }

    [Fact]
    public void The_plan_s_numbers_are_the_shop_s_with_no_potion_beside_the_belt()
    {
        IRestockPlan plan = Plan(CharacterClass.Sorceress, AreaId.KurastDocks).Plan;
        Assert.Equal((0, 0, 0, 6, 4), (plan.SpareHealing, plan.SpareMana, plan.MinimumSpareMana, plan.MinKeys, plan.Rejuvenations));
        Assert.Equal((0, 0, 0, 6, 4, 12), (ProfileRestockPlan.SpareHealing, ProfileRestockPlan.SpareMana, ProfileRestockPlan.MinimumSpareMana,
            ProfileRestockPlan.MinKeys, ProfileRestockPlan.Rejuvenations, InventoryRoom.LootRoom));
        Assert.Equal(12_000, GoldService.CarryFloat);
        // (A build that lives on mana with a small pool carries a column's worth beside the belt.)
        var (small, smallGame, _) = Plan(CharacterClass.Amazon, AreaId.LutGholein);
        smallGame.Player = smallGame.Player! with { Stats = new StatList([new Stat(StatId.MaxMana, 45)]) };
        Assert.Equal(2 * ProfileRestockPlan.SmallPoolSpareMana, ((IRestockPlan)small).SpareMana); // (a tiny one twice that)
        smallGame.Player = smallGame.Player! with { Stats = new StatList([new Stat(StatId.MaxMana, 80)]) };
        Assert.Equal(ProfileRestockPlan.SmallPoolSpareMana, ((IRestockPlan)small).SpareMana);
        Assert.Equal(ProfileRestockPlan.SmallPoolSpareMana, ((IRestockPlan)small).MinimumSpareMana); // (room or not: run3861 17:35:44)
        Assert.Equal((2, 12), (D2Dotnet.Automation.Town.CubeUpgrades.Reserve, D2Dotnet.Automation.Town.CubeUpgrades.FullBelow));
    }

    // (A fixed 3,000 kept a new Barbarian of 2,823 gold from buying any potion, run3653 19:06:28, 19 December 2026.)
    [Fact]
    public void The_gold_kept_for_repairs_is_the_most_their_repairs_have_cost_kept_with_them()
    {
        var character = new MainPlayer { Name = "Brakka" };
        var costs = new RepairCosts(FakeGame.Heart(() => character));
        Assert.Equal(0, costs.Reserve());
        costs.Paid(240);
        costs.Paid(90);
        Assert.Equal(240, costs.Reserve());
        // Another character has their own.
        character = character with { Name = "Velmora" };
        Assert.Equal(0, costs.Reserve());
        character = character with { Name = "Brakka" };
        Assert.Equal(240, costs.Reserve());
    }

    // ---- IdentifyService ----

    [Theory]
    [InlineData(2, 20, null, true)]
    [InlineData(2, 20, 25.0, true)]
    [InlineData(2, 20, 5.0, false)] // Cain beside them: for nothing
    [InlineData(2, 1, 25.0, false)]
    [InlineData(9, 20, 25.0, false)] // many: they do them all at once
    public void A_few_finds_are_read_with_the_tome_when_Cain_is_some_way_off(int unknown, int scrolls, double? toCain, bool byTome) =>
        Assert.Equal(byTome, IdentifyService.ByTome(unknown, scrolls, toCain));

    // ---- GoldService ----

    [Theory]
    [InlineData(5_000, 100_000, 50_000, 0)] // the shops take the personal tab's themselves
    [InlineData(5_000, 3_000, 50_000, -4_000)]
    [InlineData(5_000, 3_000, 1_000, -1_000)]
    [InlineData(5_000, 0, 0, 0)]
    [InlineData(12_000, 50_000, 0, 0)]
    [InlineData(20_000, 0, 0, 0)] // not worth the walk
    [InlineData(40_000, 0, 0, 40_000)] // all of it: what the dialog offers
    [InlineData(459_495, GoldService.PersonalMost, 0, 0)] // the personal page full: no walk to it
    [InlineData(459_495, GoldService.PersonalMost - 30_000, 0, 459_495)]
    public void Gold_goes_into_the_stash_once_it_is_much_and_comes_out_only_where_the_shops_do_not_reach(int carried, int personal, int shared, int movement) =>
        Assert.Equal(movement, GoldService.Movement(carried, personal, shared));

    [Fact]
    public void Gold_goes_to_their_own_page_then_to_the_first_shared_page_with_room()
    {
        Assert.Equal(0, GoldService.DepositTab([0, 0, 0, 0]));
        Assert.Equal(1, GoldService.DepositTab([GoldService.PersonalMost, 0, 0, 0]));
        Assert.Equal(3, GoldService.DepositTab([GoldService.PersonalMost, GoldService.PersonalMost, GoldService.PersonalMost - 10_000, 5]));
        Assert.Null(GoldService.DepositTab([GoldService.PersonalMost, GoldService.PersonalMost, GoldService.PersonalMost, GoldService.PersonalMost]));
    }

    [Theory]
    [InlineData(8_622, 0, 8_622)]
    [InlineData(1_000, 50_000, 1_000)]
    [InlineData(83, 50_000, 0)]
    public void Gold_farmed_is_not_carried_back_into_the_field(int carried, int stashed, int movement) =>
        Assert.Equal(movement, GoldService.Movement(carried, stashed, 0, farming: true));

    [Fact]
    public void Gold_comes_out_of_every_tab_that_holds_some_the_personal_one_first()
    {
        // The 1,809 gold of a shared page, counted as theirs and never taken out: all of it, from that page.
        Assert.Equal([(1, 1_809)], GoldService.Sources([0, 1_809, 0, 0], 12_000));
        Assert.Equal([(0, 500), (2, 700)], GoldService.Sources([500, 0, 900, 40], 1_200));
        Assert.Equal([(0, 500), (2, 900), (3, 40)], GoldService.Sources([500, 0, 900, 40], null));
        Assert.Empty(GoldService.Sources([0, 0, 0, 0], null));
    }

    [Theory]
    [InlineData(0, false, false, 1.0, 0)]
    [InlineData(10, false, false, 1.0, 1_000 + 3_000)]
    [InlineData(0, true, false, 1.0, 14 * 300 + 3_000)]
    [InlineData(0, false, true, 1.0, 500 + 3_000)]
    [InlineData(0, false, false, 0.4, 3_000 + 3_000)]
    public void A_purchase_needs_its_cost_and_the_repair_reserve(int potions, bool mana, bool tomes, double durability, int needed) =>
        Assert.Equal(needed, GoldService.NeededForPurchases(potions, mana, tomes, durability, spareMana: 14, repairs: 3_000));

    // (A character whose repairs cost little keeps little back: a new Barbarian of 2,823 gold bought no potion, the fixed
    // 3,000 kept for repairs, run3653 19:06:28, 19 December 2026.)
    [Fact]
    public void A_purchase_keeps_back_what_their_repairs_have_cost() =>
        Assert.Equal(10 * 100 + 40, GoldService.NeededForPurchases(10, false, false, 1.0, spareMana: 14, repairs: 40));

    [Theory]
    [InlineData(false, true, 3_813, true)]
    [InlineData(false, true, 25_230, false)]
    [InlineData(false, false, 3_813, false)]
    [InlineData(true, true, 3_813, false)]
    public void A_dead_mercenary_is_not_asked_about_before_the_gold_for_them_is_there(bool hired, bool dead, int gold, bool waits) =>
        Assert.Equal(waits, MercenaryService.WaitsForGold(hired, dead, gold, 25_230));

    [Theory]
    [InlineData(11_021, true, false)]
    [InlineData(11_021, false, true)]
    [InlineData(9_999, false, false)]
    public void The_shops_are_not_looked_over_while_the_character_saves_up(int gold, bool savingUp, bool looks) =>
        Assert.Equal(looks, BaseHunter.WorthALook(gold, savingUp));

    [Fact]
    public void With_the_stash_full_the_treasure_worth_least_is_sold_though_it_is_the_one_carried()
    {
        Assert.True(StashService.WorthLeast(0, [0, 30, 12]));
        Assert.False(StashService.WorthLeast(13, [0, 30, 12]));
        Assert.False(StashService.WorthLeast(0, []));
    }

    // (A mercenary of 2,430 gold waited for a dearer base with 10,665 there: run3870 19:54:24, 22 December 2026.)
    [Theory]
    [InlineData(3_000, 30_000, 3_000)]
    [InlineData(7_000, 2_700, 0)]
    [InlineData(0, 2_700, 0)]
    public void Gold_is_kept_for_gear_before_the_mercenary_only_when_the_gear_is_the_cheaper(int gear, int mercenary, int kept) =>
        Assert.Equal(kept, MercenaryService.KeptForGear(gear, mercenary));

    [Theory]
    [InlineData(false, false, null, true)]   // cannot wear it, no mercenary
    [InlineData(true, true, false, false)]   // just made, better than what the character wears (a Leaf was once sold so)
    [InlineData(true, false, false, true)]   // worn once, replaced by a better one
    [InlineData(true, false, null, false)]   // perhaps the mercenary's: they are dead now
    [InlineData(false, false, true, false)]  // the mercenary's
    public void A_runeword_is_sold_when_neither_has_a_use_for_it(bool canWear, bool upgrade, bool? mercenaryUpgrade, bool sold) =>
        Assert.Equal(sold, TownSeller.RunewordOfNoUse(canWear, upgrade, mercenaryUpgrade));

    [Theory]
    // (Under 5,000 to spend, 35% of their gold: run 2649 went round five towns with 2,665 to spend, and bought nothing.)
    [InlineData(14_000, false, false)]
    [InlineData(17_770, false, true)]
    [InlineData(40_000, false, true)]
    [InlineData(40_000, true, false)]
    public void The_round_of_every_town_s_shops_waits_for_gold_to_spend(int gold, bool savingUp, bool goes) =>
        Assert.Equal(goes, BaseHunter.WorthTheRound(gold, savingUp));

    // ---- RepairService ----

    // A pair of gloves worn down and a wand of Lower Resist on the weapon swap with 64 of its 67 charges: "repair all" filled those too, for
    // 102,597 gold (run4551 22:54:26).
    [Theory]
    [InlineData(64, true)]
    [InlineData(67, false)]
    public void What_is_worn_down_is_repaired_on_its_own_when_charges_would_be_filled_with_it(int charges, bool byThePiece)
    {
        var gloves = new Item { Id = new UnitId(1), Class = ItemId.LeatherGloves, Location = ItemLocation.Equipped, Position = new Point(10, 0),
            Stats = new StatList([new Stat(StatId.Durability, 5), new Stat(StatId.MaxDurability, 12)]) };
        var wand = new Item { Id = new UnitId(2), Class = ItemId.BoneWand, Location = ItemLocation.Equipped, Position = new Point(11, 0),
            Stats = new StatList([new Stat(StatId.Durability, 1), new Stat(StatId.MaxDurability, 15),
                new Stat(StatId.ItemChargedSkill, (67 << 8) + charges, ((int)SkillId.LowerResist << 6) + 1)]) };
        Assert.Equal((true, false), (RepairService.IsWornDown(gloves), RepairService.IsWornDown(wand)));
        Assert.Equal(byThePiece, RepairService.IsRepairedByThePiece([gloves, wand], RepairService.IsWornDown));
        Assert.Equal(1, new Inventory { Items = [wand] }.LowestDurability());
    }

    // The staff that takes a Paladin past a pack held 15 of its 45 charges after three acts of Hell (run4659, 2 January 2027): one in 270 has Teleport, so it is filled, not replaced.
    [Theory]
    [InlineData(11, 80_000, SkillId.Teleport, 11, true)]
    [InlineData(0, 80_000, SkillId.Teleport, 11, true)]
    // Charges enough, gold for other things first, a wand soon bought again, and in the hands in use.
    [InlineData(15, 80_000, SkillId.Teleport, 11, false)]
    [InlineData(11, 70_000, SkillId.Teleport, 11, false)]
    [InlineData(11, 80_000, SkillId.LowerResist, 11, false)]
    [InlineData(11, 80_000, SkillId.Teleport, 4, false)]
    public void A_staff_of_Teleport_nearly_spent_is_filled_by_the_smith(int charges, int gold, SkillId skill, int hand, bool filled)
    {
        var staff = new Item { Id = new UnitId(1), Class = ItemId.WarStaff, Location = ItemLocation.Equipped, Position = new Point(hand, 0),
            Stats = new StatList([new Stat(StatId.ItemChargedSkill, (45 << 8) + charges, (ushort)(((int)skill << 6) + 1))]) };
        Assert.Equal(filled, RepairService.StaffToFill([staff], gold) is not null);
    }

    [Theory]
    [InlineData(0.4, false, 5_000, 0, -1, true)]
    [InlineData(0.5, false, 5_000, 0, -1, false)]
    [InlineData(0.4, false, 99, 0, -1, false)]
    [InlineData(0.4, false, 5_000, 10, -1, false)]
    [InlineData(0.4, true, 5_000, 10, -1, true)]
    [InlineData(0.4, false, 5_000, 0, 5_000, false)]
    [InlineData(0.4, false, 5_001, 0, 5_000, true)]
    public void A_repair_is_tried_below_half_with_gold_not_locked_and_more_gold_than_at_the_last_failure(double lowest, bool broken, int gold,
        int lockedMinutes, int failedWithGold, bool wanted)
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(wanted, RepairService.Wanted(lowest, broken, gold, now, now.AddMinutes(lockedMinutes), failedWithGold));
    }

    // Bot.RepairsAffordable, moved at stage 69's step 5: more gold than at the last failure, and none while gold farming once
    // the smith has not repaired (the farming read on the field's mode, which the funds requests set).
    [Theory]
    [InlineData(5_000, -1, false, true)]
    [InlineData(5_000, -1, true, true)]
    [InlineData(1_814, 2_030, false, false)]
    [InlineData(2_030, 2_030, false, false)]
    [InlineData(2_031, 2_030, false, true)]
    [InlineData(2_031, 2_030, true, false)]
    [InlineData(0, -1, false, true)]
    public void Repairs_are_affordable_with_more_gold_than_at_the_last_failure_and_not_while_farming_after_one(int gold, int failedWithGold,
        bool farming, bool affordable) =>
        Assert.Equal(affordable, RepairService.Affordable(gold, failedWithGold, farming));

    [Fact]
    public void The_field_mode_s_farming_follows_the_funds_requests()
    {
        var mode = new D2Dotnet.Automation.Survival.FieldMode();
        var funds = new D2Dotnet.Automation.Farming.FundsRequests { FieldMode = mode };
        funds.Request(8_000, "a mercenary");
        Assert.False(mode.Farming);
        funds.BeginFarming();
        Assert.True(mode.Farming && funds.Farming);
        funds.Satisfied();
        Assert.False(mode.Farming || funds.Farming);
    }

    // ---- CubeUpgrades ----

    [Fact]
    public void The_next_upgrade_keeps_the_reserve_and_skips_what_could_not_be_had()
    {
        var owned = new Dictionary<ItemId, int> { [ItemId.TalRune] = 5, [ItemId.ThulRune] = 5, [ItemId.ChippedTopaz] = 1, [ItemId.ChippedRuby] = 5 };
        Assert.Equal(new CubeUpgrade(ItemId.TalRune, null, ItemId.RalRune), CubeUpgrades.Next(owned));
        Assert.Equal(new CubeUpgrade(ItemId.ThulRune, ItemId.ChippedTopaz, ItemId.AmnRune),
            CubeUpgrades.Next(owned, new HashSet<CubeUpgrade> { CubeUpgrades.Next(owned)! }));
        owned[ItemId.TalRune] = 4;
        owned[ItemId.ThulRune] = 4;
        owned[ItemId.ChippedRuby] = 4;
        Assert.Null(CubeUpgrades.Next(owned));
    }

    [Fact]
    public void The_stash_s_free_cells_count_the_personal_tab_only()
    {
        var items = new[]
        {
            Stashed(ItemId.Cap, "helm", 2, 2, ItemLocation.Stash), Stashed(ItemId.ElRune, "rune", 1, 1, ItemLocation.Stash),
            Stashed(ItemId.TalRune, "rune", 1, 1, ItemLocation.StackedStash), Stashed(ItemId.Key, "key", 1, 1, ItemLocation.Inventory),
        };
        Assert.Equal(95, CubeUpgrades.StashFreeCells(items));
    }

    [Fact]
    public void Runes_are_combined_for_room_only_where_that_makes_room()
    {
        // (A page of a hundred single cells, all but ten taken.)
        List<Item> Page(ItemLocation location, int page, ItemId item) =>
            [.. Enumerable.Range(0, 90).Select(i => Stashed(item, "rune", 1, 1, location) with { Id = new UnitId((uint)(1000 * (page + 1) + i)), Page = (byte)page, Position = new Point(i % 10, i / 10) })];
        Inventory Of(int shared, params IEnumerable<Item>[] items) => new() { Items = [.. items.SelectMany(i => i)], SharedStashPages = shared };

        Assert.True(CubeUpgrades.IsCrowded(Of(0, Page(ItemLocation.Stash, 0, ItemId.ElRune))));
        // A shared page is room; so is nothing made by runes that take no cell.
        Assert.False(CubeUpgrades.IsCrowded(Of(1, Page(ItemLocation.Stash, 0, ItemId.ElRune))));
        Assert.Equal(110, CubeUpgrades.FreeCells(Of(1, Page(ItemLocation.Stash, 0, ItemId.ElRune))));
        Assert.False(CubeUpgrades.IsCrowded(Of(0, Page(ItemLocation.Stash, 0, ItemId.Ring), [Stashed(ItemId.ElRune, "rune", 1, 1, ItemLocation.StackedStash)])));
        // Of those on a page and those on the stash's stacks, only what lies on a page. (One gem there, and 39 perfect ones made of the stacks': run4444, 29 December 2026.)
        List<Item> stacks = [.. Enumerable.Range(0, 20).Select(i => Stashed(ItemId.TalRune, "rune", 1, 1, ItemLocation.StackedStash))];
        Assert.Equal(ItemId.ElRune, CubeUpgrades.NextForRoom(Of(0, Page(ItemLocation.Stash, 0, ItemId.ElRune), stacks), _ => 0, new HashSet<CubeUpgrade>())?.Main);
        Assert.Null(CubeUpgrades.NextForRoom(Of(0, [.. Page(ItemLocation.Stash, 0, ItemId.Ring), Stashed(ItemId.ElRune, "rune", 1, 1, ItemLocation.Stash)], stacks), _ => 0, new HashSet<CubeUpgrade>()));
        Assert.Null(CubeUpgrades.NextForRoom(Of(1, Page(ItemLocation.Stash, 0, ItemId.ElRune), stacks), _ => 0, new HashSet<CubeUpgrade>()));
        // Two pages with ten cells free each are room enough.
        Assert.False(CubeUpgrades.IsCrowded(Of(1, Page(ItemLocation.Stash, 0, ItemId.Ring), Page(ItemLocation.SharedStash, 1, ItemId.ElRune))));
    }

    // ---- StashService ----

    [Fact]
    public void The_stash_s_free_place_is_on_free_cells_of_its_10_by_10_grid()
    {
        Assert.NotNull(StashService.FreePlace([], 2, 3));
        var full = Enumerable.Range(0, 10).Select(x => Stashed(ItemId.Cap, "helm", 1, 10, ItemLocation.Stash) with { Position = new Point(x, 0) }).ToList();
        Assert.Null(StashService.FreePlace(full, 1, 1));
        var (x, y) = StashService.FreePlace(full.Take(3).ToList(), 2, 2)!.Value;
        Assert.True(x is >= 3 and <= 8 && y is >= 0 and <= 8, $"{x},{y}");
    }

    // ---- IdentifyService ----

    [Fact]
    public void Magic_rare_set_and_unique_items_not_identified_are_identified()
    {
        var items = new[]
        {
            new Item { Id = new UnitId(1), Class = ItemId.Cap, Quality = ItemQuality.Magic },
            new Item { Id = new UnitId(2), Class = ItemId.Cap, Quality = ItemQuality.Rare, IsIdentified = true },
            new Item { Id = new UnitId(3), Class = ItemId.Cap, Quality = ItemQuality.Normal },
            new Item { Id = new UnitId(4), Class = ItemId.Cap, Quality = ItemQuality.Unique },
            new Item { Id = new UnitId(5), Class = ItemId.Cap, Quality = ItemQuality.Set },
        };
        Assert.Equal([1u, 4u, 5u], IdentifyService.Unknown(items).Select(i => i.Id.Value));
    }

    [Fact]
    public void Cain_is_in_every_town_and_in_the_Rogue_Encampment_once_freed()
    {
        Assert.Null(IdentifyService.CainIn(AreaId.RogueEncampment, cainFreed: false));
        Assert.Equal(TownNpcs.Of(AreaId.RogueEncampment)?.Cain, IdentifyService.CainIn(AreaId.RogueEncampment, cainFreed: true));
        Assert.Equal(TownNpcs.Of(AreaId.LutGholein)?.Cain, IdentifyService.CainIn(AreaId.LutGholein, cainFreed: false));
    }

    // ---- ShopService ----

    [Fact]
    public void The_sellers_are_the_town_s()
    {
        foreach (var town in new[] { AreaId.RogueEncampment, AreaId.LutGholein, AreaId.KurastDocks, AreaId.PandemoniumFortress, AreaId.Harrogath, AreaId.BloodMoor })
        {
            Assert.Equal(TownNpcs.Of(town)?.Potions ?? MonsterId.Akara, ShopService.PotionVendor(town));
            Assert.Equal(TownNpcs.Of(town)?.Smith ?? MonsterId.Larzuk, ShopService.SmithIn(town));
        }

        Assert.Equal(MonsterId.Akara, ShopService.PotionVendor(AreaId.BloodMoor));
        Assert.Equal(MonsterId.Hratli, ShopService.KeyVendor(AreaId.KurastDocks));
    }

    // ---- The seams ----

    [Fact]
    public void The_seams_the_services_borrowed_through_are_gone()
    {
        // (Stage 39: ILegacyItems went, the stash asks the IStashPolicy; stage 69, step 14: ILegacyTownServices and
        // ILegacyMercenary went, the services take the TownServiceRoles, the Traveler, the WaypointRegistry, the act's map
        // and the IGoldRequests.)
        var library = typeof(ShopService).Assembly;
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyTownServices"));
        Assert.Null(library.GetType("D2Dotnet.Automation.Migration.ILegacyMercenary"));
        Assert.True(typeof(IGoldRequests).IsAssignableFrom(typeof(D2Dotnet.Automation.Farming.FundsRequests)));
        Assert.True(typeof(ICarriedItems).IsAssignableFrom(typeof(InventoryKeeper)));
    }

    // ---- Fixture ----

    private static (ProfileRestockPlan Plan, TownGame Game, TownLegacy Legacy) Plan(CharacterClass characterClass, AreaId town)
    {
        var game = new TownGame { Player = new MainPlayer { Class = characterClass, Area = town, IsMainPlayer = true, Name = "Ayla", Stats = new StatList([new Stat(StatId.MaxMana, 300)]) } };
        var legacy = new TownLegacy { Town = town };
        return (new ProfileRestockPlan(game.Reader, FakeGame.Heart(() => game.Player!), legacy, legacy.Field, legacy), game, legacy);
    }

    private static ItemInfo Info(ItemId id, string type, int width, int height) => new(id, ItemKind.Misc, id.ToString(), "", "", "", "", "", type, width, height, 0, 0);

    private static Item InBelt(ItemId id, string type, int slot) =>
        new() { Id = new UnitId(2000 + (uint)slot), Class = id, Info = Info(id, type, 1, 1), Location = ItemLocation.Belt, Position = new Point(slot, slot / 4) };

    private static Item Carried(ItemId id, string type, int x, int y) =>
        new() { Id = new UnitId(3000 + (uint)(y * 10 + x)), Class = id, Info = Info(id, type, 1, 1), Location = ItemLocation.Inventory, Position = new Point(x, y) };

    private static Item Stashed(ItemId id, string type, int width, int height, ItemLocation location) =>
        new() { Id = new UnitId(4000 + (uint)id), Class = id, Info = Info(id, type, width, height), Location = location };

    /// <summary>A game of settable parts: the player, the inventory and the quests.</summary>
    private sealed class TownGame : IGameReadSource
    {
        public MainPlayer? Player { get; set; }

        public Inventory Inventory { get; set; } = new();

        public List<Monster> Monsters { get; } = [];

        public Dictionary<QuestId, QuestStatus> Quests { get; } = [];

        public GameReader Reader { get; }

        public TownGame() =>
            Reader = new GameReader(new GameProcess(new NoMemory()), new GameDatabase(new NoFiles()), default(GameOffsets)) { Source = this };

        public T Read<T>(string read) => (T)(read switch
        {
            "Save" => null,
            "MainPlayer" => Player,
            "Inventory" => Inventory,
            "Quests" => (object)new Dictionary<QuestId, QuestStatus>(Quests),
            "Monsters" => new List<Monster>(Monsters),
            "IsInGame" or "PlayerInWorld" => Player is not null,
            _ => throw new InvalidOperationException($"A read of {read}, which this fake does not hold."),
        })!;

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

    /// <summary>
    /// What the restock plan asks besides the game (stage 69, step 14: was the ILegacyTownServices seam over the fake game):
    /// the act's town, the field's mode and what the character carries.
    /// </summary>
    private sealed class TownLegacy : IActMap, ICarriedItems
    {
        public HashSet<ItemId> Carried { get; } = [];

        public AreaId Town { get; set; } = AreaId.RogueEncampment;

        public FieldMode Field { get; } = new();

        public bool NoPotions
        {
            get => Field.NoPotions;
            set => Field.NoPotions = value;
        }

        // The act as the plan reads it: its first town level is the town.
        public GeneratedAct Act => new() { Levels = [new MapLevel { Id = Town }] };

        public GeneratedAct? KnownAct => Act;

        public bool HasItem(ItemId item) => Carried.Contains(item);

        public int KeysCarried() => 0;

        public int TownPortals() => 0;

        public double LowestDurability() => 1;
    }
}
