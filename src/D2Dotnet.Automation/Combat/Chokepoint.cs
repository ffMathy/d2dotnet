using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A narrow way (a doorway, a gap in a wall) between her and a crowd beyond it: the spot an area skill is cast on, so that
/// those coming through walk into it one after the other. Any class's blast, by the level's own walls.
/// </summary>
// (The user, 15 December 2026: "fire meteors at narrow doorways in general, when there are many monsters on the other side.
// That way, the fire goes via the chokepoint. Perhaps that could apply to all AOE skills.")
public static class Chokepoint
{
    /// <summary>A way at most so many subtiles wide counts as narrow (a door of the game's is two or three).</summary>
    public const int Narrow = 4;

    // Nearer to her than this, the gap is where she stands, not one they come through.
    private const int NotAtHer = 4;

    // Those beyond it: in the way's direction from her, within this angle's cosine (60 degrees either side).
    private const double Ahead = 0.5;

    /// <summary>The narrow way the straight line from her to the crowd goes through, and those beyond it; null when none.</summary>
    /// <param name="grid">Her level's walls.</param>
    /// <param name="her">Where she stands.</param>
    /// <param name="enemies">Those about.</param>
    /// <param name="reach">How far she casts.</param>
    /// <param name="crowd">How many must be beyond it.</param>
    public static (Point Gap, IReadOnlyList<Monster> Beyond)? Find(MapGrid grid, Point her, IReadOnlyCollection<Monster> enemies, int reach, int crowd)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(enemies);
        var far = enemies.Where(m => m.Position.DistanceTo(her) > NotAtHer + 2).ToList();
        if (far.Count < crowd)
            return null;
        // Toward the middle of them.
        var (cx, cy) = (far.Average(m => (double)m.Position.X), far.Average(m => (double)m.Position.Y));
        var (dx, dy) = (cx - her.X, cy - her.Y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < NotAtHer + 2)
            return null;
        (dx, dy) = (dx / length, dy / length);
        for (var step = NotAtHer; step <= Math.Min(reach, length); step++)
        {
            var at = new Point((int)Math.Round(her.X + dx * step), (int)Math.Round(her.Y + dy * step));
            if (!grid.IsWalkable(at))
                return null; // a wall in the way: no way through on this line
            if (Width(grid, at, -dy, dx) > Narrow)
                continue;
            var beyond = far.Where(m => m.Position.DistanceTo(her) > step + 1
                && ((m.Position.X - her.X) * dx + (m.Position.Y - her.Y) * dy) / Math.Max(1, m.Position.DistanceTo(her)) >= Ahead).ToList();
            return beyond.Count >= crowd ? (at, beyond) : null;
        }

        return null;
    }

    /// <summary>How many walkable subtiles across the way is at <paramref name="at"/>, along (<paramref name="px"/>, <paramref name="py"/>), up to twice <see cref="Narrow"/>.</summary>
    public static int Width(MapGrid grid, Point at, double px, double py)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var width = 1;
        foreach (var sign in new[] { 1, -1 })
        {
            for (var i = 1; i <= Narrow * 2 && width <= Narrow * 2; i++)
            {
                if (!grid.IsWalkable(new Point((int)Math.Round(at.X + sign * px * i), (int)Math.Round(at.Y + sign * py * i))))
                    break;
                width++;
            }
        }

        return width;
    }
}
