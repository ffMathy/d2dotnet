namespace D2Dotnet.Overlay.Contributors;

// Moved from GoalHost.Run.cs (Overlay.Route and Overlay.Teleports) at stage 68 of the architecture's migration.

/// <summary>
/// Their way, in the overlay's pixels: the path walked now (set in the last 3 s, or a walk under way), from the step
/// nearest them on, drawn as a trail of rings; and the teleport path followed now (set in the last 3 s, or ending where the
/// walk under way goes), drawn as violet lines from landing to landing.
/// </summary>
public sealed class MovementTrace : IOverlayContributor
{
    /// <summary>How long a path stays drawn once set, when no walk keeps it.</summary>
    public static readonly TimeSpan Shown = TimeSpan.FromSeconds(3);

    private readonly IRouteSource _routes;
    private readonly IOverlayProjection _projection;

    /// <summary>The paths of <paramref name="routes"/>, placed by <paramref name="projection"/>.</summary>
    public MovementTrace(IRouteSource routes, IOverlayProjection projection)
    {
        ArgumentNullException.ThrowIfNull(routes);
        ArgumentNullException.ThrowIfNull(projection);
        (_routes, _projection) = (routes, projection);
    }

    /// <inheritdoc/>
    public void Contribute(OverlayContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Player is not { } me)
            return;
        var routes = _routes.Read();
        context.Scene.Route = WalkShown(routes, me.Position, context.Now) is { } walk ? walk.Select(p => _projection.ToClient(me.Position, p)).ToList() : [];
        context.Scene.Teleports = TeleportsShown(routes, me.Position, context.Now) is { } hops ? hops.Select(p => _projection.ToClient(me.Position, p)).ToList() : [];
    }

    /// <summary>The path walked now (set in the last 3 s, or a walk under way), from the step nearest <paramref name="me"/> on; null when none.</summary>
    public static IReadOnlyList<Point>? WalkShown(RouteSnapshot routes, Point me, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(routes);
        if ((routes.WalkingTo is null && now - routes.WalkAt > Shown) || routes.Walk.Count < 2)
            return null;
        var path = routes.Walk;
        var near = Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(me));
        return [.. path.Skip(near)];
    }

    /// <summary>
    /// The teleport path followed now (set in the last 3 s, or ending within 12 of where the walk under way goes):
    /// <paramref name="me"/>, then each landing; null when none.
    /// </summary>
    public static IReadOnlyList<Point>? TeleportsShown(RouteSnapshot routes, Point me, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(routes);
        if (routes.Teleport.Count < 2 || (now - routes.TeleportAt > Shown && !(routes.WalkingTo is { } going && routes.Teleport[^1].DistanceTo(going) <= 12)))
            return null;
        return [me, .. routes.Teleport.Skip(1)];
    }
}
