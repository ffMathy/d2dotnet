using System.Collections.Immutable;
using System.Globalization;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items.Packing;

/// <summary>An item moved to another place of the same grid.</summary>
internal readonly record struct ItemMove(Item Item, (int X, int Y) To);

/// <summary>
/// Their bag and their stash's pages packed (<see cref="GridPacker"/>) for the sizes of what the character finds: where an item goes, what
/// is moved to make room for it, and what is worth moving for room alone. The cube and the tomes keep to the bag's right edge.
/// </summary>
internal static class ItemPacking
{
    // (The right edge, out of the way of every find; the cube highest, the tomes under it.)
    private static readonly ImmutableArray<(ItemId Item, int X, int Y)> Homes =
        [(ItemId.HoradricCube, 8, 0), (ItemId.TomeOfTownPortal, 8, 2), (ItemId.TomeOfIdentify, 9, 2)];

    /// <summary>The bag's packer.</summary>
    public static GridPacker Bag { get; } = new(new PackingGrid(ItemGrid.InventoryColumns, ItemGrid.InventoryRows), Sizes("bag"));

    /// <summary>A stash page's packer.</summary>
    public static GridPacker Page { get; } = new(new PackingGrid(ItemGrid.StashColumns, ItemGrid.StashRows), Sizes("stash"));

    /// <summary>The place in the bag for an item of the size; null when none is free.</summary>
    public static (int X, int Y)? PlaceInBag(IEnumerable<Item> carried, int width, int height) => Place(Bag, Packed(carried, bag: true), width, height);

    /// <summary>The place on a stash page holding <paramref name="stored"/> for an item of the size; null when none is free.</summary>
    public static (int X, int Y)? PlaceOnPage(IEnumerable<Item> stored, int width, int height) => Place(Page, Packed(stored, bag: false), width, height);

    /// <summary>The fewest moves in the bag after which the size fits, and where; null when it cannot.</summary>
    public static (IReadOnlyList<ItemMove> Moves, (int X, int Y) Place)? RoomInBag(IReadOnlyList<Item> carried, int width, int height) =>
        Room(Bag, carried, bag: true, width, height);

    /// <summary>The fewest moves on a stash page after which the size fits, and where; null when it cannot.</summary>
    public static (IReadOnlyList<ItemMove> Moves, (int X, int Y) Place)? RoomOnPage(IReadOnlyList<Item> stored, int width, int height) =>
        Room(Page, stored, bag: false, width, height);

    /// <summary>The moves in the bag worth making: the cube and the tomes to their places, then what wins room.</summary>
    public static IReadOnlyList<ItemMove> TidyBag(IReadOnlyList<Item> carried)
    {
        var moves = new List<ItemMove>();
        var now = carried.ToList();
        void Apply(IEnumerable<ItemMove> made)
        {
            foreach (var move in made)
            {
                moves.Add(move with { Item = now.Find(i => i.Id == move.Item.Id)! });
                now[now.FindIndex(i => i.Id == move.Item.Id)] = now.Find(i => i.Id == move.Item.Id)! with { Position = new Point(move.To.X, move.To.Y) };
            }
        }

        foreach (var (kind, x, y) in Homes)
        {
            if (now.Find(i => i.Class == kind) is not { } tool || (tool.Position.X, tool.Position.Y) == (x, y))
                continue;
            var (width, height) = ItemGrid.SizeOf(tool);
            if (Bag.ClearPlace(Packed(now, bag: true), tool.Id.Value, x, y, width, height) is not { } cleared)
                continue;
            Apply(Of(now, cleared));
            Apply([new ItemMove(tool, (x, y))]);
        }

        Apply(Of(now, Bag.Tidy(Packed(now, bag: true))));
        return moves;
    }

    private static (int X, int Y)? Place(GridPacker packer, IReadOnlyList<PackedItem> items, int width, int height) =>
        packer.PlaceFor(packer.Grid.Used(items), width, height);

    private static (IReadOnlyList<ItemMove> Moves, (int X, int Y) Place)? Room(GridPacker packer, IReadOnlyList<Item> items, bool bag, int width, int height) =>
        packer.MakeRoomFor(Packed(items, bag), width, height) is { } room ? (Of(items, room.Moves), room.Place) : null;

    private static List<ItemMove> Of(IReadOnlyList<Item> items, IEnumerable<PackingMove> moves) =>
        [.. moves.Select(m => new ItemMove(items.First(i => i.Id.Value == m.Id), (m.X, m.Y)))];

    private static List<PackedItem> Packed(IEnumerable<Item> items, bool bag) =>
    [
        .. items.Where(i => !bag || i.Location == ItemLocation.Inventory).Select(i =>
        {
            var (width, height) = ItemGrid.SizeOf(i);
            return new PackedItem(i.Id.Value, i.Position.X, i.Position.Y, width, height, bag && Homes.Contains((i.Class, i.Position.X, i.Position.Y)));
        }),
    ];

    private static FindSizes Sizes(string grid)
    {
        using var file = typeof(ItemPacking).Assembly.GetManifestResourceStream("D2Dotnet.Automation.Items.Packing.find-sizes.csv")
            ?? throw new InvalidOperationException("The sizes of their finds are missing from the assembly.");
        using var reader = new StreamReader(file);
        var sizes = new List<(int, int, int)>();
        while (reader.ReadLine() is { } line)
        {
            if (line.Split(',') is { Length: 4 } cells && cells[0] == grid)
                sizes.Add((Number(cells[1]), Number(cells[2]), Number(cells[3])));
        }

        return new FindSizes(sizes);
    }

    private static int Number(string cell) => int.Parse(cell, CultureInfo.InvariantCulture);
}
