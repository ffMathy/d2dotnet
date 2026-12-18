using System.Runtime.CompilerServices;
using System.Collections.Immutable;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of the architecture's migration (.claude/rules/roles-and-registration.md): the way out of a stall, WalkToCore's chain of else-ifs after a step
// that did not get her on (stage 30's Walker kept it inline), as handlers tried in Order, each moved verbatim with its
// comments and lines: a closed door (DoorStuckHandler), a wall the map does not show (HiddenWallStuckHandler, by
// teleport), her own mercenary in a doorway (MercenaryInWayStuckHandler, keeping its 800 ms), something else in the way
// (SidestepStuckHandler) and, at the tenth failed step, giving up (GiveUpStuckHandler: the Stuck). Departures: the
// steps stay synchronous (Try, not TryAsync: stage 28's reason); GiveUp is tried last, as the plan has it, where the
// else-if tried it first: the same, as the others act only every third failure and the tenth is not one, and nothing
// else counts the failures on; one if/else block of the mercenary and the side step is two handlers, each with the
// lines it said.
// Stage 61: TryAsync and ResolveAsync, as section 5.5 has them: the moves and the mercenary's 800 ms awaited, a token
// passed down; a handler that waits on nothing is complete when it returns (its throw the caller's, as before).
// Stage 69 (step 11): the ILegacyWalk seam is retired; the screenshot of a stall (HiddenWallStuckHandler,
// GiveUpStuckHandler) is the IScreenshots' (was Bot.Screenshot, which forwarded there), the same call.

/// <summary>What a stuck handler made of a stall.</summary>
public enum StuckResolution
{
    /// <summary>Not this handler's kind of stall: the next one is tried.</summary>
    NotMine,

    /// <summary>Something was done about it: the walk goes on (and counts the failures on, unless the handler cleared them).</summary>
    Handled,
}

/// <summary>A stall of a walk: a step along <see cref="Path"/> that did not get her on.</summary>
public sealed class StuckContext
{
    /// <summary>A stall of <paramref name="session"/> on <paramref name="grid"/>, walking along <paramref name="path"/>.</summary>
    public StuckContext(MapGrid grid, WalkSession session, IReadOnlyList<Point> path)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(path);
        (Grid, Session, Path) = (grid, session, path);
    }

    /// <summary>The level's walkable grid (blocked where the way turned out shut).</summary>
    public MapGrid Grid { get; }

    /// <summary>The walk (its target, its failed steps, the path it keeps).</summary>
    public WalkSession Session { get; }

    /// <summary>The path the step followed.</summary>
    public IReadOnlyList<Point> Path { get; }

    /// <summary>Where the walk goes.</summary>
    public Point Target => Session.Target;

    /// <summary>The failed steps in a row, this one counted.</summary>
    public int Failures => Session.Failures;
}

/// <summary>
/// One way out of a stall, tried in <see cref="Order"/>: DoorStuckHandler, HiddenWallStuckHandler (only with Teleport and
/// the mana for it), MercenaryInWayStuckHandler (keeps its 800 ms on purpose), SidestepStuckHandler, GiveUpStuckHandler (Stuck).
/// </summary>
/// <remarks>
/// The <see cref="Walker"/>'s defaults are the <see cref="StuckChain"/>'s. The list is fixed: to add one, register
/// a <see cref="Walker"/> with it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IStuckHandler"/></example>
public interface IStuckHandler
{
    /// <summary>When it is tried: lower first.</summary>
    int Order { get; }

    /// <summary>Does something about the stall when it is this handler's kind; <see cref="StuckResolution.NotMine"/> else.</summary>
    Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default);
}

