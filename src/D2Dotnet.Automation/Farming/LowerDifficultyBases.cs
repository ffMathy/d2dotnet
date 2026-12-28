using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using System.Globalization;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Farming;

/// <summary>What a <see cref="LowerDifficultyBases"/> trip is for: the runeword, and the kinds it is wanted in with what it would add in each.</summary>
/// <param name="Runeword">The runeword their runes make.</param>
/// <param name="Kinds">The base kinds, with the gain (weighed for the difficulty the character plays).</param>
public sealed record BaseTripTarget(RunewordInfo Runeword, IReadOnlyDictionary<ItemId, double> Kinds)
{
    /// <summary>The plain base the character carries already, for Larzuk's sockets in <see cref="Where"/>; null: one is to be bought.</summary>
    public ItemId? Carried { get; init; }

    /// <summary>The difficulty of the trip; null: the one below.</summary>
    public Difficulty? Where { get; init; }

    /// <summary>Whether it is the mercenary's.</summary>
    public bool ForMercenary { get; init; }
}

/// <summary>The ways a plain base gets its sockets on a <see cref="LowerDifficultyBases"/> trip.</summary>
/// <param name="Larzuk">Whether their reward waits in the lower difficulty.</param>
/// <param name="Gems">The perfect gems the character has the recipe's runes for, by kind.</param>
public sealed record SocketWays(bool Larzuk, IReadOnlyDictionary<ItemId, int> Gems);

/// <summary>
/// A base for a runeword of theirs or the mercenary's bought in the shops of the nearest easier difficulty that sell plain gear, when this one's show
/// nothing but magic gear (Nightmare's at level 65): a short game there for the shops only, no quest and no fight, Larzuk's sockets put in when their
/// reward waits there or the cube's, and back. What has the sockets already is taken first; a plain one only while there is a way to give it exactly
/// the sockets wanted (see <see cref="Choose"/>). With a plain base carried for which Larzuk's reward waits in an easier difficulty,
/// the trip is to Larzuk alone.
/// </summary>
public sealed partial class LowerDifficultyBases : IActivity
{
    /// <summary>What the runeword must add to their set for a trip of some minutes.</summary>
    public const double WorthTheTrip = RunewordPlanner.WorthATrip;

    /// <summary>A trip that brought nothing is not made again before this, unless the character has a perfect gem for the cube since.</summary>
    public static readonly TimeSpan Between = TimeSpan.FromHours(2);

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly GameDatabase _data;
    private readonly ShopService _shops;
    private readonly RunewordPlanner _runewords;
    private readonly BaseHunter _hunter;
    private readonly TownServiceRoles _roles;
    private readonly ITraveler _traveler;
    private readonly IWaypointRegistry _waypoints;
    private readonly INewGames _games;
    private readonly IRewardAnvil _anvil;
    private readonly Func<GameUi> _ui;
    private readonly DataFolder? _folder;
    private readonly ILogger _logger;
    private BaseTripTarget? _target;
    private DateTimeOffset _targetAt = DateTimeOffset.MinValue;

