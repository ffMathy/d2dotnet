using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// What made-up pieces would add, thousands of them, asked beside her play.
public sealed partial class OutfitPlanner
{
    /// <summary>
    /// What a piece would add to her best outfit and to the mercenary's, as things stand now: what each of them needs is fixed
    /// here, so that all the answers of one trial are by the same measure, on any thread, and none crowds her own questions out
    /// of what is kept. (Over the best pieces alone: 0.2 ms a piece, where a full stash takes 1.3.)
    /// </summary>
    internal OutfitTrial Trial(MainPlayer player, Monster? mercenary, IReadOnlyList<Item> items)
    {
        var best = Best(player, items);
        var his = mercenary is null ? null : BestForMercenary(mercenary, player, items);
        var charms = items.Where(i => i.Location == ItemLocation.Inventory && i.TypeCode is { } type && _data.IsItemType(type, "char"));
        var hers = Standing(Hers(player, [.. best.Pieces.Concat(his?.Pieces ?? []).Concat(charms).DistinctBy(i => i.Id)], levelsAhead: 0, toSpend: 0), best, ItemLocation.Equipped);
        var him = mercenary is null ? null : Standing(His(mercenary, player, [.. his!.Pieces.Where(i => !best.Holds(i.Id))]), his, ItemLocation.Mercenary);
        return new OutfitTrial(KeyOf(hers, [.. hers.Items]) + (him is null ? "" : $" {KeyOf(him, [.. him.Items])}"), Gains(hers), him is null ? _ => 0 : Gains(him), [.. best.Pieces, .. charms]);

        Func<Item, double> Gains(Wearer wearer)
        {
            var pieces = wearer.Items.Where(i => Wearable(wearer, i)).ToList();
            var without = new Lazy<Outfit>(() => new Wardrobe(this, wearer, pieces).Solve());
            return piece => Wearable(wearer, piece) ? Compared([piece], without.Value, new Wardrobe(this, wearer, [.. pieces, Had(piece)]).Solve()).Gain : 0;
        }
    }

    // (The best outfit counts as worn whether it is on yet or in her bag: putting it on changes no answer.)
    private static Wearer Standing(Wearer wearer, Outfit best, ItemLocation worn) =>
        wearer with { Items = [.. wearer.Items.Select(i => best.Holds(i.Id) ? i with { Location = worn } : Had(i))] };
}

/// <summary>What made-up pieces would add (<see cref="OutfitPlanner.Trial"/>).</summary>
/// <param name="Key">The same for the same wearers, outfits and needs.</param>
/// <param name="Hers">What a piece adds for her.</param>
/// <param name="His">What it adds for the mercenary (nothing without one).</param>
/// <param name="Worn">Her best outfit and her charms: what helps her wear a piece.</param>
internal sealed record OutfitTrial(string Key, Func<Item, double> Hers, Func<Item, double> His, IReadOnlyList<Item> Worn);
