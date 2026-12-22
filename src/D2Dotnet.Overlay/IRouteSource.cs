namespace D2Dotnet.Overlay;

/// <summary>
/// The paths the character follows, for <see cref="Contributors.MovementTrace"/>: the walk's (the library's <c>WalkMobility</c>
/// and <c>Walker</c>) and the teleports' (<c>TeleportPlanner</c>), which live as long as their game.
/// </summary>
public interface IRouteSource
{
    /// <summary>The paths as they are now.</summary>
    RouteSnapshot Read();
}

/// <summary>The paths the character follows, as they are now.</summary>
/// <param name="Walk">The path walked last (each step, the destination last).</param>
/// <param name="WalkAt">When <paramref name="Walk"/> was set (UTC).</param>
/// <param name="WalkingTo">Where the walk under way goes, or null when the character is not walking.</param>
/// <param name="Teleport">The teleport path the character follows (where the character stood first, then each landing).</param>
/// <param name="TeleportAt">When <paramref name="Teleport"/> was set (UTC).</param>
public sealed record RouteSnapshot(IReadOnlyList<Point> Walk, DateTime WalkAt, Point? WalkingTo, IReadOnlyList<Point> Teleport, DateTime TeleportAt);
