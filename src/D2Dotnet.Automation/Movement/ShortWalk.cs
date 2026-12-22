using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Movement;

/// <summary>Whether a spot near them as the crow flies is near on foot too: a step aside is no walk round half the level.</summary>
// (A Storm Caster about to die by a ravine of the Chaos Sanctuary: the spot out of its nova's reach was 22 off over the lava and
// 12 s the long way round, among others, where the walk failed and the try with it; run3875, 21:30:30, 22 December 2026.)
internal static class ShortWalk
{
    // How much longer than the straight way a step aside may be.
    private const double Detour = 1.5;

    /// <summary>The way to <paramref name="to"/> when it is at most half again as long as the straight one; null when longer, or none.</summary>
    /// <param name="grid">The walls.</param>
    /// <param name="from">Where the character stands.</param>
    /// <param name="to">The spot.</param>
    public static IReadOnlyList<Point>? To(MapGrid grid, Point from, Point to) => To(grid, from, to, from.DistanceTo(to));

    /// <summary>The way to <paramref name="to"/> when it is at most half again <paramref name="reach"/> steps; null when longer, or none.</summary>
    /// <param name="grid">The walls.</param>
    /// <param name="from">Where the character stands.</param>
    /// <param name="to">The spot.</param>
    /// <param name="reach">How far off a spot of this kind may be.</param>
    public static IReadOnlyList<Point>? To(MapGrid grid, Point from, Point to, double reach)
    {
        // (A few steps more for a spot close by, where one corner doubles the way. The search ends at that length.)
        var most = reach * Detour + 2;
        return grid.FindPath(from, to, null, (float)(most * 1.4143)) is { Count: > 1 } way && way.Count - 1 <= most ? way : null;
    }
}