    /// <summary>The trips.</summary>
    /// <param name="reader">What the character owns, their gold and the quests of the game the character is in.</param>
    /// <param name="clock">The waits and the time.</param>
    /// <param name="data">What each vendor sells, and the sockets a kind can have.</param>
    /// <param name="shops">The shops opened, their goods, the purchases.</param>
    /// <param name="runewords">What their runes make.</param>
    /// <param name="hunter">The record of what each vendor was seen with.</param>
    /// <param name="roles">Them, the town and the dialogs.</param>
    /// <param name="traveler">The way between the towns.</param>
    /// <param name="waypoints">The acts the character has been in.</param>
    /// <param name="games">The game in the lower difficulty, and the one back.</param>
    /// <param name="anvil">Larzuk's sockets.</param>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="folder">Where the time of the next trip is kept; none: for the run only.</param>
    /// <param name="logger">The log lines.</param>
    public LowerDifficultyBases(GameReader reader, IGameClock clock, GameDatabase data, ShopService shops, RunewordPlanner runewords, BaseHunter hunter,
        TownServiceRoles roles, ITraveler traveler, IWaypointRegistry waypoints, INewGames games, IRewardAnvil anvil, Func<GameUi> ui,
        DataFolder? folder = null, ILogger<LowerDifficultyBases>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(runewords);
        ArgumentNullException.ThrowIfNull(hunter);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(traveler);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(games);
        ArgumentNullException.ThrowIfNull(anvil);
        ArgumentNullException.ThrowIfNull(ui);
        (_reader, _clock, _data, _shops, _runewords, _hunter, _roles, _traveler, _waypoints, _games, _anvil, _ui, _folder) =
            (reader, clock, data, shops, runewords, hunter, roles, traveler, waypoints, games, anvil, ui, folder);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// True while what is done in the game the character is in is lost with it (the seals open in the Chaos Sanctuary): no trip then, which begins
    /// a new one. Null: never.
    /// </summary>
    public Func<bool>? KeepsGame { get; init; }

    /// <summary>What is kept of the rewards waiting in each difficulty, set right on every trip.</summary>
    public WaitingRewards? Rewards { get; init; }

    // (After a trip to Larzuk that came to nothing: not again at once.)
    private DateTimeOffset _larzukNext = DateTimeOffset.MinValue;

    private Difficulty Here => _roles.Act.Act.Difficulty;

    private DateTimeOffset Now => _clock.Time.GetUtcNow();

    /// <inheritdoc/>
    public string Title => _target is { Carried: not null } l ? $"Larzuk's sockets in {l.Where} for {l.Runeword.Name}" : _target is { } t ? $"A base for {t.Runeword.Name} from {t.Where ?? Here - 1}'s shops" : "A base from easier shops";

    /// <inheritdoc/>
    public string LogName => nameof(LowerDifficultyBases);

    /// <inheritdoc/>
    public IReadOnlyList<MonsterId> RewardGivers => [];

    /// <inheritdoc/>
    public int MinimumLevel(ActivityContext context) => 1;

    /// <inheritdoc/>
    public Readiness Readiness(ActivityContext context) => Activities.Readiness.Ready;

    /// <summary>
    /// True in Normal, short of gold, between two trips, with no runeword worth one, a base for it in their bag, or while a shop of
    /// this difficulty may still have a plain one.
    /// </summary>
    public bool IsDone(ActivityContext context)
    {
        // (De Seis's seal open and the way to Diablo begun, and off to Normal for a shield, the seal shut again; run4028 21:40:29, 24 December 2026.)
        if (Here == Difficulty.Normal || KeepsGame?.Invoke() == true)
            return true;
        if (Now - _targetAt > TimeSpan.FromMinutes(2))
            (_target, _targetAt) = (Target(), Now);
        return _target is null;
    }

    private BaseTripTarget? Target()
    {
        if (Now >= _larzukNext && _runewords.ForLarzukBelow() is var (plan, where))
            return new BaseTripTarget(plan.Runeword, new Dictionary<ItemId, double> { [plan.Base.Class] = plan.Gain }) { Carried = plan.Base.Class, Where = where };
        // (Whether the time has come first: what every shop could sell them takes half a second to weigh, two at a run's start, at each choice of what
        // to do next; run4106 17:33:49, 25 December 2026.)
        var (next, hadGem) = Kept();
        if (Now < next && (hadGem || Gems().Count == 0))
            return null;
        // (And whether those shops sell anything plain, before what is wanted is weighed: Hell's character asked it of Nightmare's, whose goods are all
        // magic, for 0.4 to 2.7 s at each choice; run4190-run4192 22:32:46-23:04:56, 26 December 2026.)
        // (Not only the one below: Smoke, +50 to every resistance, waited for an Archon Plate no shop of Hell's or Nightmare's sells plain, while a Quilted Armor
        // of Normal's Act 1 gets its two sockets from the cube five times in six; run4246, 27 December 2026.)
        var level = _roles.Player.Player().Level;
        if (EasierWithPlain(Here, level) is not { } lower)
            return null;
        var inventory = _reader.ReadInventory();
        if (!BaseHunter.WorthTheRound(inventory.Gold + inventory.StashGold.Sum(), savingUp: _roles.Field.Farming)
            || _runewords.Wanted().Where(p => p.Gain >= WorthTheTrip).DistinctBy(p => p.ForMercenary).ToList() is not { Count: > 0 } wanted)
            return null;
        // (The best of theirs and the best of the mercenary's; theirs first.)
        return wanted.OrderBy(p => p.ForMercenary).Select(best => TargetFor(best, lower, level, inventory, next, hadGem)).FirstOrDefault(t => t is not null);
    }

    private BaseTripTarget? TargetFor(RunewordPlan best, Difficulty lower, int level, Inventory inventory, DateTimeOffset next, bool hadGem)
    {
        var sockets = best.Runeword.Runes.Count;
        var vendors = Vendors(anyTown: true);
        var kinds = vendors.SelectMany(v => _data.ShopSupply.SoldBy(v.Vendor, lower).Where(k => MayHaveSockets(_data, k, lower, v.Act, level, sockets))).DistinctBy(k => k.Id)
            .Select(k => _runewords.BestFor(RunewordPlanner.Planned(k, sockets))).OfType<RunewordPlan>()
            .Where(p => p.Runeword == best.Runeword && p.ForMercenary == best.ForMercenary && p.Gain >= WorthTheTrip).ToDictionary(p => p.Base.Class, p => p.Gain);
        var carried = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && RunewordPlanner.IsPlain(i));
        if (kinds.Count == 0 || _runewords.BestFor(carried).Exists(p => p.Runeword == best.Runeword)
            || vendors.Any(v => _hunter.Goods.SellsPlain(v.Vendor, Here)
                && _data.ShopSupply.SoldBy(v.Vendor, Here).Any(k => _hunter.Goods.MayHave(v.Vendor, Here, k.Id, sockets) && kinds.ContainsKey(k.Id))))
            return null;
        return Now >= next || !hadGem && HasGem(kinds.Keys) ? new BaseTripTarget(best.Runeword, kinds) { Where = lower, ForMercenary = best.ForMercenary } : null;
    }

