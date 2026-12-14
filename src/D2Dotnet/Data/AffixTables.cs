namespace D2Dotnet.Data;

/// <summary>A magic prefix or suffix: a row of magicprefix.txt or magicsuffix.txt.</summary>
/// <param name="Name">The <c>Name</c> column (Prismatic, of the Apprentice).</param>
/// <param name="IsPrefix">True for a prefix.</param>
/// <param name="Level">The <c>level</c> column: the least affix level it rolls at.</param>
/// <param name="MaxLevel">The <c>maxlevel</c> column: the highest affix level it rolls at; 0 for none.</param>
/// <param name="Frequency">The <c>frequency</c> column: how likely it is beside the others.</param>
/// <param name="Group">The <c>group</c> column: an item has one affix of a group at most.</param>
/// <param name="Types">The item types it rolls on (<c>itype1</c> to <c>itype7</c>; their kinds too).</param>
/// <param name="ExcludedTypes">The item types it does not roll on (<c>etype1</c> to <c>etype5</c>).</param>
/// <param name="Properties">What it gives.</param>
public sealed record MagicAffix(string Name, bool IsPrefix, int Level, int MaxLevel, int Frequency, int Group,
    IReadOnlyList<string> Types, IReadOnlyList<string> ExcludedTypes, IReadOnlyList<ItemProperty> Properties)
{
    /// <summary>The <c>levelreq</c> column: the level it asks of who wears it.</summary>
    public int RequiredLevel { get; init; }
}

/// <summary>
/// The prefixes and suffixes a rare or a crafted item rolls (those with the <c>rare</c> column set), from magicprefix.txt and
/// magicsuffix.txt. The rules of the rolls are those of https://maxroll.gg/d2/items/crafted-items.
/// </summary>
public sealed class AffixTables
{
    private readonly GameDatabase _data;

    /// <summary>The affixes of <paramref name="data"/>'s tables.</summary>
    public AffixTables(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        OfRares = [.. Load("magicprefix", isPrefix: true), .. Load("magicsuffix", isPrefix: false)];
    }

    /// <summary>Every affix rare and crafted items roll.</summary>
    public IReadOnlyList<MagicAffix> OfRares { get; }

    /// <summary>The affixes of rare and crafted items that <paramref name="kind"/> can have at the affix level.</summary>
    public IReadOnlyList<MagicAffix> For(ItemInfo kind, int affixLevel)
    {
        ArgumentNullException.ThrowIfNull(kind);
        return OfRares.Where(a => a.Level <= affixLevel && (a.MaxLevel == 0 || affixLevel <= a.MaxLevel)
            && a.Types.Any(t => _data.IsItemType(kind.Type, t)) && !a.ExcludedTypes.Any(t => _data.IsItemType(kind.Type, t))).ToList();
    }

    /// <summary>
    /// The affix level of an item of <paramref name="kind"/> at <paramref name="itemLevel"/>: the item level less half the
    /// base's own (more than it past 99), or the two together for a base with a <c>magic lvl</c> (circlets, orbs, staves).
    /// </summary>
    public static int AffixLevel(ItemInfo kind, int itemLevel)
    {
        ArgumentNullException.ThrowIfNull(kind);
        var level = Math.Max(Math.Min(itemLevel, 99), kind.Level);
        if (kind.MagicLevel > 0)
            return Math.Min(level + kind.MagicLevel, 99);
        var half = kind.Level / 2;
        return Math.Clamp(level < 99 - half ? level - half : 2 * level - 99, 1, 99);
    }

    private IEnumerable<MagicAffix> Load(string table, bool isPrefix)
    {
        if (_data.GetTable(table) is not { } t)
            yield break;
        for (var row = 0; row < t.RowCount; row++)
        {
            // (The classic game's rows, version 0, have a frequency of 0.)
            if (!t.GetBoolean(row, "spawnable") || !t.GetBoolean(row, "rare") || t.GetInt32(row, "frequency") is not (> 0 and var frequency))
                continue;
            yield return new MagicAffix(t.GetString(row, "Name"), isPrefix, t.GetInt32(row, "level"), t.GetInt32(row, "maxlevel"), frequency, t.GetInt32(row, "group"),
                Codes(t, row, "itype", 7), Codes(t, row, "etype", 5), Properties(t, row)) { RequiredLevel = t.GetInt32(row, "levelreq") };
        }
    }

    private static List<string> Codes(ExcelTable t, int row, string column, int count) =>
        [.. Enumerable.Range(1, count).Select(n => t.GetColumnIndex($"{column}{n}")).Where(c => c >= 0).Select(c => t.GetString(row, c)).Where(c => c.Length > 0)];

    private static List<ItemProperty> Properties(ExcelTable t, int row) =>
    [
        .. Enumerable.Range(1, 3).Where(n => t.GetString(row, $"mod{n}code").Length > 0).Select(n => new ItemProperty(
            t.GetString(row, $"mod{n}code"), t.GetString(row, $"mod{n}param"), t.GetInt32(row, $"mod{n}min"), t.GetInt32(row, $"mod{n}max"))),
    ];
}
