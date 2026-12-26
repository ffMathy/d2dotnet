namespace D2Dotnet.Maps;

public sealed partial class MapGrid
{
    // How often a subtile of the grid changed: what was worked out of its ground before holds no more.
    private int _changes;

    // The ground round the spot last asked from: the steps to each subtile of a square round it.
    private Ground? _ground;

    /// <summary>
    /// True when a walk of at most <paramref name="maxLength"/> from <paramref name="from"/> (moved to the nearest walkable subtile) ends within
    /// <paramref name="within"/> of <paramref name="to"/>: whether <see cref="FindPathTo"/> finds a way there, without the way. The ground round
    /// <paramref name="from"/> is searched once and kept until the grid changes or another spot is asked from, so asking it of every monster in sight costs one search.
    /// </summary>
    /// <param name="from">Where the walk starts.</param>
    /// <param name="to">Where it is to end.</param>
    /// <param name="within">How near to it is near enough, in subtiles.</param>
    /// <param name="maxLength">How far (in steps, a diagonal counting about 1.4) the walk may be.</param>
    // (Asked with FindPathTo of each monster by a landing, two searches of the whole level's size for each out of reach: 157 to 410 ms at each look for a
    // fight, four in a row, in Hell's Jail; run4200 00:44:31-00:44:40, 27 December 2026.)
    public bool Reaches(Point from, Point to, double within, float maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(within);
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        if (!float.IsFinite(maxLength))
            throw new ArgumentOutOfRangeException(nameof(maxLength), "A walk needs an end.");
        if (NearestWalkable(from) is not { } start)
            return false;
        if (_ground is not { } ground || ground.Start != start || ground.MaxLength != maxLength || ground.Changes != _changes)
            _ground = ground = GroundRound(start, maxLength);
        var off = (int)Math.Ceiling(within);
        for (var y = Math.Max(to.Y - off, start.Y - ground.Radius); y <= Math.Min(to.Y + off, start.Y + ground.Radius); y++)
            for (var x = Math.Max(to.X - off, start.X - ground.Radius); x <= Math.Min(to.X + off, start.X + ground.Radius); x++)
                if (new Point(x, y) is var p && !float.IsPositiveInfinity(ground.Steps[ground.IndexOf(p)]) && p.DistanceTo(to) <= within)
                    return true;
        return false;
    }

    private Ground GroundRound(Point start, float maxLength)
    {
        var radius = (int)Math.Ceiling(maxLength);
        var ground = new Ground(start, maxLength, radius, _changes, new float[(2 * radius + 1) * (2 * radius + 1)]);
        Array.Fill(ground.Steps, float.PositiveInfinity);
        var open = new PriorityQueue<Point, float>();
        ground.Steps[ground.IndexOf(start)] = 0;
        open.Enqueue(start, 0);
        while (open.TryDequeue(out var current, out var walked))
        {
            if (walked > ground.Steps[ground.IndexOf(current)])
                continue;
            foreach (var (dx, dy, step) in Steps)
            {
                var next = new Point(current.X + dx, current.Y + dy);
                // (No step is shorter than one, so what lies outside the square is over the length too.)
                if (walked + step > maxLength || !IsWalkable(next)
                    || dx != 0 && dy != 0 && (!IsWalkable(new Point(current.X + dx, current.Y)) || !IsWalkable(new Point(current.X, current.Y + dy))))
                    continue;
                var i = ground.IndexOf(next);
                if (walked + step >= ground.Steps[i])
                    continue;
                ground.Steps[i] = walked + step;
                open.Enqueue(next, walked + step);
            }
        }

        return ground;
    }

    private sealed record Ground(Point Start, float MaxLength, int Radius, int Changes, float[] Steps)
    {
        public int IndexOf(Point p) => (p.Y - Start.Y + Radius) * (2 * Radius + 1) + (p.X - Start.X + Radius);
    }
}
