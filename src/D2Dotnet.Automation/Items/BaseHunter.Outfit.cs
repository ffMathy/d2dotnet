using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What she buys for herself: what the best whole outfit gains by it, two pieces together included, against the price.
public sealed partial class BaseHunter
{
    // Purchases at one vendor: one for each place of the body at most.
    private const int MostAtOneVendor = 4;

    /// <summary>The best outfit of all she has and what is on offer; null: each item against what she wears in its place.</summary>
    public OutfitPlanner? Outfits { get; init; }

    private async Task<bool> BuyOutfitAsync(GameUi ui, MonsterId vendor, IReadOnlyList<Item> goods, Func<int> mayCost, CancellationToken cancellationToken)
    {
        if (Outfits is not { } outfits)
            return false;
        var (bought, prices, refused) = (false, new Dictionary<UnitId, int>(), new HashSet<UnitId>());
        for (var n = 0; n < MostAtOneVendor; n++)
        {
            var gold = Math.Min(mayCost(), _shops.Purse() - ShopService.RepairReserve);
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
            if (bestBuy is not { } best || !RoomFor(best.Items))
                return bought;
            foreach (var item in best.Items)
            {
                refused.Add(item.Id);
                if (!await _shops.BuyThisAsync(ui, item, gold, cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
                bought = true;
            }

            Log(_logger, $"From {vendor}'s shop for {best.Price:N0} gold: {string.Join(" and ", best.Items.Select(outfits.NameOf))} for her: {best.Gain.Why} (the outfit {best.Gain.Gain:+0;-0}).");
        }

        return bought;
    }

    // The goods that alone, or the two that together in her hands, make her best outfit clearly better: the best few of each place.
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
