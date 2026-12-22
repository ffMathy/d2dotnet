using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>A crafting recipe of the Horadric Cube (cubemain.txt, output <c>usetype,crf</c>): a magic item of its kind, a jewel, a rune and a perfect gem into a crafted one.</summary>
/// <param name="Name">What it makes: Caster Amulet, Blood Ring.</param>
/// <param name="Base">The base it takes: an item's code, or an item type's (<c>amul</c>, <c>axe</c>).</param>
/// <param name="AnyTier">True when the exceptional and elite versions of the base do too (<c>upg</c>).</param>
/// <param name="Rune">The rune.</param>
/// <param name="Gem">The perfect gem.</param>
/// <param name="Properties">What every one has, beside its random affixes.</param>
public sealed record CraftRecipe(string Name, string Base, bool AnyTier, ItemId Rune, ItemId Gem, IReadOnlyList<ItemProperty> Properties)
{
    /// <summary>The share of their level in the crafted item's, percent (<c>plvl</c>).</summary>
    public int PlayerLevelPercent { get; init; }

    /// <summary>The share of the base's item level in the crafted item's, percent (<c>ilvl</c>).</summary>
    public int ItemLevelPercent { get; init; }

    /// <summary>The item level of what it makes, for a character and a base of these levels.</summary>
    public int ItemLevel(int characterLevel, int baseLevel) => characterLevel * PlayerLevelPercent / 100 + baseLevel * ItemLevelPercent / 100;

    /// <inheritdoc/>
    public override string ToString() => Name;
}

/// <summary>A crafted item as it may come out of the cube.</summary>
/// <param name="Item">The item.</param>
/// <param name="RequiredLevel">The level it asks for: its highest affix's and 10 more, with 3 for each affix.</param>
public sealed record CraftedRoll(Item Item, int RequiredLevel);

/// <summary>
/// The crafting recipes as the game's tables have them, and what they may make: the fixed properties and one to four random
/// affixes, at most three of them prefixes or suffixes. How many, and at which levels: https://maxroll.gg/d2/items/crafted-items
/// and https://classic.battle.net/diablo2exp/items/crafteditems.shtml.
/// </summary>
public sealed class CraftRecipes
{
    private const string JewelCode = "jew";

    private readonly GameDatabase _data;

    /// <summary>The recipes of <paramref name="data"/>'s cubemain.txt (none where it has no such table).</summary>
    public CraftRecipes(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        All = data.GetTable("cubemain") is { } table ? [.. Load(table)] : [];
    }

    /// <summary>Every crafting recipe.</summary>
    public IReadOnlyList<CraftRecipe> All { get; }

    /// <summary>The kinds of item <paramref name="recipe"/> takes as its base.</summary>
    public IReadOnlyList<ItemInfo> Bases(CraftRecipe recipe) => [.. _data.Items.Where(i => i.Type.Length > 0 && !i.IsQuest && TakesKind(recipe, i))];

