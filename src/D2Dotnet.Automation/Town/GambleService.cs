using System.Collections.Immutable;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

/// <summary>When and how long the character gambles (<see cref="GambleService"/>).</summary>
public sealed record GamblingOptions
{
    /// <summary>
    /// The gold never gambled away: the character gambles only above it, and stops when the next gamble would take them below it.
    /// (The user's rule: gambling while the character has more than a million.)
    /// </summary>
    public int KeepGold { get; init; } = 1_000_000;

    /// <summary>
    /// How long one visit may gamble. A gamble takes about 1.3 s (the price read from the tooltip, 0.25 to 0.65 s; the
    /// game's 0.6 s between purchases; the payment seen), so 20 s is some fifteen gambles, about a million gold at 50,000 to
    /// 90,000 a ring, an amulet or a circlet: as much as one visit spends well, and a third of what a visit's chores take.
    /// </summary>
    public TimeSpan MaxTimePerVisit { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>How often the gambler's goods are drawn again (the gamble panel closed and opened) for want of anything worth a gamble.</summary>
    public int MaxRedraws { get; init; } = 2;
}

/// <summary>
/// Gambling at the act's gambler (Gheed, Elzix, Alkor, Jamella, Anya) while the character has gold to spare: rings, amulets and
/// circlets for a slot where what the character wears is not a unique, a set item or a runeword.
/// </summary>
/// <remarks>
/// <para>The rule, from the guides: a gamble's quality is drawn at fixed odds whatever their magic find, about 0.05% unique,
/// 0.1% set, 10% rare and the rest magic, so the worth of a gamble is in its affixes, whose item level is their level -5 to
/// +4 (circlets +3, coronets +8, tiaras +13, diadems +18 above that). Rings (50,000 gold) and amulets (63,000) cost the
/// same at every level; the rest grows with their level. Rings, amulets and circlets are the kinds the guides name worth
/// gambling (amulets and circlets for +1 and +2 to their class's skills, rings for rare rolls); weapons and body armour are
/// not. Sources: https://www.invenglobal.com/datalab/articles/15652/gold-guide-diablo-2-resurrected-gambling-affixes
/// (odds, item levels, prices, the levels from which the best affixes come), and the guides it agrees with as found on
/// https://gamerjournalist.com/diablo-2-resurrected-gambling/ and the D2R forums (circlets, coronets, rings and amulets
/// the best gambles; gambling at low levels gold wasted).</para>
/// <para>Which of them the character may wear is the game's tables' (<see cref="IItemEvaluator.CanWear"/>), for every class; what
/// the character wears and whether a slot can gain is their gear's. Each gamble's item then goes through the usual rules: identified,
/// worn when better, kept when wanted, sold when not.</para>
/// </remarks>
public sealed partial class GambleService
{
    /// <summary>The kinds worth a gamble, the most worth first: amulets and the circlets (their item level the highest), then rings.</summary>
    public static readonly ImmutableArray<ItemId> WorthGambling =
        [ItemId.Amulet, ItemId.Diadem, ItemId.Tiara, ItemId.Coronet, ItemId.Circlet, ItemId.Ring];

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IItemEvaluator _rules;
    private readonly ShopService _shops;
    private readonly NpcDialog _dialog;
    private readonly MercenaryService _mercenary;
    private readonly TownServiceRoles _roles;
    private readonly GamblingOptions _options;
    private readonly ILogger _logger;
    private readonly IStashPolicy? _stash;

