using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

// Stage 4 of the commands (.claude/rules/actions-as-commands.md): her ways through the world as commands. The roles that
// go them (IWalker, ITraveler, IWaypointActivation, ILevelExplorer) are what the handlers take, so a role a user registers
// still goes the way; the panel's task is the role's own ("walking to Akara", "the way into the Tower Cellar"). Until the
// routines go (stage 6), each handler runs the role's routine in the sender's run, so its marks nest as they did.

/// <summary>A walk (or teleports) on the level's grid to <paramref name="Target"/>.</summary>
/// <param name="Grid">The level's walkable grid.</param>
/// <param name="Target">Where to.</param>
/// <param name="ArriveWithin">How near is there.</param>
/// <param name="Fight">Whether what comes on the way is fought.</param>
/// <param name="Until">Ends the walk once it holds.</param>
/// <param name="What">What is there, by name, for the panel.</param>
public sealed record WalkTo(MapGrid Grid, Point Target, int ArriveWithin, bool Fight, Func<bool>? Until = null, string? What = null);

/// <summary>A journey to another level: waypoints, warps and walks.</summary>
/// <param name="Area">Where to.</param>
/// <param name="Fight">Whether what comes on the way is fought.</param>
public sealed record TravelTo(AreaId Area, bool Fight = true);

/// <summary>A way to a spot of this level, through what lies between (doors, warps).</summary>
/// <param name="Target">Where to.</param>
/// <param name="ArriveWithin">How near is there.</param>
/// <param name="What">What is there, by name, for the panel.</param>
/// <param name="Until">Ends the way once it holds.</param>
public sealed record GoTo(Point Target, int ArriveWithin, string What = "", Func<bool>? Until = null);

/// <summary>The level's waypoint walked to and clicked: true when it is on record afterwards.</summary>
/// <param name="Force">Clicked again even when it is on record.</param>
public sealed record ActivateWaypoint(bool Force = false);

/// <summary>The waypoint she stands by clicked, to put it on record.</summary>
public sealed record ActivateWaypointHere;

/// <summary>The level explored, room by room, until <paramref name="Until"/> holds or all of it is seen.</summary>
/// <param name="Until">Ends the exploring once it holds.</param>
public sealed record ExploreLevel(Func<bool>? Until = null);

/// <summary>The ways, each by the role that goes it.</summary>
public static class NavigationHandler
{
    /// <summary>Walks.</summary>
    /// <param name="command">The command.</param>
    /// <param name="walker">The walk.</param>
    /// <param name="runner">The one runner: the role's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(WalkTo command, IWalker walker, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        return runner.Scope.PullAsync(Walks.To(walker, command.Grid, command.Target, command.ArriveWithin, command.Fight, command.Until, command.What), cancellationToken);
    }

    /// <summary>Travels.</summary>
    /// <param name="command">The command.</param>
    /// <param name="traveler">The journeys.</param>
    /// <param name="runner">The one runner: the role's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(TravelTo command, ITraveler traveler, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        return runner.Scope.PullAsync(Journeys.To(traveler, command.Area, command.Fight), cancellationToken);
    }

    /// <summary>Goes.</summary>
    /// <param name="command">The command.</param>
    /// <param name="traveler">The journeys.</param>
    /// <param name="runner">The one runner: the role's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(GoTo command, ITraveler traveler, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        return runner.Scope.PullAsync(Journeys.GoTo(traveler, command.Target, command.ArriveWithin, command.What, command.Until), cancellationToken);
    }

    /// <summary>Activates it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="waypoints">The waypoints' activation.</param>
    /// <param name="runner">The one runner: the role's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task<bool> Handle(ActivateWaypoint command, IWaypointActivation waypoints, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        var activated = new StrongBox<bool>();
        await runner.Scope.PullAsync(WaypointActivations.Activate(waypoints, command.Force, activated), cancellationToken).ConfigureAwait(false);
        return activated.Value;
    }

    /// <summary>Activates it.</summary>
    /// <param name="command">The command.</param>
    /// <param name="waypoints">The waypoints' activation.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(ActivateWaypointHere command, IWaypointActivation waypoints, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(waypoints);
        return waypoints.ActivateWaypointHereAsync(cancellationToken);
    }

    /// <summary>Explores.</summary>
    /// <param name="command">The command.</param>
    /// <param name="explorer">The exploring.</param>
    /// <param name="runner">The one runner: the role's routine runs in the sender's run.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(ExploreLevel command, ILevelExplorer explorer, RoutineRunner runner, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(runner);
        return runner.Scope.PullAsync(Explorations.Of(explorer, command.Until), cancellationToken);
    }
}
