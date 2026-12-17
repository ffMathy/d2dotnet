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

/// <summary>What became of an attempt at a warp after an obstacle handler.</summary>
public enum WarpObstacleOutcome
{
    /// <summary>Out of the way (or done what could be done): on to the warp's click.</summary>
    Cleared,

    /// <summary>This attempt is over without her through (the next attempt starts).</summary>
    AttemptOver,

    /// <summary>She is through the warp (into another level): the warp is done.</summary>
    Entered,
}

/// <summary>One attempt at a warp: where it is, where it leads, and where the click aims.</summary>
public sealed class WarpContext
{
    /// <summary>An attempt at <paramref name="warp"/> from <paramref name="start"/> to <paramref name="destination"/>.</summary>
    public WarpContext(AreaId start, AreaId destination, LevelWarp warp, int attempt)
    {
        (Start, Destination, Warp, Attempt) = (start, destination, warp, attempt);
        AimAt = warp.Position;
    }

    /// <summary>The level she is in.</summary>
    public AreaId Start { get; }

    /// <summary>Where the warp is meant to take her.</summary>
    public AreaId Destination { get; }

    /// <summary>The warp, as the game has it.</summary>
    public LevelWarp Warp { get; }

    /// <summary>The attempt, from 0 (a later one follows a click that took her nowhere).</summary>
    public int Attempt { get; }

    /// <summary>Where the click aims: the warp's spot, unless something stands on it.</summary>
    public Point AimAt { get; set; }
}

/// <summary>Something in the way of taking a warp: Lever, Cover, StandingOnWarp, PortalOverWarp.</summary>
/// <remarks>
/// The <see cref="WarpTraveler"/>'s defaults are the four above, a fixed list: to add one, register a
/// <see cref="WarpTraveler"/> with it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWarpObstacleHandler"/></example>
public interface IWarpObstacleHandler
{
    /// <summary>When it is tried in an attempt: lower first.</summary>
    int Order { get; }

    /// <summary>True when this obstacle is there.</summary>
    bool Applies(WarpContext context);

    /// <summary>Clears it (or goes through it); what became of the attempt.</summary>
    Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default);
}

/// <summary>Takes the level warps (stairs, ladders, cave mouths): walked up to and clicked, past what is in the way.</summary>
public sealed class WarpTraveler
{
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
        new RoutineRunner(_reporter).RunAsync(Take(step, fight, entry), cancellationToken: cancellationToken);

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
            yield return new RoutineMark($"walking to the way into {Name(step.To.Id)}");
            try
            {
                await _walker.WalkToAsync(grid, warp, arriveWithin: 6, fight, cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (NavigationStuckException) when (_reader.ReadWarps().Where(w => w.Position.DistanceTo(Player().Position) <= 15 && !_failedWarps.Contains((step.From.Id, w.Position)))
                                    .MinBy(w => w.Position.DistanceTo(Player().Position)) is { } beside)
            {
                // No way to the map's spot, a warp beside her (she has just come through it): the stairs from the
                // Durance of Hate's first level back to Travincal are where she arrives, but the map placed them 180 away
                // behind walls, and three new games in a row went on it.
                Log($"No way to {step.To.Id}'s warp at {warp}: taking the one beside her at {beside.Position}.");
                await EnterWarpAsync(beside.Position, step.To.Id, entry, cancellationToken).ConfigureAwait(false);
                // (One that led elsewhere is not taken again: the Durance's stairs down, five times in a row.)
                if (Player().Area != step.To.Id)
                    _failedWarps.Add((step.From.Id, beside.Position));
                tookBeside = true;
            }
        }

        if (tookBeside)
            yield break;
        yield return new RoutineMark($"going through the way into {Name(step.To.Id)}");

        try
        {
            await EnterWarpAsync(warp, step.To.Id, entry, cancellationToken).ConfigureAwait(false);
        }
        catch (NavigationStuckException) when (step.Exits.Count > 1)
        {
            _failedWarps.Add((step.From.Id, warp));
            throw;
        }
    }