    /// <summary>True for a magic item the recipe takes.</summary>
    public bool Takes(CraftRecipe recipe, Item item)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(item);
        return item is { Quality: ItemQuality.Magic, Info: { } kind } && TakesKind(recipe, kind);
    }

    /// <summary>True for a jewel, which every recipe takes (of any quality).</summary>
    public bool IsJewel(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Info?.Code == JewelCode;
    }

    /// <summary>The chances of one, two, three and four affixes at an item level.</summary>
    public static IReadOnlyList<double> AffixCounts(int itemLevel) => itemLevel switch
    {
        <= 30 => [0.4, 0.2, 0.2, 0.2],
        <= 50 => [0, 0.6, 0.2, 0.2],
        <= 70 => [0, 0, 0.8, 0.2],
        _ => [0, 0, 0, 1],
    };

    /// <summary>
    /// <paramref name="count"/> items the recipe may make of a base, for a character of the level and a base of the item level.
    /// </summary>
    public IReadOnlyList<CraftedRoll> Rolls(CraftRecipe recipe, ItemInfo @base, int characterLevel, int baseLevel, int count, Random random)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(@base);
        ArgumentNullException.ThrowIfNull(random);
        var level = recipe.ItemLevel(characterLevel, baseLevel);
        var affixes = _data.AffixTables.For(@base, AffixTables.AffixLevel(@base, level));
        IReadOnlyList<MagicAffix> prefixes = [.. affixes.Where(a => a.IsPrefix)], suffixes = [.. affixes.Where(a => !a.IsPrefix)];
        var counts = AffixCounts(level);
        return [.. Enumerable.Range(0, count).Select(_ => Roll(recipe, @base, prefixes, suffixes, counts, random))];
    }

    private CraftedRoll Roll(CraftRecipe recipe, ItemInfo @base, IReadOnlyList<MagicAffix> prefixes, IReadOnlyList<MagicAffix> suffixes, IReadOnlyList<double> counts, Random random)
    {
        var at = random.NextDouble();
        var wanted = 1;
        while (wanted < counts.Count && (at -= counts[wanted - 1]) >= 0)
            wanted++;
        var chosen = new List<MagicAffix>();
        while (chosen.Count < wanted)
        {
            var prefix = random.Next(2) == 0;
            if (chosen.Count(a => a.IsPrefix == prefix) == 3)
                prefix = !prefix;
            if ((Pick(prefix ? prefixes : suffixes, chosen, random) ?? Pick(prefix ? suffixes : prefixes, chosen, random)) is not { } affix)
                break;
            chosen.Add(affix);
        }

        // (Each property at a value of its own.)
        var properties = recipe.Properties.Concat(chosen.SelectMany(a => a.Properties))
            .Select(p => p.Max > p.Min && random.Next(p.Min, p.Max + 1) is var value ? p with { Min = value, Max = value } : p);
        var stats = _data.StatsOf(properties).GroupBy(s => (s.Id, s.Layer)).Select(g => new Stat(g.Key.Id, g.Sum(s => s.Value), g.Key.Layer)).ToList();
        if (@base.MaxDefense > 0)
        {
            var more = stats.FirstOrDefault(s => s.Id == StatId.EnhancedDefense).Value;
            var flat = stats.FirstOrDefault(s => s.Id == StatId.Defense).Value;
            stats.RemoveAll(s => s.Id == StatId.Defense);
            stats.Add(new Stat(StatId.Defense, (@base.MinDefense + @base.MaxDefense) / 2 * (100 + more) / 100 + flat));
        }

        return new CraftedRoll(
            new Item { Class = @base.Id, Info = @base, Quality = ItemQuality.Crafted, IsIdentified = true, Location = ItemLocation.Inventory, Stats = new StatList(stats) },
            Math.Min(98, Math.Max(@base.RequiredLevel, chosen.Select(a => a.RequiredLevel).DefaultIfEmpty(0).Max() + 10 + 3 * chosen.Count)));
    }

    // One affix by its frequency, of no group chosen already; null when there is none left.
    private static MagicAffix? Pick(IReadOnlyList<MagicAffix> among, List<MagicAffix> chosen, Random random)
    {
        var total = 0;
        foreach (var affix in among)
            total += Open(affix) ? affix.Frequency : 0;
        if (total == 0)
            return null;
        var at = random.Next(total);
        foreach (var affix in among)
        {
            if (Open(affix) && (at -= affix.Frequency) < 0)
                return affix;
        }

        return null;

        bool Open(MagicAffix affix)
        {
            foreach (var c in chosen)
            {
                if (c.Group == affix.Group && c.IsPrefix == affix.IsPrefix)
                    return false;
            }

            return true;
        }
    }

    private bool TakesKind(CraftRecipe recipe, ItemInfo kind) =>
        kind.Code == recipe.Base || (recipe.AnyTier && kind.NormalCode == recipe.Base) || _data.IsItemType(kind.Type, recipe.Base);

    private IEnumerable<CraftRecipe> Load(ExcelTable t)
    {
        var runes = _data.Items.Where(i => i.Id is >= ItemId.ElRune and <= ItemId.ZodRune).ToDictionary(i => i.Code, i => i.Id);
        for (var row = 0; row < t.RowCount; row++)
        {
            var output = t.GetString(row, "output").Trim('"').Split(',');
            if (!t.GetBoolean(row, "enabled") || !output.Contains("usetype") || !output.Contains("crf"))
                continue;
            var inputs = Enumerable.Range(1, 7).Select(n => t.GetColumnIndex($"input {n}")).Where(c => c >= 0)
                .Select(c => t.GetString(row, c).Trim('"').Split(',')).Where(i => i[0].Length > 0).ToList();
            // (A magic base, a jewel, a rune and a gem: any other shape is no craft known here.)
            if (inputs.Count != 4 || inputs.Find(i => i.Contains("mag")) is not { } @base || !inputs.Exists(i => i[0] == JewelCode)
                || inputs.Select(i => runes.GetValueOrDefault(i[0])).FirstOrDefault(r => r != default) is not (not default(ItemId) and var rune)
                || inputs.Select(i => _data.FindItem(i[0])?.Id).FirstOrDefault(g => g is { } id && CubeRecipes.IsGem(id)) is not { } gem)
                continue;
            var description = t.GetString(row, "description");
            yield return new CraftRecipe(description[(description.LastIndexOf('>') + 1)..].Trim(), @base[0], @base.Contains("upg"), rune, gem,
            [
                .. Enumerable.Range(1, 5).Where(n => t.GetString(row, $"mod {n}").Length > 0).Select(n => new ItemProperty(
                    t.GetString(row, $"mod {n}"), t.GetString(row, $"mod {n} param"), t.GetInt32(row, $"mod {n} min"), t.GetInt32(row, $"mod {n} max"))),
            ]) { PlayerLevelPercent = t.GetInt32(row, "plvl"), ItemLevelPercent = t.GetInt32(row, "ilvl") };
        }
    }
}