    /// <summary>Gambling through <paramref name="shops"/>.</summary>
    /// <param name="reader">The gold, what the character wears and carries, the gambler's goods.</param>
    /// <param name="clock">The time each visit may take.</param>
    /// <param name="rules">What slot an item takes and whether the character can wear it.</param>
    /// <param name="shops">The purse and the purchases.</param>
    /// <param name="dialog">The gambler's menu, where Gamble is.</param>
    /// <param name="mercenary">Whether a dead mercenary waits for gold: no gamble then.</param>
    /// <param name="roles">Them, the act's town, the dialog closed, the moments pictured.</param>
    /// <param name="options">The gold kept and the time per visit; the defaults when null.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="stash">What the mercenary wears each item in and what it is worth to them, to gamble for them too; none: for them only.</param>
    public GambleService(GameReader reader, IGameClock clock, IItemEvaluator rules, ShopService shops, NpcDialog dialog, MercenaryService mercenary,
        TownServiceRoles roles, GamblingOptions? options = null, ILogger<GambleService>? logger = null, IStashPolicy? stash = null)
    {
        _stash = stash;
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(shops);
        ArgumentNullException.ThrowIfNull(dialog);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(roles);
        (_reader, _clock, _rules, _shops, _dialog, _mercenary, _roles) = (reader, clock, rules, shops, dialog, mercenary, roles);
        _options = options ?? new GamblingOptions();
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The gold kept, never gambled.</summary>
    public int KeepGold => _options.KeepGold;

    /// <summary>Whether the character gambles with this much gold (carried and stashed): above what is kept, and not while the character saves up for something.</summary>
    public static bool WorthAVisit(int gold, int keepGold, bool savingUp) => !savingUp && gold > keepGold;

    /// <summary>
    /// The row of Gamble in the gambler's menu: under Trade (Talk, Trade, Gamble: Elzix, Alkor, Anya); Gheed, who sells
    /// nothing, and Jamella, who has no Talk row, have it second.
    /// </summary>
    public static int GambleOption(MonsterId gambler) => gambler is MonsterId.Gheed or MonsterId.Jamella ? 1 : 2;

    /// <summary>The gambler as a player names them (Act 5's is Anya).</summary>
    public static string NameOf(MonsterId gambler) => gambler == MonsterId.Drehya ? "Anya" : gambler.ToString();

    /// <summary>What a kind is called in a log line: "a ring", "an amulet", "a diadem".</summary>
    public static string Describe(ItemId kind) => kind == ItemId.Amulet ? "an amulet" : $"a {kind.ToString().ToLowerInvariant()}";

    /// <summary>
    /// Whether a slot can gain from a gamble: empty, or what the character wears there is no unique, set item or runeword (a gamble
    /// is a unique or set item once in some 700: those are not beaten by one). Rings: either of the two hands.
    /// </summary>
    /// <param name="slot">The slot.</param>
    /// <param name="worn">What the character wears in that slot.</param>
    public static bool SlotCanGain(GearSlot slot, IReadOnlyList<Item> worn)
    {
        ArgumentNullException.ThrowIfNull(worn);
        if (slot == GearSlot.None)
            return false;
        var hands = slot == GearSlot.Ring ? 2 : 1;
        return worn.Count < hands || worn.Any(w => !IsTreasure(w));
    }

    private static bool IsTreasure(Item item) => item.IsRuneword || item.Quality is ItemQuality.Unique or ItemQuality.Set;

    /// <summary>
    /// The gambler's goods worth a gamble for them, the most worth first: the kinds of <see cref="WorthGambling"/> the character can
    /// wear, for a slot that can gain (<see cref="SlotCanGain"/>).
    /// </summary>
    /// <param name="rules">The slot of an item and whether the character may wear it (the game's tables: any class).</param>
    /// <param name="player">Them.</param>
    /// <param name="equipped">What the character wears.</param>
    /// <param name="goods">The gambler's goods.</param>
    public static IReadOnlyList<Item> Choose(IItemEvaluator rules, MainPlayer player, IReadOnlyList<Item> equipped, IEnumerable<Item> goods)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(equipped);
        ArgumentNullException.ThrowIfNull(goods);
        return [.. goods.Where(g => WorthGambling.Contains(g.Class) && rules.CanWear(player, g)
                                 && rules.SlotOf(g) is var slot && SlotCanGain(slot, [.. equipped.Where(e => rules.SlotOf(e) == slot)]))
            .OrderBy(g => WorthGambling.IndexOf(g.Class))];
    }

