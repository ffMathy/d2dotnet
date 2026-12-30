using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using LibraryStashPanel = D2Dotnet.Automation.Steps.Panels.StashPanel;

namespace D2Dotnet.Automation.Town;

// Stage 38 of the architecture's migration: the SampleBot's StashPanel.cs, what goes in the stash and what comes out
// (TakeUpgrades, Take, StoreTreasures, StoreStacked, Open, FreePlace, SwapOutWorse and the treasures to sell), moved
// verbatim with its comments. The panel's geometry, tabs and slots are the library's Steps.Panels.StashPanel (stage 21);
// what an item is worth and to whom is the stash policy (Items.IStashPolicy, stage 39: the seam ILegacyItems before, over
// the SampleBot's ItemRules). The statics _summarized and ToSell are this service's state (one bot, one service: as long-lived).

/// <summary>
/// The stash: unique and set items of no use now kept in the personal tab, or with that full on the shared tab's pages
/// (the one worth least is sold only when none of them has room, however what lies on them is moved), runes and gems on their stacking tabs, and what has
/// become of use taken out again.
/// </summary>
public sealed partial class StashService
{
    /// <summary>The gems kept for the cube's socket recipes; null: none is.</summary>
    public Items.ISocketBases? SocketBases { get; init; }

    /// <summary>What the character wore before and keeps for now: stashed as the treasures are, taken back when better again, taken out to be sold when its time is over.</summary>
    public FormerGear? Former { get; init; }

    /// <summary>What the character wants now: never taken out to be sold; gear for later is stashed, and taken back once the character can wear it. Null: none is known.</summary>
    public IWishList? Wishes { get; init; }

    /// <summary>Moves what lies in the bag and on the pages when that makes room; null: nothing is moved.</summary>
    public ItemMover? Mover { get; init; }

    /// <summary>A base carried on, not stashed (Larzuk's sockets wait for it); null: none is.</summary>
    public Func<Item, bool>? StaysCarried { get; init; }

    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly LibraryStashPanel _panel;
    private readonly InventoryPanel _inventory;
    private readonly GameUi _ui;
    private readonly TownServiceRoles _roles;
    private readonly IStashPolicy _items;
    private readonly ILogger _logger;
    private bool _summarized;

