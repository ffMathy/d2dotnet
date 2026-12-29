using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Items.Packing;
using D2Dotnet.Data;
using D2Dotnet.Game;
using LibraryStashPanel = D2Dotnet.Automation.Steps.Panels.StashPanel;

namespace D2Dotnet.Automation.Town;

// What goes into the stash, and where: the personal tab, then every page of the shared one, each item where it leaves the most
// room (Items.Packing). With none free, what lies on a page is moved for it; only when no page can be laid out for it does the
// worst of the personal tab make way.

public sealed partial class StashService
{
    private string? _roomSaid;

    /// <summary>
    /// The carried unique and set items, gear for later and what the character has just replaced (<see cref="Former"/>), of no use now
    /// (not worn by them or the mercenary, not a charm, which works carried), and the runes and gems, put in the stash instead
    /// of being sold or dropped.
    /// </summary>
    internal async Task StoreTreasuresAsync(CancellationToken cancellationToken = default)
    {
        await StoreAsync(bases: false, new HashSet<UnitId>(), also: null, cancellationToken).ConfigureAwait(false);
        // (The parked loot before a treasure: it leaves the same room.)
        await SellParkedLootAsync(cancellationToken).ConfigureAwait(false);
        await SellWorseCopiesAsync(cancellationToken).ConfigureAwait(false);
        await KeepParkingRoomAsync(cancellationToken).ConfigureAwait(false);
        // (What was parked for a swap is carried again once what came off is stored.)
        await ReturnParkedAsync(cancellationToken).ConfigureAwait(false);
    }

    // The same, but the items of `but` (a swap's) left carried, and what `also` says put away too; for those nothing in the stash
    // makes way.
    internal Task StoreAsync(IReadOnlySet<UnitId> but, Func<Item, bool>? also, CancellationToken cancellationToken = default) => StoreAsync(bases: false, but, also, cancellationToken);

