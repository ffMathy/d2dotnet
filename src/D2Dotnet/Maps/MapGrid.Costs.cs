namespace D2Dotnet.Maps;

public sealed partial class MapGrid
{
    // What the ground costs in this view's searches; null in the grid itself.
    private readonly GroundCosts? _costs;

    // (The same map: what is laid over it, opened or blocked through one is so in all.)
    private MapGrid(MapGrid of, GroundCosts? costs)
    {
        (_levels, Bounds, _walkable, _live, _blocked, _opened, _standing) = (of._levels, of.Bounds, of._walkable, of._live, of._blocked, of._opened, of._standing);
        _costs = costs;
    }

    /// <summary>What the ground costs in this grid's searches besides the steps; null when nothing does.</summary>
    public GroundCosts? Costs => _costs;

    /// <summary>
    /// This grid with its paths weighed by <paramref name="costs"/> (a fire, a poison cloud): every search goes round them
    /// where the way round is worth it and through them where it is not. The map is the same one, not copied.
    /// </summary>
    /// <param name="costs">What the ground costs now; null for none.</param>
    public MapGrid With(GroundCosts? costs) => ReferenceEquals(costs, _costs) ? this : new MapGrid(this, costs);

    // The most hops a landing on dear ground is worth avoiding by: so many more are as long as a fight's cast or two.
    private const float MostHopsRound = 4;

    // What landing there costs, in hops. The character stands at a landing about as long as a hop takes: three steps' time, both, so the
    // steps a step there is worth are the hops a landing is.
    private float LandingCost(Point landing) => _costs is null ? 0 : Math.Min(MostHopsRound, _costs[landing]);

    // What the straight line costs besides its steps, the first subtile left out.
    private float LineCost(Point from, Point to)
    {
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        var sum = 0f;
        for (var n = 1; n <= steps; n++)
        {
            var p = new Point(from.X + (int)Math.Round((to.X - from.X) * n / (double)steps), from.Y + (int)Math.Round((to.Y - from.Y) * n / (double)steps));
            sum += (_costs?[p] ?? 0) + BesideObject(p);
        }

        return sum;
    }

    // What a step right beside an object costs besides the step: a character takes up the four subtiles beside them too (HasRoomToStand),
    // so the game does not let them stand there, and they press on for nothing. A few steps' way round is cheaper; never a wall, as the way to
    // a chest ends there. (39 stalls, some 3 s a visit, by the fire bowl on the way to Jamella: the path ran one subtile past it; run4000
    // to run4069, 25 December 2026.)
    private const float NoRoom = 4;

    private float BesideObject(Point p) =>
        IsObject(p with { X = p.X - 1 }) || IsObject(p with { X = p.X + 1 }) || IsObject(p with { Y = p.Y - 1 }) || IsObject(p with { Y = p.Y + 1 }) ? NoRoom : 0;

    private bool IsObject(Point p) => _standing.Contains(p) || Inside(p) && _live[IndexOf(p)] is var live && live != NotLive && (live & CollisionMap.Object) != 0;
}