    private bool HasGem(IEnumerable<ItemId> kinds) => kinds.Any(k => _data.Items.Find(k) is { } kind && _data.SocketRules.RecipeFor(kind) is { } recipe && Gems().ContainsKey(recipe.Gem));

    private Dictionary<ItemId, int> Gems() => _reader.ReadInventory().Items
        .Where(i => i.IsOwned && SocketRules.Recipes.Any(r => r.Gem == i.Class))
        .GroupBy(i => i.Class).Select(g => (Gem: g.Key, Times: Times(g.Key, g.Count()))).Where(g => g.Times > 0).ToDictionary(g => g.Gem, g => g.Times);

    // How many of so many gems have their recipe's two runes with them, had or made in the cube.
    private int Times(ItemId gem, int gems)
    {
        var recipe = SocketRules.Recipes.First(r => r.Gem == gem);
        return Enumerable.Range(1, gems).TakeWhile(n => _runewords.StepsFor(recipe, n) is not null).Count();
    }

    // The vendors of gear in the towns the character has reached (or in any).
    private List<(AreaId Town, ActId Act, MonsterId Vendor)> Vendors(bool anyTown) => TownNpcs.All.Where(t => anyTown || _waypoints.HasBeenInAct(t.Act, _roles.Act.Act.Act))
        .SelectMany(t => t.GearShops.Select(v => (t.Town, t.Act, v))).ToList();

    /// <summary>
    /// The item level of a shop's goods: their level and five more, in Normal at most 12, 20, 28, 36 and 45 by act.
    /// </summary>
    // (https://classic.battle.net/diablo2exp/basics/vendors.shtml and the item generation guides agree; the game's memory does not
    // show an item's level.)
    public static int ShopItemLevel(Difficulty difficulty, ActId act, int level) =>
        difficulty == Difficulty.Normal ? Math.Min(level + 5, act switch { ActId.Act1 => 12, ActId.Act2 => 20, ActId.Act3 => 28, ActId.Act4 => 36, _ => 45 }) : level + 5;

    /// <summary>
    /// Whether a shop's goods of <paramref name="kind"/> can be plain and have <paramref name="sockets"/> at all, by the item level of that act's
    /// shops: made with them, by Larzuk or by the cube.
    /// </summary>
    // (Fara's Broad Swords in Normal are of item level 20, which has room for three: Act 2 was loaded to ask for one with four, 25 s for nothing;
    // run4107 17:54:10-17:54:38, 25 December 2026.)
    // (And from item level 25 on every one is magic: Asheara, Halbu and Larzuk in Normal were asked for a Broad Sword or a Full Plate Mail none of
    // them can have, 75 s a trip, twelve times and more; run4130 01:24:35, 26 December 2026.)
    internal static bool MayHaveSockets(GameDatabase data, ItemInfo kind, Difficulty difficulty, ActId act, int level, int sockets) =>
        ShopItemLevel(difficulty, act, level) is < AllMagicFrom and var itemLevel && data.SocketRules.Cap(kind, itemLevel) >= sockets;

