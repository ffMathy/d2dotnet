using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Wolverine;

namespace D2Dotnet.Automation.Town;

// Stage 33 of the architecture's migration: the trips to town that the pick-up and the walk start, moved verbatim with their
// comments from the SampleBot: the selling trip IsWanted made for a valuable item with no room (Bot.Loot.cs, with its
// _nextSellingTrip, and Bot.Retreat.cs's SellingTrip), now asked by the LootCollector at the same moment, when the pure
// DefaultPickupPolicy says NeedsRoom; the repairs trip of an exploring walk (Bot.Navigation.cs's RepairTripIfDue, with
// _nextRepairTrip) and the trip for something broken (Bot.Retreat.cs's GoRepairWhenBroken, with _nextBrokenCheck and
// _brokenSentToTown). The times are the clock's TimeProvider (the system's in the bot, so the same as DateTime.UtcNow).
// The selling visit and the gold a repair needs were still the SampleBot's then (the seam ILegacyInteraction).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map (its town) is the IActMap (the ActMapCache),
// the retreat the IWalkState's.
// Stage 69 (step 13): the ILegacyInteraction seam is retired: the no-potion rule is the FieldMode's, the selling visit the
// VisitTown command's (TownVisitProfile.Selling; sent through the bus since 18 December 2026) and the gold for repairs the
// RepairService's (as IRepairBudget, through Lazy), as the bot answered.

