using System.Diagnostics;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Items;

/// <summary>A craft of the Horadric Cube worth making: its recipe, and what a roll of it adds to what is worn.</summary>
/// <param name="Recipe">The recipe.</param>
/// <param name="Kinds">The kinds of base it is worth making in, the best first.</param>
/// <param name="Chance">The chance that one craft is better than what is worn.</param>
/// <param name="Gain">What such a better one adds on average.</param>
/// <param name="ForMercenary">True when it is the mercenary who would wear it.</param>
public sealed record CraftPlan(CraftRecipe Recipe, IReadOnlyList<ItemInfo> Kinds, double Chance, double Gain, bool ForMercenary)
{
    /// <summary>What one craft adds on average, the ones no better than what is worn counted as nothing.</summary>
    public double Expected => Chance * Gain;

    /// <summary>The craft as a player would say it: "a Caster Amulet for her".</summary>
    public string Words => $"{(Recipe.Name is ['A' or 'E' or 'I' or 'O' or 'U', ..] ? "an" : "a")} {Recipe.Name} for {(ForMercenary ? "the mercenary" : "her")}";

    /// <inheritdoc/>
    public override string ToString() => $"{Words} (better in {Chance:P0} of them, then by {Gain:F0})";
}

/// <summary>The items one craft takes.</summary>
/// <param name="Plan">The craft.</param>
/// <param name="Base">The magic item.</param>
/// <param name="Jewel">The jewel.</param>
/// <param name="Rune">The rune.</param>
/// <param name="Gem">The perfect gem.</param>
public sealed record CraftSet(CraftPlan Plan, Item Base, Item Jewel, Item Rune, Item Gem)
{
    /// <summary>All four.</summary>
    public IReadOnlyList<Item> Inputs => [Base, Jewel, Rune, Gem];
}

/// <summary>
/// Which crafts of the Horadric Cube are worth making now, for whoever plays and the mercenary: each recipe rolled many times
/// by the game's own tables at her level (<see cref="CraftRecipes"/>), each roll asked of the best outfits
/// (<see cref="OutfitPlanner"/>). Only recipes whose rune she has to spare beside her runewords. The guides' advice is the
/// measure's check, not its source: https://maxroll.gg/d2/items/crafted-items.
/// </summary>
public sealed partial class CraftPlanner
{
    /// <summary>
    /// What a craft must add on average to be worth its base, jewel, rune and perfect gem. Half of what a runeword must
    /// (<see cref="RunewordPlanner.WorthMaking"/>): those are certain and take the rarer runes, and a craft can be made again.
    /// </summary>
    public const double WorthCrafting = RunewordPlanner.WorthMaking / 2;

    // What a roll must add to be put on: less is no clear upgrade.
    private const double Better = RunewordPlanner.WorthMaking;

    // Rolls to tell a kind of base that may be worth it, then to measure it.
    private const int Screened = 40, Measured = 240;

    // Jewels kept for crafts, and the bases kept for each recipe.
    private const int JewelsKept = 3, BasesKept = 1;

    // The ids of the pieces made up for the question: none of the game's, which count up from 1.
    private static readonly UnitId Made = new(uint.MaxValue);

    // The weighing is done in town, a part of it at each refresh: no longer than this at a time.
    private static readonly TimeSpan Slice = TimeSpan.FromMilliseconds(100);

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly GearEvaluator _gear;
    private readonly OutfitPlanner _outfits;
    private readonly RunewordPlanner _runewords;
    private readonly Func<MainPlayer> _player;
    private readonly ILogger _logger;
    private readonly Dictionary<(string Recipe, ItemId Kind), CraftPlan?> _weighed = [];
    private string _weighedFor = "";
    private volatile IReadOnlyList<CraftPlan> _plans = [];

