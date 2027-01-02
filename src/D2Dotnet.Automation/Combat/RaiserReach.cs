using D2Dotnet.Automation.World;
using D2Dotnet.Data;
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
    // Farther off than FarOff is no better.
    private const int Hop = 24, Nearest = 9, Clear = 7, FarOff = 14;

    /// <summary>True when the character can shoot it: a free line from where the character stands, or a landing with one.</summary>
    public bool Reaches(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(raiser);
        // (Once per read of the game for each: the target's choice, SummonerPriority and ToTheRaiser asked it of the same
        // Oblivion Knights every tick, 50 to 190 ms each, "Slow tick: ... SummonerPriority 160 ms", run3593 23:37:01.)
        var generation = Generation?.Current;
        // (And kept for a few frames while neither has moved: a landing that is not there is looked for among all of them, 25 ms for each of the Council's
        // members at every look; run4223 05:46:47-05:46:52, 27 December 2026.)
        // (Nor a step or two of either: Baal's second wave walking out, 20 to 41 ms for each of its mummies at every look; run4297 02:16:50-02:16:52, 28 December 2026.)
        if (generation is { } now && _known.TryGetValue(raiser.Id, out var known)
            && (known.Generation == now && known.At == player.Position
                || known.At.DistanceTo(player.Position) <= Same && known.Raiser.DistanceTo(raiser.Position) <= Same && Time is { } time && time.GetElapsedTime(known.When) < Kept))
            return known.Reaches;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // (What costs next to nothing first. Each look at the skill they would use on it takes 4 to 20 ms, and it was asked for one on foot too, behind a wall, and a second time for a hop
        // the character does not have: 20 to 26 ms for each of a pack of Hell Witches, 170 to 190 ms a look, 80 % to 42 % of the life meanwhile and out of the game;
        // run4720 21:23:58-21:24:02, 2 January 2027.)
        var hops = CanHop(player);
        var hopTook = watch.Elapsed.TotalMilliseconds;
        var (reaches, reachTook, freeTook) = (false, 0.0, 0.0);
        if (hops || grid.IsLineClear(player.Position, raiser.Position, RangedPositioning.MissileHalfWidth))
        {
            var reach = ReachAt(player, raiser);
            reachTook = watch.Elapsed.TotalMilliseconds - hopTook;
            reaches = Free(player.Position, raiser, Others(player, raiser, reach), grid, reach);
            freeTook = watch.Elapsed.TotalMilliseconds - hopTook - reachTook;
            reaches = reaches || Landing(player, raiser, grid, reach, any: true) is not null;
        }

        reaches = reaches || WalksTo(player, raiser, grid);
        if (watch.Elapsed.TotalMilliseconds > 20 && Log is { } log)
            log($"Slow: whether the character reaches {raiser.Class} took {watch.Elapsed.TotalMilliseconds:F0} ms: whether they can hop {hopTook:F0} ms, their reach {reachTook:F0} ms, the line {freeTook:F0} ms, a landing or the walk {watch.Elapsed.TotalMilliseconds - hopTook - reachTook - freeTook:F0} ms.");
        if (generation is { } then)
        {
            if (_known.Count > 64)
                _known.Clear();
            _known[raiser.Id] = (then, player.Position, raiser.Position, Time?.GetTimestamp() ?? 0, reaches);
        }

        return reaches;
    }

    // Whether the character can hop, asked once for each read of the game: the same for every monster.
    private bool CanHop(MainPlayer player)
    {
        if (Generation?.Current is not { } now)
            return _canHop(player);
        if (_hops is not { } known || known.Generation != now)
            _hops = known = (now, _canHop(player));
        return known.Can;
    }

    private (long Generation, bool Can)? _hops;

    // On foot to one that raises the others: no farther off than this, above this much life (percent), no more than this much of it lost in the last seconds, and with none
    // of the others within so many steps of the way.
    private const int WalkAtMost = 24, WalksAbove = 60, LittleLost = 10, OffTheWay = 2;
    private static readonly TimeSpan LostLately = TimeSpan.FromSeconds(3);

    /// <summary>What the character's life did lately: by it one without a hop goes on foot to one that raises the others (null: never).</summary>
    public Survival.VitalsHistory? Vitals { get; init; }

    /// <summary>
    /// Whether one who has no hop goes on foot to <paramref name="raiser"/>, though others stand about it: what the character killed was raised and had to be killed again
    /// (<see cref="MonsterSightings.RaisedLately"/>), a short way leads there past none of the others, none of them blows up, and the character is well.
    /// </summary>
    /// <param name="player">The character.</param>
    /// <param name="raiser">The one that raises the others.</param>
    /// <param name="grid">The ground here.</param>
    // (Three Preserved Dead killed nine times over in Hell's Sewers, 90 s and the better part of a belt, two champion Horadrim Ancients raising them all the while from behind them, neither
    // shot at once until then; a hop was the only way to a raiser. run4347 13:26:54-13:28:25, 28 December 2026.)
    public bool WalksTo(MainPlayer player, Monster raiser, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(raiser);
        ArgumentNullException.ThrowIfNull(grid);
        if (Time is not { } time || Vitals is not { } vitals || player.LifePercent is not { } life || life <= WalksAbove
            || _monsters.Sightings?.RaisedLately(time.GetUtcNow().UtcDateTime) != true || !(_monsters.MakerRank(raiser) > 0 || _monsters.IsSummoner(raiser))
            || player.Position.DistanceTo(raiser.Position) > WalkAtMost || CanHop(player)
            || vitals.HighestWithin(time.GetUtcNow().UtcDateTime, LostLately, life) - life > LittleLost
            || grid.FindPath(player.Position, raiser.Position) is not { Count: > 1 and <= WalkAtMost + Clear } way)
            return false;
        // (The way to close by it, also for one who casts from farther off: those between the two would take the shot.)
        var near = Math.Min(ReachAt(player, raiser), Clear);
        var walked = way.TakeWhile(p => p.DistanceTo(raiser.Position) > near).ToList();
        return Others(player, raiser, 0).All(o => !_monsters.ExplodesOnDeath(o)
            && (o.Position.DistanceTo(player.Position) <= OffTheWay || walked.All(p => p.DistanceTo(o.Position) > OffTheWay)));
    }

    private readonly Dictionary<UnitId, (long Generation, Point At, Point Raiser, long When, bool Reaches)> _known = [];

    // How long an answer holds while neither has moved: about a cast.
    private static readonly TimeSpan Kept = TimeSpan.FromMilliseconds(400);

    // Moved no farther than this it is still where it was, for such an answer.
    private const int Same = 3;

    /// <summary>The time an answer is kept by while neither the character nor the one asked about has moved (null: only until the game is read again).</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>Forgets the answers kept by unit id: a new game's units are new.</summary>
    public void ForgetGame() => _known.Clear();

    /// <summary>The game's read generation, by which an answer is kept until the game is read again (null: worked out each time).</summary>
    public GameStateGeneration? Generation { get; init; }

    /// <summary>Whether a monster in the level shoots from afar (<see cref="Shooters.Shoots"/>): no landing in the line of a pack of those (null: not asked).</summary>
    public Func<Monster, AreaId, bool>? Shoots { get; init; }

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
    // (Whether there is one at all takes the first that will do, not the best of them all: 20 to 48 ms for each of the eleven of Hell's High Council, who heal one
    // another and so go first, up to 0.7 s of looking for a fight among their hydras; run4221 05:22:01-05:22:20, 27 December 2026.)
    private Point? Landing(MainPlayer player, Monster raiser, MapGrid grid, int reach, bool any = false)
    {
        if (!CanHop(player))
            return null;
        // (From across what cannot be walked, as far as the shot flies: Lord De Seis on their platform, eighteen steps of lava before it, every spot within range of them on the
        // lava or among their guards, and the character was put down beside them, 81 % to 3 % in 2 s, where the near edge is 21 off; run4066 06:19:46, 25 December 2026.)
        var far = Math.Max(reach, (int)Math.Min(Reach?.Flight(player, raiser) ?? 0, Across));
        if (player.Position.DistanceTo(raiser.Position) > Hop + far)
            return null;
        var stoppedBy = Reach?.StoppedBy(player, raiser) ?? CollisionMap.MissileFlight;
        var others = Others(player, raiser, reach);
        var fire = _hazards.GroundFire();
        // Clear of where each will be by the end of their next two casts, not of where it stands: the Urdars round the
        // Hellforge closed 7 before their second shot, 97 % to 57 % of their life in 2 s (18 December 2026, run3509).
        // (Three with a curse on them that multiplies what they take: the hop, the shot and the hop away. Out of Lord De Seis's guards for Decrepify and a
        // second later back for a shot, 12 from them, five Doom Knights beside the character at its end and 529 of 611 life in one volley; run4043
        // 00:28:07, 25 December 2026.)
        var casts = CastsClear(player) * player.CastingFrames / 25.0;
        var comes = others.ToDictionary(o => o.Id, o => _monsters.Comes(o, casts));
        var (range, most) = (reach - 2, far - 2);
        // (A boss themselves is no safer to stand beside than their guards: 10 from Lord De Seis, 69 % to 6 % in two seconds, run4040 23:35:37,
        // 24 December 2026. The landing as far from them as from the others, when there is one.)
        var boss = raiser.Type is MonsterType.Unique or MonsterType.SuperUnique;
        // (And outside what the character moves away from a boss for (BossKite), when there is such a landing: 14 from Nihlathak for a shot, moved away from them
        // to 21, back to 13 and away again, 4.6 s without an attack; run4169 13:14:39-13:14:43, 26 December 2026. Aimed at 15.2, landed at 13.9.)
        var fled = boss ? BossKite.FledWithin(_monsters.Comes(raiser, 2 * player.CastingFrames / 25.0), reach) + LandsOff : 0;
        // How far off the nearest other will be, no farther than FarOff; less than Clear as soon as one is that near. (A gap is looked for only where it decides:
        // looked for between every spot and every other it was 15 to 30 ms for each of a room's Sand Maggots and eggs, 130 to 230 ms a look for a fight in the
        // Maggot Lair; run4203 01:14:19-01:14:27, 27 December 2026.)
        double Off(Point p)
        {
            double nearest = FarOff;
            foreach (var other in others)
            {
                var now = other.Position.DistanceTo(p);
                var then = now - comes[other.Id];
                if (then < nearest)
                    nearest = Math.Min(nearest, now >= Clear && GapBetween(grid, other.Position, p) ? now : then);
                if (nearest < Clear)
                    break;
            }

            return nearest;
        }

        var spots = from x in Enumerable.Range(-most / 2, most + 1)
                    from y in Enumerable.Range(-most / 2, most + 1)
                    let p = new Point(raiser.Position.X + 2 * x, raiser.Position.Y + 2 * y)
                    where p.DistanceTo(raiser.Position) is >= Nearest && p.DistanceTo(raiser.Position) <= most && p.DistanceTo(player.Position) is >= 6 and <= Hop
                          && grid.IsWalkable(p)
                          // (The plain line first, a part of the last test: behind a wall most spots have none, and weighing all of them against every other
                          // monster was 25 ms for each of the High Council, 1.1 to 2.5 s of looking for a fight among their hydras; run4215 03:43:21-24 and
                          // 03:45:13-15, 27 December 2026.)
                          && grid.IsLineClear(p, raiser.Position)
                          && (p.DistanceTo(raiser.Position) <= range || GapBetween(grid, raiser.Position, p))
                    // (One with such a gap before it comes no nearer in that time.)
                    let off = Off(p)
                    where off >= Clear
                    select (At: p, Off: off);
        var inTurn = any ? spots.Select(s => s.At)
            : spots.OrderBy(s => s.At.DistanceTo(raiser.Position) <= fled).ThenByDescending(s => Math.Min(boss ? Math.Min(s.Off, s.At.DistanceTo(raiser.Position)) : s.Off, FarOff))
                .ThenBy(s => s.At.DistanceTo(player.Position)).Select(s => s.At);
        // Not into the line of a pack that shoots, where fewer of them see the character now: one shot at their leader for a volley of all of theirs. (Before
        // five Bone Mages with their unique, 78 % to 36 % of the life in one volley and out of the game, run4198 00:23:30-32, 27 December 2026; before
        // five Bone Archers, 92 % of a life in 10 s, run4194 23:35:03-13, 26 December. From before a dozen Bone Archers to another spot before them, for their
        // leader: 81 % to 4 % in two seconds, run4204 01:38:28-31.)
        var shooters = Shoots is { } shoots ? others.Append(raiser).Where(m => shoots(m, player.Area)).ToList() : [];
        int Seen(Point at) => shooters.Count(m => m.Position.DistanceTo(at) <= MonsterStrength.ShotReach && grid.IsLineClear(m.Position, at));
        var exposed = shooters.Count >= Shooters.Many ? Math.Max(Shooters.Many - 1, Seen(player.Position) - 1) : int.MaxValue;
        // Nor into a throng, more of them about than where the character stands now. (From the doorway of Baal's throne room to the middle of it, among 26, for a shot
        // at an Oblivion Knight; run4290 01:07:57, 28 December 2026. A boss's guards are led off it first: LeadOff.)
        List<Point> stand = boss ? [] : [.. others.Select(o => o.Position)];
        var crowd = Math.Max(OutOfThePack.Many - 1, OutOfThePack.Throng(stand, player.Position) + 2);
        // The costly tests (whether a cast lands there, the fire, the line) asked in that order until one passes, not of
        // every spot before the sort: 190 ms of the target's choice among 3 in Hell's Jail (run3589 23:04:00, "those to
        // kill first and whether the character reaches them").
        return inTurn.Where(p => _castReaches(player.Position, p) && !HazardService.InFire(p, fire) && Free(p, raiser, others, grid, far)
                && (p.DistanceTo(raiser.Position) <= range || grid.IsLineClear(p, raiser.Position, stoppedBy))
                && (exposed == int.MaxValue || Seen(p) <= exposed) && OutOfThePack.Throng(stand, p) <= crowd)
            .Select(p => (Point?)p).FirstOrDefault();
    }

    /// <summary>How far beside its aim a blink comes down (650 of Blade Warp: 1.4 in the middle); less than the room <see cref="BossKite"/> leaves to shoot from.</summary>
    internal const int LandsOff = 2;

    // The farthest across a gap the character shoots from: an aim that far is still told from its neighbours. And how wide a gap keeps a monster off for a few casts.
    private const int Across = 26, Gap = 8;

    /// <summary>Whether so much ground in one piece that nobody walks on (lava, water; nothing tall) lies straight between the two that one is not soon at the other.</summary>
    internal static bool GapBetween(MapGrid grid, Point from, Point to)
    {
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        for (var (i, run) = (1, 0); i < steps; i++)
        {
            run = grid.IsWalkable(new Point(from.X + (to.X - from.X) * i / steps, from.Y + (to.Y - from.Y) * i / steps)) ? 0 : run + 1;
            if (run >= Gap)
                return grid.IsLineClear(from, to);
        }

        return false;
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
