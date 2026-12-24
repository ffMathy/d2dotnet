using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// What an item is called, in the game's words: a unique's or set piece's own name, a runeword's, a magic or rare item's
/// of its affixes ("Shimmering Grand Charm", "Storm Loop"), a plain one's base.
/// </summary>
/// <remarks>
/// The affixes are numbers in the item's data (<see cref="ItemAffixes"/>). One is believed only when the game's table
/// allows it on the item and the item has what it gives; otherwise the item goes by its base's name.
/// </remarks>
public sealed class ItemNames
{
    private sealed record Affix(string Name, int RequiredLevel, CharacterClass? Favoured, int FavouredLevel, IReadOnlyList<ItemProperty> Properties, IReadOnlyList<string> Types, IReadOnlyList<string> Excluded);

    private readonly GameDatabase _data;
    private readonly Lazy<IReadOnlyList<Affix>> _prefixes, _suffixes, _rarePrefixes, _rareSuffixes;

    /// <summary>The names of <paramref name="data"/>'s tables and strings.</summary>
    public ItemNames(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _prefixes = new(() => Load("magicprefix"));
        _suffixes = new(() => Load("magicsuffix"));
        _rarePrefixes = new(() => Load("rareprefix"));
        _rareSuffixes = new(() => Load("raresuffix"));
    }

    /// <summary>The item's name: "Magefist", "Leaf", "Storm Loop", "Superior Monarch", "Grand Charm".</summary>
    public string Name(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var @base = Base(item);
        if (item.IsRuneword)
            return Runeword(item) is { } runeword ? RunewordName(runeword) : @base;
        if (!item.IsIdentified)
            return @base;
        return item.Quality switch
        {
            ItemQuality.Unique => Own(_data.UniqueItems.Find(item.FileIndex)?.Name) ?? @base,
            ItemQuality.Set => Own(_data.SetItems.Find(item.FileIndex)?.Name) ?? @base,
            ItemQuality.Superior => $"{Affixed("Hiquality", "Superior")} {@base}",
            ItemQuality.LowQuality => $"{Crude(item.FileIndex)} {@base}",
            ItemQuality.Magic => string.Join(' ', new[] { Word(MagicPrefix(item)), @base, Word(MagicSuffix(item)) }.Where(n => n.Length > 0)),
            ItemQuality.Rare or ItemQuality.Crafted => RareName(item) ?? @base,
            _ => @base,
        };

        string? Own(string? name) => name is { Length: > 0 } ? StatDescriber.Plain(_data.Localization.Translate(name, "item-names.json") ?? name) : null;
        string Word(Affix? affix) => affix is null ? "" : Affixed(affix.Name, affix.Name);
    }

    /// <summary>A set's piece's name ("Sigon's Guard").</summary>
    public string OfPiece(SetItemInfo piece)
    {
        ArgumentNullException.ThrowIfNull(piece);
        return StatDescriber.Plain(_data.Localization.Translate(piece.Name, "item-names.json") ?? piece.Name);
    }

    /// <summary>The base item's name ("Light Gauntlets").</summary>
    public string Base(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Of(item.Class);
    }

    /// <summary>A base item's, gem's or rune's name.</summary>
    public string Of(ItemId item) => StatDescriber.Plain(_data.Localization.GetItemName(item) ?? _data.Items.Find(item)?.Name ?? StatDescriber.AsWords(item.ToString()));

    /// <summary>A runeword's name ("Spirit").</summary>
    public string RunewordName(RunewordInfo runeword)
    {
        ArgumentNullException.ThrowIfNull(runeword);
        return _data.Localization.Translate(runeword.Key, "item-runes.json") is { Length: > 0 } made && made != runeword.Key ? StatDescriber.Plain(made) : runeword.Name;
    }

    /// <summary>The colour of the item's name.</summary>
    public static ItemTone ToneOf(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item switch
        {
            { IsRuneword: true } or { Quality: ItemQuality.Unique } => ItemTone.Unique,
            { Quality: ItemQuality.Magic } => ItemTone.Magic,
            { Quality: ItemQuality.Rare } => ItemTone.Rare,
            { Quality: ItemQuality.Set } => ItemTone.Set,
            { Quality: ItemQuality.Crafted } => ItemTone.Crafted,
            { IsQuestItem: true } => ItemTone.Unique,
            _ when RunewordCatalog.IsRune(item) => ItemTone.Crafted,
            { IsEthereal: true } or { IsSocketed: true } => ItemTone.Socketed,
            _ => ItemTone.Plain,
        };
    }

