using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>What one click that fills the belt (a right click with Shift on a vendor's potion) would put in it.</summary>
public static class BeltFill
{
    /// <summary>
    /// How many potions of <paramref name="kind"/> the click buys: the free slots of the columns that hold the kind, and of the
    /// empty ones; 0 when an empty column is meant for another kind by <paramref name="layout"/> (the game fills those too, and
    /// a belt all healing has no mana in it).
    /// </summary>
    /// <param name="belt">The belt.</param>
    /// <param name="layout">What each column is for.</param>
    /// <param name="kind">The potion to buy.</param>
    public static int Slots(Belt belt, IReadOnlyList<PotionType> layout, PotionType kind)
    {
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(layout);
        var columns = Enumerable.Range(0, 4).Select(c => belt.Items.Where(i => i.Position.X % 4 == c).OrderBy(i => i.Position.X).ToList()).ToList();
        var ofKind = columns.Where(c => c.Count > 0 && InventoryRoom.FitsColumn(c[0], kind)).ToList();
        var empty = columns.Count(c => c.Count == 0);
        return empty > Math.Max(0, layout.Count(t => t == kind) - ofKind.Count) ? 0 : ofKind.Sum(c => belt.Rows - c.Count) + empty * belt.Rows;
    }
}
