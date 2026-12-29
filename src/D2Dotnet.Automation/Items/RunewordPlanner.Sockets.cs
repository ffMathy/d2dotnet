using D2Dotnet.Automation.Learned;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// A plain base (normal, no sockets) as the base of a runeword: what Larzuk's reward or the Horadric Cube makes of it. The
// item level is not read from the game, so a base counts only when every level it can have in this difficulty gives it the
// sockets wanted. (The item's data has a level field, +0x38, but it is 1 for every item: the game's client is not told it; read 24 December
// 2026. A shop's goods are of the character's level + 5, capped by act in Normal, but the sources differ on act 3's cap, 25 or 28, which is
// three sockets or four in a sword.)
public sealed partial class RunewordPlanner : ISocketBases
{
    /// <summary>The least chance of the sockets wanted for which a base goes into the cube with its runes and perfect gem.</summary>
    public const double LeastCubeChance = 0.5;

    // Larzuk's sockets go to a base whose runeword adds at least this much of what the best one a shop sells would.
    private const double LarzukShare = 0.9;

    // What can be done to a plain base now: read again after this long (every plain item in sight is asked about).
    private static readonly TimeSpan RoutesFor = TimeSpan.FromSeconds(2);

    private (bool Larzuk, Difficulty? Below, IReadOnlySet<ItemId> Gems)? _routes;
    private DateTime _routesAt;
    private bool _larzukLogged;

    /// <summary>What a runeword must add for Larzuk's sockets, given once in a difficulty, and for a short game in an easier one for its base.</summary>
    // (Hell's were about to go into a Hyperion Spear for a Hustle 18 better than what the mercenary held, a Battle Scythe for 25; those that were worth having added 77 to
    // 370, those that were not 10 to 42; run4403-run4404, 29 December 2026.)
    public const double WorthATrip = 50;

    /// <summary>The rewards that wait in the other difficulties: Larzuk's sockets of one below count for a base too; null: only those here.</summary>
    public WaitingRewards? Rewards { get; init; }

    /// <summary>A normal or superior item that is no runeword: what a base is, with sockets or without.</summary>
    public static bool IsPlain(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Quality is ItemQuality.Normal or ItemQuality.Superior && !item.IsRuneword;
    }

    /// <summary>The cube's socket recipe for a base of the kind; null when it has none.</summary>
    public SocketRecipe? RecipeFor(ItemInfo kind) => _data.SocketRules.RecipeFor(kind);

    /// <inheritdoc/>
    public Item? ForLarzuk()
    {
        if (!Routes().Larzuk)
            return null;
        // (One in the stash too, taken out for it: a Bill for the mercenary's Insight lay there, put away to leave the bag room, and the reward waited on for one carried;
        // run4271 18:42:33-18:43:28, 27 December 2026.)
        var best = OwnedForLarzuk();
        if (best is null && !_larzukLogged)
            Log(_logger, "Larzuk's sockets wait: the character has no plain base that gets exactly the sockets of the best runeword their runes make"
                         + (LarzukBest() is { } wanted ? $" ({wanted.Runeword.Name} in a {wanted.Base.Info?.Name ?? wanted.Base.Class.ToString()} would)." : "."));
        _larzukLogged = best is null;
        return best?.Base;
    }

    private RunewordPlan? OwnedForLarzuk() => BestForLarzuk(i => i.Location == ItemLocation.Inventory)
        ?? BestForLarzuk(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash);

    private RunewordPlan? BestForLarzuk(Func<Item, bool> lies) => BestFor(_reader.ReadInventory().Items.Where(i => lies(i) && IsPlain(i)))
        .Where(p => p.Route == SocketRoute.Larzuk).MaxBy(p => p.Gain);

    /// <summary>The base, carried or else put away, that Larzuk's sockets of an easier difficulty are for, and which one; null when they wait here, nowhere, or for a base.</summary>
    internal (RunewordPlan Plan, Difficulty Where)? ForLarzukBelow() =>
        Routes() is { Larzuk: false, Below: { } below } && OwnedForLarzuk() is { } plan ? (plan, below) : null;

    /// <summary>Whether Larzuk's sockets, the siege's reward, wait to be put in something, here or in an easier difficulty.</summary>
    internal bool LarzukWaits => Routes() is { Larzuk: true } or { Below: not null };

    // The ways open now: Larzuk's reward waiting here, else the easier difficulty it waits in, and the socket recipes' perfect gems at hand with the cube.
    private (bool Larzuk, Difficulty? Below, IReadOnlySet<ItemId> Gems) Routes()
    {
        if (_routes is { } kept && UtcNow - _routesAt < RoutesFor)
            return kept;
        var larzuk = (_reader.ReadQuests().GetValueOrDefault(QuestId.Act5SiegeOnHarrogath) & QuestStatus.RewardPending) != 0;
        var items = _reader.ReadInventory().Items;
        var gems = items.Any(i => i.Class == ItemId.HoradricCube && i.Location == ItemLocation.Inventory)
            ? items.Where(i => i.IsOwned)
                .Select(i => i.Class).Where(c => SocketRules.Recipes.Any(r => r.Gem == c)).ToHashSet()
            : [];
        var below = larzuk ? null : Rewards?.Below(QuestId.Act5SiegeOnHarrogath, _gear.Difficulty);
        (_routes, _routesAt) = ((larzuk, below, gems), UtcNow);
        return (larzuk, below, gems);
    }

