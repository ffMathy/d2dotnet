using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Tests.Game;

public sealed class ItemGridTests
{
    private static Item At(uint id, int x, int y, int width = 1, int height = 1, ItemLocation location = ItemLocation.Inventory) => new()
    {
        Id = new UnitId(id),
        Info = new ItemInfo(ItemId.HandAxe, ItemKind.Weapon, "i", "i", "i", "", "", "", "axe", width, height, 0, 0),
        Position = new Point(x, y),
        Location = location,
    };

    [Fact]
    public void An_item_takes_its_base_items_cells_and_one_cell_without_a_row()
    {
        var grid = ItemGrid.Inventory([At(1, 0, 0, 2, 3), At(2, 9, 3) with { Info = null }]);
        Assert.Equal(40 - 6 - 1, grid.FreeCells);
        Assert.True(grid.IsUsed(1, 2));
        Assert.False(grid.IsUsed(2, 0));
        Assert.False(grid.IsUsed(10, 0));
    }

    [Fact]
    public void Inventory_keeps_only_the_carried_items_and_clips_cells_outside()
    {
        var grid = ItemGrid.Inventory([At(1, 0, 0, location: ItemLocation.Equipped), At(2, 9, 3, 2, 2)]);
        Assert.Single(grid.Items);
        Assert.Equal(39, grid.FreeCells);
    }

    [Fact]
    public void The_scan_order_breaks_ties()
    {
        // The first column full but its bottom cell; the first row full but its last cell.
        var grid = ItemGrid.Inventory([At(1, 0, 0), At(2, 0, 1), At(3, 0, 2), .. Enumerable.Range(1, 8).Select(x => At(10 + (uint)x, x, 0))]);
        Assert.Equal((0, 3), grid.FreePlace(1, 1));
        Assert.Equal((9, 0), grid.FreePlace(1, 1, GridScan.ByRow));
        Assert.Equal((1, 1), grid.FreePlace(2, 2));
        Assert.Null(grid.FreePlace(1, 5));
    }

    [Fact]
    public void Fits_keeping_a_block_free()
    {
        // Only columns 0 to 3 free: a 2x4 item fits, but then no second 2x4 block is left; a 1x1 leaves one.
        var grid = ItemGrid.Inventory([At(1, 4, 0, 6, 4)]);
        Assert.True(grid.Fits(2, 4));
        Assert.True(grid.FitsKeeping(2, 4, 2, 4));
        Assert.False(grid.FitsKeeping(3, 4, 2, 4));
        Assert.True(grid.FitsKeeping(1, 1, 2, 4));
    }

    [Fact]
    public void Covering_lists_the_items_under_a_place_and_occupy_leaves_the_grid_as_it_was()
    {
        var grid = ItemGrid.Inventory([At(1, 0, 0, 2, 2), At(2, 2, 0), At(3, 5, 3)]);
        Assert.Equal([1u, 2u], grid.Covering(1, 0, 2, 1).Select(i => i.Id.Value));
        Assert.Empty(grid.Covering(3, 1, 2, 2));
        var taken = grid.Occupy(3, 0, 2, 4);
        Assert.Equal(grid.FreeCells - 8, taken.FreeCells);
        Assert.True(grid.FitsAt(3, 0, 2, 4));
        Assert.False(taken.FitsAt(3, 0, 2, 4));
        Assert.Equal(grid.FreeCells + 4, grid.Without(new UnitId(1)).FreeCells);
    }

    [Fact]
    public void Positions_are_every_place_inside_the_grid_column_by_column()
    {
        var grid = ItemGrid.Stash([]);
        Assert.Equal(9 * 7, grid.Positions(2, 4).Count());
        Assert.Equal((0, 1), grid.Positions(2, 4).ElementAt(1));
        Assert.False(grid.FitsAt(9, 0, 2, 1));
    }
}