    /// <summary>
    /// The gambler's goods worth a gamble for the mercenary, the most worth first: a base for their slots (helm, armour, theirs
    /// hireling's weapon, the iron wolf's shield) that they can wear, for a slot that can gain (<see cref="SlotCanGain"/>),
    /// whose plain base is already worth what they wear there, so any magic, rare or unique roll on it (leech, resistances,
    /// life) is an upgrade. (They die without leech and resistances in Nightmare: invenglobal.com/articles/15240; their slots
    /// by hireling: maxroll.gg/d2/resources/mercenary.)
    /// </summary>
    /// <param name="rules">Their slot of an item and its worth to them (the gear evaluator's mercenary weighing).</param>
    /// <param name="mercenary">Them, alive.</param>
    /// <param name="wears">What they wear.</param>
    /// <param name="goods">The gambler's goods.</param>
    public static IReadOnlyList<Item> ChooseForMercenary(IStashPolicy rules, Monster mercenary, IReadOnlyList<Item> wears, IEnumerable<Item> goods)
    {
        ArgumentNullException.ThrowIfNull(rules);
        ArgumentNullException.ThrowIfNull(mercenary);
        ArgumentNullException.ThrowIfNull(wears);
        ArgumentNullException.ThrowIfNull(goods);
        double WornScore(GearSlot slot) => wears.Where(w => rules.MercenarySlotOf(w, mercenary.Class) == slot).Select(w => rules.MercenaryScore(w) ?? 0).DefaultIfEmpty(0).Max();
        return [.. goods.Select(g => (Goods: g, Slot: rules.MercenarySlotOf(g, mercenary.Class), Score: rules.MercenaryScore(g) ?? 0))
            .Where(g => g.Slot != GearSlot.None && GearEvaluator.MercenaryCanWear(mercenary, g.Goods)
                        && SlotCanGain(g.Slot, [.. wears.Where(w => rules.MercenarySlotOf(w, mercenary.Class) == g.Slot)])
                        && g.Score >= WornScore(g.Slot))
            .OrderByDescending(g => g.Score - WornScore(g.Slot)).Select(g => g.Goods)];
    }

    /// <summary>
    /// While the character has more than <see cref="GamblingOptions.KeepGold"/> (and saves up for nothing): what pays at the act's
    /// gambler, gambled until the gold, the bag's room or the visit's time (<see cref="GamblingOptions.MaxTimePerVisit"/>)
    /// runs out. True when something was gambled.
    /// </summary>
    /// <param name="ui">The visit's panels' clicks.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task<bool> GambleAsync(GameUi ui, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(ui);
        if (!WorthAVisit(_shops.Purse(), _options.KeepGold, _roles.Field.Farming || _mercenary.WaitsForGold()))
            return false;
        if (TownNpcs.GamblerIn(_roles.Town, _reader.ReadQuests().GetValueOrDefault(QuestId.Act5PrisonOfIce).IsCompleted()) is not { } gambler)
            return false;
        var name = NameOf(gambler);
        var deadline = _clock.Time.GetUtcNow() + _options.MaxTimePerVisit;
        var (count, spent, redraws) = (0, 0, 0);
        try
        {
            while (_clock.Time.GetUtcNow() < deadline && _shops.Purse() > _options.KeepGold)
            {
                if (!_shops.IsOpen() && !await OpenAsync(gambler, cancellationToken).ConfigureAwait(false))
                {
                    _roles.Proof.Failure($"Could not open {name}'s gamble.");
                    break;
                }

                // (The goods come page by page: read until they stop coming, VendorPanel.AllGoodsAsync.)
                var goods = await _shops.AllGoodsAsync(ui, cancellationToken).ConfigureAwait(false);
                var inventory = _reader.ReadInventory().Items;
                var carried = inventory.Where(i => i.Location == ItemLocation.Inventory).ToList();
                var equipped = inventory.Where(i => i.Location == ItemLocation.Equipped).ToList();
                var choice = Choose(_rules, _roles.Player.Player(), equipped, goods).GroupBy(g => KindOf(g.Class)).Select(k => (Kind: k, Draw: Draw(k.First()))).OrderByDescending(k => k.Draw).SelectMany(k => k.Kind).Concat(ForMercenary(inventory, goods))
                    .FirstOrDefault(g => InventoryRoom.FitsKeepingReserve(carried, g.Info?.InventoryWidth ?? 1, g.Info?.InventoryHeight ?? 1));
                if (choice is null)
                {
                    // (Nothing worth it, or no room for it: drawn again by closing and opening the gamble, a few times.)
                    if (++redraws > _options.MaxRedraws || !InventoryRoom.HasReserve(carried))
                        break;
                    await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var before = _shops.Purse();
                var known = inventory.Select(i => i.Id).ToHashSet();
                if (!await _shops.BuyThisAsync(ui, choice, atMost: before - _options.KeepGold, cancellationToken: cancellationToken).ConfigureAwait(false))
                    break;
                var paid = before - _shops.Purse();
                (count, spent) = (count + 1, spent + paid);
                var got = _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Inventory && !known.Contains(i.Id));
                var better = got is not null && got.IsIdentified && _rules.IsUpgrade(got, _roles.Player.Player(), equipped);
                if (got is not null && WorthGambling.Contains(got.Class))
                    _outcomes[KindOf(got.Class)] = (_outcomes.GetValueOrDefault(KindOf(got.Class)).Tries + 1, _outcomes.GetValueOrDefault(KindOf(got.Class)).Better + (better ? 1 : 0));
                var tally = _outcomes.GetValueOrDefault(KindOf(choice.Class));
                Log(_logger, $"Gambling {Describe(choice.Class)} at {name}: {paid:N0} gold" + (got is null ? "." : $"; it is {Quality(got.Quality)}{(better ? ", better than what the character wears" : "")}")
                    + (tally.Tries > 0 ? $" ({tally.Better} of {tally.Tries} so far better)." : "."));
            }
        }
        finally
        {
            await _roles.Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        if (count > 0)
        {
            Log(_logger, $"Gambled {count} at {name} for {spent:N0} gold; {_shops.Purse():N0} left.");
            _roles.Proof.Proof("gambled");
        }

        return count > 0;
    }