/// <summary>An <see cref="IStuckHandler"/> as a routine: a mark before what it does about the stall (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IStuckHandler"/> shipped, so its routine is this interface's. The <see cref="StuckChain"/> nests
/// <see cref="Try"/> into the walk's rounds, so the panel's tree shows "opening the door that blocks her" under the walk.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="IStuckHandlerSteps"/></example>
public interface IStuckHandlerSteps : IStuckHandler
{
    /// <summary>What it does about the stall, as a routine; <paramref name="resolution"/> says at its end whether it was this handler's.</summary>
    /// <param name="context">The stall.</param>
    /// <param name="resolution">Set at the end: <see cref="StuckResolution.NotMine"/> when the stall is not of its kind.</param>
    Routine Try(StuckContext context, StrongBox<StuckResolution> resolution);
}

/// <summary>Runs an <see cref="IStuckHandlerSteps"/>' routine to its end, for its <see cref="IStuckHandler.TryAsync"/>.</summary>
public static class StuckHandlerSteps
{
    /// <summary>Runs <paramref name="handler"/>'s <see cref="IStuckHandlerSteps.Try"/> to its end and gives what it came to.</summary>
    /// <param name="handler">The handler.</param>
    /// <param name="context">The stall.</param>
    /// <param name="cancellationToken">Ends the waits early.</param>
    public static async Task<StuckResolution> RunAsync(IStuckHandlerSteps handler, StuckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(handler);
        var resolution = new StrongBox<StuckResolution>(StuckResolution.NotMine);
        await new RoutineRunner().RunAsync(handler.Try(context, resolution), cancellationToken: cancellationToken).ConfigureAwait(false);
        return resolution.Value;
    }
}

/// <summary>The stuck handlers, tried in their order until one takes the stall.</summary>
public sealed class StuckChain
{
    private readonly StepScope _steps = new();

    private readonly IReadOnlyList<IStuckHandler> _handlers;

    /// <summary>A chain of <paramref name="handlers"/>, tried by their <see cref="IStuckHandler.Order"/>.</summary>
    public StuckChain(IEnumerable<IStuckHandler> handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        _handlers = handlers.OrderBy(h => h.Order).ToList();
    }

    /// <summary>The handlers in the order they are tried.</summary>
    public IReadOnlyList<IStuckHandler> Handlers => _handlers;

    /// <summary>Tries each handler in turn; the first that takes it ends the chain.</summary>
    public async Task<StuckResolution> ResolveAsync(StuckContext context, CancellationToken cancellationToken = default)
    {
        var resolution = new StrongBox<StuckResolution>(StuckResolution.NotMine);
        await new RoutineRunner().RunAsync(Resolve(context, resolution), cancellationToken: cancellationToken).ConfigureAwait(false);
        return resolution.Value;
    }

    /// <summary>
    /// <see cref="ResolveAsync"/> as a routine: each handler's marks (an <see cref="IStuckHandlerSteps"/>' own, a mark with
    /// no words before any other's) until one takes the stall, which <paramref name="resolution"/> then says.
    /// </summary>
    /// <param name="context">The stall.</param>
    /// <param name="resolution">Set at the end: what the handler that took it did, else <see cref="StuckResolution.NotMine"/>.</param>
    public Routine Resolve(StuckContext context, StrongBox<StuckResolution> resolution)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolution);
        return Routines.Do("", cancellationToken => ResolveCore(context, resolution, cancellationToken));
    }

    private async Task ResolveCore(StuckContext context, StrongBox<StuckResolution> resolution, CancellationToken cancellationToken)
    {
        foreach (var handler in _handlers)
        {
            resolution.Value = StuckResolution.NotMine;
            if (handler is IStuckHandlerSteps steps)
            {
                await _steps.PullAsync(steps.Try(context, resolution), cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await _steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
                resolution.Value = await handler.TryAsync(context, cancellationToken).ConfigureAwait(false);
            }

            if (resolution.Value != StuckResolution.NotMine)
                return;
        }
    }
}

/// <summary>A closed door near her (within 6) is what is in the way: opened (every third failed step).</summary>
public sealed class DoorStuckHandler : IStuckHandlerSteps
{
    private readonly StepScope _steps = new();

    private readonly DoorService _doors;
    private readonly HeartbeatPlayer _player;
    private readonly GameReader _reader;
    private readonly ILogger _logger;

