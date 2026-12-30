using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

/// <summary>What a charm is, and which is worth carrying: asked by the sale and by the wish list.</summary>
internal static class CharmRules
{
    // The least score (life, resistances, skills...) of a charm worth its cells.
    private const double WorthCarrying = 5;

    /// <summary>
    /// The block of the bag the charms always leave free for everything else (the user's rule: "at least 4X4 available
    /// charm-wise for other things"; a bag full of grand and large charms left no room for loot, keys and tomes).
    /// </summary>
    public const int FreeWidth = 4, FreeHeight = 4;

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public static bool IsCharm(GameDatabase data, Item item) => item.TypeCode is { } type && data.IsItemType(type, "char");

    /// <summary>True for a charm worth carrying for the class (on its own, whatever else the character carries).</summary>
    public static bool IsGood(GameDatabase data, GearEvaluator gear, Item item, CharacterClass characterClass) =>
        IsCharm(data, item) && gear.Score(item, characterClass) >= WorthCarrying;

    /// <summary>
    /// True for a charm worth carrying that is among those the character keeps: the best of the identified good charms the character carries
    /// with <paramref name="item"/> among them, wherever it is now (<see cref="Best"/>). A weaker one is sold, or left.
    /// </summary>
    /// <param name="data">The items' types.</param>
    /// <param name="gear">What an item is worth to them.</param>
    /// <param name="item">The charm.</param>
    /// <param name="items">What the character wears and carries.</param>
    /// <param name="player">Them.</param>
    public static bool IsKept(GameDatabase data, GearEvaluator gear, Item item, IEnumerable<Item> items, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(player);
        var all = items as IReadOnlyList<Item> ?? items.ToList();
        if (IsCharm(data, item) && gear.CharmsHoldingUp?.Invoke(player, all).Any(c => c.Id == item.Id) == true)
            return true;
        if (!IsGood(data, gear, item, player.Class))
            return false;
        return Best(gear, player, all, [.. all.Where(i => i.Id != item.Id && i.Location == ItemLocation.Inventory && i.IsIdentified && IsGood(data, gear, i, player.Class)), item])
            .Any(c => c.Id == item.Id);
    }

    /// <summary>
    /// The charms of <paramref name="charms"/> best carried together, over what the character wears, as many as leave a <see cref="FreeWidth"/> by
    /// <see cref="FreeHeight"/> block of the bag free: those carried now, but for what others do better by <see cref="WorthCarrying"/>. Those an outfit stands on come first
    /// (<see cref="GearEvaluator.CharmsHoldingUp"/>).
    /// </summary>
    /// <param name="gear">What an item is worth to them.</param>
    /// <param name="player">Them.</param>
    /// <param name="items">What the character owns: what is worn counts.</param>
    /// <param name="charms">The charms to choose from.</param>
    // (Together, not each by its own score: a Sorceress in Hell carried 29 fire resistance in a Grand Charm with fire 30 over its cap, and 58 defence in two charms, a tenth
    // of what they wore, each scored as though it were all; charms for 95 life lay in the stash, and the Ancients of Hell killed them; run4268 18:03:45, 27 December 2026.)
    public static IReadOnlyList<Item> Best(GearEvaluator gear, MainPlayer player, IReadOnlyList<Item> items, IReadOnlyList<Item> charms)
    {
        var needs = gear.Needs(player);
        var worn = items.Where(i => i.Location == ItemLocation.Equipped && !WeaponSkills.IsOnSwap(i)).Aggregate(default(GearTotals), (all, i) => all + GearTotals.Of(i));
        var held = (gear.CharmsHoldingUp?.Invoke(player, items) ?? []).Select(c => c.Id).ToHashSet();
        var all = charms.Concat(items.Where(i => held.Contains(i.Id))).DistinctBy(c => c.Id).Select(c => new Weighed(c, GearValue.WithoutTotals(c, needs) + gear.Extra(c, needs), GearTotals.Of(c), Math.Max(1, ItemGrid.SizeOf(c).Height))).ToList();
        double Worth(IEnumerable<Weighed> set)
        {
            var (own, totals) = (0.0, worn);
            foreach (var charm in set)
                (own, totals) = (own + charm.Own, totals + charm.Totals);
            return own + GearValue.Whole(totals, needs);
        }

        // (Too many: the one that gives least for its cells goes, one after the other.)
        var chosen = all.Where(c => c.Item.Location == ItemLocation.Inventory || Held(c)).ToList();
        while (!LeavesFree(chosen.Select(c => c.Item)) && chosen.Exists(c => !Held(c)))
        {
            var whole = Worth(chosen);
            chosen.Remove(chosen.Where(c => !Held(c)).MinBy(c => (whole - Worth(chosen.Where(o => o != c))) / c.Cells)!);
        }

        // (One or two out for the best that then fit, or none out, while that is worth it. Each round is worth more than the last, so it ends.)
        while (true)
        {
            var before = Worth(chosen);
            var (best, gain) = ((List<Weighed>?)null, WorthCarrying);
            for (var a = -1; a < chosen.Count; a++)
            {
                for (var b = a; b < (a < 0 ? 0 : chosen.Count); b++)
                {
                    var (first, second) = (a, b);
                    if (a >= 0 && (Held(chosen[a]) || Held(chosen[b])))
                        continue;
                    var with = Filled([.. chosen.Where((_, n) => n != first && n != second)]);
                    if (Worth(with) - before is var more && more >= gain && with.Exists(c => !chosen.Contains(c)))
                        (best, gain) = (with, more);
                }
            }

            if (best is null)
                return [.. chosen.Select(c => c.Item)];
            chosen = best;
        }

        bool Held(Weighed charm) => held.Contains(charm.Item.Id);

        // What fits beside them added, the most for its cells first.
        List<Weighed> Filled(List<Weighed> set)
        {
            while (true)
            {
                var now = Worth(set);
                var next = all.Where(c => !set.Contains(c)).Select(c => (Charm: c, More: Worth(set.Append(c)) - now)).Where(c => c.More >= WorthCarrying)
                    .OrderByDescending(c => c.More / c.Charm.Cells).Select(c => c.Charm).FirstOrDefault(c => LeavesFree(set.Append(c).Select(s => s.Item)));
                if (next is null)
                    return set;
                set.Add(next);
            }
        }
    }

    private sealed record Weighed(Item Item, double Own, GearTotals Totals, int Cells)
    {
        public bool Equals(Weighed? other) => ReferenceEquals(this, other);

        public override int GetHashCode() => (int)Item.Id.Value;
    }

    /// <summary>
    /// True when <paramref name="charms"/>, laid out alone in the bag (tallest first, column by column), leave a
    /// <see cref="FreeWidth"/> by <see cref="FreeHeight"/> block free. (Charms are one cell wide: the tallest first fills
    /// the columns as tightly as they go, and the free ones are left together on the right.)
    /// </summary>
    public static bool LeavesFree(IEnumerable<Item> charms)
    {
        ArgumentNullException.ThrowIfNull(charms);
        var grid = new ItemGrid(ItemGrid.InventoryColumns, ItemGrid.InventoryRows, []);
        foreach (var (width, height) in charms.Select(ItemGrid.SizeOf).OrderByDescending(s => s.Height).ThenByDescending(s => s.Width))
        {
            if (grid.FreePlace(width, height) is not { } place)
                return false;
            grid = grid.Occupy(place.X, place.Y, width, height);
        }

        return grid.Fits(FreeWidth, FreeHeight);
    }
}
