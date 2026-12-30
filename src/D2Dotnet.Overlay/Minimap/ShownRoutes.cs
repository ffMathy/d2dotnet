namespace D2Dotnet.Overlay.Minimap;

/// <summary>
/// Which of their paths the minimap draws now: the path walked (set in the last 3 s, or a walk under way), from the step nearest them on; and the teleport path (set in the
/// last 3 s, or ending where the walk under way goes). Neither when it lies nowhere near them.
/// </summary>
internal static class ShownRoutes
{
    /// <summary>How long a path stays drawn once set, when no walk keeps it.</summary>
    public static readonly TimeSpan Shown = TimeSpan.FromSeconds(3);

    // Farther than this from its nearest step the character is not on the path: a teleport's hop, and room to spare.
    // (Through the town portal and held up by a fight before the first step, the walk under way had no path yet, and the town's was drawn: the map zoomed out to its farthest,
    // the Chaos Sanctuary a speck in its corner; run4512 11:10:39-11:12:33, 30 December 2026.)
    private const int Off = 60;

    private static bool IsNear(IReadOnlyList<Point> path, Point me) => path.Any(step => step.DistanceTo(me) <= Off);

    /// <summary>The path walked now, from the step nearest <paramref name="me"/> on; empty when none.</summary>
    public static IReadOnlyList<Point> Walk(RouteSnapshot routes, Point me, DateTime now)
    {
        if ((routes.WalkingTo is null && now - routes.WalkAt > Shown) || routes.Walk.Count < 2 || !IsNear(routes.Walk, me))
            return [];
        var path = routes.Walk;
        return [.. path.Skip(Enumerable.Range(0, path.Count).MinBy(i => path[i].DistanceTo(me)))];
    }

    /// <summary>The teleport path followed now (one ending within 12 of where the walk under way goes counts): <paramref name="me"/>, then each landing; empty when none.</summary>
    public static IReadOnlyList<Point> Teleports(RouteSnapshot routes, Point me, DateTime now) =>
        routes.Teleport.Count < 2 || !IsNear(routes.Teleport, me) || (now - routes.TeleportAt > Shown && !(routes.WalkingTo is { } going && routes.Teleport[^1].DistanceTo(going) <= 12))
            ? [] : [me, .. routes.Teleport.Skip(1)];
}
