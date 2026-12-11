using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's SevenTombsQuest.PlaceStaff (QuestsAct2.cs:199-231) at stage 22 of
// docs/architecture.md: the panel's clicks (the item picked up from the inventory, dropped into the region, the button)
// and their waits, given the panels, reader and clock; the region and the button are HdLayout's. Walking to the orifice,
// opening it (the orifice object), the screenshots between the clicks and the check that the staff went in stay with the
// quest. Each wait keeps its caller's name.
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed.

/// <summary>
/// The panel an object opens to take an item (imbueitemspanelhd.json, a left panel, shown with the inventory): the
/// Horadric Orifice's, where the Horadric Staff goes. The item is picked up in the inventory, dropped into the panel's
/// region, and the panel's button pressed.
/// </summary>
public sealed class ImbuePanel
{
    /// <summary>The panel's widget name in the game's interface.</summary>
    public const string WidgetName = "ImbueItemsPanel";

    private readonly GameUi _ui;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;

    /// <summary>The imbue panel, clicked through <paramref name="ui"/>.</summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="reader">Reads whether it is shown.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="layout">Where the region, the button and the inventory are.</param>
    public ImbuePanel(GameUi ui, GameReader reader, IGameClock clock, HdLayout layout)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(layout);
        (_ui, _reader, _clock, _layout) = (ui, reader, clock, layout);
    }

    /// <summary>True while the panel is shown.</summary>
    public bool IsOpen() => _reader.IsWidgetShown(WidgetName);

    /// <summary>Picks the item up from the inventory (shown with the panel), then 400 ms.</summary>
    /// <param name="item">The item, in the inventory.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task PickUpAsync(Item item, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ui.ClickRightPanel(_layout.InventoryGrid.CentreOf(item));
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(400), why, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Drops the item on the cursor into the panel's region, then 800 ms.</summary>
    /// <param name="why">The wait's name in the idle log.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task DropAsync(string why, CancellationToken cancellationToken = default)
    {
        _ui.ClickLeftPanel(_layout.ImbueDrop);
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(800), why, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Presses the panel's button (the item in the region is the object's then: owned by no one, no longer the
    /// player's), then 1200 ms.
    /// </summary>
    /// <param name="why">The wait's name in the idle log.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task AcceptAsync(string why, CancellationToken cancellationToken = default)
    {
        _ui.ClickLeftPanel(_layout.ImbueAccept);
        await _clock.DelayAsync(TimeSpan.FromMilliseconds(1200), why, cancellationToken).ConfigureAwait(false);
    }
}
