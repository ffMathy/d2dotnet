using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved from the SampleBot's Bot.UseWaypoint (Bot.Waypoints.cs:161-205, Bot.cs:491 and 680 before stage 5) at stage 22 of
// docs/architecture.md: the panel's clicks once the waypoint is open (the act's tab, then the waypoint's row) and the Esc
// that closes it, given the panels, input, reader and clock; the tabs and rows are HdLayout's. The tab and row are now the
// library's Areas.Waypoints table (tab and row from 1) instead of levels.txt's Waypoint column counted from the act's
// first (the same places: D2GoGameOracleTests pins the table against d2go's, and WaypointPanelTests against the levels'
// order). Walking to the waypoint, opening it (the waypoint object) and what is known of the character's waypoints stay
// in the SampleBot until the object interactor and the waypoint service move. The waits keep the name "UseWaypoint".

/// <summary>
/// The waypoint menu once a waypoint is open: the destination chosen, and the menu closed when it did not take her
/// (stage 32: what the waypoint traveller of the navigation clicks through).
/// </summary>
public interface IWaypointMenu
{
    /// <summary>Shows the destination's act and clicks its row; false (no click) for an area with no waypoint.</summary>
    bool Choose(AreaId destination);

    /// <summary>Closes the menu when it is still open.</summary>
    void CloseIfOpen();
}

/// <summary>
/// The waypoint panel (waypointspaneloriginalhd.json and its expansion version, a left panel): a tab for each act, a row
/// for each of its waypoints.
/// </summary>
public sealed class WaypointPanel : IWaypointMenu
{
    private readonly GameUi _ui;
    private readonly IGameInput _input;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly HdLayout _layout;

    /// <summary>The waypoint panel, clicked through <paramref name="ui"/>.</summary>
    /// <param name="ui">The panels' clicks.</param>
    /// <param name="input">The Esc that closes it.</param>
    /// <param name="reader">Reads whether it is open.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="layout">Where the tabs and rows are.</param>
    public WaypointPanel(GameUi ui, IGameInput input, GameReader reader, IGameClock clock, HdLayout layout)
    {
        ArgumentNullException.ThrowIfNull(ui);
        ArgumentNullException.ThrowIfNull(input);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(layout);
        (_ui, _input, _reader, _clock, _layout) = (ui, input, reader, clock, layout);
    }

    /// <summary>True when the area has a waypoint (it is in the waypoint menu).</summary>
    public static bool HasWaypoint(AreaId area) => Areas.Waypoints.ContainsKey(area);

    /// <summary>The waypoint's tab and row in the panel, each counted from 0; null for an area with no waypoint.</summary>
    public static (int Tab, int Row)? PlaceOf(AreaId area) =>
        Areas.Waypoints.TryGetValue(area, out var at) ? (at.Tab - 1, at.Row - 1) : null;

    /// <summary>Where the act's tab is clicked, in the left panel's reference pixels.</summary>
    public (int X, int Y) TabCentre(int tab) => _layout.WaypointTabs.CentreOf(tab);

    /// <summary>Where the waypoint's row is clicked (on its name), in the left panel's reference pixels.</summary>
    public (int X, int Y) RowPoint(int row) =>
        (_layout.WaypointRow.X + _layout.WaypointRowInset, _layout.WaypointRow.Y + _layout.WaypointRowStep * row + _layout.WaypointRowStep / 2);

    /// <summary>
    /// Just after the waypoint opened its panel: waits for it, shows the destination's act and clicks its row; false (no
    /// click) for an area with no waypoint. Whether it took her there is the caller's to see.
    /// </summary>
    /// <param name="destination">The waypoint's area.</param>
    public bool Choose(AreaId destination)
    {
        if (PlaceOf(destination) is not { } place)
            return false;
        var (tab, row) = place;
        _clock.Sleep(TimeSpan.FromMilliseconds(400), "UseWaypoint");
        _ui.ClickLeftPanel(TabCentre(tab));
        _clock.Sleep(TimeSpan.FromMilliseconds(300), "UseWaypoint");
        _ui.ClickLeftPanel(RowPoint(row));
        return true;
    }

    /// <summary>Closes the panel with Esc when it is still open (a waypoint that did not take her).</summary>
    public void CloseIfOpen()
    {
        if (_reader.ReadMenus().Waypoint)
        {
            _input.PressKey(VirtualKeys.Escape);
            _clock.Sleep(TimeSpan.FromMilliseconds(300), "UseWaypoint");
        }
    }
}