    // The best runeword for a plain base by Larzuk's sockets (certain, so before the cube's roll), else by the cube's.
    private RunewordPlan? BestForPlain(Item @base, IReadOnlyDictionary<ItemId, int> owned, Worn worn)
    {
        if (!IsPlain(@base) || @base.Info is not { MaxSockets: > 1 } kind)
            return null;
        var routes = Routes();
        // (Ysmira came to Nightmare with the sockets of Normal unused, and every plain Broad Sword and Voulge lay where it fell while their
        // Spirit and the mercenary's Insight waited for a base: run4019, 24 December 2026. Nightmare's drops are of level 36 and up: exactly four.)
        var larzukWaits = routes.Larzuk || routes.Below is not null;
        if (!larzukWaits && routes.Gems.Count == 0)
            return null;
        var rules = _data.SocketRules;
        var caps = rules.Caps(kind, rules.LeastItemLevel(_gear.Difficulty));
        if (larzukWaits && caps is [var most] && BestSocketed(@base, Planned(kind, most), owned, worn) is { } larzuk
            && larzuk.Gain >= WorthATrip
            && larzuk.Gain >= LarzukShare * (LarzukBest()?.Gain ?? 0))
            return larzuk with { Route = SocketRoute.Larzuk };

        // (The cube takes a normal one only, no superior; the runes it takes are not the runeword's.)
        if (@base.Quality != ItemQuality.Normal || rules.RecipeFor(kind) is not { } recipe || !routes.Gems.Contains(recipe.Gem)
            || AfterRecipe(owned, recipe) is not { } left)
            return null;
        RunewordPlan? best = null;
        for (var sockets = 2; sockets <= caps.DefaultIfEmpty(0).Max(); sockets++)
        {
            var chance = caps.Min(c => SocketRules.CubeChance(c, sockets));
            if (chance >= LeastCubeChance && BestSocketed(@base, Planned(kind, sockets), left, worn) is { } plan
                && plan.Gain * chance > (best is null ? WorthMaking : best.Gain * best.Chance) && LeavesTheBetter(plan, left))
                best = plan with { Route = SocketRoute.Cube, Chance = chance };
        }

        return best;
    }

