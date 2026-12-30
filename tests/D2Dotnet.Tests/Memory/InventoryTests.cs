using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Tests.Memory;

/// <summary>item.go.</summary>
public sealed class InventoryTests
{
    private const uint MainId = 500;
    private const uint Stash1 = 602, Stash2 = 603, Stash3 = 601;
    private const uint SharedStashWord5 = 1u << 26; // state 186

    /// <summary>A main player at (100, 100) and four shared stash units whose orders sort them 602, 603, 601, 604.</summary>
    private static GameImage WithPlayers()
    {
        var image = new GameImage();
        image.AddPlayer(new PlayerSpec
        {
            UnitId = MainId, Name = "Main", X = 100, Y = 100, IsMain = true,
            BaseStats = [new RawStat(StatId.Gold, 5000), new RawStat(StatId.StashGold, 100)],
        });
        void Stash(uint id, ulong order, uint gold) => image.AddPlayer(new PlayerSpec
        {
            UnitId = id, Name = "Stash", StashOrder = order, StateWords = [0, 0, 0, 0, 0, SharedStashWord5],
            BaseStats = [new RawStat(StatId.StashGold, gold)], Bucket = 1,
        });
        Stash(Stash3, 30, 400);
        Stash(Stash1, 10, 200);
        Stash(Stash2, 20, 300);
        Stash(604, 40, 999);
        return image;
    }

    private static Inventory Read(GameImage image) => image.Reader().ReadInventory();

    [Fact]
    public void Gold_ComesFromTheMainPlayerAndTheFirstThreeStashUnitsInOrder()
    {
        var inv = Read(WithPlayers());
        Assert.Equal(5000, inv.Gold);
        Assert.Equal([100, 200, 300, 400], inv.StashGold);
        Assert.Empty(inv.Items);
        Assert.Empty(inv.Belt.Items);
        Assert.Null(inv.Belt.Equipped);
    }

    [Fact]
    public void Gold_WithoutStashUnits_OrWithoutAMainPlayer()
    {
        var image = new GameImage();
        image.AddPlayer(new PlayerSpec { UnitId = MainId, Name = "Main", IsMain = true, BaseStats = [new RawStat(StatId.StashGold, 7)] });
        var inv = Read(image);
        Assert.Equal(0, inv.Gold);
        Assert.Equal([7, 0, 0, 0], inv.StashGold);

        Assert.Equal([0, 0, 0, 0], Read(new GameImage()).StashGold);
    }

    [Fact]
    public void AnItemsSocketsItsAffixesAndItsStoredStats()
    {
        var image = WithPlayers();
        var stats = image.ItemStats(fullStats: [new RawStat(StatId.LifePerLevel, 2560), new RawStat(StatId.MaxLife, 20 << 8)]);
        var helm = image.AddItem(0, 10, 1, MainId, quality: 4, flags: 0x810, statsEx: stats);
        var data = image.Memory.ReadU64(helm + 0x10);
        image.Memory.WriteU32(data + 0x48, 7); // the first magic prefix
        image.Memory.WriteU64(helm + 0x90, image.Memory.Alloc(0x100));
        var rune = image.AddItem(0, 11, 6, MainId, bucket: 1);
        image.SetInventoryList(helm, rune);
        image.AddItem(0, 12, 1, MainId, bucket: 2);

        var items = Read(image).Items.ToDictionary(i => i.Id.Value);
        Assert.Equal(new UnitId(10), items[11].SocketedIn);
        Assert.Null(items[10].SocketedIn);
        Assert.Equal(7, items[10].Affixes?.MagicPrefix);
        // (1.25 life a level, of which the rescaled stat keeps the whole point.)
        Assert.Equal(2560, items[10].RawStats.GetValue(StatId.LifePerLevel));
        Assert.Null(items[10].RawStats.GetValue(StatId.MaxLife));
        Assert.Null(items[12].Affixes);
    }

