using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Data;

/// <summary>
/// What a vendor asks for one of their goods, worked out as the game does from its tables: the item's <c>cost</c> (for armour
/// by its defence of the most it can have), what its quality and affixes add (magicprefix and magicsuffix's
/// <c>multiply</c> and <c>add</c>, each bonus stat's in itemstatcost.txt, a skill's in skills.txt), the vendor's
/// <c>sell mult</c> and the quest rewards that lower it (npc.txt), the stack, and their reduced prices.
/// </summary>
/// <remarks>
/// The game shows the price of plain goods (potions, scrolls, keys) in the shop's own text, but draws a weapon's or
/// armour's where no text of its interface holds it: a second spent hovering each, and nothing read, 19 December 2026.
/// The calculation is D2Common's <c>ITEMS_CalculateTransactionCost</c> for a sale of the vendor's, as D2MOO
/// (github.com/ThePhrozenKeep/D2MOO, source/D2Common/src/Items/Items.cpp) reconstructs it; the Phrozen Keep's guides to
/// ItemStatCost.txt and NPC.txt give the same columns. Checked against the shop's own text: Fara asks 67 for a Light Healing
/// Potion (cost 75) and 135 for a Light Mana Potion (150) once Radament's reward is had (questsellmult 922).
/// </remarks>
public sealed class ShopPrices
{
    private readonly GameDatabase _data;
    private readonly Lazy<IReadOnlyDictionary<string, Vendor>> _vendors;
    private readonly Lazy<IReadOnlyDictionary<StatId, StatCost>> _stats;
    private readonly Lazy<IReadOnlyDictionary<int, (int Multiply, int Add)>> _skills;
    private readonly Lazy<IReadOnlyList<(int Multiply, int Add)>> _prefixes;
    private readonly Lazy<IReadOnlyList<(int Multiply, int Add)>> _suffixes;

    /// <summary>The prices of <paramref name="data"/>'s tables.</summary>
    public ShopPrices(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _vendors = new(LoadVendors);
        _stats = new(LoadStats);
        _skills = new(LoadSkills);
        _prefixes = new(() => LoadAffixes("magicprefix"));
        _suffixes = new(() => LoadAffixes("magicsuffix"));
    }

    /// <summary>
    /// The gold <paramref name="vendor"/> asks for <paramref name="item"/>; null when the tables do not say (no row of the
    /// vendor's in npc.txt, an item of no known base).
    /// </summary>
    /// <param name="item">One of the open shop's goods.</param>
    /// <param name="vendor">The vendor selling it.</param>
    /// <param name="quests">Their quests' state: a reward had lowers some vendors' prices.</param>
    /// <param name="reducedPricesPercent">Their own "reduces all vendor prices" (StatId.ReducePrices).</param>
    public int? Price(Item item, MonsterId vendor, IReadOnlyDictionary<QuestId, QuestStatus> quests, int reducedPricesPercent = 0)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(quests);
        if (item.Info is not { } info || _data.Monsters.Find(vendor)?.Code is not { Length: > 0 } code
            || !_vendors.Value.TryGetValue(code, out var seller))
            return null;

        var quantity = Math.Max(1, item.Stats.GetValue(StatId.Quantity) ?? 1);
        var type = info.Type;
        var ammunition = type.Length > 0 && (_data.IsItemType(type, "bowq") || _data.IsItemType(type, "xboq"));
        long cost = info.Cost;
        var divisor = 1;
        if (ammunition)
            cost = (long)quantity * info.Cost / 1024;
        else if (info.MaxStack > 0)
            divisor = Math.Clamp((item.Stats.GetValue(StatId.ExtraStack) ?? 0) + info.MaxStack, 1, 511);

        if (type.Length > 0 && _data.IsItemType(type, "armo") && info.MaxDefense > 0)
            cost = (long)(item.BaseStats.GetValue(StatId.Defense) ?? item.Stats.GetValue(StatId.Defense) ?? info.MaxDefense) * cost / info.MaxDefense;

        var magical = item.Quality is >= ItemQuality.Magic and <= ItemQuality.Crafted;
        if (!magical)
            cost += ItemSkills(item, cost) / divisor;