    /// <summary>Whether any act's shops sell plain weapons and armour in <paramref name="difficulty"/> to a character of <paramref name="level"/>.</summary>
    internal static bool AnyPlain(Difficulty difficulty, int level) => TownNpcs.All.Any(t => ShopItemLevel(difficulty, t.Act, level) < AllMagicFrom);

    /// <summary>The nearest difficulty easier than <paramref name="here"/> whose shops sell plain gear to a character of <paramref name="level"/>; null: none.</summary>
    internal static Difficulty? EasierWithPlain(Difficulty here, int level)
    {
        for (var easier = here - 1; easier >= Difficulty.Normal; easier--)
            if (AnyPlain(easier, level))
                return easier;
        return null;
    }

    /// <summary>The item level from which every weapon and piece of armour in a shop is magic.</summary>
    // (diablo2.diablowiki.net, Socket: "all ilvl>=25 items will spawn with magic quality"; and of the goods counted in shop-sockets.txt, none of some 58,000
    // in Nightmare's and Hell's shops was plain, nor of 13,900 in those of Normal's Acts 4 and 5.)
    internal const int AllMagicFrom = 25;

    /// <summary>
    /// What to buy of a shop's goods for <paramref name="target"/>: the best one that has its sockets already; else plain ones,
    /// as many as there are ways to give them exactly those: one for Larzuk (they give the most the item can have), and one
    /// for each perfect gem whose recipe gives them at even odds.
    /// </summary>
    /// <param name="data">The sockets each kind can have.</param>
    /// <param name="target">The runeword and its kinds.</param>
    /// <param name="goods">The shop's goods.</param>
    /// <param name="itemLevel">The goods' item level (see <see cref="ShopItemLevel"/>).</param>
    /// <param name="ways">How a plain one gets sockets.</param>
    public static IReadOnlyList<Item> Choose(GameDatabase data, BaseTripTarget target, IEnumerable<Item> goods, int itemLevel, SocketWays ways)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(ways);
        var sockets = target.Runeword.Runes.Count;
        var fit = goods.Where(g => RunewordPlanner.IsPlain(g) && target.Kinds.ContainsKey(g.Class)).OrderByDescending(g => target.Kinds[g.Class]).ToList();
        if (fit.Find(g => g.GetStat(StatId.NumSockets) == sockets) is { } made)
            return [made];
        var plain = fit.Where(g => !g.IsSocketed && (g.GetStat(StatId.NumSockets) ?? 0) == 0 && g.Info is not null).ToList();
        List<Item> chosen = [];
        if (ways.Larzuk && plain.Find(g => data.SocketRules.Cap(g.Info!, itemLevel) == sockets) is { } forLarzuk)
            chosen.Add(forLarzuk);
        foreach (var (gem, count) in ways.Gems)
        {
            chosen.AddRange(plain.Where(g => g.Quality == ItemQuality.Normal && !chosen.Contains(g) && data.SocketRules.RecipeFor(g.Info!)?.Gem == gem
                && SocketRules.CubeChance(data.SocketRules.Cap(g.Info!, itemLevel), sockets) >= RunewordPlanner.LeastCubeChance).Take(count));
        }

