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

// Stage 38 of docs/architecture.md: the SampleBot's StashPanel.cs, what goes in the stash and what comes out
// (TakeUpgrades, Take, StoreTreasures, StoreStacked, Open, FreePlace, SwapOutWorse and the treasures to sell), moved
// verbatim with its comments. The panel's geometry, tabs and slots are the library's Steps.Panels.StashPanel (stage 21);
// what an item is worth and to whom is the stash policy (Items.IStashPolicy, stage 39: the seam ILegacyItems before, over
// the SampleBot's ItemRules). The statics _summarized and ToSell are this service's state (one bot, one service: as long-lived).

/// <summary>
/// The stash: unique and set items of no use now kept in the personal tab, or with that full on the shared tab's pages
/// (the one worth least is sold only when none of them has room), runes and gems on their stacking tabs, and what has
/// become of use taken out again.
/// </summary>
public sealed partial class StashService
{
    /// <summary>The gems kept for the cube's socket recipes; null: none is.</summary>
    public Items.ISocketBases? SocketBases { get; init; }

    /// <summary>What she wore before and keeps for now: stashed as the treasures are, taken back when better again, taken out to be sold when its time is over.</summary>
    public FormerGear? Former { get; init; }

    /// <summary>What she wants now: never taken out to be sold; gear for later is stashed, and taken back once she can wear it. Null: none is known.</summary>
    public IWishList? Wishes { get; init; }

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
    /// <param name="roles">The roles that were the SampleBot's (her, the town, what she carries, the cursor, the panels, the clicks, the pictures).</param>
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
    public void ForgetGame() => ToSell.Clear();

