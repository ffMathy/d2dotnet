namespace D2Dotnet.Game;

/// <summary>The order in which <see cref="ItemGrid"/> looks for a free place: which of the first places wins.</summary>
public enum GridScan
{
    /// <summary>Column by column from the left, each from the top: the leftmost place, then the highest.</summary>
    ByColumn,

    /// <summary>Row by row from the top, each from the left: the highest place, then the leftmost.</summary>
    ByRow,
}

/// <summary>
/// The cells of an item grid (the inventory, a stash tab, the cube) and the items in it: which cells they take, where an
/// item of a size fits, and which items cover a place. Immutable: <see cref="Occupy"/> and <see cref="Without"/> give a
/// new grid. An item takes its base item's <see cref="Data.ItemInfo.InventoryWidth"/> by
/// <see cref="Data.ItemInfo.InventoryHeight"/> cells from its <see cref="Item.Position"/> (one cell when the game data has
/// no row for it); cells outside the grid are left out.
/// </summary>
public sealed class ItemGrid
{
    /// <summary>The inventory's size: 10 columns of 4 rows.</summary>
    public const int InventoryColumns = 10, InventoryRows = 4;

    /// <summary>The personal stash tab's size: 10 columns of 10 rows.</summary>
    public const int StashColumns = 10, StashRows = 10;

    private readonly bool[,] _used;

    /// <summary>A grid of <paramref name="columns"/> by <paramref name="rows"/> cells holding <paramref name="items"/> (all of them, wherever they are).</summary>
    public ItemGrid(int columns, int rows, IEnumerable<Item> items)
    {
        Columns = columns;
        Rows = rows;
        Items = items.ToList();
        _used = new bool[columns, rows];
        foreach (var item in Items)
        {
            var (width, height) = SizeOf(item);
            for (var dx = 0; dx < width; dx++)
            {
                for (var dy = 0; dy < height; dy++)
                {
                    int x = item.Position.X + dx, y = item.Position.Y + dy;
                    if (x >= 0 && x < columns && y >= 0 && y < rows)
                        _used[x, y] = true;
                }
            }
        }
    }

    private ItemGrid(int columns, int rows, IReadOnlyList<Item> items, bool[,] used)
    {
        Columns = columns;
        Rows = rows;
        Items = items;
        _used = used;
    }

    /// <summary>The inventory of these items: those of them in <see cref="ItemLocation.Inventory"/>, in 10 by 4 cells.</summary>
    public static ItemGrid Inventory(IEnumerable<Item> items) =>
        new(InventoryColumns, InventoryRows, items.Where(i => i.Location == ItemLocation.Inventory));

    /// <summary>The personal stash tab holding these items (all of them: pass those in <see cref="ItemLocation.Stash"/>), in 10 by 10 cells.</summary>
    public static ItemGrid Stash(IEnumerable<Item> stashed) => new(StashColumns, StashRows, stashed);

    /// <summary>The number of columns.</summary>
    public int Columns { get; }

    /// <summary>The number of rows.</summary>
    public int Rows { get; }

    /// <summary>The items in the grid, in the order given.</summary>
    public IReadOnlyList<Item> Items { get; }

    /// <summary>The cells an item takes: its base item's size, one cell when the game data has no row for it.</summary>
    public static (int Width, int Height) SizeOf(Item item) => (item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1);

    /// <summary>True when an item takes the cell (false outside the grid).</summary>
    public bool IsUsed(int x, int y) => x >= 0 && x < Columns && y >= 0 && y < Rows && _used[x, y];

    /// <summary>The cells no item takes.</summary>
    public int FreeCells => Columns * Rows - _used.Cast<bool>().Count(u => u);

    /// <summary>True when an item of the size fits with its top-left cell at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    public bool FitsAt(int x, int y, int width, int height)
    {
        if (x < 0 || y < 0 || x + width > Columns || y + height > Rows)
            return false;
        for (var dx = 0; dx < width; dx++)
        {
            for (var dy = 0; dy < height; dy++)
            {
                if (_used[x + dx, y + dy])
                    return false;
            }
        }

        return true;
    }

    /// <summary>
    /// Every top-left cell an item of the size could have inside the grid, taken or not, column by column from the left
    /// (each from the top).
    /// </summary>
    public IEnumerable<(int X, int Y)> Positions(int width, int height)
    {
        for (var x = 0; x + width <= Columns; x++)
        {
            for (var y = 0; y + height <= Rows; y++)
                yield return (x, y);
        }
    }

    /// <summary>Every top-left cell where an item of the size fits, in the <paramref name="scan"/> order.</summary>
    public IEnumerable<(int X, int Y)> Places(int width, int height, GridScan scan = GridScan.ByColumn)
    {
        if (scan == GridScan.ByColumn)
            return Positions(width, height).Where(p => FitsAt(p.X, p.Y, width, height));
        return Enumerable.Range(0, Math.Max(0, Rows - height + 1))
            .SelectMany(y => Enumerable.Range(0, Math.Max(0, Columns - width + 1)).Select(x => (X: x, Y: y)))
            .Where(p => FitsAt(p.X, p.Y, width, height));
    }

    /// <summary>The top-left cell of the first place an item of the size fits in (in the <paramref name="scan"/> order), or null.</summary>
    public (int X, int Y)? FreePlace(int width, int height, GridScan scan = GridScan.ByColumn)
    {
        foreach (var place in Places(width, height, scan))
            return place;
        return null;
    }

    /// <summary>True when an item of the size fits somewhere.</summary>
    public bool Fits(int width, int height) => FreePlace(width, height) is not null;

    /// <summary>
    /// True when an item of the size fits somewhere and leaves free a block of <paramref name="reserveWidth"/> by
    /// <paramref name="reserveHeight"/> (kept for a really big item).
    /// </summary>
    public bool FitsKeeping(int width, int height, int reserveWidth, int reserveHeight) =>
        Places(width, height).Any(p => Occupy(p.X, p.Y, width, height).Fits(reserveWidth, reserveHeight));

    /// <summary>The items that take a cell of the place of the size at (<paramref name="x"/>, <paramref name="y"/>), in <see cref="Items"/> order.</summary>
    public IReadOnlyList<Item> Covering(int x, int y, int width, int height) =>
        Items.Where(i => i.Position.X < x + width && x < i.Position.X + SizeOf(i).Width
                         && i.Position.Y < y + height && y < i.Position.Y + SizeOf(i).Height).ToList();

    /// <summary>The grid with the place of the size at (<paramref name="x"/>, <paramref name="y"/>) taken (by no item).</summary>
    public ItemGrid Occupy(int x, int y, int width, int height)
    {
        var used = (bool[,])_used.Clone();
        for (var dx = 0; dx < width; dx++)
        {
            for (var dy = 0; dy < height; dy++)
            {
                if (x + dx >= 0 && x + dx < Columns && y + dy >= 0 && y + dy < Rows)
                    used[x + dx, y + dy] = true;
            }
        }

        return new ItemGrid(Columns, Rows, Items, used);
    }

    /// <summary>The grid without the item of id <paramref name="id"/>.</summary>
    public ItemGrid Without(UnitId id) => new(Columns, Rows, Items.Where(i => i.Id != id));
}
