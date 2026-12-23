using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Navigation;

/// <summary>
/// The teleportation pads of a level (objects.txt's <c>OperateFn</c> 27: the Arcane Sanctuary's), which carry them between
/// parts of it no walk joins: which one to step on when no path leads to a target.
/// </summary>
/// <remarks>
/// The map lists the pads two by two, and each of a pair carries to the other (50 of the 51 rides logged on three maps landed by
/// that one, the last on the pad it was clicked at), so the way is worked out over all of them (<see cref="Route"/>). Where that finds none, the pad is chosen by
/// where it stands: of those the character can walk to and has not used on this walk, the one nearest the target
/// (<see cref="Choose"/>); from where it lands them, the path is looked for again. (Run3750, 23:59:06, 21 December 2026: an
/// Amazon, who walks, "No path" from the sanctuary's landing to Horazon's Journal, on an arm the pads alone reach, three times
/// and out of the game. By the nearest alone a Paladin rode to an arm's end 66 from the journal and all the way back, again and
/// again, run3951 21:07:27-21:12, 23 December 2026.)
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

    // What a ride costs beside the walking, in subtiles: the click and the landing, about a second.
    private const int Ride = 10;

    /// <summary>
    /// The first pad of the shortest way from <paramref name="from"/> to <paramref name="target"/> over the platforms the pads join, on
    /// foot to each and carried to its partner, the next of its kind in the map's list; null: no such way, or pads not in pairs.
    /// </summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="pads">The pads, in the map's order (<see cref="Of"/>).</param>
    /// <param name="from">Where the character stands.</param>
    /// <param name="target">Where to.</param>
    /// <param name="failed">The pads that did not carry the character on this walk: not taken again.</param>
    public static (ObjectId Kind, Point At, Point Approach)? Route(MapGrid grid, IReadOnlyList<(ObjectId Kind, Point At)> pads, Point from, Point target, IReadOnlySet<Point> failed)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(pads);
        ArgumentNullException.ThrowIfNull(failed);
        if (pads.Count % 2 != 0 || Enumerable.Range(0, pads.Count / 2).Any(i => pads[2 * i].Kind != pads[2 * i + 1].Kind))
            return null;
        var platforms = new List<HashSet<Point>>();
        HashSet<Point> PlatformAt(Point at)
        {
            if (platforms.Find(p => p.Contains(at)) is { } known)
                return known;
            platforms.Add(Reach(grid, at, int.MaxValue));
            return platforms[^1];
        }

        // (An object stands on its own spot, the journal too: the open subtiles nearest it.)
        var near = Enumerable.Range(0, NearTarget + 1).Select(r => Square(target, r).Where(grid.IsWalkable).ToList()).FirstOrDefault(open => open.Count > 0);
        if (near is null)
            return null;
        var ways = new PriorityQueue<(Point At, int First, int Ridden, double Cost), double>([((from, -1, -1, 0), 0)]);
        var ridden = new HashSet<int>();
        while (ways.TryDequeue(out var way, out _))
        {
            // (The cheapest way is taken off first: a pad ridden before was ridden no dearer.)
            if (way.Ridden >= 0 && !ridden.Add(way.Ridden))
                continue;
            var platform = PlatformAt(way.At);
            if (way.First >= 0 && near.Exists(platform.Contains))
                return (pads[way.First].Kind, pads[way.First].At, Approach(pads[way.First].At, PlatformAt(from))!.Value);
            for (var i = 0; i < pads.Count; i++)
            {
                if (ridden.Contains(i) || failed.Contains(pads[i].At) || Approach(pads[i].At, platform) is null
                    || Square(pads[i ^ 1].At, 2).Where(grid.IsWalkable).OrderBy(a => a.DistanceTo(pads[i ^ 1].At)).Cast<Point?>().FirstOrDefault() is not { } landing)
                    continue;
                var cost = way.Cost + way.At.DistanceTo(pads[i].At) + Ride;
                ways.Enqueue((landing, way.First < 0 ? i : way.First, i, cost), cost);
            }
        }

        return null;
    }

    // How far from the target the nearest open subtile may be.
    private const int NearTarget = 5;

    private static Point? Approach(Point pad, HashSet<Point> platform) =>
        Square(pad, 2).Where(platform.Contains).OrderBy(a => a.DistanceTo(pad)).Cast<Point?>().FirstOrDefault();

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
        return open.Select(p => (p.Kind, p.At, Approach: Approach(p.At, reached)))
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

    private static IEnumerable<Point> Square(Point at, int within)
    {
        for (var dy = -within; dy <= within; dy++)
            for (var dx = -within; dx <= within; dx++)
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
