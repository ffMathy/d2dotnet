using D2Dotnet;
using D2Dotnet.Data;

namespace D2Dotnet.Automation.Tests.Golden;

/// <summary>
/// Stage 12 of the architecture's migration: <see cref="TreasureClassOdds.CountessChance"/> answers as the SampleBot's
/// <c>Runewords.CountessChance</c> did, kept here verbatim, for every rune at every difficulty of the installed game.
/// </summary>
public sealed class TreasureClassOddsGoldenTests
{
    // ---- The old code, verbatim (Runewords.CountessChance, bot.Data as data) ----

    private static double OldCountessChance(GameDatabase data, Dictionary<Difficulty, Dictionary<ItemId, double>> _countess, ItemId rune, Difficulty difficulty)
    {
        if (!_countess.TryGetValue(difficulty, out var chances))
        {
            var rows = data.GetRequiredTable("treasureclassex").Rows
                .ToDictionary(r => r["Treasure Class"], r => r, StringComparer.OrdinalIgnoreCase);
            var top = difficulty switch { Difficulty.Normal => "Countess Rune", Difficulty.Nightmare => "Countess Rune (N)", _ => "Countess Rune (H)" };
            chances = [];
            var found = rows.TryGetValue(top, out var countess);
            var picks = found && int.TryParse(countess["Picks"], out var p) ? p : 3;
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
                foreach (var (entry, weight) in Enumerable.Range(1, 10).Select(n => (countess[$"Item{n}"], int.TryParse(countess[$"Prob{n}"], out var w) ? w : 0))
                             .Where(e => e.Item1.Length > 0 && e.Item2 > 0))
                    Spread(entry, 1, 0);
            // A pick of each of the picks: the chance of at least one in a run.
            chances = chances.ToDictionary(c => c.Key, c => 1 - Math.Pow(1 - c.Value, picks));
            _countess[difficulty] = chances;
        }

        return chances.GetValueOrDefault(rune);
    }

    [GoldenFact]
    public void CountessChance_IsTheOldOne_ForEveryRuneAndDifficulty()
    {
        var data = GoldenGame.Install!.Data;
        var odds = new TreasureClassOdds(data);
        var old = new Dictionary<Difficulty, Dictionary<ItemId, double>>();
        foreach (var difficulty in new[] { Difficulty.Normal, Difficulty.Nightmare, Difficulty.Hell })
        {
            var anyChance = false;
            for (var rune = ItemId.ElRune; rune <= ItemId.ZodRune; rune++)
            {
                var expected = OldCountessChance(data, old, rune, difficulty);
                anyChance |= expected > 0;
                Assert.True(expected == odds.CountessChance(rune, difficulty), $"{rune} in {difficulty}: {expected} before, {odds.CountessChance(rune, difficulty)} now.");
            }

            Assert.True(anyChance, $"No rune has a chance in {difficulty}: the table was not read.");
        }
    }
}
