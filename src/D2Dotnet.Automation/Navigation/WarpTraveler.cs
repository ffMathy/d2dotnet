using System.Runtime.ExceptionServices;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of docs/architecture.md: the SampleBot's Bot.EnterWarp and TakeWarp (Bot.Travel.cs; Bot.cs:933-1097 before
// the split), with the ways in that would not take her (_failedWarps), moved verbatim with their comments. What is in
// the way of a warp's click is the IWarpObstacleHandlers, tried in their order at the same point of each attempt: a
// lever that opens it (Lever), a trap door or stairs over it (Cover), her standing on it (StandingOnWarp) and a town
// portal over it (PortalOverWarp). Departures: the steps stay synchronous (Clear, not ClearAsync: stage 28's reason),
// and a handler says what became of the attempt (WarpObstacleOutcome: on to the click, the attempt over, or through
// the warp) where the code went on, continued or returned; "Entering X (the warp at ...)" and the warps about after a
// failed click are said after every handler, so a town portal over the warp is said just before it, not just after.
// Stage 61: TakeAsync, EnterWarpAsync and the handlers' ClearAsync (section 5.5's), the walks and the waits awaited, a
// token passed down; Applies and the click (the seam's then) stayed synchronous; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the potion and the fight before each attempt are the
// AroundClearer's (Bot.ClearAroundAsync moved verbatim), the click on a warp or on what covers it the IUnitClicks' (its
// ClickAsync and InteractAsync, with the UnitRef the bot made of the seam's arguments), the failure the ProofTrail's, the
// lever's and the cover's object click the ObjectInteractor's (IObjectUse, through Lazy: it walks, and the walk travels).

