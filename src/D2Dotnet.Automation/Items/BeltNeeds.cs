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
    /// A column to drink empty so that a kind <paramref name="layout"/> plans gets one: while the planned kinds lack more
    /// columns than are empty, the shortest of a kind holding more columns than planned (a rejuvenation's last, and only for healing or mana that has no column and no empty one); null when
    /// the empty columns are enough for what is missing.
    /// </summary>
    // (Only with no column empty, it was: one empty column and both mana columns held by healing potions picked up, the
    // visit bought healing for the empty one too and no mana, and Velmora fought Baal's waves at 0 to 10% mana for
    // minutes, run3648 18:10-18:16, 19 December 2026.)
    public static int? ColumnToFree(Belt belt, IReadOnlyList<PotionType> layout)
    {
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(layout);
        var columns = Columns(belt);
        if (ColumnsLacking(columns, layout) <= 4 - columns.Count)
            return null;
        int Held(PotionType kind) => columns.Count(c => c.Kind == kind);
        int Planned(PotionType kind) => layout.Count(t => t == kind);
        // (Never a rejuvenation for an antidote or a thawing potion: BeltRefiller.ToClear.)
        // (Nor while an empty column takes what has none: Osmund's healing column drunk for mana first, and then a rejuvenation at full life for the second one of it;
        // run4564 02:46:11, 31 December 2026.)
        var vital = layout.Distinct().Count(t => t is PotionType.Healing or PotionType.Mana && Held(t) == 0) > 4 - columns.Count;
        return columns.Where(c => Held(c.Kind) > Planned(c.Kind) && (vital || c.Kind != PotionType.Rejuvenation)).OrderBy(c => c.Kind == PotionType.Rejuvenation).ThenBy(c => c.Count).ThenBy(c => c.Column)
            .Select(c => (int?)c.Column).FirstOrDefault();
    }

    /// <summary>
    /// Whether <paramref name="gold"/> buys as many potions of a kind the belt lacks as are drunk to free <paramref name="column"/>, at the
    /// cheapest one's price (<paramref name="cheapest"/>): else the potions in it are worth more than the empty place.
    /// </summary>
    // (A new Necromancer with no gold drank two of the four healing potions the game gives, for mana potions they could not buy, run3890
    // 06:54:48, 23 December 2026.)
    internal static bool PaysToFree(Belt belt, IReadOnlyList<PotionType> layout, int column, long gold, Func<PotionType, int> cheapest)
    {
        var columns = Columns(belt);
        var drunk = columns.Where(c => c.Column == column).Sum(c => c.Count);
        return layout.Distinct().Where(kind => columns.Count(c => c.Kind == kind) < layout.Count(t => t == kind)).Any(kind => gold >= (long)drunk * cheapest(kind));
    }

    /// <summary>
    /// Whether <paramref name="belt"/> has none left of <paramref name="kind"/> while the bag (<paramref name="carried"/>) holds some and a
    /// column is empty for them: moved over, the character has not run out.
    /// </summary>
    internal static bool RefillsFrom(Belt belt, IEnumerable<Item> carried, PotionType kind) =>
        Columns(belt) is var columns && columns.Count < 4 && columns.TrueForAll(c => c.Kind != kind) && carried.Any(i => i.IsPotionOf(kind));

    /// <summary>How many more columns the kinds <paramref name="layout"/> plans need than <paramref name="belt"/> gives them.</summary>
    public static int ColumnsLacking(Belt belt, IReadOnlyList<PotionType> layout)
    {
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(layout);
        return ColumnsLacking(Columns(belt), layout);
    }

    private static int ColumnsLacking(List<(int Column, PotionType Kind, int Count)> columns, IReadOnlyList<PotionType> layout) =>
        layout.Distinct().Sum(kind => Math.Max(0, layout.Count(t => t == kind) - columns.Count(c => c.Kind == kind)));

    private static List<(int Column, PotionType Kind, int Count)> Columns(Belt belt) =>
        belt.Items.GroupBy(i => i.Position.X % 4).Select(g => (Column: g.Key, Kind: KindOf(g.OrderBy(i => i.Position.X).First()), Count: g.Count())).ToList();

    private static PotionType KindOf(Item potion) =>
        potion.IsManaPotion ? PotionType.Mana
        : potion.IsRejuvenationPotion ? PotionType.Rejuvenation
        : potion.IsAntidotePotion ? PotionType.Antidote
        : potion.IsThawingPotion ? PotionType.Thawing
        : PotionType.Healing;
}
