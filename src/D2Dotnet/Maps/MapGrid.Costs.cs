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

    // What the straight line costs besides its steps, the first subtile left out, on a way from start to goal.
    private float LineCost(Point from, Point to, Point start, Point goal)
    {
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        var sum = 0f;
        for (var n = 1; n <= steps; n++)
        {
            var p = new Point(from.X + (int)Math.Round((to.X - from.X) * n / (double)steps), from.Y + (int)Math.Round((to.Y - from.Y) * n / (double)steps));
            sum += (_costs?[p] ?? 0) + RoomCost(p, start, goal);
        }

        return sum;
    }

    // What a step right beside an object costs besides the step: a character takes up the four subtiles beside them too (HasRoomToStand),
    // so the game does not let them stand there, and they press on for nothing. A few steps' way round is cheaper. (39 stalls, some 3 s a
    // visit, by the fire bowl on the way to Jamella: the path ran one subtile past it; run4000 to run4069, 25 December 2026.)
    private const float BesideObject = 4;

    // The same beside a wall, which nothing moves or breaks: a gap two subtiles wide lets nobody through, however short a way it makes, so a
    // long way round is cheaper. (The way to the Arreat Plateau's waypoint led along a rampart through such a gap, 13 long; the character
    // walked at it for five minutes, went back for the monsters and came again, until the bot stopped, run4184 18:27:29-18:32:25,
    // 26 December 2026.)
    private const float BesideWall = 20;

    // How near either end of a way the walls beside it cost nothing: a chest, a door and what lies on the ground are often right against one.
    private const int AtTheEnds = 3;

    private static bool IsBeside(Point p, Point end) => Math.Max(Math.Abs(p.X - end.X), Math.Abs(p.Y - end.Y)) <= AtTheEnds;

    private float RoomCost(Point p, Point start, Point goal) => IsBeside(p, start) || IsBeside(p, goal) ? 0 : Math.Max(
        Math.Max(CostBeside(p with { X = p.X - 1 }), CostBeside(p with { X = p.X + 1 })),
        Math.Max(CostBeside(p with { Y = p.Y - 1 }), CostBeside(p with { Y = p.Y + 1 })));

    // (What was blocked on a walk is a guess at what stood in the way, and beyond the levels' edge nothing is known: neither is a wall.)
    private float CostBeside(Point p) =>
        !Inside(p) || IsWalkable(IndexOf(p), p) ? 0
        : IsObject(p) ? BesideObject
        : _blocked.Contains(p) || LevelAt(p) is null ? 0
        : BesideWall;

    private bool IsObject(Point p) => _standing.Contains(p) || Inside(p) && _live[IndexOf(p)] is var live && live != NotLive && (live & CollisionMap.Object) != 0;
}
