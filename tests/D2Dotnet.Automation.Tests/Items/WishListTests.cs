using System.Text.RegularExpressions;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Architecture;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Town;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Items;

/// <summary>
/// The wish list: what each thing the character has is wanted for, how many of a kind, and that what is wanted is neither sold nor
/// dropped, whoever asks. ("Clearing out the inventory should not mean selling or removing stuff the bot needs.")
/// </summary>
public sealed class WishListTests
{
    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public void Of_the_bases_for_one_runeword_the_best_is_kept_and_a_second_is_sold()
    {
        var (runes, first, second) = (Runes(ItemId.TirRune, ItemId.RalRune), Base("sst", 2, 20, 0), Base("sst", 2, 21, 1));
        // (The character holds more than a plain staff: as it is, neither is worn.)
        var held = Of("dir", 9, new Stat(StatId.AllSkills, 1)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped };
        var bank = new Bank([.. runes, first, second, held]);
        var wishes = bank.Get<IWishList>();
        bank.Get<GearEvaluator>().IsRunewordBase ??= bank.Get<WishList>().IsWantedBase;
        Assert.Equal(new Wish(WishKind.Base, "a base for their Leaf"), wishes.For(first));
        Assert.Null(wishes.For(second));
        // One more on the ground is none of theirs either; without the runes none is wanted.
        Assert.False(bank.Get<WishList>().IsWantedBase(second with { Id = new UnitId(30), Location = ItemLocation.Ground }));
        Assert.False(new Bank(first).Get<WishList>().IsWantedBase(first));
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Amazon)]
    [InlineData(CharacterClass.Barbarian)]
    public void Armour_the_character_can_wear_a_few_levels_on_is_kept_the_best_one_and_far_off_none(CharacterClass characterClass)
    {
        Item Crown(uint id, int levels, int resist) => Of("crn", id, new Stat(StatId.Defense, 45), new Stat(StatId.LevelRequire, levels), new Stat(StatId.LightningResist, resist),
            new Stat(StatId.FireResist, resist), new Stat(StatId.MaxLife, resist)) with { Quality = ItemQuality.Rare, Location = ItemLocation.Inventory };
        var worn = Of("cap", 8, new Stat(StatId.Defense, 3)) with { Location = ItemLocation.Equipped };
        // (The character is level 58; a crown asks for 29 or so of itself.)
        var itself = Data.FindItem("crn")!.RequiredLevel;
        var (soon, lesser, far) = (Crown(20, 62 - itself, 40), Crown(21, 62 - itself, 20), Crown(22, 80 - itself, 60));
        var wishes = new Bank(characterClass, [worn, soon, lesser, far]).Get<IWishList>();
        Assert.Equal(new Wish(WishKind.LaterGear, "better than what the character wears, in a few levels"), wishes.For(soon));
        Assert.Null(wishes.For(lesser));
        Assert.Null(wishes.For(far));
    }

    // (15 December 2026: two resistance rings kept for hours as "better than what the character wears" and never put on: by the worn set
    // alone they were, with their charms their fire resistance was at its cap and the outfit was worse.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public void A_ring_better_only_without_their_charms_is_not_kept_as_better_than_what_the_character_wears(CharacterClass characterClass)
    {
        var worn = Of("rin", 8, new Stat(StatId.MaxLife, 10)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped };
        var other = Of("rin", 9, new Stat(StatId.MaxLife, 10)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped, Position = new Point(7, 0) };
        var ring = Of("rin", 20, new Stat(StatId.FireResist, 30)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory };
        var charm = Of("cm3", 21, new Stat(StatId.FireResist, 200)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory };
        var without = new Bank(characterClass, [worn, other, ring]);
        Assert.Equal(new Wish(WishKind.Gear, "better than what the character wears"), without.Get<IWishList>().For(ring));
        var with = new Bank(characterClass, [worn, other, ring, charm]);
        Assert.NotEqual(new Wish(WishKind.Gear, "better than what the character wears"), with.Get<IWishList>().For(ring));
    }

    [GoldenFact]
    public void Keys_and_gems_are_wanted_up_to_a_number_and_the_rest_may_be_sold()
    {
        Item Keys(uint id, int size) => Of("key", id, new Stat(StatId.Quantity, size)) with { Location = ItemLocation.Inventory };
        var (twelve, five) = (Keys(20, 12), Keys(21, 5));
        var gems = Enumerable.Range(30, 4).Select(i => Of("gcv", (uint)i) with { Location = ItemLocation.Inventory }).ToList();
        var bank = new Bank([twelve, five, .. gems]);
        var wishes = bank.Get<IWishList>();
        Assert.Equal(WishKind.Key, wishes.For(twelve)?.Kind);
        Assert.Null(wishes.For(five));
        var stacked = bank.Get<StashPanel>().Stash.Slots.Count > 0;
        Assert.Equal(stacked ? 4 : 2, gems.Count(g => wishes.For(g) is not null));
        Assert.Equal(WishKind.Key, wishes.Reasons[twelve.Id].Kind);
        Assert.False(wishes.Reasons.ContainsKey(five.Id));
    }

    // (Sold at half their price for a gold hunt and bought again right after it: run3870 20:07:51-20:10:09, 22 December 2026.)
    [GoldenFact]
    public void A_gold_hunt_keeps_the_spare_potions_carried_and_wants_no_more_of_them()
    {
        var carried = Of("hp3", 60) with { Location = ItemLocation.Inventory };
        var lying = Of("hp3", 61) with { Location = ItemLocation.Ground };
        var bank = new Bank(carried, Of("cap", 62) with { Location = ItemLocation.Mercenary }); // (a mercenary: a column of spares for them)
        var wishes = bank.Get<IWishList>();
        Assert.NotNull(wishes.For(lying));
        bank.Get<FieldMode>().NoPotions = true;
        bank.Get<D2Dotnet.Automation.World.IGameClock>().Sleep(TimeSpan.FromSeconds(1), "test"); // (the bag is read anew)
        Assert.Equal(WishKind.Supply, wishes.For(carried)?.Kind);
        Assert.Null(wishes.For(lying));
    }

    // (Seven Super Mana Potions bought and four sold back a minute and a half later, the spares counted anew: run4277 20:46:39-20:48:20, 27 December 2026.)
    [GoldenFact]
    public void The_strongest_potions_carried_are_kept_a_belt_column_beyond_the_spares()
    {
        var strong = Enumerable.Range(60, 9).Select(i => Of("hp5", (uint)i) with { Location = ItemLocation.Inventory }).ToList();
        var weak = Of("hp3", 80) with { Location = ItemLocation.Inventory };
        var wishes = new Bank([.. strong, weak, Of("cap", 62) with { Id = new UnitId(90), Location = ItemLocation.Mercenary }]).Get<IWishList>();
        Assert.Equal(8, strong.Count(p => wishes.For(p) is not null)); // (the mercenary's four, and four more)
        Assert.Null(wishes.For(weak));
    }

    [GoldenFact]
    public async Task What_is_wanted_is_refused_by_the_sale_itself_whoever_chose_it()
    {
        var (rune, tome, junk) = (Runes(ItemId.TirRune)[0], Of("tbk", 40) with { Location = ItemLocation.Inventory, Position = new Point(4, 0) },
            Of("clb", 41) with { Location = ItemLocation.Inventory, Position = new Point(6, 0) });
        var worn = Of("crs", 42, new Stat(StatId.AllSkills, 3)) with { Quality = ItemQuality.Rare, Location = ItemLocation.Equipped };
        var bank = new Bank(rune, tome, junk, worn);
        await bank.Get<LootSale>().SellInOpenShopAsync(bank.Get<GameUi>(), [rune, tome]);
        Assert.Equal(0, bank.Clicks);
        Assert.Equal(ItemLocation.Inventory, bank.Where(rune.Id));
        Assert.True(bank.Get<WantedGuard>().MaySell(junk));
    }

    [GoldenFact]
    public void For_room_nothing_wanted_is_given_up_and_for_a_quest_item_only_what_a_shop_sells_again()
    {
        // A bag of runes, full but for a stack of keys.
        var runes = Enumerable.Range(0, 39).Select(i => Runes(ItemId.TirRune)[0] with { Id = new UnitId(100 + (uint)i), Position = new Point(i % 10, i / 10) });
        var key = Of("key", 50, new Stat(StatId.Quantity, 12)) with { Location = ItemLocation.Inventory, Position = new Point(9, 3) };
        var bank = new Bank([.. runes, key]);
        Assert.Null(bank.Get<InventoryKeeper>().GivenUpFor(1, 1));
        Assert.Equal(key.Id, bank.Get<InventoryKeeper>().GivenUpFor(1, 1, dropKept: true)?.Id);
        Assert.Null(bank.Get<InventoryKeeper>().GivenUpFor(2, 2, dropKept: true));
        Assert.False(bank.Get<WantedGuard>().MayDrop(runes.First(), forQuestItem: true));
    }

    // (To town and back for a Sol Rune with sixteen potions in the bag: run4125 00:23:56, 26 December 2026.)
    [GoldenFact]
    public void A_small_find_takes_the_place_of_shop_potions_and_of_nothing_else()
    {
        var runes = Enumerable.Range(0, 38).Select(i => Runes(ItemId.TirRune)[0] with { Id = new UnitId(100 + (uint)i), Position = new Point(i % 10, i / 10) });
        var junk = Of("rin", 50) with { Location = ItemLocation.Inventory, Position = new Point(8, 3) };
        var potion = Of("hp4", 51) with { Location = ItemLocation.Inventory, Position = new Point(9, 3) };
        var with = new Bank([.. runes, junk, potion]);
        Assert.Equal(potion.Id, with.Get<InventoryKeeper>().GivenUp(1, 1, false, false, sparePotionsOnly: true)?.Id);
        var without = new Bank([.. runes, junk, Of("rvs", 51) with { Location = ItemLocation.Inventory, Position = new Point(9, 3) }]);
        Assert.Null(without.Get<InventoryKeeper>().GivenUp(1, 1, false, false, sparePotionsOnly: true));
    }

    [GoldenFact]
    public void Nothing_is_given_up_for_room_that_moving_things_makes()
    {
        // Eight clubs' worth of holes: a club in every third column, so that no place two wide is free (run3991 10:30:14).
        var clubs = Enumerable.Range(0, 4).Select(i => Of("clb", 70 + (uint)i) with { Location = ItemLocation.Inventory, Position = new Point(1 + 2 * i, 0) }).ToArray();
        var bank = new Bank([.. clubs, Of("clb", 80) with { Location = ItemLocation.Inventory, Position = new Point(9, 0) }]);
        Assert.False(InventoryRoom.HasReserve([.. clubs, Of("clb", 80) with { Location = ItemLocation.Inventory, Position = new Point(9, 0) }]));
        Assert.Null(bank.Get<InventoryKeeper>().GivenUpFor(2, 4));
    }

    [GoldenFact]
    public void A_set_item_gives_way_to_a_quest_item_alone_wished_as_gear_or_not()
    {
        // A bag of runes but for a Set Kite Shield, 2x3 (run3542 13:18:38: the Hellforge Hammer left lying by Hephasto).
        var shield = Of("kit", 60) with { Quality = ItemQuality.Set, Location = ItemLocation.Inventory, Position = new Point(8, 0) };
        var runes = Enumerable.Range(0, 40).Select(i => new Point(i % 10, i / 10)).Where(p => !(p.X >= 8 && p.Y <= 2))
            .Select((p, i) => Runes(ItemId.TirRune)[0] with { Id = new UnitId(100 + (uint)i), Position = p });
        var bank = new Bank([.. runes, shield]);
        Assert.Null(bank.Get<InventoryKeeper>().GivenUpFor(2, 3));
        Assert.Equal(shield.Id, bank.Get<InventoryKeeper>().GivenUpFor(2, 3, dropKept: true)?.Id);
        Assert.True(bank.Get<WantedGuard>().MayDrop(shield, forQuestItem: true));
    }

    [GoldenFact]
    public void A_rune_of_the_runeword_aimed_at_is_not_cubed_up()
    {
        var owned = new Dictionary<ItemId, int> { [ItemId.TalRune] = 5 };
        Assert.Equal(ItemId.TalRune, CubeUpgrades.Next(owned)?.Main);
        Assert.Null(CubeUpgrades.NextKeeping(owned, rune => rune == ItemId.TalRune ? 3 : 0, skipped: null));
    }

    [GoldenFact]
    public void What_the_character_looks_for_is_open_until_the_character_has_it()
    {
        var bank = new Bank(Runes(ItemId.TirRune, ItemId.RalRune));
        var wishes = bank.Get<IWishList>();
        wishes.Refresh();
        Assert.Contains(wishes.Open, o => o.Kind == WishKind.Base && o.Reason == "for their Leaf");
        Assert.Contains(wishes.Open, o => o.Kind == WishKind.Key);
        bank.Game.Inventory = new Inventory { Items = [.. bank.Game.Inventory.Items, Base("sst", 2, 20, 0)] };
        wishes.Refresh();
        Assert.DoesNotContain(wishes.Open, o => o.Kind == WishKind.Base && o.Reason == "for their Leaf");
        Assert.Equal("for their Leaf", wishes.Reasons[new UnitId(300)].Reason);
    }

    // ---- No way round the guard ----

    /// <summary>
    /// An item is dropped by a click on the ground with it on the cursor, and sold by a click on the shop's goods: both are in
    /// one place each, behind the guard. A new sale or drop written elsewhere fails here.
    /// </summary>
    [Fact]
    public void Nothing_is_sold_or_dropped_but_through_the_guard()
    {
        // (The pick-up's plain click is on gold it walks to.)
        string[] clicks = ["WantedGuard.cs", "LootCollector.cs"];
        var found = new List<string>();
        foreach (var file in ArchitectureRule.SourcesOf(["D2Dotnet.Automation", "D2Dotnet.Automation.Windows", "SampleBot"]))
        {
            var (name, text) = (Path.GetFileName(file), File.ReadAllText(file));
            var folder = Path.GetFileName(Path.GetDirectoryName(file));
            if (folder is "Items" or "Town" or "Interaction" && Regex.IsMatch(text, @"\binput\.LeftClick\(\)", RegexOptions.IgnoreCase) && !clicks.Contains(name))
                found.Add($"{name}: a click that may drop the held item (WantedGuard.DropHeld)");
            if (text.Contains("ShopDropPoint", StringComparison.Ordinal) && name != "LootSale.cs")
                found.Add($"{name}: a sale (LootSale.SellInOpenShopAsync)");
        }

        Assert.True(found.Count == 0, string.Join(Environment.NewLine, found));
        var sale = File.ReadAllText(ArchitectureRule.SourcesOf(["D2Dotnet.Automation"]).Single(f => Path.GetFileName(f) == "LootSale.cs"));
        Assert.True(sale.IndexOf("MaySell(", StringComparison.Ordinal) is > 0 and var asked && asked < sale.IndexOf("ClickLeftPanel(ShopDropPoint)", StringComparison.Ordinal));
        Assert.Contains("MayDrop(", File.ReadAllText(ArchitectureRule.SourcesOf(["D2Dotnet.Automation"]).Single(f => Path.GetFileName(f) == "InventoryKeeper.cs")), StringComparison.Ordinal);
    }

    private static Item Of(string code, uint id, params Stat[] stats)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Stats = new StatList(stats) };
    }

    private static Item Base(string code, int sockets, uint id, int x) =>
        Of(code, id, new Stat(StatId.NumSockets, sockets)) with { IsSocketed = true, Location = ItemLocation.Inventory, Position = new Point(5 + x, 0) };

    private static Item[] Runes(params ItemId[] runes) =>
        [.. runes.Select((r, i) => new Item { Id = new UnitId(300 + (uint)i), Class = r, Info = Data.Items.Find(r), Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Inventory, Position = new Point(i, 3) })];
}
