using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A narrow way (a doorway, a gap in a wall) between them and a crowd beyond it: the spot an area skill is cast on, so that
/// those coming through walk into it one after the other. Any class's blast, by the level's own walls.
/// </summary>
// (The user, 15 December 2026: "fire meteors at narrow doorways in general, when there are many monsters on the other side.
// That way, the fire goes via the chokepoint. Perhaps that could apply to all AOE skills.")
public static class Chokepoint
{
    /// <summary>A way at most so many subtiles wide counts as narrow (a door of the game's is two or three).</summary>
    public const int Narrow = 4;

    // Nearer to them than this, the gap is where the character stands, not one they come through.
    private const int NotAtCharacter = 4;

    // Those beyond it: in the way's direction from them, within this angle's cosine (60 degrees either side).
    private const double Ahead = 0.5;

    /// <summary>The narrow way the straight line from them to the crowd goes through, and those beyond it; null when none.</summary>
    /// <param name="grid">Their level's walls.</param>
    /// <param name="character">Where the character stands.</param>
    /// <param name="enemies">Those about.</param>
    /// <param name="reach">How far the character casts.</param>
    /// <param name="crowd">How many must be beyond it.</param>
    public static (Point Gap, IReadOnlyList<Monster> Beyond)? Find(MapGrid grid, Point character, IReadOnlyCollection<Monster> enemies, int reach, int crowd)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(enemies);
        var far = enemies.Where(m => m.Position.DistanceTo(character) > NotAtCharacter + 2).ToList();
        if (far.Count < crowd)
            return null;
        // Toward the middle of them.
        var (cx, cy) = (far.Average(m => (double)m.Position.X), far.Average(m => (double)m.Position.Y));
        var (dx, dy) = (cx - character.X, cy - character.Y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < NotAtCharacter + 2)
            return null;
        (dx, dy) = (dx / length, dy / length);
        for (var step = NotAtCharacter; step <= Math.Min(reach, length); step++)
        {
            var at = new Point((int)Math.Round(character.X + dx * step), (int)Math.Round(character.Y + dy * step));
            if (!grid.IsWalkable(at))
                return null; // a wall in the way: no way through on this line
            if (Width(grid, at, -dy, dx) > Narrow)
                continue;
            var beyond = far.Where(m => m.Position.DistanceTo(character) > step + 1
                && ((m.Position.X - character.X) * dx + (m.Position.Y - character.Y) * dy) / Math.Max(1, m.Position.DistanceTo(character)) >= Ahead).ToList();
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
