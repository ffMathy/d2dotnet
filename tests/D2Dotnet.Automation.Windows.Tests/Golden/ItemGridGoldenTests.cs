using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Golden tests of the SampleBot's inventory and stash grids before they merge into <c>D2Dotnet.Game.ItemGrid</c>
/// (stage 10 of the architecture's migration): over every recorded inventory and stash, and over thinned copies of them (the
/// recordings are mostly full inventories and roomy stashes), where each grid function puts an item of each size, tie
/// breaking included: <c>InventoryPanel.FreePlace</c> (by row), <c>InventoryRoom.FreeSpot</c> (the library's
/// <c>CursorStower.FreeSpot</c> since stage 69, step 14, where StowCursorItemAsync moved), the places
/// <c>PackInventory</c> weighs (<c>FitsAt</c>), <c>Fits</c>, <c>FitsKeepingReserve</c>, <c>FreeCellsOf</c>,
/// <c>StashService.FreePlace</c> (by column) and <c>Bot.SwapPlace</c>. (<c>MakeRoomFor</c> has its own golden test.)
/// </summary>
public sealed class ItemGridGoldenTests
{
    private static readonly (int Width, int Height)[] Sizes = [(1, 1), (1, 2), (1, 3), (1, 4), (2, 1), (2, 2), (2, 3), (2, 4), (3, 2), (4, 1)];

    private static string Place((int X, int Y)? place) => place is { } p ? $"{p.X},{p.Y}" : "none";

    private static string Describe(Item item) => $"{item.Quality} {item.Class} {item.Location} {item.Position.X},{item.Position.Y}";

    // The items as recorded, and thinned: every second item gone, then every item but each third (so the grid functions
    // find room in inventories that were recorded full).
    private static IEnumerable<(string Variant, List<Item> Items)> Variants(IReadOnlyList<Item> items)
    {
        yield return ("as recorded", items.ToList());
        if (items.Count > 1)
            yield return ("every second item gone", items.Where((_, i) => i % 2 == 0).ToList());
        if (items.Count > 2)
            yield return ("only every third item", items.Where((_, i) => i % 3 == 0).ToList());
    }

    private static string Key(IEnumerable<Item> items) => string.Join(",", items.Select(i => $"{i.Id.Value}@{i.Position.X},{i.Position.Y}").Order());

