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

// Stage 31 of the architecture's migration: the SampleBot's Bot.EnterWarp and TakeWarp (Bot.Travel.cs; Bot.cs:933-1097 before
// the split), with the ways in that would not take them (_failedWarps), moved verbatim with their comments. What is in
// the way of a warp's click is the IWarpObstacleHandlers, tried in their order at the same point of each attempt: a
// lever that opens it (Lever), a trap door or stairs over it (Cover), their standing on it (StandingOnWarp) and a town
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
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly AroundClearer _around;
    private readonly IUnitClicks _clicks;
    private readonly ProofTrail _proof;
    private readonly Wolverine.IMessageBus _bus;
    private readonly GameReader _reader;
    private readonly GameDatabase _data;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly IActivityReporter _reporter;
    private readonly IReadOnlyList<IWarpObstacleHandler> _obstacles;
    private readonly ILogger _logger;

    // Ways into a level that would not take them (by level and map spot), for the rest of the run.
    private readonly HashSet<(AreaId, Point)> _failedWarps = [];

    /// <summary>A traveller over the warps, with <paramref name="obstacles"/> cleared at each attempt.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="around">The potion and the fight round them before each attempt.</param>
    /// <param name="clicks">The click on a warp, through the game's memory.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="bus">The walk up to a warp.</param>
    /// <param name="reader">The warps and objects in sight.</param>
    /// <param name="data">The warps' selection boxes.</param>
    /// <param name="transitions">The waits after a click.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="obstacles">What can be in the way of a warp.</param>
    /// <param name="logger">The log lines.</param>
    public WarpTraveler(HeartbeatPlayer player, IPlayerGrid grid, AroundClearer around, IUnitClicks clicks, ProofTrail proof, Wolverine.IMessageBus bus, GameReader reader, GameDatabase data,
        IAreaTransitionWaiter transitions, IActivityReporter reporter, IEnumerable<IWarpObstacleHandler> obstacles,
        ILogger<WarpTraveler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(around);
        ArgumentNullException.ThrowIfNull(clicks);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(obstacles);
        (_player, _around, _clicks, _proof, _bus, _reader, _data, _transitions, _reporter) = (player, around, clicks, proof, bus, reader, data, transitions, reporter);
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
    /// <param name="entry">Where the character came into the level (of two warps, the one away from it is taken).</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    // (The task "the way into …" of the panel's tree: a mark before the walk to the warp and before going through it.)
    public async Task TakeAsync(RouteStep step, bool fight, Point? entry = null, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => TakeCoreAsync(step, fight, entry, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task TakeCoreAsync(RouteStep step, bool fight, Point? entry, CancellationToken cancellationToken)
    {
        using (Steps.Task($"the way into {Name(step.To.Id)}"))
            await TakeCore(step, fight, entry, cancellationToken).ConfigureAwait(false);
    }

    // What a player calls an area, from the game's strings.
    private string Name(AreaId area) => _data.Localization.NameOf(area);

    /// <summary>Runs for the way in past the monsters where that is worth it (null: never).</summary>
    public RunPast? Past { get; init; }

    private async Task TakeCore(RouteStep step, bool fight, Point? entry, CancellationToken cancellationToken)
    {
        var grid = new MapGrid(step.From);
        // The nearest way in, but not one that would not take them before (Lut Gholein's trap door by a guard: the other
        // way into the sewers works), while there is another.
        var exits = step.Exits.Where(e => !_failedWarps.Contains((step.From.Id, step.From.ToWorld(e.Position)))).ToList();
        var here = Player().Position;
        var exit = (exits.Count > 0 ? exits : step.Exits).MinBy(e => here.DistanceTo(step.From.ToWorld(e.Position)));
        var warp = step.From.ToWorld(exit.Position);
        // Up to the map's spot while the game has not loaded the warp itself (it is read from memory once it has).
        var tookBeside = false;
        if (!_reader.ReadWarps().Any(w => w.Position.DistanceTo(warp) <= 40))
        {
            NavigationStuckException? stuck = null;
            LevelWarp? beside = null;
            try
            {
                bool Loaded() => _reader.ReadWarps().Any(w => w.Position.DistanceTo(warp) <= 40);
                // (Run up to: no fight at the way in either.)
                IDisposable Walking() => Steps.Task($"walking to the way into {Name(step.To.Id)}");
                if (fight && Past is { } past)
                    fight = !await past.OrFightAsync(grid, warp, 6, $"the way into {Name(step.To.Id)}", Loaded, Walking, cancellationToken).ConfigureAwait(false);
                else
                    using (Walking())
                    // (Until the game has loaded the warp: from then on the character walks to the warp itself. The map's spot of a tomb's
                    // way in lies in the entrance the game does not walk into: 3.5 to 3.8 s of "Walk stalled" by its brazier
                    // each time, the warp loaded long before, run3685 00:50:00-08, run3687 01:02:13-17, run3689 01:12:24-31.)
                    await _bus.InvokeAsync(new Navigation.WalkTo(grid, warp, ArriveWithin: 6, fight,
                        Until: Loaded), cancellationToken).ConfigureAwait(false);
            }
            catch (NavigationStuckException e) when ((beside = _reader.ReadWarps().Where(w => w.Position.DistanceTo(Player().Position) <= 15 && !_failedWarps.Contains((step.From.Id, w.Position)))
                                   .MinBy(w => w.Position.DistanceTo(Player().Position))) is not null)
            {
                stuck = e;
            }

            if (stuck is not null && beside is not null)
            {
                // No way to the map's spot, a warp beside them (the character has just come through it): the stairs from the
                // Durance of Hate's first level back to Travincal are where the character arrives, but the map placed them 180 away
                // behind walls, and three new games in a row went on it.
                Log($"No way to {step.To.Id}'s warp at {warp}: taking the one beside them at {beside.Value.Position}.");
                await EnterAsync(beside.Value.Position, step.To.Id, entry, fight, cancellationToken).ConfigureAwait(false);
                // (One that led elsewhere is not taken again: the Durance's stairs down, five times in a row.)
                if (Player().Area != step.To.Id)
                    _failedWarps.Add((step.From.Id, beside.Value.Position));
                tookBeside = true;
            }
        }

        if (tookBeside)
            return;
        await Steps.MarkAsync($"going through the way into {Name(step.To.Id)}", cancellationToken).ConfigureAwait(false);
        try
        {
            await EnterAsync(warp, step.To.Id, entry, fight, cancellationToken).ConfigureAwait(false);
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
    // (Each attempt's fight round them, walk up, obstacles and click, a mark before each.)
    public Task EnterWarpAsync(Point around, AreaId destination, Point? entry = null, CancellationToken cancellationToken = default) =>
        EnterAsync(around, destination, entry, fight: true, cancellationToken);

    // (A journey without a fight has none at its ways in either: a click takes the character out of the pack's reach, a fight there keeps them in it.)
    private async Task EnterAsync(Point around, AreaId destination, Point? entry, bool fight, CancellationToken cancellationToken) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => EnterWarpCoreAsync(around, destination, entry, fight, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    // Further from a warp than a click on it is ever taken from: the game's own walk to a clicked warp goes round no
    // corner (WarpStand), and from 4 to 8 off every click took them in.
    private const double FarFromWarp = 12;

    private async Task EnterWarpCoreAsync(Point around, AreaId destination, Point? entry, bool fight, CancellationToken cancellationToken)
    {
        var start = Player().Area;
        // Where a click took them nowhere: the next one is from another spot. (Run3756 01:13:04-12: five clicks on the stairs
        // up from the Flayer Dungeon's third level, each from the same ledge 7 off and behind its wall, none walked by the
        // game; to town and back by waypoint for it.)
        var nowhereFrom = new List<Point>();
        for (var attempt = 0; attempt < 5; attempt++)
        {
            if (fight)
                await _around.ClearAroundAsync(cancellationToken).ConfigureAwait(false);
            var grid = _grid.GridHere();
            var warps = _reader.ReadWarps().Where(w => w.Position.DistanceTo(around) <= 40).ToList();
            if (warps.Count == 0)
            {
                // Not loaded yet, or no longer (a fight on the way drove the character back from it): towards the map's spot, as near
                // as the floor goes, until the game has loaded it. (Asked for floor within 4 of the spot, there was none by a tomb of
                // the Canyon of the Magi, its spot 8 deep in the rock: the five tries were gone in 0.1 s, 100 from the tomb with a way
                // of 73 steps to it, the waypoint back barred as one to a stuck warp, and the bot stopped; run3860 17:32:23,
                // 22 December 2026, and run3688 and run3697 before it.)
                await _bus.InvokeAsync(new Navigation.WalkTo(grid, around, ArriveWithin: 4, fight,
                    Until: () => _reader.ReadWarps().Any(w => w.Position.DistanceTo(around) <= 40), What: $"the way into {Name(destination)}"), cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }

                continue;
            }

            var warp = entry is { } e && warps.Count > 1
                ? warps.OrderByDescending(w => w.Position.DistanceTo(e)).First()
                : warps.MinBy(w => w.Position.DistanceTo(around));
            // To 5 to 7 of it, not onto it: a click within 3 of a warp took them nowhere (42 first clicks of 139 in a day,
            // every one from 3 or nearer, then 8 s waited; from 4 to 8 away every one took them in).
            // And with a straight walk to it (WarpStand): the game's own walk to what is clicked goes round no corner.
            // (Already 5 to 7 off with no straight line by the map: clicked from here. The walk to another spot of the band
            // was not walked by the game, 3.8 s of "Walk stalled" by the entrance of a tomb with nothing on the way in its
            // flags, twice; the click from a subtile on took them in both times, run3685 00:50:09, run3687 01:02:19.)
            var dist = Player().Position.DistanceTo(warp.Position);
            bool Untried(Point p) => nowhereFrom.All(n => n.DistanceTo(p) > 2);
            var failedHere = !Untried(Player().Position);
            if ((dist > 7 || dist < 5 && !WarpStand.Reaches(grid, Player().Position, warp.Position) || failedHere)
                && (WarpStand.PathTo(grid, Player().Position, warp.Position, 5, 7, maxLength: 300, also: p => Untried(p) && (!failedHere || WarpStand.Reaches(grid, p, warp.Position)))
                    ?? grid.FindPathTo(Player().Position, p => p.DistanceTo(warp.Position) <= 3 && Untried(p), maxLength: 300)) is { Count: > 1 } way)
            {
                fight = await WayIn(warp.Position, destination, fight, cancellationToken).ConfigureAwait(false);
                await _bus.InvokeAsync(new Navigation.WalkTo(grid, way[^1], ArriveWithin: 1, fight, What: $"the way into {Name(destination)}"), cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }
            }

            // Still far, with no way of 300 steps found (the maze of the Jail's third level, its stairs 75 off behind walls):
            // the whole walk there, as far as it goes, before any click. A click from 75 off took them nowhere twelve times
            // in a row, each time to town and back by waypoint (run3623, 19 December 2026).
            if (Player().Position.DistanceTo(warp.Position) > FarFromWarp)
            {
                fight = await WayIn(warp.Position, destination, fight, cancellationToken).ConfigureAwait(false);
                await _bus.InvokeAsync(new Navigation.WalkTo(grid, warp.Position, ArriveWithin: 6, fight, What: $"the way into {Name(destination)}"), cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }

                if (Player().Position.DistanceTo(warp.Position) > FarFromWarp)
                    continue;
            }

            await WayIn(warp.Position, destination, fight, cancellationToken).ConfigureAwait(false);

            // (Stage 31: a lever that opens the way, a trap door or stairs over it, their standing on it and a town portal
            // on it are the obstacle handlers, tried here in that order.)
            var context = new WarpContext(start, destination, warp, attempt) { Fight = fight };
            var outcome = WarpObstacleOutcome.Cleared;
            foreach (var obstacle in _obstacles)
            {
                if (!obstacle.Applies(context))
                    continue;
                await Steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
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

            // The click after one that took them nowhere is the same one, from further off (StandingOnWarpObstacle), the monsters
            // close by fought and their life looked at before it: it is where the character stands that fails it (WarpStand). (Clicks aimed elsewhere from where the character stood: 23 of 27
            // took them nowhere, 3 s each: the aim is the game's hovered unit, not the spot. At the stairs to the Sewers'
            // third level, 5 from them, the character stood in an archer's fire through them: 100% to 25% in 12 s.)
            var before = Player().Position;
            // (Their mode at the click, for the clicks that take them nowhere: 83 first clicks at the Forgotten Tower's door,
            // each from 8 off just after a teleport, runs 2929 to 2934.)
            var modeAtClick = Player().Mode;
            await Steps.MarkAsync($"clicking the way into {Name(destination)}", cancellationToken).ConfigureAwait(false);
            var clicked = await _clicks.ClickAsync(new UnitRef(UnitType.Tile, warp.Id, aimAt, $"Warp:{warp.Class}", aimAt == warp.Position && box is { IsEmpty: false } b ? b.Centre : null, (0, -40)), cancellationToken: cancellationToken).ConfigureAwait(false);
            if (clicked)
            {
                await _transitions.WaitWhileInAsync(start, seconds: 8, stillFor: 1.2, cancellationToken).ConfigureAwait(false);
                await _transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
                if (Player().Area != start)
                {
                    Log($"  In from {before.X - warp.Position.X:+0;-0;0},{before.Y - warp.Position.Y:+0;-0;0} of the warp, mode {modeAtClick} at the click.");
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }

                if (Player().Position.DistanceTo(before) <= 1)
                    nowhereFrom.Add(before);
                Log($"  No way in: the character stood {before.DistanceTo(warp.Position):F0} from the warp ({before.X - warp.Position.X:+0;-0;0},{before.Y - warp.Position.Y:+0;-0;0} of it), now {Player().Position.DistanceTo(warp.Position):F0}, mode {Player().Mode} (at the click {modeAtClick}); "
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
    // 2026: "we should never chicken out just based on predictions"; the character leaves on what is taken from them, not on a forecast).
    // Whether it is gone to ready to fight.
    // (A crowd out of reach from here, behind the walls of its court, is not fought from here, and the walk without a fight led into the midst of it: of nine ways in with seven or
    // more about them, run at, eight ended out of the game; Pindleskin's pack took Osmund twice and Aldren once, and the walk that fought was won; run4609 15:09:39-15:12:13 and
    // run4666 10:58:13, 2 January 2027.)
    private async Task<bool> WayIn(Point warp, AreaId destination, bool fight, CancellationToken cancellationToken = default)
    {
        if (await _around.ClearWayInAsync(warp, fight, cancellationToken).ConfigureAwait(false) is not { Grade: ThreatGrade.Deadly } guarded)
            return fight;
        var ready = fight || _around.IsCrowded(warp);
        NavigationLog.Line(_logger, $"The way into {destination} is still guarded ({guarded.Reason}): {(ready && !fight ? "too many to run into, gone to ready to fight" : "taking it all the same")}.");
        return ready;
    }

    private void LogOther(AreaId destination) => LogOther(_logger, Player().Area, destination);

    // "That warp led to X, not Y.": a warp (or what was over it) that took them elsewhere.
    internal static void LogOther(ILogger logger, AreaId now, AreaId destination) =>
        NavigationLog.Line(logger, $"That warp led to {now}, not {destination}.");
}

/// <summary>
/// Where the character stands to click a warp: with a straight walk to it. The game walks them to what is clicked in a straight line,
/// round no corner: at the stairs down from the City of the Damned the character stood 8 from them, behind the brazier at the pit's
/// back, their label up under the cursor, and 35 clicks in 7 visits did not move them a step.
/// </summary>
public static class WarpStand
{
    // The last steps are the warp's own cells, in a wall or a pit's edge.
    private const double OwnCells = 2;

    /// <summary>Whether nothing blocks walking on the straight line from <paramref name="from"/> up to the warp's own cells.</summary>
    /// <param name="grid">The map here.</param>
    /// <param name="from">Where the character would stand.</param>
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
    /// <param name="me">Where the character stands.</param>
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
