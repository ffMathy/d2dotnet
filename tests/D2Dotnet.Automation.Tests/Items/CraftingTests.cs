using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Town;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// The crafts of the Horadric Cube: the game's own recipes and affixes, which of them are worth making for whoever plays, the
/// ingredients kept for them, and the craft made with these very items.
/// </summary>
public sealed class CraftingTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    // ---- The recipes and the rolls ----

    [GoldenFact]
    public void The_recipes_are_the_game_s()
    {
        Assert.Equal(36, Data.CraftRecipes.All.Count);
        var amulet = Recipe("Caster Amulet");
        Assert.Equal((ItemId.RalRune, ItemId.PerfectAmethyst, 50, 50), (amulet.Rune, amulet.Gem, amulet.PlayerLevelPercent, amulet.ItemLevelPercent));
        Assert.Contains(amulet.Properties, p => p is { Min: 5, Max: 10 } && p.Code.StartsWith("cast", StringComparison.Ordinal));
        // (A belt of any tier; a rare one, or another kind, does not do.)
        var belt = Recipe("Caster Belt");
        Assert.All(new[] { "vbl", "zvb" }, code => Assert.True(Data.CraftRecipes.Takes(belt, Magic(code, 1))));
        Assert.False(Data.CraftRecipes.Takes(belt, Magic("vbl", 1) with { Quality = ItemQuality.Rare }));
        Assert.False(Data.CraftRecipes.Takes(belt, Magic("rin", 1)));
    }

    [Theory]
    [InlineData(30, 0.4)]
    [InlineData(31, 0)]
    public void Below_item_level_31_one_affix_is_the_most_likely(int level, double one) => Assert.Equal(one, CraftRecipes.AffixCounts(level)[0]);

    [Fact]
    public void Four_affixes_are_certain_from_item_level_71()
    {
        Assert.Equal(0.2, CraftRecipes.AffixCounts(70)[3]);
        Assert.Equal(1, CraftRecipes.AffixCounts(71)[3]);
    }

    [GoldenFact]
    public void Two_class_skills_on_an_amulet_want_item_level_90_and_a_roll_asks_for_its_affixes_level()
    {
        var kind = Data.FindItem("amu")!;
        bool Skills(int level) => Data.AffixTables.For(kind, AffixTables.AffixLevel(kind, level)).Any(a => a.Properties.Any(p => p is { Code: "sor", Min: 2 }));
        Assert.False(Skills(89));
        Assert.True(Skills(90));

        // (Three or four affixes at item level 50 and more: 10 and 3 for each above the highest of them.)
        var rolls = Data.CraftRecipes.Rolls(Recipe("Caster Amulet"), kind, 65, 67, 200, new Random(1));
        Assert.All(rolls, r => Assert.InRange(r.RequiredLevel, 19, 98));
        Assert.All(rolls, r => Assert.InRange(r.Item.GetStat(StatId.FasterCastRate) ?? 0, 5, 20));
        Assert.True(rolls.Select(r => r.Item.Stats.Count).Distinct().Count() > 1);
    }

    // ---- What is worth making ----

    [GoldenFact]
    public void The_crafts_are_weighed_for_whoever_plays()
    {
        var (sorceress, barbarian) = (Planner(CharacterClass.Sorceress), Planner(CharacterClass.Barbarian));
        Assert.NotEmpty(sorceress.Plans);
        Assert.NotEmpty(barbarian.Plans);
        Assert.All(sorceress.Plans.Concat(barbarian.Plans), p => Assert.True(p.Expected >= CraftPlanner.WorthCrafting));
        // (The same runes, the same gear on both: what the crafts add is each one's own.)
        static IEnumerable<string> Worth(CraftPlanner planner) => planner.Plans.Select(p => $"{p.Recipe.Name} {p.Expected:F1}").Order();
        Assert.NotEqual(Worth(sorceress), Worth(barbarian));

        static CraftPlanner Planner(CharacterClass characterClass)
        {
            var bank = new Bank(characterClass, [Cube, .. Every(ItemId.RalRune, 40), .. Every(ItemId.AmnRune, 50), Worn("amu", 60)]);
            return Weighed(bank);
        }
    }

    // A Field Plate is better than the mercenary's bare chest as it is: no craft is needed for that, so it is worth the same to
    // them as when they wear a plain one.
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void A_craft_is_worth_what_it_adds_beyond_its_base_itself(CharacterClass characterClass)
    {
        var plate = Data.FindItem("fld")!;
        var worn = Of("fld", 70) with { Location = ItemLocation.Mercenary, Stats = new StatList([new Stat(StatId.Defense, (plate.MinDefense + plate.MaxDefense) / 2)]) };
        var (bare, dressed) = (Plan([]), Plan([worn]));
        Assert.True(bare is { ForMercenary: true } && dressed is { ForMercenary: true });
        Assert.Equal(dressed.Expected, bare.Expected, 1.0);

        CraftPlan? Plan(Item[] wears)
        {
            // (The character has their own armour, better than any of these.)
            var own = Of("fld", 71) with { Location = ItemLocation.Equipped, Quality = ItemQuality.Magic, Stats = new StatList([new Stat(StatId.Defense, 2000), new Stat(StatId.MaxLife, 500)]) };
            var bank = new Bank(characterClass, [Cube, own, .. wears]) { WithMercenary = true };
            bank.Get<GearEvaluator>().Difficulty = Difficulty.Hell;
            return bank.Get<CraftPlanner>().Weigh(Recipe("Safety Body"), plate);
        }
    }

    [GoldenFact]
    public void No_craft_is_planned_without_the_cube_or_a_rune_to_spare()
    {
        var all = Weighed(new Bank(Cube, Worn("amu", 60), Rune(ItemId.RalRune, 40)));
        Assert.Contains(all.Plans, p => p.Recipe.Name == "Caster Amulet");
        var noCube = Weighed(new Bank(Worn("amu", 60), Rune(ItemId.RalRune, 40)));
        Assert.Empty(noCube.Plans);
        // (Their only Ral is their Leaf's.)
        var wanted = Weighed(new Bank(Cube, Worn("amu", 60), Rune(ItemId.RalRune, 40), Rune(ItemId.TirRune, 41)));
        Assert.DoesNotContain(wanted.Plans, p => p.Recipe.Rune == ItemId.RalRune);
    }

    [GoldenFact]
    public void A_full_stash_changes_nothing_for_gear_of_no_use()
    {
        Item[] character = [Cube, Worn("amu", 60) with { Stats = new StatList([new Stat(StatId.MaxLife, 20)]) }, Rune(ItemId.RalRune, 40)];
        var useless = Enumerable.Range(100, 30).Select(n => Magic(n % 2 == 0 ? "amu" : "rin", (uint)n) with { Location = ItemLocation.Stash, Quality = ItemQuality.Normal, Stats = new StatList([new Stat(StatId.LightRadius, 1)]) });
        string Crafts(Item[] items) => string.Join("; ", Weighed(new Bank(items)).Plans.Where(p => p.Recipe.Name.EndsWith("Amulet", StringComparison.Ordinal)));
        Assert.NotEqual("", Crafts(character));
        Assert.Equal(Crafts(character), Crafts([.. character, .. useless]));
    }

    // (A_full_stash failed once on a busy machine, 58 % for 56: what this act's monsters do to them was known only once the
    // first crafts were weighed, and those stayed as they were.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void The_crafts_are_the_same_however_late_their_resistances_worth_is_known(CharacterClass characterClass)
    {
        Item[] character = [Cube, Worn("amu", 60), Rune(ItemId.RalRune, 40)];
        var atOnce = Told(Weighed(new Bank(characterClass, character)));
        var bank = new Bank(characterClass, character);
        bank.Beside.Held = true;
        bank.Get<GearEvaluator>().Difficulty = Difficulty.Hell;
        bank.Get<CraftPlanner>().Refresh();
        bank.Beside.Run();
        bank.Beside.Held = false;
        Assert.Equal(atOnce, Told(Weighed(bank)));

        static string Told(CraftPlanner planner) => string.Join("; ", planner.Plans.Select(p => $"{p} {p.Expected:F4}"));
    }

    // (A tenth of a second of every refresh was theirs, in front of their play.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void The_crafts_are_weighed_beside_their_play_once_for_what_the_character_has(CharacterClass characterClass)
    {
        Item[] character = [Cube, Worn("amu", 60), Rune(ItemId.RalRune, 40)];
        var bank = new Bank(characterClass, character);
        Weighed(bank);
        var planner = bank.Get<CraftPlanner>();
        var before = planner.Plans;
        Assert.NotEmpty(before);
        bank.Beside.Held = true;
        // (A thing of no use in the stash asks nothing anew.)
        bank.Game.Inventory = new Inventory { Items = [.. character, Of("gpv", 41)] };
        Assert.True(planner.Refresh());
        Assert.Equal(0, bank.Beside.Waiting);
        // A better amulet on: asked once, the last answer told until the new one is there.
        bank.Game.Inventory = new Inventory { Items = [Cube, Rune(ItemId.RalRune, 40), Worn("amu", 61) with { Stats = new StatList([new Stat(StatId.MaxLife, 100), new Stat(StatId.Strength, 30)]) }] };
        Assert.False(planner.Refresh());
        Assert.False(planner.Refresh());
        Assert.Equal(1, bank.Beside.Waiting);
        Assert.Equal(before.Select(p => p.ToString()), planner.Plans.Select(p => p.ToString()));
        bank.Beside.Run();
        Assert.True(planner.Refresh());
        Assert.NotEqual(before.Select(p => p.ToString()), planner.Plans.Select(p => p.ToString()));
    }

    [GoldenFact]
    public async Task Nothing_is_crafted_by_what_the_character_wore_before()
    {
        Item[] all = [Cube with { Position = new Point(0, 0) }, Rune(ItemId.RalRune, 40) with { Position = new Point(2, 0) }, Of("gpv", 41) with { Position = new Point(3, 0) },
            Magic("jew", 42) with { Position = new Point(4, 0) }, Magic("amu", 20) with { Position = new Point(5, 0) }];
        var bank = new Bank([.. all, Worn("amu", 60)]);
        Weighed(bank);
        bank.Beside.Held = true;
        bank.Game.Inventory = new Inventory { Items = [.. all, Worn("amu", 61) with { Stats = new StatList([new Stat(StatId.MaxLife, 20)]) }] };
        bank.Cube = _ => throw new InvalidOperationException("Crafted for the amulet the character has taken off.");
        Assert.False(await bank.Get<ItemCrafter>().CraftAsync());
    }

    // Run 2723: "a Safety Body for the mercenary ... of a magic Breast Plate", and the Breast Plate the character found was sold. Only the
    // better kinds of one (cubemain's "brs,mag,upg": Breast Plate, Cuirass, Great Hauberk) beat their Ancient Armor.
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Paladin)]
    public void The_kinds_worth_making_are_told_and_a_base_in_hand_is_used_unless_it_takes_the_only_gem_or_rune(CharacterClass characterClass)
    {
        Item cuirass = Magic("xrs", 20), breast = Magic("brs", 21), hauberk = Magic("urs", 22);
        Assert.Equal(["brs", "xrs", "urs"], Data.CraftRecipes.Bases(Recipe("Safety Body")).OrderBy(b => b.RequiredStrength).Select(b => b.Code));
        var one = Planned(1, [Of("gpg", 41)], cuirass, breast);
        var plan = one.Planner.Plans.Single(p => p.Recipe.Name == "Safety Body");
        Assert.Equal("a magic Great Hauberk or Cuirass", plan.BaseWords);
        Assert.Equal(["a Caster Belt", "an Amulet", "Blood Gloves"], new[] { "Caster Belt", "Amulet", "Blood Gloves" }.Select(CraftPlan.One));
        Assert.Null(one.Planner.For(breast, one.Items));
        // The only rune and gem wait for the Great Hauberk, which is still looked for; the Cuirass is kept.
        Assert.Equal("Safety Body", one.Planner.For(cuirass, one.Items)?.Recipe.Name);
        Assert.Null(Ready(one.Planner));
        Assert.True(one.Planner.Missing(one.Items).Single(m => m.Plan == plan).Base);
        // The better one in hand takes them.
        Assert.Equal(hauberk.Id, Ready(Planned(1, [Of("gpg", 41)], cuirass, hauberk).Planner));
        // With another rune, and the gems for another perfect one, what is in hand is made.
        Item[] three = [Of("glg", 43), Of("glg", 44), Of("glg", 45)];
        Assert.Equal(cuirass.Id, Ready(Planned(2, [Of("gpg", 41), .. three], cuirass).Planner));
        Assert.Null(Ready(Planned(2, [Of("gpg", 41)], cuirass).Planner));
        Assert.Null(Ready(Planned(1, [Of("gpg", 41), .. three], cuirass).Planner));

        static UnitId? Ready(CraftPlanner planner) => planner.Ready(_ => true)?.Base.Id;

        (CraftPlanner Planner, Item[] Items) Planned(int runes, Item[] gems, params Item[] bases)
        {
            var own = Of("fld", 71) with { Location = ItemLocation.Equipped, Quality = ItemQuality.Magic, Stats = new StatList([new Stat(StatId.Defense, 2000), new Stat(StatId.MaxLife, 500)]) };
            var them = Of("aar", 72) with { Location = ItemLocation.Mercenary, Quality = ItemQuality.Magic, Stats = new StatList([new Stat(StatId.Defense, 240)]) };
            Item[] items = [Cube, own, them, Magic("jew", 42), .. Enumerable.Range(0, runes).Select(n => Rune(ItemId.EthRune, 50 + (uint)n)), .. gems, .. bases];
            var bank = new Bank(characterClass, items) { WithMercenary = true };
            return (Weighed(bank), items);
        }
    }

    // ---- The ingredients ----

    [GoldenFact]
    public void What_a_craft_takes_is_wanted_one_base_and_three_jewels_at_most_and_never_sold()
    {
        var (first, second) = (Magic("amu", 20), Magic("amu", 21));
        var jewels = Enumerable.Range(30, 4).Select(n => Magic("jew", (uint)n)).ToList();
        var bank = new Bank([Cube, Worn("amu", 60), Rune(ItemId.RalRune, 40), first, second, .. jewels]);
        var wishes = bank.Get<IWishList>();
        // (Not weighed yet: whatever a craft may take is kept until it is, as after a start; run4565 03:02:43, 31 December 2026. Not looked for on the ground, though.)
        Assert.All([first, second], i => Assert.Equal(WishKind.Craft, wishes.For(i)?.Kind));
        Assert.Null(wishes.For(second with { Location = ItemLocation.Ground }));
        Weighed(bank);
        wishes.Refresh();
        Assert.Equal(WishKind.Craft, wishes.For(first)?.Kind);
        Assert.Null(wishes.For(second));
        Assert.Equal(3, jewels.Count(j => wishes.For(j)?.Kind == WishKind.Craft));
        Assert.Null(wishes.For(Magic("jew", 50) with { Location = ItemLocation.Ground }));
        Assert.Contains(wishes.Open, o => o.Kind == WishKind.Craft && o.What == "a Perfect Amethyst");
        var selling = bank.Get<SellPolicy>();
        Assert.False(selling.IsToSell(first, bank.Game.Player!, [Worn("amu", 60)]));
        Assert.True(selling.IsToSell(second, bank.Game.Player!, [Worn("amu", 60)]));
        Assert.True(bank.Get<CraftPlanner>().KeepsGem(ItemId.FlawlessAmethyst));
        Assert.False(bank.Get<CraftPlanner>().KeepsGem(ItemId.ChippedAmethyst)); // (the rejuvenations')
        Assert.False(bank.Get<CraftPlanner>().KeepsGem(ItemId.FlawlessTopaz));
    }

    [GoldenFact]
    public void A_shop_s_magic_item_is_bought_only_as_the_last_thing_a_craft_lacks()
    {
        Item[] without = [Cube, Worn("amu", 60), Rune(ItemId.RalRune, 40), Of("gpv", 41)];
        Assert.Null(Bought(without));
        Assert.Equal(new UnitId(70), Bought([.. without, Magic("jew", 42)]));
        Assert.Null(Bought([.. without, Magic("jew", 42), Magic("amu", 20)]));

        static UnitId? Bought(Item[] items)
        {
            return Weighed(new Bank(items)).LastMissing([Of("amu", 69), Magic("amu", 70)], items)?.Base.Id;
        }
    }

    [Fact]
    public void A_craft_s_colour_is_combined_up_to_one_perfect_gem()
    {
        // (Emeralds: no base's sockets take them.)
        bool Green(ItemId gem) => gem is >= ItemId.FlawedEmerald and <= ItemId.PerfectEmerald;
        var owned = new Dictionary<ItemId, int> { [ItemId.FlawlessEmerald] = 3 };
        Assert.Equal(ItemId.PerfectEmerald, CubeUpgrades.NextForSockets(owned, Green)?.Output);
        owned[ItemId.PerfectEmerald] = 1;
        Assert.Null(CubeUpgrades.NextForSockets(owned, Green));
    }

    // ---- The craft ----

    [GoldenFact]
    public async Task The_craft_is_made_of_these_very_items_in_the_cube_and_is_worn_or_sold_after()
    {
        var bank = new Bank([Cube with { Position = new Point(0, 0) }, Worn("amu", 60), Rune(ItemId.RalRune, 40) with { Position = new Point(2, 0) },
            Of("gpv", 41) with { Position = new Point(3, 0) }, Magic("jew", 42) with { Position = new Point(4, 0) },
            Magic("amu", 20) with { Position = new Point(5, 0) }, Magic("amu", 19) with { Position = new Point(6, 0), IsIdentified = false }]);
        IReadOnlyList<UnitId> took = [];
        bank.Cube = inside =>
        {
            took = [.. inside.Select(i => i.Id).OrderBy(i => i.Value)];
            return Magic("amu", 77) with { Quality = ItemQuality.Crafted, Stats = new StatList([new Stat(StatId.FasterCastRate, 10), new Stat(StatId.MaxMana, 20)]) };
        };
        Weighed(bank);
        Assert.True(await bank.Get<ItemCrafter>().CraftAsync());
        // (Not the one not identified: what it is is not known yet.)
        Assert.Equal([new UnitId(20), new UnitId(40), new UnitId(41), new UnitId(42)], took);
        Assert.Equal(ItemLocation.Inventory, bank.Where(new UnitId(77)));
        Assert.False(await bank.Get<ItemCrafter>().CraftAsync());
    }

    [GoldenFact]
    public async Task The_cube_takes_the_item_asked_for_not_another_of_its_kind()
    {
        var (one, other) = (Magic("rin", 20) with { Position = new Point(2, 0) }, Magic("rin", 21) with { Position = new Point(3, 0) });
        var bank = new Bank(Cube with { Position = new Point(0, 0) }, one, other) { };
        bank.Cube = inside => inside.Single() with { Id = new UnitId(77), Quality = ItemQuality.Crafted };
        var made = await bank.Get<IItemTransmuter>().TransmuteItemsAsync([other], "a ring", i => i.Quality == ItemQuality.Crafted);
        Assert.Equal((new UnitId(77), ItemLocation.Inventory), (made.Id, made.Location));
        Assert.Equal(ItemLocation.Inventory, bank.Where(one.Id));
        Assert.DoesNotContain(bank.Game.Inventory.Items, i => i.Id == other.Id);
        // Nothing made of it: told, not taken for made because one of the kind lies there.
        bank.Cube = _ => null;
        await Assert.ThrowsAsync<NavigationStuckException>(() => bank.Get<IItemTransmuter>().TransmuteItemsAsync([one], "a ring", i => i.Quality == ItemQuality.Crafted));
    }

    // ---- A crafted item is one like a rare one ----

    [GoldenFact]
    public void A_crafted_item_is_picked_up_weighed_and_sold_as_a_rare_one_is()
    {
        var crafted = Magic("rin", 20) with { Quality = ItemQuality.Crafted };
        var rare = crafted with { Id = new UnitId(21), Quality = ItemQuality.Rare };
        var bank = new Bank(Cube, Worn("rin", 61), Worn("rin", 62) with { Stats = new StatList([new Stat(StatId.MaxLife, 60)]) });
        var (selling, gear, character) = (bank.Get<SellPolicy>(), bank.Get<GearEvaluator>(), bank.Game.Player!);
        Assert.Equal(selling.WorthSelling([rare], character, []), selling.WorthSelling([crafted], character, []));
        Assert.False(selling.IsToSell(crafted with { IsIdentified = false }, character, []));
        Assert.Equal(gear.Score(rare with { IsIdentified = false }, character.Class), gear.Score(crafted with { IsIdentified = false }, character.Class));
        Assert.Equal(gear.IsWorthPickingUp(rare, character, [], 0), gear.IsWorthPickingUp(crafted, character, [], 0));
        bank.Game.Inventory = new Inventory { Items = [crafted with { IsIdentified = false }] };
        Assert.True(bank.Get<TownSeller>().HasLeftoversToIdentify());
    }

    // (All of the dearest repair kept back with next to no wear, and the mercenary dead before the High Council: run4352 14:10:57, 28 December 2026.)
    [GoldenFact]
    public void Gold_is_short_below_what_a_town_visit_needs()
    {
        var bank = new Bank(Cube);
        bank.Get<RepairCosts>().Paid(500);
        int Needed(int durability)
        {
            var worn = Magic("rin", 20) with { Location = ItemLocation.Equipped, Stats = new StatList([new Stat(StatId.Durability, durability), new Stat(StatId.MaxDurability, 20)]) };
            bank.Game.Inventory = bank.Game.Inventory with { Items = [worn] };
            return bank.Get<D2Dotnet.Automation.Town.Upkeep>().Gold();
        }

        Assert.Equal(250, Needed(10) - Needed(20));
        var needed = Needed(10);
        bank.Game.Inventory = bank.Game.Inventory with { Gold = needed - 1, StashGold = [] };
        Assert.True(bank.Get<TownSeller>().ShortOfGold());
        bank.Game.Inventory = bank.Game.Inventory with { Gold = needed };
        Assert.False(bank.Get<TownSeller>().ShortOfGold());
    }

    [GoldenFact]
    public void A_key_and_what_is_not_identified_are_no_loot_to_walk_to_a_vendor_for_in_a_fight()
    {
        var bank = new Bank(Cube);
        var ring = Magic("rin", 20) with { Location = ItemLocation.Inventory, IsIdentified = false };
        bank.Game.Inventory = new Inventory { Items = [ring, ring with { Id = new UnitId(21), Class = ItemId.Key, Quality = ItemQuality.Normal, IsIdentified = true }] };
        Assert.False(bank.Get<TownSeller>().HasLootToSell());
        // (Read first, with a scroll to read it with: then it is known, and sold.)
        Assert.False(bank.Get<TownSeller>().HasFindsToRead());
        bank.Game.Inventory = new Inventory { Items = [ring, ring with { Id = new UnitId(23), Class = ItemId.ScrollOfIdentify, Quality = ItemQuality.Normal, IsIdentified = true }] };
        Assert.True(bank.Get<TownSeller>().HasFindsToRead());
        // (Another class's: worn by none of them.)
        var theirs = bank.Game.Player!.Class == CharacterClass.Necromancer ? "am1" : "ne1";
        bank.Game.Inventory = new Inventory { Items = [Magic(theirs, 22) with { Location = ItemLocation.Inventory }] };
        Assert.True(bank.Get<TownSeller>().HasLootToSell());
    }

    // (The mercenary bought in Nightmare with Nightmare's potions kept back, and the gold 1,005 short on the way back to Hell; run4254 12:58:04, 27 December 2026.)
    [GoldenFact]
    public void Gold_farmed_in_an_easier_difficulty_is_counted_at_the_prices_of_the_hardest_played()
    {
        var bank = new Bank(Cube) { Difficulty = Difficulty.Nightmare };
        // (Over the game's own tables, which price the potions; the bank's reader has none.)
        var upkeep = new D2Dotnet.Automation.Town.Upkeep(bank.Get<IRestockPlan>(), bank.Game.ReaderOver(Data), bank);
        var nightmare = upkeep.Gold();
        bank.Difficulty = Difficulty.Hell;
        var hell = upkeep.Gold();
        Assert.True(hell > nightmare);
        bank.Difficulty = Difficulty.Nightmare;
        Assert.Equal(hell, upkeep.Gold());
    }

    // ---- Fixture ----

    // Everything weighed, for Hell's item levels (a slow machine takes more than one look for it).
    private static CraftPlanner Weighed(Bank bank)
    {
        bank.Get<GearEvaluator>().Difficulty = Difficulty.Hell;
        var planner = bank.Get<CraftPlanner>();
        while (!planner.Refresh())
        {
        }

        return planner;
    }

    private static CraftRecipe Recipe(string name) => Data.CraftRecipes.All.Single(r => r.Name == name);

    [GoldenFact]
    public void The_jewels_on_the_shared_stash_s_pages_count_as_theirs()
    {
        // (19 December 2026: 23 jewels lay on the shared pages, uncounted, while three were wanted and more were picked up.)
        var shared = Enumerable.Range(30, 3).Select(n => Magic("jew", (uint)n) with { Location = ItemLocation.SharedStash }).ToList();
        var carried = Magic("jew", 40);
        var bank = new Bank([Cube, Worn("amu", 60), Rune(ItemId.RalRune, 41), Magic("amu", 20), .. shared, carried]);
        var wishes = bank.Get<IWishList>();
        Weighed(bank);
        wishes.Refresh();
        Assert.Equal(3, shared.Count(j => wishes.For(j)?.Kind == WishKind.Craft));
        Assert.Null(wishes.For(carried));
    }

    private static Item Of(string code, uint id)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Inventory, Stats = new StatList([]) };
    }

    private static Item Magic(string code, uint id) => Of(code, id) with { Quality = ItemQuality.Magic };

    private static Item Worn(string code, uint id) => Magic(code, id) with { Location = ItemLocation.Equipped };

    private static Item Cube => Of("box", 10);

    private static Item Rune(ItemId rune, uint id) => Of(Data.Items.Find(rune)!.Code, id);

    private static IEnumerable<Item> Every(ItemId rune, uint from) => Enumerable.Range(0, 4).Select(n => Rune(rune, from + (uint)n));
}
