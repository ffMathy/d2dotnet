// Memory layout from d2go pkg/memory/item.go (github.com/hectorgimenez/d2go, MIT, (c) 2023 Héctor Giménez).

using System.Buffers.Binary;
using D2Dotnet.Game;

namespace D2Dotnet.Memory;

public sealed partial class GameReader
{
    // Owner ids of items in the three shared stash tabs, when the owner is not the tab's unit id.
    private const uint SharedStashOwner1 = 2, SharedStashOwner2 = 3, SharedStashOwner3 = 4;

    // Owner id of items on the main player, besides its unit id.
    private const uint PlayerOwner = 1;

    // Owner id of vendor items.
    private const uint VendorOwner = 4294967295;

    /// <summary>
    /// The items of the item unit table that are on the main player, in its stashes, at a vendor or on the ground, and the
    /// gold. Belt items are in <see cref="Inventory.Belt"/>; the others are sorted nearest to the main player first.
    /// </summary>
    public Inventory ReadInventory()
    {
        if (Source is { } source)
            return source.Read<Inventory>("Inventory");
        // Asked again at once, the read just made: the game has not run a frame since (40 ms), so nothing in it changed. With
        // the stash a read takes 13 ms (604 items), and a town visit's decisions ask some thirty times in a row: 0.4 s of
        // "deciding" at Ormus, 18 December 2026. A wait that polls it (15 ms and more between) always reads anew.
        if (_lastInventory is { } last && System.Diagnostics.Stopwatch.GetElapsedTime(last.At) < SameMoment)
            return last.Inventory;
        var hover = ReadHover();
        var inventory = Observed("Inventory", ReadInventory(ReadPlayers(hover), hover));
        _lastInventory = new LastInventory(inventory, System.Diagnostics.Stopwatch.GetTimestamp());
        return inventory;
    }

    // The last read of the inventory and when it ended (one reference, swapped whole: the survival watch reads too).
    private sealed record LastInventory(Inventory Inventory, long At);

    private LastInventory? _lastInventory;

    // Reads closer together than this are one moment of the game: far below its frame of 40 ms, above two calls in a row.
    private static readonly TimeSpan SameMoment = TimeSpan.FromMilliseconds(5);

    /// <summary>
    /// Every item unit in the item table with its raw place fields, for finding out why an item is not listed by
    /// <see cref="ReadInventory()"/>: its class, id, where (0 stored, 1 equipped, 2 belt, 3 ground, 4 cursor, 5
    /// dropping, 6 socketed), owner, page, flags and position.
    /// </summary>
    public IReadOnlyList<(ItemId Class, UnitId Id, uint Where, uint Owner, byte Page, uint Flags, Point Position)> ReadItemUnits(int tables = 1) =>
        Source is { } source
            ? source.Read<IReadOnlyList<(ItemId Class, UnitId Id, uint Where, uint Owner, byte Page, uint Flags, Point Position)>>("ItemUnits")
            : Observed("ItemUnits", ReadItemUnitsCore(tables));

