using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The teleportation pads of a level (objects.txt's <c>OperateFn</c> 27: the Arcane Sanctuary's), which carry them between
/// parts of it no walk joins: which one to step on when no path leads to a target.
/// </summary>
/// <remarks>
/// Where a pad leads is not in the map, so the pad is chosen by where it stands: of those the character can walk to and has not used
/// on this walk, the one nearest the target; from where it lands them, the path is looked for again. (Run3750, 23:59:06,
/// 21 December 2026: an Amazon, who walks, "No path" from the sanctuary's landing to Horazon's Journal, on an arm the pads
/// alone reach, three times and out of the game.)
/// </remarks>
public static class TeleportPads
{
    /// <summary>objects.txt's <c>OperateFn</c> of a teleportation pad.</summary>
    public const int OperateFunction = 27;

    /// <summary>The most pads stepped on in one walk, a cap on a round of pads that leads nowhere.</summary>
    public const int MostCrossings = 12;

    /// <summary>The pads of <paramref name="grid"/>'s levels, their world places and kinds, by the game's objects table.</summary>
    public static IReadOnlyList<(ObjectId Kind, Point At)> Of(MapGrid grid, GameTable<ObjectId, ObjectInfo> objects)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(objects);
        return [.. grid.Levels.SelectMany(level => level.Presets
            .Where(p => p.Kind == PresetKind.Object && objects.Find((ObjectId)p.ClassId)?.OperateFn == OperateFunction)
            .Select(p => ((ObjectId)p.ClassId, level.ToWorld(p.Position))))];
    }

    /// <summary>
    /// The pad to step on from <paramref name="from"/> for <paramref name="target"/>: one the character can walk to (a walkable subtile
    /// within 2 of it reached on foot, the approach), not in <paramref name="used"/>, nor the one the character stands by, the nearest the target; null: none.
    /// </summary>
    public static (ObjectId Kind, Point At, Point Approach)? Choose(MapGrid grid, IReadOnlyList<(ObjectId Kind, Point At)> pads, Point from, Point target, IReadOnlySet<Point> used)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(pads);
        ArgumentNullException.ThrowIfNull(used);
        var open = pads.Where(p => !used.Contains(p.At) && p.At.DistanceTo(from) > 4).ToList();
        if (open.Count == 0)
            return null;
        var reached = Reach(grid, from, open.Max(p => Math.Max(Math.Abs(p.At.X - from.X), Math.Abs(p.At.Y - from.Y))) + 3);
        return open.Select(p => (p.Kind, p.At, Approach: Around(p.At).Where(reached.Contains).OrderBy(a => a.DistanceTo(p.At)).Cast<Point?>().FirstOrDefault()))
            .Where(p => p.Approach is not null).OrderBy(p => p.At.DistanceTo(target))
            .Select(p => ((ObjectId, Point, Point)?)(p.Kind, p.At, p.Approach!.Value)).FirstOrDefault();
    }

    /// <summary>
    /// Whether the pad at <paramref name="pad"/>, clicked from <paramref name="before"/>, has carried the character to <paramref name="now"/>:
    /// far off at once, or off the pad with no short walk back to it.
    /// </summary>
    // (A distance alone missed the sanctuary's nearest two, 6 apart: carried from (25447,5570) to (25447,5576), taken for a click
    // that did nothing, and the pad walked back to over ten others, two minutes the wrong way; run3905 09:43:03, 23 December 2026.)
    public static bool Carried(MapGrid grid, Point pad, Point before, Point now)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return now.DistanceTo(before) > FarOff || (now.DistanceTo(pad) > OnThePad && grid.FindPath(now, before, null, ShortWalk) is null);
    }

    // Further than the step or two up to a pad; a pad clicked is stood on within so much; and a walk back no longer than this is
    // one the character may have made themself (a blow, a step aside).
    private const int FarOff = 8, OnThePad = 4, ShortWalk = 20;

    private static IEnumerable<Point> Around(Point at)
    {
        for (var dy = -2; dy <= 2; dy++)
            for (var dx = -2; dx <= 2; dx++)
                yield return new Point(at.X + dx, at.Y + dy);
    }

    // What the character reaches on foot from where the character stands (diagonals only past two open sides, as the path search walks), within
    // a square of the given half-width.
    private static HashSet<Point> Reach(MapGrid grid, Point start, int within)
    {
        var seen = new HashSet<Point> { start };
        var queue = new Queue<Point>([start]);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    var n = new Point(c.X + dx, c.Y + dy);
                    if ((dx, dy) == (0, 0) || Math.Abs(n.X - start.X) > within || Math.Abs(n.Y - start.Y) > within || !grid.IsWalkable(n)
                        || (dx != 0 && dy != 0 && (!grid.IsWalkable(new Point(c.X + dx, c.Y)) || !grid.IsWalkable(new Point(c.X, c.Y + dy)))))
                        continue;
                    if (seen.Add(n))
                        queue.Enqueue(n);
                }
        }

        return seen;
    }
}