        long more = 0;
        switch (item.Quality)
        {
            case ItemQuality.Magic:
                more += Affix(_prefixes.Value, _data.ItemNames.MagicPrefixRow(item), cost) + Affix(_suffixes.Value, _data.ItemNames.MagicSuffixRow(item), cost);
                cost += BonusStats(item, cost) / divisor;
                break;
            case ItemQuality.Superior:
                cost += BonusStats(item, cost) / divisor;
                break;
            case ItemQuality.LowQuality:
                more = cost / -2;
                break;
        }

        cost += more / divisor;
        if (magical)
            cost += ItemSkills(item, cost) / divisor;

        cost = Scale(cost, seller.SellMultiply);
        foreach (var (flag, multiply) in seller.QuestSellMultiplies)
        {
            if (IsRewarded(flag, quests))
                cost = Scale(cost, multiply);
        }

        if (!ammunition)
            cost *= quantity;
        cost -= cost * Math.Min(99, Math.Max(0, reducedPricesPercent)) / 100;
        return (int)Math.Clamp(cost, 1, int.MaxValue);
    }

    /// <summary>
    /// What <paramref name="vendor"/> asks against the item table's cost: 1 for most, 2 in Harrogath until its siege is lifted,
    /// a tenth less where a quest's reward lowered it; null for a vendor npc.txt has no row of.
    /// </summary>
    /// <param name="vendor">The vendor.</param>
    /// <param name="quests">Their quests' state.</param>
    public double? Asks(MonsterId vendor, IReadOnlyDictionary<QuestId, QuestStatus> quests)
    {
        ArgumentNullException.ThrowIfNull(quests);
        if (_data.Monsters.Find(vendor)?.Code is not { Length: > 0 } code || !_vendors.Value.TryGetValue(code, out var seller))
            return null;
        return seller.QuestSellMultiplies.Where(q => IsRewarded(q.Flag, quests)).Aggregate(seller.SellMultiply / 1024.0, (asks, q) => asks * q.Multiply / 1024);
    }

    private static bool IsRewarded(int flag, IReadOnlyDictionary<QuestId, QuestStatus> quests) =>
        QuestOfFlag(flag) is { } quest && quests.TryGetValue(quest, out var status) && (status & (QuestStatus.RewardGranted | QuestStatus.RewardPending)) != 0;

    // A price times a multiplier over 1024, as the game takes it: a big one divided first, so it does not overflow.
    private static long Scale(long cost, int multiply) => cost > 65535 && multiply != 0 ? multiply * (cost / 1024) : cost * multiply / 1024;

    // The quest of npc.txt's questflag: the game's quest record numbers its words, the act's introduction first in each act,
    // as the quest buffer is read (GameReader.QuestBytes: the word at byte (flag - 1) * 2 after the first).
    private static QuestId? QuestOfFlag(int flag)
    {
        foreach (var (quest, start) in GameReader.QuestBytes)
        {
            if (start == (flag - 1) * 2)
                return quest;
        }

        return null;
    }

    // A magic affix's add and multiply on the cost (its row found by the item's names, which match its stats).
    private static long Affix(IReadOnlyList<(int Multiply, int Add)> table, int? row, long cost) =>
        row is { } r && r >= 0 && r < table.Count ? table[r].Add + Scale(cost, table[r].Multiply) : 0;

    // What the item's stats beyond its base add: each bonus by its row of itemstatcost.txt (shifted by ValShift where the
    // game keeps it finer), a skill's by skills.txt's cost mult and add (a quarter for the buyer's side only).
    private long BonusStats(Item item, long cost)
    {
        long more = 0;
        foreach (var stat in item.Stats)
        {
            if (!_stats.Value.TryGetValue(stat.Id, out var row))
                continue;
            var raw = item.RawStats.TryGet(stat.Id, stat.Layer, out var fine) ? fine.Value : stat.Value;
            var bonus = raw - (item.BaseStats.GetValue(stat.Id, stat.Layer) ?? 0);
            if (bonus == 0)
                continue;
            if (row.ValShift > 0 && item.RawStats.Contains(stat.Id, stat.Layer))
                bonus >>= row.ValShift;
            switch (row.Encode)
            {
                case 1:
                    if (_skills.Value.TryGetValue(stat.Layer, out var skill))
                        more += skill.Add + Scale(bonus * cost, skill.Multiply);
                    break;
                case 2 or 3:
                    if (_skills.Value.TryGetValue(stat.Layer >> 6, out var charged))
                        more += charged.Add + Scale((stat.Layer & 0x3F) * cost, charged.Multiply);
                    break;
                case 4:
                    break;
                default:
                    more += row.Add + Scale(bonus * cost, row.Multiply);
                    break;
            }
        }

        return more;
    }

    // A +skill to one skill (item_singleskill), unless the item's type takes its staff mods otherwise.
    private long ItemSkills(Item item, long cost)
    {
        long more = 0;
        foreach (var stat in item.Stats)
        {
            if (stat.Id == StatId.SingleSkill && _skills.Value.TryGetValue(stat.Layer, out var skill))
                more += (2L * stat.Value - 1) * (skill.Add + Scale(cost, skill.Multiply));
        }

        return more;
    }

    private IReadOnlyDictionary<string, Vendor> LoadVendors()
    {
        if (_data.GetTable("npc") is not { } t || !t.HasColumn("sell mult"))
            return new Dictionary<string, Vendor>();
        var vendors = new Dictionary<string, Vendor>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < t.RowCount; row++)
        {
            var name = t.GetString(row, "npc");
            if (name.Length == 0)
                continue;
            var quests = new List<(int, int)>();
            foreach (var letter in new[] { "A", "B", "C" })
            {
                if (t.HasColumn($"questflag {letter}") && t.GetInt32(row, $"questflag {letter}") is > 0 and var flag)
                    quests.Add((flag, t.GetInt32(row, $"questsellmult {letter}")));
            }

            vendors.TryAdd(name, new Vendor(t.GetInt32(row, "sell mult"), quests));
        }

        return vendors;
    }

    private IReadOnlyDictionary<StatId, StatCost> LoadStats()
    {
        if (_data.GetTable("itemstatcost") is not { } t)
            return new Dictionary<StatId, StatCost>();
        var id = t.FindColumn("*ID", "ID");
        var stats = new Dictionary<StatId, StatCost>();
        var counted = 0;
        for (var row = 0; row < t.RowCount; row++)
        {
            if (t.GetString(row, "Stat") is not { Length: > 0 } name || name == "Expansion")
                continue;
            var stat = (StatId)(id >= 0 ? t.GetInt32(row, id) : counted);
            counted++;
            stats.TryAdd(stat, new StatCost(Number(t, row, "Multiply"), Number(t, row, "Add"), Number(t, row, "ValShift"), Number(t, row, "Encode")));
        }

        return stats;
    }

    private IReadOnlyDictionary<int, (int, int)> LoadSkills()
    {
        if (_data.GetTable("skills") is not { } t || !t.HasColumn("cost mult"))
            return new Dictionary<int, (int, int)>();
        var id = t.FindColumn("*Id", "Id");
        var skills = new Dictionary<int, (int, int)>();
        var counted = 0;
        for (var row = 0; row < t.RowCount; row++)
        {
            if (t.GetString(row, 0) is not { Length: > 0 } name || name == "Expansion")
                continue;
            skills.TryAdd(id >= 0 ? t.GetInt32(row, id) : counted, (Number(t, row, "cost mult"), Number(t, row, "cost add")));
            counted++;
        }

        return skills;
    }

    private IReadOnlyList<(int, int)> LoadAffixes(string name)
    {
        if (_data.GetTable(name) is not { } t)
            return [];
        return [.. Enumerable.Range(0, t.RowCount).Where(row => t.GetString(row, 0) != "Expansion")
            .Select(row => (Number(t, row, "multiply"), Number(t, row, "add")))];
    }

    private static int Number(ExcelTable t, int row, string column) => t.HasColumn(column) ? t.GetInt32(row, column) : 0;

    private sealed record Vendor(int SellMultiply, IReadOnlyList<(int Flag, int Multiply)> QuestSellMultiplies);

    private sealed record StatCost(int Multiply, int Add, int ValShift, int Encode);
}
