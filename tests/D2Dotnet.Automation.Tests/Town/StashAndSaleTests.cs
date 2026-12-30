using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Tests.Golden;
using D2Dotnet.Automation.Tests.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

namespace D2Dotnet.Automation.Tests.Town;

/// <summary>
/// What a town visit does with the gear the character carries, over a stash and an inventory that answer the clicks as the game's
/// do: an item picked up from the cell clicked, and put down on it. A broken item the character would wear again once repaired is
/// neither sold nor stashed, and the shared tab's pages are filled before a treasure is sold.
/// </summary>
public sealed class StashAndSaleTests
{
    private static readonly UnitId CarriedItem = new(7);

    private static GameDatabase Data => GoldenGame.Install!.Data;

    [Fact]
    public void With_nothing_to_identify_with_nor_the_gold_for_a_tome_one_magic_find_is_sold_unread()
    {
        static Item Find(uint id, int cost, ItemQuality quality = ItemQuality.Magic) => new()
        {
            Id = new UnitId(id), Class = ItemId.QuiltedArmor, Quality = quality, Location = ItemLocation.Inventory,
            Info = new ItemInfo(ItemId.QuiltedArmor, ItemKind.Armor, "", "", "", "", "", "", "tors", 2, 3, 0, 0) { Cost = cost },
        };
        Item[] carried = [Find(1, 481), Find(2, 140), Find(3, 64, ItemQuality.Rare)];
        Assert.Equal(new UnitId(2), IdentifyService.SoldUnread(carried, canIdentify: false, gold: 9, tome: () => 200)?.Id);
        Assert.Null(IdentifyService.SoldUnread(carried, canIdentify: true, gold: 9, tome: () => 200));
        Assert.Null(IdentifyService.SoldUnread(carried, canIdentify: false, gold: 200, tome: () => 200));
    }

    [GoldenFact]
    public async Task A_broken_runeword_worth_repairing_is_not_sold()
    {
        // (A selling visit has no repair in it, and the repairs of a full one may lack the gold: the sale finds it broken.)
        var theirHelm = Worn("crn") with { Id = new UnitId(10), Location = ItemLocation.Mercenary };
        var bank = new Bank(Broken("hlm") with { IsRuneword = true }, Worn("skp"), theirHelm) { WithMercenary = true };
        await bank.Get<TownSeller>().SellAsync(bank.Get<GameUi>());
        Assert.Equal(0, bank.DialogsAsked);

        // One no better repaired than what the character wears is of no use: sold, as before.
        var worse = new Bank(Broken("skp") with { IsRuneword = true }, Worn("crn", 100), theirHelm) { WithMercenary = true };
        await worse.Get<TownSeller>().SellAsync(worse.Get<GameUi>());
        Assert.NotEqual(0, worse.DialogsAsked);
    }

    [GoldenFact]
    public async Task A_weapon_and_a_shield_to_be_worn_together_are_not_sold_nor_the_best_shield_waiting_for_its_sword_but_a_worse_one_is()
    {
        Item Made(string runeword, string code, uint id, GemSlot slot, int sockets) => Data.RunewordCatalog.Simulate(
            Data.Runewords.First(r => r.Name == runeword), RunewordPlanner.Planned(Data.FindItem(code)!, sockets), slot) with { Id = new UnitId(id) };
        var staff = Made("Leaf", "cst", 20, GemSlot.Weapon, 2) with { Location = ItemLocation.Equipped };
        var shield = Made("Ancients' Pledge", "lrg", 21, GemSlot.Shield, 3) with { Location = ItemLocation.Inventory, Position = new Point(0, 0) };
        var sword = Of("bsd", 22, new Stat(StatId.AllSkills, 1)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(3, 0) };
        var both = new Bank(staff, shield, sword) { WithMercenary = true };
        await both.Get<TownSeller>().SellAsync(both.Get<GameUi>());
        Assert.Equal(0, both.DialogsAsked);

        var alone = new Bank(staff, shield) { WithMercenary = true };
        await alone.Get<TownSeller>().SellAsync(alone.Get<GameUi>());
        Assert.Equal(0, alone.DialogsAsked);

        var worse = new Bank(staff, shield with { Location = ItemLocation.Stash },
            Of("lrg", 23, new Stat(StatId.MaxLife, 5)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(0, 0) }) { WithMercenary = true };
        await worse.Get<TownSeller>().SellAsync(worse.Get<GameUi>());
        Assert.NotEqual(0, worse.DialogsAsked);
    }