    [Fact]
    public void A_rare_item_has_up_to_three_prefixes_and_three_suffixes()
    {
        var image = WithPlayers();
        var ring = image.AddItem(0, 10, 1, MainId, quality: 6, flags: 0x810);
        var data = image.Memory.ReadU64(ring + 0x10);
        image.Memory.WriteU32(data + 0x48, 7 | (8 << 16));
        image.Memory.WriteU32(data + 0x4E, 9);
        image.Memory.WriteU32(data + 0x50, 10);
        image.SetInventoryList(ring);

        var affixes = Assert.Single(Read(image).Items).Affixes!;
        Assert.Equal((7, 9), (affixes.MagicPrefix, affixes.MagicSuffix));
        Assert.Equal([8, 10], affixes.More);
    }

    [Fact]
    public void Equipped_ByTheMercenary_IsMercenary_ByAnyoneElse_LeftOut()
    {
        var image = WithPlayers();
        // In a running game the mercenary's items are owned by no one (0xFFFFFFFF): its inventory list holds them.
        var guard = image.AddMonster((uint)MonsterId.Guard, 700, 102, 100, stats: [new RawStat(StatId.Life, 100 * 256), new RawStat(StatId.Experience, 5000)]);
        var helm = image.AddItem(10, 1, 1, 0xFFFF_FFFF, x: 4);
        image.SetInventoryList(guard, helm);
        image.AddItem(11, 2, 1, 0xFFFF_FFFF, x: 1);

        var item = Assert.Single(Read(image).Items);
        Assert.Equal(1u, item.Id.Value);
        Assert.Equal(ItemLocation.Mercenary, item.Location);
        Assert.Equal(4, item.Position.X);
    }

    [Fact]
    public void CursorMode_IsHeldOnlyForTheItemTheInventoryRecordHolds()
    {
        // The held ring and the staff put into the orifice are both in the cursor mode, owned by no one; the inventory
        // record's +0x40 names the held one.
        var image = new GameImage();
        var main = image.AddPlayer(new PlayerSpec { UnitId = MainId, Name = "Main", IsMain = true });
        var ring = image.AddItem(10, 46, 4, 0xFFFF_FFFF, invPage: 255);
        image.AddItem(11, 43, 4, 0xFFFF_FFFF, invPage: 255);
        image.SetInventoryList(main);
        image.SetCursorItem(main, ring);

        var item = Assert.Single(Read(image).Items);
        Assert.Equal(46u, item.Id.Value);
        Assert.Equal(ItemLocation.Cursor, item.Location);

        image.SetCursorItem(main, 0);
        Assert.Empty(Read(image).Items);
    }

    [Fact]
    public void Items_InTheInventoryListButNotTheTable_AreListedOnce()
    {
        var image = new GameImage();
        var main = image.AddPlayer(new PlayerSpec { UnitId = MainId, Name = "Main", IsMain = true });
        var both = image.AddItem(10, 1, 0, MainId, x: 1);
        var listOnly = image.AddItem(11, 2, 0, MainId, x: 2, inTable: false);
        image.SetInventoryList(main, both, listOnly);

        var items = Read(image).Items;
        Assert.Equal([1u, 2u], items.Select(i => i.Id.Value).Order());
    }

