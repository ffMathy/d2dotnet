using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Where one that raises or makes others (<see cref="MonsterQueries.IsSummoner"/>) can be shot from: from where she stands,
/// or from a landing a hop away, clear of its pack. It stands behind them, so the line from here is rarely free; a walk to
/// one leads through them.
/// </summary>
public sealed class RaiserReach
{
    private readonly MonsterQueries _monsters;
    private readonly HazardService _hazards;
    private readonly Func<MainPlayer, bool> _canHop;
    private readonly Func<Point, Point, bool> _castReaches;

    /// <summary>The landings a cast of hers reaches.</summary>
    /// <param name="monsters">The enemies about.</param>
    /// <param name="hazards">The fire on the ground, landed in by none.</param>
    /// <param name="canHop">Whether she can hop now (a blink, the mana for it).</param>
    /// <param name="castReaches">Whether a cast from the first spot lands on the second (the <c>TeleportPlanner</c>'s Reaches).</param>
    public RaiserReach(MonsterQueries monsters, HazardService hazards, Func<MainPlayer, bool> canHop, Func<Point, Point, bool> castReaches)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(canHop);
        ArgumentNullException.ThrowIfNull(castReaches);
        (_monsters, _hazards, _canHop, _castReaches) = (monsters, hazards, canHop, castReaches);
    }

    // How far a hop may be, how close to it she lands at the nearest, and how far from every other at the least (from where
    // it will be by the end of her next two casts).
    private const int Hop = 24, Nearest = 9, Clear = 7;

    /// <summary>True when she can shoot it: a free line from where she stands, or a landing with one.</summary>
    public bool Reaches(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Free(player.Position, raiser, Others(player, raiser), grid, ReachAt(player, raiser)) || Landing(player, raiser, grid) is not null;
    }

    /// <summary>True when a bolt from where she stands meets neither a wall nor another monster on its way to it.</summary>
    public bool ShotFrom(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        return Free(player.Position, raiser, Others(player, raiser), grid, ReachAt(player, raiser));
    }

    /// <summary>The landing within a hop with a free line to it that is the farthest from the others; null when there is none, or she cannot hop.</summary>
    public Point? Landing(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(raiser);
        ArgumentNullException.ThrowIfNull(grid);
        if (player.Position.DistanceTo(raiser.Position) > Hop + ReachAt(player, raiser) || !_canHop(player))
            return null;
        var others = Others(player, raiser);
        var fire = _hazards.GroundFire();
        // Clear of where each will be by the end of her next two casts, not of where it stands: the Urdars round the
        // Hellforge closed 7 before her second shot, 97 % to 57 % of her life in 2 s (18 December 2026, run3509).
        var casts = 2 * player.CastingFrames / 25.0;
        var comes = others.ToDictionary(o => o.Id, o => _monsters.Comes(o, casts));
        var range = ReachAt(player, raiser) - 2;
        var spots = from x in Enumerable.Range(-range / 2, range + 1)
                    from y in Enumerable.Range(-range / 2, range + 1)
                    let p = new Point(raiser.Position.X + 2 * x, raiser.Position.Y + 2 * y)
                    where p.DistanceTo(raiser.Position) is >= Nearest && p.DistanceTo(raiser.Position) <= range && p.DistanceTo(player.Position) is >= 6 and <= Hop
                          && grid.IsWalkable(p)
                    let off = others.Select(o => o.Position.DistanceTo(p) - comes[o.Id]).DefaultIfEmpty(Hop).Min()
                    where off >= Clear
                    orderby Math.Min(off, 14) descending, p.DistanceTo(player.Position)
                    select p;
        // The costly tests (whether a cast lands there, the fire, the line) asked in that order until one passes, not of
        // every spot before the sort: 190 ms of the target's choice among 3 in Hell's Jail (run3589 23:04:00, "those to
        // kill first and whether she reaches them").
        return spots.Where(p => _castReaches(player.Position, p) && !HazardService.InFire(p, fire) && Free(p, raiser, others, grid, range + 2))
            .Select(p => (Point?)p).FirstOrDefault();
    }

    /// <summary>How far she casts at the raiser with the skill she would use on it (<see cref="CastReach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    private int ReachAt(MainPlayer player, Monster raiser) => Reach?.For(player, raiser) ?? RangedPositioning.CastRange;

    private List<Monster> Others(MainPlayer player, Monster raiser) =>
        _monsters.Enemies(player.Position, Hop + ReachAt(player, raiser) + Clear).Where(m => m.Id != raiser.Id).ToList();

    private static bool Free(Point from, Monster raiser, List<Monster> others, MapGrid grid, int reach) =>
        from.DistanceTo(raiser.Position) <= reach && grid.IsLineClear(from, raiser.Position, RangedPositioning.MissileHalfWidth)
        && MonsterQueries.InTheWay(from, raiser, others) is null;
}
