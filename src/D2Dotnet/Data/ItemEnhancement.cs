using System.Collections.Immutable;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// What an item's magic does to its own defense, damage and durability. The game folds "+35% Enhanced Damage" and "+9 to
/// Maximum Damage" into those numbers and lists no stat for them, so they are worked out again from the base's numbers and
/// the raised ones, with what its runeword, unique, set or sockets are known to give.
/// </summary>
internal static class ItemEnhancement
{
    private const int MostPercent = 600;

    // The weapon's three damages: in one hand, in two, thrown.
    private static readonly ImmutableArray<(StatId Least, StatId Most)> Damages =
    [
        (StatId.MinDamage, StatId.MaxDamage), (StatId.TwoHandedMinDamage, StatId.TwoHandedMaxDamage), (StatId.ThrowMinDamage, StatId.ThrowMaxDamage),
    ];

    /// <summary>True for a stat that is (part of) the item's damage.</summary>
    public static bool IsDamage(StatId stat) => Damages.Any(d => d.Least == stat || d.Most == stat);

    /// <summary>The lines of what is folded away.</summary>
    /// <param name="item">The item.</param>
    /// <param name="least">The least what it is known to have gives, by stat (see <see cref="PropertyStats"/>).</param>
    /// <param name="most">The most it gives; both empty when nothing is known of where its stats come from.</param>
    /// <param name="level">The level of who carries it: its per-level defense and damage are folded in as well.</param>
    /// <param name="words">The game's words.</param>
    public static IReadOnlyList<string> Lines(Item item, IReadOnlyDictionary<StatId, int> least, IReadOnlyDictionary<StatId, int> most, int? level, StatDescriber words)
    {
        (int Least, int Most) Known(StatId stat) => (least.GetValueOrDefault(stat), most.GetValueOrDefault(stat));
        return
        [
            .. Damage(item, Known(StatId.EnhancedDamage), (Known(StatId.MinDamage), Known(StatId.MaxDamage)), ByLevel(item, StatId.MaxDamagePerLevel, level), words),
            .. Defense(item, Known(StatId.EnhancedDefense), Known(StatId.Defense), words, ByLevel(item, StatId.DefensePerLevel, level)),
            .. Durability(item, Known(StatId.MaxDurabilityPercent), words),
        ];
    }

    /// <summary>What a per-level stat of the item is worth at <paramref name="level"/> (it is stored in eighths of a point).</summary>
    public static int ByLevel(Item item, StatId stat, int? level) =>
        (int)((long)(item.RawStats.GetValue(stat) ?? (item.Stats.GetValue(stat) ?? 0) * 8) * (level ?? 0) >> 3);

    private static IEnumerable<string> Defense(Item item, (int Least, int Most) percent, (int Least, int Most) flat, StatDescriber words, int byLevel)
    {
        if (item.BaseStats.GetValue(StatId.Defense) is not (> 0 and var @base) || item.Stats.GetValue(StatId.Defense) is not { } raised || raised - byLevel == @base)
            yield break;
        var rest = raised - byLevel;
        // (What is known of it decides; a base can be better than plain by itself, so any percent after that.)
        List<(int Percent, int Flat)> Ways(int from, int to) =>
            [.. Enumerable.Range(flat.Least, flat.Most - flat.Least + 1).SelectMany(f => Enumerable.Range(from, to - from + 1).Where(p => @base + @base * p / 100 + f == rest).Select(p => (p, f)))];
        var ways = Ways(percent.Least, percent.Most);
        if (ways.Count == 0)
            ways = Ways(0, MostPercent);
        if (ways.Count == 0)
        {
            yield return words.Text("ModStr1i", "%+d Defense", rest - @base);
            yield break;
        }

        if (ways.Max(w => w.Percent) is > 0 and var highest)
            yield return words.Text("Modstr2v", "%+d%% Enhanced Defense", Range(ways.Min(w => w.Percent), highest));
        if (ways.Max(w => w.Flat) is > 0 and var greatest)
            yield return words.Text("ModStr1i", "%+d Defense", Range(ways.Min(w => w.Flat), greatest));
    }

    private static IEnumerable<string> Durability(Item item, (int Least, int Most) percent, StatDescriber words)
    {
        if (item.BaseStats.GetValue(StatId.MaxDurability) is not (> 0 and var @base) || item.Stats.GetValue(StatId.MaxDurability) is not { } raised || raised == @base)
            yield break;
        var percents = Enumerable.Range(0, MostPercent).Where(p => @base + @base * p / 100 == raised).ToList();
        if (percents.Where(p => p >= percent.Least && p <= percent.Most).ToList() is { Count: > 0 } known)
            percents = known;
        yield return percents.Count > 0 ? words.Text("ModStr2i", "Increase Maximum Durability %d%%", Range(percents[0], percents[^1])) : $"{raised - @base:+0;-0} to Maximum Durability";
    }

    private static IEnumerable<string> Damage(Item item, (int Least, int Most) percent, ((int Least, int Most) Least, (int Least, int Most) Most) flat, int byLevel, StatDescriber words)
    {
        int Base(StatId stat) => item.BaseStats.GetValue(stat) ?? 0;
        int Raised(StatId stat) => item.Stats.GetValue(stat) ?? 0;
        var own = Damages.Where(d => Base(d.Most) > 0).ToList();
        if (own.Count == 0 || own.TrueForAll(d => Raised(d.Least) == Base(d.Least) && Raised(d.Most) - byLevel == Base(d.Most)))
            yield break;

        var ways = new List<(int Percent, int Least, int Most)>();
        for (var p = 0; p < MostPercent; p++)
        {
            var flats = own.Select(d => (Least: Raised(d.Least) - Base(d.Least) * (100 + p) / 100, Most: Raised(d.Most) - byLevel - Base(d.Most) * (100 + p) / 100)).Distinct().ToList();
            if (flats is [{ Least: >= 0, Most: >= 0 } rest])
                ways.Add((p, rest.Least, rest.Most));
        }

        // What its runeword, unique, set or sockets are known to give decides; else a flat bonus seen alone, as one is on the
        // damage its base does not have (it is put on all three); else that there is none.
        static bool Within(int value, (int Least, int Most) known) => value >= known.Least && value <= known.Most;
        var others = Damages.Except(own).ToList();
        var alone = others.Count == 0 ? (0, 0) : (others.Max(o => Raised(o.Least)), others.Max(o => Raised(o.Most)));
        var sure = ways.Where(w => Within(w.Percent, percent) && Within(w.Least, flat.Least) && Within(w.Most, flat.Most)).ToList();
        if (sure.Count == 0)
            sure = ways.Where(w => (w.Least, w.Most) == alone).ToList();
        if (sure.Count == 0)
            sure = ways;
        if (sure.Select(w => (w.Least, w.Most)).Distinct().Count() != 1)
        {
            yield return $"{words.Text("improved damage", "Improved Damage")} (from {Base(own[0].Least)} to {Base(own[0].Most)})";
            yield break;
        }

        if (sure[^1].Percent > 0 && (sure[0].Percent > 0 || (sure[0].Least, sure[0].Most) == (0, 0)))
            yield return words.Text("strModEnhancedDamage", "%+d%% Enhanced Damage", Range(Math.Max(1, sure[0].Percent), sure[^1].Percent));
        foreach (var line in words.Lines([new Stat(StatId.MinDamage, sure[0].Least), new Stat(StatId.MaxDamage, sure[0].Most)]))
            yield return line;
    }

    // One number, or the two it is between when the rounding hides which ("+34-37% Enhanced Damage").
    private static object Range(int least, int most) => least == most ? least : $"+{least}-{most}";
}
