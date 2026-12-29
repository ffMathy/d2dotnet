using System.Collections.Immutable;
namespace D2Dotnet.Maps;

/// <summary>
/// The walkable subtiles of one or more levels, in world subtiles (the positions a running game reports), and paths
/// across them: levels that touch, such as a town and the wilderness around it, make one grid.
/// </summary>
/// <remarks>
/// A subtile is walkable when the first level whose collision map covers it says so (<see cref="CollisionMap.IsWalkable(Point)"/>).
/// Paths are A* over the eight neighbours of a subtile, diagonal steps costing √2, and never cut a corner: a diagonal
/// step needs both subtiles beside it to be walkable. A step with no room to stand (<see cref="HasRoomToStand"/>), away from the path's ends,
/// is dear, so a gap too narrow for a character is taken only where there is no other way. <see cref="Block"/> adds obstacles the collision map does not
/// hold; a grid with blocks is not thread-safe.
/// </remarks>
public sealed partial class MapGrid
{
    private static readonly ImmutableArray<(int Dx, int Dy, float Cost)> Steps =
    [
        (1, 0, 1), (-1, 0, 1), (0, 1, 1), (0, -1, 1),
        (1, 1, 1.4142135f), (1, -1, 1.4142135f), (-1, 1, 1.4142135f), (-1, -1, 1.4142135f),
    ];

    private readonly MapLevel[] _levels;

    /// <summary>A grid over <paramref name="levels"/>, each at its <see cref="MapLevel.Origin"/>.</summary>
    /// <exception cref="ArgumentException">No level is given, or a level has no collision map.</exception>
    public MapGrid(params IEnumerable<MapLevel> levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        _levels = [.. levels];
        if (_levels.Length == 0)
            throw new ArgumentException("A grid needs at least one level.", nameof(levels));
        if (_levels.FirstOrDefault(l => l.Collision is null) is { } empty)
            throw new ArgumentException($"{empty.Id} has no collision map.", nameof(levels));

        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        foreach (var level in _levels)
        {
            left = Math.Min(left, level.Origin.X);
            top = Math.Min(top, level.Origin.Y);
            right = Math.Max(right, level.Origin.X + level.Collision!.Width);
            bottom = Math.Max(bottom, level.Origin.Y + level.Collision.Height);
        }

        Bounds = new Rect(left, top, right - left, bottom - top);
        _walkable = new byte[Bounds.Width * Bounds.Height];
        _live = new int[_walkable.Length];
        Array.Fill(_live, NotLive);
        (_blocked, _opened) = ([], []);
        _standing = [.. _levels.SelectMany(l => l.Presets.Where(p => p.Kind == PresetKind.Npc && p.ClassId == (int)MonsterId.BarricadeTower).Select(p => l.ToWorld(p.Position)))
            .SelectMany(at => Enumerable.Range(-1, 3).SelectMany(dy => Enumerable.Range(-1, 3).Select(dx => new Point(at.X + dx, at.Y + dy))))];
    }

    // The archers' towers in Act 5's ramparts: monsters to the game, so in no collision map, yet they never move and nothing brings them down.
    // Three subtiles each way (monstats2.txt's SizeX and SizeY). (Each way through a rampart's gap with a tower in it was walked into it: 2 to 7 s
    // at each, four times in the Frozen Tundra, run4116 22:07:51-22:11:49, 25 December 2026.)
    private readonly HashSet<Point> _standing;

    /// <summary>The levels of the grid.</summary>
    public IReadOnlyList<MapLevel> Levels => _levels;

    /// <summary>The smallest rectangle around every level, in world subtiles.</summary>
    public Rect Bounds { get; }

    /// <summary>The level whose collision map covers <paramref name="world"/>, or null.</summary>
    public MapLevel? LevelAt(Point world)
    {
        foreach (var level in _levels)
        {
            var local = level.ToLocal(world);
            if (level.Collision!.IsCovered(local.X, local.Y))
                return level;
        }

        return null;
    }

    /// <summary>
    /// True when <paramref name="world"/> is walkable: not <see cref="Block"/>ed nor under a rampart's tower, and <see cref="Open"/>ed, or else
    /// walkable by the game's own collision where <see cref="Overlay"/> gave it, or else by the generated collision map.
    /// </summary>
    public bool IsWalkable(Point world) => Inside(world) && IsWalkable(IndexOf(world), world);

    /// <summary>
    /// True when a character can stand on <paramref name="world"/>: they take up the four subtiles beside it too, and the game lets none
    /// of the five into a wall or an object (one that is only <see cref="IsWalkable(Point)"/> may lie right beside a wall).
    /// </summary>
    // (Of 35 recorded positions of a character with the game's collision read round them, none had a blocked subtile beside it, three had
    // one off its corner; their own flag, 0x80, lies on all five.)
    public bool HasRoomToStand(Point world) =>
        IsWalkable(world) && IsWalkable(world with { X = world.X - 1 }) && IsWalkable(world with { X = world.X + 1 })
        && IsWalkable(world with { Y = world.Y - 1 }) && IsWalkable(world with { Y = world.Y + 1 });

