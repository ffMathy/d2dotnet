using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): the Hammerdin's place to stand. Blessed Hammers spiral out from them
// (clockwise from 9 o'clock) and vanish on walls (Maxroll's Blessed Hammer guide), so the target is kept close, on the
// spiral's first turn, with open ground round them; koolo's Hammerdin asks the same with step.Distance(2, 2) (research:
// koolo internal/character/hammerdin.go).

/// <summary>A Hammerdin's place to stand: the target on the hammers' first turn, in the open.</summary>
public sealed class HammerPositioning : IPositioning
{
    /// <summary>The nearest the target is kept, in subtiles (closer, the hammers pass round it).</summary>
    public const double Near = 1;

    /// <summary>The furthest the target is kept, in subtiles (the spiral's first turn).</summary>
    public const double Far = 3.5;

    /// <summary>The ground round them that must be open (walkable), in subtiles: hammers vanish on a wall.</summary>
    public const int OpenRadius = 2;

    /// <summary>How far a spot is looked for, in steps.</summary>
    public const int MaxWay = 30;

    /// <inheritdoc/>
    public bool HasShot(MainPlayer player, Monster target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        return OnSpiral(player.Position, target.Position, grid);
    }

    /// <inheritdoc/>
    public Point? SpotToAttackFrom(MainPlayer player, Monster target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(grid);
        if (OnSpiral(player.Position, target.Position, grid) && IsOpen(player.Position, grid))
            return player.Position;
        // In the open first; a spot by a wall only when there is no open one (a corridor).
        return (grid.FindPathTo(player.Position, p => OnSpiral(p, target.Position, grid) && IsOpen(p, grid), maxLength: MaxWay)
                ?? grid.FindPathTo(player.Position, p => OnSpiral(p, target.Position, grid), maxLength: MaxWay)) is { Count: > 0 } way
            ? way[^1]
            : null;
    }

    /// <summary>True when the target at <paramref name="target"/> is on the spiral's first turn from <paramref name="from"/>, nothing between.</summary>
    public static bool OnSpiral(Point from, Point target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var d = from.DistanceTo(target);
        return d >= Near && d <= Far && grid.IsLineClear(from, target);
    }

    /// <summary>True when every subtile within <see cref="OpenRadius"/> of <paramref name="at"/> is walkable.</summary>
    public static bool IsOpen(Point at, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        for (var dy = -OpenRadius; dy <= OpenRadius; dy++)
            for (var dx = -OpenRadius; dx <= OpenRadius; dx++)
                if (dx * dx + dy * dy <= OpenRadius * OpenRadius && !grid.IsWalkable(new Point(at.X + dx, at.Y + dy)))
                    return false;
        return true;
    }
}