    /// <summary>A handler that opens the door through <paramref name="doors"/>.</summary>
    public DoorStuckHandler(DoorService doors, HeartbeatPlayer player, GameReader reader, ILogger<DoorStuckHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(doors);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reader);
        (_doors, _player, _reader) = (doors, player, reader);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 100;

    /// <inheritdoc />
    // (Stage 63: the door's opening awaited.)
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        StuckHandlerSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Try(StuckContext context, StrongBox<StuckResolution> resolution)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolution);
        return Routines.Do("", cancellationToken => TryCore(context, resolution, cancellationToken));
    }

    private async Task TryCore(StuckContext context, StrongBox<StuckResolution> resolution, CancellationToken cancellationToken)
    {
        var player = _player.Player();
        if (context.Failures % 3 != 0 || _doors.Opening
            || _reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && player.Position.DistanceTo(o.Position) <= 6)
                .MinBy(o => player.Position.DistanceTo(o.Position)) is not { } door)
            return;
        // A closed door is what is in the way.
        NavigationLog.Line(_logger, $"Blocked by a {door.Class}: opening it.");
        await _steps.PullAsync(_doors.OpenBlocking(door), cancellationToken).ConfigureAwait(false);
        resolution.Value = StuckResolution.Handled;
    }
}

/// <summary>
/// A wall the map does not show: teleported over it along the path (every third failed step, with a mobility that crosses
/// hidden walls, Teleport, and the mana for it);
/// back at the same one, blocked on the map and another way looked for; a third time, the Stuck.
/// </summary>
public sealed class HiddenWallStuckHandler : IStuckHandlerSteps
{
    private readonly StepScope _steps = new();

    private readonly HeartbeatPlayer _player;
    private readonly IScreenshots _screenshots;
    private readonly IReadOnlyList<IMobility> _mobilities;
    private readonly ILogger _logger;

    /// <summary>
    /// A handler that crosses the wall with the first of <paramref name="mobilities"/> that crosses hidden walls and can be
    /// used (stage 41 of the architecture's migration: was Teleport by name; none, as for a class without Teleport, and the wall
    /// is left to the handlers after it).
    /// </summary>
    public HiddenWallStuckHandler(HeartbeatPlayer player, IScreenshots screenshots, IEnumerable<IMobility> mobilities, ILogger<HiddenWallStuckHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(screenshots);
        ArgumentNullException.ThrowIfNull(mobilities);
        (_player, _screenshots, _mobilities) = (player, screenshots, mobilities.Where(m => m.CanCrossHiddenWalls).ToList());
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 200;

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <inheritdoc />
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        StuckHandlerSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Try(StuckContext context, StrongBox<StuckResolution> resolution)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolution);
        return Routines.Do("", cancellationToken => TryCore(context, resolution, cancellationToken));
    }

    private async Task TryCore(StuckContext context, StrongBox<StuckResolution> resolution, CancellationToken cancellationToken)
    {
        var (grid, session, path) = (context.Grid, context.Session, context.Path);
        // (Stage 41: a mobility that crosses hidden walls and can be used, as Teleport with the mana for it was asked; its
        // move a plain one, not quick, not fleeing, as TeleportTo(beyond) was.)
        if (!(context.Failures % 3 == 0 && new MoveContext(_player.Player()) is var move
              && _mobilities.FirstOrDefault(m => m.CanUse(move)) is { } over
              && path.Skip(6).Take(20).Where(grid.IsWalkable).LastOrDefault() is { } beyond && beyond != default))
            return;
        await _steps.MarkAsync("over a wall the map does not show", cancellationToken).ConfigureAwait(false);
        if (!await over.MoveToAsync(move, beyond, cancellationToken).ConfigureAwait(false))
            return;
        // A wall the map does not show (the Durance of Hate's first level: a row the map has open, which she
        // walked into for five minutes): teleported over it, along the path.
        session.Failures = 0;
        var from = _player.Player().Position;
        var before = session.OverWalls.Count(p => p.DistanceTo(from) <= 6);
        session.OverWalls.Add(from);
        Log($"Blocked: teleported over it to {beyond}.");
        if (before >= 2)
        {
            _screenshots.Screenshot("stuck");
            throw new NavigationStuckException($"Blocked at {from} on the way to {context.Target} for the third time, though she teleported over it each time.");
        }
        if (before == 1)
        {
            // Back at the same wall: the map's way through it is no way; another is looked for.
            grid.Block(path[Math.Min(4, path.Count - 1)], radius: 2);
            session.LastPath = null;
            Log($"Back at the same hidden wall: blocking it on the map, looking for another way to {context.Target}.");
        }

        resolution.Value = StuckResolution.Handled;
    }
}

