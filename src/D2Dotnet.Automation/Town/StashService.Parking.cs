using D2Dotnet.Automation.Items;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Town;

// The stash lent as a buffer: what the bag carries (charms too, which work only carried) parked in it for a while, so
// something wanted from the stash (an outfit's pieces at once) has its room; taken back once that is done.
// (2026-12-16: the Stealth armour, the Magefist and Tearhaunch were their best outfit, the bag full of charms: the armour had
// no room, the gauntlets came out alone and went back in after a walk round the town.)

public sealed partial class StashService
{
    // What is parked in the stash for a while, to be carried again, also after a new game. (run2941 19:20: three Grand Charms had no room yet.)
    private ParkedInStash Parked { get; } = new();

    /// <summary>Which of <paramref name="items"/> lie in the stash for a while only, to be carried again.</summary>
    /// <param name="player">Whose they are.</param>
    /// <param name="items">All the character owns.</param>
    public IReadOnlyList<Item> ParkedOf(MainPlayer player, IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(items);
        var parked = Parked.Of(player.Name);
        if (parked.Count == 0)
            return [];
        // (Two alike are two.)
        var found = new List<Item>();
        foreach (var item in items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash))
        {
            var print = RunewordPlanner.Fingerprint(item);
            if (found.Count(f => RunewordPlanner.Fingerprint(f) == print) < parked.Count(p => p == print))
                found.Add(item);
        }

