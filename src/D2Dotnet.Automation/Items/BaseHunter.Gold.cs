using D2Dotnet.Data;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// The gold side of the hunt for bases: what one may cost, what is kept for one, and the gold farmed for one.
public sealed partial class BaseHunter
{
    // How long the base wanted stands before it is weighed again (half a second, at every visit and every look at their gold).
    private static readonly TimeSpan WantedStands = TimeSpan.FromMinutes(5);

    private ((RunewordPlan Plan, int Gold)? Base, DateTime At, Difficulty Difficulty)? _wanted;

    // What one of a kind was asked for in a shop when their gold did not reach: a better guess than the tables'.
    private readonly Dictionary<ItemId, int> _asked = [];

    // What gold was last asked for, as the funds' requests name it.
    private string? _askedFor;

    /// <summary>The gold farmed for a base held back only by its price; null: none is farmed.</summary>
    public IGoldRequests? Funds { get; init; }

    /// <summary>
    /// The gold kept for the base of a weapon, shield or armour clearly better than theirs (the repair reserve with it); 0 when
    /// no shop the character reaches can have one, or they were asked for it of late for nothing.
    /// </summary>
    public int GoldKept() => WantedBase()?.Gold ?? 0;

    // The base most worth its price of the runewords clearly better than what the character has, and the gold it takes.
    private (RunewordPlan Plan, int Gold)? WantedBase()
    {
        if (_wanted is { } kept && UtcNow - kept.At < WantedStands && kept.Difficulty == _rules.Difficulty)
            return kept.Base;
        (RunewordPlan Plan, int Gold)? best = null;
        if (_roles.Act.KnownAct is { } act && _reader.ReadInventory().Items.Any(KeepPolicy.IsRune))
        {
            var owned = OwnedPlan();
            var vendors = TownNpcs.All.Where(t => t.Town == _roles.Town || _waypoints.HasBeenInAct(t.Act, act.Act)).SelectMany(t => t.GearShops).Distinct().Where(Trades).ToList();
            var rounds = HuntKey();
            best = _runewords.WantedAmong(vendors.SelectMany(v => _data.ShopSupply.SoldBy(v, _rules.Difficulty)))
                .Where(p => !p.ForMercenary && p.Gain >= BasePrices.ClearlyBetter && p.Gain > owned + 1 && PriceAtMost(p) <= BasePrices.Worth(p.Gain)
                            && vendors.Where(v => CanHave(v, p)).Select(v => $"{v}: {Words(p)}").ToList() is { Count: > 0 } asks && _patience.Worth(rounds, asks, UtcNow))
                .OrderByDescending(p => BasePrices.Worth(p.Gain) - PriceAtMost(p)).Select(p => ((RunewordPlan, int)?)(p, NeededFor(p))).FirstOrDefault();
        }

        _wanted = (best, UtcNow, _rules.Difficulty);
        return best;
    }

    private int PriceAtMost(RunewordPlan plan) => _asked.TryGetValue(plan.Base.Class, out var asked) ? asked : plan.Base.Info is { } kind ? BasePrices.AtMost(kind) : 0;

    // Their gold (carried and stashed) from which it can be bought: the repair reserve stays, and nothing is bought below two.
    private int NeededFor(RunewordPlan plan) => Math.Max(Kept * 2, PriceAtMost(plan) + Kept);

    // Whether the vendor can have the base as the runeword needs it.
    // (With room for the sockets it needs, also where Larzuk or the cube is to make them: a Broad Sword of Normal's shops has room for three, so none is for a Spirit.)
    private bool CanHave(MonsterId vendor, RunewordPlan plan) =>
        (plan.Base.Info is not { } kind || ShopGoods.ActOf(vendor) is not { } act
            || ShopGoods.CanHave(_data, _rules.Difficulty, act, _roles.Player.Player().Level, kind, plan.Runeword.Runes.Count))
        && _data.ShopSupply.SoldBy(vendor, _rules.Difficulty).Any(k => k.Id == plan.Base.Class)
        && (plan.Route != SocketRoute.Socketed
            ? _data.ShopSupply.AlwaysSells(vendor, _rules.Difficulty, plan.Base.Class)
            : _seen.MayHave(vendor, _rules.Difficulty, plan.Base.Class, plan.Runeword.Runes.Count));

    // (A plain one is another thing to ask for than one with its sockets: asked for the one in vain says nothing of the other.)
    private static string Words(RunewordPlan plan) => $"{(plan.Route == SocketRoute.Socketed ? "" : "plain ")}{plan.Base.Info?.Name ?? plan.Base.Class.ToString()} for {plan.Runeword.Name}";

    private void AskForGold((RunewordPlan Plan, int Gold) wanted, int gold)
    {
        if (_roles.Field.Farming)
            return;
        Log(_logger, $"A {Words(wanted.Plan)} would do much for them ({wanted.Plan.Gain:+0}, worth up to {BasePrices.Worth(wanted.Plan.Gain):N0} gold), "
                     + $"but a shop can ask {PriceAtMost(wanted.Plan):N0} for it and {Kept:N0} stay for repairs: the character has {gold:N0} of {wanted.Gold:N0}.");
        _askedFor = $"a {Words(wanted.Plan)}";
        Funds?.Request(wanted.Gold, _askedFor);
    }

    // The best bases of the open shop tried in turn, each for what its runeword is worth at most. One their gold does not reach
    // is remembered by its price, and gold farmed for the next like it.
    private async Task<bool> BuyBaseAsync(GameUi ui, MonsterId vendor, IEnumerable<RunewordPlan> plans, CancellationToken cancellationToken)
    {
        foreach (var plan in plans.OrderByDescending(p => p.Gain).Take(AffordableTries))
        {
            _runewords.RememberSockets(plan.Base);
            var (worth, purse) = (BasePrices.Worth(plan.Gain), _shops.Purse());
            if (purse < Kept * 2)
            {
                Log(_logger, $"{vendor} has a {Words(plan)} ({plan.Gain:+0}), left: {purse:N0} gold, {Kept:N0} of it for repairs.");
                return false;
            }

            if (!InventoryRoom.Fits(Carried(), plan.Base.Info?.InventoryWidth ?? 1, plan.Base.Info?.InventoryHeight ?? 1))
            {
                Log(_logger, $"{vendor} has a {Words(plan)} ({plan.Gain:+0}), left: no room for it in the bag.");
                continue;
            }

            if (worth > purse - Kept && await _shops.On(ui).PriceOfAsync(plan.Base, cancellationToken).ConfigureAwait(false) is { } price
                && price <= worth && price > purse - Kept)
            {
                _asked[plan.Base.Class] = price;
                _wanted = null;
                Log(_logger, $"{vendor} has a {Words(plan)} for {price:N0} gold, which it is worth ({plan.Gain:+0}); the character has {purse:N0}, {Kept:N0} of it for repairs.");
                if (!plan.ForMercenary && plan.Gain >= BasePrices.ClearlyBetter)
                    AskForGold((plan, NeededFor(plan)), purse);
                continue;
            }

            if (!await _shops.BuyThisAsync(ui, plan.Base, Math.Min(worth, purse - Kept), cancellationToken: cancellationToken).ConfigureAwait(false))
                continue;
            _wanted = null;
            Log(_logger, $"From {vendor}'s shop: a base for {plan}.");
            if (_askedFor is { } asked)
                Funds?.Bought(asked);
            return true;
        }

        return false;
    }
}