/// <summary>
/// Her own mercenary in the way (in a doorway: he does not step aside): back the way she came (every third failed step),
/// so he follows her out of it into the open, where she goes round him; 800 ms for him to follow, on purpose.
/// </summary>
public sealed class MercenaryInWayStuckHandler : IStuckHandlerSteps
{
    private readonly StepScope _steps = new();

    private readonly HeartbeatPlayer _player;
    private readonly GameReader _reader;
    private readonly IStraightWalk _walk;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    /// <summary>A handler that backs off with <paramref name="walk"/>.</summary>
    public MercenaryInWayStuckHandler(HeartbeatPlayer player, GameReader reader, IStraightWalk walk, IGameClock clock,
        ILogger<MercenaryInWayStuckHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _reader, _walk, _clock) = (player, reader, walk, clock);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 300;

    /// <inheritdoc />
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        StuckHandlerSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Try(StuckContext context, StrongBox<StuckResolution> resolution)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolution);
        return Routines.Do("", cancellationToken => TryCore(context, resolution, cancellationToken));
    }

    private async Task TryCore(StuckContext context, StrongBox<StuckResolution> resolution, CancellationToken cancellationToken)
    {
        if (context.Failures % 3 != 0)
            return;
        var (grid, path) = (context.Grid, context.Path);
        var here = _player.Player().Position;
        var ahead = path[Math.Min(3, path.Count - 1)];
        // Her own mercenary in the way (in a doorway: he does not step aside): back the way she came, so he
        // follows her out of it into the open, where she goes round him. Anything else: blocked on the map.
        bool MercenaryInWay(Point at) => _reader.ReadMonsters().Any(m => m.IsMercenary && m.Position.DistanceTo(at) <= 4
            && m.Position.DistanceTo(ahead) < at.DistanceTo(ahead));
        if (!MercenaryInWay(here))
            return;
        var back = BackOff(grid, here, ahead);
        if (back != default)
        {
            await _steps.MarkAsync("backing off for her mercenary to follow", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(back, cancellationToken).ConfigureAwait(false);
            NavigationLog.Line(_logger, "Her mercenary is in the way: backing off for him to follow.");
            // (Until he is out of her way; 800 ms, the fixed wait it was, caps a mercenary who stays.)
            await _clock.UntilAsync(() => !MercenaryInWay(_player.Player().Position), TimeSpan.FromMilliseconds(800), "WalkToCore", cancellationToken).ConfigureAwait(false);
        }

        NavigationLog.Line(_logger, $"Blocked at {here}: going round.");
        resolution.Value = StuckResolution.Handled;
    }

    /// <summary>
    /// Where she backs off to from <paramref name="here"/>, the mercenary between her and <paramref name="ahead"/>:
    /// straight back 8 when that is walkable, else the free side step farthest from <paramref name="ahead"/>; none
    /// (default) when nothing round her is walkable.
    /// </summary>
    public static Point BackOff(MapGrid grid, Point here, Point ahead)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var (ax, ay) = (ahead.X - here.X, ahead.Y - here.Y);
        var length = Math.Max(1, Math.Sqrt(ax * ax + ay * ay));
        var straightBack = new Point(here.X - (int)Math.Round(ax / length * 8), here.Y - (int)Math.Round(ay / length * 8));
        return (grid.IsWalkable(straightBack) ? [straightBack] : Array.Empty<Point>())
            .Concat(SidestepStuckHandler.Steps
                .Select(d => new Point(here.X + d.X, here.Y + d.Y))
                .Where(grid.IsWalkable)
                .OrderBy(p => -p.DistanceTo(ahead)))
            .FirstOrDefault();
    }
}