    [GoldenFact]
    public async Task A_broken_treasure_worth_repairing_is_carried_to_the_smith_not_stashed_or_sold()
    {
        var bank = new Bank([Broken("hlm") with { Quality = ItemQuality.Set }, Worn("skp"), .. Full(ItemLocation.Stash, 0)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(CarriedItem));
        Assert.Empty(bank.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public async Task With_the_personal_tab_full_a_treasure_goes_on_the_first_shared_page_with_room_and_comes_back_when_of_use()
    {
        var bank = new Bank([Idle("hlm"), Worn("crn"), .. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.SharedStash, bank.Where(CarriedItem));
        Assert.Equal(2, bank.Game.Inventory.Items.Single(i => i.Id == CarriedItem).Page);
        Assert.Empty(bank.Get<StashService>().ToSell);

        // Their crown gone, the helm is of use: taken from its page.
        bank.Game.Inventory = new Inventory { Items = [.. bank.Game.Inventory.Items.Where(i => i.Location != ItemLocation.Equipped)] };
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(CarriedItem));
    }

    [GoldenFact]
    public async Task With_every_page_full_a_broken_treasure_is_judged_as_the_smith_gives_it_back()
    {
        // Broken, and not worth wearing over the crown: repaired worth more than the caps in the stash, one of which goes.
        var bank = new Bank([Broken("hlm") with { Quality = ItemQuality.Unique }, Worn("crn", 500), .. Full(ItemLocation.Stash, 0),
            .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(CarriedItem));
        // (One cap makes way for it, and three more go to keep room to park in.)
        Assert.Equal(4, bank.Get<StashService>().ToSell.Count);
        Assert.DoesNotContain(CarriedItem, bank.Get<StashService>().ToSell);
    }

    /// <summary>Their Leaf staff, off for a dagger and a shield, was sold at the same visit (14 December 2026, run 2684).</summary>
    [GoldenFact]
    public async Task The_staff_the_character_has_just_replaced_is_stashed_not_sold_and_comes_back_when_better()
    {
        var theirHelm = Worn("crn") with { Id = new UnitId(10), Location = ItemLocation.Mercenary };
        // (+6 skills: the Leaf staff is one of their guides' runewords, 40 more since 2026-12-16, above a +4 dagger.)
        var (staff, dagger) = (Staff(), Dagger(skills: 6));
        var bank = new Bank(staff, dagger, theirHelm) { WithMercenary = true };
        bank.Get<FormerGear>().Replaced([staff], dagger);
        await bank.Get<TownSeller>().SellAsync(bank.Get<GameUi>());
        Assert.Equal(0, bank.DialogsAsked);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(CarriedItem));

        // (In the next game, whose unit ids are others. The dagger worse than it was thought: the staff is taken out to be worn.)
        bank = new Bank(staff with { Id = new UnitId(70), Location = ItemLocation.Stash }, Dagger(skills: 0));
        bank.Get<FormerGear>().Replaced([staff], dagger);
        // (Not before what the act does to them is known: the War Boots taken out and put back three seconds later, run4244 10:12:19, 27 December 2026.)
        bank.Get<GearEvaluator>().ResistWorthKnown = _ => false;
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(new UnitId(70)));
        bank.Get<GearEvaluator>().ResistWorthKnown = _ => true;
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(new UnitId(70)));
        Assert.Empty(bank.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public async Task What_the_character_wore_before_is_sold_two_levels_later_or_when_the_stash_has_no_room()
    {
        // (+6 skills: the Leaf staff is one of their guides' runewords, 40 more since 2026-12-16, above a +4 dagger.)
        var (staff, dagger) = (Staff(), Dagger(skills: 6));
        var bank = new Bank(staff with { Location = ItemLocation.Stash }, dagger);
        bank.Get<FormerGear>().Replaced([staff], dagger);
        bank.Level(59);
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(CarriedItem));
        bank.Level(60);
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(CarriedItem));
        Assert.Equal([CarriedItem], bank.Get<StashService>().ToSell);

        var full = new Bank([staff, dagger, .. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        full.Get<FormerGear>().Replaced([staff], dagger);
        await full.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Inventory, full.Where(CarriedItem));
        Assert.False(full.Get<FormerGear>().Holds(staff));
        // (Of the stash full of caps of no use, three go to keep room to park in; not the staff.)
        Assert.DoesNotContain(CarriedItem, full.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public async Task A_stash_full_of_treasures_of_no_use_lets_the_least_go_to_keep_room_to_park_in()
    {
        // (Run3602, 19 December 2026: every page full, nothing could be parked, and no rejuvenation was made in the cube.)
        var bank = new Bank([.. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        var going = bank.Get<StashService>().ToSell;
        // Three caps of four cells for the nine kept free, from their own page only: the shared pages are not theirs to judge.
        Assert.Equal(3, going.Count);
        Assert.All(going, id => Assert.InRange(id.Value, 1000u, 1099u));
        Assert.All(going, id => Assert.Equal(ItemLocation.Inventory, bank.Where(id)));
    }

    /// <summary>Kessra's wand of three levels of traps, bought for 19,750 gold and sold as left behind after a start (30 December 2026, run4495).</summary>
    [GoldenFact]
    public async Task After_a_start_the_best_weapon_in_the_stash_is_kept_as_worn_before_and_a_worse_one_sold()
    {
        Item Wand(uint id, int skills, int x) => Of("wnd", id, new Stat(StatId.AllSkills, skills)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Stash, Position = new Point(x, 0) };
        var bank = new Bank(Dagger(skills: 3), Wand(30, 1, 0), Wand(31, 2, 2));
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal([new UnitId(30)], bank.Get<StashService>().ToSell);
        Assert.Equal(ItemLocation.Stash, bank.Where(new UnitId(31)));
    }

    [GoldenFact]
    public void Only_one_former_weapon_is_kept_the_better()
    {
        // (+6 skills: the Leaf staff is one of their guides' runewords, 40 more since 2026-12-16, above a +4 dagger.)
        var (staff, dagger) = (Staff(), Dagger(skills: 6));
        var former = new Bank(staff, dagger).Get<FormerGear>();
        var wand = Of("wnd", 30, new Stat(StatId.AllSkills, 1)) with { Quality = ItemQuality.Magic };
        former.Replaced([wand], dagger);
        Assert.True(former.Holds(wand));
        former.Replaced([staff], dagger);
        var better = Of("cst", 31, new Stat(StatId.AllSkills, 6)) with { Quality = ItemQuality.Magic };
        former.Replaced([better], dagger);
        Assert.True(former.Holds(better));
        Assert.Equal([staff], former.LetGo([staff, better]));
        // Worn again, it is former gear no more.
        former.Replaced([dagger], better);
        Assert.False(former.Holds(better));
    }

    /// <summary>Their two-handed Spirit made, two helms in the bag and no place for their shield: the game refused the swap (14 December 2026, 13:11:09).</summary>
    [GoldenTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_bag_is_cleared_before_a_two_handed_sword_takes_off_their_weapon_and_their_shield(bool stashFull)
    {
        var sword = Of("clm", 80, new Stat(StatId.AllSkills, 8)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory };
        var shield = Of("lrg", 81, new Stat(StatId.Durability, 20), new Stat(StatId.MaxDurability, 20)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped };
        var helms = Enumerable.Range(0, 8).Select(i => Of("skp", 90 + (uint)i) with { Quality = i < 4 ? ItemQuality.Normal : ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(1 + i / 2 * 2, i % 2 * 2) }).ToList();
        IEnumerable<Item> stash = stashFull ? [.. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)] : [];
        var bank = new Bank([sword, shield, Dagger(skills: 0), Worn("crn"), .. helms, .. stash]) { BagStaysOpen = true };
        bank.Game.Menus = new OpenMenus { Inventory = true };
        var before = bank.Game.Inventory.Items.Select(i => i.Id).ToHashSet();

        await bank.Get<GearWearer>().WearUpgradesAsync(bank.Get<GameUi>());

        Assert.Equal(stashFull ? ItemLocation.Inventory : ItemLocation.Equipped, bank.Where(sword.Id));
        Assert.Equal(stashFull ? ItemLocation.Equipped : ItemLocation.Inventory, bank.Where(shield.Id));
        // Nothing half done, dropped or left in hand; the loot was for the vendor before it was for the stash.
        Assert.Equal(before, bank.Game.Inventory.Items.Select(i => i.Id).ToHashSet());
        Assert.DoesNotContain(bank.Game.Inventory.Items, i => i.Location == ItemLocation.Cursor);
        Assert.True(bank.DialogsAsked > 0);
        Assert.Equal(!stashFull, bank.Get<FormerGear>().Holds(shield));
        Assert.Equal(0, bank.Refusals);
    }

    // ---- The items ----

    private static Item Staff() => Data.RunewordCatalog.Simulate(Data.Runewords.First(r => r.Name == "Leaf"), RunewordPlanner.Planned(Data.FindItem("cst")!, 2), GemSlot.Weapon)
        with { Id = CarriedItem, Location = ItemLocation.Inventory, Position = new Point(0, 0) };

    private static Item Dagger(int skills) => Of("dir", 71, new Stat(StatId.AllSkills, skills)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Equipped };

    private static Item Of(string code, uint id, params Stat[] stats)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Stats = new StatList(stats) };
    }

    // (The game drops a durability of 0 from the stats: none read.)
    private static Item Broken(string code) => Of(code, CarriedItem.Value, new(StatId.MaxDurability, 24), new(StatId.Defense, 16), new(StatId.LightningResist, 30),
        new(StatId.AllSkills, 1)) with { IsBroken = true, Location = ItemLocation.Inventory };

    private static Item Idle(string code) => Of(code, CarriedItem.Value, new(StatId.Durability, 24), new(StatId.MaxDurability, 24), new(StatId.Defense, 16))
        with { Quality = ItemQuality.Unique, Location = ItemLocation.Inventory };

    // (Their old cap, or a crown of theirs, better than any other here.)
    private static Item Worn(string code, int resist = 40) => Of(code, 8, new Stat(StatId.Durability, 11), new Stat(StatId.MaxDurability, 18), new Stat(StatId.Defense, 8),
        new Stat(StatId.LightningResist, code == "crn" ? resist : 0), new Stat(StatId.AllSkills, code == "crn" ? 3 : 0)) with { Location = ItemLocation.Equipped };

    // Twenty-five different unique caps of 2 by 2, all 100 cells.
    private static IEnumerable<Item> Full(ItemLocation location, byte page) => Enumerable.Range(0, 25).Select(i =>
        Of("cap", 1000 + (uint)page * 100 + (uint)i, new(StatId.Durability, 12), new(StatId.MaxDurability, 12), new(StatId.Defense, 3))
            with { Quality = ItemQuality.Unique, FileIndex = 10_000 + page * 100 + i, Location = location, Page = page, Position = new Point(i % 5 * 2, i / 5 * 2) });
}
