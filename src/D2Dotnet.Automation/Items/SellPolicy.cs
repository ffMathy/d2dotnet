using D2Dotnet.Automation.Session;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Items;

// Stage 39 of the architecture's migration (.claude/rules/roles-and-registration.md, ISellRule): the SampleBot's ItemRules.IsToSell, IsCharm and IsGoodCharm
// and the SellingBelowGold mark, moved verbatim with their comments, over the GearEvaluator. The sale itself (what else is
// sold: spare potions, loose scrolls, clutter, an unwearable runeword, a swapped treasure; the shop's clicks) is the
// Town.TownSeller's (the SampleBot's TownChores.Sell until stage 69). Departure from the plan's sketch (ISellRule per rule over a
// TownContext): this is the gear's one rule, asked as before; the other rules come apart with the sale.

/// <summary>What gear is sold: not worn, not kept, not a supply, not an upgrade, a good charm or a runeword's base.</summary>
public sealed class SellPolicy : IGameLifecycleHandler
{
    /// <summary>Total gold (carried and stashed) below which the bot picks up and sells magic items.</summary>
    public const int SellingBelowGold = 100_000;

    private readonly GameDatabase _data;
    private readonly GearEvaluator _gear;

    /// <summary>The gear rules it judges by.</summary>
    internal GearEvaluator Gear => _gear;

    // The carried gear whose reason for not being sold was logged (TownChores' static _whyLogged: never cleared, its unit
    // ids outlived their game, and an item of a new game with an old id went unexplained). Game-scoped since the
    // behaviour commit of stage 39.
    private readonly HashSet<UnitId> _explained = [];

    /// <summary>The sale's rule over <paramref name="gear"/>.</summary>
    /// <param name="data">The item types (charms).</param>
    /// <param name="gear">What an item is worth to them.</param>
    public SellPolicy(GameDatabase data, GearEvaluator gear)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(gear);
        (_data, _gear) = (data, gear);
    }

    /// <summary>
    /// True when a carried item is to be sold: not worn, not kept, not a supply, and not an upgrade (unidentified magic
    /// items wait for identifying).
    /// </summary>
    public bool IsToSell(Item item, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Location == ItemLocation.Inventory && (!KeepPolicy.IsKept(item) || Items is { } all && KeepPolicy.IsStackFull(item, all())) && !KeepPolicy.IsSupply(item) && item.Class != ItemId.Gold
               // Keys open the locked chests (every stack was sold at each visit: a key is neither kept nor a supply, and in
               // Act 3 none is sold at Ormus, so the character went on without, the locked chests passed by). Extra stacks: clutter.
               && item.Class != ItemId.Key
               && (item.IsIdentified || item.Quality is not (ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted))
               // (With the wish list, it judges the charms too, beside the others the character carries: one past the free 4x4 block goes.)
               && (Wishes is not null || !IsGoodCharm(item, player))
               && !_gear.IsBase(item)
               // (Stage 47: what their build keeps carried, a spare quiver for their bow, a wand for their weapon swap.)
               && Keeps?.Invoke(item) != true
               // (And whatever is on the wish list, the one judge of what is better than what the character wears (the outfit planner's): the mercenary's, what the character wears a few levels on, half of a better pair.)
               && Wishes?.For(item) is null;
    }

    /// <summary>
    /// What the carried items would bring at a vendor, roughly: the middle price of each quality's sales (886 of them in
    /// the logs of runs 25 to 2676: Magic 1,573, Rare 4,596, plain gear 125, the one Unique 7,637). A single item's price
    /// varies tenfold with its affixes, which nothing tells before it is identified; unidentified ones count as sold.
    /// </summary>
    public int WorthSelling(IEnumerable<Item> carried, MainPlayer player, IReadOnlyList<Item> equipped)
    {
        ArgumentNullException.ThrowIfNull(carried);
        return carried.Where(i => IsToSell(i with { IsIdentified = true }, player, equipped)).Sum(i => i.Quality switch
        {
            ItemQuality.Magic => 1_500,
            ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique or ItemQuality.Crafted => 4_500,
            _ => 125,
        });
    }

    /// <summary>
    /// What their build keeps carried besides the rules above (stage 47: a spare quiver for the bow, the Wand of Lower
    /// Resistance waiting for the weapon swap), set by the bot; none: nothing more.
    /// </summary>
    public Func<Item, bool>? Keeps { get; set; }

    /// <summary>All the character has, the stash's stacks among them: a rune or gem whose stack is full is sold. Null: every rune and gem is kept.</summary>
    public Func<IReadOnlyList<Item>>? Items { get; init; }

    /// <summary>What the character wants now: never sold. Null: the rules above alone.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>True for an item wanted as a runeword's base.</summary>
    public bool IsBase(Item item) => _gear.IsBase(item);

    /// <summary>True the first time this game <paramref name="item"/>'s reason for not being sold is asked to be logged.</summary>
    public bool ExplainOnce(UnitId item) => _explained.Add(item);

    /// <summary>The items explained forgotten (a new game: its unit ids are other items).</summary>
    public void ForgetGame() => _explained.Clear();

    // ---- The game scope (stage 39's behaviour commit) ----

    /// <inheritdoc />
    /// <remarks>First of all (0), with the portal: what belongs to the old game is forgotten before anything else.</remarks>
    public int Order => 0;

    /// <inheritdoc />
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default) => default;

    /// <inheritdoc />
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        ForgetGame();
        return default;
    }

    /// <summary>True for a charm: its bonuses count while it is carried in the inventory.</summary>
    public bool IsCharm(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return CharmRules.IsCharm(_data, item);
    }

    /// <summary>
    /// True for an identified charm worth carrying for the class (life, resistances, skills... scoring 5 or more), kept
    /// instead of sold.
    /// </summary>
    public bool IsGoodCharm(Item item, MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(item);
        return CharmRules.IsGood(_data, _gear, item, player.Class);
    }

    /// <summary>
    /// True for a good charm the character keeps beside the others the character carries: the best of them together, over what the character wears, as many
    /// as still leave a 4 by 4 block of the bag free (the user's rule); a weaker one is sold, or left lying.
    /// </summary>
    /// <param name="item">The charm, carried or not.</param>
    /// <param name="player">Them (whose class and gear weigh the charms).</param>
    /// <param name="carried">What the character wears and carries.</param>
    public bool IsKeptCharm(Item item, MainPlayer player, IEnumerable<Item> carried)
    {
        ArgumentNullException.ThrowIfNull(player);
        return CharmRules.IsKept(_data, _gear, item, carried, player);
    }

    /// <summary>
    /// The charms the character carries best of all those they own, the stash's among them, by the same rule as <see cref="IsKeptCharm"/>; those carried now
    /// while a lower difficulty is played than the hardest since the start (gold hunted there): what helps there is not what the charms are for.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="items">What the character owns.</param>
    public IReadOnlyList<Item> CharmsToCarry(MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        var charms = items.Where(i => i.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.SharedStash && i.IsIdentified && IsGoodCharm(i, player)
            && (i.Location == ItemLocation.Inventory || _gear.RequiredLevel(i, player.Class) <= player.Level)).ToList();
        return _gear.Difficulty < _gear.Hardest ? [.. charms.Where(c => c.Location == ItemLocation.Inventory)] : CharmRules.Best(_gear, player, items, charms);
    }
}
