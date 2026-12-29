using D2Dotnet.Automation.Farming;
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
/// The bag cleared into a stash that is laid out for it: every page before anything is given up, the things on a page moved
/// before another page counts as full, and the worst for its cells sold for a better one.
/// </summary>
public sealed class StashPackingTests
{
    private static readonly UnitId Find = new(7);

    private static GameDatabase Data => GoldenGame.Install!.Data;

    [GoldenFact]
    public async Task With_their_own_tab_and_the_first_page_full_the_next_of_five_pages_is_used_and_nothing_sold()
    {
        var bank = new Bank([Unique("plt", 7, 0, 0, ItemLocation.Inventory), .. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2),
            .. Full(ItemLocation.SharedStash, 3)]);
        bank.Game.Inventory = bank.Game.Inventory with { SharedStashPages = 5 };
        Assert.False(await bank.Get<StashService>().ClearBagAsync());
        Assert.Equal((ItemLocation.SharedStash, (byte)4), (bank.Where(Find), bank.Game.Inventory.Items.Single(i => i.Id == Find).Page));
        Assert.Empty(bank.Get<StashService>().ToSell);

        // And out again, from a page four turns on.
        Assert.True(await bank.Get<StashService>().TakeAsync([bank.Game.Inventory.Items.Single(i => i.Id == Find)], "to look at"));
        Assert.Equal(ItemLocation.Inventory, bank.Where(Find));
    }

    [GoldenFact]
    public async Task A_page_with_room_in_pieces_is_laid_out_for_the_find()
    {
        // Columns of 2 by 2 caps, every second one out: 16 free cells and nowhere four high.
        var pieces = Full(ItemLocation.Stash, 0).Where(i => i.Position is not ({ X: 0, Y: 0 } or { X: 4, Y: 4 })).ToList();
        // (Two caps out of the last shared page too, apart: room kept to park in beyond the find, none there for the find.)
        var last = Full(ItemLocation.SharedStash, 3).Where(i => i.Position is not ({ X: 0, Y: 0 } or { X: 4, Y: 4 })).ToList();
        var bank = new Bank([Unique("plt", 7, 0, 0, ItemLocation.Inventory), .. pieces, .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. last]);
        await bank.Get<StashService>().StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Stash, bank.Where(Find));
        Assert.Equal(pieces.Count + 50 + last.Count + 1, bank.Game.Inventory.Items.Count);
        Assert.DoesNotContain(bank.Game.Inventory.Items, i => i.Location == ItemLocation.Cursor);
        Assert.Empty(bank.Get<StashService>().ToSell);
    }

    [GoldenFact]
    public async Task With_every_page_full_the_worst_make_way_for_a_better_one_and_are_sold_in_the_same_visit_and_a_worse_one_is_sold_itself()
    {
        Item[] stored = [.. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)];
        // (Not worn, for another class's strength: kept for its worth.)
        var better = Unique("plt", 7, 0, 0, ItemLocation.Inventory, new Stat(StatId.AllSkills, 2), new Stat(StatId.Defense, 500));
        var bank = new Bank([better, .. stored]);
        Assert.True(await bank.Get<StashService>().ClearBagAsync());
        Assert.Equal(ItemLocation.Stash, bank.Where(Find));
        var sold = bank.Get<StashService>().ToSell;
        Assert.InRange(sold.Count, 1, 4);
        Assert.All(sold, s => Assert.Equal(ItemLocation.Inventory, bank.Where(s)));
        Assert.All(sold, s => Assert.True(bank.Get<WantedGuard>().MaySell(bank.Game.Inventory.Items.Single(i => i.Id == s))));
        Assert.Contains(TownTaskNames.Sell, TownVisitProfile.Full.Steps.Single(s => s.Task == TownTaskNames.ClearBag).IfChanged.Select(s => s.Task));
    }

    // A bag with no cell for anything to come out into: a treasure trades places with a lesser one of its size, though smaller ones are worth less still; with only smaller ones there
    // it is not carried on, but sold.
    // (A Unique Bardiche kept 8 cells through visit after visit: run4269 18:32:06, 27 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, true)]
    [InlineData(CharacterClass.Sorceress, false)]
    [InlineData(CharacterClass.Barbarian, false)]
    public async Task With_stash_and_bag_full_a_treasure_trades_places_with_a_lesser_one_or_is_sold(CharacterClass characterClass, bool lesserOfItsSize)
    {
        var find = Unique("vou", 7, 0, 0, ItemLocation.Inventory, new Stat(StatId.AllSkills, 3));
        var lesser = Unique("vou", 8, 0, 0, ItemLocation.Stash, new Stat(StatId.AllSkills, 1));
        var cubes = Enumerable.Range(0, 8).Select(i => new Item
        {
            Id = new UnitId(50 + (uint)i), Class = ItemId.HoradricCube, Info = Data.Items.Find(ItemId.HoradricCube), Quality = ItemQuality.Normal, IsIdentified = true,
            Location = ItemLocation.Inventory, Position = new Point(2 + i % 4 * 2, i / 4 * 2),
        });
        var own = Full(ItemLocation.Stash, 0).Where(i => !lesserOfItsSize || i.Position is not { X: 0, Y: < 4 });
        var bank = new Bank(characterClass, [find, .. cubes, .. own, .. lesserOfItsSize ? new[] { lesser } : [], .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2),
            .. Full(ItemLocation.SharedStash, 3)]) { Trades = true };
        Assert.True(await bank.Get<StashService>().ClearBagAsync());
        Assert.Equal(lesserOfItsSize ? ItemLocation.Stash : ItemLocation.Inventory, bank.Where(Find));
        Assert.Equal([new UnitId(lesserOfItsSize ? 8u : 7u)], bank.Get<StashService>().ToSell);
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public async Task What_the_character_will_wear_in_a_few_levels_takes_the_place_of_a_treasure_nobody_wants(CharacterClass characterClass)
    {
        var crown = Of("crn", 7, new Stat(StatId.Defense, 45), new Stat(StatId.LevelRequire, 62 - Data.FindItem("crn")!.RequiredLevel), new Stat(StatId.LightningResist, 40),
            new Stat(StatId.FireResist, 40), new Stat(StatId.MaxLife, 40)) with { Quality = ItemQuality.Rare, Location = ItemLocation.Inventory };
        var worn = Of("cap", 8, new Stat(StatId.Defense, 3)) with { Location = ItemLocation.Equipped };
        var bank = new Bank(characterClass, [crown, worn, .. Full(ItemLocation.Stash, 0), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        Assert.True(await bank.Get<StashService>().ClearBagAsync());
        Assert.Equal(ItemLocation.Stash, bank.Where(Find));
        Assert.Single(bank.Get<StashService>().ToSell);
    }

    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress)]
    [InlineData(CharacterClass.Barbarian)]
    public async Task The_character_leaves_with_charms_and_tools_alone(CharacterClass characterClass)
    {
        Item Carry(ItemId kind, uint id, int x, int y) => new()
        {
            Id = new UnitId(id), Class = kind, Info = Data.Items.Find(kind), Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Inventory, Position = new Point(x, y),
        };
        var bank = new Bank(characterClass, [Carry(ItemId.HoradricCube, 1, 0, 0), Carry(ItemId.TomeOfTownPortal, 2, 2, 0), Carry(ItemId.TirRune, 3, 3, 0), Carry(ItemId.RalRune, 4, 4, 0),
            Carry(ItemId.TirRune, 5, 5, 0), Unique("cap", 7, 0, 2, ItemLocation.Inventory)]);
        await bank.Get<StashService>().ClearBagAsync();
        Assert.Equal([ItemId.HoradricCube, ItemId.TomeOfTownPortal], bank.Game.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory).Select(i => i.Class).OrderBy(c => c == ItemId.HoradricCube ? 0 : 1));
    }

    [GoldenFact]
    public async Task A_base_in_the_stash_is_taken_out_for_its_runeword()
    {
        // The staff on the third shared page, its runes in their own tab: both into the bag (no stacks here).
        var staff = Of("sst", 7, new Stat(StatId.NumSockets, 2)) with { IsSocketed = true, Location = ItemLocation.SharedStash, Page = 3, Position = new Point(4, 4) };
        Item Rune(ItemId kind, uint id, int x) => new()
        {
            Id = new UnitId(id), Class = kind, Info = Data.Items.Find(kind), Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Stash, Position = new Point(x, 0),
        };
        var bank = new Bank(staff, Rune(ItemId.TirRune, 30, 0), Rune(ItemId.RalRune, 31, 1));
        // (The runes go in by the game: here they are put on the base's cell, which the bank does not allow.)
        await Assert.ThrowsAsync<InvalidOperationException>(() => bank.Get<RunewordCrafter>().MakeAllAsync());
        Assert.Equal(ItemLocation.Inventory, bank.Where(Find));
        Assert.Equal(ItemLocation.Inventory, bank.Where(new UnitId(31)));
    }

    // (Insight's Voulge in a full bag waited for four cells at once: run4213, 27 December 2026.)
    [GoldenFact]
    public async Task With_one_cell_free_a_runeword_s_runes_come_out_of_the_stash_one_at_a_time()
    {
        var staff = Of("sst", 7, new Stat(StatId.NumSockets, 2)) with { IsSocketed = true, Location = ItemLocation.Inventory, Position = new Point(0, 0) };
        Item Rune(ItemId kind, uint id, int x) => new()
        {
            Id = new UnitId(id), Class = kind, Info = Data.Items.Find(kind), Quality = ItemQuality.Normal, IsIdentified = true, Location = ItemLocation.Stash, Position = new Point(x, 0),
        };
        var (width, height) = (staff.Info!.InventoryWidth, staff.Info.InventoryHeight);
        var charms = Enumerable.Range(0, 40).Select(i => new Point(i % 10, i / 10)).Where(p => (p.X >= width || p.Y >= height) && p != new Point(9, 3))
            .Select((p, i) => Of("cm1", 300 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = p });
        var bank = new Bank([staff, .. charms, Rune(ItemId.TirRune, 30, 0), Rune(ItemId.RalRune, 31, 1), .. Full(ItemLocation.SharedStash, 1), .. Full(ItemLocation.SharedStash, 2), .. Full(ItemLocation.SharedStash, 3)]);
        // (As above: the first rune's click on the base is the bank's end.)
        await Assert.ThrowsAsync<InvalidOperationException>(() => bank.Get<RunewordCrafter>().MakeAllAsync());
        Assert.Equal(ItemLocation.Stash, bank.Where(new UnitId(31)));
    }

    [GoldenFact]
    public async Task The_bag_is_laid_out_once_and_then_left()
    {
        var bank = new Bank(Unique("cap", 7, 4, 1, ItemLocation.Inventory), Unique("hlm", 8, 1, 2, ItemLocation.Inventory), Unique("plt", 9, 7, 0, ItemLocation.Inventory));
        var packer = bank.Get<InventoryPacker>();
        await packer.PackInventoryAsync(bank.Get<GameUi>());
        var clicks = bank.Clicks;
        Assert.True(clicks > 0);
        Assert.True(InventoryRoom.HasReserve(bank.Game.Inventory.Items));
        await packer.PackInventoryAsync(bank.Get<GameUi>());
        Assert.Equal(clicks, bank.Clicks);
    }

    [GoldenFact]
    public async Task With_the_bag_full_of_charms_they_are_parked_for_an_armour_from_the_stash_and_carried_again_after()
    {
        // (2026-12-16: the bag full of grand charms, no room for the best outfit's armour: the gauntlets came out alone.)
        var charms = Enumerable.Range(0, 10).Select(i => Of("cm3", 300 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 0) })
            .Concat(Enumerable.Range(0, 10).Select(i => Of("cm1", 400 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 3) }))
            .ToList();
        var armour = Unique("plt", 7, 0, 0, ItemLocation.Stash);
        var bank = new Bank([.. charms, armour]);
        var stash = bank.Get<StashService>();

        Assert.True(await stash.ParkForAsync([armour], new HashSet<UnitId>()));
        Assert.True(await stash.TakeAsync([bank.Game.Inventory.Items.Single(i => i.Id == Find)], "to wear"));
        Assert.Equal(ItemLocation.Inventory, bank.Where(Find));
        var parked = charms.Where(c => bank.Where(c.Id) == ItemLocation.Stash).ToList();
        Assert.NotEmpty(parked);

        // The armour put back (worn, in the game): the charms are carried again.
        bank.Game.Inventory = bank.Game.Inventory with { Items = [.. bank.Game.Inventory.Items.Where(i => i.Id != Find)] };
        await stash.ReturnParkedAsync();
        Assert.All(charms, c => Assert.Equal(ItemLocation.Inventory, bank.Where(c.Id)));
    }

    // (A Light Crossbow taken out to be sold went back in, unsold: run4274 20:06:21-20:06:29, 27 December 2026.)
    [GoldenFact]
    public async Task What_was_taken_out_to_be_sold_is_not_parked_again()
    {
        var charms = Enumerable.Range(0, 6).Select(i => Of("cm3", 300 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 0) }).ToList();
        var bow = Unique("lxb", 7, 7, 0, ItemLocation.Inventory);
        var bank = new Bank([.. charms, bow]);
        var (stash, funds) = (bank.Get<StashService>(), bank.Get<IFundsRequests>());
        stash.ToSell.Add(bow.Id);
        funds.Request(5000, "a test");
        funds.BeginFarming();
        await stash.ReturnParkedAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(bow.Id));
        Assert.All(charms, c => Assert.Equal(ItemLocation.Inventory, bank.Where(c.Id))); // (its own room is the finds' once it is sold)
    }

    // (An Arbalest, a Tulwar and a Grand Charm brought home to be sold were parked in a full stash: run4336 10:46:27, 28 December 2026.)
    [GoldenTheory]
    [InlineData(true, false)] // sold next: its room is the finds'
    [InlineData(false, true)] // not known for what it is: it stays theirs, and something makes room
    public async Task While_gold_is_hunted_the_loot_about_to_be_sold_makes_the_room_itself(bool identified, bool parked)
    {
        var charms = Charms(6);
        var loot = Unique("plt", 7, 7, 0, ItemLocation.Inventory) with { Quality = ItemQuality.Magic, IsIdentified = identified };
        var bank = new Bank([.. charms, loot]);
        var (stash, funds) = (bank.Get<StashService>(), bank.Get<IFundsRequests>());
        funds.Request(5000, "a test");
        funds.BeginFarming();
        await stash.ReturnParkedAsync();
        Assert.Equal(parked, bank.Game.Inventory.Items.Any(i => i.Location == ItemLocation.Stash));
    }

    // (Twelve pieces of loot parked in a full stash and never sold: run4337 10:56:24, 28 December 2026.)
    [GoldenFact]
    public async Task Parked_loot_of_no_use_comes_out_for_the_next_sale_and_the_charms_stay_parked()
    {
        var charms = Enumerable.Range(0, 6).Select(i => Of("cm3", 300 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 0) }).ToList();
        var loot = Unique("plt", 7, 7, 0, ItemLocation.Inventory) with { Quality = ItemQuality.Magic };
        var bank = new Bank([.. charms, loot]);
        var (stash, funds) = (bank.Get<StashService>(), bank.Get<IFundsRequests>());
        Assert.True(await stash.ParkForAsync([Unique("bar", 8, 0, 0, ItemLocation.Stash), Unique("bar", 9, 0, 0, ItemLocation.Stash)], charms.Take(5).Select(c => c.Id).ToHashSet()));
        Assert.Equal(ItemLocation.Stash, bank.Where(loot.Id));
        funds.Request(5000, "a test");
        funds.BeginFarming();
        await stash.StoreTreasuresAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(loot.Id));
        Assert.Contains(loot.Id, stash.ToSell);
        Assert.All(charms, c => Assert.DoesNotContain(c.Id, stash.ToSell));
    }

    // (Seven magic pieces unread and three plain bows left in a full stash by a restart, never sold: run4444 16:57:16, 29 December 2026.)
    [GoldenFact]
    public async Task Loot_parked_before_a_restart_comes_out_for_the_next_sale_and_what_is_unread_to_be_read()
    {
        Item Left(string code, uint id, int x, ItemLocation location, ItemQuality quality, bool read = true) =>
            Unique(code, id, x, 0, location) with { Quality = quality, IsIdentified = read, Page = location == ItemLocation.SharedStash ? (byte)1 : (byte)0 };
        var (sold, unread, treasure) = (Left("plt", 7, 0, ItemLocation.Stash, ItemQuality.Magic), Left("dgr", 8, 2, ItemLocation.Stash, ItemQuality.Magic, read: false),
            Left("bar", 9, 4, ItemLocation.Stash, ItemQuality.Unique));
        var (theirs, nobodys) = (Left("plt", 10, 0, ItemLocation.SharedStash, ItemQuality.Magic), Left("dgr", 11, 2, ItemLocation.SharedStash, ItemQuality.Rare, read: false));
        var bank = new Bank([sold, unread, treasure, theirs, nobodys]);
        var stash = bank.Get<StashService>();
        await stash.StoreTreasuresAsync();
        Assert.All([sold, unread, nobodys], i => Assert.Equal(ItemLocation.Inventory, bank.Where(i.Id)));
        Assert.Equal(ItemLocation.Stash, bank.Where(treasure.Id));
        Assert.Equal(ItemLocation.SharedStash, bank.Where(theirs.Id)); // (another of the account's, as far as anyone knows)
        Assert.Equal([sold.Id], stash.ToSell);
    }

    // (24 cells of charms, and eight rares left lying in one hunt for gold: run4273 19:20:49-19:40:35, 27 December 2026.)
    [GoldenFact]
    public async Task While_gold_is_hunted_charms_make_room_for_two_finds_and_are_carried_again_after()
    {
        var charms = Charms(6);
        Item Tool(string code, uint id, int x, int y) => Of(code, id) with { Location = ItemLocation.Inventory, Position = new Point(x, y) };
        var bank = new Bank([.. charms, Tool("box", 20, 8, 0), Tool("tbk", 21, 8, 2), Tool("ibk", 22, 9, 2)]);
        var (stash, funds) = (bank.Get<StashService>(), bank.Get<IFundsRequests>());
        funds.Request(5000, "a test");
        funds.BeginFarming();
        await stash.ReturnParkedAsync();
        Assert.True(InventoryRoom.FitsLaidOut([.. bank.Game.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory)], [Unique("bar", 7, 0, 0, ItemLocation.Stash), Unique("bar", 8, 0, 0, ItemLocation.Stash)]));
        var parked = charms.Count(c => bank.Where(c.Id) == ItemLocation.Stash);
        Assert.InRange(parked, 2, 3);
        await stash.ReturnParkedAsync(); // (another visit of the hunt: they stay)
        Assert.Equal(parked, charms.Count(c => bank.Where(c.Id) == ItemLocation.Stash));

        funds.Satisfied();
        await stash.ReturnParkedAsync();
        Assert.All(charms, c => Assert.Equal(ItemLocation.Inventory, bank.Where(c.Id)));
    }

    // (29 fire resistance carried 30 over the cap, and charms for 95 life in the stash: run4268 18:03:45, 27 December 2026.)
    [GoldenTheory]
    [InlineData(CharacterClass.Sorceress, 200, true)] // over the cap in Hell: life instead
    [InlineData(CharacterClass.Barbarian, 200, true)]
    [InlineData(CharacterClass.Sorceress, 100, false)] // needed
    public async Task A_charm_whose_resistance_is_over_the_cap_gives_way_to_one_of_life_in_the_stash(CharacterClass characterClass, int worn, bool swapped)
    {
        Item Charm(uint id, ItemLocation location, int x, Stat stat) => Of("cm3", id, stat) with { Quality = ItemQuality.Magic, Location = location, Position = new Point(x, 0) };
        var armour = Of("plt", 9, new Stat(StatId.FireResist, worn), new Stat(StatId.Durability, 20), new Stat(StatId.MaxDurability, 20)) with { Location = ItemLocation.Equipped };
        var carried = Enumerable.Range(0, 6).Select(n => Charm(300 + (uint)n, ItemLocation.Inventory, n, n == 0 ? new Stat(StatId.FireResist, 29) : new Stat(StatId.MaxLife, 30))).ToList();
        var bank = new Bank(characterClass, [armour, .. carried, Charm(400, ItemLocation.Stash, 0, new Stat(StatId.MaxLife, 25))]);
        bank.Get<GearEvaluator>().Difficulty = Difficulty.Hell;
        await bank.Get<StashService>().CarryBestCharmsAsync();
        Assert.Equal(swapped ? ItemLocation.Inventory : ItemLocation.Stash, bank.Where(new UnitId(400)));
        Assert.Equal(swapped, bank.Where(new UnitId(300)) is ItemLocation.Stash or ItemLocation.SharedStash);
        Assert.All(carried.Skip(1), c => Assert.Equal(ItemLocation.Inventory, bank.Where(c.Id)));
    }

    // (Three charms, 49 life, forgotten in the stash by a restart: run4267 17:53:00 to run4268 18:03:45, 27 December 2026.)
    [GoldenFact]
    public async Task Charms_parked_before_a_restart_are_carried_again_as_the_best_of_the_stash()
    {
        var charms = Enumerable.Range(0, 10).Select(i => Of("cm3", 300 + (uint)i, new Stat(StatId.MaxLife, i / 2)) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 0) })
            .Concat(Enumerable.Range(0, 10).Select(i => Of("cm1", 400 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 3) }))
            .ToList();
        var before = new Bank([.. charms]);
        Assert.True(await before.Get<StashService>().ParkForAsync([Unique("plt", 7, 0, 0, ItemLocation.Stash)], new HashSet<UnitId>()));
        var stashed = before.Game.Inventory.Items.Count(i => i.Location == ItemLocation.Stash);
        Assert.True(stashed > 0);

        // (Another game, whose unit ids are others.)
        var after = new Bank([.. before.Game.Inventory.Items.Select(i => i with { Id = new UnitId(i.Id.Value + 1000) })]);
        await after.Get<StashService>().CarryBestCharmsAsync();
        Assert.All(after.Game.Inventory.Items.Where(i => i.Stats.GetValue(StatId.MaxLife) > 0), i => Assert.Equal(ItemLocation.Inventory, i.Location));
    }

    // (Malice in a Pike, just made for the mercenary, went into the stash for the next runeword's base and stayed there: run4074 08:22:26, 25 December 2026.)
    [GoldenFact]
    public async Task What_is_put_on_next_is_not_parked_while_charms_make_the_room_and_is_carried_again_before_them()
    {
        var charms = Enumerable.Range(0, 8).Select(i => Of("cm3", 300 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(2 + i, 0) }).ToList();
        var toWear = Of("qui", 8, new Stat(StatId.Defense, 11), new Stat(StatId.Durability, 20), new Stat(StatId.MaxDurability, 20)) with { Location = ItemLocation.Inventory, Position = new Point(0, 0) };
        var armour = Unique("plt", 7, 0, 0, ItemLocation.Stash);
        var bank = new Bank([toWear, .. charms, armour]);
        var stash = bank.Get<StashService>();

        Assert.True(await stash.ParkForAsync([armour], new HashSet<UnitId>()));
        Assert.Equal(ItemLocation.Inventory, bank.Where(toWear.Id));
        Assert.Equal(2, charms.Count(c => bank.Where(c.Id) == ItemLocation.Stash));
    }

    [GoldenFact]
    public async Task One_piece_of_use_now_is_taken_from_the_stash_though_the_bag_is_full_of_charms()
    {
        var charms = Enumerable.Range(0, 10).Select(i => Of("cm3", 300 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 0) })
            .Concat(Enumerable.Range(0, 10).Select(i => Of("cm1", 400 + (uint)i) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 3) }));
        var toWear = Of("qui", 8, new Stat(StatId.Defense, 11), new Stat(StatId.Durability, 20), new Stat(StatId.MaxDurability, 20)) with { Quality = ItemQuality.Unique, Location = ItemLocation.Stash, Position = new Point(0, 0) };
        var bank = new Bank([.. charms, toWear]);
        await bank.Get<StashService>().TakeUpgradesAsync();
        Assert.Equal(ItemLocation.Inventory, bank.Where(toWear.Id));
    }

    // Grand charms worth carrying, side by side.
    private static List<Item> Charms(int count) => [.. Enumerable.Range(0, count).Select(i => Of("cm3", 300 + (uint)i, new Stat(StatId.MaxLife, 40))
        with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(i, 0) })];

    private static Item Of(string code, uint id, params Stat[] stats)
    {
        var info = Data.FindItem(code)!;
        return new Item { Id = new UnitId(id), Class = info.Id, Info = info, Quality = ItemQuality.Normal, IsIdentified = true, Stats = new StatList(stats) };
    }

    // (None the character can wear, now or soon: kept for what it is worth.)
    [GoldenFact]
    public async Task Of_two_copies_of_a_unique_the_one_with_the_worse_rolls_is_sold_also_from_a_shared_page()
    {
        Item Copy(uint id, int defense, ItemLocation location, byte page, bool ethereal = false) =>
            Unique("cap", id, 0, 0, location, new Stat(StatId.Defense, defense)) with { FileIndex = 20_000, Page = page, IsEthereal = ethereal };
        var (better, worse, ethereal) = (Copy(1, 30, ItemLocation.Stash, 0), Copy(2, 20, ItemLocation.SharedStash, 1), Copy(3, 10, ItemLocation.SharedStash, 2, ethereal: true));
        var bank = new Bank([better, worse, ethereal]);
        var stash = bank.Get<StashService>();
        await stash.StoreTreasuresAsync();
        Assert.Equal([worse.Id], stash.ToSell);
        Assert.Equal(ItemLocation.Inventory, bank.Where(worse.Id));
        Assert.Equal(ItemLocation.Stash, bank.Where(better.Id));
    }

    [GoldenFact]
    public void With_no_place_for_a_big_weapon_the_bag_is_laid_out_for_an_armour()
    {
        // Every cell of the bag but six in two places: two charms of three cells between them lie in the way of a 2 by 3.
        Item Charm(uint id, int x, int y, string code) => Of(code, id) with { Quality = ItemQuality.Magic, Location = ItemLocation.Inventory, Position = new Point(x, y) };
        List<Item> bag = [.. Enumerable.Range(0, 10).Where(x => x is not (3 or 6)).Select(x => Charm((uint)x + 1, x, 0, "cm3")),
            .. Enumerable.Range(0, 10).Select(x => Charm((uint)x + 20, x, 3, "cm1"))];
        Assert.False(InventoryRoom.Fits(bag, 2, 3));
        Assert.Equal((2, 3), InventoryRoom.BiggestBlock(bag));
        Assert.Null(InventoryRoom.BiggestBlock([.. bag, Charm(40, 3, 0, "cm3"), Charm(41, 6, 0, "cm3")]));
    }

    [GoldenFact]
    public void Two_of_a_ring_are_kept_and_the_worst_of_three_is_not()
    {
        var rings = new[] { 5, 9, 7 }.Select((v, i) => Unique("rin", (uint)i + 1, 0, 0, ItemLocation.Stash, new Stat(StatId.MaxMana, v)) with { FileIndex = 20_000 }).ToList();
        Assert.Empty(KeepPolicy.WorseCopies(rings.Take(2)));
        Assert.Equal([rings[0]], KeepPolicy.WorseCopies(rings));
    }

    private static Item Unique(string code, uint id, int x, int y, ItemLocation location, params Stat[] more) =>
        Of(code, id, [new(StatId.LevelRequire, 90), new(StatId.Durability, 24), new(StatId.MaxDurability, 24), .. more.Any(s => s.Id == StatId.Defense) ? more : [new Stat(StatId.Defense, 3), .. more]])
            with { Quality = ItemQuality.Unique, FileIndex = 10_000 + (int)id, Location = location, Position = new Point(x, y) };

    // Twenty-five unique caps of 2 by 2, all 100 cells.
    private static IEnumerable<Item> Full(ItemLocation location, byte page) => Enumerable.Range(0, 25).Select(i =>
        Unique("cap", 1000 + (uint)page * 100 + (uint)i, i % 5 * 2, i / 5 * 2, location) with { Page = page });
}