    // (Kept for each subtile once looked up: a path search asks some 400,000 times, and the Chaos Sanctuary's took 0.8 s
    // of the bot's heartbeat, in the middle of packs, with 60 of its rooms read live.)
    private bool IsWalkable(int index, Point world)
    {
        if (_walkable[index] is var known && known != Unknown)
            return known == Walkable;
        var walkable = LookUp(index, world);
        _walkable[index] = walkable ? Walkable : Solid;
        return walkable;
    }

    private bool LookUp(int index, Point world)
    {
        if (_blocked.Contains(world) || _standing.Contains(world) || LevelAt(world) is not { } level)
            return false;
        if (_opened.Contains(world))
            return true;
        if (_live[index] is var live && live != NotLive)
            return (live & CollisionMap.BlockWalking) == 0;
        return level.Collision!.IsWalkable(level.ToLocal(world));
    }

    private int IndexOf(Point p) => (p.Y - Bounds.Y) * Bounds.Width + (p.X - Bounds.X);

    private bool Inside(Point p) => p.X >= Bounds.X && p.Y >= Bounds.Y && p.X < Bounds.X + Bounds.Width && p.Y < Bounds.Y + Bounds.Height;

    private const byte Unknown = 0, Walkable = 1, Solid = 2;
    private const int NotLive = -1;

    // What IsWalkable found for each subtile of the bounds; unknown again where a room is laid or a subtile opened or blocked.
    private readonly byte[] _walkable;

    // The flags of the rooms laid over the grid (Overlay), each at its subtile of the bounds.
    private readonly int[] _live;

    private void Forget(Point world)
    {
        if (!Inside(world))
            return;
        _walkable[IndexOf(world)] = Unknown;
        _changes++;
    }

    /// <summary>
    /// The game's own collision flags at <paramref name="world"/> where <see cref="Overlay"/> gave a room covering it,
    /// else null.
    /// </summary>
    public ushort? LiveFlags(Point world) =>
        Inside(world) && _live[IndexOf(world)] is var live && live != NotLive ? (ushort)live : null;

    private readonly HashSet<Point> _blocked;
    private readonly HashSet<Point> _opened;

    /// <summary>
    /// Lays a room's collision as the running game holds it over the grid (a room read from the game's memory: its
    /// place in world subtiles and its flag words, row by row): where it lies, it decides what is walkable instead of
    /// the generated map, which can be wrong (the game may draw a wall another way than the generator: a row of the
    /// Durance of Hate's first level that the map holds open is solid in the game). A room laid again at the same place
    /// replaces the earlier one.
    /// </summary>
    /// <returns>
    /// The subtiles of the room, inside the grid's levels, whose walkability differs from the generated map's.
    /// </returns>
    /// <exception cref="ArgumentException"><paramref name="cells"/> does not hold width × height cells.</exception>
    public IReadOnlyList<Point> Overlay(Rect bounds, ReadOnlySpan<ushort> cells)
    {
        if (bounds.IsEmpty || cells.Length != bounds.Width * bounds.Height)
            throw new ArgumentException("The room needs width × height cells.", nameof(cells));
        var differ = new List<Point>();
        for (var y = bounds.Y; y < bounds.Bottom; y++)
        {
            for (var x = bounds.X; x < bounds.Right; x++)
            {
                var world = new Point(x, y);
                if (!Inside(world))
                    continue;
                var flags = cells[(y - bounds.Y) * bounds.Width + (x - bounds.X)];
                var index = IndexOf(world);
                if (_live[index] != flags)
                {
                    _live[index] = flags;
                    Forget(world);
                }

                if (LevelAt(world) is not { } level)
                    continue;
                var live = (flags & CollisionMap.BlockWalking) == 0;
                if (live != level.Collision!.IsWalkable(level.ToLocal(world)))
                    differ.Add(world);
            }
        }

        return differ;
    }

