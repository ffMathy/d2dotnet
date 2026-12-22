using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>What a charm is, and which is worth carrying: asked by the sale and by the wish list.</summary>
internal static class CharmRules
{
    // The least score (life, resistances, skills...) of a charm worth its cells.
    private const double WorthCarrying = 5;

    /// <summary>
    /// The block of the bag the charms always leave free for everything else (the user's rule: "at least 4X4 available
    /// charm-wise for other things"; a bag full of grand and large charms left no room for loot, keys and tomes).
    /// </summary>
    public const int FreeWidth = 4, FreeHeight = 4;

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public static bool IsCharm(GameDatabase data, Item item) => item.TypeCode is { } type && data.IsItemType(type, "char");

    /// <summary>True for a charm worth carrying for the class (on its own, whatever else the character carries).</summary>
    public static bool IsGood(GameDatabase data, GearEvaluator gear, Item item, CharacterClass characterClass) =>
        IsCharm(data, item) && gear.Score(item, characterClass) >= WorthCarrying;

    /// <summary>
    /// True for a charm worth carrying that is among those the character keeps: the best of the identified good charms the character carries
    /// (with <paramref name="item"/> among them, wherever it is now), taken by score, each while all those taken still
    /// leave a <see cref="FreeWidth"/> by <see cref="FreeHeight"/> block of the bag free. A weaker one is sold, or left.
    /// </summary>
    public static bool IsKept(GameDatabase data, GearEvaluator gear, Item item, IEnumerable<Item> carried, CharacterClass characterClass)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(carried);
        if (!IsGood(data, gear, item, characterClass))
            return false;
        var rivals = carried.Where(i => i.Id != item.Id && i.Location == ItemLocation.Inventory && i.IsIdentified && IsGood(data, gear, i, characterClass))
            .Append(item)
            .OrderByDescending(i => gear.Score(i, characterClass) ?? 0).ThenBy(i => i.Id.Value);
        var kept = new List<Item>();
        foreach (var charm in rivals)
        {
            if (LeavesFree([.. kept, charm]))
                kept.Add(charm);
            if (charm.Id == item.Id)
                return kept.Count > 0 && kept[^1].Id == item.Id;
        }

        return false;
    }

    /// <summary>
    /// True when <paramref name="charms"/>, laid out alone in the bag (tallest first, column by column), leave a
    /// <see cref="FreeWidth"/> by <see cref="FreeHeight"/> block free. (Charms are one cell wide: the tallest first fills
    /// the columns as tightly as they go, and the free ones are left together on the right.)
    /// </summary>
    public static bool LeavesFree(IEnumerable<Item> charms)
    {
        ArgumentNullException.ThrowIfNull(charms);
        var grid = new ItemGrid(ItemGrid.InventoryColumns, ItemGrid.InventoryRows, []);
        foreach (var (width, height) in charms.Select(ItemGrid.SizeOf).OrderByDescending(s => s.Height).ThenByDescending(s => s.Width))
        {
            if (grid.FreePlace(width, height) is not { } place)
                return false;
            grid = grid.Occupy(place.X, place.Y, width, height);
        }

        return grid.Fits(FreeWidth, FreeHeight);
    }
}
