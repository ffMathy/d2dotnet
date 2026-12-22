using System.Collections.Concurrent;

namespace D2Dotnet.Data;

/// <summary>
/// The chances of treasureclassex.txt's drops: for a treasure class, the chance that one drop of it holds at least one of
/// each item, its picks each a weighed choice down the classes it names (moved from the SampleBot's
/// <c>Runewords.CountessChance</c>).
/// </summary>
public sealed class TreasureClassOdds(GameDatabase data)
{
    private readonly ConcurrentDictionary<string, IReadOnlyDictionary<ItemId, double>> _chances = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The Countess's rune treasure class at the difficulty: "Countess Rune", "Countess Rune (N)" or "Countess Rune (H)".</summary>
    public static string CountessRune(Difficulty difficulty) =>
        difficulty switch { Difficulty.Normal => "Countess Rune", Difficulty.Nightmare => "Countess Rune (N)", _ => "Countess Rune (H)" };

    /// <summary>
    /// The chance that one Countess run drops the rune, at the difficulty: them "Countess Rune" treasure class (three
    /// picks of "Runes 4", "Runes 8" or "Runes 12": up to Ral, Io or Ist), each "Runes n" a choice of its two runes or
    /// the class below, weighed as treasureclassex.txt has it. Most of them come from the bottom: in Nightmare an Io is
    /// one pick in about 40, an El one in 5.
    /// </summary>
    public double CountessChance(ItemId rune, Difficulty difficulty) =>
        Chances(CountessRune(difficulty)).GetValueOrDefault(rune);

    /// <summary>
    /// The chance that one drop of the treasure class holds at least one of each item (by its item code's row): each of
    /// its picks a weighed choice of its entries, an entry that is a treasure class itself a choice down it in turn (20
    /// deep at most). Empty for a class treasureclassex.txt does not have. (A class's <c>NoDrop</c> is not weighed in.)
    /// </summary>
    public IReadOnlyDictionary<ItemId, double> Chances(string treasureClass) =>
        _chances.GetOrAdd(treasureClass, Compute);

    private Dictionary<ItemId, double> Compute(string top)
    {
        var rows = data.GetRequiredTable("treasureclassex").Rows
            .ToDictionary(r => r["Treasure Class"], r => r, StringComparer.OrdinalIgnoreCase);
        var chances = new Dictionary<ItemId, double>();
        var found = rows.TryGetValue(top, out var topRow);
        var picks = found && int.TryParse(topRow["Picks"], out var p) ? p : 3;
        void Spread(string name, double chance, int depth)
        {
            if (depth > 20 || !rows.TryGetValue(name, out var row))
            {
                // An item code (r01...r33): a rune.
                if (data.Items.FirstOrDefault(i => i.Code == name) is { } item)
                    chances[item.Id] = chances.GetValueOrDefault(item.Id) + chance;
                return;
            }

            var entries = Enumerable.Range(1, 10).Select(n => (Item: row[$"Item{n}"], Weight: int.TryParse(row[$"Prob{n}"], out var w) ? w : 0))
                .Where(e => e.Item.Length > 0 && e.Weight > 0).ToList();
            var total = (double)entries.Sum(e => e.Weight);
            foreach (var (entry, weight) in entries)
                Spread(entry, chance * weight / total, depth + 1);
        }

        if (found)
            foreach (var (entry, weight) in Enumerable.Range(1, 10).Select(n => (topRow[$"Item{n}"], int.TryParse(topRow[$"Prob{n}"], out var w) ? w : 0))
                         .Where(e => e.Item1.Length > 0 && e.Item2 > 0))
                Spread(entry, 1, 0);
        // A pick of each of the picks: the chance of at least one in a run.
        return chances.ToDictionary(c => c.Key, c => 1 - Math.Pow(1 - c.Value, picks));
    }
}
