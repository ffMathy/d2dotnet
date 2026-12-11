using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Automation.World;

internal sealed partial class Bot
{
    // ---- Waypoints ----

    // Stage 22 of docs/architecture.md: the waypoint panel (its act tabs and rows, HdLayout's) is the library's
    // WaypointPanel (WaypointUi), and which levels have a waypoint, and where in the panel, is the library's
    // Areas.Waypoints table (was levels.txt's Waypoint column, counted from the act's first).
    // Stage 32: the waypoints are the library's too, moved verbatim: what the character has (KnownWaypoints, HasWaypoint,
    // HasBeenInAct, WaypointsOf, RememberWaypoint) the World's WaypointRegistry over BotStores.Waypoints; activating them,
    // taking one on the way and using one (ActivateWaypoint, TakeWaypointTowards, UseWaypoint, PresetWaypoint) the
    // Navigation's WaypointTraveler; the waypoints and warps that failed her (_failedWaypoints, _stuckWarps) the
    // NavigationMemory's. Bot.Navigation.cs builds them; the members here forward (deleted at stage 69).

    /// <summary>
    /// Activates the waypoint of the level the player is in when it is not activated yet and close by (40 subtiles):
    /// a click on it opens the waypoint menu, which is closed again.
    /// </summary>
    public Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default) => WaypointTravel.ActivateWaypointHereAsync(cancellationToken: cancellationToken);

    /// <summary>
    /// Activates the waypoint of the level she stands in (walking to it and clicking it): unless forced, only one not on
    /// record yet. True when it is on record afterwards.
    /// </summary>
    public Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default) => WaypointTravel.ActivateWaypointAsync(force, cancellationToken: cancellationToken);

    /// <summary>True when the character has the waypoint: in memory's list, or activated or used by the bot before.</summary>
    public bool HasWaypoint(MainPlayer player, AreaId area) => Waypoints.Has(player, area);

    /// <summary>
    /// True once she has been in the act: she stands in it or a later one, or the bot has a waypoint of it on record
    /// (towns are recorded on every visit). The way on to an act is not taken again to come back to it.
    /// </summary>
    public bool HasBeenInAct(ActId act) => Waypoints.HasBeenInAct(act, Act.Act);

    /// <summary>The waypoint areas of the act, its town's left out.</summary>
    public IReadOnlyList<AreaId> WaypointsOf(ActId act) => Waypoints.WaypointsOf(act);

    /// <summary>Records the town she stands in (a town's waypoint is always active): she has been in its act.</summary>
    public void RememberTown()
    {
        if (Player().Area is var area && area.IsTown())
            RememberWaypoint(area);
    }

    public void RememberWaypoint(AreaId area) => Waypoints.Remember(area);

    /// <summary>Uses the level's waypoint to go to <paramref name="destination"/>, which the player must have.</summary>
    public Task<bool> UseWaypointAsync(AreaId destination, CancellationToken cancellationToken = default) => WaypointTravel.UseWaypointAsync(destination, cancellationToken: cancellationToken);
}