    private IReadOnlyList<(ItemId Class, UnitId Id, uint Where, uint Owner, byte Page, uint Flags, Point Position)> ReadItemUnitsCore(int tables)
    {
        var units = new List<(ItemId, UnitId, uint, uint, byte, uint, Point)>();
        var all = Enumerable.Range(0, tables).SelectMany(t => WalkUnitTable(unchecked(Offsets.UnitTable + ItemTable + (nuint)(t * UnitTableSize))));
        foreach (var unit in all)
        {
            unchecked
            {
                var data = Process.ReadBytes(unit, 144).AsSpan();
                if (BinaryPrimitives.ReadUInt32LittleEndian(data[0x00..]) != (uint)UnitType.Item)
                    continue;
                var unitData = Process.ReadBytes((nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x10..]), 144).AsSpan();
                var path = Process.ReadBytes((nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x38..]), 144).AsSpan();
                units.Add((
                    (ItemId)BinaryPrimitives.ReadUInt32LittleEndian(data[0x04..]),
                    new UnitId(BinaryPrimitives.ReadUInt32LittleEndian(data[0x08..])),
                    BinaryPrimitives.ReadUInt32LittleEndian(data[0x0C..]),
                    BinaryPrimitives.ReadUInt32LittleEndian(unitData[0x0C..]),
                    unitData[0x55],
                    BinaryPrimitives.ReadUInt32LittleEndian(unitData[0x18..]),
                    new Point(BinaryPrimitives.ReadUInt16LittleEndian(path[0x10..]), BinaryPrimitives.ReadUInt16LittleEndian(path[0x14..]))));
            }
        }

        return units;
    }

    /// <summary>
    /// The ids of the items in the inventory lists of the hirelings in the monster table (an Act 2 guard's helm...). Their
    /// owner field reads 0xFFFFFFFF in a running game (Reign of the Warlock), not the mercenary's unit id: the list is
    /// what ties them to it.
    /// </summary>
    private HashSet<uint> MercenaryItemIds()
    {
        var ids = new HashSet<uint>();
        foreach (var unit in WalkUnitTable(unchecked(Offsets.UnitTable + MonsterTable)))
        {
            var monsterClass = (MonsterId)Process.ReadUInt32(unit + 0x04);
            if (monsterClass is not (MonsterId.Guard or MonsterId.Act5Hireling1Hand or MonsterId.Act5Hireling2Hand
                or MonsterId.IronWolf or MonsterId.Rogue2))
                continue;
            foreach (var item in WalkInventoryList(unit))
                ids.Add(Process.ReadUInt32(unchecked(item + 0x08)));
        }

        return ids;
    }

    /// <summary>
    /// The item units of a player's inventory list: the inventory at unit <c>+0x90</c> (signature <c>0x01020304</c>)
    /// holds its first item at <c>+0x10</c>; each item's data (unit <c>+0x10</c>) links the next at <c>+0xB0</c>.
    /// Observed in Reign of the Warlock.
    /// </summary>
    internal IEnumerable<nuint> WalkInventoryList(nuint player)
    {
        var inventory = Process.ReadPointer(unchecked(player + 0x90));
        if (inventory == 0 || Process.ReadUInt32(inventory) != 0x01020304)
            yield break;
        var item = Process.ReadPointer(unchecked(inventory + 0x10));
        for (var n = 0; item != 0 && n < MaxListLength; n++)
        {
            if (Process.ReadUInt32(item) != (uint)UnitType.Item)
                yield break;
            yield return item;
            item = Process.ReadPointer(unchecked(Process.ReadPointer(unchecked(item + 0x10)) + 0xB0));
        }
    }

    // Whether the main player's inventory record could be read, and the id of the item it holds on the cursor (+0x40,
    // found by holding a ring: Reign of the Warlock).
    private (bool Known, uint? Id) CursorItem(PlayerUnit? main)
    {
        if (main is null)
            return (false, null);
        var inventory = Process.ReadPointer(unchecked(main.Address + 0x90));
        if (inventory == 0 || Process.ReadUInt32(inventory) != 0x01020304)
            return (false, null);
        var held = Process.ReadPointer(unchecked(inventory + 0x40));
        return held != 0 && Process.ReadUInt32(held) == (uint)UnitType.Item ? (true, Process.ReadUInt32(unchecked(held + 0x08))) : (true, null);
    }

    /// <summary>
    /// How many of the stash's units are pages of the shared tab: three, with the gems, materials and runes tabs after them,
    /// until the game had "Page 1 / 5" (a screenshot of 2026-12-13; its save file has five pages of items, then the stacks;
    /// Reign of the Warlock gave the shared stash two more: diablobytes.com, "Advanced Stash Tabs").
    /// Seven units or more are five pages; with fewer it is five when the fourth or fifth holds what stacks on no tab.
    /// </summary>
    /// <param name="holdsGear">For each unit, in order, whether a magic or better item lies in it.</param>
    internal static int SharedPagesOf(IReadOnlyList<bool> holdsGear) =>
        holdsGear.Count >= 7 || holdsGear.Skip(3).Take(2).Contains(true) ? 5 : 3;

    // An item that is magic, set, rare, unique or crafted: no gem, rune or material, so none that stacks.
    private bool HasMagic(nuint item) =>
        (ItemQuality)Process.ReadUInt32(Process.ReadPointer(unchecked(item + 0x10))) is >= ItemQuality.Magic and <= ItemQuality.Crafted;

    // The stash as it was read last with its panel closed: nothing in it changes until the panel is open again, and a read with it open lets go of all of it.
    // (Of 449 items some 400 lay there, read anew each time for 12 to 22 ms, in 317 places: a second went between two heaps of gold picked up in the Jail, 80 ms
    // of it waited; run4495 05:50, 30 December 2026.) One reference, swapped whole: the survival watch reads too.
    private sealed record KeptStash(long At, nuint Owner, IReadOnlyList<nuint> Tabs, int Pages, IReadOnlyDictionary<uint, byte> TabOf, IReadOnlyDictionary<nuint, KeptItem> Items);

    private KeptStash? _keptStash;

    // Read anew after this all the same: as a game is entered its items come in one after the other, and one that came late is missing no longer than so.
    private static readonly TimeSpan KeptFor = TimeSpan.FromSeconds(3);

    // An item there, how many of it, what sits in its sockets, and the marks its unit is known by: its class, id and place, and where its data, its path and its stats are.
    private sealed record KeptItem((ulong ClassAndId, uint Where, ulong Data, ulong Path, ulong Stats) Marks, Item Item, int Count, IReadOnlyList<UnitId> Fillings)
    {
        public static (ulong ClassAndId, uint Where, ulong Data, ulong Path, ulong Stats) MarksOf(ReadOnlySpan<byte> unit) =>
            (BinaryPrimitives.ReadUInt64LittleEndian(unit[0x04..]), BinaryPrimitives.ReadUInt32LittleEndian(unit[0x0C..]), BinaryPrimitives.ReadUInt64LittleEndian(unit[0x10..]),
                BinaryPrimitives.ReadUInt64LittleEndian(unit[0x38..]), BinaryPrimitives.ReadUInt64LittleEndian(unit[0x88..]));

        public bool IsStill(ReadOnlySpan<byte> unit) => MarksOf(unit) == Marks;
    }

    internal Inventory ReadInventory(IReadOnlyList<PlayerUnit> players, HoveredUnit? hover)
    {
        var main = players.FirstOrDefault(p => p.IsMainPlayer);

        // The shared stash tabs are player units with the SharedStash state, in the order of the value at +0xD8: the
        // shared tab's pages (three, or five), then (Reign of the Warlock) the gems, materials and runes tabs, whose items read owner
        // 0xFFFFFFFF and are tied to their tab by the tab unit's inventory list.
        var allStashes = players.Where(p => p.HasState(StateId.SharedStash))
            .Select(p => (Order: Process.ReadUInt64(unchecked(p.Address + 0xD8)), Unit: p))
            .OrderBy(s => s.Order)
            .Select(s => s.Unit)
            .ToArray();
        var kept = main is null || StashIsOpen ? null : _keptStash;
        if (kept is not null && !(System.Diagnostics.Stopwatch.GetElapsedTime(kept.At) < KeptFor && kept.Owner == main!.Address && kept.Tabs.SequenceEqual(allStashes.Select(s => s.Address))))
            kept = null;
        int pages;
        IReadOnlyDictionary<uint, byte> tabOf;
        if (kept is not null)
            (pages, tabOf) = (kept.Pages, kept.TabOf);
        else
        {
            var listedIn = allStashes.Select(s => WalkInventoryList(s.Address).ToList()).ToArray();
            pages = SharedPagesOf([.. listedIn.Select(items => items.Exists(HasMagic))]);
            var tabs = new Dictionary<uint, byte>();
            for (var t = 0; t < allStashes.Length; t++)
                foreach (var listed in listedIn[t])
                    tabs.TryAdd(Process.ReadUInt32(unchecked(listed + 0x08)), (byte)(t + 1));
            tabOf = tabs;
        }

        var stashes = allStashes.Take(pages).ToArray();
        // (What lies in the stash and was not kept yet.)
        var toKeep = new Dictionary<nuint, KeptItem>();

        var stashGold = new int[pages + 1];
        stashGold[0] = main?.BaseStats.GetValue(StatId.StashGold) ?? 0;
        for (var i = 0; i < stashes.Length; i++)
            stashGold[i + 1] = stashes[i].BaseStats.GetValue(StatId.StashGold) ?? 0;

        // The item on the cursor: the main player's inventory record (signature 0x01020304) points at it at +0x40.
        // (Unknown without the record: then every item in the cursor mode counts as held.)
        var (cursorKnown, cursorId) = CursorItem(main);
        // The items the mercenary wears (their unit ids), looked up only when an item is worn by someone else.
        HashSet<uint>? mercenaryItems = null;
        bool OwnedByMain(uint owner) => owner == PlayerOwner || (main is not null && owner == main.Id.Value);
        bool InStash(uint owner, int tab, uint fallbackOwner) =>
            owner == fallbackOwner || (tab < stashes.Length && owner == stashes[tab].Id.Value);

        var items = new List<Item>();
        var belt = new List<Item>();
        ItemId? beltClass = null;
        // The item table misses some of the player's items in Reign of the Warlock (observed: a full inventory listed
        // half full), so the main player's inventory list is walked too.
        var units = WalkUnitTable(unchecked(Offsets.UnitTable + ItemTable)).ToList();
        if (main is not null)
            units.AddRange(WalkInventoryList(main.Address));
        // What sits in each item's sockets: by the socketed item's unit id, the item it is in.
        var socketedIn = new Dictionary<UnitId, UnitId>();
        foreach (var unit in units.Distinct())
        {
            unchecked
            {
                var data = Process.ReadBytes(unit, 144).AsSpan();
                if (BinaryPrimitives.ReadUInt32LittleEndian(data[0x00..]) != (uint)UnitType.Item)
                    continue;

                var itemClass = (ItemId)BinaryPrimitives.ReadUInt32LittleEndian(data[0x04..]);
                var id = new UnitId(BinaryPrimitives.ReadUInt32LittleEndian(data[0x08..]));
                if (kept?.Items.GetValueOrDefault(unit) is { } before && before.IsStill(data))
                {
                    foreach (var filling in before.Fillings)
                        socketedIn.TryAdd(filling, id);
                    for (var n = 0; n < before.Count; n++)
                        items.Add(before.Item);
                    continue;
                }

                // 0 in inventory, 1 equipped, 2 in belt, 3 on ground, 4 cursor, 5 dropping, 6 socketed
                var where = BinaryPrimitives.ReadUInt32LittleEndian(data[0x0C..]);

                var unitData = Process.ReadBytes((nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x10..]), 0xA0).AsSpan();
                var flags = BinaryPrimitives.ReadUInt32LittleEndian(unitData[0x18..]);
                var page = unitData[0x55];
                var quality = (ItemQuality)BinaryPrimitives.ReadUInt32LittleEndian(unitData[0x00..]);
                var owner = BinaryPrimitives.ReadUInt32LittleEndian(unitData[0x0C..]);

                var path = Process.ReadBytes((nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x38..]), 144).AsSpan();
                var position = new Point(BinaryPrimitives.ReadUInt16LittleEndian(path[0x10..]), BinaryPrimitives.ReadUInt16LittleEndian(path[0x14..]));

                ItemLocation? location = null;
                switch (where)
                {
                    case 0:
                        // (The gems, materials and runes tabs: the units after the shared tab's pages.)
                        if (owner == VendorOwner && tabOf.TryGetValue(id.Value, out var tab))
                            (location, page) = tab > pages ? (ItemLocation.StackedStash, (byte)0) : (ItemLocation.SharedStash, tab);
                        else if (InStash(owner, 0, SharedStashOwner1))
                            (location, page) = (ItemLocation.SharedStash, 1);
                        else if (InStash(owner, 1, SharedStashOwner2))
                            (location, page) = (ItemLocation.SharedStash, 2);
                        else if (InStash(owner, 2, SharedStashOwner3))
                            (location, page) = (ItemLocation.SharedStash, 3);
                        else if (Array.FindIndex(stashes, s => s.Id.Value == owner) is >= 3 and var further)
                            (location, page) = (ItemLocation.SharedStash, (byte)(further + 1));
                        else if ((0x00002000 & flags) != 0 && owner == VendorOwner)
                            location = ItemLocation.Vendor;
                        else if (OwnedByMain(owner))
                            (location, page) = page switch
                            {
                                0 => (ItemLocation.Inventory, (byte)0),
                                // Page 3: inside the Horadric Cube (an axe and a recipe's leftovers were found there).
                                3 => (ItemLocation.Cube, (byte)0),
                                _ => (ItemLocation.Stash, (byte)0),
                            };
                        break;
                    case 1:
                        if (OwnedByMain(owner))
                            location = ItemLocation.Equipped;
                        else if ((mercenaryItems ??= MercenaryItemIds()).Contains(id.Value))
                            location = ItemLocation.Mercenary;
                        break;
                    case 2:
                        if (OwnedByMain(owner))
                            location = ItemLocation.Belt;
                        break;
                    case 3:
                    case 5:
                        location = ItemLocation.Ground;
                        break;
                    case 4:
                        // Only the item the player's inventory record says is held: an item put into an object (the
                        // Horadric Staff in the orifice) is in this mode too, with the same owner and page.
                        if (cursorKnown is false || cursorId == id.Value)
                            location = ItemLocation.Cursor;
                        break;
                    case 6:
                        location = ItemLocation.Socket;
                        break;
                }

                // Items whose place is not known are left out: probably previous games' or random leftovers.
                if (location is not { } known)
                    continue;

                var info = Database.Items.Find(itemClass);
                if (known == ItemLocation.Equipped && info?.Type == ItemTypeCode.Belt)
                    beltClass = itemClass;

                // (Not on the ground: nobody looks into it there, and the reads are saved.)
                UnitId[] fillings = (0x00000800 & flags) != 0 && known != ItemLocation.Ground
                    ? [.. WalkInventoryList(unit).Select(filling => new UnitId(Process.ReadUInt32(filling + 0x08)))] : [];
                foreach (var filling in fillings)
                    socketedIn.TryAdd(filling, id);

                var statsEx = (nuint)BinaryPrimitives.ReadUInt64LittleEndian(data[0x88..]);
                var (baseStats, stats) = ReadItemStats(statsEx);
                var item = new Item
                {
                    Id = id,
                    Class = itemClass,
                    Info = info,
                    Quality = quality,
                    Position = position,
                    Location = known,
                    IsDropping = where == 5,
                    Page = page,
                    IsEthereal = (0x00400000 & flags) != 0,
                    IsIdentified = (0x00000010 & flags) != 0,
                    IsPersonalized = (0x01000000 & flags) != 0,
                    IsBroken = (0x00000100 & flags) != 0,
                    IsRuneword = (0x04000000 & flags) != 0,
                    // The set or unique row (item data +0x34; Sigon's Guard read 40, its row in setitems.txt).
                    FileIndex = BinaryPrimitives.ReadInt32LittleEndian(unitData[0x34..]),
                    IsSocketed = (0x00000800 & flags) != 0,
                    IsHovered = hover is { } h && h.Is(UnitType.Item, id),
                    Stats = stats,
                    BaseStats = baseStats,
                    RawStats = ReadRawItemStats(statsEx, stats),
                    Affixes = AffixesOf(unitData, quality),
                };
                // A stack in the gems, materials or runes tab (Reign of the Warlock): one unit, its count at item
                // data +0x9C (an Emerald stack of 2 read 2, the single ones 1), listed once per item it holds.
                var count = known == ItemLocation.StackedStash ? StackCount(unitData) : 1;
                if (known is ItemLocation.Stash or ItemLocation.SharedStash or ItemLocation.StackedStash)
                    toKeep[unit] = new KeptItem(KeptItem.MarksOf(data), item, count, fillings);
                if (known == ItemLocation.StackedStash)
                {
                    for (var n = 0; n < count; n++)
                        items.Add(item);
                }
                else
                    (known == ItemLocation.Belt ? belt : items).Add(item);
            }
        }

        if (main is null || StashIsOpen)
            _keptStash = null;
        else if (kept is null || toKeep.Count > 0)
        {
            foreach (var (unit, item) in kept?.Items ?? new Dictionary<nuint, KeptItem>())
                toKeep.TryAdd(unit, item);
            _keptStash = new KeptStash(kept?.At ?? System.Diagnostics.Stopwatch.GetTimestamp(), main.Address, [.. allStashes.Select(s => s.Address)], pages, tabOf, toKeep);
        }

        for (var i = 0; i < items.Count && socketedIn.Count > 0; i++)
        {
            if (items[i].Location == ItemLocation.Socket && socketedIn.TryGetValue(items[i].Id, out var holder))
                items[i] = items[i] with { SocketedIn = holder };
        }

        return new Inventory
        {
            Items = NearestFirst(items, i => i.Position, main?.Position ?? default),
            Belt = new Belt { Items = belt, Equipped = beltClass },
            Gold = main?.BaseStats.GetValue(StatId.Gold) ?? 0,
            StashGold = stashGold,
            SharedStashPages = pages,
        };
    }

    // (An emptied stack keeps its unit and reads 0: read as one, a chipped skull taken from the stash was still there for them,
    // and every visit to town the character bought six potions for the cube, clicked the empty slot and sold them again.)
    internal static int StackCount(ReadOnlySpan<byte> unitData) => Math.Clamp(BinaryPrimitives.ReadInt32LittleEndian(unitData[0x9C..]), 0, 999);

    /// <summary>
    /// For finding fields: the raw bytes of an item unit (0x100), its unit data (0x100) and its stat block (0x100), by
    /// its unit id, from the item table and the main player's and stash units' inventory lists.
    /// </summary>
    public (byte[] Unit, byte[] Data, byte[] StatsEx)? ReadItemBytes(UnitId id) =>
        Source is { } source ? source.Read<(byte[] Unit, byte[] Data, byte[] StatsEx)?>("ItemBytes") : Observed("ItemBytes", ReadItemBytesCore(id));

    private (byte[] Unit, byte[] Data, byte[] StatsEx)? ReadItemBytesCore(UnitId id)
    {
        var players = ReadPlayers(null);
        var units = WalkUnitTable(unchecked(Offsets.UnitTable + ItemTable)).ToList();
        foreach (var p in players)
            units.AddRange(WalkInventoryList(p.Address));
        foreach (var unit in units.Distinct())
        {
            if (Process.ReadUInt32(unit) != (uint)UnitType.Item || Process.ReadUInt32(unchecked(unit + 0x08)) != id.Value)
                continue;
            return (Process.ReadBytes(unit, 0x100), Process.ReadBytes(Process.ReadPointer(unchecked(unit + 0x10)), 0x100),
                Process.ReadBytes(Process.ReadPointer(unchecked(unit + 0x88)), 0x100));
        }

        return null;
    }

    /// <summary>
    /// The base and full stats of an item: the lists at <c>+0x30</c> (its own, unmodified) and
    /// <see cref="FullStatsOffset"/> (its total: affixes, sockets, runeword) of its stats; the full list is the base list
    /// when it is empty. (The list linked from <c>+0x70</c>, walked for modifiers while the full list was read at the
    /// wrong offset, leads to other items' lists: a Rare Breast Plate read the staff's two-handed damage.)
    /// </summary>
    internal (StatList BaseStats, StatList Stats) ReadItemStats(nuint statsEx)
    {
        unchecked
        {
            var baseStats = ReadStatList(statsEx + 0x30);
            var full = ReadStatList(statsEx + FullStatsOffset);
            return (baseStats, full.Count > 0 ? full : baseStats);
        }
    }

    /// <summary>
    /// The stats of an item's full list that <see cref="ScaleStat"/> rescales with a loss (<see cref="Item.RawStats"/>), as
    /// the game has them; the list is read again only when <paramref name="shown"/> has one of them.
    /// </summary>
    private StatList ReadRawItemStats(nuint statsEx, StatList shown)
    {
        if (!shown.Any(s => IsRescaledWithLoss(s.Id)))
            return StatList.Empty;
        var raw = ReadRawStatList(unchecked(statsEx + FullStatsOffset));
        if (raw.Count == 0)
            raw = ReadRawStatList(unchecked(statsEx + 0x30));
        return new StatList(raw.Where(s => IsRescaledWithLoss(s.Id)));
    }

    // The affixes (item data +0x42 to +0x53, before the body location at +0x54 and the page at +0x55, as in the classic
    // game's item data): the rare name's two words, then up to three magic prefixes and three suffixes, of which a magic
    // item has the first of each.
    private static List<int> MoreAffixes(ReadOnlySpan<byte> unitData)
    {
        var more = new List<int>();
        foreach (var at in (ReadOnlySpan<int>)[0x4A, 0x4C, 0x50, 0x52])
        {
            if (BinaryPrimitives.ReadUInt16LittleEndian(unitData[at..]) is > 0 and var number)
                more.Add(number);
        }

        return more;
    }

    private static ItemAffixes? AffixesOf(ReadOnlySpan<byte> unitData, ItemQuality quality)
    {
        if (quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Crafted))
            return null;
        var affixes = new ItemAffixes(
            BinaryPrimitives.ReadUInt16LittleEndian(unitData[0x42..]), BinaryPrimitives.ReadUInt16LittleEndian(unitData[0x44..]),
            BinaryPrimitives.ReadUInt16LittleEndian(unitData[0x48..]), BinaryPrimitives.ReadUInt16LittleEndian(unitData[0x4E..]));
        if (quality is not ItemQuality.Magic)
            affixes = affixes with { More = [.. MoreAffixes(unitData)] };
        return affixes is { RarePrefix: 0, RareSuffix: 0, MagicPrefix: 0, MagicSuffix: 0 } ? null : affixes;
    }
}
