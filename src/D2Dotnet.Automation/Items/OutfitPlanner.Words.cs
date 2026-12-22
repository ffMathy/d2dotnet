using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What sets two outfits apart, in a player's words.
public sealed partial class OutfitPlanner
{
    // The differences told, the greatest first.
    private const int MostTold = 4;

    /// <summary>The second against the first: "the Spirit Broad Sword with the Tower Shield beats the Leaf Short Staff: faster casts, +13 to all resistances".</summary>
    internal string Difference(Outfit before, Outfit after)
    {
        var on = after.Pieces.Where(p => !before.Holds(p.Id)).ToList();
        var off = before.Pieces.Where(p => !after.Holds(p.Id)).ToList();
        if (on.Count == 0)
            return "";
        var told = Told(before, after);
        return $"{Names(on)} {(off.Count == 0 ? on.Count > 1 ? "fill empty places" : "fills an empty place" : $"{(on.Count > 1 && !BothHands(on) ? "beat" : "beats")} {Names(off)}")}"
               + (told.Count == 0 ? "" : $": {string.Join(", ", told)}");
    }

    /// <summary>An item as a player names it: a runeword's name before its base, a unique or set item's own.</summary>
    internal string NameOf(Item item)
    {
        var kind = item.Info?.Name ?? item.Class.ToString();
        if (_data.RunewordCatalog.MadeIn(item) is { } made)
            return $"{made.Name} {kind}";
        var own = !item.IsIdentified ? null : item.Quality switch
        {
            ItemQuality.Unique => _data.UniqueItems.Find(item.FileIndex)?.Name,
            ItemQuality.Set => _data.SetItems.Find(item.FileIndex)?.Name,
            _ => null,
        };
        return own is { Length: > 0 } ? own : kind;
    }

    private bool BothHands(List<Item> items) => items.Count == 2 && items.TrueForAll(i => _gear.SlotOf(i) is GearSlot.Weapon or GearSlot.Shield);

    private string Names(List<Item> items) => BothHands(items)
        ? $"the {NameOf(items[0])} with the {NameOf(items[1])}"
        : string.Join(" and ", items.Select(i => $"the {NameOf(i)}"));

    private List<string> Told(Outfit before, Outfit after)
    {
        var (was, now) = (Sum(before), Sum(after));
        var told = new List<(double Weight, string Words)>();
        void Say(int change, int least, double weight, string words)
        {
            if (Math.Abs(change) >= least)
                told.Add((Math.Abs(change) * weight, $"{change:+0;-0} {words}"));
        }

        var player = _player();
        foreach (var (rate, words, weight, had, has) in new[]
        {
            (RateKind.Cast, "casts", 60, was.Totals.Cast, now.Totals.Cast), (RateKind.HitRecovery, "recovery from hits", 10, was.Totals.HitRecovery, now.Totals.HitRecovery),
        })
        {
            var frames = Breakpoints.Frames(rate, player.Class, had) - Breakpoints.Frames(rate, player.Class, has);
            if (frames != 0)
                told.Add((Math.Abs(frames) * weight, $"{(frames > 0 ? "faster" : "slower")} {words}"));
        }

        Say(now.Skills - was.Skills, 1, 40, "to all their skills");
        Say(now.Life - was.Life, 5, 1, "life");
        Say(now.Mana - was.Mana, 5, 0.8, "mana");
        int[] resistances = [Shown(now.Totals.Fire) - Shown(was.Totals.Fire), Shown(now.Totals.Cold) - Shown(was.Totals.Cold),
            Shown(now.Totals.Lightning) - Shown(was.Totals.Lightning), Shown(now.Totals.Poison) - Shown(was.Totals.Poison)];
        if (resistances.Distinct().Count() == 1)
            Say(resistances[0], 1, 4, "to all resistances");
        else
        {
            // (What all four gain at least, then those that gain clearly more: some are near their cap.)
            var all = resistances.Min() >= 5 ? resistances.Min() : 0;
            Say(all, 5, 4, "or more to all resistances");
            foreach (var (change, name) in resistances.Zip(["fire", "cold", "lightning", "poison"]).Where(r => r.First < 0 || r.First >= all + 15 || all == 0))
                Say(change, 5, 1.2, $"{name} resistance");
        }

        // (What is better first, then what it costs.)
        return [.. told.OrderByDescending(t => t.Weight).Take(MostTold).OrderBy(t => t.Words.StartsWith('-') || t.Words.StartsWith("slower", StringComparison.Ordinal)).Select(t => t.Words)];

        int Shown(int total) => GearValue.ShownResist(total, 0, _gear.Difficulty);
    }

    private (GearTotals Totals, int Skills, int Life, int Mana) Sum(Outfit outfit)
    {
        List<Item> items = [.. outfit.Pieces];
        if (_gear.SetBonus(items) is { } bonus)
            items.Add(bonus);
        int Of(StatId stat) => items.Sum(i => i.GetStat(stat) ?? 0);
        return (items.Aggregate(default(GearTotals), (all, i) => all + GearTotals.Of(i)), Of(StatId.AllSkills), Of(StatId.MaxLife), Of(StatId.MaxMana));
    }
}
