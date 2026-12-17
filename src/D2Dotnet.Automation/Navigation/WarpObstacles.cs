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

// (Moved out of WarpTraveler.cs unchanged, 17 December 2026: the warp's obstacles, their outcome and the attempt they see.)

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

/// <summary>An <see cref="IWarpObstacleHandler"/> as a routine: a mark before what it does (docs/architecture/supervisor.md 7.4).</summary>
/// <remarks>
/// <see cref="IWarpObstacleHandler"/> shipped, so its routine is this interface's. The <see cref="WarpTraveler"/> nests
/// <see cref="Clear"/> into the way into the level, so the panel's tree shows "pulling the lever" under it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IWarpObstacleHandlerSteps"/></example>
public interface IWarpObstacleHandlerSteps : IWarpObstacleHandler
{
    /// <summary>Clears the obstacle (or goes through it) as a routine; <paramref name="outcome"/> says at its end what became of the attempt.</summary>
    /// <param name="context">The attempt.</param>
    /// <param name="outcome">Set at the end.</param>
    Routine Clear(WarpContext context, StrongBox<WarpObstacleOutcome> outcome);
}

/// <summary>Runs an <see cref="IWarpObstacleHandlerSteps"/>' routine to its end, for its <see cref="IWarpObstacleHandler.ClearAsync"/>.</summary>
public static class WarpObstacleSteps
{
    /// <summary>Runs <paramref name="handler"/>'s <see cref="IWarpObstacleHandlerSteps.Clear"/> to its end and gives what became of the attempt.</summary>
    /// <param name="handler">The handler.</param>
    /// <param name="context">The attempt.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public static async Task<WarpObstacleOutcome> RunAsync(IWarpObstacleHandlerSteps handler, WarpContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var outcome = new StrongBox<WarpObstacleOutcome>(WarpObstacleOutcome.Cleared);
        await new RoutineRunner().RunAsync(handler.Clear(context, outcome), cancellationToken: cancellationToken).ConfigureAwait(false);
        return outcome.Value;
    }
}


/// <summary>
/// A lever that opens the way (the Kurast Sewers' first level: its stairs down stay shut until it is pulled): pulled
/// first, wherever in sight it is.
/// </summary>
public sealed class LeverWarpObstacle : IWarpObstacleHandlerSteps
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
    public Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default) =>
        WarpObstacleSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Clear(WarpContext context, StrongBox<WarpObstacleOutcome> outcome)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outcome);
        return cancellationToken => ClearCore(context, outcome, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> ClearCore(WarpContext context, StrongBox<WarpObstacleOutcome> outcome, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        outcome.Value = WarpObstacleOutcome.Cleared;
        if (Lever() is not { } lever)
            yield break;
        var destination = context.Destination;
        NavigationLog.Line(_logger, $"Pulling the lever at {lever.Position} that opens the way to {destination}.");
        var moved = new StrongBox<bool>();
        await foreach (var mark in Routines.Under("pulling the lever that opens the way", ObjectUses.Use(_objects.Value, lever.Class, moved,
                           until: () => !_reader.ReadObjects().Any(o => o.Id == lever.Id && o.IsSelectable), only: lever.Id))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (!moved.Value)
            NavigationLog.Line(_logger, $"The lever at {lever.Position} did not move.");
        // (Until the stairs it opens are open, their mode 2; 1.5 s, the fixed wait it was, caps it.)
        await _clock.OpenedAsync(_reader.ReadObjects, o => o.OpensWarp, TimeSpan.FromMilliseconds(1500), "EnterWarp", cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// A trap door or stairs over the warp (the Ancient Tunnels', the sewers'): opened, then clicked again, which takes her
/// down (the warp tile under it takes no click). After a click on the warp that took her nowhere: a door on it.
/// </summary>
public sealed class CoverWarpObstacle : IWarpObstacleHandlerSteps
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
    public Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default) =>
        WarpObstacleSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Clear(WarpContext context, StrongBox<WarpObstacleOutcome> outcome)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outcome);
        return cancellationToken => ClearCore(context, outcome, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> ClearCore(WarpContext context, StrongBox<WarpObstacleOutcome> outcome, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        outcome.Value = WarpObstacleOutcome.Cleared;
        if (Cover(_reader.ReadObjects(), context.Warp.Position, context.Attempt) is not { } cover)
            yield break;
        var (destination, start) = (context.Destination, context.Start);
        if (cover.IsSelectable)
        {
            Log($"Opening the {cover.Class} at {cover.Position} over the warp to {destination}.");
            var opened = new StrongBox<bool>();
            await foreach (var mark in Routines.Under($"opening the {Name(cover.Class)} over the way in", ObjectUses.Use(_objects.Value, cover.Class, opened,
                               until: () => !_reader.ReadObjects().Any(o => o.Id == cover.Id && o.IsSelectable), only: cover.Id))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!opened.Value)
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
            await foreach (var mark in Routines.Under($"stepping off the {Name(cover.Class)}", Walks.To(_walker, grid, off[^1], arriveWithin: 1, fight: true))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        yield return new RoutineMark($"going down through the {Name(cover.Class)}");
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
                outcome.Value = WarpObstacleOutcome.Entered;
                yield break;
            }
        }

        outcome.Value = WarpObstacleOutcome.AttemptOver;
    }

    // What a player calls it ("the Trap Door"), from the game's strings.
    private string Name(ObjectId objectClass) => _data.Localization[objectClass] is { Length: > 0 } name ? name : objectClass.ToString();
}

/// <summary>
/// After a click that took her nowhere, standing on the warp: a few steps off it, below it on the screen, so her own
/// figure does not cover it.
/// </summary>
public sealed class StandingOnWarpObstacle : IWarpObstacleHandlerSteps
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
    public Task<WarpObstacleOutcome> ClearAsync(WarpContext context, CancellationToken cancellationToken = default) =>
        WarpObstacleSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Clear(WarpContext context, StrongBox<WarpObstacleOutcome> outcome)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(outcome);
        return cancellationToken => ClearCore(context, outcome, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> ClearCore(WarpContext context, StrongBox<WarpObstacleOutcome> outcome, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        outcome.Value = WarpObstacleOutcome.Cleared;
        if (Off(context) is not { } found)
            yield break;
        var (offGrid, off) = found;
        NavigationLog.Line(_logger, $"Standing on the warp to {context.Destination}: stepping {off.Count - 1} off it, to {off[^1]}.");
        await foreach (var mark in Routines.Under("stepping off the way in, to click it", Walks.To(_walker, offGrid, off[^1], arriveWithin: 1, fight: true))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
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