    /// <summary>The inventory's grid functions over each recorded inventory.</summary>
    [GoldenFact]
    public void Inventory_grid()
    {
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.DistinctBy(m => Key(m.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory))))
        {
            // (All the items, as the callers pass them: the grid functions keep those in the inventory.)
            var all = moment.Snapshot.Inventory.Items;
            var carried = all.Where(i => i.Location == ItemLocation.Inventory).ToList();
            var others = all.Where(i => i.Location != ItemLocation.Inventory).ToList();
            foreach (var (variant, kept) in Variants(carried))
            {
                var items = kept.Concat(others).ToList();
                lines.Add($"{moment}, {variant}: {kept.Count} carried, {InventoryRoom.FreeCellsOf(items)} cells free, the reserve {(InventoryRoom.HasReserve(items) ? "free" : "taken")}");
                foreach (var (width, height) in Sizes)
                {
                    var places = new List<string>();
                    for (var x = 0; x + width <= 10; x++)
                    {
                        for (var y = 0; y + height <= 4; y++)
                        {
                            if (ItemGrid.Inventory(kept).FitsAt(x, y, width, height))
                                places.Add($"{x},{y}");
                        }
                    }

                    lines.Add($"  {width}x{height}: panel {Place(D2Dotnet.Automation.Steps.Panels.InventoryPanel.FreePlace(items, width, height))}, "
                              + $"spot {Place(Privates.Call<(int X, int Y)?>(typeof(D2Dotnet.Automation.Items.CursorStower), "FreeSpot", kept, width, height))}, "
                              + $"fits {InventoryRoom.Fits(items, width, height)}, keeping the reserve {InventoryRoom.FitsKeepingReserve(items, width, height)}, "
                              + $"places {(places.Count == 0 ? "none" : string.Join(" ", places))}");
                }
            }
        }

        GoldenFile.Verify("InventoryGrid", lines);
    }

    /// <summary>The personal stash tab's free place over each recorded stash.</summary>
    [GoldenFact]
    public void Stash_grid()
    {
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.DistinctBy(m => Key(m.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Stash))))
        {
            var stashed = moment.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Stash).ToList();
            if (stashed.Count == 0)
                continue;
            // The stash filled up besides: a 1x1 item in every cell of its first rows, so that the places left are few.
            var filler = stashed[0];
            var full = stashed.Concat(Enumerable.Range(0, 60).Select(c => filler with { Id = new UnitId(0xFFFF_0000 + (uint)c), Info = null, Position = new Point(c % 10, c / 10) })).ToList();
            foreach (var (variant, items) in Variants(stashed).Append(("with its first six rows taken", full)))
            {
                lines.Add($"{moment}, {variant}: {items.Count} stashed");
                lines.Add("  " + string.Join(", ", Sizes.Select(s => $"{s.Width}x{s.Height} {Place(StashService.FreePlace(items, s.Width, s.Height))}")));
            }
        }

        GoldenFile.Verify("StashGrid", lines);
    }

    /// <summary>
    /// <c>InventoryKeeper.SwapPlace</c> (was <c>Bot.SwapPlace</c>): where an item held on the cursor goes in for exactly one droppable carried item, at each
    /// recorded inventory, for a held item of each size the recordings hold.
    /// </summary>
    [GoldenFact]
    public void SwapPlace_decisions()
    {
        var held = GoldenMoments.All.SelectMany(m => m.Snapshot.Inventory.Items)
            .Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash && i.Info is not null)
            .DistinctBy(i => (i.Info!.InventoryWidth, i.Info.InventoryHeight))
            .OrderBy(i => i.Info!.InventoryWidth).ThenBy(i => i.Info!.InventoryHeight)
            .Select(i => i with { Id = new UnitId(0xFFFF_1000), Location = ItemLocation.Cursor })
            .ToList();
        var lines = new List<string>();
        foreach (var moment in GoldenMoments.All.DistinctBy(m => Key(m.Snapshot.Inventory.Items.Where(i => i.Location == ItemLocation.Inventory))))
        {
            var inventory = moment.Snapshot.Inventory;
            var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
            var others = inventory.Items.Where(i => i.Location != ItemLocation.Inventory).ToList();
            foreach (var (variant, kept) in Variants(carried))
            {
                var test = GoldenServices.At(moment);
                test.Source.Inventory = inventory with { Items = kept.Concat(others).ToList() };
                lines.Add($"{moment}, {variant}: {kept.Count} carried");
                foreach (var item in held)
                {
                    var swap = test.Get<InventoryKeeper>().SwapPlace(item); // (stage 69: the library's InventoryKeeper, was Bot.SwapPlace)
                    lines.Add($"  {item.Info!.InventoryWidth}x{item.Info.InventoryHeight} {item.Class}: "
                              + $"{(swap is { } s ? $"at {s.Cell.X},{s.Cell.Y} for the {Describe(s.Out)}" : "no swap")}");
                }
            }
        }

        GoldenFile.Verify("SwapPlace", lines);
    }

    /// <summary>
    /// <c>HoradricCube</c>'s packing of a recipe's inputs (<c>FreeCell</c> before the move, an <see cref="ItemGrid"/> now) into the 3 by 4 cube, the biggest first: where each goes, over
    /// the recipes' sizes (Khalim's Will, the Horadric Staff, a rejuvenation, a rune upgrade) and every mix of sizes that
    /// fits the cube or overflows it.
    /// </summary>
    [GoldenFact]
    public void Cube_packing()
    {
        var recipes = new List<(string Name, (int Width, int Height)[] Inputs)>
        {
            ("Khalim's Will", [(2, 3), (1, 1), (1, 1), (1, 1)]),
            ("the Horadric Staff", [(1, 4), (1, 3), (1, 1)]),
            ("a rejuvenation", [(1, 1), (1, 1), (1, 1), (1, 1), (1, 1), (1, 1), (1, 1)]),
            ("a rune upgrade", [(1, 1), (1, 1), (1, 1), (1, 1)]),
        };
        var sizes = new (int Width, int Height)[] { (2, 4), (2, 3), (2, 2), (2, 1), (1, 4), (1, 3), (1, 2), (1, 1) };
        foreach (var a in sizes)
        {
            foreach (var b in sizes)
            {
                foreach (var c in sizes)
                    recipes.Add(($"{a.Width}x{a.Height}, {b.Width}x{b.Height}, {c.Width}x{c.Height} and 1x1s", [a, b, c, (1, 1), (1, 1), (1, 1)]));
            }
        }

        var lines = new List<string>();
        foreach (var (name, inputs) in recipes)
        {
            // (As HoradricCube packs them: the first free place, by column, taken in its turn.)
            var cube = new ItemGrid(3, 4, []);
            var cells = new List<string>();
            foreach (var (width, height) in inputs.OrderByDescending(i => i.Width * i.Height))
            {
                var cell = cube.FreePlace(width, height);
                if (cell is { } c)
                    cube = cube.Occupy(c.X, c.Y, width, height);
                cells.Add($"{width}x{height} {Place(cell)}");
            }

            lines.Add($"{name}: {string.Join(", ", cells)}");
        }

        GoldenFile.Verify("CubePacking", lines);
    }
}