        return chosen;
    }

    /// <summary>The trip: a game in the difficulty below, its shops, Larzuk when their reward waits, and a game in this one again.</summary>
    public Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return RunCore(context, cancellationToken);
    }

    /// <summary>The trip's checkpoints (.claude/rules/flow-and-interrupts.md); the one from DI shares the panel's tree.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private StepScope? _steps;

    private async Task RunCore(ActivityContext context, CancellationToken cancellationToken)
    {
        if (_target is not { } target || Here == Difficulty.Normal)
            return;
        var (home, lower) = (Here, target.Where ?? Here - 1);
        _targetAt = DateTimeOffset.MinValue;
        if (target.Carried is { } carried)
        {
            _larzukNext = Now + Between;
            var kind = _data.Items.Find(carried)?.Name?.Trim() ?? carried.ToString();
            Log(_logger, $"To {lower} with the {kind}: Larzuk's sockets wait there, and make it the base of {target.Runeword.Name} ({target.Kinds[carried]:+0}).");
            using var why = context.Reporter.Because($"Larzuk's sockets wait in {lower}, and the {kind} needs them for {target.Runeword.Name}");
            if (!await InTheBagAsync(carried, cancellationToken).ConfigureAwait(false))
            {
                Log(_logger, $"The {kind} is not to be taken out of the stash: no trip to Larzuk.");
                return;
            }

            await ThereAndBackAsync(home, lower, () => LarzukAsync(carried, target, lower, cancellationToken), cancellationToken).ConfigureAwait(false);
            return;
        }

        Keep(Now + Between, HasGem(target.Kinds.Keys));
        Log(_logger, $"The shops of {home} have only magic gear for them: to {lower}'s for a base for {target.Runeword.Name} "
                     + $"({string.Join(", ", target.Kinds.OrderByDescending(k => k.Value).Select(k => $"{_data.Items.Find(k.Key)?.Name?.Trim()} {k.Value:+0}"))}).");
        using var reason = context.Reporter.Because($"{home}'s shops have only magic gear, and {target.Runeword.Name} needs a plain base: {lower}'s shops have those");
        await ThereAndBackAsync(home, lower, () => ShopCore(target, lower, cancellationToken), cancellationToken).ConfigureAwait(false);
    }

    // The base in the bag, out of the stash if it lies there, with what else is carried parked for its room.
    private async Task<bool> InTheBagAsync(ItemId kind, CancellationToken cancellationToken)
    {
        bool Fits(Item i) => i.Class == kind && RunewordPlanner.IsPlain(i) && !i.IsSocketed;
        if (Carried().Exists(Fits))
            return true;
        return _reader.ReadInventory().Items.FirstOrDefault(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && Fits(i)) is { } away
            && await _roles.Bus.InvokeAsync<bool>(new ParkInStash([away], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false)
            && await _roles.Bus.InvokeAsync<bool>(new TakeFromStash([away], "for Larzuk's sockets"), cancellationToken).ConfigureAwait(false);
    }

    private Task ThereAndBackAsync(Difficulty home, Difficulty lower, Func<Task> there, CancellationToken cancellationToken) =>
        _games.ThereAndBackAsync(_reader, Steps, home, lower, there, cancellationToken);

    // The carried base onto Larzuk's anvil. What waits there is kept anew before and after: a memory of a reward that is gone sends nobody twice.
    private async Task LarzukAsync(ItemId kind, BaseTripTarget target, Difficulty difficulty, CancellationToken cancellationToken)
    {
        KeepWaiting(difficulty);
        if (!LarzukWaits())
        {
            Log(_logger, $"Larzuk's sockets do not wait in {difficulty} after all.");
            // (That is kept now: where they wait besides is asked at once. Those of Nightmare waited behind an old note of Normal's, run4323 07:16:40.)
            _larzukNext = DateTimeOffset.MinValue;
            return;
        }

        if (Carried().Find(i => i.Class == kind && RunewordPlanner.IsPlain(i) && !i.IsSocketed) is not { } forThem)
        {
            Log(_logger, "The base for Larzuk is not in the bag.");
            return;
        }

        KeepWaiting(difficulty, await SocketsAsync(forThem, target, cancellationToken).ConfigureAwait(false));
    }

    private async Task<bool> SocketsAsync(Item forThem, BaseTripTarget target, CancellationToken cancellationToken)
    {
        await _roles.Bus.InvokeAsync(new Navigation.TravelTo(AreaId.Harrogath), cancellationToken).ConfigureAwait(false);
        await Steps.MarkAsync($"Larzuk's sockets in the {forThem.Info?.Name?.Trim()}", cancellationToken).ConfigureAwait(false);
        var given = await _anvil.AnvilAsync(QuestId.Act5SiegeOnHarrogath, MonsterId.Larzuk, "Larzuk's sockets", i => i.Id == forThem.Id, cancellationToken).ConfigureAwait(false);
        Log(_logger, given ? $"Larzuk put sockets in the {forThem.Info?.Name?.Trim()} for {target.Runeword.Name}." : "Larzuk took no base.");
        _roles.Proof.Proof("Larzuk's sockets");
        return given;
    }

    private bool LarzukWaits() => (_reader.ReadQuests().GetValueOrDefault(QuestId.Act5SiegeOnHarrogath) & QuestStatus.RewardPending) != 0;

    private void KeepWaiting(Difficulty difficulty, bool larzukGave = false) => Rewards?.Keep(difficulty, Waiting(_reader.ReadQuests(), larzukGave));

    /// <summary>The quests whose reward waits, by <paramref name="quests"/>.</summary>
    /// <param name="quests">The game's quest log.</param>
    /// <param name="larzukGave">Larzuk's sockets were given just now: they wait no more, whatever the log still says.</param>
    // (The log said so a moment after the anvil yet, and the character went to Normal for sockets already in a Kite Shield: 23 s for nothing;
    // run4147 05:17:10 and run4148 05:33:12, 26 December 2026.)
    internal static IReadOnlyList<QuestId> Waiting(IReadOnlyDictionary<QuestId, QuestStatus> quests, bool larzukGave) =>
        [.. TownNpcs.RewardGivers.Keys.Where(q => (quests.GetValueOrDefault(q) & QuestStatus.RewardPending) != 0 && !(larzukGave && q == QuestId.Act5SiegeOnHarrogath))];

    private async Task ShopCore(BaseTripTarget target, Difficulty difficulty, CancellationToken cancellationToken)
    {
        var ways = new SocketWays(LarzukWaits(), Gems());
        var sockets = target.Runeword.Runes.Count;
        var level = _roles.Player.Player().Level;
        // (First where a plain one gets exactly the sockets: in Normal a sword of Act 3 on has room for four, one of Act 1 may not.)
        var towns = Vendors(anyTown: false).Where(v => _data.ShopSupply.SoldBy(v.Vendor, difficulty)
                .Any(k => target.Kinds.ContainsKey(k.Id) && MayHaveSockets(_data, k, difficulty, v.Act, level, sockets)))
            .GroupBy(v => (v.Town, v.Act)).OrderByDescending(t => t.Key.Act is ActId.Act3 or ActId.Act4).ThenBy(t => t.Key.Act).ToList();
        Log(_logger, $"In {difficulty} for {target.Runeword.Name}: Larzuk's sockets {(ways.Larzuk ? "wait" : "are not to be had")}, {ways.Gems.Values.Sum()} perfect gems for the cube; "
                     + $"asking {string.Join(", ", towns.SelectMany(t => t.Select(v => v.Vendor)))}.");
        var budget = BaseHunter.ShopBudget(_shops.Purse());
        var ui = _ui();
        // (Room for the biggest of them first: with a bag of charms nothing would be bought.)
        if (target.Kinds.Keys.Select(k => _data.Items.Find(k)).OfType<ItemInfo>().MaxBy(k => k.InventoryWidth * k.InventoryHeight) is { } biggest
            && !InventoryRoom.Fits(Carried(), biggest.InventoryWidth, biggest.InventoryHeight))
        {
            await _roles.Bus.InvokeAsync<bool>(new ParkInStash([RunewordPlanner.Planned(biggest, 0)], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false);
        }

        foreach (var town in towns)
        {
            await _roles.Bus.InvokeAsync(new Navigation.TravelTo(town.Key.Town), cancellationToken).ConfigureAwait(false);
            foreach (var (_, act, vendor) in town)
            {
                await Steps.MarkAsync($"looking for a base for {target.Runeword.Name} at {_data.Localization[vendor] ?? vendor.ToString()}'s", cancellationToken).ConfigureAwait(false);
                var open = vendor == ShopService.PotionVendor(town.Key.Town)
                    ? await _shops.OpenPotionShopAsync(ui, vendor, cancellationToken).ConfigureAwait(false)
                    : await _shops.OpenTradeAsync(vendor, cancellationToken).ConfigureAwait(false);
                if (!open)
                    continue;
                var before = Carried();
                List<ItemId> bought = [];
                try
                {
                    await _shops.On(ui).ShownAsync("LowerDifficultyBases", cancellationToken).ConfigureAwait(false);
                    var goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
                    if (_hunter.Mover is { } mover)
                        await mover.ReserveInBagAsync(ui, cancellationToken).ConfigureAwait(false);
                    var fit = goods.Where(g => target.Kinds.ContainsKey(g.Class)).ToList();
                    Log(_logger, $"{vendor}'s shop in {difficulty}: {goods.Count(RunewordPlanner.IsPlain)} of {goods.Count} goods not magic; of the kinds wanted "
                                 + (fit.Count == 0 ? "none." : $"{string.Join(", ", fit.Select(g => $"{g.Quality} {g.Info?.Name?.Trim()} with {g.GetStat(StatId.NumSockets) ?? 0} sockets"))}."));
                    foreach (var good in Choose(_data, target, goods, ShopItemLevel(difficulty, act, level), ways))
                    {
                        _runewords.RememberSockets(good);
                        if (!InventoryRoom.Fits(Carried(), good.Info?.InventoryWidth ?? 1, good.Info?.InventoryHeight ?? 1))
                            Log(_logger, $"No room in the bag for the {good.Info?.Name?.Trim()} of {target.Runeword.Name}: not bought.");
                        else if (await _shops.BuyThisAsync(ui, good, budget, cancellationToken).ConfigureAwait(false))
                            bought.Add(good.Class);
                    }
                }
                finally
                {
                    await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                }

                if (bought.Count == 0)
                    continue;
                _roles.Proof.Proof($"a base for {target.Runeword.Name} bought");
                var mine = Carried().Where(i => bought.Contains(i.Class) && before.TrueForAll(b => b.Id != i.Id)).ToList();
                if (ways.Larzuk && mine.Find(i => !i.IsSocketed && _data.SocketRules.Cap(i.Info!, ShopItemLevel(difficulty, act, level)) == sockets) is { } forThem)
                {
                    KeepWaiting(difficulty, await SocketsAsync(forThem, target, cancellationToken).ConfigureAwait(false));
                }

                // The cube's sockets here and now: back home a base counts by the item levels of what is found there, and has more sockets than wanted.
                foreach (var plain in mine)
                    if (CubePlan(target, plain, ShopItemLevel(difficulty, act, level)) is { } plan
                        && (Carried().Find(i => i.Id == plain.Id) is not { IsSocketed: false }
                            || await _roles.Bus.InvokeAsync<bool>(new SocketInCube(plan), cancellationToken).ConfigureAwait(false)
                                && Carried().Exists(i => i.Class == plain.Class && i.GetStat(StatId.NumSockets) == sockets)))
                        break;
                return;
            }
        }

        Log(_logger, $"No base for {target.Runeword.Name} in {difficulty}'s shops that the character could use now.");
    }

    /// <summary>The cube's sockets for a plain <paramref name="base"/> of that item level bought for <paramref name="target"/>; null when it is not at even odds.</summary>
    internal static RunewordPlan? CubePlan(GameDatabase data, BaseTripTarget target, Item @base, int itemLevel) =>
        @base is { IsSocketed: false, Quality: ItemQuality.Normal, Info: { } kind } && data.SocketRules.RecipeFor(kind) is not null
        && SocketRules.CubeChance(data.SocketRules.Cap(kind, itemLevel), target.Runeword.Runes.Count) is >= RunewordPlanner.LeastCubeChance and var chance
            ? new RunewordPlan(target.Runeword, @base, target.Kinds.GetValueOrDefault(@base.Class), target.ForMercenary) { Route = SocketRoute.Cube, Chance = chance } : null;

    private RunewordPlan? CubePlan(BaseTripTarget target, Item @base, int itemLevel) => CubePlan(_data, target, @base, itemLevel);

    private List<Item> Carried() => _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();

    // ---- When the next trip is due, and whether the character had a perfect gem at the last one ----

    private (DateTimeOffset Next, bool HadGem)? _kept;

    private StoreKey Key() => StoreKey.ForCharacterDifficulty("next-base-trip", _reader.ReadMainPlayer()?.Name is { Length: > 0 } character ? character : "unknown", Here);

    private (DateTimeOffset Next, bool HadGem) Kept()
    {
        if (_kept is { } kept)
            return kept;
        var read = (DateTimeOffset.MinValue, false);
        try
        {
            if (_folder is not null && DataFolder.ReadAllLines(_folder.PathOf(Key(), ".txt")) is [var at, var gem, ..]
                && DateTimeOffset.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var next))
                read = (next, gem == "gem");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }

        _kept = read;
        return read;
    }

    private void Keep(DateTimeOffset next, bool hadGem)
    {
        _kept = (next, hadGem);
        try
        {
            if (_folder is not null)
                DataFolder.WriteAllLines(_folder.PathOf(Key(), ".txt"), [next.ToString("O", CultureInfo.InvariantCulture), hadGem ? "gem" : "no gem"]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
