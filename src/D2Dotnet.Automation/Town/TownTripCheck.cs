using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Stage 33 of docs/architecture.md: the trips to town that the pick-up and the walk start, moved verbatim with their
// comments from the SampleBot: the selling trip IsWanted made for a valuable item with no room (Bot.Loot.cs, with its
// _nextSellingTrip, and Bot.Retreat.cs's SellingTrip), now asked by the LootCollector at the same moment, when the pure
// DefaultPickupPolicy says NeedsRoom; the repairs trip of an exploring walk (Bot.Navigation.cs's RepairTripIfDue, with
// _nextRepairTrip) and the trip for something broken (Bot.Retreat.cs's GoRepairWhenBroken, with _nextBrokenCheck and
// _brokenSentToTown). The times are the clock's TimeProvider (the system's in the bot, so the same as DateTime.UtcNow).
// The selling visit and the gold a repair needs were still the SampleBot's then (the seam ILegacyInteraction).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map (its town) is the IActMap (the ActMapCache),
// the retreat the IWalkState's.
// Stage 69 (step 13): the ILegacyInteraction seam is retired: the no-potion rule is the FieldMode's, the selling visit the
// ITownVisits' (TownVisitProfile.Selling; the Activities.TownTasks, through Lazy) and the gold for repairs the
// RepairService's (as IRepairBudget, through Lazy), as the bot answered.

/// <summary>
/// The trips to town that something seen on the way starts: to sell when a valuable find has no room, for repairs when
/// her gear is nearly or quite broken. Each throws the <see cref="NeedTownException"/> when the trip is the activity's
/// to make, or goes and comes back itself (the selling trip, by town portal).
/// </summary>
public sealed partial class TownTripCheck
{
    private RoutineRunner? _runner;

    /// <summary>Runs its trips when they are not nested in another routine: the one runner from dependency injection; left unset, one of its own.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly FieldMode _field;
    private readonly Lazy<ITownVisits> _visits;
    private readonly Lazy<IRepairBudget> _repairs;
    private readonly GameReader _reader;
    private readonly ITownPortalTrips _portals;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    private DateTime _nextSellingTrip = DateTime.MinValue;

    // What she still carried after the last selling trip: kept, not for sale.
    private HashSet<UnitId> _keptAtLastTrip = [];
    private DateTime _nextRepairTrip = DateTime.MinValue;
    private DateTime _nextBrokenCheck = DateTime.MinValue;
    private readonly HashSet<UnitId> _brokenSentToTown = [];

    /// <summary>The town trips, by town portal through <paramref name="portals"/>.</summary>
    /// <param name="player">Her, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
    /// <param name="act">The act's map (its town).</param>
    /// <param name="walk">The retreat (no trip while retreating).</param>
    /// <param name="field">The no-potion rule (gold farming sells whenever the room runs out).</param>
    /// <param name="visits">The selling visit in town.</param>
    /// <param name="repairs">Whether a repairs trip pays.</param>
    /// <param name="reader">What she carries and wears.</param>
    /// <param name="portals">The portal home and back.</param>
    /// <param name="clock">The times between trips.</param>
    /// <param name="logger">The log lines.</param>
    public TownTripCheck(HeartbeatPlayer player, IActMap act, IWalkState walk, FieldMode field, Lazy<ITownVisits> visits, Lazy<IRepairBudget> repairs, GameReader reader,
        ITownPortalTrips portals, IGameClock clock, ILogger<TownTripCheck>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(visits);
        ArgumentNullException.ThrowIfNull(repairs);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _act, _walk, _reader, _portals, _clock) = (player, act, walk, reader, portals, clock);
        (_field, _visits, _repairs) = (field, visits, repairs);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The levels fought hit and run (<see cref="RetreatOptions.HitAndRunAreas"/>): no selling trip out of one but for a unique or a set item.</summary>
    // (2026-12-14, 09:10:19: out of the Chaos Sanctuary to sell for a plain shield's sake, 23 monsters about, and back among them.)
    public IReadOnlySet<AreaId> BossLevels { get; init; } = new HashSet<AreaId>();

    /// <summary>
    /// The least the loot she carries should bring (<see cref="SellPolicy.WorthSelling"/>) for a trip to sell it: half a
    /// minute there and back. Of the 82 trips of runs 25 to 2676, one in five brought nothing at all: what she carried was
    /// all kept, and the item she went for lay there still.
    /// </summary>
    public const int WorthATrip = 1_300;

    /// <summary>What the loot she carries would bring; null: each trip is taken to pay.</summary>
    public SellPolicy? Selling { get; init; }

    /// <summary>
    /// What makes room in her bag (<see cref="Items.IRoomMaker"/>): on a selling trip for a find, in town after the sale, until
    /// the find fits; null: the sale alone has to make it.
    /// </summary>
    public Lazy<Items.IRoomMaker>? Room { get; init; }

    /// <summary>What she wants now: worth a trip that makes any room for it. Null: the bases, unique and set items alone.</summary>
    public IWishList? Wishes { get; init; }

    private readonly HashSet<UnitId> _leftFor = [];

