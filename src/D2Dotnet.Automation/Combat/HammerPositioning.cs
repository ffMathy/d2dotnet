using System.Collections.Immutable;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): the Hammerdin's place to stand. Blessed Hammers spiral out from them
// (clockwise from 9 o'clock) and vanish on walls (Maxroll's Blessed Hammer guide), so the target is kept close, on the
// spiral's first turn, with open ground round them; koolo's Hammerdin asks the same with step.Distance(2, 2) (research:
// koolo internal/character/hammerdin.go).
// Close is not enough: every hammer flies one and the same way, whatever it is cast at, and passes by what stands beside it.
// Duriel 1 west and 3 south of them lost 1 % in ten seconds of hammers, 2 west and 2 north of them 88 % in 26 s (run3958 22:15:33
// and 22:16:43, 23 December 2026). So the target is brought onto that way, as measured in the running game.

/// <summary>A Hammerdin's place to stand: the target on the hammers' first turn, in the open.</summary>
public sealed class HammerPositioning : IPositioning
{
    /// <summary>The nearest the target is kept, in subtiles (closer, the hammers pass round it).</summary>
    public const double Near = 1;

    /// <summary>The furthest the target is kept, in subtiles (the spiral's first turn).</summary>
    public const double Far = 3.5;

    /// <summary>
    /// Where a hammer passes in its first turn, in subtiles from where it was cast (x east, y south), in order: west of the caster
    /// after 0.2 s, north after 0.6 s, east only after 0.9 s and 4 off, south after 1.4 s and 6 off, which is beyond <see cref="Far"/>.
    /// </summary>
    // (Measured with `probe flight --missile blessedhammer`, 15 hammers in the Spider Forest, each the same to a subtile.)
    public static ImmutableArray<Point> FirstTurn { get; } =
        [new(0, 1), new(-1, 1), new(-2, 1), new(-2, 0), new(-2, -1), new(-2, -2), new(-2, -3), new(-1, -3), new(0, -4), new(1, -4), new(2, -3), new(3, -3)];

    /// <summary>How far from a hammer's way the target may stand to be hit, in subtiles (its own width).</summary>
    public const double HitWithin = 1;

    /// <summary>How far from the hammers' way one beside them is surely passed by, in subtiles: no hammer hurts it.</summary>
    // (2 off their way: Duriel, 1 % in ten seconds; 2.2 off: a Corpulent, 13 hammers and not one hit. Between the two is not measured.)
    public const double PassedByBeyond = 1.5;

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

    /// <summary>
    /// True when a hammer cast at <paramref name="from"/> passes the target at <paramref name="target"/> in its first turn, with
    /// no wall on its way there.
    /// </summary>
    public static bool OnSpiral(Point from, Point target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return IsNear(from, target, grid) && Turn(from, target, grid) == true;
    }

    // How a hammer's first turn from here ends: at the target (true), at a wall (false), or past both (null). The cell of each step is looked
    // at itself: a line's ends are not tested, and step by step it went through any wall a subtile thick.
    private static bool? Turn(Point from, Point target, MapGrid grid)
    {
        var at = from;
        foreach (var step in FirstTurn)
        {
            var next = new Point(from.X + step.X, from.Y + step.Y);
            if (!grid.IsLineClear(at, next) || !grid.IsLineClear(new Point(next.X - 1, next.Y), new Point(next.X + 1, next.Y)))
                return false;
            if (next.DistanceTo(target) <= HitWithin)
                return true;
            at = next;
        }

        return null;
    }

    /// <summary>
    /// True when a hammer cast at <paramref name="from"/> does not come to the target beside them: it ends at a wall first, or its first
    /// turn passes the target by. No attack on it from there.
    /// </summary>
    public static bool MissOneBeside(Point from, Point target, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return from.DistanceTo(target) <= Far && Turn(from, target, grid) switch
        {
            true => false,
            false => true,
            null => FirstTurn.All(step => new Point(from.X + step.X, from.Y + step.Y).DistanceTo(target) > PassedByBeyond),
        };
    }

    /// <summary>True when the target is as near as the hammers' first turns go, on their way or beside it, nothing between.</summary>
    public static bool IsNear(Point from, Point target, MapGrid grid)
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