    // Which kind is gambled first: the one whose gambles have most often beaten what the character wears, (better + 1) / (tries + 2),
    // so a kind whose slot is already hard to beat (a good amulet) gives way to one that still gains (their rings). Before
    // any gamble every kind is even and the guides' order stands. (The user, 15 December 2026: amulets were always chosen,
    // never rings, though their amulet could hardly be bettered and their rings could. One game's tally, the process's.)
    private readonly Dictionary<ItemId, (int Tries, int Better)> _outcomes = [];

    private static ItemId KindOf(ItemId item) => item is ItemId.Diadem or ItemId.Tiara or ItemId.Coronet ? ItemId.Circlet : item;

    // A weighted draw among the kinds (key = u^(1/odds), Efraimidis and Spirakis): the kind that beats their gear more often
    // comes first more often, but every kind has its turns. (The user, 15 December 2026: "a bit more random between item types".)
    private double Draw(Item goods) => Math.Pow(Random.Shared.NextDouble(), 1 / Odds(goods));

    private double Odds(Item goods) =>
        _outcomes.GetValueOrDefault(KindOf(goods.Class)) is var (tries, better) ? (better + 1.0) / (tries + 2.0) : 0.5;

    // Their gambles, after theirs: while they are alive beside them and the stash's rules are known.
    private IReadOnlyList<Item> ForMercenary(IReadOnlyList<Item> inventory, IReadOnlyList<Item> goods) =>
        _stash is not null && _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0) is { } them
            ? ChooseForMercenary(_stash, them, [.. inventory.Where(i => i.Location == ItemLocation.Mercenary)], goods)
            : [];

    private static string Quality(ItemQuality quality) => quality switch
    {
        ItemQuality.Unique => "unique",
        ItemQuality.Set => "a set item",
        ItemQuality.Rare => "rare",
        ItemQuality.Magic => "magic",
        _ => quality.ToString().ToLowerInvariant(),
    };

    private Task<bool> OpenAsync(MonsterId gambler, CancellationToken cancellationToken) =>
        _dialog.ChooseOptionAsync(gambler, _shops.IsOpen, settle: 1.5, option: GambleOption(gambler), cancellationToken);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
