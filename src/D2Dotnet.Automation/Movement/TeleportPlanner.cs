using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Movement;

// Stage 28 of the architecture's migration: the SampleBot's Bot.Teleport.cs's CanTeleportBy and NextTeleport, with the teleport
// path followed (_teleportPath, _teleportTarget, _teleportArea, _teleportFrom), the target with no way by teleport
// (_noTeleportPath) and the landings that did not move them (_badLandings), moved verbatim with their comments. The
// numbers are TeleportOptions' (were TeleportReach, TeleportAcross and NextTeleport's literals). Departures: the times
// come from the clock's TimeProvider (the system's in the bot, so the same); NextTeleport hands the walk the way ahead
// (what was Bot._walkPath) through an out parameter; the Timed block's Slow line is logged here in the same words; and the
// landing left out after a failed hop is RejectLanding (was Bot.Walk's two lines).

/// <summary>
/// The teleport path to a target (over walls, water and the void: the hops a cast reaches), followed landing by landing,
/// and remembered for its level until the target or level changes.
/// </summary>
public sealed partial class TeleportPlanner
{
    private readonly HeartbeatPlayer _player;
    private readonly IClientArea _window;
    private readonly IGameClock _clock;
    private readonly TeleportOptions _options;
    private readonly ILogger _logger;

    private IReadOnlyList<Point>? _teleportPath;

    // The furthest landing of that path the character has been at (-1: none yet).
    private int _reached = -1;
    private Point _teleportTarget, _teleportFrom;
    private AreaId _teleportArea;
    private (Point Target, AreaId Area, DateTime At)? _noTeleportPath;
    private readonly HashSet<(AreaId, Point)> _badLandings = [];