/// <summary>
/// Something the map does not show is in the way (a unit, a barrel): the spot ahead blocked on the map, a step back a
/// little in a free direction (every third failed step), and the walk goes round it.
/// </summary>
public sealed class SidestepStuckHandler : IStuckHandlerSteps
{
    private readonly StepScope _steps = new();

    private readonly HeartbeatPlayer _player;
    private readonly IStraightWalk _walk;
    private readonly Random _random;
    private readonly ILogger _logger;

    /// <summary>A handler that steps aside with <paramref name="walk"/>, the side picked by <paramref name="random"/>.</summary>
    public SidestepStuckHandler(HeartbeatPlayer player, IStraightWalk walk, Random? random = null, ILogger<SidestepStuckHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(walk);
        (_player, _walk) = (player, walk);
        _random = random ?? Random.Shared;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The steps aside tried, from where she stands.</summary>
    internal static readonly ImmutableArray<(int X, int Y)> Steps = [(6, 0), (-6, 0), (0, 6), (0, -6), (5, 5), (-5, -5), (5, -5), (-5, 5)];

    /// <inheritdoc />
    public int Order => 400;

    /// <inheritdoc />
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        StuckHandlerSteps.RunAsync(this, context, cancellationToken);

    /// <inheritdoc />
    public Routine Try(StuckContext context, StrongBox<StuckResolution> resolution)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(resolution);
        return Routines.Do("", cancellationToken => TryCore(context, resolution, cancellationToken));
    }

    private async Task TryCore(StuckContext context, StrongBox<StuckResolution> resolution, CancellationToken cancellationToken)
    {
        if (context.Failures % 3 != 0)
            return;
        var (grid, path) = (context.Grid, context.Path);
        // Something the map does not show is in the way (a unit, a barrel): step back a little in a free
        // direction, and go round the spot.
        var here = _player.Player().Position;
        var ahead = path[Math.Min(3, path.Count - 1)];
        grid.Block(ahead, radius: 1);
        var back = Steps
            .Select(d => new Point(here.X + d.X, here.Y + d.Y))
            .Where(grid.IsWalkable)
            .OrderBy(_ => _random.Next())
            .FirstOrDefault();
        if (back != default)
        {
            await _steps.MarkAsync("stepping round what is in her way", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(back, cancellationToken).ConfigureAwait(false);
        }

        NavigationLog.Line(_logger, $"Blocked at {here}: going round.");
        resolution.Value = StuckResolution.Handled;
    }
}

/// <summary>The tenth failed step in a row: a screenshot, and the Stuck.</summary>
public sealed class GiveUpStuckHandler : IStuckHandler
{
    private readonly HeartbeatPlayer _player;
    private readonly IScreenshots _screenshots;

    /// <summary>A handler that gives up, with a screenshot through <paramref name="screenshots"/>.</summary>
    public GiveUpStuckHandler(HeartbeatPlayer player, IScreenshots screenshots)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(screenshots);
        (_player, _screenshots) = (player, screenshots);
    }

    /// <summary>The failed steps in a row that end the walk.</summary>
    public const int MaxFailures = 10;

    /// <inheritdoc />
    public int Order => 1000;

    /// <inheritdoc />
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Failures < MaxFailures)
            return Task.FromResult(StuckResolution.NotMine);
        _screenshots.Screenshot("stuck");
        throw new NavigationStuckException($"Stuck at {_player.Player().Position} on the way to {context.Target}.");
    }
}
