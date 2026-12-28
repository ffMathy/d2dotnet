using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 33 of the architecture's migration: the room in their inventory and belt, as the pick-up asks it, moved verbatim from the
// SampleBot (TownChores.FreeCellsOf, ReserveWidth/ReserveHeight, HasReserve, FitsKeepingReserve and Fits; Shop.LootRoom
// and FitsColumn), so the library's DefaultPickupPolicy can ask it. The SampleBot's members forwarded here until stage 69.

/// <summary>The room in their inventory (the 10 by 4 grid, with a block kept free for a big find) and their belt's columns.</summary>
public static class InventoryRoom
{
    /// <summary>The block kept free in the inventory for a really big item (a two-handed weapon or a body armour is 2 by 4 or 2 by 3).</summary>
    public const int ReserveWidth = 2, ReserveHeight = 4;

    /// <summary>The cells kept free for loot (to sell, to wear, to give the mercenary) when spare potions are bought.</summary>
    public const int LootRoom = 12;

    /// <summary>The free cells of the 10 by 4 inventory with these items carried.</summary>
    public static int FreeCellsOf(IReadOnlyList<Item> carried) => ItemGrid.Inventory(carried).FreeCells;

    /// <summary>True when the inventory has the free <see cref="ReserveWidth"/> by <see cref="ReserveHeight"/> block.</summary>
    public static bool HasReserve(IReadOnlyList<Item> carried) => Fits(carried, ReserveWidth, ReserveHeight);

    /// <summary>
    /// The biggest block the bag can have for a shop's goods, laid out anew where that takes it: a big weapon's, else a body armour's, else a helm's; null when
    /// not even that.
    /// </summary>
    internal static (int Width, int Height)? BiggestBlock(IReadOnlyList<Item> carried)
    {
        // (Only the first was tried: two charms parked for a Quilted Armor with the two sockets of the mercenary's Smoke left no 2 by 4, so nothing was moved, no 2 by 3 lay
        // in one piece, and the armour was passed over without a word at Charsi's; run4338 11:26:54, 28 December 2026.)
        foreach (var (width, height) in ((int, int)[])[(ReserveWidth, ReserveHeight), (2, 3), (2, 2)])
            if (Fits(carried, width, height) || Packing.ItemPacking.RoomInBag(carried, width, height) is not null)
                return (width, height);
        return null;
    }

    /// <summary>
    /// True when an item of the size fits somewhere among the carried items and leaves the free block for a really big
    /// item (<see cref="ReserveWidth"/> by <see cref="ReserveHeight"/>).
    /// </summary>
    public static bool FitsKeepingReserve(IReadOnlyList<Item> carried, int width, int height) =>
        ItemGrid.Inventory(carried).FitsKeeping(width, height, ReserveWidth, ReserveHeight);

    /// <summary>
    /// Whether a find fits in their bag as the pick-up takes it, the one rule the pick-up and a trip to make room for a find ask:
    /// beside the free block kept for a big item; or in that block when it is such an item (2 by 3 or more) or
    /// <paramref name="valuable"/> (the next town visit makes the block again); or a small one (2 cells or fewer) when the
    /// block is gone already.
    /// </summary>
    /// <param name="carried">What the character carries.</param>
    /// <param name="item">The find.</param>
    /// <param name="valuable">Worth the block: magic or better, a runeword's base, a quest item, something wished for.</param>
    public static bool FitsFind(IReadOnlyList<Item> carried, Item item, bool valuable)
    {
        ArgumentNullException.ThrowIfNull(item);
        int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
        return FitsKeepingReserve(carried, width, height)
               || ((width * height >= 6 || valuable) && Fits(carried, width, height))
               || (width * height <= 2 && !HasReserve(carried) && Fits(carried, width, height));
    }

    /// <summary>True when an item of the size fits somewhere among the carried items.</summary>
    public static bool Fits(IReadOnlyList<Item> carried, int width, int height) => ItemGrid.Inventory(carried).Fits(width, height);

    /// <summary>
    /// The fewest healing and mana potions among <paramref name="carried"/> that, gone, leave a place of the size free (none when one is free
    /// already), or null when no place is held by them alone.
    /// </summary>
    internal static IReadOnlyList<Item>? PotionsInTheWay(IReadOnlyList<Item> carried, int width, int height)
    {
        var grid = ItemGrid.Inventory(carried);
        return (from x in Enumerable.Range(0, Math.Max(0, grid.Columns - width + 1))
                from y in Enumerable.Range(0, Math.Max(0, grid.Rows - height + 1))
                let there = grid.Covering(x, y, width, height)
                where there.All(WantedGuard.IsSparePotion)
                orderby there.Count
                select there).FirstOrDefault();
    }

    /// <summary>True when all of <paramref name="items"/> fit in the bag beside <paramref name="carried"/> at once (the largest placed first).</summary>
    public static bool FitsAll(IReadOnlyList<Item> carried, IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var grid = ItemGrid.Inventory(carried);
        foreach (var (width, height) in items.Select(ItemGrid.SizeOf).OrderByDescending(s => s.Width * s.Height))
        {
            if (grid.FreePlace(width, height) is not { } place)
                return false;
            grid = grid.Occupy(place.X, place.Y, width, height);
        }

        return true;
    }

    /// <summary>
    /// True when all of <paramref name="items"/> fit in the bag beside <paramref name="carried"/>, taken one after the other
    /// with the bag laid out anew for each where that is what it takes (as the stash's take-out does with a mover).
    /// </summary>
    public static bool FitsLaidOut(IReadOnlyList<Item> carried, IEnumerable<Item> items)
    {
        ArgumentNullException.ThrowIfNull(carried);
        ArgumentNullException.ThrowIfNull(items);
        var bag = carried.ToList();
        foreach (var item in items)
        {
            var (width, height) = ItemGrid.SizeOf(item);
            if (Packing.ItemPacking.RoomInBag(bag, width, height) is not { } room)
                return false;
            foreach (var move in room.Moves)
                bag[bag.FindIndex(i => i.Id == move.Item.Id)] = move.Item with { Position = new Point(move.To.X, move.To.Y) };
            bag.Add(item with { Location = ItemLocation.Inventory, Position = new Point(room.Place.X, room.Place.Y) });
        }

        return true;
    }

    /// <summary>True when the potion goes in a column of <paramref name="type"/> (a rejuvenation has a column of its own).</summary>
    public static bool FitsColumn(Item potion, PotionType type)
    {
        ArgumentNullException.ThrowIfNull(potion);
        return potion.IsPotionOf(type);
    }
}
