using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;

namespace D2Dotnet.Overlay;

/// <summary>
/// The paths the overlay draws, over the library's movement: the walk's (<see cref="WalkMobility.Route"/>, and where the
/// <see cref="Walker"/> is taking them) and the teleports' (<see cref="TeleportPlanner.Route"/>).
/// </summary>
/// <remarks>
/// Stage 69 (step 21) of the architecture's migration: was the SampleBot's BotRouteSource over its Bot, which forwarded to these.
/// <c>AddOverlay</c> uses it where the automation is registered and no other <see cref="IRouteSource"/> is.
/// </remarks>
public sealed class WalkRouteSource : IRouteSource
{
    private readonly Walker _walker;
    private readonly WalkMobility _walking;
    private readonly TeleportPlanner _teleports;

    /// <summary>The paths of <paramref name="walker"/>, <paramref name="walking"/> and <paramref name="teleports"/>.</summary>
    /// <param name="walker">Where the walk is taking them.</param>
    /// <param name="walking">The path walked last, and when it was set.</param>
    /// <param name="teleports">The teleport path the character follows, and when it was set.</param>
    public WalkRouteSource(Walker walker, WalkMobility walking, TeleportPlanner teleports)
    {
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(walking);
        ArgumentNullException.ThrowIfNull(teleports);
        (_walker, _walking, _teleports) = (walker, walking, teleports);
    }

    /// <inheritdoc/>
    public RouteSnapshot Read() => new(_walking.Route, _walking.RouteAt, _walker.WalkingTo, _teleports.Route, _teleports.RouteAt);
}
