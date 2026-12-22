using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What the character buys for themselves: what the best whole outfit gains by it, two pieces together included, against the price.
public sealed partial class BaseHunter
{
    // Purchases at one vendor: one for each place of the body at most.
    private const int MostAtOneVendor = 4;

    /// <summary>The best outfit of all the character has and what is on offer; null: each item against what the character wears in its place.</summary>
    public OutfitPlanner? Outfits { get; init; }

    private async Task<bool> BuyOutfitAsync(GameUi ui, MonsterId vendor, IReadOnlyList<Item> goods, Func<int> mayCost, CancellationToken cancellationToken)
    {
        if (Outfits is not { } outfits)
            return false;
        var (bought, prices, refused) = (false, new Dictionary<UnitId, int>(), new HashSet<UnitId>());
        for (var n = 0; n < MostAtOneVendor; n++)
        {
            var gold = Math.Min(mayCost(), _shops.Purse() - Kept);
            if (gold <= 0)
                return bought;
            var (player, items) = (_roles.Player.Player(), _reader.ReadInventory().Items.Where(i => i.Location != ItemLocation.Vendor).ToList());
            var offers = new List<OutfitOffer>();
            // (Each step timed: 1.7 s of outfits at Fara's, 0.6 s of it the prices, 17 December 2026.)
            var phases = new D2Dotnet.Automation.Diagnostics.PhaseTimes(_clock.Time);
            var worthwhile = Worthwhile(outfits, player, items, goods.Where(g => !refused.Contains(g.Id)).ToList());
            phases.Ended($"{worthwhile.Count} of {goods.Count} worth it");
            // (A price is read by a look at the item: only of those that would be worn.)
            foreach (var item in worthwhile)
            {
                if (!prices.TryGetValue(item.Id, out var price))
                    prices[item.Id] = price = await _shops.On(ui).PriceOfAsync(item, cancellationToken).ConfigureAwait(false) ?? int.MaxValue;
                offers.Add(new OutfitOffer(item, price));
            }

            phases.Ended("their prices");
            var bestBuy = outfits.BestBuy(offers, gold, player, items);
            phases.Ended("the best buy");
            Log(_logger, $"Outfits at {vendor}'s: {phases}.");
            // (Which were worth wearing and why none was bought: a Barbarian of level 22 in Act 3 with a defence of 134 and 29,000
            // gold bought nothing at Hratli's and Ormus's, 3 worth it at each, run3701 04:28, and the log said no more.)
            if (bestBuy is null && offers.Count > 0)
                Log(_logger, $"Outfits at {vendor}'s worth wearing, none bought with {gold:N0} gold to spend: "
                    + string.Join(", ", offers.Select(o => $"{outfits.NameOf(o.Item)} for {(o.Price == int.MaxValue ? "no price read" : $"{o.Price:N0}")}")) + ".");
            if (bestBuy is not { } best || !RoomFor(best.Items))
                return bought;
            foreach (var item in best.Items)
            {
                refused.Add(item.Id);
                if (!await _shops.BuyThisAsync(ui, item, gold, cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
                bought = true;
            }

            Log(_logger, $"From {vendor}'s shop for {best.Price:N0} gold: {string.Join(" and ", best.Items.Select(outfits.NameOf))} for them: {best.Gain.Why} (the outfit {best.Gain.Gain:+0;-0}).");
        }

        return bought;
    }

    // The goods that alone, or the two that together in their hands, make their best outfit clearly better: the best few of each place.
    private List<Item> Worthwhile(OutfitPlanner outfits, MainPlayer player, List<Item> items, List<Item> goods)
    {
        var wearable = goods.Where(g => _rules.SlotOf(g) != GearSlot.None).ToList();
        var found = wearable.Select(g => (Item: g, outfits.Adds([g], player, items).Gain)).Where(g => g.Gain >= ShopGain)
            .GroupBy(g => _rules.SlotOf(g.Item)).SelectMany(s => s.OrderByDescending(g => g.Gain).Take(AffordableTries)).Select(g => g.Item).ToList();
        var all = outfits.Adds(wearable, player, items).With;
        found.AddRange(wearable.Where(g => all.Holds(g.Id) && found.TrueForAll(f => f.Id != g.Id)));
        return found;
    }

    private bool RoomFor(IReadOnlyList<Item> items)
    {
        var carried = Carried().ToList();
        foreach (var item in items)
        {
            if (InventoryPanel.FreePlace(carried, item.Info?.InventoryWidth ?? 1, item.Info?.InventoryHeight ?? 1) is not { } place)
                return false;
            carried.Add(item with { Location = ItemLocation.Inventory, Position = new Point(place.X, place.Y) });
        }

        return true;
    }
}