    /// <summary>The upgrades that make what the recipe's two runes lack, for that many bases: empty when none is lacking, null when the cube cannot make them.</summary>
    // (A Leather Armor for the mercenary's Smoke was bought in Normal for the cube, with 52 Ort Runes and no Thul: "No ThulRune in the inventory", and home without the sockets;
    // run4344 12:36:36, 28 December 2026.)
    internal IReadOnlyList<CubeUpgrade>? StepsFor(SocketRecipe recipe, int times = 1)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        return StepsFor(Look().Owned, recipe, times);
    }

    private IReadOnlyList<CubeUpgrade>? StepsFor(IReadOnlyDictionary<ItemId, int> owned, SocketRecipe recipe, int times)
    {
        var runes = Enumerable.Repeat<ItemId[]>([recipe.First, recipe.Second], times).SelectMany(r => r).ToList();
        // (What the runewords in reach keep is asked for only when there is something to make: it weighs them all.)
        return Without(owned, runes) is not null ? [] : CubeRecipes.StepsTo(runes, WithGems(new Dictionary<ItemId, int>(owned)), KeptRunes());
    }

    // The runes left after the recipe's, those it lacks made in the cube first; null when they are not to be had.
    private Dictionary<ItemId, int>? AfterRecipe(IReadOnlyDictionary<ItemId, int> owned, SocketRecipe recipe)
    {
        if (StepsFor(owned, recipe, 1) is not { } steps)
            return null;
        var stock = new Dictionary<ItemId, int>(owned);
        foreach (var step in steps)
        {
            stock[step.Main] = stock.GetValueOrDefault(step.Main) - 3;
            stock[step.Output] = stock.GetValueOrDefault(step.Output) + 1;
        }

        return Without(stock, [recipe.First, recipe.Second]);
    }

    // Whether the runes left after the recipe's and the plan's still make each better runeword wanted: the recipe's Amn or Ral is not
    // worth the mercenary's Insight.
    // (Not only the best of them: the one Thul went into a Bone Helm's sockets for the mercenary's Lore, +20, the best, a Rhyme, needing none;
    // the Obedience it belonged to, +52, then sent Brakka to the Countess for a Thul; run4149 06:31:16 and 06:36:22, 26 December 2026.)
    private bool LeavesTheBetter(RunewordPlan plan, IReadOnlyDictionary<ItemId, int> left) =>
        Without(left, plan.Runeword.Runes) is { } rest
        && Wanted().All(p => p.Gain <= plan.Gain || p.Runeword == plan.Runeword || Without(rest, p.Runeword.Runes) is not null);

    /// <inheritdoc/>
    // (Of the colour of a recipe whose runes the character has beside those of a runeword wanted, for a kind that gets its sockets at
    // even chances or better: in Nightmare the amethysts, for the four of a Spirit's sword or an Insight's polearm.)
    public bool KeepsGem(ItemId gem)
    {
        var (owned, worn) = Look();
        var key = WantedKey(owned, worn);
        if (_keptGems is not { } kept || kept.Key != key)
        {
            var rules = _data.SocketRules;
            var least = rules.LeastItemLevel(_gear.Difficulty);
            var level = KindsLevel(worn);
            var wanted = Wanted();
            var gems = SocketRules.Recipes.Where(recipe => wanted.Any(p => AfterRecipe(owned, recipe) is { } left && Without(left, p.Runeword.Runes) is not null
                    && _data.Items.Any(k => !k.IsQuest && k.RequiredLevel <= level && rules.RecipeFor(k) == recipe
                        && rules.Caps(k, least).Min(c => SocketRules.CubeChance(c, p.Runeword.Runes.Count)) >= LeastCubeChance
                        && Fits(p.Runeword, Planned(k, p.Runeword.Runes.Count)))))
                .Select(r => r.Gem).ToHashSet();
            _keptGems = kept = (key, gems);
        }

        // (The grades of a colour follow one another, chipped to perfect.)
        return kept.Gems.Any(perfect => gem <= perfect && gem >= perfect - 4);
    }

    private (string Key, IReadOnlySet<ItemId> Gems)? _keptGems;

    // The runes without those taken; null when some are not there.
    private static Dictionary<ItemId, int>? Without(IReadOnlyDictionary<ItemId, int> owned, IEnumerable<ItemId> taken)
    {
        var left = new Dictionary<ItemId, int>(owned);
        foreach (var rune in taken)
        {
            if (left.GetValueOrDefault(rune) == 0)
                return null;
            left[rune]--;
        }

        return left;
    }

    // The best runeword Larzuk's sockets would make in a plain base any vendor sells (worked out with the wanted ones).
    private RunewordPlan? LarzukBest()
    {
        var (owned, worn) = Look();
        var key = WantedKey(owned, worn);
        if (_larzukBest is { } kept && kept.Key == key && UtcNow - kept.At < WantedFor)
            return kept.Plan;
        using var told = Timed("the best base for Larzuk's sockets");
        var sold = TownNpcs.All.SelectMany(t => t.GearShops).Distinct().SelectMany(v => _data.ShopSupply.SoldBy(v, _gear.Difficulty)).DistinctBy(k => k.Id);
        // (What the runes make is asked once for them all, a base neither the character nor the mercenary could hold not weighed, nor the cube's way for
        // any: 2 to 2.6 s of standing at a run's start; run4211 03:05:52 and run4212 03:11:06, 27 December 2026.)
        var rules = _data.SocketRules;
        var (least, makeable) = (rules.LeastItemLevel(_gear.Difficulty), Makeable(owned));
        var best = sold.Where(k => k.MaxSockets > 1)
            .Select(k => rules.Caps(k, least) is [var most] && Planned(k, most) is var made && IsOfUse(made, worn) ? BestSocketed(Planned(k, 0), made, owned, worn, makeable) : null)
            .OfType<RunewordPlan>().Where(p => p.Gain >= WorthATrip).MaxBy(p => p.Gain) is { } found ? found with { Route = SocketRoute.Larzuk } : null;
        _larzukBest = (key, UtcNow, best);
        return best;
    }

    private (string Key, DateTime At, RunewordPlan? Plan)? _larzukBest;

    /// <summary>
    /// What a base of each of <paramref name="kinds"/> would be wanted for, as a shop can sell it: with each number of sockets
    /// the kind can have here, and plain when Larzuk or the cube can give it sockets now. The best first.
    /// </summary>
    public IReadOnlyList<RunewordPlan> WantedAmong(IEnumerable<ItemInfo> kinds)
    {
        ArgumentNullException.ThrowIfNull(kinds);
        var (owned, worn) = Look();
        var rules = _data.SocketRules;
        var least = rules.LeastItemLevel(_gear.Difficulty);
        var makeable = Makeable(owned);
        return kinds.DistinctBy(k => k.Id).Where(k => k.MaxSockets > 0)
            .SelectMany(k => Enumerable.Range(0, rules.Caps(k, least).DefaultIfEmpty(0).Max() + 1).Select(n => Planned(k, n)))
            .Select(b => BestFor(b, owned, worn, makeable)).OfType<RunewordPlan>().Where(p => !PassesOver(p, owned, worn)).OrderByDescending(p => p.Gain).ToList();
    }
}
