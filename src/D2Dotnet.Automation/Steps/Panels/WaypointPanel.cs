using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.Steps.Panels;

// Moved from the SampleBot's Bot.UseWaypoint (Bot.Waypoints.cs:161-205, Bot.cs:491 and 680 before stage 5) at stage 22 of
// .claude/rules/design.md: the panel's clicks once the waypoint is open (the act's tab, then the waypoint's row) and the Esc
// that closes it, given the panels, input, reader and clock; the tabs and rows are HdLayout's. The tab and row are now the
// library's Areas.Waypoints table (tab and row from 1) instead of levels.txt's Waypoint column counted from the act's
// first (the same places: D2GoGameOracleTests pins the table against d2go's, and WaypointPanelTests against the levels'
// order). Walking to the waypoint, opening it (the waypoint object) and what is known of the character's waypoints are the
// WaypointTraveler's and the IWaypointRegistry's (stage 32; the SampleBot's until then). The waits keep the name "UseWaypoint".
// At stage 60 the members that wait became asynchronous (named ...Async, each wait awaited on the clock, a token
// passed to them); nothing else changed.

/// <summary>
/// The waypoint menu once a waypoint is open: the destination chosen, and the menu closed when it did not take their
/// (stage 32: what the waypoint traveller of the navigation clicks through).
/// </summary>
/// <remarks>
/// Default <see cref="WaypointPanel"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IWaypointMenu"/></example>
public interface IWaypointMenu
{
    /// <summary>Shows the destination's act and clicks its row; false (no click) for an area with no waypoint.</summary>
    Task<bool> ChooseAsync(AreaId destination, CancellationToken cancellationToken = default);

    /// <summary>Closes the menu when it is still open.</summary>
    Task CloseIfOpenAsync(CancellationToken cancellationToken = default);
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
    /// click) for an area with no waypoint. Whether it took them there is the caller's to see.
    /// </summary>
    /// <param name="destination">The waypoint's area.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public async Task<bool> ChooseAsync(AreaId destination, CancellationToken cancellationToken = default)
    {
        if (PlaceOf(destination) is not { } place)
            return false;
        var (tab, row) = place;
        // (Its flag is seen up by the caller; the act's tab shown is in no flag: the frames the game takes a click in.)
        await _clock.DelayAsync(GameFrames.ClickTaken, "UseWaypoint", cancellationToken).ConfigureAwait(false);
        _ui.ClickLeftPanel(TabCentre(tab));
        await _clock.DelayAsync(GameFrames.ClickTaken, "UseWaypoint", cancellationToken).ConfigureAwait(false);
        _ui.ClickLeftPanel(RowPoint(row));
        return true;
    }

    /// <summary>Closes the panel with Esc when it is still open (a waypoint that did not take them).</summary>
    public async Task CloseIfOpenAsync(CancellationToken cancellationToken = default)
    {
        if (_reader.ReadMenus().Waypoint)
        {
            _input.PressKey(VirtualKeys.Escape);
            // (Until its flag is down; 1 s caps a key the game missed.)
            await _clock.UntilAsync(() => !_reader.ReadMenus().Waypoint, TimeSpan.FromSeconds(1), "UseWaypoint", cancellationToken).ConfigureAwait(false);
        }
    }
}