/// <summary>Takes the level warps (stairs, ladders, cave mouths): walked up to and clicked, past what is in the way.</summary>
public sealed class WarpTraveler
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly AroundClearer _around;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly IWalker _walker;
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly IActivityReporter _reporter;
    private readonly IReadOnlyList<IWarpObstacleHandler> _obstacles;
    private readonly ILogger _logger;

    // Ways into a level that would not take her (by level and map spot), for the rest of the run.
    private readonly HashSet<(AreaId, Point)> _failedWarps = [];

    /// <summary>A traveller over the warps, with <paramref name="obstacles"/> cleared at each attempt.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where she stands.</param>
    /// <param name="around">The potion and the fight round her before each attempt.</param>
    /// <param name="clicks">The click on a warp, through the game's memory.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="walker">The walk up to a warp.</param>
    /// <param name="reader">The warps and objects in sight.</param>
    /// <param name="data">The warps' selection boxes.</param>
    /// <param name="transitions">The waits after a click.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="obstacles">What can be in the way of a warp.</param>
    /// <param name="logger">The log lines.</param>
    public WarpTraveler(HeartbeatPlayer player, IPlayerGrid grid, AroundClearer around, IUnitClicks clicks, ProofTrail proof, IWalker walker, GameReader reader, GameDatabase data,
        IAreaTransitionWaiter transitions, IActivityReporter reporter, IEnumerable<IWarpObstacleHandler> obstacles,
        ILogger<WarpTraveler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(around);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(obstacles);
        (_player, _around, _clicks, _proof, _walker, _reader, _data, _transitions, _reporter) = (player, around, clicks, proof, walker, reader, data, transitions, reporter);
        _grid = grid;
        _obstacles = obstacles.OrderBy(o => o.Order).ToList();
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The obstacle handlers in the order they are tried.</summary>
    public IReadOnlyList<IWarpObstacleHandler> Obstacles => _obstacles;

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <summary>Takes the step's warp into the next level (the nearest way in that has not failed before).</summary>
    /// <param name="step">The route's step: from, to and the map's exits.</param>
    /// <param name="fight">Whether to fight on the way.</param>
    /// <param name="entry">Where she came into the level (of two warps, the one away from it is taken).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public Task TakeAsync(RouteStep step, bool fight, Point? entry = null, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Take(step, fight, entry), cancellationToken: cancellationToken);

    /// <summary>
    /// <see cref="TakeAsync"/> as a routine, the task "the way into …" of the panel's tree: a mark before the walk to the
    /// warp and before going through it.
    /// </summary>
    /// <param name="step">The route's step: from, to and the map's exits.</param>
    /// <param name="fight">Whether to fight on the way.</param>
    /// <param name="entry">Where she came into the level.</param>
    public Routine Take(RouteStep step, bool fight, Point? entry = null) =>
        Routines.Under($"the way into {Name(step.To.Id)}", cancellationToken => TakeCore(step, fight, entry, cancellationToken));

    // What a player calls an area, from the game's strings.
    private string Name(AreaId area) => _data.Localization[area] is { Length: > 0 } name ? name : area.ToString();

    private async IAsyncEnumerable<RoutineMark> TakeCore(RouteStep step, bool fight, Point? entry, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var grid = new MapGrid(step.From);
        // The nearest way in, but not one that would not take her before (Lut Gholein's trap door by a guard: the other
        // way into the sewers works), while there is another.
        var exits = step.Exits.Where(e => !_failedWarps.Contains((step.From.Id, step.From.ToWorld(e.Position)))).ToList();
        var exit = (exits.Count > 0 ? exits : step.Exits).MinBy(e => Player().Position.DistanceTo(step.From.ToWorld(e.Position)));
        var warp = step.From.ToWorld(exit.Position);
        // Up to the map's spot while the game has not loaded the warp itself (it is read from memory once it has).
        var tookBeside = false;
        if (!_reader.ReadWarps().Any(w => w.Position.DistanceTo(warp) <= 40))
        {
            var stuck = new StrongBox<NavigationStuckException?>();
            LevelWarp? beside = null;
            await foreach (var mark in Routines.Under($"walking to the way into {Name(step.To.Id)}", Walks.To(_walker, grid, warp, arriveWithin: 6, fight))
                               .Catching<NavigationStuckException>(stuck, _ => (beside = _reader.ReadWarps().Where(w => w.Position.DistanceTo(Player().Position) <= 15 && !_failedWarps.Contains((step.From.Id, w.Position)))
                                   .MinBy(w => w.Position.DistanceTo(Player().Position))) is not null)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (stuck.Value is not null && beside is not null)
            {
                // No way to the map's spot, a warp beside her (she has just come through it): the stairs from the
                // Durance of Hate's first level back to Travincal are where she arrives, but the map placed them 180 away
                // behind walls, and three new games in a row went on it.
                Log($"No way to {step.To.Id}'s warp at {warp}: taking the one beside her at {beside.Value.Position}.");
                await foreach (var mark in EnterWarp(beside.Value.Position, step.To.Id, entry)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                // (One that led elsewhere is not taken again: the Durance's stairs down, five times in a row.)
                if (Player().Area != step.To.Id)
                    _failedWarps.Add((step.From.Id, beside.Value.Position));
                tookBeside = true;
            }
        }

        if (tookBeside)
            yield break;
        yield return new RoutineMark($"going through the way into {Name(step.To.Id)}");
        var failed = new StrongBox<NavigationStuckException?>();
        await foreach (var mark in EnterWarp(warp, step.To.Id, entry).Catching<NavigationStuckException>(failed, _ => step.Exits.Count > 1)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (failed.Value is { } stall)
        {
            _failedWarps.Add((step.From.Id, warp));
            ExceptionDispatchInfo.Throw(stall);
        }
    }

    /// <summary>
    /// Enters a level warp: the warp as the game has it (a tile unit read from memory, where it really is: the map
    /// places some at their room's centre), the loaded one nearest the map's spot <paramref name="around"/> (of two, the
    /// one away from where the player came in, <paramref name="entry"/>: the Forgotten Tower's ladder and stairs),
    /// walked up to and clicked at its selection box (lvlwarp.txt).
    /// </summary>
    public Task EnterWarpAsync(Point around, AreaId destination, Point? entry = null, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(EnterWarp(around, destination, entry), cancellationToken: cancellationToken);

    /// <summary>
    /// <see cref="EnterWarpAsync"/> as a routine (docs/architecture/supervisor.md 7.4): each attempt's fight round her, walk up,
    /// obstacles and click, a mark before each.
    /// </summary>
    /// <param name="around">Where the map places the warp.</param>
    /// <param name="destination">Where it leads.</param>
    /// <param name="entry">Where she came into the level.</param>
    public Routine EnterWarp(Point around, AreaId destination, Point? entry = null) =>
        cancellationToken => EnterWarpCore(around, destination, entry, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> EnterWarpCore(Point around, AreaId destination, Point? entry, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var start = Player().Area;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await foreach (var mark in _around.ClearAround()(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            var grid = _grid.GridHere();
            var warps = _reader.ReadWarps().Where(w => w.Position.DistanceTo(around) <= 40).ToList();
            if (warps.Count == 0)
            {
                // Not loaded yet: up to the map's spot, where it is.
                if (grid.FindPathTo(Player().Position, p => p.DistanceTo(around) <= 4, maxLength: 400) is { Count: > 1 } toSpot)
                {
                    await foreach (var mark in Walks.To(_walker, grid, toSpot[^1], arriveWithin: 1, fight: true)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }

                continue;
            }

            var warp = entry is { } e && warps.Count > 1
                ? warps.OrderByDescending(w => w.Position.DistanceTo(e)).First()
                : warps.MinBy(w => w.Position.DistanceTo(around));
            // To 5 to 7 of it, not onto it: a click within 3 of a warp took her nowhere (42 first clicks of 139 in a day,
            // every one from 3 or nearer, then 8 s waited; from 4 to 8 away every one took her in).
            // And with a straight walk to it (WarpStand): the game's own walk to what is clicked goes round no corner.
            if ((Player().Position.DistanceTo(warp.Position) > 7 || !WarpStand.Reaches(grid, Player().Position, warp.Position))
                && (WarpStand.PathTo(grid, Player().Position, warp.Position, 5, 7, maxLength: 300)
                    ?? grid.FindPathTo(Player().Position, p => p.DistanceTo(warp.Position) <= 3, maxLength: 300)) is { Count: > 1 } way)
            {
                await foreach (var mark in WayIn(warp.Position, destination, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                await foreach (var mark in Walks.To(_walker, grid, way[^1], arriveWithin: 1, fight: true, what: $"the way into {Name(destination)}")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    yield break;
                }
            }

            await foreach (var mark in WayIn(warp.Position, destination, cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;

            // (Stage 31: a lever that opens the way, a trap door or stairs over it, her standing on it and a town portal
            // on it are the obstacle handlers, tried here in that order.)
            var context = new WarpContext(start, destination, warp, attempt);
            var outcome = WarpObstacleOutcome.Cleared;
            foreach (var obstacle in _obstacles)
            {
                if (!obstacle.Applies(context))
                    continue;
                if (obstacle is IWarpObstacleHandlerSteps steps)
                {
                    var cleared = new StrongBox<WarpObstacleOutcome>(WarpObstacleOutcome.Cleared);
                    await foreach (var mark in steps.Clear(context, cleared)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    outcome = cleared.Value;
                }
                else
                {
                    yield return new RoutineMark("");
                    outcome = await obstacle.ClearAsync(context, cancellationToken).ConfigureAwait(false);
                }

                if (outcome != WarpObstacleOutcome.Cleared)
                    break;
            }

            if (outcome == WarpObstacleOutcome.Entered)
                yield break;
            if (outcome == WarpObstacleOutcome.AttemptOver)
                continue;

            Log($"Entering {destination} (the warp at {warp.Position}).");
            if (attempt > 0)
                Log($"Warps about: {string.Join(", ", warps.Select(w => $"{w.Class} {w.Id} at {w.Position}"))}; objects by it: "
                    + string.Join(", ", _reader.ReadObjects().Where(o => o.Position.DistanceTo(warp.Position) <= 12)
                        .Select(o => $"{o.Class} at {o.Position}{(o.IsSelectable ? "" : " (not selectable)")}")) + ".");
            var box = _data.Warps.Find(warp.Class)?.Selection;
            var aimAt = context.AimAt;

            // The click after one that took her nowhere is the same one, from further off (StandingOnWarpObstacle), the monsters
            // close by fought and her life looked at before it: it is where she stands that fails it (WarpStand). (Clicks aimed elsewhere from where she stood: 23 of 27
            // took her nowhere, 3 s each: the aim is the game's hovered unit, not the spot. At the stairs to the Sewers'
            // third level, 5 from them, she stood in an archer's fire through them: 100% to 25% in 12 s.)
            var before = Player().Position;
            // (Her mode at the click, for the clicks that take her nowhere: 83 first clicks at the Forgotten Tower's door,
            // each from 8 off just after a teleport, runs 2929 to 2934.)
            var modeAtClick = Player().Mode;
            yield return new RoutineMark($"clicking the way into {Name(destination)}");
            var clicked = await _clicks.ClickAsync(new UnitRef(UnitType.Tile, warp.Id, aimAt, $"Warp:{warp.Class}", aimAt == warp.Position && box is { IsEmpty: false } b ? b.Centre : null, (0, -40)), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (clicked)
            {
                await _transitions.WaitWhileInAsync(start, seconds: 8, stillFor: 1.2, cancellationToken).ConfigureAwait(false);
                await _transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    yield break;
                }

                Log($"  No way in: she stood {before.DistanceTo(warp.Position):F0} from the warp, now {Player().Position.DistanceTo(warp.Position):F0}, mode {Player().Mode} (at the click {modeAtClick}); "
                    + $"the warp {(_reader.ReadWarps().Any(w => w.Id == warp.Id) ? "still read" : "no longer read")}.");
            }
            else
            {
                Log($"The warp to {destination} at {warp.Position} was never under the cursor.");
            }
        }

        _proof.Failure($"Could not find the entrance to {destination} near {around}.");
        throw new NavigationStuckException($"Could not find the entrance to {destination} near {around}.");
    }

    // What guards the way in fought first; then the way taken, whatever is foreseen of what is left (the user, 17 December
    // 2026: "we should never chicken out just based on predictions"; she leaves on what is taken from her, not on a forecast).
    private async IAsyncEnumerable<RoutineMark> WayIn(Point warp, AreaId destination, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var left = new StrongBox<ThreatReport>(ThreatReport.None);
        await foreach (var mark in _around.ClearWayIn(warp, left)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (left.Value is { Grade: ThreatGrade.Deadly } guarded)
            NavigationLog.Line(_logger, $"The way into {destination} is still guarded ({guarded.Reason}): taking it all the same.");
    }

    private void LogOther(AreaId destination) => LogOther(_logger, Player().Area, destination);

    // "That warp led to X, not Y.": a warp (or what was over it) that took her elsewhere.
    internal static void LogOther(ILogger logger, AreaId now, AreaId destination) =>
        NavigationLog.Line(logger, $"That warp led to {now}, not {destination}.");
}

/// <summary>
/// Where she stands to click a warp: with a straight walk to it. The game walks her to what is clicked in a straight line,
/// round no corner: at the stairs down from the City of the Damned she stood 8 from them, behind the brazier at the pit's
/// back, their label up under the cursor, and 35 clicks in 7 visits did not move her a step.
/// </summary>
public static class WarpStand
{
    // The last steps are the warp's own cells, in a wall or a pit's edge.
    private const double OwnCells = 2;

    /// <summary>Whether nothing blocks walking on the straight line from <paramref name="from"/> up to the warp's own cells.</summary>
    /// <param name="grid">The map here.</param>
    /// <param name="from">Where she would stand.</param>
    /// <param name="warp">Where the warp is.</param>
    public static bool Reaches(MapGrid grid, Point from, Point warp)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var distance = from.DistanceTo(warp);
        if (distance <= OwnCells)
            return true;
        var part = (distance - OwnCells) / distance;
        var edge = new Point(from.X + (int)Math.Round((warp.X - from.X) * part), from.Y + (int)Math.Round((warp.Y - from.Y) * part));
        return grid.IsWalkable(edge) && grid.IsLineClear(from, edge, CollisionMap.BlockWalking);
    }

    /// <summary>
    /// The way to a spot <paramref name="near"/> to <paramref name="far"/> off the warp with a straight walk to it, the spots
    /// round it too (a walk ends a step off); else to any spot so far off; null when there is none.
    /// </summary>
    /// <param name="grid">The map here.</param>
    /// <param name="me">Where she stands.</param>
    /// <param name="warp">Where the warp is.</param>
    /// <param name="near">The least distance.</param>
    /// <param name="far">The greatest.</param>
    /// <param name="maxLength">The longest way.</param>
    /// <param name="also">What the spot must be besides, if anything.</param>
    public static IReadOnlyList<Point>? PathTo(MapGrid grid, Point me, Point warp, double near, double far, int maxLength, Func<Point, bool>? also = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        bool Far(Point p) => p.DistanceTo(warp) >= near && p.DistanceTo(warp) <= far;
        bool RoundReaches(Point p)
        {
            for (var y = -1; y <= 1; y++)
                for (var x = -1; x <= 1; x++)
                    if (new Point(p.X + x, p.Y + y) is var q && grid.IsWalkable(q) && !Reaches(grid, q, warp))
                        return false;
            return true;
        }

        return grid.FindPathTo(me, p => Far(p) && (also?.Invoke(p) ?? true) && RoundReaches(p), maxLength: maxLength)
            ?? grid.FindPathTo(me, p => Far(p) && RoundReaches(p), maxLength: maxLength)
            ?? grid.FindPathTo(me, p => Far(p) && (also?.Invoke(p) ?? true), maxLength: maxLength);
    }
}
