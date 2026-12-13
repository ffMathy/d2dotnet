using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's StashPanel (StashPanel.cs) at stage 21 of docs/architecture.md: the geometry (the
// personal tab's grid and the tabs are HdLayout's), the tabs (ShowTab, and the personal tab shown once the stash opened,
// the clicks of StashPanel.Open after the stash object was used), the stacked slots (StashLayout's) and FreePlace, given
// the panels and the clock. What goes in the stash and what comes out (StoreTreasures, TakeUpgrades, Take, the swap of a
// worse treasure) stays in the SampleBot until the stash service moves (section 5.4); so does opening it, which uses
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

    /// <summary>The pages of the shared tab, turned with its arrows.</summary>
    public const int SharedPages = 3;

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
        _ui.ClickLeftPanel(_layout.StashTabs.CentreOf(tab));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "StashPanel.ShowTab", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Shows one of the shared tab's pages (the stash open): the tab, back to its first page (the game opens it on the
    /// page last shown; the arrow does nothing on the first), then on to the page.
    /// </summary>
    /// <param name="page">The page, 0 the first.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task ShowSharedPageAsync(int page, CancellationToken cancellationToken = default)
    {
        await ShowTabAsync(SharedTab, cancellationToken).ConfigureAwait(false);
        for (var i = 0; i < SharedPages - 1 + page; i++)
        {
            _ui.ClickLeftPanel(i < SharedPages - 1 ? _layout.SharedPageLeft : _layout.SharedPageRight);
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(150), "StashPanel.ShowSharedPage", cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Just after the stash object opened the stash: waits for the panel, then shows the personal tab (the game opens
    /// the stash on the tab last shown).
    /// </summary>
    public async Task ShowPersonalTabOnceOpenAsync(CancellationToken cancellationToken = default)
    {
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), "StashPanel.Open", cancellationToken).ConfigureAwait(false);
        _ui.ClickLeftPanel(_layout.StashTabs.CentreOf(PersonalTab));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(300), "StashPanel.Open", cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where an item in the personal tab is centred, in the left panel's reference pixels.</summary>
    public (int X, int Y) CentreOf(Item item) => _layout.StashGrid.CentreOf(item);

    /// <summary>Where an item of the size spanning <paramref name="cell"/> (its top-left cell) of the personal tab is centred.</summary>
    public (int X, int Y) CentreOfCells((int X, int Y) cell, int width, int height) =>
        _layout.StashGrid.CentreOfCells(cell, width, height);

    /// <summary>The top-left cell of the first free place in the personal tab for an item of the size, or null.</summary>
    public (int X, int Y)? FreePlace(IReadOnlyList<Item> stashed, int width, int height) =>
        new ItemGrid(_layout.StashGrid.Columns, _layout.StashGrid.Rows, stashed).FreePlace(width, height);
}