    // What she carries is worth the trip; for a runeword's base, a unique or a set item, anything that makes room for it is:
    // a sale, or a treasure for the stash. (Such a find does not come again, whatever the rest brings: with her pack full of
    // treasures kept, worth nothing to a vendor, the next one was left lying.)
    private bool Pays(Item item)
    {
        if (Selling is not { } selling)
            return true;
        var items = _reader.ReadInventory().Items;
        var worth = selling.WorthSelling(items.Where(i => i.Location == ItemLocation.Inventory), _player.Player(), [.. items.Where(i => i.Location == ItemLocation.Equipped)]);
        if (item.Quality is ItemQuality.Unique or ItemQuality.Set || selling.IsBase(item) || Wishes?.For(item) is not null
                ? worth > 0 || items.Any(i => i.Location == ItemLocation.Inventory && KeepPolicy.IsTreasure(i) && !selling.IsCharm(i))
                : worth >= WorthATrip)
            return true;
        if (_leftFor.Add(item.Id))
            Log(_logger, $"No room for the {item.Quality} {item.Class}, and the loot she carries would bring only about {worth:N0} gold: left lying, no trip to sell.");
        return false;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private AreaId Town => _act.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <summary>
    /// A valuable item with no room for it (the pick-up's NeedsRoom): to town to sell by town portal and back, once in
    /// a while. True when she is back and the item fits now; false when no trip is due (the item is left); throws the
    /// <see cref="NeedTownException"/> when she could not go and come back by the portal.
    /// </summary>
    public async Task<bool> NoRoomForAsync(Item item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.Quality is not (ItemQuality.Unique or ItemQuality.Set) && !item.IsQuestItem && BossLevels.Contains(_player.Player().Area))
            return false;
        // A potion, a scroll or a small gem is never worth the half minute there and back, whatever else she could sell: town has
        // them for next to nothing, and the next chest drops another. (Run 2716, 21:46:03: to town for an antidote.)
        if (KeepPolicy.IsSupply(item) || item.IsAntidotePotion || item.IsThawingPotion || item.IsType(ItemTypeCode.StaminaPotion))
            return false;
        int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
        // A valuable item with no room for it: to town to sell (by town portal), once in a while.
        // (Not with only what the last trip left: nothing would be sold and no room made. Run 2629, farming gold, when no
        // five minutes are kept between the trips: to town and back again and again for one Magic Crossbow.)
        if (!_walk.Retreating && (Now() > _nextSellingTrip || _field.NoPotions) && _portals.ScrollsCarried() > 0
            && CarriedIds().Any(id => !_keptAtLastTrip.Contains(id)) && Pays(item))
        {
            _nextSellingTrip = Now().AddMinutes(5);
            // To town to sell and straight back through the portal, picking up on where she was (the old way, a town
            // errand, began the quest over: the waypoint, the level explored again from its first room).
            // (Stage 64: awaited; the pick-up's choice of item, which asks this, is a loop now, not a LINQ filter.)
            if (await SellingTripAsync($"No room for the {item.Quality} {item.Class}", item, cancellationToken).ConfigureAwait(false))
                return InventoryRoom.FitsFind(_reader.ReadInventory().Items, item, valuable: true);
            throw new NeedTownException($"No room for the {item.Quality} {item.Class}: to town to sell.");
        }

        return false;
    }

    /// <summary>
    /// By town portal to town, the loot sold (see <see cref="TownVisitProfile.Selling"/>), and back through the same portal.
    /// True when she is back where she was; false when she did not get to town (nothing changed). Stuck in town (the portal
    /// back failed): a town errand, so the quest goes on from town.
    /// </summary>
    public Task<bool> SellingTripAsync(string why, CancellationToken cancellationToken = default) => SellingTripAsync(why, null, cancellationToken);

    // The trip, and for a find (valuable: the trip is made for nothing else): room made for it in town after the sale, until
    // it fits as the pick-up takes it (the sale alone sold one ring, 17 December 2026, and the unique Greaves it was made for
    // were left lying after it).
    private async Task<bool> SellingTripAsync(string why, Item? find, CancellationToken cancellationToken)
    {
        var done = new StrongBox<bool>();
        await Runner.RunAsync(SellingTrip(why, find, done), cancellationToken: cancellationToken).ConfigureAwait(false);
        return done.Value;
    }

