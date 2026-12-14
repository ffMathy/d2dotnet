namespace D2Dotnet.Automation.Items.Packing;

/// <summary>An item in a grid: where it lies and how many cells it takes. A fixed one is never moved.</summary>
/// <param name="Id">Its unit id.</param>
/// <param name="X">The column of its top-left cell.</param>
/// <param name="Y">The row of its top-left cell.</param>
/// <param name="Width">The columns it takes.</param>
/// <param name="Height">The rows it takes.</param>
/// <param name="Fixed">Never moved (the tomes and the cube in their place).</param>
internal readonly record struct PackedItem(uint Id, int X, int Y, int Width, int Height, bool Fixed = false);

/// <summary>
/// The cells of a grid of at most 128 cells as the bits of a number, column by column: what is free, and where a size fits,
/// in a few shifts. (Thousands of layouts are tried for one item put away.)
/// </summary>
internal sealed class PackingGrid
{
    private readonly UInt128[,] _starts;

    /// <summary>A grid of <paramref name="columns"/> by <paramref name="rows"/>.</summary>
    public PackingGrid(int columns, int rows)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThan(columns * rows, 127);
        (Columns, Rows) = (columns, rows);
        All = (UInt128.One << (columns * rows)) - 1;
        _starts = new UInt128[columns + 1, rows + 1];
        for (var w = 1; w <= columns; w++)
            for (var h = 1; h <= rows; h++)
                for (var x = 0; x + w <= columns; x++)
                    for (var y = 0; y + h <= rows; y++)
                        _starts[w, h] |= UInt128.One << (x * rows + y);
    }

    public int Columns { get; }

    public int Rows { get; }

    /// <summary>Every cell.</summary>
    public UInt128 All { get; }

    /// <summary>The cells of a place.</summary>
    public UInt128 Cells(int x, int y, int width, int height)
    {
        var column = ((UInt128.One << height) - 1) << y;
        UInt128 cells = 0;
        for (var i = 0; i < width; i++)
            cells |= column << ((x + i) * Rows);
        return cells;
    }

    public UInt128 Cells(PackedItem item) => Cells(item.X, item.Y, item.Width, item.Height);

    /// <summary>The cells the items take.</summary>
    public UInt128 Used(IEnumerable<PackedItem> items)
    {
        UInt128 used = 0;
        foreach (var item in items)
            used |= Cells(item);
        return used & All;
    }

    /// <summary>The top-left cells (as bits) where a size fits in what is free.</summary>
    public UInt128 Places(UInt128 used, int width, int height)
    {
        if (width > Columns || height > Rows)
            return 0;
        var free = ~used & All;
        var starts = free;
        for (var i = 1; i < height; i++)
            starts &= free >> i;
        var tall = starts;
        for (var i = 1; i < width; i++)
            starts &= tall >> (i * Rows);
        return starts & _starts[width, height];
    }

    /// <summary>The first place of <see cref="Places"/>, as a bit's index: the leftmost, then the highest.</summary>
    public static int First(UInt128 places) => (int)UInt128.TrailingZeroCount(places);

    public (int X, int Y) At(int index) => (index / Rows, index % Rows);

    /// <summary>How much of a place's edge lies against the grid's sides and what is taken: the more, the less room is broken up.</summary>
    public int Contact(UInt128 used, int x, int y, int width, int height)
    {
        var contact = 0;
        if (x == 0) contact += height;
        else contact += Count(used & Cells(x - 1, y, 1, height));
        if (x + width == Columns) contact += height;
        else contact += Count(used & Cells(x + width, y, 1, height));
        if (y == 0) contact += width;
        else contact += Count(used & Cells(x, y - 1, width, 1));
        if (y + height == Rows) contact += width;
        else contact += Count(used & Cells(x, y + height, width, 1));
        return contact;
    }

    public static int Count(UInt128 cells) => (int)UInt128.PopCount(cells);
}