    /// <summary>
    /// The stashed unique and set items, and what she wore before, that are now of use (she or the mercenary would wear them; the best one for
    /// each slot), taken into the inventory for the wearing of upgrades and the mercenary's gear.
    /// </summary>
    public async Task TakeUpgradesAsync(CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        var player = _roles.Player.Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = Mercenary();
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var stashed = inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && (IsHerKeep(i) || Wishes?.For(i) is { Kind: WishKind.Gear or WishKind.MercenaryGear })).ToList();
        if (!_summarized)
        {
            _summarized = true;
            var all = inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash).ToList();
            Log(_logger, $"The stash holds {all.Count} items, {stashed.Count} unique, set or worn before"
                         + (stashed.Count > 0 ? $": {string.Join(", ", stashed.Select(i => $"{i.Quality} {i.Class}"))}." : "."));
        }
        // (With the whole outfits weighed, what the best one has of it: a shield with its sword, a helm of a set.)
        var best = Outfits?.Best();
        var forHer = stashed.Where(i => best?.Holds(i.Id) ?? _items.IsUpgrade(i, player, equipped))
            .GroupBy(_items.SlotOf).Select(g => g.MaxBy(i => _items.Score(i, player.Class) ?? 0)!);
        var forMercenary = mercenary is null
            ? []
            : stashed.Where(i => _items.IsMercenaryUpgrade(i, mercenary, mercenaryWears))
                .GroupBy(i => _items.MercenarySlotOf(i, mercenary.Class)).Select(g => g.MaxBy(i => _items.MercenaryScore(i) ?? 0)!);
        var wanted = forHer.Concat(forMercenary).DistinctBy(i => i.Id).ToList();
        await TakeAsync(wanted, "of use now", cancellationToken: cancellationToken).ConfigureAwait(false);

        // What she wore before and has no more use for.
        foreach (var over in Former?.LetGo(inventory.Items.Where(i => i.Location is ItemLocation.Stash or ItemLocation.SharedStash && !_items.IsUpgrade(i, player, equipped)
            && Outfits?.Keeps(i) != true)) ?? [])
        {
            if (!await TakeAsync([over], "worn before and not missed since, to be sold", cancellationToken: cancellationToken).ConfigureAwait(false))
                break;
            ToSell.Add(over.Id);
            Former!.Forget(over);
        }
    }

    /// <summary>The best outfit of all she has, now and a few levels on: what is part of it is kept; null: not asked.</summary>
    public IOutfits? Outfits { get; init; }

    // A unique or set item, what she wore before and keeps for now, what is for a few levels on, or a part of the best outfit, now or soon.
    private bool IsHerKeep(Item item) => _items.IsTreasure(item) || Former?.Holds(item) == true || Wishes?.For(item) is { Kind: WishKind.LaterGear }
                                         || (Outfits is { } outfits && item.IsIdentified && _items.SlotOf(item) != GearSlot.None && outfits.Keeps(item));

    /// <summary>Takes the stashed items into the inventory (runes for a runeword, gear to wear); true when all came.</summary>
    public async Task<bool> TakeAsync(IReadOnlyList<Item> wanted, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(wanted);
        if (wanted.Count == 0)
            return true;
        if (!await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return false;
        var all = true;
        // The tab shown, and of the shared tab its page (1 to 3; 0 on the others).
        (int Tab, int Page) shown = (LibraryStashPanel.PersonalTab, 0);
        foreach (var item in wanted)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            if (InventoryPanel.FreePlace(_reader.ReadInventory().Items, width, height) is not { } place)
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
    /// The carried unique and set items, and what she has just replaced (<see cref="Former"/>), of no use now (not worn by her or the mercenary, not a charm, which works
    /// carried) put in the stash instead of being sold or dropped.
    /// </summary>
    public Task StoreTreasuresAsync(CancellationToken cancellationToken = default) => StoreAsync(new HashSet<UnitId>(), also: null, cancellationToken);

    // The same, but the items of `but` (a swap's) left carried, and what `also` says put away too; for those nothing in the stash
    // makes way.
    internal async Task StoreAsync(IReadOnlySet<UnitId> but, Func<Item, bool>? also, CancellationToken cancellationToken = default)
    {
        var inventory = _reader.ReadInventory();
        var player = _roles.Player.Player();
        var equipped = inventory.Items.Where(i => i.Location == ItemLocation.Equipped).ToList();
        var mercenary = Mercenary();
        var mercenaryWears = inventory.Items.Where(i => i.Location == ItemLocation.Mercenary).ToList();
        var best = Outfits?.Best();
        var idle = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && IsHerKeep(i) && i.IsIdentified
                && !i.IsQuestItem && !_items.IsCharm(i) && !(best?.Holds(i.Id) ?? _items.IsUpgrade(i, player, equipped)) && !_items.IsWorthRepairing(i, player, equipped)
                && !(mercenary is not null && _items.IsMercenaryUpgrade(i, mercenary, mercenaryWears)))
            .Concat(inventory.Items.Where(i => also is not null && i.Location == ItemLocation.Inventory && also(i) && !_items.IsCharm(i)))
            .DistinctBy(i => i.Id).Where(i => !but.Contains(i.Id)).ToList();
        // Runes but one Tir and one Ral (Leaf's): stashed, not carried (eleven runes filled the inventory, and the
        // free block for a big find was made by dropping them).
        var runes = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && RunewordCatalog.IsRune(i)).ToList();
        var stack = runes.Where(r => r.Class is not (ItemId.TirRune or ItemId.RalRune)).ToList();
        stack.AddRange(runes.Where(r => r.Class is ItemId.TirRune or ItemId.RalRune).GroupBy(r => r.Class).SelectMany(g => g.Skip(1)));
        // Gems but two chipped or standard ones (the cube's rejuvenations take one): stashed too.
        var gems = inventory.Items.Where(i => i.Location == ItemLocation.Inventory && CubeRecipes.IsGem(i.Class)).ToList();
        var forRejuvenations = gems.Where(g => (g.IsChippedGem || g.IsStandardGem) && SocketBases?.KeepsGem(g.Class) != true).Take(2).ToList();
        stack.AddRange(gems.Where(g => !forRejuvenations.Contains(g)));
        // Runes and gems left in the personal tab (stashed before the gems and runes tabs were used): moved to them.
        var loose = _panel.Stash.Slots.Count > 0
            ? inventory.Items.Where(i => i.Location == ItemLocation.Stash && LibraryStashPanel.StackTab(i) is not null && _panel.SlotCentre(i) is not null).ToList()
            : [];
        if (_panel.Stash.Slots.Count == 0)
            idle.AddRange(stack);
        if (idle.Count == 0 && (_panel.Stash.Slots.Count == 0 || stack.Count + loose.Count == 0))
            return;
        if (!await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false))
            return;
        if (_panel.Stash.Slots.Count > 0)
            await StoreStackedAsync(stack, loose, cancellationToken: cancellationToken).ConfigureAwait(false);
        if (idle.Count > 0)
            await ShowAsync(LibraryStashPanel.PersonalTab, 0, cancellationToken).ConfigureAwait(false);
        var shown = 0;
        foreach (var item in idle)
        {
            int width = item.Info?.InventoryWidth ?? 1, height = item.Info?.InventoryHeight ?? 1;
            var stash = _reader.ReadInventory().Items;
            var stashed = stash.Where(i => i.Location == ItemLocation.Stash).ToList();
            // The personal tab first, then for a treasure the shared tab's pages. (Runes are looked for in her own stash.)
            var page = 0;
            var found = FreePlace(stashed, width, height);
            for (var shared = 1; found is null && IsHerKeep(item) && shared <= LibraryStashPanel.SharedPages; shared++)
                (found, page) = (FreePlace(stash.Where(i => i.Location == ItemLocation.SharedStash && i.Page == shared).ToList(), width, height), shared);
            if (found is not { } place)
            {
                page = 0;
                // (No treasure makes way for what she wore before, or for what is put away for a swap. It is needed: carried on, not sold.)
                if (!_items.IsTreasure(item))
                {
                    Log(_logger, $"The stash has no room for the {item.Info?.Name ?? item.Class.ToString()}: carried on.");
                    continue;
                }

                // The stash full: a worse stashed treasure (worth less to her and to the mercenary) taken out to be sold,
                // so the better one goes in its place.
                if (!await SwapOutWorseAsync(item, stashed, width, height, player, cancellationToken: cancellationToken).ConfigureAwait(false))
                {
                    // (The tab shown now is not known: the stash may have been opened anew for the swap.)
                    shown = -1;
                    // The one worth least is the one sold, stashed or carried. (The mark of one taken out to be sold is gone
                    // with a new game: a Unique BreastPlate worth nothing was carried on from then, six cells.)
                    // (What others of the account put on the shared pages is not hers to judge or to sell.)
                    var least = _items.IsTreasure(item) && WorthLeast(Worth(item, player), stashed.Where(_items.IsTreasure).Select(s => Worth(s, player)));
                    if (least)
                        ToSell.Add(item.Id);
                    _roles.Proof.Failure($"The stash has no room for the {item.Quality} {item.Class}{(least ? ", worth no more than anything in it: to be sold." : ": carried on.")}");
                    continue;
                }

                await ShowAsync(LibraryStashPanel.PersonalTab, 0, cancellationToken).ConfigureAwait(false);
                shown = 0;
                stashed = _reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Stash).ToList();
                if (FreePlace(stashed, width, height) is not { } freed)
                {
                    _roles.Proof.Failure($"Swapped out, but still no room for the {item.Quality} {item.Class}: carried on.");
                    continue;
                }

                place = freed;
            }

            if (shown != page)
            {
                await ShowAsync(page == 0 ? LibraryStashPanel.PersonalTab : LibraryStashPanel.SharedTab, page, cancellationToken).ConfigureAwait(false);
                shown = page;
            }

            var now = _reader.ReadInventory().Items.FirstOrDefault(i => i.Id == item.Id) ?? item;
            _ui.ClickRightPanel(_inventory.CentreOf(now));
            if (!await WaitAsync(() => OnCursor()?.Id == item.Id, 2, cancellationToken).ConfigureAwait(false))
            {
                _roles.Proof.Failure($"Could not pick up the {item.Quality} {item.Class} to stash it.");
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                continue;
            }

            _ui.ClickLeftPanel(_panel.CentreOfCells(place, width, height));
            if (await WaitAsync(() => _reader.ReadInventory().Items.Any(i => i.Id == item.Id && i.Location is ItemLocation.Stash or ItemLocation.SharedStash), 2, cancellationToken).ConfigureAwait(false))
                Log(_logger, $"Stashed the {item.Quality} {item.Class}{(page > 0 ? $" on page {page} of the shared tab" : "")}: of no use now.");
            else
            {
                _roles.Proof.Failure($"Could not stash the {item.Quality} {item.Class}; putting it back.");
                await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            }
        }

        _roles.Proof.Proof("stashed");
        _roles.Panels.ClosePanels();
        await _roles.Cursor.ClearCursorAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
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

    /// <summary>The stash opened on its personal tab, the inventory beside it; false when it did not open.</summary>
    public async Task<bool> OpenAsync(CancellationToken cancellationToken = default)
    {
        _roles.Panels.ClosePanels();
        if (!await _roles.Objects.Value.UseObjectAsync(ObjectId.Bank, until: () => _reader.ReadMenus().Stash, cancellationToken: cancellationToken).ConfigureAwait(false))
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

    private Item? OnCursor() => _reader.ReadInventory().Items.FirstOrDefault(i => i.Location == ItemLocation.Cursor);

    /// <summary>The top-left cell of the first free place in the personal tab for an item of the size, or null.</summary>
    public static (int X, int Y)? FreePlace(IReadOnlyList<Item> stashed, int width, int height) =>
        new ItemGrid(HdLayout.Default.StashGrid.Columns, HdLayout.Default.StashGrid.Rows, stashed).FreePlace(width, height);

    private Task<bool> WaitAsync(Func<bool> condition, double seconds, CancellationToken cancellationToken) => TownWaits.WaitAsync(_clock, condition, seconds, "StashPanel.Wait", cancellationToken);

    /// <summary>Whether a treasure worth <paramref name="worth"/> is worth no more than any of the <paramref name="stashed"/> (with none stashed, it is not judged).</summary>
    /// <param name="worth">What it is worth.</param>
    /// <param name="stashed">What each stashed treasure is worth.</param>
    public static bool WorthLeast(double worth, IEnumerable<double> stashed) => stashed.DefaultIfEmpty(double.NegativeInfinity).Min() >= worth;

    // What a treasure is worth: the more of what it is worth to her and to a mercenary; a broken one as the smith gives it
    // back (broken it scores nothing, and was the one sold whatever it is), but an ethereal one, which no smith repairs.
    private double Worth(Item item, MainPlayer player)
    {
        var whole = KeepPolicy.IsBroken(item) && !item.IsEthereal ? GearEvaluator.Repaired(item) : item;
        return Math.Max(_items.Score(whole, player.Class) ?? 0, _items.MercenaryScore(whole) ?? 0);
    }

    /// <summary>
    /// With the stash full: the stashed treasure worth least (less than the new one), whose place makes room for the
    /// new one, taken into the inventory and marked to be sold. True when one was.
    /// </summary>
    private async Task<bool> SwapOutWorseAsync(Item better, IReadOnlyList<Item> stashed, int width, int height, MainPlayer player, CancellationToken cancellationToken = default)
    {
        var worth = Worth(better, player);
        var worse = stashed
            .Where(i => _items.IsTreasure(i) && !i.IsQuestItem && !i.IsRuneword && Worth(i, player) < worth
                        // (Not what is of use now, or soon.)
                        && Wishes?.For(i) is null or { Kind: WishKind.Treasure }
                        && FreePlace(stashed.Where(s => s.Id != i.Id).ToList(), width, height) is not null)
            .MinBy(i => Worth(i, player));
        if (worse is null)
            return false;
        Log(_logger, $"The stash is full: the {worse.Quality} {worse.Class} (worth {Worth(worse, player):F0}) makes way for the {better.Quality} {better.Class} (worth {worth:F0}), and is sold.");
        if (!await TakeAsync([worse], "to be sold, a better one stashed in its place", cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return false;
        }

        ToSell.Add(worse.Id);
        await OpenAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