    /// <summary>A planner of teleport paths in the window <paramref name="window"/> (how wide the screen is).</summary>
    /// <param name="player">Them, read afresh at a safe point (was the ILegacyMovement seam's, stage 69 step 8).</param>
    /// <param name="window">The game window's client area: how far across a cast reaches, and where the bottom panel is.</param>
    /// <param name="clock">The times.</param>
    /// <param name="options">How far one Teleport reaches.</param>
    /// <param name="logger">The log lines.</param>
    public TeleportPlanner(HeartbeatPlayer player, IClientArea window, IGameClock clock, TeleportOptions options,
        ILogger<TeleportPlanner>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(options);
        (_player, _window, _clock, _options) = (player, window, clock, options);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>How far one Teleport reaches.</summary>
    public TeleportOptions Options => _options;

    /// <summary>
    /// Where the enemies known now stand (null: none weighed), read once for each look at the path: each landing on a teleport path costs more for every one near it,
    /// so the path goes round a pack where the way round is worth it, and it is worked out again when more come into sight
    /// ahead.
    /// </summary>
    // (The user, 17 December 2026: "The character seems to also teleport straight into a pack of monsters. The A* pathfinding for teleport
    // should heavily penalize monsters and monster packs." The Ruined Temple, 16:56:53: the path planned on arriving, its second
    // landing 0 known within 12; fourteen there when the character landed.)
    // (The user, the same day: "couldn't the monster penalty for the pathfinding be multiplied by the monster's speed, so we
    // take even further jumps away?" Each comes with how far it goes in one cast of theirs: a landing is weighed by where it can
    // be when the character lands there, Travincal's Zealots and Hierophants 10 nearer than they stood.)
    public Func<IReadOnlyList<(Point At, double Comes)>>? Enemies { get; init; }

    // What landing among them costs, in hops: a monster within Close a whole hop, one within Near some of one; a pack at most
    // MostForMonsters (a few hops round are worth more than a landing in a pack, which costs a fight or a flight).
    private const int Close = 6, Near = 12;
    private const float ForNear = 0.4f, MostForMonsters = 8;
    private float _monstersWeighed;
    private IReadOnlyList<(Point At, double Comes)> _known = [];

    // What landing there costs, the landing the hops-th on the way: each monster is as near as it can come in the casts until
    // then (three at most: one farther off has not seen them yet).
    private float MonsterCost(Point landing, int hops)
    {
        var cost = 0f;
        var casts = Math.Min(hops + 1, 3);
        foreach (var (m, comes) in _known)
            if (m.DistanceTo(landing) - comes * casts is var off && off <= Near)
                cost += off <= Close ? 1 : ForNear;
        return Math.Min(MostForMonsters, cost);
    }

    // (The search gives a landing alone: the hops to it are its distance from where the character stands over a hop's reach.)
    private float MonsterCost(Point landing) => MonsterCost(landing, (int)(_plannedFrom.DistanceTo(landing) / Math.Max(1, _options.Reach)));

    private Point _plannedFrom;

    private float MonsterCost(IEnumerable<Point> landings) => Enemies is null ? 0 : landings.SkipLast(1).Sum(p => MonsterCost(p));

    /// <summary>The teleport path followed now (each landing, not where the character stood), or null.</summary>
    public IReadOnlyList<Point>? Path => _teleportPath;

    /// <summary>The teleport path the character follows now (where the character stands first, then each landing), for the overlay.</summary>
    public IReadOnlyList<Point> Route { get; private set; } = [];

    /// <summary>When <see cref="Route"/> was set.</summary>
    public DateTime RouteAt { get; private set; }

    // Half the bottom panel's width (the orbs' statues and what is between them), in reference pixels.
    private const double PanelHalfWidth = 480;

    /// <summary>
    /// True when a cast reaches a spot <paramref name="dx"/>, <paramref name="dy"/> subtiles from them: within
    /// <see cref="TeleportOptions.Across"/> across the screen, no farther than a cast goes, and not over the bottom panel.
    /// </summary>
    /// <param name="dx">Subtiles east.</param>
    /// <param name="dy">Subtiles south.</param>
    /// <param name="halfWidth">Half the window's width, in reference pixels (720 high).</param>
    public bool CanTeleportBy(int dx, int dy, double halfWidth)
    {
        var across = Math.Abs(dx - dy);
        if (across > _options.Across)
            return false;
        // Nor farther than a cast goes, up the screen too, where nothing else bounds it: a planned hop from a few steps off its start is
        // still in reach (45 to 52 landed, 54 did not). (Knocked off a path of seven hops, the character cast at the last of them, 106
        // off, twice, the click off the screen: 1.7 s for nothing; run4008 14:58:48, 24 December 2026. 10 of 18 failed hops in five runs.)
        if (Math.Sqrt((double)dx * dx + (double)dy * dy) > _options.Reach + _options.AtLandingWithin)
            return false;
        // In reference pixels (720 high) from them: a subtile is 19.8 across and 9.9 down.
        var down = (dx + dy) * 9.9;
        var aside = across * 19.8;
        // (With the cursor over the bottom panel, from 82% of the window's height to its bottom, the character does not move: the
        // panel's band kept out, with a margin.)
        if (down is >= 205 and <= 385)
            return aside > halfWidth + 30;
        // (Nor on the mercenary's portrait or another button over the world: its click is the button's. At 03:28:57 of
        // run 2654 one opened the mercenary's panel, and the next five clicks, beside 18 monsters, went into that.)
        if (Steps.Panels.HdLayout.Default.IsOnWorldButton((dx - dy) * 19.8 * 3, down * 3, halfWidth * 3))
            return false;
        // (Below the window's bottom the panel is in the way as well, as far as it reaches to the sides. In 742 runs' logs,
        // aimed there within 480 pixels of the middle, 5 casts moved them and 360 did not; further aside 79 of 80 did. Run
        // 2631 tried 8 such landings one after the other in the Plains of Despair, 11 s among the Burning Souls, and died.)
        return down <= 385 || aside > Math.Min(PanelHalfWidth, halfWidth + 30);
    }

    // A cast a step off moves nobody, and one hardly farther gets nowhere: no landing of a path. (Nine in two hours went at the character's own feet, a first landing a step
    // off from which the next was in reach, 0.5 s each and that landing left out for good; run4200 to run4206, 27 December 2026.)
    private const int LeastHop = 5;

    private static bool Moves(int dx, int dy) => dx * dx + dy * dy >= LeastHop * LeastHop;

    // So too from a step to any side: the character lands a step off, and a hop planned on the panel's very edge was then out of the
    // cast's reach, and the whole path looked for again.
    private bool CanTeleportBySurely(int dx, int dy, double halfWidth) =>
        CanTeleportBy(dx, dy, halfWidth) && CanTeleportBy(dx - 1, dy, halfWidth) && CanTeleportBy(dx + 1, dy, halfWidth)
        && CanTeleportBy(dx, dy - 1, halfWidth) && CanTeleportBy(dx, dy + 1, halfWidth);

    /// <summary>
    /// True when a cast at <paramref name="to"/> from <paramref name="from"/> lands there in this window. (One off the screen
    /// or over the bottom panel is aimed closer, half as far: a hop of 24 away from Hephasto landed 13 off, in their reach.)
    /// </summary>
    /// <param name="from">Where the character stands.</param>
    /// <param name="to">The landing.</param>
    public bool Reaches(Point from, Point to)
    {
        var (_, _, width, height) = _window.ClientArea();
        return CanTeleportBy(to.X - from.X, to.Y - from.Y, 360.0 * width / Math.Max(1, height)) && WayOpen?.Invoke(from, to) != false;
    }

    /// <summary>Whether the blink the character has gets from a spot to another (<see cref="CastBlinkMobility.WayOpen"/>); null: over everything.</summary>
    public Func<Point, Point, bool>? WayOpen { get; init; }

    /// <summary>The paths repaired from where the character stood off them instead of searched again.</summary>
    public int Repairs { get; private set; }

    // The furthest landing of the path a hop from here surely reaches, nearer the target than the character is (null: none; never one
    // behind them, which would send them back and forth, nor the one they stand at with the next out of reach: a cast at their own feet).
    // (Nor one before the furthest the character has been at: on a winding way it can be nearer the target as the crow flies than the one ahead. 2 off the second landing of the Frozen
    // River's path, the third under the bottom panel from there, the character was sent back to the first and on again four times, 100 % to 56 % of their life under a gloam's
    // lightning; run4250 12:10:27-12:10:29, 27 December 2026.)
    private int? FurthestReached(Point at, IReadOnlyList<Point> plan, Point target)
    {
        var (_, _, width, height) = _window.ClientArea();
        var halfWidth = 360.0 * width / Math.Max(1, height);
        for (var i = plan.Count - 1; i >= Math.Max(0, _reached); i--)
            if (plan[i].DistanceTo(target) < at.DistanceTo(target) && at.DistanceTo(plan[i]) >= LeastHop && CanTeleportBySurely(plan[i].X - at.X, plan[i].Y - at.Y, halfWidth)
                && WayOpen?.Invoke(at, plan[i]) != false)
                return i;
        return null;
    }

    /// <summary>
    /// The next landing on the teleport path to <paramref name="target"/> (worked out again when the character is not at one of
    /// its landings, or the target or level changed); null when there is none or it is close enough to walk.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="target">Where the character is going.</param>
    /// <param name="walkSteps">The steps of the walking path the character is on (for the log line).</param>
    /// <param name="ahead">What lies ahead of them along the teleport path (monsters coming at them along it), when a landing was found; else null.</param>
    public Point? NextTeleport(MapGrid grid, Point target, int walkSteps, out IReadOnlyList<Point>? ahead)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ahead = null;
        var me = _player.Player();
        var at = me.Position;
        var next = -1;
        _known = Enemies?.Invoke() ?? [];
        _plannedFrom = at;
        if (_teleportPath is { } plan && _teleportTarget == target && _teleportArea == me.Area)
        {
            if (at.DistanceTo(_teleportFrom) <= _options.AtLandingWithin)
                next = 0;
            else
                for (var i = plan.Count - 1; i >= 0 && next < 0; i--)
                    if (at.DistanceTo(plan[i]) <= _options.AtLandingWithin)
                        (next, _reached) = (i + 1, Math.Max(_reached, i));
            // (Near where it was worked out, and at its first landing as well: on to the next. Run4208 02:28:56, 27 December 2026.)
            if (next >= 0 && next < plan.Count - 1 && at.DistanceTo(plan[next]) < LeastHop)
                next++;
            // (A few steps on from where the path was worked out, the next landing can lie under the bottom panel or on a
            // button: worked out again. Run 2658, 04:16:56: the character ran on two steps during the search, three clicks on the
            // panel, 1.9 s.)
            if (next >= 0 && next < plan.Count && !Reaches(at, plan[next]))
                next = -1;
            // Off the path (knocked aside, out of a fire, a step to a clear shot): repaired, not searched again, from the
            // furthest of its landings ahead that a hop from here surely reaches. (The user, 2026-12-17: "Perhaps existing
            // paths can be repaired with less compute"; run2950 searched to one spot up to 36 times.)
            if (next < 0 && FurthestReached(at, plan, target) is { } repaired)
            {
                next = repaired;
                Repairs++;
                Log(_logger, $"Teleport path to {target} repaired from {at}: on from its landing {repaired + 1} of {plan.Count}, no new search.");
            }

            // (A fire fell on a landing ahead since: worked out again, once for each that did.)
            if (next >= 0 && Burning(grid, plan.Skip(next)) is var burns)
                (next, _weighed) = (burns > _weighed + 1 ? -1 : next, Math.Min(_weighed, burns));
            // (Monsters came into sight at a landing ahead since: worked out again, as for a fire.)
            if (next >= 0 && MonsterCost(plan.Skip(next)) is var crowded)
                (next, _monstersWeighed) = (crowded > _monstersWeighed + 1 ? -1 : next, Math.Min(_monstersWeighed, crowded));
        }

        if (next < 0)
        {
            // (No way by teleport there: not looked for again for 10 s.)
            if (_noTeleportPath is { } none && none.Target == target && none.Area == me.Area && Now() - none.At < _options.NoPathMemory)
                return null;
            var (_, _, width, height) = _window.ClientArea();
            var halfWidth = 360.0 * width / Math.Max(1, height);
            var area = me.Area;
            IReadOnlyList<Point>? found;
            var watch = _clock.Time.GetTimestamp();
            // (Bot's Timed block: logged when it took over 100 ms, where the character idles.)
            found = grid.FindTeleportPath(at, target, _options.Reach, (dx, dy) => Moves(dx, dy) && CanTeleportBySurely(dx, dy, halfWidth), p => !_badLandings.Contains((area, p)),
                Enemies is null ? null : MonsterCost, canCross: WayOpen);
            var tookMs = _clock.Time.GetElapsedTime(watch).TotalMilliseconds;
            if (tookMs > 100)
                Log(_logger, $"Slow: finding the teleport path to {target} took {tookMs:F0} ms.");
            if (found is null)
            {
                _noTeleportPath = (target, area, Now());
                Log(_logger, $"No teleport path from {at} to {target} (looked for {(long)tookMs} ms): walking.");
                return null;
            }

            (_teleportPath, _teleportTarget, _teleportArea, _teleportFrom, _reached) = (found, target, area, at, -1);
            _weighed = Burning(grid, found);
            _monstersWeighed = MonsterCost(found);
            Log(_logger, $"Teleport path to {target}: {found.Count} hops ({string.Join(", ", found.Select(p => $"{p.X},{p.Y}"))}), "
                + $"{at.DistanceTo(target):F0} off as the crow flies, the walk {walkSteps} steps{(Enemies is null ? "" : $", {_monstersWeighed:0.#} hops' worth of monsters at its landings")}; found in {(long)tookMs} ms.");
            next = 0;
        }

        var landings = _teleportPath!;
        if (next >= landings.Count)
            return null;
        (Route, RouteAt) = ([at, .. landings.Skip(next)], Now());
        // What lies ahead is the teleport path now (monsters coming at them along it).
        ahead = MapGrid.Trace(at, landings.Skip(next).ToList());
        // The last hop a short one: walked.
        return next == landings.Count - 1 && at.DistanceTo(landings[next]) < _options.WalkLastHopUnder ? null : landings[next];
    }

    /// <summary>
    /// A landing short of <paramref name="target"/>, where one hop from <paramref name="at"/> reaches: from
    /// <paramref name="least"/> to <paramref name="most"/> off it, in sight of it, with the fewest of
    /// <paramref name="monsters"/> within 10, then the farthest from them; null when there is none.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="at">Where the character stands.</param>
    /// <param name="target">Where a monster the character comes for stands.</param>
    /// <param name="least">The nearest to it the character lands.</param>
    /// <param name="most">The farthest from it the character lands.</param>
    /// <param name="monsters">Where the monsters stand.</param>
    public Point? LandingShortOf(MapGrid grid, Point at, Point target, int least, int most, IReadOnlyList<Point> monsters)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        var (_, _, width, height) = _window.ClientArea();
        var halfWidth = 360.0 * width / Math.Max(1, height);
        var area = _player.Player().Area;
        return Enumerable.Range(-most / 2, most + 1).SelectMany(x => Enumerable.Range(-most / 2, most + 1).Select(y => new Point(target.X + 2 * x, target.Y + 2 * y)))
            .Where(p => p.DistanceTo(target) >= least && p.DistanceTo(target) <= most && p.DistanceTo(at) <= _options.Reach
                && CanTeleportBy(p.X - at.X, p.Y - at.Y, halfWidth) && !_badLandings.Contains((area, p)) && grid.IsWalkable(p) && grid.IsLineClear(p, target)
                && WayOpen?.Invoke(at, p) != false)
            .OrderBy(p => monsters.Count(m => m.DistanceTo(p) <= 10))
            .ThenBy(p => grid.Costs is { } costs ? (int)costs[p] : 0)
            .ThenByDescending(p => monsters.Count == 0 ? -p.DistanceTo(at) : monsters.Min(m => m.DistanceTo(p)))
            .Select(p => (Point?)p).FirstOrDefault();
    }

    /// <summary>
    /// The teleport path the character follows worked out again so that no landing is within <paramref name="clearance"/> of
    /// <paramref name="monsters"/> (those in sight); false, the path as it was, when there is none, it takes over
    /// <paramref name="atMostMore"/> hops more, or its next hop is the goal with one of them that near.
    /// </summary>
    /// <param name="grid">The level's grid.</param>
    /// <param name="target">Where the character is going.</param>
    /// <param name="monsters">Where the monsters stand.</param>
    /// <param name="clearance">How far from each a landing has to be.</param>
    /// <param name="atMostMore">How many hops longer the way round may be.</param>
    public bool RouteRound(MapGrid grid, Point target, IReadOnlyList<Point> monsters, int clearance = 12, int atMostMore = 4)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        var me = _player.Player();
        if (_teleportPath is not { } plan || _teleportTarget != target || _teleportArea != me.Area)
            return false;
        var at = me.Position;
        var left = plan.Count - 1 - Enumerable.Range(0, plan.Count).Where(i => at.DistanceTo(plan[i]) <= _options.AtLandingWithin).DefaultIfEmpty(-1).Max();
        var (_, _, width, height) = _window.ClientArea();
        var halfWidth = 360.0 * width / Math.Max(1, height);
        var watch = _clock.Time.GetTimestamp();
        var found = grid.FindTeleportPath(at, target, _options.Reach, (dx, dy) => Moves(dx, dy) && CanTeleportBy(dx, dy, halfWidth),
            p => !_badLandings.Contains((me.Area, p)) && monsters.All(m => p.DistanceTo(m) > clearance), null, canCross: WayOpen);
        // (The next landing the same is no way round: eight times over in half a second before twelve in Upper Kurast, run 2717.)
        if (found is not { Count: > 0 } || found.Count > left + atMostMore || left > 0 && found[0] == plan[^left])
            return false;
        // (Nor is one whose next hop is the goal among them, which the search does not ask about: "deadly, round the 7 in sight: 1 hop instead
        // of 8", onto the way into Lower Kurast beside Stormtree, 100 % of their life to 20 % in 2 s; run4206 02:15:42, 27 December 2026.)
        if (monsters.Any(m => m.DistanceTo(found[0]) <= clearance))
            return false;
        Log(_logger, $"Round the {monsters.Count} monsters in sight: {found.Count} hops instead of {left}, the next at {found[0]}; found in {(long)_clock.Time.GetElapsedTime(watch).TotalMilliseconds} ms.");
        (_teleportPath, _teleportFrom, _reached) = (found, at, -1);
        // (And with the monsters at its own landings: held against the old path's, the way round was taken for one monsters had come to since, and searched anew, eight times
        // over in a second beside three Abyss Knights; run4246 11:01:02, 27 December 2026.)
        (_known, _plannedFrom) = (Enemies?.Invoke() ?? [], at);
        (_weighed, _monstersWeighed) = (Burning(grid, found), MonsterCost(found));
        return true;
    }

    /// <summary>
    /// A hop to <paramref name="landing"/> that did not move them: that landing is left out of the teleport path in
    /// <paramref name="area"/> (never looked at again, as before), and the path is worked out again.
    /// </summary>
    public void RejectLanding(AreaId area, Point landing)
    {
        _badLandings.Add((area, landing));
        _teleportPath = null;
    }

    // What lies on the landings, the last one left out: the character lands there whatever lies on it.
    private static float Burning(MapGrid grid, IEnumerable<Point> landings) => grid.Costs?.Sum(landings.SkipLast(1)) ?? 0;

    private float _weighed;

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
