using D2Dotnet.Automation.Combat;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

/// <summary>A walk's path led round dangerous ground (fire, poison, a storm).</summary>
public static class FireDetour
{
    // How far ahead on the path it is looked for: what she walks in the next seconds, and no farther than it is seen.
    private const int Ahead = 40;

    // How many steps longer the way round may be: past that she is through a patch sooner than round it.
    private const int AtMostMore = 30;

    // What a step in it costs, in steps: more than the whole way round.
    private const float Burning = 100f;

    /// <summary>
    /// <paramref name="path"/> with the stretch through <paramref name="fire"/> replaced by a way round it; the path itself when
    /// none of it burns, or there is no way round not much longer.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="path">The path from where she stands.</param>
    /// <param name="fire">The dangerous ground, as <see cref="HazardService.GroundFire"/> gives it.</param>
    public static IReadOnlyList<Point> Round(MapGrid grid, IReadOnlyList<Point> path, IReadOnlyList<Point> fire)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(fire);
        if (fire.Count == 0 || path.Count < 2)
            return path;
        var last = Enumerable.Range(0, Math.Min(Ahead, path.Count)).LastOrDefault(i => HazardService.InFire(path[i], fire), -1);
        if (last < 0)
            return path;
        var on = Enumerable.Range(last, path.Count - last).FirstOrDefault(i => !HazardService.InFire(path[i], fire), -1);
        if (on < 0 || grid.FindPath(path[0], path[on], p => HazardService.InFire(p, fire) ? Burning : 0f, (on + AtMostMore) * 1.4143f) is not { Count: > 1 } round)
            return path;
        return [.. round, .. path.Skip(on + 1)];
    }
}
