using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved verbatim from the SampleBot's HoradricCube (QuestsAct3.cs:620-790) at stage 22 of docs/architecture.md: the
// cube's panel (opened by a right click on the cube in the inventory, its grid, an item put in or taken out of a cell, the
// Transmute button) and their waits, given the panels, reader and clock; the grid and the button are HdLayout's. Which
// items go in, the room made for what comes out, what is done with a stray item and the checks that throw stay in the
// SampleBot's HoradricCube (Transmute, EmptyCube) until the cube service moves: they call the bot's MakeRoomFor,
// ClearCursor, PickUpNearby and IgnoreItem (L3). Each wait keeps its caller's name.

/// <summary>
/// The Horadric Cube's panel (horadriccubelayouthd.json, a left panel, shown with the inventory): a 3 by 4 grid and the
/// Transmute button.
/// </summary>
public sealed class CubePanel
{
    private readonly GameUi _ui;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;

    /// <summary>The cube's panel, clicked through <paramref name="ui"/>.</summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="reader">Reads whether it is open.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="layout">Where the grid, the button and the inventory are.</param>
    public CubePanel(GameUi ui, GameReader reader, IGameClock clock, HdLayout layout)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(layout);
        (_ui, _reader, _clock, _layout) = (ui, reader, clock, layout);
    }

    /// <summary>The cube's grid.</summary>
    public PanelGrid Grid => _layout.CubeGrid;

    /// <summary>The cube's grid with nothing in it, to pack the inputs into.</summary>
    public ItemGrid EmptyGrid() => new(_layout.CubeGrid.Columns, _layout.CubeGrid.Rows, []);

    /// <summary>True while the cube's panel is open.</summary>
    public bool IsOpen() => _reader.ReadMenus().Cube;

    /// <summary>
    /// Opens the cube (the inventory open): a right click on it, then up to 2 s for the panel; true when it opened.
    /// </summary>
    /// <param name="cube">The Horadric Cube, in the inventory.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    public bool Open(Item cube, string why)
    {
        ArgumentNullException.ThrowIfNull(cube);
        _ui.ClickRightPanel(_layout.InventoryGrid.CentreOf(cube), right: true);
        var deadline = Now().AddSeconds(2);
        while (Now() < deadline && !IsOpen())
            _clock.Sleep(TimeSpan.FromMilliseconds(100), why);
        return IsOpen();
    }

    /// <summary>Opens the cube (the inventory open): a right click on it, then 600 ms, unchecked.</summary>
    /// <param name="cube">The Horadric Cube, in the inventory.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    public void OpenAndSettle(Item cube, string why)
    {
        ArgumentNullException.ThrowIfNull(cube);
        _ui.ClickRightPanel(_layout.InventoryGrid.CentreOf(cube), right: true);
        _clock.Sleep(TimeSpan.FromMilliseconds(600), why);
    }

    /// <summary>Picks an item up from the inventory (to put in the cube), then 400 ms.</summary>
    /// <param name="item">The item, in the inventory.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    public void PickUpFromInventory(Item item, string why)
    {
        ArgumentNullException.ThrowIfNull(item);
        _ui.ClickRightPanel(_layout.InventoryGrid.CentreOf(item));
        _clock.Sleep(TimeSpan.FromMilliseconds(400), why);
    }

    /// <summary>
    /// Clicks the cells of the cube an item of the size spans from <paramref name="cell"/> (its top-left cell): the item
    /// on the cursor goes in, or the item there comes onto the cursor; then 400 ms.
    /// </summary>
    /// <param name="cell">The top-left cell.</param>
    /// <param name="width">The item's width in cells.</param>
    /// <param name="height">The item's height in cells.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    public void ClickCells((int X, int Y) cell, int width, int height, string why)
    {
        _ui.ClickLeftPanel(_layout.CubeGrid.CentreOfCells(cell, width, height));
        _clock.Sleep(TimeSpan.FromMilliseconds(400), why);
    }

    /// <summary>Presses Transmute, then 1200 ms for what it makes.</summary>
    /// <param name="why">The wait's name in the idle log.</param>
    public void Transmute(string why)
    {
        _ui.ClickLeftPanel(_layout.CubeTransmute);
        _clock.Sleep(TimeSpan.FromMilliseconds(1200), why);
    }

    /// <summary>Puts the item on the cursor into the inventory's cells from <paramref name="place"/>, then 400 ms.</summary>
    /// <param name="place">The top-left cell of a free place in the inventory.</param>
    /// <param name="width">The item's width in cells.</param>
    /// <param name="height">The item's height in cells.</param>
    /// <param name="why">The wait's name in the idle log.</param>
    public void PutInInventory((int X, int Y) place, int width, int height, string why)
    {
        _ui.ClickRightPanel(_layout.InventoryGrid.CentreOfCells(place, width, height));
        _clock.Sleep(TimeSpan.FromMilliseconds(400), why);
    }

    private DateTimeOffset Now() => _clock.Time.GetUtcNow();
}