    /// <summary>
    /// The runeword a runeword item is: of those that go into its base, the one whose own stats it has all of, the one
    /// with most. (What raises the base, "+35% Enhanced Damage", does not read on the item: it is in its damage.)
    /// </summary>
    public RunewordInfo? Runeword(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.IsRuneword)
            return null;
        var sockets = item.GetStat(StatId.NumSockets);
        return _data.Runewords.Where(r => r.Enabled && (sockets is null || r.Runes.Count == sockets) && r.Types.Any(t => _data.IsItemType(item.TypeCode ?? "", t)))
            .Select(r => (Word: r, Stats: r.Properties.SelectMany(p => PropertyStats.Of(_data, p)).ToList()))
            .Where(r => r.Stats.Count > 0 && r.Stats.TrueForAll(s => Has(item, s)))
            .OrderByDescending(r => r.Stats.Count(s => !IsInBase(s.Id))).Select(r => r.Word).FirstOrDefault();
    }

    /// <summary>
    /// The level a magic item's affixes ask of a <paramref name="reader"/> (the class of an affix's own skill is asked for
    /// less: "of Enchantment" on a wand 18 of a Sorceress, 48 of anyone else); null when they are not all known (the item then asks for its base's level
    /// or more).
    /// </summary>
    internal int? AffixLevel(Item item, CharacterClass? reader)
    {
        if (item is not { Quality: ItemQuality.Magic, Affixes: { } affixes })
            return null;
        var (prefix, suffix) = (MagicPrefix(item), MagicSuffix(item));
        return (affixes.MagicPrefix == 0 || prefix is not null) && (affixes.MagicSuffix == 0 || suffix is not null)
            ? Math.Max(Asked(prefix, reader), Asked(suffix, reader)) : null;
    }

    private static int Asked(Affix? affix, CharacterClass? reader) =>
        affix is null ? 0 : affix.Favoured is { } favoured && favoured == reader ? affix.FavouredLevel : affix.RequiredLevel;

    /// <summary>
    /// The level the known affixes of an identified magic, rare or crafted item ask of a <paramref name="reader"/> (as in
    /// <see cref="AffixLevel"/>, less of the class whose own skill an affix gives; null: a mercenary, or any other class): the highest of them; a crafted item
    /// asks 10 more than that and 3 for each affix, 98 at the most (https://maxroll.gg/d2/items/crafted-items). 0 when none
    /// is known: it may ask for more than is known here.
    /// </summary>
    public int RequiredLevel(Item item, CharacterClass? reader = null)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Affixes is not { } affixes)
            return 0;
        var known = new[] { MagicPrefix(item), MagicSuffix(item) }
            .Concat(affixes.More.Select(n => Magic(item, _prefixes.Value, n) ?? Magic(item, _suffixes.Value, n))).OfType<Affix>().ToList();
        var most = known.Select(a => Asked(a, reader)).DefaultIfEmpty(0).Max();
        return item.Quality == ItemQuality.Crafted && known.Count > 0 ? Math.Min(98, most + 10 + 3 * known.Count) : most;
    }

    // Folded into the item's defense, damage and durability: no stat of its own.
    private static bool IsInBase(StatId stat) =>
        stat is StatId.EnhancedDefense or StatId.EnhancedDamage or StatId.EnhancedDamageMax or StatId.MaxDurabilityPercent or StatId.MinDamage or StatId.MaxDamage or StatId.Defense;

    // (A chance to cast is its skill and level, whatever the number; what is folded away cannot be asked for. Charges
    // are told by their skill alone: an affix's skill level grows with the level of the item it was rolled on.)
    private static bool Has(Item item, Stat stat) => IsInBase(stat.Id) || (stat.Id == StatId.ItemChargedSkill
        ? item.Stats.Any(s => s.Id == stat.Id && s.Layer >> 6 == stat.Layer >> 6) : item.Stats.Contains(stat.Id, stat.Layer));

    private string Affixed(string key, string fallback) => StatDescriber.Plain(_data.Localization.Get(key, "item-nameaffixes.json") ?? fallback);

    private string Crude(int row)
    {
        var name = _data.GetTable("lowqualityitems") is { } table && row >= 0 && row < table.RowCount ? table.GetString(row, 0) : "Low Quality";
        return Affixed(name, name);
    }

    private Affix? MagicPrefix(Item item) => Magic(item, _prefixes.Value, item.Affixes?.MagicPrefix ?? 0);

    private Affix? MagicSuffix(Item item) => Magic(item, _suffixes.Value, item.Affixes?.MagicSuffix ?? 0);

    // The row of the number, counted from 1 in its own table or in the suffixes and prefixes together (suffixes first, as
    // the game keeps them): the one the item can have and has the stats of.
    private Affix? Magic(Item item, IReadOnlyList<Affix> table, int number) => MagicRow(item, table, number) is { } row ? table[row] : null;

    /// <summary>The row of magicprefix.txt (its "Expansion" divider not counted) of a magic item's prefix; null when none is found.</summary>
    internal int? MagicPrefixRow(Item item) => MagicRow(item, _prefixes.Value, item.Affixes?.MagicPrefix ?? 0);

    /// <summary>The row of magicsuffix.txt (its "Expansion" divider not counted) of a magic item's suffix; null when none is found.</summary>
    internal int? MagicSuffixRow(Item item) => MagicRow(item, _suffixes.Value, item.Affixes?.MagicSuffix ?? 0);

    private int? MagicRow(Item item, IReadOnlyList<Affix> table, int number)
    {
        foreach (var row in new[] { number - 1, number - 1 - _suffixes.Value.Count })
        {
            if (number > 0 && row >= 0 && row < table.Count && table[row] is { Name.Length: > 0, Properties.Count: > 0 } affix && Allows(affix, item)
                && affix.Properties.SelectMany(p => PropertyStats.Of(_data, p)).All(s => Has(item, s)))
                return row;
        }

        return null;
    }

    // "Storm Loop": its two words are numbered together, the second words first.
    private string? RareName(Item item)
    {
        if (item.Affixes is not { } affixes)
            return null;
        var (first, second) = (affixes.RarePrefix - 1 - _rareSuffixes.Value.Count, affixes.RareSuffix - 1);
        if (first < 0 || first >= _rarePrefixes.Value.Count || second < 0 || second >= _rareSuffixes.Value.Count)
            return null;
        var (prefix, suffix) = (_rarePrefixes.Value[first], _rareSuffixes.Value[second]);
        if (!Allows(prefix, item) || !Allows(suffix, item))
            return null;
        string Word(string key) => Affixed(key, key) is { Length: > 0 } word ? char.ToUpperInvariant(word[0]) + word[1..] : key;
        return $"{Word(prefix.Name)} {Word(suffix.Name)}";
    }

    private bool Allows(Affix affix, Item item) =>
        item.TypeCode is { } type && affix.Types.Any(t => _data.IsItemType(type, t)) && !affix.Excluded.Any(t => _data.IsItemType(type, t));

    private IReadOnlyList<Affix> Load(string name)
    {
        if (_data.GetTable(name) is not { } table)
            return [];
        string Text(int row, string column) => table.HasColumn(column) ? table.GetString(row, column) : "";
        int Number(int row, string column) => table.HasColumn(column) ? table.GetInt32(row, column) : 0;
        string[] Codes(int row, string column, int most) => [.. Enumerable.Range(1, most).Select(i => Text(row, $"{column}{i}")).Where(c => c.Length > 0)];
        return Enumerable.Range(0, table.RowCount).Where(row => table.GetString(row, 0) != "Expansion")
            .Select(row => new Affix(table.GetString(row, 0), Number(row, "levelreq"), StatDescriber.ClassOf(Text(row, "class")), Number(row, "classlevelreq"),
                Enumerable.Range(1, 3).Where(i => Text(row, $"mod{i}code").Length > 0)
                    .Select(i => new ItemProperty(Text(row, $"mod{i}code"), Text(row, $"mod{i}param"), Number(row, $"mod{i}min"), Number(row, $"mod{i}max"))).ToArray(),
                Codes(row, "itype", 7), Codes(row, "etype", 5)))
            .ToArray();
    }
}