/// <summary>
/// The trips to town that something seen on the way starts: to sell when a valuable find has no room, for repairs when
/// their gear is nearly or quite broken. Each throws the <see cref="NeedTownException"/> when the trip is the activity's
/// to make, or goes and comes back itself (the selling trip, by town portal).
/// </summary>
public sealed partial class TownTripCheck
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly FieldMode _field;
    private readonly IMessageBus _bus;
    private readonly Lazy<IRepairBudget> _repairs;
    private readonly GameReader _reader;
    private readonly ITownPortalTrips _portals;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    private DateTime _nextSellingTrip = DateTime.MinValue;

    // What the character still carried after the last selling trip: kept, not for sale.
    private HashSet<UnitId> _keptAtLastTrip = [];
    private DateTime _nextRepairTrip = DateTime.MinValue;
    private DateTime _nextBrokenCheck = DateTime.MinValue;
    private readonly HashSet<UnitId> _brokenSentToTown = [];

    /// <summary>The town trips, by town portal through <paramref name="portals"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
    /// <param name="act">The act's map (its town).</param>
    /// <param name="walk">The retreat (no trip while retreating).</param>
    /// <param name="field">The no-potion rule (gold farming sells whenever the room runs out).</param>
    /// <param name="repairs">Whether a repairs trip pays.</param>
    /// <param name="reader">What the character carries and wears.</param>
    /// <param name="portals">The scrolls carried.</param>
    /// <param name="bus">The commands' bus: the portal home and back, and the selling visit in town.</param>
    /// <param name="clock">The times between trips.</param>
    /// <param name="logger">The log lines.</param>
    public TownTripCheck(HeartbeatPlayer player, IActMap act, IWalkState walk, FieldMode field, Lazy<IRepairBudget> repairs, GameReader reader,
        ITownPortalTrips portals, IMessageBus bus, IGameClock clock, ILogger<TownTripCheck>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(field);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(repairs);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _act, _walk, _reader, _portals, _clock) = (player, act, walk, reader, portals, clock);
        (_field, _bus, _repairs) = (field, bus, repairs);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The levels fought hit and run (<see cref="RetreatOptions.HitAndRunAreas"/>): no selling trip out of one but for a unique or a set item, or a find the character is after that does not come again.</summary>
    // (2026-12-14, 09:10:19: out of the Chaos Sanctuary to sell for a plain shield's sake, 23 monsters about, and back among them.)
    public IReadOnlySet<AreaId> BossLevels { get; init; } = new HashSet<AreaId>();

    /// <summary>
    /// The least the loot the character carries should bring (<see cref="SellPolicy.WorthSelling"/>) for a trip to sell it: half a
    /// minute there and back. Of the 82 trips of runs 25 to 2676, one in five brought nothing at all: what the character carried was
    /// all kept, and the item the character went for lay there still.
    /// </summary>
    public const int WorthATrip = 1_300;

    /// <summary>What the loot the character carries would bring; null: each trip is taken to pay.</summary>
    public SellPolicy? Selling { get; init; }

    /// <summary>What the character wants now: worth a trip that makes any room for it. Null: the bases, unique and set items alone.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>Whether something carried could wait in the stash for a while (<see cref="StashService.CanPark"/>), as the trip lets it for a find that does not come again; null: nothing could.</summary>
    public Func<Item, bool>? CanPark { get; init; }

    /// <summary>Whether a pack that is a danger to the character stands round them (<see cref="TownPortalService.BesetHere"/>); null: never.</summary>
    public Func<bool>? Beset { get; init; }

    /// <summary>Whether a boss's fight is under way in this game that is gone on with first; null: never.</summary>
    // (Four of Baal's waves beaten and the fifth hurt, and 51 s to town and back for a magic helm on the way there; run4413 09:02:26-09:03:03, 29 December 2026.)
    public Func<bool>? BossWaits { get; init; }

    /// <summary>Whether a rune is one the runs under way are made for and still lacking (<see cref="Items.RunewordPlanner.IsHunted"/>): worth a trip as a rare one is. Null: none is.</summary>
    // (The Countess's Tal Rune, the last one for their Spirit and what the run was for, left beside a Shael and a Thul: "the last trip to sell was under five minutes ago";
    // run4552 23:52:33, 30 December 2026.)
    public Func<ItemId, bool>? Hunted { get; init; }

    // A find a trip is made for at any time and out of any level, whatever it takes: a rare rune, or the one hunted for.
    private bool IsPrized(Item item) => KeepPolicy.IsPrized(item) || KeepPolicy.IsRune(item) && Hunted?.Invoke(item.Class) == true;

    // The one the wait was last told for.
    private UnitId? _waitsFor;

    // Not while a pack would close the way back: the item lies where it is, and is asked for again once they are dead. (Ysmira's two trips
    // out of the Pit to sell for a Bardiche, each with a pack round the portal: the item was lost with the portal, and the Pit walked anew from the
    // waypoint; run3983 08:43:03 and 08:45:03, 24 December 2026. A quest's own item too. And wherever the way back is taken whatever stands round it: out of Coldworm's
    // chamber for a magic bow, the boss 17 off and seventeen about, 47 s there and back among them; run4330 09:23:49, 28 December 2026.)
    private bool WaitsForQuiet(Item item)
    {
        if (Beset?.Invoke() != true)
            return false;
        if (_waitsFor != item.Id)
            Log(_logger, $"No room for the {item.Quality} {item.Class}: to town to sell once the monsters here are dead.");
        _waitsFor = item.Id;
        return true;
    }

    private readonly HashSet<UnitId> _leftFor = [];

    // Those left lying for now, each told once.
    private readonly HashSet<UnitId> _notNowFor = [];

    // The rare runes, and the finds the character is after that do not come again, a trip was made for: one each.
    private readonly HashSet<(ItemId Class, Point Position)> _prizedTrips = [];

    // The finds the bag was laid out for.
    private readonly HashSet<UnitId> _laidOutFor = [];

    // Such a find does not come again at a shop's: a runeword's base, a unique or a set item.
    private bool ComesOnce(Item item) => item.Quality is ItemQuality.Unique or ItemQuality.Set || Selling?.IsBase(item) == true;

    // In Hell, short of gold, a magic or rare find pays for a trip of its own, whenever the last one was: 508 magic ones sold for 6,743 each there and 119 rare ones for 12,874,
    // a trip takes some 40 s, and a hunt for gold brings 2,000 to 7,000 a minute. (A magic Templar Coat was left beside the Countess with 30,000 gold held, half a minute after
    // a trip, and the gold for the mercenary farmed for twenty minutes that night; run4392 00:39:11, 29 December 2026.)
    // (Not a magic one of a base's plain kind: those bring some 1,000, the exceptional and elite ones some 15,000 (282 sales). Four trips in three minutes for a Short Battle Bow,
    // a Helm and Heavy Boots of 571 to 786 gold; run4415 09:48:19-09:50:57, 29 December 2026.)
    private bool SellsForTheTrip(Item item) =>
        (item.Quality is ItemQuality.Rare or ItemQuality.Crafted || item.Quality == ItemQuality.Magic && item.Tier != ItemTier.Normal) && _act.KnownAct?.Difficulty == Difficulty.Hell
        && _reader.ReadInventory() is var held && held.Gold + held.StashGold.Sum() < SellPolicy.SellingBelowGold;

    // The finds potions were given up for, and the most cells of such a find: a rune, a gem, a ring, a charm of any size.
    private readonly HashSet<UnitId> _potionsGivenFor = [];
    private const int SmallFind = 3;

    // What the character carries is worth the trip; for a runeword's base, a unique or a set item, anything that makes room for it is:
    // a sale, or a treasure for the stash. (Such a find does not come again, whatever the rest brings: with their pack full of
    // treasures kept, worth nothing to a vendor, the next one was left lying.)
    private bool Pays(Item item)
    {
        // (A quest's own item always pays: the quest goes no further without it. The Scroll of Inifuss was left lying for
        // "about 0 gold" of loot, and the Search for Cain stopped the bot twice; run3805-3806, 16:31-16:37, 21 December 2026.)
        if (Selling is not { } selling || item.IsQuestItem || IsPrized(item))
            return true;
        var items = _reader.ReadInventory().Items;
        var worth = selling.WorthSelling(items.Where(i => i.Location == ItemLocation.Inventory), _player.Player(), [.. items.Where(i => i.Location == ItemLocation.Equipped)]);
        // (After gold, a rare find is itself what the trip is made for: 256 of them sold for 10,700 gold each on the average, a trip takes 34 s, and the levels give some 1,200 a
        // minute. With the bag's last cells holding gems and a rune, worth nothing at a shop, four rare helms, shields and swords were left in five minutes; run4245
        // 10:48:59-10:51:27, 27 December 2026.)
        if (_field.NoPotions && item.Quality is ItemQuality.Rare or ItemQuality.Crafted || SellsForTheTrip(item))
            worth += selling.WorthSelling([item with { Location = ItemLocation.Inventory }], _player.Player(), [.. items.Where(i => i.Location == ItemLocation.Equipped)]);
        if (ComesOnce(item) || Wishes?.For(item) is not null
                ? worth > 0 || items.Any(i => i.Location == ItemLocation.Inventory && (KeepPolicy.IsTreasure(i) && !selling.IsCharm(i) || CanPark?.Invoke(i) == true && selling.IsCharm(i)))
                : worth >= WorthATrip)
        {
            if (RoomAfter(selling, item, items))
                return true;
            if (_leftFor.Add(item.Id))
                Log(_logger, $"No room for the {item.Quality} {item.Class}, nor would there be after a sale, with the potions, charms and tomes that stay in the bag: left lying, no trip to sell.");
            return false;
        }

        if (_leftFor.Add(item.Id))
            Log(_logger, $"No room for the {item.Quality} {item.Class}, and the loot the character carries would bring only about {worth:N0} gold: left lying, no trip to sell.");
        return false;
    }

    // Whether the bag would have room for it with all sold and stashed that can be: what stays (potions, tomes, the cube, charms, a wand for the swap)
    // laid out together. (One trip in three came back without room, 28 of 81 in the runs of 23 and 24 December 2026: 23 s for a
    // Double Axe with 39 cells of such things, run4018 18:59:53.)
    private bool RoomAfter(SellPolicy selling, Item find, IReadOnlyList<Item> items)
    {
        var player = _player.Player();
        IReadOnlyList<Item> worn = [.. items.Where(i => i.Location == ItemLocation.Equipped)];
        // (Of what is never sold, the gems, runes, unique and set items and runewords go into the stash.)
        // (And charms wait there for a find that does not come again, as the trip itself has them do (SellingTripCore): counted as staying, a Bill with four sockets for the mercenary's
        // Insight was left lying in the Dark Wood while the character went to town for mana every other minute; run4313 05:40:55, 28 December 2026.)
        var parks = CanPark is not null && (ComesOnce(find) || Wishes?.For(find) is not null);
        bool Stays(Item i) => !(parks && selling.IsCharm(i) && CanPark!(i)) && KeptInBag(i);
        bool KeptInBag(Item i) => i.Class is ItemId.TomeOfIdentify or ItemId.TomeOfTownPortal or ItemId.Key or ItemId.HoradricCube || i.IsQuestItem
                              || i.IsPotion || i.IsAntidotePotion || i.IsThawingPotion || selling.Keeps?.Invoke(i) == true
                              || (!KeepPolicy.IsKept(i) && selling.IsCharm(i) && !selling.IsToSell(i with { IsIdentified = true }, player, worn));
        return Items.Packing.ItemPacking.RoomInBag([.. items.Where(i => i.Location == ItemLocation.Inventory && Stays(i))], find.Info?.InventoryWidth ?? 1, find.Info?.InventoryHeight ?? 1) is not null;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private AreaId Town => _act.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <summary>
    /// A valuable item with no room for it (the pick-up's NeedsRoom): to town to sell by town portal and back, once in
    /// a while. True when the character is back and the item fits now; false when no trip is due (the item is left); throws the
    /// <see cref="NeedTownException"/> when the character could not go and come back by the portal.
    /// </summary>
    public async Task<bool> NoRoomForAsync(Item item, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        // In town already: no trip to town to be made for it, the visit's own room-making is where room comes from. (A
        // Bardiche on the Rogue Encampment's ground sent them "to town to sell" from town 300 times in 76 s, and the bot
        // stopped, run3772 10:30:24-10:31:40, 21 December 2026.)
        if (_player.Player().Area.IsTown())
            return false;
        // A potion, a scroll or a small gem is never worth the half minute there and back, whatever else the character could sell: town has
        // them for next to nothing, and the next chest drops another. (Run 2716, 21:46:03: to town for an antidote.)
        // (Plain arrows and bolts too: every act's shop sells them. A stack of Bolts sent them out of the Tal Rasha's Tomb the character
        // farmed gold in, and sold for 7 gold, the game lost with the portal back among five monsters; run3777 11:50:02-11:50:23,
        // 21 December 2026.)
        if (KeepPolicy.IsSupply(item) || item.IsAntidotePotion || item.IsThawingPotion || item.IsStaminaPotion
            || item.Class is ItemId.Arrows or ItemId.Bolts && item.Quality is ItemQuality.LowQuality or ItemQuality.Normal or ItemQuality.Superior)
            return false;
        int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
        // Room there is, in pieces: what the character carries moved together, half a second a move, once for each find and with no pack about.
        var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).ToList();
        if (!_walk.Retreating && Beset?.Invoke() != true && !InventoryRoom.Fits(carried, width, height)
            && Items.Packing.ItemPacking.RoomInBag(carried, width, height) is not null && _laidOutFor.Add(item.Id))
        {
            await _bus.InvokeAsync(new Items.MakeRoom(width, height, KeepPotions: true), cancellationToken).ConfigureAwait(false);
            if (InventoryRoom.FitsFind(_reader.ReadInventory().Items, item, valuable: true))
                return true;
        }

        // A small one in the place of potions every shop sells again: 225 gold each, for the half minute there and back. (Out of Radament's room for a
        // Sol Rune with sixteen potions in the bag, 46 s; run4125 00:23:56, 26 December 2026. Runes, gems and charms were 15 of the trips in the logs.)
        // (And a base, a unique or a set item of any size, once the rest moved together leaves its room: plain Voulges and Bills for the mercenary's Insight were
        // left lying six times beside fifteen potions; run4183 18:10:32, 26 December 2026.)
        if (!_walk.Retreating && Beset?.Invoke() != true && carried.Exists(WantedGuard.IsSparePotion)
            && (width * height <= SmallFind
                || ComesOnce(item) && Items.Packing.ItemPacking.RoomInBag([.. carried.Where(i => !WantedGuard.IsSparePotion(i))], width, height) is not null)
            && _potionsGivenFor.Add(item.Id))
        {
            await _bus.InvokeAsync(new Items.MakeRoom(width, height) { SparePotionsOnly = true }, cancellationToken).ConfigureAwait(false);
            if (InventoryRoom.FitsFind(_reader.ReadInventory().Items, item, valuable: true))
                return true;
        }

        // (A rare rune at any time and out of any level, once for each: an Ort Rune was left lying with a bag full of charms, and a Fal Rune would have been too.
        // Its place is known by where it lies: it has another id once the character has been to town.)
        var prized = IsPrized(item) && !_prizedTrips.Contains((item.Class, item.Position));
        // (Nor is a find the character is after left lying for the level it is in: a Broad Sword for their Spirit, +504, was passed three times in the River of Flame
        // with the bag full of charms, and not a word said; run4497 06:36:02, run4498 06:39:38 and 06:42:23, 30 December 2026.)
        var once = prized || ComesOnce(item) && Wishes?.For(item) is not null && !_prizedTrips.Contains((item.Class, item.Position));
        if (item.Quality is not (ItemQuality.Unique or ItemQuality.Set) && !item.IsQuestItem && !once && BossLevels.Contains(_player.Player().Area))
        {
            if (_notNowFor.Add(item.Id))
                Log(_logger, $"No room for the {item.Quality} {item.Class}: left lying, no trip to sell is made out of this level.");
            return false;
        }

        // A valuable item with no room for it: to town to sell (by town portal), once in a while.
        // (Not with only what the last trip left: nothing would be sold and no room made. Run 2629, farming gold, when no
        // five minutes are kept between the trips: to town and back again and again for one Magic Crossbow.)
        // (Nor does a find the character is after wait for the five minutes, or for something new to sell: with one that does not come again, charms wait in the stash for it.
        // A Field Plate with two sockets for the mercenary's Smoke, looked for all day, was left lying two minutes after a trip for a magic helm, and not a
        // word said; run4342 12:22:30, 28 December 2026.)
        var notNow = _walk.Retreating ? "the character is on the way out"
            : _portals.ScrollsCarried() == 0 ? "no town portal is carried"
            : once ? null
            : item.Quality is not (ItemQuality.Unique or ItemQuality.Set) && !item.IsQuestItem && BossWaits?.Invoke() == true ? "the boss under way comes first"
            : Now() <= _nextSellingTrip && !_field.NoPotions && !SellsForTheTrip(item) ? "the last trip to sell was under five minutes ago"
            : NothingNewToSell() ? "nothing to sell came into the bag since the last trip"
            : null;
        if (notNow is not null)
        {
            if (_notNowFor.Add(item.Id))
                Log(_logger, $"No room for the {item.Quality} {item.Class}: left lying for now, {notNow}.");
            return false;
        }

        if (!WaitsForQuiet(item) && Pays(item))
        {
            if (once)
                _prizedTrips.Add((item.Class, item.Position));
            _nextSellingTrip = Now().AddMinutes(5);
            // To town to sell and straight back through the portal, picking up on where the character was (the old way, a town
            // errand, began the quest over: the waypoint, the level explored again from its first room).
            // (Stage 64: awaited; the pick-up's choice of item, which asks this, is a loop now, not a LINQ filter.)
            if (await SellingTripAsync($"No room for the {item.Quality} {item.Class}", item, cancellationToken).ConfigureAwait(false))
                return InventoryRoom.FitsFind(_reader.ReadInventory().Items, item, valuable: true);
            throw new NeedTownException($"No room for the {item.Quality} {item.Class}: to town to sell.") { Errand = true };
        }

        return false;
    }

    /// <summary>
    /// By town portal to town, the loot sold (see <see cref="TownVisitProfile.Selling"/>), and back through the same portal.
    /// True when the character is back where the character was; false when the character did not get to town (nothing changed). Stuck in town (the portal
    /// back failed): a town errand, so the quest goes on from town.
    /// </summary>
    public Task<bool> SellingTripAsync(string why, CancellationToken cancellationToken = default) => SellingTripAsync(why, null, cancellationToken);

    // The trip, and for a find (valuable: the trip is made for nothing else): room made for it in town after the sale, until
    // it fits as the pick-up takes it (the sale alone sold one ring, 17 December 2026, and the unique Greaves it was made for
    // were left lying after it).
    private async Task<bool> SellingTripAsync(string why, Item? find, CancellationToken cancellationToken)
    {
        return await Steps.WholeAsync(ct => SellingTripCore(why, find, ct), cancellationToken).ConfigureAwait(false);
    }

    // The trip (.claude/rules/flow-and-interrupts.md): home by a portal, the sale, room for the find, and back, each a
    // command awaited, so the panel tells each and the trip ends between them when asked.
    private async Task<bool> SellingTripCore(string why, Item? find, CancellationToken cancellationToken)
    {
        var area = _player.Player().Area;
        Log(_logger, $"{why}: to town to sell, and back by the portal.");
        using var spent = new Diagnostics.SpentTime(_clock.Time, "a trip to town to sell");
        if (area == Town)
            return false;
        if (!await _bus.InvokeAsync<bool>(new TakePortalHome($"{why}: to sell"), cancellationToken).ConfigureAwait(false))
            return false;
        await _bus.InvokeAsync(new VisitTown(TownVisitProfile.Selling), cancellationToken).ConfigureAwait(false);
        if (find is not null && !InventoryRoom.FitsFind(_reader.ReadInventory().Items, find, valuable: true))
        {
            int width = find.Info?.InventoryWidth ?? 1, height = find.Info?.InventoryHeight ?? 1;
            Log(_logger, $"The sale left no room for the {find.Quality} {find.Class} ({width}x{height}): making it.");
            await Steps.MarkAsync("making room for what the character came to town for", cancellationToken).ConfigureAwait(false);
            // (Kept items too for a quest item, as the pick-up itself makes room: InventoryKeeper.)
            await _bus.InvokeAsync(new Items.MakeRoom(width, height, DropKept: find.IsQuestItem, KeepPotions: true), cancellationToken).ConfigureAwait(false);
            // (With only kept items left, those lent to the stash until they fit again: a bow for the mercenary's Insight lay by the Countess after 24 s to town
            // and back for it, the bag full of charms; run4075 08:51:42-08:52:07, 25 December 2026.)
            if (!InventoryRoom.FitsFind(_reader.ReadInventory().Items, find, valuable: true)
                && !await _bus.InvokeAsync<bool>(new ParkInStash([find], new HashSet<UnitId>()), cancellationToken).ConfigureAwait(false))
                Log(_logger, $"Still no room for the {find.Quality} {find.Class}: only what stays in the bag left.");
        }

        _keptAtLastTrip = CarriedIds();
        if (!await _bus.InvokeAsync<bool>(new TakePortalBack(area) { Errand = true }, cancellationToken).ConfigureAwait(false))
            throw new NeedTownException($"{why}: sold, but the portal back to {area} did not take them.");
        Log(_logger, $"Back in {area} after selling: picking up on.");
        return true;
    }

    /// <summary>Why the character goes to town for a mercenary who died on the way (null: not now); asked as the trip is made.</summary>
    public Func<string?>? BringBackMercenary { get; init; }

    /// <summary>
    /// By town portal to town, their mercenary brought back (<see cref="TownVisitProfile.Quick"/>: potions too), and back through the same
    /// portal. False when no trip was made; the <see cref="NeedTownException"/> when the portal back did not take them.
    /// </summary>
    public async Task<bool> MercenaryTripAsync(CancellationToken cancellationToken = default)
    {
        var area = _player.Player().Area;
        if (area == Town || BossLevels.Contains(area) || _portals.ScrollsCarried() == 0 || BringBackMercenary?.Invoke() is not { } why)
            return false;
        return await ErrandAsync(area, why, "the mercenary", "with their mercenary", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The profile of the character who plays: how many columns of the belt hold healing potions. Null: no trip for potions on the way.</summary>
    public Func<Characters.CharacterProfile>? Profile { get; init; }

    /// <summary>The gold, carried and in the stash, under which no trip is made for healing potions: some five of them.</summary>
    public const int GoldForPotions = 500;

    /// <summary>The least time from a trip for healing potions that brought too few of them to the next: one that filled the belt may be followed by another at once.</summary>
    public static readonly TimeSpan PotionTripEvery = TimeSpan.FromMinutes(3);

    private DateTime _nextPotionTrip = DateTime.MinValue;

    /// <summary>
    /// Whether the healing and rejuvenation potions, in the belt and the bag, are fewer than half of what the profile's healing columns hold,
    /// with the gold for more and no such trip made lately. Not while gold is farmed without potions.
    /// </summary>
    // (Aldren on through the Durance of Hate's second level with a potion or two left, 228,000 gold in the stash: the next pack of Undead Stygian
    // Dolls took 62 % of their life in 2 s, nothing was left to drink, and the game was left with the level almost crossed; run4132 01:45:03,
    // 26 December 2026.)
    public bool WantsPotionTrip() => !BossLevels.Contains(_player.Player().Area) && WantsPotions();

    /// <summary>Whether to leave the fight now is to begin it anew, whole monsters and all (null: never); no trip for potions is made then.</summary>
    // (Korlic, the last of the Ancients, at 17 %, the character at 36 % with nothing to drink: to town for potions, and all three whole again. The minute and a half before,
    // hopping away from him cost no life at all; run4274 19:57:45-19:59:23, 27 December 2026.)
    public Func<bool>? FightLostByLeaving { get; init; }

    private bool WantsPotions()
    {
        if (FightLostByLeaving?.Invoke() == true)
            return false;
        if (Profile is null || Now() < _nextPotionTrip || _field.NoPotions || _field.Farming || _portals.ScrollsCarried() == 0)
            return false;
        var inventory = _reader.ReadInventory();
        return HealingCarried(inventory) < Profile().Belt.HealingColumns * inventory.Belt.Rows / 2 && inventory.Gold + inventory.StashGold.Sum() >= GoldForPotions;
    }

    /// <summary>Whether nothing or one potion is left to drink, belt and bag, and a trip for more may be made (<see cref="WantsPotionTrip"/>); in the <see cref="BossLevels"/> too.</summary>
    // (There the character goes home through the portal left standing, at a life that calls for it; it may stand far behind by then: 80 steps, in Travincal, run4217 04:15:20.)
    // (The last one is what gets the character out alive, not one to fight on with: with one rejuvenation left, and a trip barred for three minutes after one that had
    // filled the belt, the character fought three Oblivion Knights on in Baal's throne room for 76 s without a healing potion, monsters 15 and more off, and left the game
    // at 23 %, the room all but cleared; run4289 00:54:20-00:55:37, 28 December 2026.)
    public bool OutOfPotions() => WantsPotions() && HealingCarried(_reader.ReadInventory()) <= 1;

    /// <summary>
    /// How far off every monster has to be for a trip for healing potions: <see cref="Navigation.TownErrandInterjection.QuietWithin"/>, and half of it with one
    /// potion or none left, when a portal among a few far off costs less than the next fight with nothing to drink.
    /// </summary>
    // (Eleven healing potions drunk by the mercenary and the character among Radament's mages, one left, two mages some 20 off: no trip, the walk hopped
    // on to Radament, and the game was left at 15 % life with Radament at 75 %; run4201 00:53:47-00:54:04, 27 December 2026.)
    public int QuietForPotions() => HealingCarried(_reader.ReadInventory()) <= 1 ? Navigation.TownErrandInterjection.QuietWithin / 2 : Navigation.TownErrandInterjection.QuietWithin;

    /// <summary>The throws carried, in hand and in the spare stack, by a character whose attack is thrown; null for another. Unset: no trip for them.</summary>
    public Func<int?>? ThrowsCarried { get; init; }

    /// <summary>
    /// The throws carried from which the character goes to the smith while it is quiet: about what one pack takes. Fewer run out in the next fight.
    /// </summary>
    // (Seven javelins in hand and three in the bag went into the Catacombs' champions: none left in the first fight, run4175 14:23:07-14:24:09, 26 December 2026. One fight in the Maggot Lair took 27 in 23 s, run4176 14:54:43-14:55:06.)
    public const int ThrowsForAFight = 30;

    /// <summary>The least time from a trip for throws that brought too few of them to the next.</summary>
    public static readonly TimeSpan ThrowsTripEvery = TimeSpan.FromMinutes(3);

    private DateTime _nextThrowsTrip = DateTime.MinValue;

    /// <summary>True when a trip to the smith for throws is worth it now: fewer than a fight takes, the gold for it, a portal, and no boss's level.</summary>
    public bool WantsThrowsTrip() => ThrowsCarried is not null && Now() >= _nextThrowsTrip && !BossLevels.Contains(_player.Player().Area)
        && _portals.ScrollsCarried() > 0 && ThrowsCarried() is < ThrowsForAFight && _repairs.Value.RepairsAffordable();

    /// <summary>By town portal to the smith (<see cref="WantsThrowsTrip"/>), and back through the same portal; false when no trip was made.</summary>
    /// <param name="cancellationToken">Ends the trip early.</param>
    public async Task<bool> ThrowsTripAsync(CancellationToken cancellationToken = default)
    {
        var area = _player.Player().Area;
        if (area == Town || !WantsThrowsTrip())
            return false;
        _nextThrowsTrip = Now() + ThrowsTripEvery;
        var back = await ErrandAsync(area, $"{ThrowsCarried?.Invoke()} throws left", "the smith to fill them", "with their throws", cancellationToken).ConfigureAwait(false);
        if (back && ThrowsCarried?.Invoke() is not < ThrowsForAFight)
            _nextThrowsTrip = DateTime.MinValue;
        return back;
    }

    /// <summary>Whether the character's town portal is brought along through a level (<see cref="PortalTracker.ComesAlong"/>). Null: nowhere, and no trip for scrolls is made.</summary>
    public Func<AreaId, bool>? PortalComesAlong { get; init; }

    /// <summary>The least time from a trip for town portal scrolls that brought too few of them to the next.</summary>
    public static readonly TimeSpan ScrollsTripEvery = TimeSpan.FromMinutes(3);

    /// <summary>The gold, carried and in the stash, under which no trip is made for town portal scrolls: some ten of them.</summary>
    public const int GoldForScrolls = 1_000;

    private DateTime _nextScrollsTrip = DateTime.MinValue;

    /// <summary>
    /// Whether the town portals are down to those left for a flight in a level where one is brought along, with the gold for more and no such trip made lately: on from here
    /// no way out would stand by.
    /// </summary>
    // (Fifteen opened in two minutes of the Spider Forest, and on into the Spider Cavern with three: Sszark dead, none stood there, and the game left at 38 %; run4572
    // 06:17:06-06:21:52, 31 December 2026. Of 262 games left or nearly so in two days, 14 with three or fewer, 11 of those with no portal in sight.)
    public bool WantsScrollsTrip() => Now() >= _nextScrollsTrip && PortalComesAlong?.Invoke(_player.Player().Area) == true
        && _portals.ScrollsCarried() is > 0 and <= TownPortalService.ScrollsKept && FightLostByLeaving?.Invoke() != true
        && _reader.ReadInventory() is var inventory && inventory.Gold + inventory.StashGold.Sum() >= GoldForScrolls;

    /// <summary>By town portal to town for scrolls of it (<see cref="WantsScrollsTrip"/>), and back through the same portal; false when no trip was made.</summary>
    /// <param name="cancellationToken">Ends the trip early.</param>
    public async Task<bool> ScrollsTripAsync(CancellationToken cancellationToken = default)
    {
        var area = _player.Player().Area;
        if (area == Town || !WantsScrollsTrip())
            return false;
        _nextScrollsTrip = Now() + ScrollsTripEvery;
        var back = await ErrandAsync(area, $"{_portals.ScrollsCarried()} town portals left", "scrolls", "with their scrolls", cancellationToken).ConfigureAwait(false);
        if (back && _portals.ScrollsCarried() > TownPortalService.ScrollsKept)
            _nextScrollsTrip = DateTime.MinValue;
        return back;
    }

    /// <summary>Whether a town portal of the character's stands beside them, so that a trip costs no scroll and hardly a step (null: none ever).</summary>
    public Func<bool>? PortalBeside { get; init; }

    /// <summary>The least time from a trip for a curse to be lifted to the next.</summary>
    public static readonly TimeSpan CurseTripEvery = TimeSpan.FromMinutes(1);

    private DateTime _nextCurseTrip = DateTime.MinValue;

    /// <summary>True when a trip to the town's healer is worth it to have a curse lifted that multiplies what the character takes: their portal beside them, no boss's level, and none made lately.</summary>
    // (A unique's Amplify Damage lasts 8 s and 3 s more a level, over a minute in Hell. Past the High Council and down two levels of the Durance with it still on, six ordinary
    // Maulers took 78 % of the character's life in 6 s, and the game was left; run4363 17:24:42-17:25:21, 28 December 2026. A healer lifts it: vhpg.com/?p=35829.)
    public bool WantsCurseTrip() => !_field.Farming && Now() >= _nextCurseTrip && _player.Player() is var player && !BossLevels.Contains(player.Area)
        && HealInTownHandler.Cursed(player) && PortalBeside?.Invoke() == true;

    /// <summary>By the town portal beside them to the healer (<see cref="WantsCurseTrip"/>), and back through it; false when no trip was made.</summary>
    /// <param name="cancellationToken">Ends the trip early.</param>
    public async Task<bool> CurseTripAsync(CancellationToken cancellationToken = default)
    {
        var area = _player.Player().Area;
        if (area == Town || !WantsCurseTrip())
            return false;
        _nextCurseTrip = Now() + CurseTripEvery;
        return await ErrandAsync(area, "cursed", "the healer to lift it", "from the healer", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The healing and rejuvenation potions in the belt and the bag.</summary>
    internal static int HealingCarried(Inventory inventory) =>
        inventory.Belt.Items.Concat(inventory.Items.Where(i => i.Location == ItemLocation.Inventory)).Count(i => i.IsHealingPotion || i.IsRejuvenationPotion);

    /// <summary>
    /// By town portal to town for healing potions (<see cref="WantsPotionTrip"/>), and back through the same portal. False when no trip was
    /// made; the <see cref="NeedTownException"/> when the portal back did not take them.
    /// </summary>
    public async Task<bool> PotionTripAsync(CancellationToken cancellationToken = default)
    {
        var area = _player.Player().Area;
        if (area == Town || !(WantsPotionTrip() || OutOfPotions()))
            return false;
        _nextPotionTrip = Now() + PotionTripEvery;
        var back = await ErrandAsync(area, $"{HealingCarried(_reader.ReadInventory())} healing potions left", "healing potions", "with their potions", cancellationToken).ConfigureAwait(false);
        var barred = _nextPotionTrip;
        _nextPotionTrip = DateTime.MinValue;
        // (Still too few after it: another would bring no more.)
        if (!back || WantsPotions())
            _nextPotionTrip = barred;
        return back;
    }

    // To town by a portal, the short visit there, and back through the same portal.
    private Task<bool> ErrandAsync(AreaId area, string why, string what, string with, CancellationToken cancellationToken) =>
        Steps.WholeAsync(ct => ErrandCore(area, why, what, with, ct), cancellationToken);

    private async Task<bool> ErrandCore(AreaId area, string why, string what, string with, CancellationToken cancellationToken)
    {
        Log(_logger, $"{char.ToUpperInvariant(why[0])}{why[1..]}: to town for {what}, and back by the portal.");
        using var spent = new Diagnostics.SpentTime(_clock.Time, $"a trip to town for {what}");
        if (!await _bus.InvokeAsync<bool>(new TakePortalHome($"{why}: for {what}"), cancellationToken).ConfigureAwait(false))
            return false;
        // (The healer before the potions: what they heal, the character and the mercenary, no potion has to.)
        await _bus.InvokeAsync(new HealInTown(), cancellationToken).ConfigureAwait(false);
        await _bus.InvokeAsync(new VisitTown(TownVisitProfile.Quick), cancellationToken).ConfigureAwait(false);
        if (!await _bus.InvokeAsync<bool>(new TakePortalBack(area) { Errand = true }, cancellationToken).ConfigureAwait(false))
            throw new NeedTownException($"{why}: seen to, but the portal back to {area} did not take them.");
        Log(_logger, $"Back in {area} {with}: picking up on.");
        return true;
    }

    /// <summary>
    /// In town before the character goes out again: what the character carries identified and sold or stashed, when there is no more room for two
    /// large finds (a suit of armour beside the 2 by 4 block kept free), and some of it is not identified yet or the sale is
    /// worth it. What the last sale left does not count. Nothing to be done out of town.
    /// </summary>
    // (2026-12-14, 23:22:56: a new round begun with four pieces not even identified; three seconds into their best area there was
    // no room for a rune, back to town, and the area lost. Not at every round: they last 80 s, and this visit 20.)
    public Task EmptyTheBagAsync(CancellationToken cancellationToken = default) => EmptyTheBagCore(cancellationToken);

    private async Task EmptyTheBagCore(CancellationToken cancellationToken)
    {
        if (!_player.Player().Area.IsTown() || Selling is not { } selling)
            return;
        var items = _reader.ReadInventory().Items;
        if (InventoryRoom.FitsKeepingReserve(items, 2, 3))
            return;
        var loot = items.Where(i => i.Location == ItemLocation.Inventory && !_keptAtLastTrip.Contains(i.Id)).ToList();
        // (Nobody knows what one not identified is worth, to sell or to wear.)
        if (!loot.Exists(i => !i.IsIdentified && i.Quality is ItemQuality.Magic or ItemQuality.Rare or ItemQuality.Set or ItemQuality.Unique)
            && selling.WorthSelling(loot, _player.Player(), [.. items.Where(i => i.Location == ItemLocation.Equipped)]) < WorthATrip)
            return;
        Log(_logger, "What the character carries sold or stashed before the character goes out again.");
        await _bus.InvokeAsync(new VisitTown(TownVisitProfile.Selling), cancellationToken).ConfigureAwait(false);
        _keptAtLastTrip = CarriedIds();
    }

    /// <summary>A new game: its unit ids are other items (what was kept, and what was broken).</summary>
    public void ForgetGame()
    {
        _keptAtLastTrip.Clear();
        _leftFor.Clear();
        _notNowFor.Clear();
        _laidOutFor.Clear();
        _prizedTrips.Clear();
        _potionsGivenFor.Clear();
        _brokenSentToTown.Clear();
    }

    // Whether all they carry was there after the last trip, but for potions, scrolls and keys, which are never sold to make room.
    // (A rejuvenation potion picked up beside a Magic Pike sent them to town for it again 12 s after a trip that had found no room for it: run4404 05:06:18-05:07:22,
    // 29 December 2026.)
    private bool NothingNewToSell() =>
        _reader.ReadInventory().Items.All(i => i.Location != ItemLocation.Inventory || _keptAtLastTrip.Contains(i.Id)
                                               || i.IsPotion || i.IsAntidotePotion || i.IsThawingPotion
                                               || i.Class is ItemId.Key or ItemId.ScrollOfIdentify or ItemId.ScrollOfTownPortal);

    private HashSet<UnitId> CarriedIds() =>
        [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).Select(i => i.Id)];

    /// <summary>To town for repairs when their gear is nearly broken and the gold is there (throws the NeedTown).</summary>
    public void RepairTripIfDue()
    {
        // (Moved from ExploreLevel, verbatim.)
        // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
        if (_reader.ReadInventory().LowestDurability() < 0.15 && !_walk.Retreating && Now() > _nextRepairTrip
            && _reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() >= 200 && _repairs.Value.RepairsAffordable())
        {
            _nextRepairTrip = Now().AddMinutes(10);
            throw new NeedTownException($"Equipment is nearly broken ({_reader.ReadInventory().LowestDurability():P0} durability left): to town for repairs.") { Errand = true };
        }
    }

    /// <summary>
    /// Whether the last throw is gone from the javelins in their hands with no spare stack to take instead: to town for the smith, who fills them.
    /// Null: never.
    /// </summary>
    public Func<bool>? OutOfThrows { get; init; }

    private bool _outOfThrowsTold;

    /// <summary>
    /// Something the character wears broke (it does nothing until repaired): to town for the smith (throws the NeedTown), at most
    /// every two minutes, once per item.
    /// </summary>
    // Something the character wears broke (it does nothing until repaired): to town for the smith, at most every two minutes.
    public void RepairWhenBroken(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        if (Now() < _nextBrokenCheck || _walk.Retreating || player.Area.IsTown() || _portals.ScrollsCarried() == 0)
            return;
        _nextBrokenCheck = Now().AddSeconds(10);
        // (Once until there are throws again: a town with nothing to throw for them is not tried every two minutes.)
        var none = OutOfThrows?.Invoke() == true;
        var told = _outOfThrowsTold;
        _outOfThrowsTold = none && told;
        if (none && !told && _repairs.Value.RepairsAffordable())
        {
            _outOfThrowsTold = true;
            throw new NeedTownException("Nothing left to throw: to town, where the smith fills the stack.") { Errand = true };
        }

        // (Not an ethereal one: no smith repairs it, as LowestDurability and the repair know; Sereth's ethereal Heavy Boots sent
        // them out of the Maggot Lair to town and straight back, run3744 23:12:37, 20 December 2026.)
        if (_reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Equipped && i.IsBroken && !i.IsEthereal) is not { } broken
            || !_repairs.Value.RepairsAffordable())
            return;
        // (Once per item: a smith that would not repair it, then a trip for it every two minutes, out of Baal's waves
        // five times; the town visit wears another instead, or the character goes on without it.)
        if (!_brokenSentToTown.Add(broken.Id))
            return;
        _nextBrokenCheck = Now().AddMinutes(2);
        throw new NeedTownException($"Their {broken.Class} is broken: to town to repair it.") { Errand = true };
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