        return found;
    }

    /// <summary>
    /// Room in the bag for all of <paramref name="incoming"/> at once: when it has too little, carried items other than
    /// those of <paramref name="keep"/>, quest items and their tomes and cube are parked in the stash, the biggest first, until
    /// it has room. <see cref="ReturnParkedAsync"/> carries them again. True when the bag has room for them all.
    /// </summary>
    /// <param name="incoming">What is to come into the bag, together.</param>
    /// <param name="keep">What stays in the bag in any case.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal Task<bool> ParkForAsync(IReadOnlyList<Item> incoming, IReadOnlySet<UnitId> keep, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(keep);
        return MakeRoomAsync(incoming, keep, _ => false, cancellationToken);
    }

    // As above, with what `leaves` names counted out of the bag: it goes before they come.
    private async Task<bool> MakeRoomAsync(IReadOnlyList<Item> incoming, IReadOnlySet<UnitId> keep, Func<Item, bool> leaves, CancellationToken cancellationToken)
    {
        List<Item> Staying() => [.. Bag().Where(i => !leaves(i))];
        var bag = Staying();
        if (Fits(bag, incoming))
            return true;
        // (What the character or the mercenary puts on next only when the rest is not enough: Malice in a Pike, just made for the mercenary, was the biggest and went into
        // the stash for the next runeword's base, a charm took its room again, and the mercenary fought on without it; run4074 08:22:26, 25 December 2026.)
        var toWear = ToWear();
        // (The stash too full for a big one: smaller ones, not none. A Grand Charm parked, no room for the second, and a Blood Amulet's four parts were taken out for three
        // cells and put back at every visit, 6 s each; run4255 13:21:50-13:32:31, 27 December 2026.)
        var noPlace = new HashSet<UnitId>();
        IReadOnlyList<Item>? Next(IReadOnlyList<Item> carried)
        {
            bool May(Item i) => !keep.Contains(i.Id) && !noPlace.Contains(i.Id) && MayPark(i);
            return ToPark(carried, incoming, i => May(i) && !toWear(i), Fits) ?? ToPark(carried, incoming, May, Fits);
        }

        if (Next(bag) is not { } park)
        {
            Log(_logger, $"No room in the bag for the {Named(incoming)}, even with all that may go out of it parked in the stash.");
            return false;
        }

        if (!await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        Log(_logger, $"The {Named(park)} parked in the stash for a while: room in the bag for the {Named(incoming)}.");
        var shown = 0;
        while (Next(Staying()) is [var item, ..])
        {
            if (RoomFor(item, shared: true) is not { } room)
            {
                noPlace.Add(item.Id);
                Log(_logger, $"No room in the stash to park the {WantedGuard.NameOf(item)}{(Next(Staying()) is null ? ", nor for enough of the smaller things" : ": smaller things instead")}.");
                continue;
            }

            shown = await PlaceAsync(item, room, shown, "parked for a while", cancellationToken).ConfigureAwait(false);
            if (_reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location is ItemLocation.Stash or ItemLocation.SharedStash))
                Parked.Add(_roles.Player.Player().Name, item);
            else
                noPlace.Add(item.Id);
        }

        _roles.Panels.ClosePanels();
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return Fits(Staying(), incoming);
    }

    /// <summary>Whether gold is hunted now: room for two weapons as big as they come is kept in the bag for its finds, charms parked for it (null: never).</summary>
    // (24 cells of charms beside the cube, the tomes, the key and the potions: eight rares left lying in twenty minutes and 21,000 gold made; with 19 cells none in the two
    // hunts before, 48,000 and 39,000 between two looks at the bag; run4268 18:04:32, run4269 18:14:29 and run4273 19:20:49-19:40:35, 27 December 2026.)
    public Func<bool>? HuntsGold { get; init; }

    private static readonly Item Find = new() { Info = new ItemInfo(default, ItemKind.Weapon, "find", "", "", "", "", "", "", 2, 4, 0, 0) };

    // What lay in the bag and the stash when no more could be parked for a find: the stash is not opened again for the same.
    private (int Bag, int Stash)? _noRoomFor;

    private async Task KeepRoomForFindsAsync(CancellationToken cancellationToken)
    {
        (int, int) Now() => (Bag().Count, _reader.ReadInventory().Items.Count(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash));
        // (What is about to be sold leaves its room then: the loot of the hunt as much as what came out of the stash for it. An Arbalest, a Tulwar and a Grand Charm carried
        // home to be sold were parked instead, and two uniques taken out and sold to keep the stash room for them; run4336 10:46:27-10:46:36, 28 December 2026.)
        bool Leaves(Item i) => ToSell.Contains(i.Id) || Wishes is { } wishes && TownSeller.IsSold(i, wishes);
        var stays = Bag().Where(i => !Leaves(i)).ToList();
        if (Fits(stays, Finds) || _noRoomFor == Now())
            return;
        // (One where even all that may go leaves no room for two.)
        IReadOnlyList<Item> asked = ToPark(stays, Finds, MayPark, Fits) is null ? [Find] : Finds;
        _noRoomFor = await MakeRoomAsync(asked, new HashSet<UnitId>(), Leaves, cancellationToken).ConfigureAwait(false) ? null : Now();
    }

    // Two of them: with one the first took it, and the rest lay. (A War Hat in the first half minute, and nine minutes of the Jail with every magic item left lying: 1,000 gold a
    // minute, where 19 cells free made twice that; run4314 05:47:43-05:56:33, 28 December 2026.)
    private static IReadOnlyList<Item> Finds => [Find, Find];

    // Gear parked with the rest and wanted for nothing, taken out for the sale that follows, as much as the bag has room for. (Twelve pieces of a hunt's loot waited in the
    // stash "to be carried again", never in the bag when the character stood at a shop, and uniques were sold for the room they took; run4337 10:56:24, 28 December 2026.)
    // (Not the charms: which of them are worth carrying is judged with those carried.)
    private async Task SellParkedLootAsync(CancellationToken cancellationToken)
    {
        if (Wishes is not { } wishes)
            return;
        var player = _roles.Player.Player();
        var bag = Bag();
        var going = new List<Item>();
        var inventory = _reader.ReadInventory();
        var parked = ParkedOf(player, inventory.Items);
        Former?.FoundInStash(inventory.Items.Where(i => i.Location == ItemLocation.Stash && !parked.Contains(i)), [.. inventory.Items.Where(i => i.Location == ItemLocation.Equipped)]);
        foreach (var item in parked.Where(i => TownSeller.IsSold(i, wishes)).Concat(LeftBehind(inventory).Where(i => wishes.For(i) is null && !parked.Contains(i)))
                     .Where(i => !_items.IsCharm(i) && !KeepPolicy.IsSupply(i)).OrderByDescending(Cells))
        {
            if (Fits(bag, [.. going, item]))
                going.Add(item);
        }

        if (going.Count == 0)
            return;
        Log(_logger, $"The {Named(going)} parked in the stash, of no use to them: taken out to be sold.");
        // (One not read yet is read before it is sold, as any find.)
        await TakeAsync([.. going.Where(g => !TownSeller.IsSold(g, wishes))], "left in the stash unread", cancellationToken).ConfigureAwait(false);
        await TakeToSellAsync([.. going.Where(g => TownSeller.IsSold(g, wishes))], "parked, to be sold", cancellationToken).ConfigureAwait(false);
        foreach (var item in going.Where(g => ToSell.Contains(g.Id)))
            Parked.Remove(player.Name, RunewordPlanner.Fingerprint(item));
    }

    // What was parked and forgotten as the bot was started anew: on their own page what the stash is not for, and on the shared ones what nobody has read yet or is shot, as
    // others of the account keep there what this one has no use for. (Seven magic pieces unread, three plain bows and two quivers in a stash with seven cells free, no room to park
    // a charm in, and a set's gauntlets chosen to be sold for it; run4444 16:57:16-16:57:19, 29 December 2026.)
    private IEnumerable<Item> LeftBehind(Inventory inventory) =>
        inventory.Items.Where(i => (i.Location == ItemLocation.Stash || i.Location == ItemLocation.SharedStash && (i.Class is ItemId.Arrows or ItemId.Bolts
                || !i.IsIdentified && i.Quality is (ItemQuality.Magic or ItemQuality.Rare)))
            && !i.IsQuestItem && !i.IsRuneword && !KeepPolicy.IsKept(i) && !i.IsCollectible && !IsOwnKeep(i));

    /// <summary>
    /// What is parked (<see cref="ParkForAsync"/>) carried again, the biggest first, as far as the bag has room; what has
    /// none waits parked for the next call. While <see cref="HuntsGold"/>, room for two finds is kept, and made.
    /// </summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task ReturnParkedAsync(CancellationToken cancellationToken = default)
    {
        var hunts = HuntsGold?.Invoke() == true;
        if (hunts)
            await KeepRoomForFindsAsync(cancellationToken).ConfigureAwait(false);
        IReadOnlyList<Item> spare = hunts ? Finds : [];
        var character = _roles.Player.Player().Name;
        if (Parked.Of(character).Count == 0)
            return;
        var bag = Bag();
        // Each parked one matched to one in the stash (two alike are two).
        var stashed = _reader.ReadInventory().Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash).ToList();
        var parked = new List<Item>();
        foreach (var was in Parked.Of(character).ToList())
        {
            if (stashed.FirstOrDefault(i => !parked.Contains(i) && RunewordPlanner.Fingerprint(i) == was) is { } now)
                parked.Add(now);
            else
                Parked.Remove(character, was); // (gone: taken out by something else)
        }

        // (What is put on next first, whatever is carried parked for it.)
        var toWear = ToWear();
        parked = [.. parked.OrderByDescending(toWear).ThenByDescending(Cells)];
        if (parked.Find(i => toWear(i)) is { } worn && !Fits(bag, [worn]) && ToPark(bag, [worn], i => MayPark(i) && !toWear(i), Fits) is not null
            && await ParkForAsync([worn], new HashSet<UnitId>(), cancellationToken).ConfigureAwait(false))
            bag = Bag();
        var back = new List<Item>();
        foreach (var item in parked.Where(item => Fits(bag, [.. spare, .. back, item])))
            back.Add(item);
        if (back.Count == 0)
        {
            if (parked.Count > 0 && !hunts && Named(parked) is var waiting && waiting != _toldWaiting)
                Log(_logger, $"No room in the bag yet for the parked {_toldWaiting = waiting}: they wait in the stash.");
            return;
        }

        await TakeAsync(back, "parked for a while, carried again", cancellationToken).ConfigureAwait(false);
        var carried = Bag();
        foreach (var item in back.Where(b => carried.Exists(c => c.Id == b.Id)))
            Parked.Remove(character, RunewordPlanner.Fingerprint(item));
    }

    /// <summary>The charms best carried of all the character owns (<see cref="Items.SellPolicy.CharmsToCarry"/>); null: those carried stay.</summary>
    public Func<MainPlayer, IReadOnlyList<Item>, IReadOnlyList<Item>>? CharmsToCarry { get; init; }

    /// <summary>Better charms out of the stash carried, for the ones that give least now, which take their place in it.</summary>
    /// <param name="cancellationToken">Ends the waits early.</param>
    internal async Task CarryBestCharmsAsync(CancellationToken cancellationToken = default)
    {
        // (Not while what this act does to them is still worked out: GearWeighed.)
        if (CharmsToCarry is not { } choose || GearWeighed?.Invoke() == false || HuntsGold?.Invoke() == true)
            return;
        var items = _reader.ReadInventory().Items;
        var best = choose(_roles.Player.Player(), items);
        var come = best.Where(i => i.Location != ItemLocation.Inventory).ToList();
        if (come.Count == 0)
            return;
        var go = items.Where(i => i.Location == ItemLocation.Inventory && i.IsIdentified && _items.IsCharm(i) && best.All(b => b.Id != i.Id)).ToList();
        Log(_logger, $"Better charms to carry: {Told(come)}{(go.Count > 0 ? $", for {Told(go)}" : "")}.");
        // (Those that let them wear something better have their room made: a bag of spare potions leaves none.)
        var held = HoldingUp();
        if (come.Where(c => held.Contains(c.Id)).ToList() is { Count: > 0 } needed && !Fits(Bag(), needed))
            await ParkForAsync(needed, held, cancellationToken).ConfigureAwait(false);
        // (In turns, for a stash as full as the bag: each that goes in has its place from one that came out.)
        for (var left = come.Count + go.Count + 1; left > come.Count + go.Count && come.Count > 0;)
        {
            left = come.Count + go.Count;
            if (go.Count > 0 && await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            {
                var shown = 0;
                foreach (var item in go.ToList())
                {
                    if (RoomFor(item, shared: true) is not { } room)
                        continue;
                    shown = await PlaceAsync(item, room, shown, "a better charm carried for it", cancellationToken).ConfigureAwait(false);
                    if (Bag().TrueForAll(i => i.Id != item.Id))
                        go.Remove(item);
                }

                _roles.Panels.ClosePanels();
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            var fit = new List<Item>();
            foreach (var item in come.Where(item => Fits(Bag(), [.. fit, item])))
                fit.Add(item);
            if (fit.Count == 0)
                continue;
            await TakeAsync(fit, "a better charm to carry", cancellationToken).ConfigureAwait(false);
            var bag = Bag();
            come.RemoveAll(c => bag.Exists(i => i.Id == c.Id));
        }

        if (come.Count > 0)
            Log(_logger, $"No room for {Told(come)} yet: tried again at the next visit.");

        string Told(IEnumerable<Item> charms) => string.Join(", ", charms.Select(c => $"the {WantedGuard.NameOf(c)} ({string.Join(", ", c.Stats.Select(s => $"{s.Id} {s.Value}"))})"));
    }

    /// <summary>
    /// What of <paramref name="bag"/> to park, the biggest first, for all of <paramref name="incoming"/> to fit; null when
    /// even all that <paramref name="mayGo"/> allows is not enough.
    /// </summary>
    /// <param name="bag">What the character carries.</param>
    /// <param name="incoming">What is to come in, together.</param>
    /// <param name="mayGo">What may be parked.</param>
    /// <param name="fits">Whether the incoming fit beside what is left (null: <see cref="InventoryRoom.FitsAll"/>).</param>
    public static IReadOnlyList<Item>? ToPark(IReadOnlyList<Item> bag, IReadOnlyList<Item> incoming, Func<Item, bool> mayGo,
        Func<IReadOnlyList<Item>, IReadOnlyList<Item>, bool>? fits = null)
    {
        fits ??= (left, items) => InventoryRoom.FitsAll(left, items);
        ArgumentNullException.ThrowIfNull(bag);
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(mayGo);
        var left = bag.ToList();
        var park = new List<Item>();
        foreach (var item in bag.Where(mayGo).OrderByDescending(Cells))
        {
            if (fits(left, incoming))
                break;
            left.Remove(item);
            park.Add(item);
        }

        return fits(left, incoming) ? park : null;
    }

    // Whether an item is one the character or the mercenary would put on now, over what each wears.
    private Func<Item, bool> ToWear()
    {
        var items = _reader.ReadInventory().Items;
        var (player, mercenary) = (_roles.Player.Player(), Mercenary());
        var equipped = items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenaryWears = items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        return i => _items.IsUpgrade(i, player, equipped) || mercenary is not null && _items.IsMercenaryUpgrade(i, mercenary, mercenaryWears);
    }

    /// <summary>Whether <paramref name="item"/> could wait in the stash for a while: it may leave the bag, and the stash has room for it.</summary>
    /// <param name="item">What is carried.</param>
    public bool CanPark(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return MayPark(item) && RoomFor(item, shared: true) is not null;
    }

    // Not their tomes, their cube or a quest item: the character needs them out of town, and they are not theirs to lose in the stash.
    // (Nor what was just taken out to be sold: a Light Crossbow went back in, unsold, and was carried out again; run4274 20:06:21-20:06:29, 27 December 2026.)
    // (Nor a charm by whose Strength or Dexterity they wear what they wear.)
    private bool MayPark(Item item) =>
        !HoldingUp().Contains(item.Id) && !item.IsQuestItem && !ToSell.Contains(item.Id) && item.Class is not (ItemId.TomeOfTownPortal or ItemId.TomeOfIdentify or ItemId.HoradricCube);

    // Room for all of them, the bag laid out anew where a mover can (TakeAsync does so).
    private bool Fits(IReadOnlyList<Item> bag, IReadOnlyList<Item> incoming) =>
        Mover is null ? InventoryRoom.FitsAll(bag, incoming) : InventoryRoom.FitsLaidOut(bag, incoming);

    /// <summary>The charms an outfit stands on (<see cref="Items.GearEvaluator.CharmsHoldingUp"/>): they stay in the bag; null: none.</summary>
    public Func<MainPlayer, IReadOnlyList<Item>, IReadOnlyList<Item>>? CharmsHoldingUp { get; init; }

    private HashSet<UnitId> HoldingUp() => CharmsHoldingUp is { } holding ? [.. holding(_roles.Player.Player(), _reader.ReadInventory().Items).Select(c => c.Id)] : [];

    private List<Item> Bag() => [.. _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory)];

    // (Room asked for potions still to be bought, by an item of no unit: "20 potions", not the name of one twenty times.)
    private static string Named(IEnumerable<Item> items) => string.Join(", ", items.GroupBy(i => i.Id == default && i.IsPotion ? "potion" : WantedGuard.NameOf(i))
        .Select(g => g.Count() == 1 ? g.Key : $"{g.Count()} {g.Key}s"));

    // What was told to wait in the stash last, told again only once it is something else.
    private string? _toldWaiting;
}