    /// <summary>The stash through <paramref name="panel"/>, clicked through <paramref name="ui"/>.</summary>
    /// <param name="reader">The inventory, the stash and the menus.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="panel">The stash's panel: tabs, grid, slots.</param>
    /// <param name="inventory">The inventory panel.</param>
    /// <param name="ui">The panels' clicks (the bot's own).</param>
    /// <param name="roles">The roles that were the SampleBot's (them, the town, what the character carries, the cursor, the panels, the clicks, the pictures).</param>
    /// <param name="items">What an item is worth and to whom (the stash policy over the gear rules).</param>
    /// <param name="logger">The log lines.</param>
    public StashService(GameReader reader, IGameClock clock, LibraryStashPanel panel, InventoryPanel inventory, GameUi ui,
        TownServiceRoles roles, IStashPolicy items, ILogger<StashService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(panel);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(roles);
        ArgumentNullException.ThrowIfNull(items);
        (_reader, _clock, _panel, _inventory, _ui, _roles, _items) = (reader, clock, panel, inventory, ui, roles, items);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The stashed treasures taken out to be sold (a better one took their place): sold at the next sale.</summary>
    public HashSet<UnitId> ToSell { get; } = [];

    /// <summary>A new game: its unit ids are other items, none of them to be sold.</summary>
    public void ForgetGame()
    {
        ToSell.Clear();
        // (_parked is kept: matched by what each is in the new game.)
    }

    /// <summary>
    /// The stashed unique and set items, and what the character wore before, that are now of use (the character or the mercenary would wear them; the best one for
    /// each slot), taken into the inventory for the wearing of upgrades and the mercenary's gear.
    /// </summary>
    internal async Task TakeUpgradesAsync(CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        var player = _roles.Player.Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = Mercenary();
        // (With what the bag carries that they can wear: taken off the one before at a swap, worn by the new one a step later. A Studded
        // Leather was taken from the stash "of use now" beside their own Hard Leather in the bag, and put back, at every hire;
        // run3949 20:28:56, 23 December 2026.)
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary
            || (i.Location == ItemLocation.Inventory && mercenary is not null && _items.IsMercenaryUpgrade(i, mercenary, []))).ToList();
        var stashed = inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && (IsOwnKeep(i) || Wishes?.For(i) is { Kind: WishKind.Gear or WishKind.MercenaryGear })).ToList();
        if (!_summarized)
        {
            _summarized = true;
            var all = inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash).ToList();
            Log(_logger, $"The stash holds {all.Count} items, {stashed.Count} unique, set or worn before"
                         + (stashed.Count > 0 ? $": {string.Join(", ", stashed.Select(i => $"{i.Quality} {i.Class}"))}." : "."));
        }
        // (With the whole outfits weighed, what the best one has of it: a shield with its sword, a helm of a set.)
        var best = Outfits?.Best();
        // (Not while the act's resistances are still worked out, some seconds after a start or in a new act: the War Boots of Nightmare were the best by what was known at 10:12:11, taken
        // out at 10:12:19 and put back at 10:12:22, the act known since 10:12:14; run4244, and run4243 10:03:31, 27 December 2026. The next visit takes what is better then.)
        var weighed = GearWeighed?.Invoke() != false;
        var forCharacter = !weighed ? [] : stashed.Where(i => best?.Holds(i.Id) ?? _items.IsUpgrade(i, player, equipped))
            .GroupBy(_items.SlotOf).Select(g => g.MaxBy(i => _items.Score(i, player.Class) ?? 0)!).ToList();
        // (An outfit's pieces are better together: taken all at once or none. 2026-12-16: the Stealth armour, the Magefist
        // and Tearhaunch were the best outfit; the bag had no room for the armour, the gauntlets came alone, were worth
        // nothing without it, and went back to the stash after a walk round the town.)
        // With too little room, what the bag carries is parked in the stash for a while (ParkForAsync).
        if (best is not null && forCharacter.Count > 1 && !await ParkForAsync(forCharacter, new HashSet<UnitId>(), cancellationToken).ConfigureAwait(false))
        {
            Log(_logger, $"No room in the bag for all of the outfit's {Named(forCharacter)} from the stash: none taken, as one alone is not the outfit.");
            forCharacter = [];
        }
        var forMercenary = mercenary is null
            ? []
            : stashed.Where(i => _items.IsMercenaryUpgrade(i, mercenary, mercenaryWears))
                .GroupBy(i => _items.MercenarySlotOf(i, mercenary.Class)).Select(g => g.MaxBy(i => _items.MercenaryScore(i) ?? 0)!);
        var wanted = forCharacter.Concat(forMercenary).DistinctBy(i => i.Id).ToList();
        // (Room for one piece too, the mercenary's as well: their Malice lay in the stash two visits long, "No room to take the Normal Pike", with a bag
        // of charms, while they died four times in 20 minutes; run4074-4075 08:22-08:44, 25 December 2026.)
        if (wanted.Count > 0)
            await ParkForAsync(wanted, new HashSet<UnitId>(), cancellationToken).ConfigureAwait(false);
        await TakeAsync(wanted, "of use now", cancellationToken: cancellationToken).ConfigureAwait(false);

        // What the character wore before and has no more use for.
        foreach (var over in Former?.LetGo(inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && !_items.IsUpgrade(i, player, equipped)
            && Outfits?.Keeps(i) != true)) ?? [])
        {
            if (!await TakeAsync([over], "worn before and not missed since, to be sold", cancellationToken: cancellationToken).ConfigureAwait(false))
                break;
            ToSell.Add(over.Id);
            Former!.Forget(over);
        }
    }

    /// <summary>False while what gear is best where the character is may still change (<see cref="ResistNeeds.IsKnownFor"/>): none is taken out for them; null: never.</summary>
    public Func<bool>? GearWeighed { get; init; }

    /// <summary>The best outfit of all the character has, now and a few levels on: what is part of it is kept; null: not asked.</summary>
    public IOutfits? Outfits { get; init; }

    // A unique or set item, what the character wore before and keeps for now, what is for a few levels on, or a part of the best outfit, now or soon.
    private bool IsOwnKeep(Item item) => _items.IsTreasure(item) || Former?.Holds(item) == true || Wishes?.For(item) is { Kind: WishKind.LaterGear or WishKind.MercenaryGear or WishKind.Craft }
                                         || (Outfits is { } outfits && item.IsIdentified && _items.SlotOf(item) != GearSlot.None && outfits.Keeps(item));

    /// <summary>Takes everything out of the Horadric Cube into the bag (<see cref="HoradricCube.EmptyCubeAsync"/>); null: what is wanted from it is looked for in the stash.</summary>
    public Func<CancellationToken, Task<bool>>? EmptyCube { get; init; }

    /// <summary>Takes the stashed items into the inventory (runes for a runeword, gear to wear); true when all came.</summary>
    internal async Task<bool> TakeAsync(IReadOnlyList<Item> wanted, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (wanted.Count == 0)
            return true;
        var all = true;
        // (What lies in the Horadric Cube comes out of it, not from the stash's cells of the same place: the Spirit sword stayed in it, and a charm was taken in its stead;
        // run4542 20:28:00, 30 December 2026.)
        if (EmptyCube is { } empty && wanted.Any(i => i.Location == ItemLocation.Cube))
        {
            var cubed = wanted.Where(i => i.Location == ItemLocation.Cube).ToList();
            await empty(cancellationToken).ConfigureAwait(false);
            var carried = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Inventory).Select(i => i.Id).ToHashSet();
            all = cubed.TrueForAll(i => carried.Contains(i.Id));
            wanted = [.. wanted.Where(i => i.Location != ItemLocation.Cube)];
            if (wanted.Count == 0)
                return all;
        }

        if (!await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        // The tab shown, and of the shared tab its page (1 to 3; 0 on the others).
        (int Tab, int Page) shown = (LibraryStashPanel.PersonalTab, 0);
        foreach (var item in wanted)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            if (await BagPlaceAsync(width, height, cancellationToken).ConfigureAwait(false) is not { } place)
            {
                Log(_logger, $"No room to take the {item.Quality} {item.Class} from the stash.");
                all = false;
                continue;
            }

            // A gem or rune of a stack: its tab shown, a click on its slot gives one (a new unit) onto the cursor.
            var stacked = item.Location == ItemLocation.StackedStash;
            (int Tab, int Page) on = stacked ? (LibraryStashPanel.StackTab(item) ?? LibraryStashPanel.MaterialsTab, 0)
                : item.Location == ItemLocation.SharedStash ? (LibraryStashPanel.SharedTab, item.Page) : (LibraryStashPanel.PersonalTab, 0);
            if (shown != on)
            {
                await ShowAsync(on.Tab, on.Page, cancellationToken).ConfigureAwait(false);
                shown = on;
            }

            var carriedBefore = _reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && i.Class == item.Class);
            if (stacked)
            {
                if (_panel.SlotCentre(item) is not { } slot)
                {
                    _roles.Proof.Failure($"No slot known for the stacked {item.Class}.");
                    all = false;
                    continue;
                }

                _ui.ClickLeftPanel(slot);
            }
            else
                _ui.ClickLeftPanel(_panel.CentreOf(item));

            if (!await WaitAsync(() => OnCursor() is { } held && (stacked ? held.Class == item.Class : held.Id == item.Id), 2, cancellationToken).ConfigureAwait(false))
            {
                _roles.Proof.Failure($"Could not pick up the stashed {item.Quality} {item.Class}.");
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                all = false;
                continue;
            }

            _ui.ClickRightPanel(_inventory.CentreOfCells(place, width, height));
            if (await WaitAsync(() => _reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.Inventory && i.Class == item.Class) > carriedBefore, 2, cancellationToken).ConfigureAwait(false))
                Log(_logger, $"Took the {item.Quality} {item.Class} from the stash{(stacked ? "'s stacks" : "")}: {why}.");
            else
            {
                _roles.Proof.Failure($"Could not put the stashed {item.Quality} {item.Class} in the inventory.");
                all = false;
            }
        }

        _roles.Proof.Proof("taken from the stash");
        _roles.Panels.ClosePanels();
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return all;
    }

    /// <summary>
    /// Puts carried runes and gems, and those lying loose in the personal tab, on the gems and runes tabs, where each
    /// kind stacks in its slot (the stash open).
    /// </summary>
    private async Task StoreStackedAsync(IReadOnlyList<Item> carried, IReadOnlyList<Item> loose, CancellationToken cancellationToken = default)
    {
        var moved = 0;
        foreach (var item in loose.Concat(carried))
        {
            var fromStash = item.Location == ItemLocation.Stash;
            var before = _reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.StackedStash && i.Class == item.Class);
            if (fromStash)
            {
                await _panel.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
                _ui.ClickLeftPanel(_panel.CentreOf(item));
            }
            else
                _ui.ClickRightPanel(_inventory.CentreOf(_reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item));

            if (!await WaitAsync(() => OnCursor()?.Id == item.Id, 2, cancellationToken).ConfigureAwait(false))
            {
                _roles.Proof.Failure($"Could not pick up the {item.Class} to put it on its stash tab.");
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }

            await _panel.ShowTabAsync(LibraryStashPanel.StackTab(item)!.Value, cancellationToken: cancellationToken).ConfigureAwait(false);
            _ui.ClickLeftPanel(_panel.SlotCentre(item)!.Value);
            if (await WaitAsync(() => _reader.ReadInventory().Items.Count(i => i.Location == ItemLocation.StackedStash && i.Class == item.Class) > before, 2, cancellationToken).ConfigureAwait(false))
                moved++;
            else
            {
                _roles.Proof.Failure($"The {item.Class} did not go on its stash tab; putting it back.");
                if (fromStash)
                    await _panel.ShowTabAsync(LibraryStashPanel.PersonalTab, cancellationToken: cancellationToken).ConfigureAwait(false);
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        if (moved > 0)
        {
            Log(_logger, $"Put {moved} runes and gems on the stash's gems and runes tabs ({loose.Count} of them from the personal tab).");
            _roles.Proof.Proof("runes and gems stacked");
        }
    }

    // The open inside the stash's own commands: they run inside a command already, so no second command around it.
    private Task<bool> OpenAsync(CancellationToken cancellationToken = default) => OpenStashAsync(cancellationToken);

    /// <summary>The open itself, as <see cref="OpenStash"/>'s handler runs it.</summary>
    /// <param name="cancellationToken">The host's token.</param>
    internal async Task<bool> OpenStashAsync(CancellationToken cancellationToken = default)
    {
        _roles.Panels.ClosePanels();
        if (!await _roles.Bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.Bank, () => _reader.ReadMenus().Stash), cancellationToken).ConfigureAwait(false))
        {
            _roles.Proof.Failure("Could not open the stash.");
            return false;
        }

        await _panel.ShowPersonalTabOnceOpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _inventory.OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    // A tab of the open stash shown; of the shared tab, the page (1 the first).
    private Task ShowAsync(int tab, int page, CancellationToken cancellationToken) =>
        tab == LibraryStashPanel.SharedTab ? _panel.ShowSharedPageAsync(page - 1, cancellationToken) : _panel.ShowTabAsync(tab, cancellationToken);

    private Monster? Mercenary() =>
        _reader.ReadMonsters().FirstOrDefault(m => m.IsMercenary && m.GetStat(StatId.Life) > 0);

    // Where an item of the size goes in the open bag, things in it moved for it when that is what it takes.
    private async Task<(int X, int Y)?> BagPlaceAsync(int width, int height, CancellationToken cancellationToken) =>
        Mover is { } mover
            ? await mover.RoomInBagAsync(_ui, width, height, cancellationToken).ConfigureAwait(false)
            : InventoryPanel.FreePlace(_reader.ReadInventory().Items, width, height);

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    /// <summary>The top-left cell of the place on a page of the stash where an item of the size leaves the most room, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> stashed, int width, int height) =>
        Items.Packing.ItemPacking.PlaceOnPage(stashed, width, height);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) => TownWaits.WaitAsync(_clock, condition, seconds, "StashPanel.Wait", cancellationToken);

    /// <summary>Whether a treasure worth <paramref name="worth"/> is worth no more than any of the <paramref name="stashed"/> (with none stashed, it is not judged).</summary>
    /// <param name="worth">What it is worth.</param>
    /// <param name="stashed">What each stashed treasure is worth.</param>
    public static bool WorthLeast(double worth, IEnumerable<double> stashed) => stashed.DefaultIfEmpty(double.NegativeInfinity).Min() >= worth;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