    /// <summary>
    /// The bag cleared once the runewords are made: <see cref="StoreTreasuresAsync"/>, and the bases no runeword was made in
    /// yet too (the crafter takes them out again). True when something came out of the stash to be sold, a better one in its place.
    /// </summary>
    internal async Task<bool> ClearBagAsync(CancellationToken cancellationToken = default)
    {
        await StoreAsync(bases: true, new HashSet<UnitId>(), also: null, cancellationToken).ConfigureAwait(false);
        return _reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Inventory && ToSell.Contains(i.Id));
    }

    private async Task StoreAsync(bool bases, IReadOnlySet<UnitId> but, Func<Item, bool>? also, CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        var player = _roles.Player.Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = Mercenary();
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var best = Outfits?.Best();
        // (Ammunition and the like stay with them; what beats one piece the character wears, but is in no best outfit, does not.)
        bool IsForNow(Item item) => best?.Holds(item.Id) ?? _items.IsUpgrade(item, player, equipped);
        bool StaysWithCharacter(Item item) => Wishes?.For(item) switch
        {
            { Kind: WishKind.Gear } => best is null || !_items.IsUpgrade(item, player, equipped),
            // (For a mercenary the character has; what waits for the next one waits in the stash: a runeword was carried for them, hired or not.)
            { Kind: WishKind.MercenaryGear } => mercenary is not null,
            _ => false,
        };
        bool IsBase(Item item) => bases && Wishes?.For(item) is { Kind: WishKind.Base } && StaysCarried?.Invoke(item) != true;
        // (The biggest first: the small ones fill what is left.)
        var idle = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && !ToSell.Contains(i.Id) && (IsOwnKeep(i) || IsBase(i)) && i.IsIdentified
                && !i.IsQuestItem && !_items.IsCharm(i) && !IsForNow(i) && !_items.IsWorthRepairing(i, player, equipped)
                && !StaysWithCharacter(i)
                && !(mercenary is not null && _items.IsMercenaryUpgrade(i, mercenary, mercenaryWears)))
            .Concat(inventory.Items.Where(i => also is not null && i.Location == ItemLocation.Inventory && !ToSell.Contains(i.Id) && also(i) && !_items.IsCharm(i)))
            // (The keys, organs and essences of the Pandemonium event and the like, quest items of no quest: stashed, as a
            // player keeps them; carried, the Key of Terror and an essence took the room a find needed, run3375.)
            .Concat(inventory.Items.Where(i => i.Location == ItemLocation.Inventory && i.IsCollectible))
            .DistinctBy(i => i.Id).Where(i => !but.Contains(i.Id))
            .OrderByDescending(Cells).ToList();
        // Runes and gems: stashed, not carried (eleven runes filled the inventory, and the free block for a big find was made
        // by dropping them); the crafter and the cube take out what they need. Without the stacking tabs the two gems for the
        // cube's rejuvenations stay with them.
        var stacks = _panel.Stash.Slots.Count > 0;
        var stack = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && RunewordCatalog.IsRune(i)).ToList();
        var gems = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && CubeRecipes.IsGem(i.Class)).ToList();
        var forRejuvenations = stacks ? [] : gems.Where(g => (g.IsChippedGem || g.IsStandardGem) && SocketBases?.KeepsGem(g.Class) != true).Take(2).ToList();
        stack.AddRange(gems.Where(g => !forRejuvenations.Contains(g)));
        stack.RemoveAll(i => stacks && KeepPolicy.IsStackFull(i, inventory.Items));
        // Runes and gems left in the personal tab (stashed before the gems and runes tabs were used): moved to them.
        var loose = stacks
            ? inventory.Items.Where(i => i.Location == ItemLocation.Stash && LibraryStashPanel.StackTab(i) is not null && _panel.SlotCentre(i) is not null && !KeepPolicy.IsStackFull(i, inventory.Items)).ToList()
            : [];
        if (!stacks)
            idle.AddRange(stack);
        if (idle.Count == 0 && (!stacks || stack.Count + loose.Count == 0))
            return;
        if (!await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return;
        SayRoom();
        if (stacks)
            await StoreStackedAsync(stack, loose, cancellationToken: cancellationToken).ConfigureAwait(false);
        // (The page shown: 0 the personal tab; -1 not known.)
        var shown = stacks && stack.Count + loose.Count > 0 ? -1 : 0;
        foreach (var item in idle)
            shown = await StoreOneAsync(item, player, shown, sold: bases, cancellationToken).ConfigureAwait(false);

        _roles.Proof.Proof("stashed");
        _roles.Panels.ClosePanels();
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    // One item into the stash; the page shown after it. Once the loot is sold, a treasure of no use to them that finds no room is sold too.
    private async Task<int> StoreOneAsync(Item item, MainPlayer player, int shown, bool sold, CancellationToken cancellationToken)
    {
        // (Runes are looked for in their own stash: no page others put their own on.)
        var shared = LibraryStashPanel.StackTab(item) is null;
        var found = RoomFor(item, shared);
        // (A treasure of no use to them takes no cell of the room kept for parking: the stash stays as full as before, a
        // worse one making way or this one sold.)
        if (found is not null && IsUnwanted(item) && _items.IsTreasure(item) && FreeCells() - Cells(item) < ParkingReserve)
            found = null;
        if (found is not { } room)
        {
            // (No treasure makes way for what the character wore before, for a base or for gear the character cannot wear yet.)
            if (!_items.IsTreasure(item) && !IsWantedGear(item))
            {
                if (Former?.Holds(item) == true)
                {
                    Log(_logger, $"The stash has no room for the {item.Info?.Name ?? item.Class.ToString()} the character wore before: let go.");
                    Former.Forget(item);
                }

                return shown;
            }

            // The stash full, every page: what is worth less to them and to the mercenary taken out to be sold, so the better one
            // goes in its place.
            if (!await SwapOutWorseAsync(item, player, cancellationToken).ConfigureAwait(false))
            {
                // The one worth least is the one sold, stashed or carried. (The mark of one taken out to be sold is gone
                // with a new game: a Unique BreastPlate worth nothing was carried on from then, six cells.)
                // (What others of the account put on the shared pages is not theirs to judge or to sell.)
                var others = OnPage(0).Where(s => _items.IsTreasure(s) && IsUnwanted(s)).Select(s => Worth(s, player)).ToList();
                var least = IsUnwanted(item) && (others.Count == 0 || WorthLeast(Worth(item, player), others));
                // (Kept while the stash has room, and it has none, nor the bag any for what is worth less: a Unique Bardiche carried on took 8 cells, the worse ones could
                // not come out for want of them, and the base for Larzuk's sockets waited in the stash; run4269 18:32:06-18:32:35, 27 December 2026.)
                var stuck = !least && sold && IsUnwanted(item);
                if (least || stuck)
                    ToSell.Add(item.Id);
                _roles.Proof.Failure($"The stash has no room for the {WantedGuard.NameOf(item)}{(least ? ", worth no more than anything in it: to be sold."
                    : stuck ? ", nor the bag for anything worth less out of it: to be sold." : ": carried on.")}");
                // (The tab shown now is not known: the stash may have been opened anew for the swap.)
                return -1;
            }

            shown = 0;
            // (Laid in the worse one's place already, the bag too full to take that out first: TradePlacesAsync.)
            if (_reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location is ItemLocation.Stash or ItemLocation.SharedStash))
                return shown;
            if (RoomFor(item, shared) is not { } freed)
            {
                _roles.Proof.Failure($"Swapped out, but still no room for the {WantedGuard.NameOf(item)}: carried on.");
                return shown;
            }

            room = freed;
        }

        var why = Wishes?.For(item) is { Kind: not WishKind.Treasure } wish ? wish.Reason : "of no use now";
        return await PlaceAsync(item, room, shown, why, cancellationToken).ConfigureAwait(false);
    }

    // The item put in the stash at the room found for it; the page shown after it.
    private async Task<int> PlaceAsync(Item item, (int Page, IReadOnlyList<ItemMove> Moves, (int X, int Y) Place) room, int shown, string why,
        CancellationToken cancellationToken)
    {
        if (shown != room.Page)
            await ShowPageAsync(room.Page, cancellationToken).ConfigureAwait(false);
        shown = room.Page;
        if (room.Moves.Count > 0)
        {
            Log(_logger, $"{room.Moves.Count} of the things {PageName(room.Page)} moved, for room for the {WantedGuard.NameOf(item)}.");
            if (Mover is null || !await Mover.OnPageAsync(_ui, room.Moves, cancellationToken).ConfigureAwait(false))
                return -1;
        }

        var (width, height) = ItemGrid.SizeOf(item);
        var now = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
        _ui.ClickRightPanel(_inventory.CentreOf(now));
        if (!await WaitAsync(() => OnCursor()?.Id == item.Id, 2, cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"Could not pick up the {item.Quality} {item.Class} to stash it.");
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return shown;
        }

        _ui.ClickLeftPanel(_panel.CentreOfCells(room.Place, width, height));
        if (await WaitAsync(() => _reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location is ItemLocation.Stash or ItemLocation.SharedStash), 2, cancellationToken).ConfigureAwait(false))
            Log(_logger, $"Stashed the {item.Quality} {item.Class}{(room.Page > 0 ? $" on page {room.Page} of the shared tab" : "")}: {why}.");
        else
        {
            // (Where it was laid and what lay there by the reader, to find why: a Unique Halberd three times in a row with
            // room read on the page, run3757 01:36:39-01:38:47.)
            var there = OnPage(room.Page).Where(i => i.Id != item.Id && ItemGrid.SizeOf(i) is var (w, h)
                && i.Position.X < room.Place.X + width && room.Place.X < i.Position.X + w && i.Position.Y < room.Place.Y + height && room.Place.Y < i.Position.Y + h);
            var held = OnCursor();
            _roles.Proof.Failure($"Could not stash the {item.Quality} {item.Class}; putting it back. (Laid {PageName(room.Page)} at {room.Place.X},{room.Place.Y}, "
                + $"{width}x{height}; read there: [{string.Join(", ", there.Select(i => $"{i.Class} at {i.Position.X},{i.Position.Y}"))}]; on the cursor after: {held?.Class.ToString() ?? "nothing"}{(held is not null && held.Id != item.Id ? " (another)" : "")}.)");
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        return shown;
    }

    // The first page, the personal tab before the shared ones, with a place free for the item; else the first where one is
    // made by moving what lies there. Null: the stash is full for it, every page.
    private (int Page, IReadOnlyList<ItemMove> Moves, (int X, int Y) Place)? RoomFor(Item item, bool shared)
    {
        var (width, height) = ItemGrid.SizeOf(item);
        var inventory = _reader.ReadInventory();
        var pages = Enumerable.Range(0, shared ? inventory.SharedStashPages + 1 : 1).Select(p => (Page: p, Items: OnPage(p, inventory))).ToList();
        foreach (var (page, items) in pages)
        {
            if (ItemPacking.PlaceOnPage(items, width, height) is { } place)
                return (page, [], place);
        }

        foreach (var (page, items) in Mover is null ? [] : pages)
        {
            if (ItemPacking.RoomOnPage(items, width, height) is { } room)
                return (page, room.Moves, room.Place);
        }

        return null;
    }

    private List<Item> OnPage(int page, Inventory? inventory = null) =>
        [.. (inventory ?? _reader.ReadInventory()).Items.Where(i => page == 0 ? i.Location == ItemLocation.Stash : i.Location == ItemLocation.SharedStash && i.Page == page)];

    private Task ShowPageAsync(int page, CancellationToken cancellationToken) =>
        ShowAsync(page == 0 ? LibraryStashPanel.PersonalTab : LibraryStashPanel.SharedTab, page, cancellationToken);

    private static string PageName(int page) => page == 0 ? "in their own stash" : $"on page {page} of the shared stash";

    /// <summary>
    /// The cells kept free in the stash, all its pages together, for what is parked to make room in the bag
    /// (<see cref="ParkForAsync"/>): the cube's rejuvenations bring three healing and three mana potions and a gem in at
    /// once, and a large charm's room beside them. (Run3602, 19 December 2026: every page full of uniques and sets of no use
    /// to them, "No room in the stash to park the Grand Charm", no rejuvenation made, and the character was driven from Terror's End to
    /// town again and again.)
    /// </summary>
    internal const int ParkingReserve = 9;

    // Free cells on every page the character reaches (their own and the shared ones).
    private int FreeCells()
    {
        var inventory = _reader.ReadInventory();
        return Enumerable.Range(0, inventory.SharedStashPages + 1).Sum(p => ItemGrid.Stash(OnPage(p, inventory)).FreeCells);
    }

    // The worse copy of a unique or set item there are two of, on their own page or a shared one, taken out for this visit's sale, unless something wants it. (Eight such pairs took the
    // room of finds; the user, 28 December 2026: "selling worse duplicates is fine".)
    private async Task SellWorseCopiesAsync(CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        var bag = Bag();
        var going = new List<Item>();
        foreach (var item in KeepPolicy.WorseCopies(Enumerable.Range(0, inventory.SharedStashPages + 1).SelectMany(p => OnPage(p, inventory))).Where(IsUnwanted))
        {
            if (Fits(bag, [.. going, item]))
                going.Add(item);
        }

        if (going.Count == 0)
            return;
        Log(_logger, $"The {string.Join(" and the ", going.Select(WantedGuard.NameOf))}: the stash has a better one of the same, taken out to be sold.");
        await TakeToSellAsync(going, "to be sold, a better one is kept", cancellationToken).ConfigureAwait(false);
    }

    // Taken into the bag and marked for this visit's sale.
    private async Task TakeToSellAsync(IReadOnlyList<Item> going, string why, CancellationToken cancellationToken)
    {
        await TakeAsync(going, why, cancellationToken).ConfigureAwait(false);
        var carried = Bag().Select(i => i.Id).ToHashSet();
        ToSell.UnionWith(going.Select(g => g.Id).Where(carried.Contains));
    }

    // While the stash has less than ParkingReserve free, the treasures of no use to them on their own page that are worth least
    // for their cells taken out, to be sold in this visit. (What others of the account put on the shared pages is not theirs.)
    private async Task KeepParkingRoomAsync(CancellationToken cancellationToken)
    {
        var free = FreeCells();
        if (free >= ParkingReserve)
            return;
        var player = _roles.Player.Player();
        var going = new List<Item>();
        foreach (var item in OnPage(0).Where(s => _items.IsTreasure(s) && !s.IsQuestItem && !s.IsRuneword && IsUnwanted(s))
                     .OrderBy(s => Worth(s, player) / Cells(s)))
        {
            if (free >= ParkingReserve)
                break;
            going.Add(item);
            free += Cells(item);
        }

        if (going.Count == 0)
            return;
        Log(_logger, $"The stash keeps {ParkingReserve} cells free to park in: the {string.Join(" and the ", going.Select(WantedGuard.NameOf))}, of no use to them and worth least, taken out to be sold.");
        await TakeToSellAsync(going, "to be sold, for room to park in", cancellationToken).ConfigureAwait(false);
    }

    private static int Cells(Item item) => ItemGrid.SizeOf(item) is var (width, height) ? width * height : 1;

    // The pages read and the free cells of each, when they have changed.
    private void SayRoom()
    {
        var inventory = _reader.ReadInventory();
        int Free(int page) => ItemGrid.Stash(OnPage(page, inventory)).FreeCells;
        var line = $"Room in the stash: {Free(0)} cells in their own, and on the {inventory.SharedStashPages} shared pages "
            + string.Join(", ", Enumerable.Range(1, inventory.SharedStashPages).Select(Free)) + ".";
        if (line == _roomSaid)
            return;
        _roomSaid = line;
        Log(_logger, line);
    }

    // What the character keeps is for the wish list to say, and with it IOutfits.Keeps: a good shield waits for its sword, whatever the character
    // holds now. Anything wanted goes before anything that is not.
    // (A runeword some mercenary to come may wear is no more than a treasure: nothing makes way for it.)
    private bool IsWantedGear(Item item) => Wishes?.For(item) switch
    {
        { Kind: WishKind.Gear or WishKind.LaterGear } => true,
        { Kind: WishKind.MercenaryGear } => Mercenary() is not null,
        _ => false,
    };

    private bool IsUnwanted(Item item) => Wishes?.For(item) is null or { Kind: WishKind.Treasure };

    // Among the treasures nobody wants, which is let go first: the more of what one is worth to them and to a mercenary; a
    // broken one as the smith gives it back (broken it scores nothing, and was the one sold whatever it is), but an ethereal
    // one, which no smith repairs.
    private double Worth(Item item, MainPlayer player)
    {
        if (IsWantedGear(item))
            return double.PositiveInfinity;
        var whole = KeepPolicy.IsBroken(item) && !item.IsEthereal ? GearEvaluator.Repaired(item) : item;
        return Math.Max(_items.Score(whole, player.Class) ?? 0, _items.MercenaryScore(whole) ?? 0);
    }

    /// <summary>
    /// With every page full: the stashed treasures worth least for the cells they take, together worth less than the new one,
    /// taken into the inventory and marked to be sold, so that it fits in their place. True when it does.
    /// </summary>
    private async Task<bool> SwapOutWorseAsync(Item better, MainPlayer player, CancellationToken cancellationToken)
    {
        if (GivingWay(better, OnPage(0), player) is not { Count: > 0 } worse)
            return false;
        Log(_logger, $"The {string.Join(" and the ", worse.Select(WantedGuard.NameOf))} make{(worse.Count == 1 ? "s" : "")} room for the {WantedGuard.NameOf(better)}, "
            + $"which is worth more to them ({(IsWantedGear(better) ? Wishes!.For(better)!.Reason : $"{Worth(better, player):F0} against {worse.Sum(w => Worth(w, player)):F0}")}): taken out to be sold.");
        var taken = await TakeAsync(worse, "to be sold, a better one stashed in its place", cancellationToken: cancellationToken).ConfigureAwait(false);
        // (TakeAsync closes the stash: open again, the bag beside it, for the trade. With the least of those worth less whose place the better one can take: a Cleaver of 2x3
        // cannot give way to a Bardiche of 2x4 in a full stash; run4269 18:32:34, 27 December 2026.)
        if (!taken && _reader.ReadInventory() is var full && !full.Items.Any(i => i.Location == ItemLocation.Inventory && worse.Any(w => w.Id == i.Id))
            && Lesser(better, OnPage(0, full), player).OrderBy(i => Worth(i, player)).FirstOrDefault(i => TradeOf(better, i, full) is { Over: not null, Into: not null }) is { } traded
            && await OpenAsync(cancellationToken).ConfigureAwait(false)
            && await TradePlacesAsync(better, traded, cancellationToken).ConfigureAwait(false))
            return true;
        // (What did come out is sold, with the others still in the stash too.)
        var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).Select(i => i.Id).ToHashSet();
        ToSell.UnionWith(worse.Select(w => w.Id).Where(carried.Contains));
        await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return taken;
    }

    // The stash full and the bag too full to take the worse one out: the better one laid over it, which the game answers by
    // handing the worse one up onto the cursor, and that put in the bag where the better one lay. (A Set Kite Shield and the
    // Set Short War Bow it was to replace went round so three times a visit, every visit, the shield carried on and the bag
    // full, and the Hellforge Hammer then found no room: run3543 13:33:51.) False when it cannot be done so.
    private async Task<bool> TradePlacesAsync(Item better, Item worse, CancellationToken cancellationToken)
    {
        var inventory = _reader.ReadInventory();
        if (inventory.Items.FirstOrDefault(i => i.Id == better.Id) is not { Location: ItemLocation.Inventory } held || worse.Location != ItemLocation.Stash)
        {
            Log(_logger, $"No trading places: the {WantedGuard.NameOf(better)} is {inventory.Items.FirstOrDefault(i => i.Id == better.Id)?.Location.ToString() ?? "gone"}, the {WantedGuard.NameOf(worse)} {worse.Location}.");
            return false;
        }

        var (width, height) = ItemGrid.SizeOf(better);
        var (worseWidth, worseHeight) = ItemGrid.SizeOf(worse);
        var (over, back) = TradeOf(held, worse, inventory);
        if (over is not { } place || back is not { } into)
        {
            Log(_logger, $"No trading places: {(over is null ? $"no place where the {WantedGuard.NameOf(better)} ({width}x{height}) covers the {WantedGuard.NameOf(worse)} ({worseWidth}x{worseHeight}) alone" : $"no room in the bag for the {WantedGuard.NameOf(worse)} with the {WantedGuard.NameOf(better)} out")}.");
            return false;
        }

        await ShowPageAsync(0, cancellationToken).ConfigureAwait(false);
        _ui.ClickRightPanel(_inventory.CentreOf(held));
        if (!await WaitAsync(() => OnCursor()?.Id == better.Id, 2, cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"No trading places: the {WantedGuard.NameOf(better)} was not picked up from the bag (on the cursor: {OnCursor()?.Class.ToString() ?? "nothing"}).");
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return false;
        }

        _ui.ClickLeftPanel(_panel.CentreOfCells(place, width, height));
        if (!await WaitAsync(() => OnCursor()?.Id == worse.Id, 2, cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure($"The {WantedGuard.NameOf(better)} laid on the {WantedGuard.NameOf(worse)} in the stash did not trade places with it.");
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return false;
        }

        _ui.ClickRightPanel(_inventory.CentreOfCells(into, worseWidth, worseHeight));
        if (!await WaitAsync(() => OnCursor() is null, 2, cancellationToken).ConfigureAwait(false))
            await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        ToSell.Add(worse.Id);
        Log(_logger, $"The {WantedGuard.NameOf(better)} laid in the stash in the place of the {WantedGuard.NameOf(worse)}, which came into the bag to be sold: the bag had no room to take it out first.");
        return true;
    }

    // Where the better one, carried, covers the worse one alone on their own page, its corner nearest the worse one's; and where the worse one goes in the bag: the better
    // one's place, or any free with the better one gone.
    private ((int X, int Y)? Over, (int X, int Y)? Into) TradeOf(Item better, Item worse, Inventory inventory)
    {
        var (width, height) = ItemGrid.SizeOf(better);
        var (worseWidth, worseHeight) = ItemGrid.SizeOf(worse);
        var stash = ItemGrid.Stash(OnPage(0, inventory));
        var over = stash.Positions(width, height).Where(p => stash.Covering(p.X, p.Y, width, height) is [var only] && only.Id == worse.Id)
            .OrderBy(p => Math.Abs(p.X - worse.Position.X) + Math.Abs(p.Y - worse.Position.Y)).Select(p => ((int X, int Y)?)p).FirstOrDefault();
        var bag = ItemGrid.Inventory(inventory.Items.Where(i => i.Id != better.Id));
        return (over, bag.FitsAt(better.Position.X, better.Position.Y, worseWidth, worseHeight) ? (better.Position.X, better.Position.Y) : bag.FreePlace(worseWidth, worseHeight));
    }

    // The stored treasures no plan of theirs wants that are worth less than the better one, those worth least for their cells first.
    private List<Item> Lesser(Item better, IReadOnlyList<Item> stored, MainPlayer player)
    {
        var worth = Worth(better, player);
        // (Not what is of use now, or soon.)
        return [.. stored.Where(i => _items.IsTreasure(i) && !i.IsQuestItem && !i.IsRuneword && Worth(i, player) < worth && IsUnwanted(i)).OrderBy(i => Worth(i, player) / Cells(i))];
    }

    // Of the treasures no plan of theirs wants, the worst for their cells first, until the better one fits; those it does not
    // take after all left. Null when they would be worth as much as it is.
    private IReadOnlyList<Item>? GivingWay(Item better, IReadOnlyList<Item> stored, MainPlayer player)
    {
        var (width, height) = ItemGrid.SizeOf(better);
        var worth = Worth(better, player);
        var free = ItemGrid.Stash(stored).FreeCells;
        bool Fits(IReadOnlyList<Item> without) => free + without.Sum(Cells) >= width * height
            && stored.Where(s => !without.Contains(s)).ToList() is var left
            && (Mover is null ? ItemPacking.PlaceOnPage(left, width, height) is not null : ItemPacking.RoomOnPage(left, width, height) is not null);
        var worse = Lesser(better, stored, player);
        // (One alone, the worst that will do, before several.)
        if (worse.OrderBy(i => Worth(i, player)).FirstOrDefault(i => Fits([i])) is { } one)
            return [one];
        var going = new List<Item>();
        foreach (var item in worse)
        {
            going.Add(item);
            if (going.Sum(i => Worth(i, player)) >= worth)
                return null;
            if (!Fits(going))
                continue;
            foreach (var needless in going.OrderByDescending(i => Worth(i, player)).ToList())
            {
                if (Fits(going.Where(g => g != needless).ToList()))
                    going.Remove(needless);
            }

            return going;
        }

        return null;
    }
}