    public static TheoryData<uint, uint, byte, uint, ItemLocation, byte> Locations => new()
    {
        // where, owner, inventory page, flags => location, page
        { 0, 2, 0, 0, ItemLocation.SharedStash, 1 },
        { 0, Stash1, 5, 0, ItemLocation.SharedStash, 1 },
        { 0, 3, 0, 0, ItemLocation.SharedStash, 2 },
        { 0, Stash2, 0, 0, ItemLocation.SharedStash, 2 },
        { 0, 4, 9, 0, ItemLocation.SharedStash, 3 },
        { 0, Stash3, 0, 0, ItemLocation.SharedStash, 3 },
        { 0, 0xFFFF_FFFF, 7, 0x2000, ItemLocation.Vendor, 7 },
        { 0, MainId, 0, 0, ItemLocation.Inventory, 0 },
        { 0, 1, 0, 0, ItemLocation.Inventory, 0 },
        { 0, MainId, 4, 0, ItemLocation.Stash, 0 },
        { 0, MainId, 3, 0, ItemLocation.Cube, 0 },
        { 1, MainId, 3, 0, ItemLocation.Equipped, 3 },
        { 1, 1, 0, 0, ItemLocation.Equipped, 0 },
        { 2, MainId, 0, 0, ItemLocation.Belt, 0 },
        { 2, 1, 0, 0, ItemLocation.Belt, 0 },
        { 3, 77, 2, 0, ItemLocation.Ground, 2 },
        { 5, 77, 0, 0, ItemLocation.Ground, 0 },
        { 4, 77, 0, 0, ItemLocation.Cursor, 0 },
        { 6, 77, 0, 0, ItemLocation.Socket, 0 },
    };

    [Theory]
    [MemberData(nameof(Locations))]
    public void Location_FollowsTheGameRules(uint where, uint owner, byte page, uint flags, ItemLocation expected, byte expectedPage)
    {
        var image = WithPlayers();
        image.AddItem(10, 1, where, owner, invPage: page, flags: flags);
        var inv = Read(image);

        var item = expected == ItemLocation.Belt ? Assert.Single(inv.Belt.Items) : Assert.Single(inv.Items);
        Assert.Equal(expected, item.Location);
        Assert.Equal(expectedPage, item.Page);
        if (expected == ItemLocation.Belt)
            Assert.Empty(inv.Items);
    }

    [Theory]
    [InlineData(0u, 77u, 0u)]           // no owner matches
    [InlineData(0u, 0xFFFF_FFFFu, 0u)]  // vendor owner without the vendor flag
    [InlineData(0u, 77u, 0x2000u)]      // vendor flag without the vendor owner
    [InlineData(1u, 77u, 0u)]           // equipped on someone else
    [InlineData(2u, 77u, 0u)]           // someone else's belt
    [InlineData(7u, MainId, 0u)]        // unknown location
    public void UnknownLocations_AreLeftOut(uint where, uint owner, uint flags)
    {
        var image = WithPlayers();
        image.AddItem(10, 1, where, owner, flags: flags);
        var inv = Read(image);
        Assert.Empty(inv.Items);
        Assert.Empty(inv.Belt.Items);
    }

    [Fact]
    public void InventoryItem_WithFewerThanThreeStashUnits_IsRead()
    {
        // d2go panicked indexing the missing stash unit.
        var image = new GameImage();
        image.AddPlayer(new PlayerSpec { UnitId = MainId, Name = "Main", IsMain = true });
        image.AddItem(10, 1, 0, MainId);
        image.AddItem(10, 2, 0, 3);
        var inv = Read(image);
        Assert.Equal([ItemLocation.Inventory, ItemLocation.SharedStash], inv.Items.OrderBy(i => i.Id.Value).Select(i => i.Location));
    }

    [Fact]
    public void ItemsOfAMissingMainPlayer_AreOnlyThoseOfOwner1()
    {
        var image = new GameImage();
        image.AddItem(10, 1, 0, 0);
        image.AddItem(10, 2, 0, 1);
        Assert.Equal(2u, Assert.Single(Read(image).Items).Id.Value);
    }

    [Fact]
    public void EquippedBelt_IsTheBelt()
    {
        var image = WithPlayers();
        image.AddItem((uint)ItemId.Buckler, 1, 1, MainId);
        image.AddItem((uint)ItemId.HeavyBelt, 2, 1, MainId);
        image.AddItem((uint)ItemId.Sash, 3, 1, 77); // not ours: unknown, not our belt
        var inv = Read(image);

        Assert.Equal(ItemId.HeavyBelt, inv.Belt.Equipped);
        Assert.Equal(3, inv.Belt.Rows);
        Assert.Equal([1u, 2u], inv.Items.Select(i => i.Id.Value).Order());
    }