    // The trip as a routine (docs/architecture/supervisor.md 7.4): home by a portal, the sale, room for the find, and back,
    // each nested, so the panel tells each and the trip ends between them when asked.
    private Routine SellingTrip(string why, Item? find, StrongBox<bool> done) => cancellationToken => SellingTripCore(why, find, done, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> SellingTripCore(string why, Item? find, StrongBox<bool> done, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var area = _player.Player().Area;
        Log(_logger, $"{why}: to town to sell, and back by the portal.");
        using var spent = new Diagnostics.SpentTime(_clock.Time, "a trip to town to sell");
        if (area == Town)
            yield break;
        var home = new StrongBox<bool>();
        await foreach (var mark in PortalTrips.Home(_portals, $"{why}: to sell", home)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!home.Value)
            yield break;
        await foreach (var mark in TownVisits.Of(_visits.Value, TownVisitProfile.Selling)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (find is not null && Room is { } room && !InventoryRoom.FitsFind(_reader.ReadInventory().Items, find, valuable: true))
        {
            int width = find.Info?.InventoryWidth ?? 1, height = find.Info?.InventoryHeight ?? 1;
            Log(_logger, $"The sale left no room for the {find.Quality} {find.Class} ({width}x{height}): making it.");
            yield return new RoutineMark("making room for what she came to town for");
            await room.Value.MakeRoomForAsync(width, height, keepPotions: true, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!InventoryRoom.FitsFind(_reader.ReadInventory().Items, find, valuable: true))
                Log(_logger, $"Still no room for the {find.Quality} {find.Class}: only kept items left.");
        }

        _keptAtLastTrip = CarriedIds();
        var back = new StrongBox<bool>();
        await foreach (var mark in PortalTrips.Back(_portals, area, back)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!back.Value)
            throw new NeedTownException($"{why}: sold, but the portal back to {area} did not take her.");
        Log(_logger, $"Back in {area} after selling: picking up on.");
        done.Value = true;
    }

    /// <summary>
    /// In town before she goes out again: what she carries identified and sold or stashed, when there is no more room for two
    /// large finds (a suit of armour beside the 2 by 4 block kept free), and some of it is not identified yet or the sale is
    /// worth it. What the last sale left does not count. Nothing to be done out of town.
    /// </summary>
    // (2026-12-14, 23:22:56: a new round begun with four pieces not even identified; three seconds into her best area there was
    // no room for a rune, back to town, and the area lost. Not at every round: they last 80 s, and this visit 20.)
    public Task EmptyTheBagAsync(CancellationToken cancellationToken = default) => Runner.RunAsync(EmptyTheBag(), cancellationToken: cancellationToken);

    /// <summary>The bag emptied before she goes out (<see cref="EmptyTheBagAsync"/>) as a routine, the selling visit nested.</summary>
    public Routine EmptyTheBag() => EmptyTheBagCore;

    private async IAsyncEnumerable<RoutineMark> EmptyTheBagCore([EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!_player.Player().Area.IsTown() || Selling is not { } selling)
            yield break;
        var items = _reader.ReadInventory().Items;
        if (InventoryRoom.FitsKeepingReserve(items, 2, 3))
            yield break;
        var loot = items.Where(i => i.Location == ItemLocation.Inventory && !_keptAtLastTrip.Contains(i.Id)).ToList();
        // (Nobody knows what one not identified is worth, to sell or to wear.)
        if (!loot.Exists(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique)
            && selling.WorthSelling(loot, _player.Player(), [.. items.Where(i => i.Location == ItemLocation.Equipped)]) < WorthATrip)
            yield break;
        Log(_logger, "What she carries sold or stashed before she goes out again.");
        await foreach (var mark in TownVisits.Of(_visits.Value, TownVisitProfile.Selling)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        _keptAtLastTrip = CarriedIds();
    }

    /// <summary>A new game: its unit ids are other items (what was kept, and what was broken).</summary>
    public void ForgetGame()
    {
        _keptAtLastTrip.Clear();
        _leftFor.Clear();
        _brokenSentToTown.Clear();
    }

    private HashSet<UnitId> CarriedIds() =>
        [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).Select(i => i.Id)];

    /// <summary>To town for repairs when her gear is nearly broken and the gold is there (throws the NeedTown).</summary>
    public void RepairTripIfDue()
    {
        // (Moved from ExploreLevel, verbatim.)
        // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
        if (_reader.ReadInventory().LowestDurability() < 0.15 && !_walk.Retreating && Now() > _nextRepairTrip
            && _reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() >= 200 && _repairs.Value.RepairsAffordable())
        {
            _nextRepairTrip = Now().AddMinutes(10);
            throw new NeedTownException($"Equipment is nearly broken ({_reader.ReadInventory().LowestDurability():P0} durability left): to town for repairs.");
        }
    }

    /// <summary>
    /// Something she wears broke (it does nothing until repaired): to town for the smith (throws the NeedTown), at most
    /// every two minutes, once per item.
    /// </summary>
    // Something she wears broke (it does nothing until repaired): to town for the smith, at most every two minutes.
    public void RepairWhenBroken(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Now() < _nextBrokenCheck || _walk.Retreating || player.Area.IsTown() || _portals.ScrollsCarried() == 0)
            return;
        _nextBrokenCheck = Now().AddSeconds(10);
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped && i.IsBroken) is not { } broken
            || !_repairs.Value.RepairsAffordable())
            return;
        // (Once per item: a smith that would not repair it, then a trip for it every two minutes, out of Baal's waves
        // five times; the town visit wears another instead, or she goes on without it.)
        if (!_brokenSentToTown.Add(broken.Id))
            return;
        _nextBrokenCheck = Now().AddMinutes(2);
        throw new NeedTownException($"Her {broken.Class} is broken: to town to repair it.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
