using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Where one that raises or makes others (<see cref="MonsterQueries.IsSummoner"/>) can be shot from: from where the character stands,
/// or from a landing a hop away, clear of its pack. It stands behind them, so the line from here is rarely free; a walk to
/// one leads through them.
/// </summary>
public sealed class RaiserReach
{
    private readonly MonsterQueries _monsters;
    private readonly HazardService _hazards;
    private readonly Func<MainPlayer, bool> _canHop;
    private readonly Func<Point, Point, bool> _castReaches;

    /// <summary>The landings a cast of theirs reaches.</summary>
    /// <param name="monsters">The enemies about.</param>
    /// <param name="hazards">The fire on the ground, landed in by none.</param>
    /// <param name="canHop">Whether the character can hop now (a blink, the mana for it).</param>
    /// <param name="castReaches">Whether a cast from the first spot lands on the second (the <c>TeleportPlanner</c>'s Reaches).</param>
    public RaiserReach(MonsterQueries monsters, HazardService hazards, Func<MainPlayer, bool> canHop, Func<Point, Point, bool> castReaches)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(hazards);
        ArgumentNullException.ThrowIfNull(canHop);
        ArgumentNullException.ThrowIfNull(castReaches);
        (_monsters, _hazards, _canHop, _castReaches) = (monsters, hazards, canHop, castReaches);
    }

    // How far a hop may be, how close to it the character lands at the nearest, and how far from every other at the least (from where
    // it will be by the end of their next two casts).
    private const int Hop = 24, Nearest = 9, Clear = 7;

    /// <summary>True when the character can shoot it: a free line from where the character stands, or a landing with one.</summary>
    public bool Reaches(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(raiser);
        // (Once per read of the game for each: the target's choice, SummonerPriority and ToTheRaiser asked it of the same
        // Oblivion Knights every tick, 50 to 190 ms each, "Slow tick: ... SummonerPriority 160 ms", run3593 23:37:01.)
        var generation = Generation?.Current;
        if (generation is { } now && _known.TryGetValue(raiser.Id, out var known) && known.Generation == now && known.At == player.Position)
            return known.Reaches;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var reach = ReachAt(player, raiser);
        var reachTook = watch.Elapsed.TotalMilliseconds;
        var reaches = Free(player.Position, raiser, Others(player, raiser, reach), grid, reach);
        var freeTook = watch.Elapsed.TotalMilliseconds - reachTook;
        reaches = reaches || Landing(player, raiser, grid, reach) is not null;
        if (watch.Elapsed.TotalMilliseconds > 20 && Log is { } log)
            log($"Slow: whether the character reaches {raiser.Class} took {watch.Elapsed.TotalMilliseconds:F0} ms: their reach {reachTook:F0} ms, the line {freeTook:F0} ms, a landing {watch.Elapsed.TotalMilliseconds - reachTook - freeTook:F0} ms.");
        if (generation is { } then)
        {
            if (_known.Count > 64)
                _known.Clear();
            _known[raiser.Id] = (then, player.Position, reaches);
        }

        return reaches;
    }

    private readonly Dictionary<UnitId, (long Generation, Point At, bool Reaches)> _known = [];

    /// <summary>Forgets the answers kept by unit id: a new game's units are new.</summary>
    public void ForgetGame() => _known.Clear();

    /// <summary>The game's read generation, by which an answer is kept until the game is read again (null: worked out each time).</summary>
    public GameStateGeneration? Generation { get; init; }

    /// <summary>Where a slow answer is told, with its parts (null: nowhere).</summary>
    public Action<string>? Log { get; init; }

    /// <summary>True when a bolt from where the character stands meets neither a wall nor another monster on its way to it.</summary>
    public bool ShotFrom(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        var reach = ReachAt(player, raiser);
        return Free(player.Position, raiser, Others(player, raiser, reach), grid, reach);
    }

    /// <summary>The landing within a hop with a free line to it that is the farthest from the others; null when there is none, or the character cannot hop.</summary>
    public Point? Landing(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(raiser);
        ArgumentNullException.ThrowIfNull(grid);
        return Landing(player, raiser, grid, ReachAt(player, raiser));
    }

    // (Their reach worked out once by the caller: CastReach weighs their skills against the target.)
    private Point? Landing(MainPlayer player, Monster raiser, MapGrid grid, int reach)
    {
        if (player.Position.DistanceTo(raiser.Position) > Hop + reach || !_canHop(player))
            return null;
        var others = Others(player, raiser, reach);
        var fire = _hazards.GroundFire();
        // Clear of where each will be by the end of their next two casts, not of where it stands: the Urdars round the
        // Hellforge closed 7 before their second shot, 97 % to 57 % of their life in 2 s (18 December 2026, run3509).
        // (Three with a curse on them that multiplies what they take: the hop, the shot and the hop away. Out of Lord De Seis's guards for Decrepify and a
        // second later back for a shot, 12 from them, five Doom Knights beside the character at its end and 529 of 611 life in one volley; run4043
        // 00:28:07, 25 December 2026.)
        var casts = CastsClear(player) * player.CastingFrames / 25.0;
        var comes = others.ToDictionary(o => o.Id, o => _monsters.Comes(o, casts));
        var range = reach - 2;
        // (A boss themselves is no safer to stand beside than their guards: 10 from Lord De Seis, 69 % to 6 % in two seconds, run4040 23:35:37,
        // 24 December 2026. The landing as far from them as from the others, when there is one.)
        var boss = raiser.Type is MonsterType.Unique or MonsterType.SuperUnique;
        var spots = from x in Enumerable.Range(-range / 2, range + 1)
                    from y in Enumerable.Range(-range / 2, range + 1)
                    let p = new Point(raiser.Position.X + 2 * x, raiser.Position.Y + 2 * y)
                    where p.DistanceTo(raiser.Position) is >= Nearest && p.DistanceTo(raiser.Position) <= range && p.DistanceTo(player.Position) is >= 6 and <= Hop
                          && grid.IsWalkable(p)
                    let off = others.Select(o => o.Position.DistanceTo(p) - comes[o.Id]).DefaultIfEmpty(Hop).Min()
                    where off >= Clear
                    orderby Math.Min(boss ? Math.Min(off, p.DistanceTo(raiser.Position)) : off, 14) descending, p.DistanceTo(player.Position)
                    select p;
        // The costly tests (whether a cast lands there, the fire, the line) asked in that order until one passes, not of
        // every spot before the sort: 190 ms of the target's choice among 3 in Hell's Jail (run3589 23:04:00, "those to
        // kill first and whether the character reaches them").
        return spots.Where(p => _castReaches(player.Position, p) && !HazardService.InFire(p, fire) && Free(p, raiser, others, grid, range + 2))
            .Select(p => (Point?)p).FirstOrDefault();
    }

    /// <summary>How many of their casts a landing for a shot is clear of the others for: two, three while a curse multiplies what the character takes.</summary>
    internal static int CastsClear(MainPlayer player) => player.States.Any(Survival.DefaultSurvivalPolicy.DangerousCurses.Contains) ? 3 : 2;

    /// <summary>How far the character casts at the raiser with the skill the character would use on it (<see cref="CastReach"/>); null: <see cref="RangedPositioning.CastRange"/>.</summary>
    public CastReach? Reach { get; init; }

    private int ReachAt(MainPlayer player, Monster raiser) => Reach?.For(player, raiser) ?? RangedPositioning.CastRange;

    private List<Monster> Others(MainPlayer player, Monster raiser, int reach) =>
        _monsters.Enemies(player.Position, Hop + reach + Clear).Where(m => m.Id != raiser.Id).ToList();

    private static bool Free(Point from, Monster raiser, List<Monster> others, MapGrid grid, int reach) =>
        from.DistanceTo(raiser.Position) <= reach && grid.IsLineClear(from, raiser.Position, RangedPositioning.MissileHalfWidth)
        && MonsterQueries.InTheWay(from, raiser, others) is null;
}
