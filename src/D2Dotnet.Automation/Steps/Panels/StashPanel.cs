using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's StashPanel (StashPanel.cs) at stage 21 of the architecture's migration: the geometry (the
// personal tab's grid and the tabs are HdLayout's), the tabs (ShowTab, and the personal tab shown once the stash opened,
// the clicks of StashPanel.Open after the stash object was used), the stacked slots (StashLayout's) and FreePlace, given
// the panels and the clock. What goes in the stash and what comes out (StoreTreasures, TakeUpgrades, Take, the swap of a
// worse treasure) is Town.StashService's (stage 38; the SampleBot's until then); so is opening it, which uses
// the stash object.
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed.

/// <summary>
/// The stash's panel (bankexpansionlayouthd.json, a left panel): its tabs, the personal tab's grid, and the gems,
/// materials and runes tabs' slots where each kind stacks.
/// </summary>
public sealed class StashPanel
{
    /// <summary>The stash's tabs, left to right (bankexpansionlayouthd.json's BankTabs).</summary>
    public const int PersonalTab = 0, SharedTab = 1, GemsTab = 2, MaterialsTab = 3, RunesTab = 4;

    /// <summary>The pages the shared tab has at the least, turned with its arrows. (How many it has: <see cref="Inventory.SharedStashPages"/>.)</summary>
    public const int SharedPages = 3;

    // (The most it can have: the arrow to the left clicked so often is at the first page, whichever was shown.)
    private const int MostSharedPages = 5;

    // The shared page shown, since the stash was opened and no other tab shown; null: not known.
    private int? _page;

    private readonly GameUi _ui;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;

    /// <summary>The stash's panel, clicked through <paramref name="ui"/>.</summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="stash">The slots of the stacking tabs, from the install.</param>
    /// <param name="layout">Where the tabs and the grid are.</param>
    public StashPanel(GameUi ui, IGameClock clock, StashLayout stash, HdLayout layout)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(stash);
        ArgumentNullException.ThrowIfNull(layout);
        (_ui, _clock, Stash, _layout) = (ui, clock, stash, layout);
    }

    /// <summary>The slots of the gems, materials and runes tabs.</summary>
    public StashLayout Stash { get; }

    /// <summary>The centre of the item's slot in the gems, materials or runes tab, if it has one.</summary>
    public (int X, int Y)? SlotCentre(Item item) => Stash.SlotCentre(item);

    /// <summary>The tab the item stacks in (gems and runes), if any.</summary>
    public static int? StackTab(Item item) =>
        RunewordCatalog.IsRune(item) ? RunesTab : CubeRecipes.IsGem(item.Class) ? GemsTab : null;

    /// <summary>Clicks a stash tab (the stash open).</summary>
    public async Task ShowTabAsync(int tab, CancellationToken cancellationToken = default)
    {
        _page = null;
        _ui.ClickLeftPanel(_layout.StashTabs.CentreOf(tab));
        // (The tab shown is in no flag the reader has: the frames the game takes a click in.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "StashPanel.ShowTab", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The stash has just been opened: it shows the tab last shown, whichever that was.</summary>
    public void Opened() => _page = null;

    /// <summary>
    /// Shows one of the shared tab's pages (the stash open): the tab, back to its first page (the game opens it on the
    /// page last shown; the arrow does nothing on the first), then on to the page.
    /// </summary>
    /// <param name="page">The page, 0 the first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task ShowSharedPageAsync(int page, CancellationToken cancellationToken = default)
    {
        // (From the page shown when it is known; else back to the first, then on.)
        var from = _page;
        if (from is null)
        {
            await ShowTabAsync(SharedTab, cancellationToken).ConfigureAwait(false);
            for (var i = 0; i < MostSharedPages - 1; i++)
                await TurnAsync(_layout.SharedPageLeft, cancellationToken).ConfigureAwait(false);
        }

        // (Not known while it turns: cancelled half way, the next one starts anew.)
        _page = null;
        for (var at = from ?? 0; at != page; at += Math.Sign(page - at))
            await TurnAsync(page > at ? _layout.SharedPageRight : _layout.SharedPageLeft, cancellationToken).ConfigureAwait(false);
        _page = page;
    }

    private async Task TurnAsync((int X, int Y) arrow, CancellationToken cancellationToken)
    {
        _ui.ClickLeftPanel(arrow);
        // (The page shown is in no flag the reader has either.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "StashPanel.ShowSharedPage", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Just after the stash object opened the stash (its flag seen up): the frames before its tabs take a click, then
    /// shows the personal tab (the game opens the stash on the tab last shown).
    /// </summary>
    public async Task ShowPersonalTabOnceOpenAsync(CancellationToken cancellationToken = default)
    {
        Opened();
        await _clock.DelayAsync(GameFrames.ClickTaken, "StashPanel.Open", cancellationToken).ConfigureAwait(false);
        _ui.ClickLeftPanel(_layout.StashTabs.CentreOf(PersonalTab));
        await _clock.DelayAsync(GameFrames.ClickTaken, "StashPanel.Open", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where an item in the personal tab is centred, in the left panel's reference pixels.</summary>
    public (int X, int Y) CentreOf(Item item) => _layout.StashGrid.CentreOf(item);

    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) of the personal tab is centred.</summary>
    public (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        _layout.StashGrid.CentreOfCells(cell, width, height);

    /// <summary>The top-left cell of the place on a page where an item of the size leaves the most room, or null.</summary>
    public (int X, int Y)? FreePlace(IReadOnlyList<Item> stashed, int width, int height) =>
        Items.Packing.ItemPacking.PlaceOnPage(stashed, width, height);
}