    /// <summary>
    /// Enters a level warp: the warp as the game has it (a tile unit read from memory, where it really is: the map
    /// places some at their room's centre), the loaded one nearest the map's spot <paramref name="around"/> (of two, the
    /// one away from where the player came in, <paramref name="entry"/>: the Forgotten Tower's ladder and stairs),
    /// walked up to and clicked at its selection box (lvlwarp.txt).
    /// </summary>
    public async Task EnterWarpAsync(Point around, AreaId destination, Point? entry = null, CancellationToken cancellationToken = default)
    {
        var start = Player().Area;
        for (var attempt = 0; attempt < 5; attempt++)
        {
            await _around.ClearAroundAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            var grid = _grid.GridHere();
            var warps = _reader.ReadWarps().Where(w => w.Position.DistanceTo(around) <= 40).ToList();
            if (warps.Count == 0)
            {
                // Not loaded yet: up to the map's spot, where it is.
                if (grid.FindPathTo(Player().Position, p => p.DistanceTo(around) <= 4, maxLength: 400) is { Count: > 1 } toSpot)
                    await _walker.WalkToAsync(grid, toSpot[^1], arriveWithin: 1, fight: true, cancellationToken: cancellationToken).ConfigureAwait(false);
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
                await WayInAsync(warp.Position, destination, cancellationToken).ConfigureAwait(false);
                _reporter.Step = $"walking to the way into {destination}";
                await _walker.WalkToAsync(grid, way[^1], arriveWithin: 1, fight: true, what: $"the way into {destination}", cancellationToken: cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }
            }

            await WayInAsync(warp.Position, destination, cancellationToken).ConfigureAwait(false);

            // (Stage 31: a lever that opens the way, a trap door or stairs over it, her standing on it and a town portal
            // on it are the obstacle handlers, tried here in that order.)
            var context = new WarpContext(start, destination, warp, attempt);
            var outcome = WarpObstacleOutcome.Cleared;
            foreach (var obstacle in _obstacles)
            {
                if (!obstacle.Applies(context))
                    continue;
                outcome = await obstacle.ClearAsync(context, cancellationToken).ConfigureAwait(false);
                if (outcome != WarpObstacleOutcome.Cleared)
                    break;
            }

            if (outcome == WarpObstacleOutcome.Entered)
                return;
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
            var clicked = await _clicks.ClickAsync(new UnitRef(UnitType.Tile, warp.Id, aimAt, $"Warp:{warp.Class}", aimAt == warp.Position && box is { IsEmpty: false } b ? b.Centre : null, (0, -40)), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (clicked)
            {
                await _transitions.WaitWhileInAsync(start, seconds: 8, stillFor: 1.2, cancellationToken).ConfigureAwait(false);
                await _transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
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
    private async Task WayInAsync(Point warp, AreaId destination, CancellationToken cancellationToken)
    {
        if (await _around.ClearWayInAsync(warp, cancellationToken).ConfigureAwait(false) is { Grade: ThreatGrade.Deadly } guarded)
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

/// <summary>
/// A lever that opens the way (the Kurast Sewers' first level: its stairs down stay shut until it is pulled): pulled
/// first, wherever in sight it is.
/// </summary>
public sealed class LeverWarpObstacle : IWarpObstacleHandler
{
    private readonly Lazy<IObjectUse> _objects;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>A handler that pulls the lever with <paramref name="objects"/>' object click (the ObjectInteractor, taken late).</summary>
    public LeverWarpObstacle(Lazy<IObjectUse> objects, GameReader reader, IGameClock clock, ILogger<LeverWarpObstacle>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_objects, _reader, _clock) = (objects, reader, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 100;

    private GameObject? Lever() => _reader.ReadObjects().FirstOrDefault(o => o.IsWarpLever && o.IsSelectable);

    /// <inheritdoc />
    public bool Applies(WarpContext context) => Lever() is not null;

    /// <inheritdoc />
    public async Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Lever() is not { } lever)
            return WarpObstacleOutcome.Cleared;
        var destination = context.Destination;
        NavigationLog.Line(_logger, $"Pulling the lever at {lever.Position} that opens the way to {destination}.");
        if (!await _objects.Value.UseObjectAsync(lever.Class, until: () => !_reader.ReadObjects().Any(o => o.Id == lever.Id && o.IsSelectable), only: lever.Id, cancellationToken: cancellationToken).ConfigureAwait(false))
            NavigationLog.Line(_logger, $"The lever at {lever.Position} did not move.");
        // (Until the stairs it opens are open, their mode 2; 1.5 s, the fixed wait it was, caps it.)
        await _clock.OpenedAsync(_reader.ReadObjects, o => o.OpensWarp, TimeSpan.FromMilliseconds(1500), "EnterWarp", cancellationToken).ConfigureAwait(false);
        return WarpObstacleOutcome.Cleared;
    }
}

/// <summary>
/// A trap door or stairs over the warp (the Ancient Tunnels', the sewers'): opened, then clicked again, which takes her
/// down (the warp tile under it takes no click). After a click on the warp that took her nowhere: a door on it.
/// </summary>
public sealed class CoverWarpObstacle : IWarpObstacleHandler
{
    private readonly HeartbeatPlayer _player;
    private readonly Lazy<IObjectUse> _objects;
    private readonly IUnitClicks _clicks;
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly IPlayerGrid _grid;
    private readonly IWalker _walker;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>
    /// A handler that opens what covers the warp with <paramref name="objects"/>' object click (the ObjectInteractor,
    /// taken late), steps off it with <paramref name="walker"/> and clicks it with <paramref name="clicks"/>.
    /// </summary>
    public CoverWarpObstacle(HeartbeatPlayer player, Lazy<IObjectUse> objects, IUnitClicks clicks, GameReader reader, GameDatabase data,
        IAreaTransitionWaiter transitions, IPlayerGrid grid, IWalker walker, IGameClock clock, ILogger<CoverWarpObstacle>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _objects, _clicks, _reader, _data, _transitions, _clock) = (player, objects, clicks, reader, data, transitions, clock);
        (_grid, _walker) = (grid, walker);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 200;

    // Nearer than this to the cover, she steps off to where a straight walk leads to it (WarpStand).
    private const double TooNear = 3.9;

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <summary>
    /// The steps from <paramref name="me"/> to 5 to 7 off the <paramref name="cover"/>, when she is so near that a click on
    /// it takes her nowhere; null when she is far enough off already, or there is no way off.
    /// </summary>
    public static IReadOnlyList<Point>? StepsOff(MapGrid grid, Point me, Point cover)
    {
        ArgumentNullException.ThrowIfNull(grid);
        return me.DistanceTo(cover) < TooNear && WarpStand.PathTo(grid, me, cover, 5, 7, maxLength: 60) is { Count: > 1 } off ? off : null;
    }

    /// <summary>Of <paramref name="objects"/>, what covers <paramref name="warp"/>, if anything.</summary>
    /// <param name="objects">The objects in sight.</param>
    /// <param name="warp">Where the warp is.</param>
    /// <param name="attempt">The attempt (after the first, a door on the warp counts too).</param>
    // A trap door or stairs over the warp (the Ancient Tunnels', the sewers'): opened, then clicked again, which
    // takes her down (the warp tile under it takes no click: measured at the Lost City's trap door).
    // (After a click on the warp that took her nowhere: a door on it clicked instead, the Worldstone Keep's,
    // opened, standing on its entrance.)
    public static GameObject? Cover(IEnumerable<GameObject> objects, Point warp, int attempt)
    {
        ArgumentNullException.ThrowIfNull(objects);
        return objects.Where(o => (o.OpensWarp || attempt > 0 && o.IsDoor && o.Position.DistanceTo(warp) <= 3)
                                  && o.Position.DistanceTo(warp) <= 6)
            .MinBy(o => o.Position.DistanceTo(warp));
    }

    /// <inheritdoc />
    public bool Applies(WarpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Cover(_reader.ReadObjects(), context.Warp.Position, context.Attempt) is not null;
    }

    /// <inheritdoc />
    public async Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Cover(_reader.ReadObjects(), context.Warp.Position, context.Attempt) is not { } cover)
            return WarpObstacleOutcome.Cleared;
        var (destination, start) = (context.Destination, context.Start);
        if (cover.IsSelectable)
        {
            Log($"Opening the {cover.Class} at {cover.Position} over the warp to {destination}.");
            if (!await _objects.Value.UseObjectAsync(cover.Class, until: () => !_reader.ReadObjects().Any(o => o.Id == cover.Id && o.IsSelectable), only: cover.Id, cancellationToken: cancellationToken).ConfigureAwait(false))
                Log($"The {cover.Class} at {cover.Position} did not open.");
            // (Until it is open, its mode 2; 500 ms, the fixed wait it was, caps it.)
            await _clock.OpenedAsync(_reader.ReadObjects, o => o.Id == cover.Id, TimeSpan.FromMilliseconds(500), "EnterWarp", cancellationToken).ConfigureAwait(false);
        }

        // Off it first when she opened it from closer than 4, as with a bare warp (see EnterWarpAsync). (The sewers' trap door:
        // from 3 east of it none of 15 clicks took her in, 8 s each; from 3 west of it the click did. Where she stands
        // counts, not how near: WarpStand.)
        var me = _player.Player().Position;
        if (_grid.GridHere() is var grid && StepsOff(grid, me, cover.Position) is { } off)
        {
            Log($"{me.DistanceTo(cover.Position):0.0} from the {cover.Class}: {off.Count - 1} steps off it before the click.");
            await _walker.WalkToAsync(grid, off[^1], arriveWithin: 1, fight: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        }

        Log($"Entering {destination} through the {cover.Class} at {cover.Position}, {_player.Player().Position.DistanceTo(cover.Position):0.0} from it and {_player.Player().Position.DistanceTo(context.Warp.Position):0.0} from the warp.");
        var coverBox = _data.Objects.Find(cover.Class)?.Selection;
        if (await _clicks.ClickAsync(new UnitRef(UnitType.Object, cover.Id, cover.Position, $"Object:{(int)cover.Class}", coverBox is { IsEmpty: false } cb ? cb.Centre : null, (0, -30)), cancellationToken: cancellationToken).ConfigureAwait(false))
        {
            await _transitions.WaitWhileInAsync(start, seconds: 8, stillFor: 1.2, cancellationToken).ConfigureAwait(false);
            await _transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
            var now = _player.Player().Area;
            if (now != start)
            {
                if (now != destination)
                    WarpTraveler.LogOther(_logger, now, destination);
                return WarpObstacleOutcome.Entered;
            }
        }

        return WarpObstacleOutcome.AttemptOver;
    }
}

/// <summary>
/// After a click that took her nowhere, standing on the warp: a few steps off it, below it on the screen, so her own
/// figure does not cover it.
/// </summary>
public sealed class StandingOnWarpObstacle : IWarpObstacleHandler
{
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IWalker _walker;
    private readonly ILogger _logger;

    /// <summary>A handler that steps off the warp with <paramref name="walker"/>.</summary>
    public StandingOnWarpObstacle(HeartbeatPlayer player, IPlayerGrid grid, IWalker walker, ILogger<StandingOnWarpObstacle>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(walker);
        (_player, _walker) = (player, walker);
        _grid = grid;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 300;

    /// <summary>
    /// How near the warp counts as standing on it: 5 at the first click, 7 after one that took her nowhere (a click from that
    /// spot fails each time: another is wanted).
    /// </summary>
    /// <param name="attempt">The clicks before this one.</param>
    public static int NearerThan(int attempt) => attempt == 0 ? 5 : 7;

    // After a click that took her nowhere, standing on the warp: a few steps off it, below it on the screen, so
    // her own figure does not cover it (the sewers' stairs down, Nightmare, two minutes of clicks 2 away, and
    // nothing under the cursor anywhere).
    private (MapGrid Grid, IReadOnlyList<Point> Off)? Off(WarpContext context)
    {
        var warp = context.Warp;
        var me = _player.Player().Position;
        if (me.DistanceTo(warp.Position) >= NearerThan(context.Attempt))
            return null;
        var further = Math.Min(2, context.Attempt);
        var offGrid = _grid.GridHere();
        bool Below(Point p) => p.X + p.Y > warp.Position.X + warp.Position.Y + 4;
        return WarpStand.PathTo(offGrid, me, warp.Position, 6 + further, 9 + further, maxLength: 40, Below) is { Count: > 1 } off ? (offGrid, off) : null;
    }

    /// <inheritdoc />
    public bool Applies(WarpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return _player.Player().Position.DistanceTo(context.Warp.Position) < NearerThan(context.Attempt);
    }

    /// <inheritdoc />
    public async Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Off(context) is not { } found)
            return WarpObstacleOutcome.Cleared;
        var (offGrid, off) = found;
        NavigationLog.Line(_logger, $"Standing on the warp to {context.Destination}: stepping {off.Count - 1} off it, to {off[^1]}.");
        await _walker.WalkToAsync(offGrid, off[^1], arriveWithin: 1, fight: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        return WarpObstacleOutcome.Cleared;
    }
}

/// <summary>
/// A town portal standing on the warp (hers, cast there when she was driven out): the warp aimed at on its far side.
/// </summary>
public sealed class PortalOverWarpObstacle : IWarpObstacleHandler
{
    private readonly GameReader _reader;
    private readonly ILogger _logger;

    /// <summary>A handler that aims past the portal.</summary>
    public PortalOverWarpObstacle(GameReader reader, ILogger<PortalOverWarpObstacle>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(reader);
        _reader = reader;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 400;

    private GameObject? Portal(Point warp) => _reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Position.DistanceTo(warp) <= 3)
        .MinBy(o => o.Position.DistanceTo(warp));

    /// <summary>Where the click aims at a warp at <paramref name="warp"/> with a town portal at <paramref name="portal"/>: 2 past it, away from the portal.</summary>
    public static Point AimPast(Point warp, Point portal) =>
        new(warp.X + 2 * Math.Sign(warp.X - portal.X), warp.Y + 2 * Math.Sign(warp.Y - portal.Y));

    /// <inheritdoc />
    public bool Applies(WarpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Portal(context.Warp.Position) is not null;
    }

    /// <inheritdoc />
    public Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        // A town portal standing on the warp (hers, cast there when she was driven out: the Worldstone Keep's way down
        // was never under the cursor for a minute, the portal drawn over it): the warp aimed at on its far side.
        if (Portal(context.Warp.Position) is not { } portal)
            return Task.FromResult(WarpObstacleOutcome.Cleared);
        context.AimAt = AimPast(context.Warp.Position, portal.Position);
        NavigationLog.Line(_logger, $"A town portal at {portal.Position} stands on the warp to {context.Destination}: aiming at {context.AimAt}, past it.");
        return Task.FromResult(WarpObstacleOutcome.Cleared);
    }
}
