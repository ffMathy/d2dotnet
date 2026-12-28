using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>A runeword the Horadric Cube completes the runes of: the plan as if made, and the upgrades to make, in their order.</summary>
/// <param name="Plan">The runeword, the base kind it would go in and what it would add.</param>
/// <param name="Steps">The upgrades that make the runes still lacking.</param>
public sealed record CubedRunewordPlan(RunewordPlan Plan, IReadOnlyList<CubeUpgrade> Steps);

// The runes lacking that the Horadric Cube makes out of the others owned.
public sealed partial class RunewordPlanner
{
    /// <summary>
    /// The best runeword whose lacking runes the cube makes of the others owned: one that adds clearly more
    /// (<paramref name="minGain"/>) than what is worn, and more than the runewords their runes make already for the same wearer. Null
    /// when there is none.
    /// </summary>
    public CubedRunewordPlan? CubeTarget(double minGain)
    {
        var (owned, worn) = Look();
        var kept = KeptRunes();
        var stock = WithGems(owned);
        var level = KindsLevel(worn);
        var wanted = Wanted();
        CubedRunewordPlan? best = null;
        foreach (var runeword in _data.Runewords.Where(r => r.Enabled && r.Runes.Count > 0))
        {
            if (CubeRecipes.StepsTo(runeword.Runes, stock, kept) is not { Count: > 0 } steps || InBestKind(runeword, owned, worn, level) is not { } plan)
                continue;
            var beside = wanted.Where(w => w.ForMercenary == plan.ForMercenary).Select(w => w.Gain).DefaultIfEmpty(0).Max();
            if (plan.Gain >= minGain && plan.Gain > Math.Max(beside, best?.Plan.Gain ?? 0) && (plan.ForMercenary || !WaitsReady(plan, worn, minGain)))
                best = new CubedRunewordPlan(plan, steps);
        }

        return best;
    }

    // The gems owned as of the last look, which the upgrades from Thul up take one of.
    private Dictionary<ItemId, int> _gems = [];

    private Dictionary<ItemId, int> WithGems(Dictionary<ItemId, int> runes)
    {
        var stock = new Dictionary<ItemId, int>(runes);
        foreach (var gem in _gems)
            stock[gem.Key] = gem.Value;
        return stock;
    }

    // The runes of the runewords already within reach, the best for the character and the best for the mercenary: not cubed away for another.
    private Func<ItemId, int> KeptRunes()
    {
        var wanted = Wanted();
        var kept = wanted.Where(p => !p.ForMercenary).Take(1).Concat(wanted.Where(p => p.ForMercenary).Take(1)).DistinctBy(p => p.Runeword.Key)
            .SelectMany(p => p.Runeword.Runes).GroupBy(r => r).ToDictionary(g => g.Key, g => g.Count());
        return rune => kept.GetValueOrDefault(rune);
    }

    // The runes the runeword lacks that the cube does not make: the highest left to the cube first, as they are the longest to find.
    private List<ItemId> ToFarm(RunewordInfo runeword, Dictionary<ItemId, int> owned, Func<ItemId, int> kept)
    {
        var had = WithGems(WithAll(runeword, owned));
        var farmed = new List<ItemId>();
        foreach (var rune in runeword.Runes.GroupBy(r => r).SelectMany(g => Enumerable.Repeat(g.Key, Math.Max(0, g.Count() - owned.GetValueOrDefault(g.Key)))).OrderDescending())
        {
            had[rune]--;
            if (CubeRecipes.StepsTo(runeword.Runes, had, kept) is not null)
                continue;
            had[rune]++;
            farmed.Add(rune);
        }

        return farmed;
    }

    // The runes owned, and those the runeword lacks.
    private static Dictionary<ItemId, int> WithAll(RunewordInfo runeword, Dictionary<ItemId, int> owned)
    {
        var all = new Dictionary<ItemId, int>(owned);
        foreach (var rune in runeword.Runes.GroupBy(r => r))
            all[rune.Key] = Math.Max(all.GetValueOrDefault(rune.Key), rune.Count());
        return all;
    }

    // The runeword in its best base kind, had the character all its runes.
    private RunewordPlan? InBestKind(RunewordInfo runeword, Dictionary<ItemId, int> owned, Worn worn, int level)
    {
        var withThem = WithAll(runeword, owned);
        // (Weighed alone in each base first; against the others their runes make only in the bases it does best in, the best first, until one is its own. Every runeword
        // was weighed in every base for each of them: 0.4 to 0.9 s of standing still at each choice of what to do next with other runes in the bag, 3.5 s at the start;
        // run4347 13:24:12 and run4348 13:34:31, 28 December 2026.)
        IReadOnlyList<RunewordInfo>? makeable = null;
        return _data.Items.Where(i => i.Type.Length > 0 && i.MaxSockets >= runeword.Runes.Count && i.RequiredLevel <= level && !i.IsQuest)
            .Select(i => Planned(i, runeword.Runes.Count))
            .Where(b => Fits(runeword, b) && IsOfUse(b, worn)).Select(b => BestFor(b, withThem, worn, [runeword])).OfType<RunewordPlan>().OrderByDescending(p => p.Gain)
            .Select(p => BestFor(p.Base, withThem, worn, makeable ??= Makeable(withThem))).FirstOrDefault(p => p?.Runeword == runeword);
    }
}
