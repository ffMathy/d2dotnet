using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>
/// What a belt lacks to be full, column by column: healing and mana potions are drunk from the belt alone, so it is the
/// belt, not the inventory, that a town visit fills.
/// </summary>
public static class BeltNeeds
{
    /// <summary>
    /// The potions of each kind that fill <paramref name="belt"/>: a column begun takes more of its own kind (a
    /// rejuvenation's healing ones), an empty one the kind <paramref name="layout"/> plans that no other column holds yet.
    /// </summary>
    public static IReadOnlyDictionary<PotionType, int> Of(Belt belt, IReadOnlyList<PotionType> layout)
    {
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(layout);
        var needs = new Dictionary<PotionType, int>();
        var planned = layout.ToList();
        var empty = 0;
        for (var c = 0; c < 4; c++)
        {
            var column = belt.Items.Where(i => i.Position.X % 4 == c).OrderBy(i => i.Position.X).ToList();
            if (column.Count == 0)
            {
                empty++;
                continue;
            }

            var kind = KindOf(column[0]);
            planned.Remove(kind);
            needs[kind] = needs.GetValueOrDefault(kind) + Math.Max(0, belt.Rows - column.Count);
        }

        foreach (var kind in planned.Concat(Enumerable.Repeat(PotionType.Healing, 4)).Take(empty))
            needs[kind] = needs.GetValueOrDefault(kind) + belt.Rows;
        return needs;
    }

    /// <summary>
    /// A column to drink empty so that a kind <paramref name="layout"/> plans gets one: with no column empty, the shortest of
    /// the kind holding more columns than planned while another holds fewer; null when the columns are as planned.
    /// </summary>
    public static int? ColumnToFree(Belt belt, IReadOnlyList<PotionType> layout)
    {
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(layout);
        var columns = belt.Items.GroupBy(i => i.Position.X % 4).Select(g => (Column: g.Key, Kind: KindOf(g.OrderBy(i => i.Position.X).First()), Count: g.Count())).ToList();
        if (columns.Count < 4)
            return null;
        int Held(PotionType kind) => columns.Count(c => c.Kind == kind);
        int Planned(PotionType kind) => layout.Count(t => t == kind);
        if (!layout.Any(kind => Held(kind) < Planned(kind)))
            return null;
        return columns.Where(c => Held(c.Kind) > Planned(c.Kind)).OrderBy(c => c.Count).ThenBy(c => c.Column).Select(c => (int?)c.Column).FirstOrDefault();
    }

    private static PotionType KindOf(Item potion) =>
        potion.IsManaPotion ? PotionType.Mana
        : potion.IsRejuvenationPotion ? PotionType.Rejuvenation
        : potion.IsAntidotePotion ? PotionType.Antidote
        : potion.IsThawingPotion ? PotionType.Thawing
        : PotionType.Healing;
}