    /// <summary>The planner over the recipes and the weighing.</summary>
    /// <param name="reader">What is worn and owned.</param>
    /// <param name="data">The recipes and the affixes.</param>
    /// <param name="gear">Who can wear what, and the difficulty.</param>
    /// <param name="outfits">What a piece would add to her best outfit and to the mercenary's.</param>
    /// <param name="runewords">The runes and gems the runewords and their bases' sockets take first.</param>
    /// <param name="player">Her, read anew.</param>
    /// <param name="logger">The log lines.</param>
    public CraftPlanner(GameReader reader, GameDatabase data, GearEvaluator gear, OutfitPlanner outfits, RunewordPlanner runewords, Func<MainPlayer> player,
        ILogger<CraftPlanner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(gear);
        ArgumentNullException.ThrowIfNull(outfits);
        ArgumentNullException.ThrowIfNull(runewords);
        ArgumentNullException.ThrowIfNull(player);
        (_reader, _data, _gear, _outfits, _runewords, _player) = (reader, data, gear, outfits, runewords, player);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The crafts worth making as of the last <see cref="Refresh"/>, the best first: cheap to ask, also in a fight.</summary>
    public IReadOnlyList<CraftPlan> Plans => _plans;

    /// <summary>
    /// The crafts weighed for what she has now (in town). What was weighed stays until her level, her best outfit or what the
    /// mercenary wears changes; what is not finished within a tenth of a second goes on at the next refresh.
    /// </summary>
    /// <returns>True when everything is weighed; false when a part is left for the next refresh.</returns>
    public bool Refresh()
    {
        var items = _reader.ReadInventory().Items;
        // (Without the cube there is no craft; its rolls are not worth working out.)
        if (!items.Any(i => i.Class == ItemId.HoradricCube))
        {
            _plans = [];
            return true;
        }

        var worn = Worn(items);
        var key = $"{worn.Player.Name} {worn.Player.Level} {worn.Player.BaseStats.GetValue(StatId.Strength)} {worn.Player.BaseStats.GetValue(StatId.Dexterity)} {_gear.Difficulty} "
                  + $"{worn.Mercenary?.Class} {worn.Mercenary?.GetStat(StatId.Level)} "
                  + string.Join(',', worn.Items.Select(i => i.Id.Value).Order());
        if (key != _weighedFor)
            _weighed.Clear();
        _weighedFor = key;

        var clock = Stopwatch.StartNew();
        var recipes = _data.CraftRecipes.All.Where(r => SpareRunes(items, r.Rune) > 0).ToList();
        var complete = true;
        foreach (var recipe in recipes)
        {
            foreach (var kind in _data.CraftRecipes.Bases(recipe).Where(k => !_weighed.ContainsKey((recipe.Name, k.Id))))
            {
                if (clock.Elapsed > Slice)
                {
                    complete = false;
                    break;
                }

                _weighed[(recipe.Name, kind.Id)] = Weigh(recipe, kind, worn);
            }
        }

        var before = _plans;
        _plans = [.. recipes.Select(BestOf).OfType<CraftPlan>().OrderByDescending(p => p.Expected)];
        if (complete && !before.Select(p => p.ToString()).SequenceEqual(_plans.Select(p => p.ToString())))
            Log(_logger, _plans.Count == 0 ? "No craft of the Horadric Cube is worth its ingredients now."
                : $"Crafts worth making in the Horadric Cube: {string.Join("; ", _plans.Select(p => $"{p} of {Words(p.Recipe)}"))}.");
        return complete;
    }

    /// <summary>
    /// What one craft of <paramref name="recipe"/> in a base of <paramref name="kind"/> adds to what she or the mercenary can
    /// wear now, beyond what the base itself would without it (a Great Hauberk is better than his old armour as it is); the base
    /// of the least item level it can have here. Null: not worth making, or nobody could wear it.
    /// </summary>
    public CraftPlan? Weigh(CraftRecipe recipe, ItemInfo kind)
    {
        ArgumentNullException.ThrowIfNull(recipe);
        ArgumentNullException.ThrowIfNull(kind);
        return Weigh(recipe, kind, Worn(_reader.ReadInventory().Items));
    }

    private CraftPlan? Weigh(CraftRecipe recipe, ItemInfo kind, Wearers worn)
    {
        var plain = new Item
        {
            Id = Made, Class = kind.Id, Info = kind, Quality = ItemQuality.Magic, IsIdentified = true,
            Stats = new StatList(kind.MaxDefense > 0 ? [new Stat(StatId.Defense, (kind.MinDefense + kind.MaxDefense) / 2)] : []),
        };
        var hers = _gear.SlotOf(plain) != GearSlot.None && _gear.CanWear(worn.Player, plain, [.. worn.Items.Where(i => i.Location == ItemLocation.Equipped)]);
        var his = worn.Mercenary is { } him && _gear.MercenarySlotOf(plain, him.Class) != GearSlot.None && GearEvaluator.MercenaryCanWear(him, plain) ? him : null;
        if (!hers && his is null)
            return null;
        // (Its item level is not read from the game: the least of the difficulty's. The same rolls each time, so that two
        // looks at the same gear give the same answer.)
        var level = _data.SocketRules.LeastItemLevel(_gear.Difficulty);
        var random = new Random((int)kind.Id);
        var itself = Adds(plain, kind.RequiredLevel);
        return Measure(Screened) is { } first && first.Expected >= WorthCrafting / 2 && Measure(Measured) is { } plan && plan.Expected >= WorthCrafting ? plan : null;

        CraftPlan? Measure(int rolls)
        {
            var better = _data.CraftRecipes.Rolls(recipe, kind, worn.Player.Level, level, rolls, random)
                .Select((r, n) => Adds(r.Item with { Id = new UnitId(Made.Value - (uint)n) }, r.RequiredLevel))
                .Select(g => (Hers: g.Hers - itself.Hers, His: g.His - itself.His)).Where(g => Math.Max(g.Hers, g.His) >= Better).ToList();
            return better.Count == 0 ? null
                : new CraftPlan(recipe, [kind], (double)better.Count / rolls, better.Average(g => Math.Max(g.Hers, g.His)), better.Count(g => g.His > g.Hers) * 2 > better.Count);
        }

        (double Hers, double His) Adds(Item piece, int requiredLevel) =>
            (hers && worn.Player.Level >= requiredLevel ? _outfits.Adds([piece], worn.Player, worn.Items).Gain : 0,
             his is not null && (his.GetStat(StatId.Level) ?? int.MaxValue) >= requiredLevel ? _outfits.AddsForMercenary([piece], his, worn.Player, worn.Items).Gain : 0);
    }

    // A recipe's best kind of base, with the others worth nearly as much: the ring or the belt at hand is as good.
    private CraftPlan? BestOf(CraftRecipe recipe)
    {
        var kinds = _data.CraftRecipes.Bases(recipe).Select(k => _weighed.GetValueOrDefault((recipe.Name, k.Id))).OfType<CraftPlan>().OrderByDescending(p => p.Expected).ToList();
        return kinds.Count == 0 ? null : kinds[0] with { Kinds = [.. kinds.Where(k => k.ForMercenary == kinds[0].ForMercenary).SelectMany(k => k.Kinds)] };
    }

    // ---- What a craft is made of ----

    /// <summary>
    /// The craft an item she has, or could have, is wanted for: the best magic base for a craft worth making, a jewel, the
    /// colour of its perfect gem, its rune. Null: none, or she has enough of its kind.
    /// </summary>
    /// <param name="item">The item, hers, on the ground or in a shop.</param>
    /// <param name="items">What she has.</param>
    public CraftPlan? For(Item item, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(item);
        ArgumentNullException.ThrowIfNull(items);
        var plans = _plans;
        if (plans.Count == 0)
            return null;
        if (IsJewel(item))
            return items.Count(i => i.Id != item.Id && IsOwned(i) && IsJewel(i) && (!IsOwned(item) || i.Id.Value < item.Id.Value)) < JewelsKept ? plans[0] : null;
        if (CubeRecipes.IsGem(item.Class))
            return plans.FirstOrDefault(p => IsColourOf(item.Class, p.Recipe.Gem));
        // (Of two alike the identified one: the other may be of use itself, and goes into no craft before that is known.)
        return plans.FirstOrDefault(p => Order(p, item) is { } order
            && items.Count(i => i.Id != item.Id && IsOwned(i) && Order(p, i) is { } other && (other < order || (other == order && (!IsOwned(item) || i.Id.Value < item.Id.Value)))) < BasesKept);

        int? Order(CraftPlan plan, Item @base) => 2 * Place(plan, @base) + (@base.IsIdentified ? 0 : 1);
    }

    /// <summary>True for a perfect gem a craft takes, and the two grades below it that three of make it (the lower ones are for the rejuvenations).</summary>
    public bool KeepsGem(ItemId gem) => _plans.Any(p => IsColourOf(gem, p.Recipe.Gem));

    /// <summary>What each craft still lacks of its base, jewel and perfect gem.</summary>
    /// <param name="items">What she has.</param>
    public IEnumerable<(CraftPlan Plan, bool Base, bool Jewel, bool Gem)> Missing(IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var owned = items.Where(IsOwned).ToList();
        return _plans.Select(p => (p, !owned.Exists(i => Place(p, i) is not null), !owned.Exists(IsJewel), SpareGems(owned, p.Recipe.Gem) < 1)).Where(m => m.Item2 || m.Item3 || m.Item4);
    }

    /// <summary>The magic item among a shop's <paramref name="goods"/> that is all the best craft still lacks; null: none is.</summary>
    /// <param name="goods">What the shop has.</param>
    /// <param name="items">What she has.</param>
    public (CraftPlan Plan, Item Base)? LastMissing(IReadOnlyList<Item> goods, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(goods);
        foreach (var (plan, _, _, _) in Missing(items).Where(m => m is { Base: true, Jewel: false, Gem: false }))
        {
            if (goods.Where(g => Place(plan, g) is not null).MinBy(g => Place(plan, g)) is { } item)
                return (plan, item);
        }

        return null;
    }

    /// <summary>The best craft whose ingredients she has, none of them wanted for anything better (<paramref name="isFree"/>); null: none.</summary>
    /// <param name="isFree">Tells whether a base or a jewel may go into a craft.</param>
    public CraftSet? Ready(Func<Item, bool> isFree)
    {
        ArgumentNullException.ThrowIfNull(isFree);
        var items = _reader.ReadInventory().Items;
        var owned = items.Where(IsOwned).OrderBy(i => i.Location == ItemLocation.Inventory ? 0 : 1).ToList();
        if (_plans.Count == 0 || owned.Find(i => IsJewel(i) && isFree(i)) is not { } jewel)
            return null;
        foreach (var plan in _plans)
        {
            if (SpareRunes(items, plan.Recipe.Rune) > 0 && SpareGems(owned, plan.Recipe.Gem) > 0
                && owned.Where(i => i.IsIdentified && Place(plan, i) is not null && isFree(i)).MinBy(i => Place(plan, i)) is { } @base)
                return new CraftSet(plan, @base, jewel, owned.First(i => i.Class == plan.Recipe.Rune), owned.First(i => i.Class == plan.Recipe.Gem));
        }

        return null;
    }

    // Where a magic item stands among the kinds a craft is worth making in (0 the best); null: it is no base for it.
    private int? Place(CraftPlan plan, Item item)
    {
        if (!_data.CraftRecipes.Takes(plan.Recipe, item) || item.IsQuestItem)
            return null;
        for (var n = 0; n < plan.Kinds.Count; n++)
        {
            if (plan.Kinds[n].Id == item.Class)
                return n;
        }

        return null;
    }

    // (A magic or rare one: no Rainbow Facet.)
    private bool IsJewel(Item item) => item.Quality is ItemQuality.Magic or ItemQuality.Rare && _data.CraftRecipes.IsJewel(item);

    // (The grades of a colour follow one another, chipped to perfect.)
    private static bool IsColourOf(ItemId gem, ItemId perfect) => gem <= perfect && gem >= perfect - 2;

    private static bool IsOwned(Item item) => item.Location is ItemLocation.Inventory or ItemLocation.Stash or ItemLocation.StackedStash;

    // The perfect gems of a kind beside the one a base's sockets wait for.
    private int SpareGems(IReadOnlyList<Item> owned, ItemId gem) => owned.Count(i => i.Class == gem) - (_runewords.KeepsGem(gem) ? 1 : 0);

    // The runes of a kind beside those of the runewords aimed at and of the socket recipes their bases wait for.
    private int SpareRunes(IReadOnlyList<Item> items, ItemId rune)
    {
        var owned = _runewords.OwnedRunes(items).GetValueOrDefault(rune);
        if (owned == 0)
            return 0;
        var wanted = _runewords.Wanted();
        var aimed = wanted.Where(p => !p.ForMercenary).Take(1).Concat(wanted.Where(p => p.ForMercenary).Take(1));
        return owned - aimed.Sum(p => p.Runeword.Runes.Count(r => r == rune))
               - SocketRules.Recipes.Where(r => _runewords.KeepsGem(r.Gem)).Sum(r => (r.First == rune ? 1 : 0) + (r.Second == rune ? 1 : 0));
    }

    // Who a craft may be for, and what it is weighed against: the pieces of the two best outfits, and the charms.
    private sealed record Wearers(MainPlayer Player, Monster? Mercenary, IReadOnlyList<Item> Items);

    // (Not all she has: each roll is a question of its own, and 1.3 ms each with a full stash, thousands of them, would be
    // many town visits at a tenth of a second each. 0.2 ms with the best pieces alone.)
    private Wearers Worn(IReadOnlyList<Item> items)
    {
        var player = _player();
        var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        IEnumerable<Item> pieces = _outfits.Best(player, items).Pieces;
        if (mercenary is not null)
            pieces = pieces.Concat(_outfits.BestForMercenary(mercenary, player, items).Pieces);
        return new Wearers(player, mercenary, [.. pieces.Concat(items.Where(i => i.Location == ItemLocation.Inventory && CharmRules.IsCharm(_data, i))).DistinctBy(i => i.Id)]);
    }

    private string Words(CraftRecipe recipe) =>
        $"a magic {(_data.FindItem(recipe.Base)?.Name ?? _data.CraftRecipes.Bases(recipe).FirstOrDefault()?.Name ?? recipe.Base)}, a jewel, {NameOf(recipe.Rune)} and {NameOf(recipe.Gem)}";

    private string NameOf(ItemId item) => _data.Items.Find(item)?.Name ?? item.ToString();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
