using System.Collections.Immutable;
using D2Dotnet.Automation.World;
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

    // What one craft in each of the kinds adds on average.
    internal IReadOnlyList<double> KindsAdd { get; init; } = [Chance * Gain];

    // "a Caster Belt", "an Amulet", "Blood Gloves": gloves and boots come in pairs. (The panel's "Crafting a Blood Gloves", 26 December 2026.)
    internal static string One(string name) =>
        IsPair(name) ? name : $"{(name is ['A' or 'E' or 'I' or 'O' or 'U', ..] ? "an" : "a")} {name}";

    private static bool IsPair(string name) => name.EndsWith('s') && !name.EndsWith("ss", StringComparison.Ordinal);

    /// <summary>The bases worth making it in, the best first: "a magic Great Hauberk or Cuirass", "magic Heavy Gloves".</summary>
    public string BaseWords => $"{(Kinds is [{ Name: { } first }, ..] && IsPair(first.Trim()) ? "" : "a ")}magic {string.Join(" or ", Kinds.Take(3).Select(k => k.Name?.Trim()))}";

    /// <summary>The craft as a player would say it: "a Caster Amulet for them", "Blood Gloves for them".</summary>
    public string Words => $"{One(Recipe.Name)} for {(ForMercenary ? "the mercenary" : "them")}";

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
/// by the game's own tables at their level (<see cref="CraftRecipes"/>), each roll asked of the best outfits
/// (<see cref="OutfitPlanner"/>). Only recipes whose rune the character has to spare beside their runewords. The guides' advice is the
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

    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly GearEvaluator _gear;
    private readonly OutfitPlanner _outfits;
    private readonly RunewordPlanner _runewords;
    private readonly Func<MainPlayer> _player;
    private readonly ILogger _logger;
    private readonly Lock _lock = new();
    private Weighed _weighed = new("", ImmutableDictionary<string, CraftPlan?>.Empty);
    private Asked? _asked;
    private volatile IReadOnlyList<CraftPlan> _plans = [];

    /// <summary>The planner over the recipes and the weighing.</summary>
    /// <param name="reader">What is worn and owned.</param>
    /// <param name="data">The recipes and the affixes.</param>
    /// <param name="gear">Who can wear what, and the difficulty.</param>
    /// <param name="outfits">What a piece would add to their best outfit and to the mercenary's.</param>
    /// <param name="runewords">The runes and gems the runewords and their bases' sockets take first.</param>
    /// <param name="player">Them, read anew.</param>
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

    /// <summary>Where the crafts are weighed: beside their play (some seconds of it), unless told otherwise.</summary>
    public TaskScheduler Scheduler { get; init; } = TaskScheduler.Default;

    /// <summary>
    /// Has the crafts weighed for what the character has now, beside their play; what was weighed last counts until then. What is weighed
    /// stays until their level, their points, their best outfit, the mercenary's or what their gear is worth to them changes; a rune
    /// the character has not had before adds its own recipes.
    /// </summary>
    /// <returns>True when <see cref="Plans"/> are of what the character has now; false while they are still worked out.</returns>
    public bool Refresh()
    {
        var items = _reader.ReadInventory().Items;
        // (Without the cube there is no craft; its rolls are not worth working out.)
        if (!items.Any(i => i.Class == ItemId.HoradricCube))
        {
            _plans = [];
            return true;
        }

        var recipes = _data.CraftRecipes.All.Where(r => SpareRunes(items, r.Rune) > 0).ToList();
        var worn = Worn(items);
        if (IsKnown())
            return true;
        Asked? mine = null;
        lock (_lock)
        {
            if (_asked?.For.Key != worn.Key)
                _asked = mine = new Asked(worn, recipes);
        }

        if (mine is not null)
            _ = Task.Factory.StartNew(() => Weigh(mine), CancellationToken.None, TaskCreationOptions.LongRunning, Scheduler);
        return IsKnown();

        bool IsKnown()
        {
            lock (_lock)
            {
                if (_weighed.For != worn.Key || !recipes.TrueForAll(r => _weighed.Plans.ContainsKey(r.Name)))
                    return false;
                _plans = PlansOf(recipes);
                return true;
            }
        }
    }

    // All the recipes asked, each kind of base by its own fixed rolls: the answer does not hang on how busy the machine is.
    private void Weigh(Asked asked)
    {
        Dictionary<string, CraftPlan?> plans = [];
        foreach (var recipe in asked.Recipes)
        {
            lock (_lock)
            {
                // (What the character wears changed meanwhile: that one's answer is the one waited for.)
                if (_asked != asked)
                    return;
                if (_weighed.For == asked.For.Key && _weighed.Plans.ContainsKey(recipe.Name))
                    continue;
            }

            try
            {
                plans[recipe.Name] = Best(recipe, asked.For);
            }
            catch (ObjectDisposedException)
            {
                // The run is over: the provider gone under the work beside the flow (as ResistNeeds', run3719-3721).
                return;
            }
            catch (Exception e) when (e is not AutomationInterruptedException)
            {
                _logger.LogError(e, "What a {Recipe} would add could not be worked out: none is made.", recipe.Name);
                plans[recipe.Name] = null;
            }
        }

        lock (_lock)
        {
            if (_asked != asked)
                return;
            _asked = null;
            _weighed = new Weighed(asked.For.Key, (_weighed.For == asked.For.Key ? _weighed.Plans : ImmutableDictionary<string, CraftPlan?>.Empty).SetItems(plans));
            var before = _plans;
            _plans = PlansOf(asked.Recipes);
            if (!before.Select(p => p.ToString()).SequenceEqual(_plans.Select(p => p.ToString())))
                Log(_logger, _plans.Count == 0 ? "No craft of the Horadric Cube is worth its ingredients now."
                    : $"Crafts worth making in the Horadric Cube: {string.Join("; ", _plans.Select(p => $"{p} of {Words(p)}"))}.");
        }
    }

    private IReadOnlyList<CraftPlan> PlansOf(IEnumerable<CraftRecipe> recipes) =>
        [.. recipes.Select(r => _weighed.Plans.GetValueOrDefault(r.Name)).OfType<CraftPlan>().OrderByDescending(p => p.Expected)];

    // The recipes' best plans (null: not worth making) for who wears what; and what is being weighed.
    private sealed record Weighed(string For, ImmutableDictionary<string, CraftPlan?> Plans);

    private sealed record Asked(Wearers For, IReadOnlyList<CraftRecipe> Recipes);

    /// <summary>
    /// What one craft of <paramref name="recipe"/> in a base of <paramref name="kind"/> adds to what the character or the mercenary can
    /// wear now, beyond what the base itself would without it (a Great Hauberk is better than their old armour as it is); the base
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
        var character = _gear.SlotOf(plain) != GearSlot.None && _gear.CanWear(worn.Player, plain, worn.Trial.Worn);
        var forMercenary = worn.Mercenary is { } merc && _gear.MercenarySlotOf(plain, merc.Class) != GearSlot.None && GearEvaluator.MercenaryCanWear(merc, plain) ? merc : null;
        if (!character && forMercenary is null)
            return null;
        // (Its item level is not read from the game: the least of the difficulty's. The same rolls each time, so that two
        // looks at the same gear give the same answer.)
        var level = _data.SocketRules.LeastItemLevel(worn.Difficulty);
        var random = new Random((int)kind.Id);
        var itself = Adds(plain, kind.RequiredLevel);
        return Measure(Screened) is { } first && first.Expected >= WorthCrafting / 2 && Measure(Measured) is { } plan && plan.Expected >= WorthCrafting ? plan : null;

        CraftPlan? Measure(int rolls)
        {
            var better = _data.CraftRecipes.Rolls(recipe, kind, worn.Player.Level, level, rolls, random)
                .Select((r, n) => Adds(r.Item with { Id = new UnitId(Made.Value - (uint)n) }, r.RequiredLevel))
                .Select(g => (Character: g.Character - itself.Character, Mercenary: g.Mercenary - itself.Mercenary)).Where(g => Math.Max(g.Character, g.Mercenary) >= Better).ToList();
            return better.Count == 0 ? null
                : new CraftPlan(recipe, [kind], (double)better.Count / rolls, better.Average(g => Math.Max(g.Character, g.Mercenary)), better.Count(g => g.Mercenary > g.Character) * 2 > better.Count);
        }

        (double Character, double Mercenary) Adds(Item piece, int requiredLevel) =>
            (character && worn.Player.Level >= requiredLevel ? worn.Trial.Character(piece) : 0,
             forMercenary is not null && (forMercenary.GetStat(StatId.Level) ?? int.MaxValue) >= requiredLevel ? worn.Trial.Mercenary(piece) : 0);
    }

    // A recipe's best kind of base, with the others worth nearly as much: the ring or the belt at hand is as good.
    private CraftPlan? Best(CraftRecipe recipe, Wearers worn)
    {
        var kinds = _data.CraftRecipes.Bases(recipe).Select(k => Weigh(recipe, k, worn)).OfType<CraftPlan>().OrderByDescending(p => p.Expected).ToList();
        return kinds.Count == 0 ? null : kinds[0] with { Kinds = [.. kinds.Where(k => k.ForMercenary == kinds[0].ForMercenary).SelectMany(k => k.Kinds)], KindsAdd = [.. kinds.Where(k => k.ForMercenary == kinds[0].ForMercenary).Select(k => k.Expected)] };
    }

    // ---- What a craft is made of ----

    /// <summary>
    /// The craft an item the character has, or could have, is wanted for: the best magic base for a craft worth making, a jewel, the
    /// colour of its perfect gem, its rune. Null: none, or the character has enough of its kind.
    /// </summary>
    /// <param name="item">The item, theirs, on the ground or in a shop.</param>
    /// <param name="items">What the character has.</param>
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

    /// <summary>
    /// Whether <paramref name="item"/> could go into a craft while none was weighed yet, as after a start: what the crafts want is not known then.
    /// </summary>
    /// <param name="item">The item, theirs.</param>
    /// <param name="items">What the character has.</param>
    // (The magic Sharkskin Belt put aside for a Caster Belt, sold six seconds before a bot just started had the Caster Belt on its list again; run4565 03:02:43-03:02:52,
    // 31 December 2026.)
    internal bool MayYetWant(Item item, IReadOnlyList<Item> items)
    {
        lock (_lock)
        {
            if (_weighed.For.Length > 0)
                return false;
        }

        return IsOwned(item) && items.Any(i => i.Class == ItemId.HoradricCube) && _data.CraftRecipes.All.Any(r => SpareRunes(items, r.Rune) > 0 && _data.CraftRecipes.Takes(r, item));
    }

    /// <summary>True for a perfect gem a craft takes, and the two grades below it that three of make it (the lower ones are for the rejuvenations).</summary>
    public bool KeepsGem(ItemId gem) => _plans.Any(p => IsColourOf(gem, p.Recipe.Gem));

    /// <summary>What each craft still lacks of its base, jewel and perfect gem.</summary>
    /// <param name="items">What the character has.</param>
    public IEnumerable<(CraftPlan Plan, bool Base, bool Jewel, bool Gem)> Missing(IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var owned = items.Where(IsOwned).ToList();
        return _plans.Select(p => (p, !owned.Exists(i => MayTake(p, i, items)), !owned.Exists(IsJewel), SpareGems(owned, p.Recipe.Gem) < 1)).Where(m => m.Item2 || m.Item3 || m.Item4);
    }

    /// <summary>The magic item among a shop's <paramref name="goods"/> that is all the best craft still lacks; null: none is.</summary>
    /// <param name="goods">What the shop has.</param>
    /// <param name="items">What the character has.</param>
    public (CraftPlan Plan, Item Base)? LastMissing(IReadOnlyList<Item> goods, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(goods);
        foreach (var (plan, _, _, _) in Missing(items).Where(m => m is { Base: true, Jewel: false, Gem: false }))
        {
            if (goods.Where(g => MayTake(plan, g, items)).MinBy(g => Place(plan, g)) is { } item)
                return (plan, item);
        }

        return null;
    }

    /// <summary>The best craft whose ingredients the character has, none of them wanted for anything better (<paramref name="isFree"/>); null: none.</summary>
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
                && owned.Where(i => i.IsIdentified && MayTake(plan, i, items) && isFree(i)).MinBy(i => Place(plan, i)) is { } @base)
                return new CraftSet(plan, @base, jewel, owned.First(i => i.Class == plan.Recipe.Rune), owned.First(i => i.Class == plan.Recipe.Gem));
        }

        return null;
    }

    // Whether the craft may be made in this base now. One in hand beats a better kind that may be long in coming; but the only rune
    // or the only gem is left for the better kind, where that adds a whole craft's worth more.
    private bool MayTake(CraftPlan plan, Item item, IReadOnlyList<Item> items)
    {
        if (Place(plan, item) is not { } place)
            return false;
        return plan.KindsAdd[0] - plan.KindsAdd[place] < WorthCrafting
               || (SpareRunes(items, plan.Recipe.Rune) > 1 && PerfectGemsToCome([.. items.Where(IsOwned)], plan.Recipe.Gem) > 1);
    }

    // The perfect gems of a colour the character has and can combine (three of a grade make one of the next), beside the one a base's sockets wait for.
    private int PerfectGemsToCome(IReadOnlyList<Item> owned, ItemId gem)
    {
        int Of(ItemId grade) => owned.Count(i => i.Class == grade);
        return Of(gem) + (Of(gem - 1) + Of(gem - 2) / 3) / 3 - (_runewords.KeepsGem(gem) ? 1 : 0);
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

    // (The shared pages counted: 23 jewels lay there, 19 December 2026, while three were wanted and more were picked up.)
    private static bool IsOwned(Item item) => item.IsOwned;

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

    // Who a craft may be for, where, and what a piece would add to what they have now.
    private sealed record Wearers(string Key, MainPlayer Player, Monster? Mercenary, Difficulty Difficulty, OutfitTrial Trial);

    private Wearers Worn(IReadOnlyList<Item> items)
    {
        var player = _player();
        var mercenary = _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);
        var trial = _outfits.Trial(player, mercenary, items);
        return new Wearers($"{player.Name} {_gear.Difficulty} {trial.Key}", player, mercenary, _gear.Difficulty, trial);
    }

    // (The kinds worth making it in, not the recipe's plain one: a Safety Body of a Breast Plate was told of where only its elite
    // kind, the Great Hauberk, beats what they wear, and the Breast Plate the character found was rightly sold.)
    private string Words(CraftPlan plan) => $"{plan.BaseWords}, a jewel, {NameOf(plan.Recipe.Rune)} and {NameOf(plan.Recipe.Gem)}";

    private string NameOf(ItemId item) => _data.Items.Find(item)?.Name ?? item.ToString();

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