    /// <summary>
    /// Makes the subtiles within <paramref name="radius"/> of <paramref name="world"/> (Chebyshev distance) walkable,
    /// for a passage the collision map holds as solid: a closed door, which is opened on the way. <see cref="Block"/>
    /// still wins.
    /// </summary>
    public void Open(Point world, int radius = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        for (var dy = -radius; dy <= radius; dy++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                var opened = new Point(world.X + dx, world.Y + dy);
                _opened.Add(opened);
                Forget(opened);
            }
        }
    }

    /// <summary>The subtiles <see cref="Block"/> made unwalkable.</summary>
    public IReadOnlyCollection<Point> Blocked => _blocked;

    /// <summary>
    /// Makes the subtiles within <paramref name="radius"/> of <paramref name="world"/> (Chebyshev distance) unwalkable,
    /// for something the collision map does not hold, such as a unit or an object in the way; paths go round them.
    /// </summary>
    public void Block(Point world, int radius = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        for (var dy = -radius; dy <= radius; dy++)
        {
            for (var dx = -radius; dx <= radius; dx++)
            {
                var blocked = new Point(world.X + dx, world.Y + dy);
                _blocked.Add(blocked);
                Forget(blocked);
            }
        }
    }

    /// <summary>Makes every <see cref="Block"/>ed subtile walkable again.</summary>
    public void ClearBlocks()
    {
        var blocked = _blocked.ToList();
        _blocked.Clear();
        blocked.ForEach(Forget);
    }

    /// <summary>
    /// True when nothing <paramref name="blocking"/> lies on the line from <paramref name="from"/> to
    /// <paramref name="to"/> (world subtiles): a missile cast from one reaches the other. The line is traced cell by cell
    /// as the engine traces it (Bresenham, along the major axis); the two end cells are not tested, so a unit standing
    /// against a wall can still be hit. A cell no level covers blocks.
    /// </summary>
    /// <param name="from">One end, such as the caster.</param>
    /// <param name="to">The other end, such as the target.</param>
    /// <param name="blocking">The collision flags that stop the line; <see cref="CollisionMap.MissileFlight"/> for a missile.</param>
    public bool IsLineClear(Point from, Point to, ushort blocking = CollisionMap.MissileFlight)
    {
        int dx = Math.Abs(to.X - from.X), dy = Math.Abs(to.Y - from.Y);
        int stepX = to.X >= from.X ? 1 : -1, stepY = to.Y >= from.Y ? 1 : -1;
        int x = from.X, y = from.Y, error = 0;
        var major = Math.Max(dx, dy);
        for (var i = 1; i < major; i++)
        {
            // Advance along the major axis; the minor one follows the error term.
            if (dx >= dy)
            {
                x += stepX;
                error += dy;
                if (2 * error >= dx)
                {
                    y += stepY;
                    error -= dx;
                }
            }
            else
            {
                y += stepY;
                error += dx;
                if (2 * error >= dy)
                {
                    x += stepX;
                    error -= dy;
                }
            }

            if (IsBlocked(new Point(x, y), blocking))
                return false;
        }

        return true;
    }

    /// <summary>
    /// True when nothing <paramref name="blocking"/> lies within <paramref name="halfWidth"/> subtiles of the line from
    /// <paramref name="from"/> to <paramref name="to"/>: a missile as wide as twice that gets through, where
    /// <see cref="IsLineClear(Point, Point, ushort)"/>'s thin line can slip past the end or the corner of a wall the
    /// missile clips. Cells are tested by their centres; the two end cells, and cells beyond the ends, are not tested,
    /// so a unit standing against a wall can still be hit. A cell no level covers blocks.
    /// </summary>
    /// <param name="from">One end, such as the caster.</param>
    /// <param name="to">The other end, such as the target.</param>
    /// <param name="halfWidth">How far either side of the line counts, in subtiles (0.75 for a bolt).</param>
    /// <param name="blocking">The collision flags that stop the missile.</param>
    public bool IsLineClear(Point from, Point to, float halfWidth, ushort blocking = CollisionMap.MissileFlight)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(halfWidth);
        if (!IsLineClear(from, to, blocking))
            return false;
        double dx = to.X - from.X, dy = to.Y - from.Y;
        var length = Math.Sqrt(dx * dx + dy * dy);
        if (length < 1)
            return true;
        // (Row by row along the longer of its two sides, only the cells of the strip in each: the whole rectangle round the line was looked through, four hundred cells
        // and more for one, and each of the High Council took 25 ms to be told out of reach; run4217 04:13:01-04, 27 December 2026.)
        var reach = (int)Math.Ceiling(halfWidth);
        var steep = Math.Abs(dy) > Math.Abs(dx);
        var (first, last, start, along1, across1) = steep ? (from.Y, to.Y, from.X, dy, dx) : (from.X, to.X, from.Y, dx, dy);
        var band = halfWidth * length / Math.Abs(along1) + 1;
        for (var major = Math.Min(first, last) - reach; major <= Math.Max(first, last) + reach; major++)
        {
            var middle = start + (major - first) * across1 / along1;
            for (var minor = (int)Math.Floor(middle - band); minor <= middle + band; minor++)
            {
                var (x, y) = steep ? (minor, major) : (major, minor);
                var cell = new Point(x, y);
                if (cell == from || cell == to)
                    continue;
                double ox = x - from.X, oy = y - from.Y;
                var along = (ox * dx + oy * dy) / length;
                if (along <= 0 || along >= length || Math.Abs(ox * dy - oy * dx) / length > halfWidth)
                    continue;
                if (IsBlocked(cell, blocking))
                    return false;
            }
        }

        return true;
    }

    // True when a cell holds one of the flags, or no level covers it.
    private bool IsBlocked(Point world, ushort flags)
    {
        if (LevelAt(world) is not { } level)
            return true;
        // The game's own flags where a room of it lies there; else the generated map's, where the missile mask is
        // widened to all that blocks walking (the generated map's barrier flags are not trusted).
        if (LiveFlags(world) is { } live)
            return (live & flags) != 0;
        if (flags == CollisionMap.MissileFlight)
            flags = CollisionMap.MissileFlightGenerated;
        else if (flags == CollisionMap.LeapFlight)
            flags = CollisionMap.LeapFlightGenerated;
        var local = level.ToLocal(world);
        return (level.Collision![local.X, local.Y] & flags) != 0;
    }

    /// <summary>
    /// The walkable subtile nearest to <paramref name="world"/>, searching outwards up to <paramref name="radius"/>
    /// subtiles (Chebyshev distance); null when there is none.
    /// </summary>
    public Point? NearestWalkable(Point world, int radius = 30)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(radius);
        for (var r = 0; r <= radius; r++)
        {
            Point? best = null;
            var bestDistance = int.MaxValue;
            for (var dy = -r; dy <= r; dy++)
            {
                for (var dx = -r; dx <= r; dx++)
                {
                    if (Math.Max(Math.Abs(dx), Math.Abs(dy)) != r)
                        continue;
                    var p = new Point(world.X + dx, world.Y + dy);
                    var distance = dx * dx + dy * dy;
                    if (distance < bestDistance && IsWalkable(p))
                        (best, bestDistance) = (p, distance);
                }
            }

            if (best is not null)
                return best;
        }

        return null;
    }

    /// <summary>
    /// The walkable subtiles reached on foot from <paramref name="start"/> (steps as the path search takes them: the
    /// eight neighbours, a diagonal step only with both subtiles beside it walkable), <paramref name="start"/> included,
    /// staying within <paramref name="within"/> (the grid's <see cref="Bounds"/> when null). Empty when
    /// <paramref name="start"/> is not walkable or outside.
    /// </summary>
    public HashSet<Point> ReachableFrom(Point start, Rect? within = null)
    {
        var bounds = within ?? Bounds;
        if (!bounds.Contains(start) || !IsWalkable(start))
            return [];
        return Flood(start, bounds, [start]);
    }

    /// <summary>
    /// The walkable subtiles of <paramref name="within"/> reached on foot from <paramref name="start"/> (as <see cref="ReachableFrom"/>) without a step
    /// onto or beside any of <paramref name="shut"/>: those a monster stands on. A narrow passage ends at them.
    /// </summary>
    /// <param name="start">Where the walk begins, whoever stands beside it.</param>
    /// <param name="shut">The subtiles nobody passes.</param>
    /// <param name="within">The part of the grid looked at.</param>
    public HashSet<Point> ReachablePast(Point start, IEnumerable<Point> shut, Rect within)
    {
        ArgumentNullException.ThrowIfNull(shut);
        if (!within.Contains(start) || !IsWalkable(start))
            return [];
        var seen = new HashSet<Point> { start };
        foreach (var at in shut)
        {
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                    seen.Add(new Point(at.X + dx, at.Y + dy));
            }
        }

        return Flood(start, within, seen);
    }

    /// <summary>
    /// The largest walkable part of <paramref name="within"/> (the grid's <see cref="Bounds"/> when null): its subtiles
    /// reached from one another on foot (as <see cref="ReachableFrom"/>), so small pockets walled off from the rest are
    /// left out. Of parts of the same size, the first met row by row from the top-left; empty when nothing is walkable.
    /// </summary>
    /// <remarks>Moved from the SampleBot's <c>Bot.MainRegion</c> (stage 11).</remarks>
    public HashSet<Point> LargestRegion(Rect? within = null)
    {
        var bounds = within ?? Bounds;
        var seen = new HashSet<Point>();
        HashSet<Point> best = [];
        int left = bounds.Left, top = bounds.Top, right = bounds.Right, bottom = bounds.Bottom;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var start = new Point(x, y);
                if (!IsWalkable(start) || !seen.Add(start))
                    continue;
                var part = Flood(start, bounds, seen);
                if (part.Count > best.Count)
                    best = part;
            }
        }

        return best;
    }

    // The subtiles reached from start (already in seen) within the bounds, each added to seen as it is reached.
    private HashSet<Point> Flood(Point start, Rect bounds, HashSet<Point> seen)
    {
        int left = bounds.Left, top = bounds.Top, right = bounds.Right, bottom = bounds.Bottom;
        var part = new HashSet<Point> { start };
        var queue = new Queue<Point>([start]);
        while (queue.Count > 0)
        {
            var c = queue.Dequeue();
            for (var dy = -1; dy <= 1; dy++)
            {
                for (var dx = -1; dx <= 1; dx++)
                {
                    var n = new Point(c.X + dx, c.Y + dy);
                    if ((dx, dy) == (0, 0) || n.X < left || n.Y < top || n.X >= right || n.Y >= bottom || !IsWalkable(n)
                        || (dx != 0 && dy != 0 && (!IsWalkable(new Point(c.X + dx, c.Y)) || !IsWalkable(new Point(c.X, c.Y + dy)))))
                        continue;
                    if (seen.Add(n))
                    {
                        part.Add(n);
                        queue.Enqueue(n);
                    }
                }
            }
        }

        return part;
    }

    /// <summary>
    /// The shortest path from <paramref name="from"/> to <paramref name="to"/>, both first moved to the nearest walkable
    /// subtile (see <see cref="NearestWalkable"/>): every subtile on the way, the two ends included. Null when either end
    /// has no walkable subtile near it or no path joins them.
    /// </summary>
    public IReadOnlyList<Point>? FindPath(Point from, Point to) => FindPath(from, to, null);

    /// <summary>
    /// The cheapest path from <paramref name="from"/> to <paramref name="to"/> when entering a subtile also costs
    /// <paramref name="extraCost"/> of it (negative counts as 0): for example more near monsters, so the path keeps away
    /// from them where the map leaves room. Without an extra cost it is the shortest path (<see cref="FindPath(Point, Point)"/>).
    /// </summary>
    /// <param name="from">Where the path starts.</param>
    /// <param name="to">Where it ends.</param>
    /// <param name="extraCost">What entering a subtile costs besides its step; asked once a subtile.</param>
    /// <param name="maxCost">The dearest path wanted (steps, a diagonal counting about 1.4, the extra costs, and what the steps without room to stand cost): null when the cheapest is dearer.</param>
    public IReadOnlyList<Point>? FindPath(Point from, Point to, Func<Point, float>? extraCost, float maxCost = float.PositiveInfinity)
    {
        if (NearestWalkable(from) is not { } start || NearestWalkable(to) is not { } goal)
            return null;

        int width = Bounds.Width, height = Bounds.Height;
        var cost = new float[width * height];
        Array.Fill(cost, float.PositiveInfinity);
        var parent = new int[width * height];
        var closed = new bool[width * height];
        var extra = extraCost is null ? null : new float[width * height];
        if (extra is not null)
            Array.Fill(extra, float.NaN);
        var open = new PriorityQueue<Point, float>();
        cost[IndexOf(start)] = 0;
        open.Enqueue(start, Heuristic(start, goal));

        while (open.TryDequeue(out var current, out var estimate))
        {
            if (estimate > maxCost)
                return null;
            var at = IndexOf(current);
            if (current == goal)
                return extraCost is null ? Straighten(Unwind(parent, IndexOf(start), at)) : Unwind(parent, IndexOf(start), at);
            if (closed[at])
                continue; // a stale entry
            closed[at] = true;

            var currentCost = cost[at];
            foreach (var (dx, dy, stepCost) in Steps)
            {
                var next = new Point(current.X + dx, current.Y + dy);
                if (!Inside(next))
                    continue;
                var i = at + dy * width + dx;
                // (Dearer than the way there already known, whatever entering it costs: the other looks are saved.)
                if (currentCost + stepCost >= cost[i] || !IsWalkable(i, next))
                    continue;
                if (dx != 0 && dy != 0 && (!IsWalkable(at + dx, new Point(current.X + dx, current.Y)) || !IsWalkable(at + dy * width, new Point(current.X, current.Y + dy))))
                    continue;

                var nextCost = currentCost + stepCost + (extra is null ? 0 : ExtraOf(i, next)) + (_costs?[next] ?? 0) + RoomCost(next, start, goal);
                if (nextCost >= cost[i])
                    continue;
                cost[i] = nextCost;
                parent[i] = at;
                open.Enqueue(next, nextCost + Heuristic(next, goal));
            }
        }

        return null;

        float ExtraOf(int i, Point p) => float.IsNaN(extra[i]) ? extra[i] = Math.Max(0, extraCost!(p)) : extra[i];
    }

    /// <summary>
    /// The shortest path from <paramref name="from"/> (moved to the nearest walkable subtile) to the nearest walkable
    /// subtile <paramref name="isGoal"/> accepts, such as the first subtiles of the next level: every subtile on the way,
    /// both ends included. Null when no goal can be reached. The same steps as <see cref="FindPath(Point, Point)"/>; no heuristic, so
    /// it searches outwards evenly.
    /// </summary>
    /// <param name="from">Where the path starts.</param>
    /// <param name="isGoal">Which subtiles end it.</param>
    /// <param name="maxLength">How far (in steps, a diagonal counting about 1.4) to search before giving up; unlimited by default.</param>
    public IReadOnlyList<Point>? FindPathTo(Point from, Func<Point, bool> isGoal, float maxLength = float.PositiveInfinity)
    {
        ArgumentNullException.ThrowIfNull(isGoal);
        // (What it costs to get there is no reason to call it out of reach: then the shortest way, whatever lies on it or beside it.)
        return SearchTo(from, isGoal, maxLength) ?? (float.IsPositiveInfinity(maxLength) ? null : SearchTo(from, isGoal, maxLength, free: true));
    }

    private IReadOnlyList<Point>? SearchTo(Point from, Func<Point, bool> isGoal, float maxLength, bool free = false)
    {
        if (NearestWalkable(from) is not { } start)
            return null;

        int width = Bounds.Width, height = Bounds.Height;
        var cost = new float[width * height];
        Array.Fill(cost, float.PositiveInfinity);
        var parent = new int[width * height];
        var open = new PriorityQueue<Point, float>();
        cost[Index(start)] = 0;
        open.Enqueue(start, 0);

        while (open.TryDequeue(out var current, out var currentCost))
        {
            if (currentCost > cost[Index(current)])
                continue; // a stale entry
            if (isGoal(current))
                return Unwind(parent, Index(start), Index(current));

            foreach (var (dx, dy, stepCost) in Steps)
            {
                var next = new Point(current.X + dx, current.Y + dy);
                if (!Inside(next) || !IsWalkable(next))
                    continue;
                if (dx != 0 && dy != 0 && (!IsWalkable(new Point(current.X + dx, current.Y)) || !IsWalkable(new Point(current.X, current.Y + dy))))
                    continue;

                var nextCost = currentCost + stepCost + (free ? 0 : (_costs?[next] ?? 0) + RoomCost(next, start, start));
                var i = Index(next);
                if (nextCost >= cost[i] || nextCost > maxLength)
                    continue;
                cost[i] = nextCost;
                parent[i] = Index(current);
                open.Enqueue(next, nextCost);
            }
        }

        return null;

        int Index(Point p) => IndexOf(p);
    }

    // The directions a teleport search asks how far a hop gets in.
    private const int Directions = 16;
    private static readonly System.Collections.Immutable.ImmutableArray<(float X, float Y)> Direction =
        [.. Enumerable.Range(0, Directions).Select(k => (MathF.Cos(k * MathF.Tau / Directions), MathF.Sin(k * MathF.Tau / Directions)))];

    // Octile distance: exact for eight-way steps on an empty grid, so A* stays optimal.
    /// <summary>
    /// The fewest teleports from <paramref name="from"/> to <paramref name="to"/> (each end moved to the nearest walkable
    /// subtile): the landings in order, the goal last, the start left out. A teleport goes over walls, water and the void,
    /// so the way is not the walking path: it lands on walkable subtiles with open ground all round them (on a lattice
    /// <paramref name="spacing"/> apart, and the goal), each at most <paramref name="maxHop"/> from the last and one
    /// <paramref name="canHop"/> allows (by its offset: what the cursor can reach). Of the ways with the fewest hops, the
    /// shortest. Null when the goal cannot be reached that way.
    /// </summary>
    /// <param name="from">Where the character stands.</param>
    /// <param name="to">Where the character is going.</param>
    /// <param name="maxHop">The longest hop, in subtiles.</param>
    /// <param name="canHop">Whether a hop by this offset (x, y) can be cast; every one up to <paramref name="maxHop"/> when null.</param>
    /// <param name="canLand">Whether a landing may be used (one that failed left out); every one when null.</param>
    /// <param name="spacing">How far apart the landings looked at are.</param>
    public IReadOnlyList<Point>? FindTeleportPath(Point from, Point to, float maxHop, Func<int, int, bool>? canHop = null,
        Func<Point, bool>? canLand = null, int spacing = 3) => FindTeleportPath(from, to, maxHop, canHop, canLand, null, spacing);

    /// <summary>
    /// As <see cref="FindTeleportPath(Point, Point, float, Func{int, int, bool}?, Func{Point, bool}?, int)"/>, each landing on
    /// the way (not the goal) costing <paramref name="landingCost"/> more, in hops: what stands there (a pack of monsters) is
    /// gone round when the way round is worth it.
    /// </summary>
    /// <param name="from">Where the character stands.</param>
    /// <param name="to">Where the character goes.</param>
    /// <param name="maxHop">How far one hop reaches.</param>
    /// <param name="canHop">Whether a hop by that offset can be cast (all, when null).</param>
    /// <param name="canLand">Whether the character may land there (all walkable, when null).</param>
    /// <param name="landingCost">What landing there costs besides the hop, in hops (none, when null).</param>
    /// <param name="spacing">The lattice the landings are on.</param>
    /// <param name="canCross">Whether a hop gets from the one spot to the other (over everything, when null): where a wall stops it, one with none between.</param>
    public IReadOnlyList<Point>? FindTeleportPath(Point from, Point to, float maxHop, Func<int, int, bool>? canHop,
        Func<Point, bool>? canLand, Func<Point, float>? landingCost, int spacing = 3, Func<Point, Point, bool>? canCross = null) =>
        FindHopPath(from, to, maxHop, canHop, canLand, landingCost, canCross, spacing);

    /// <summary>
    /// The fewest leaps from <paramref name="from"/> to <paramref name="to"/>, as <see cref="FindTeleportPath(Point, Point, float, Func{int, int, bool}?, Func{Point, bool}?, int)"/>
    /// finds teleports, but each over nothing that stops a leap (<see cref="CollisionMap.LeapFlight"/>): over water, the
    /// void, a crate or a barrel, never through a wall. The landings in order, the goal last; null when there is none.
    /// </summary>
    /// <param name="from">Where they stand.</param>
    /// <param name="to">Where they go.</param>
    /// <param name="maxHop">How far one leap reaches.</param>
    /// <param name="spacing">The lattice the landings are on.</param>
    public IReadOnlyList<Point>? FindLeapPath(Point from, Point to, float maxHop, int spacing = 1) =>
        FindHopPath(from, to, maxHop, null, null, null, (a, b) => IsLineClear(a, b, CollisionMap.LeapFlight), spacing);

    // The search of both: a hop a cast allows by its offset, to a landing allowed, and over the line between when asked.
    private IReadOnlyList<Point>? FindHopPath(Point from, Point to, float maxHop, Func<int, int, bool>? canHop,
        Func<Point, bool>? canLand, Func<Point, float>? landingCost, Func<Point, Point, bool>? canCross, int spacing)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxHop, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(spacing, 1);
        if (NearestWalkable(from) is not { } start || NearestWalkable(to) is not { } goal)
            return null;

        // A hop costs 1, and a little for its length (of two ways with as many hops, the shorter); the heuristic, the hops
        // left at the longest hop, never overestimates.
        const float PerSubtile = 0.001f;
        var reach = (int)maxHop;
        // Which offsets a hop makes, asked once each (a search asks for each some hundred times), and how far one gets in
        // each of sixteen directions: a cast reaches half as far down the screen as up, and an estimate that does not know
        // had every landing on the way looked at (the Chaos Sanctuary, from its entrance to its end).
        var side = 2 * reach + 1;
        var hops = new bool[side * side];
        Span<float> farthest = stackalloc float[Directions];
        for (var dy = -reach; dy <= reach; dy++)
        {
            for (var dx = -reach; dx <= reach; dx++)
            {
                if (MathF.Sqrt(dx * dx + dy * dy) > maxHop || !(canHop?.Invoke(dx, dy) ?? true))
                    continue;
                hops[(dy + reach) * side + dx + reach] = true;
                for (var k = 0; k < Directions; k++)
                    farthest[k] = MathF.Max(farthest[k], dx * Direction[k].X + dy * Direction[k].Y);
            }
        }

        var gets = farthest.ToArray();
        var landable = new Dictionary<Point, bool>();
        var cost = new Dictionary<Point, float> { [start] = 0 };
        var parent = new Dictionary<Point, Point>();
        var closed = new HashSet<Point>();
        var open = new PriorityQueue<Point, float>();
        open.Enqueue(start, Estimate(start));
        while (open.TryDequeue(out var current, out _))
        {
            if (current == goal)
            {
                var landings = new List<Point>();
                for (var p = goal; p != start; p = parent[p])
                    landings.Add(p);
                landings.Reverse();
                return landings;
            }

            if (!closed.Add(current))
                continue;
            // (A goal it cannot reach would have it search the whole level: a few thousand landings are enough.)
            if (closed.Count > MaxTeleportLandings)
                return null;
            var here = cost[current];
            if (Hop(current, goal) && (canCross?.Invoke(current, goal) ?? true))
                Relax(current, goal, here);
            // The lattice points within reach (in world subtiles, aligned so neighbouring searches share them).
            var x0 = FloorTo(current.X - reach);
            var y0 = FloorTo(current.Y - reach);
            for (var y = y0; y <= current.Y + reach; y += spacing)
            {
                for (var x = x0; x <= current.X + reach; x += spacing)
                {
                    var next = new Point(x, y);
                    if (next == current || closed.Contains(next) || !Hop(current, next) || !Landable(next)
                        || !(canCross?.Invoke(current, next) ?? true))
                        continue;
                    Relax(current, next, here);
                }
            }
        }

        return null;

        int FloorTo(int v) => (int)Math.Floor(v / (double)spacing) * spacing;

        float Length(Point a, Point b) => MathF.Sqrt((a.X - b.X) * (a.X - b.X) + (float)(a.Y - b.Y) * (a.Y - b.Y));

        float Estimate(Point p)
        {
            var (dx, dy, length) = (goal.X - p.X, goal.Y - p.Y, Length(p, goal));
            var left = length / maxHop;
            for (var k = 0; k < Directions; k++)
                if (gets[k] > 0)
                    left = MathF.Max(left, (dx * Direction[k].X + dy * Direction[k].Y) / gets[k]);
            return MathF.Ceiling(left - 0.001f) + PerSubtile * length;
        }

        bool Hop(Point a, Point b)
        {
            var (dx, dy) = (b.X - a.X + reach, b.Y - a.Y + reach);
            return dx >= 0 && dy >= 0 && dx < side && dy < side && hops[dy * side + dx];
        }

        bool Landable(Point p)
        {
            if (landable.TryGetValue(p, out var known))
                return known;
            var ok = canLand?.Invoke(p) ?? true;
            for (var dy = -1; ok && dy <= 1; dy++)
                for (var dx = -1; ok && dx <= 1; dx++)
                    ok = IsWalkable(new Point(p.X + dx, p.Y + dy));
            landable[p] = ok;
            return ok;
        }

        void Relax(Point a, Point b, float atA)
        {
            var c = atA + 1 + PerSubtile * Length(a, b) + (b == goal ? 0 : LandingCost(b) + (landingCost?.Invoke(b) ?? 0));
            if (cost.TryGetValue(b, out var known) && known <= c)
                return;
            cost[b] = c;
            parent[b] = a;
            open.Enqueue(b, c + Estimate(b));
        }
    }

    /// <summary>
    /// The path with its zigzags pulled straight: from each point, a straight line to the furthest point within
    /// <see cref="StraightenAhead"/> steps on that is clear to walk (every subtile on it walkable, no corner cut), drawn
    /// out a subtile a step. A grid search makes a diagonal then a straight run (or the other way about, at random among
    /// equal ways) where the character would walk straight at the target. The ends stay where they were.
    /// </summary>
    public IReadOnlyList<Point> Straighten(IReadOnlyList<Point> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.Count < 3)
            return path;
        // (What lies on it up to each point: a straight line is not drawn through a fire the path goes round.)
        var dear = new float[path.Count];
        for (var k = 1; k < path.Count; k++)
            dear[k] = dear[k - 1] + (_costs?[path[k]] ?? 0) + RoomCost(path[k], path[0], path[^1]);
        var result = new List<Point> { path[0] };
        var i = 0;
        while (i < path.Count - 1)
        {
            var j = i + 1;
            for (var k = Math.Min(path.Count - 1, i + StraightenAhead); k > i + 1; k--)
            {
                if (IsWalkClear(path[i], path[k]) && LineCost(path[i], path[k], path[0], path[^1]) <= dear[k] - dear[i] + 0.01f)
                {
                    j = k;
                    break;
                }
            }

            if (j == i + 1)
                result.Add(path[j]);
            else
                result.AddRange(Trace(path[i], [path[j]]).Skip(1));
            i = j;
        }

        return result;
    }

    // How far ahead (in steps) a straightened line may reach.
    private const int StraightenAhead = 60;

    /// <summary>True when every subtile of the straight line from <paramref name="from"/> to <paramref name="to"/> is walkable, no diagonal step cutting a corner.</summary>
    public bool IsWalkClear(Point from, Point to)
    {
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        var last = from;
        for (var n = 1; n <= steps; n++)
        {
            var p = new Point(from.X + (int)Math.Round((to.X - from.X) * n / (double)steps), from.Y + (int)Math.Round((to.Y - from.Y) * n / (double)steps));
            if (!IsWalkable(p))
                return false;
            if (p.X != last.X && p.Y != last.Y && (!IsWalkable(new Point(p.X, last.Y)) || !IsWalkable(new Point(last.X, p.Y))))
                return false;
            last = p;
        }

        return true;
    }

    // How many landings a teleport path search looks from before giving up.
    private const int MaxTeleportLandings = 4000;

    /// <summary>
    /// Every subtile on the straight lines from <paramref name="from"/> through <paramref name="landings"/> in turn: a
    /// teleport path drawn out as a walk would be (one point a subtile), for what reads a path ahead.
    /// </summary>
    public static IReadOnlyList<Point> Trace(Point from, IReadOnlyList<Point> landings)
    {
        ArgumentNullException.ThrowIfNull(landings);
        var points = new List<Point> { from };
        var last = from;
        foreach (var landing in landings)
        {
            var steps = Math.Max(Math.Abs(landing.X - last.X), Math.Abs(landing.Y - last.Y));
            for (var i = 1; i <= steps; i++)
                points.Add(new Point(last.X + (int)Math.Round((landing.X - last.X) * i / (double)steps), last.Y + (int)Math.Round((landing.Y - last.Y) * i / (double)steps)));
            last = landing;
        }

        return points;
    }

    private static float Heuristic(Point a, Point b)
    {
        int dx = Math.Abs(a.X - b.X), dy = Math.Abs(a.Y - b.Y);
        return Math.Max(dx, dy) + 0.41421356f * Math.Min(dx, dy);
    }

    private List<Point> Unwind(int[] parent, int start, int goal)
    {
        var path = new List<Point>();
        for (var i = goal; ; i = parent[i])
        {
            path.Add(new Point(Bounds.X + i % Bounds.Width, Bounds.Y + i / Bounds.Width));
            if (i == start)
                break;
        }

        path.Reverse();
        return path;
    }
}