    [Fact]
    public void Items_HaveTheirFieldsFlagsAndBaseItem()
    {
        var image = WithPlayers();
        image.AddItem(0, 0x8000_0001, 3, 0, quality: 7, flags: 0x00400000 | 0x00000010 | 0x04000000, x: 300, y: 400);
        image.AddItem((uint)ItemId.HealingPotion, 2, 3, 0, quality: 4, flags: 0x00000010 | 0x00000100, x: 101, y: 100);
        image.AddItem(2, 3, 4, 0, unitType: 3); // not an item unit
        image.AddItem(9999, 4, 4, 0, x: 1000); // an id the game data does not have
        var inv = Read(image);

        Assert.Equal(3, inv.Items.Count);
        var near = inv.Items[0];
        Assert.Equal(ItemId.HealingPotion, near.Class);
        Assert.Equal($"Item{(int)ItemId.HealingPotion}", near.Info?.Name);
        Assert.True(near.IsHealingPotion);
        Assert.Equal(ItemQuality.Magic, near.Quality);
        Assert.Equal(new Point(101, 100), near.Position);
        Assert.True(near.IsIdentified);
        Assert.True(near.IsBroken);
        Assert.False(near.IsEthereal);
        Assert.False(near.IsRuneword);

        var far = inv.Items[1];
        Assert.Equal(new UnitId(0x8000_0001), far.Id);
        Assert.Equal(ItemQuality.Unique, far.Quality);
        Assert.True(far.IsEthereal && far.IsIdentified && far.IsRuneword);
        Assert.False(far.IsBroken);

        Assert.Null(inv.Items[2].Info);
    }

    [Fact]
    public void Items_AreSortedByDistanceFromTheMainPlayer_BeltItemsKeepTheirOrder()
    {
        var image = WithPlayers();
        image.AddItem(1, 1, 3, 0, x: 200, y: 100, bucket: 0);
        image.AddItem(1, 2, 3, 0, x: 100, y: 100, bucket: 5);
        image.AddItem(1, 3, 3, 0, x: 100, y: 200, bucket: 5); // ties with unit 1: stays after it
        image.AddItem(1, 4, 2, MainId, x: 3, y: 0, bucket: 0);
        image.AddItem(1, 5, 2, MainId, x: 0, y: 0, bucket: 9);
        var inv = Read(image);

        Assert.Equal([2u, 1u, 3u], inv.Items.Select(i => i.Id.Value));
        Assert.Equal([4u, 5u], inv.Belt.Items.Select(i => i.Id.Value));
    }

    [Fact]
    public void Items_Hover_NeedsUnitType4()
    {
        var image = WithPlayers();
        image.AddItem(1, 9, 3, 0);
        image.SetHover(1, 4, 9);
        Assert.True(Assert.Single(Read(image).Items).IsHovered);

        image.SetHover(1, 2, 9);
        Assert.False(Assert.Single(Read(image).Items).IsHovered);
    }

    [Fact]
    public void Items_ReadTheirStats()
    {
        var image = WithPlayers();
        var stats = image.ItemStats(baseStats: [new RawStat(StatId.Defense, 50)], fullStats: [new RawStat(StatId.Defense, 75), new RawStat(StatId.MaxLife, 20 << 8)]);
        image.AddItem(1, 1, 3, 0, statsEx: stats);
        var item = Assert.Single(Read(image).Items);

        Assert.Equal([new Stat(StatId.Defense, 50)], item.BaseStats);
        Assert.Equal([new Stat(StatId.Defense, 75), new Stat(StatId.MaxLife, 20)], item.Stats);
        Assert.Equal(75, item.GetStat(StatId.Defense));
    }

    [Fact]
    public void ItemStats_AreTheBaseAndFullLists_NotTheLinkedLists()
    {
        // The list linked from +0x70 leads to other items' lists (a Breast Plate read a staff's two-handed damage):
        // only the item's own two lists count.
        var image = new GameImage();
        var other = image.StatListNode(0x80000000, [new RawStat(StatId.TwoHandedMinDamage, 4)]);
        var stats = image.ItemStats([new RawStat(StatId.Defense, 59)], [new RawStat(StatId.Defense, 113), new RawStat(StatId.FireResist, 6)],
            flags: 0x8000_0000, lastStatsList: other);

        var (b, f) = image.Reader().ReadItemStats((nuint)stats);
        Assert.Equal([new Stat(StatId.Defense, 59)], b);
        Assert.Equal([new Stat(StatId.Defense, 113), new Stat(StatId.FireResist, 6)], f);
    }

    [Fact]
    public void ItemStats_WithAnEmptyFullList_AreTheBaseList()
    {
        var image = new GameImage();
        var stats = image.ItemStats([new RawStat(StatId.Defense, 25)], []);

        var (b, f) = image.Reader().ReadItemStats((nuint)stats);
        Assert.Equal([new Stat(StatId.Defense, 25)], b);
        Assert.Equal(b, f);
    }

    // (Of 449 items some 400 lay in the stash, read anew for 12 to 22 ms by every pick-up, walk and fight; run4495 05:50, 30 December 2026.)
    [Fact]
    public void What_lies_in_the_stash_is_read_anew_only_once_its_panel_is_open()
    {
        var image = WithPlayers();
        ulong Of(uint defense) => image.ItemStats([new RawStat(StatId.Defense, defense)]);
        var stored = image.AddItem(1, 71, location: 0, owner: MainId, invPage: 4, statsEx: Of(10));
        var carried = image.AddItem(1, 72, location: 0, owner: MainId, invPage: 0, statsEx: Of(10));
        var data = image.Memory.ReadU64(stored + 0x10);
        var reader = image.Reader();
        Inventory Later()
        {
            Thread.Sleep(20); // (past the moment in which the read just made is given again)
            return reader.ReadInventory();
        }

        uint Quality(Inventory all, uint id) => (uint)all.Items.Single(i => i.Id == new UnitId(id)).Quality;
        Assert.Equal((2u, 2u), (Quality(Later(), 71), Quality(Later(), 72)));

        image.Memory.WriteU32(data, 4);
        image.Memory.WriteU32(image.Memory.ReadU64(carried + 0x10), 4);
        var closed = Later();
        Assert.Equal((2u, 4u), (Quality(closed, 71), Quality(closed, 72)));

        image.SetUIByte(0x18, 1);
        Assert.Equal(4u, Quality(Later(), 71));

        // Taken out of it: its place says so, whatever is kept.
        image.SetUIByte(0x18, 0);
        Later();
        image.Memory.WriteU32(stored + 0x0C, 3);
        Assert.Equal(ItemLocation.Ground, Later().Items.Single(i => i.Id == new UnitId(71)).Location);
    }

    [Theory]
    [InlineData(0, 0)] // an emptied stack keeps its unit: none
    [InlineData(1, 1)]
    [InlineData(15, 15)]
    [InlineData(-1, 0)]
    public void A_stack_in_the_stash_holds_what_its_count_says(int count, int items)
    {
        var data = new byte[0xA0];
        BitConverter.GetBytes(count).CopyTo(data, 0x9C);
        Assert.Equal(items, GameReader.StackCount(data));
    }

    [Theory]
    [InlineData(3, "...")]
    [InlineData(3, "......")] // three pages, then gems, materials and runes
    [InlineData(3, "###...")]
    [InlineData(5, "........")] // five pages, whatever lies on them
    [InlineData(5, "....#.")] // a magic item on the fifth: no tab that stacks
    [InlineData(5, "#..#")]
    public void SharedPages_AreCountedFromTheStashUnits(int pages, string units) =>
        Assert.Equal(pages, GameReader.SharedPagesOf([.. units.Select(u => u == '#')]));
}
