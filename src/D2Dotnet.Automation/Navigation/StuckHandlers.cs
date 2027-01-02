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
// that did not get them on (stage 30's Walker kept it inline), as handlers tried in Order, each moved verbatim with its
// comments and lines: a closed door (DoorStuckHandler), a wall the map does not show (HiddenWallStuckHandler, by
// teleport), their own mercenary in a doorway (MercenaryInWayStuckHandler, keeping its 800 ms), something else in the way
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

/// <summary>A stall of a walk: a step along <see cref="Path"/> that did not get them on.</summary>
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
/// One way out of a stall, tried in <see cref="Order"/>: NoRoomStuckHandler, BreakableStuckHandler, DoorStuckHandler, HiddenWallStuckHandler (only with Teleport and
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
    // (Each handler after a mark with no words, its own marks under the walk, until one takes the stall.)
    public async Task<StuckResolution> ResolveAsync(StuckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var handler in _handlers)
        {
            await _steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
            if (await handler.TryAsync(context, cancellationToken).ConfigureAwait(false) is not StuckResolution.NotMine and var resolution)
                return resolution;
        }

        return StuckResolution.NotMine;
    }
}

/// <summary>A closed door near them (within 6) is what is in the way: opened (every third failed step).</summary>
public sealed class DoorStuckHandler : IStuckHandler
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
        TryCore(context, cancellationToken);

    private async Task<StuckResolution> TryCore(StuckContext context, CancellationToken cancellationToken)
    {
        var player = _player.Player();
        if (context.Failures % 3 != 0
            || _reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && !_doors.IsOpening(o.Id) && player.Position.DistanceTo(o.Position) <= 6)
                .MinBy(o => player.Position.DistanceTo(o.Position)) is not { } door)
            return StuckResolution.NotMine;
        // A closed door is what is in the way.
        NavigationLog.Line(_logger, $"Blocked by a {door.Class}: opening it.");
        await _doors.OpenBlockingAsync(door, cancellationToken).ConfigureAwait(false);
        return StuckResolution.Handled;
    }
}

/// <summary>
/// Something in the way that gives way when it is used (a barrel in a doorway, an urn in a narrow passage), got out of it by using
/// it; one that explodes last.
/// </summary>
public sealed class WayClearer
{
    // How far off it is still what the character stands against, and how near the way ahead.
    private const int Beside = 4;
    private const int OnTheWay = 3;

    private readonly StepScope _steps = new();

    private readonly HeartbeatPlayer _player;
    private readonly GameReader _reader;
    private readonly Wolverine.IMessageBus _bus;
    private readonly Func<ObjectId, bool> _givesWay;
    private readonly ILogger _logger;
    private bool _clearing;

    /// <summary>Uses what <paramref name="givesWay"/> (ObjectInfo.GivesWayWhenUsed) with the object use sent on <paramref name="bus"/>.</summary>
    public WayClearer(HeartbeatPlayer player, GameReader reader, Wolverine.IMessageBus bus, Func<ObjectId, bool> givesWay, ILogger<WayClearer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(givesWay);
        (_player, _reader, _bus, _givesWay) = (player, reader, bus, givesWay);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// Uses the nearest such thing beside the character and by the <paramref name="way"/> ahead, none of <paramref name="cleared"/> (it
    /// is added): true when there was one. False too while one is being got out of the way: the step up to it asks for no other.
    /// </summary>
    // (Two barrels just past a door in Jail Level 3: ten steps against them, the doorway marked as a wall on the map and the trip begun anew
    // through town, 70 s, run3947 19:58:54-19:59:48, 23 December 2026.)
    public async Task<bool> TryClearAsync(IEnumerable<Point> way, ISet<UnitId> cleared, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(way);
        ArgumentNullException.ThrowIfNull(cleared);
        if (_clearing)
            return false;
        var here = _player.Player().Position;
        var ahead = way.Where(p => p.DistanceTo(here) <= Beside + OnTheWay).ToList();
        if (_reader.ReadObjects().Where(o => o.IsSelectable && !o.IsDoor && !cleared.Contains(o.Id) && o.Position.DistanceTo(here) <= Beside
                && ahead.Any(p => p.DistanceTo(o.Position) <= OnTheWay) && _givesWay(o.Class))
            .MinBy(o => (o.Class == ObjectId.BarrelExploding ? 100 : 0) + o.Position.DistanceTo(here)) is not { } breakable)
        {
            return false;
        }

        cleared.Add(breakable.Id);
        NavigationLog.Line(_logger, $"A {breakable.Class} is in their way: getting it out of it.");
        await _steps.MarkAsync("getting what stands in the way out of it", cancellationToken).ConfigureAwait(false);
        _clearing = true;
        try
        {
            await _bus.InvokeAsync<bool>(new Interaction.UseObject(breakable.Class,
                Until: () => !_reader.ReadObjects().Any(o => o.Id == breakable.Id && o.IsSelectable), Only: breakable.Id), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _clearing = false;
        }

        return true;
    }
}

/// <summary>Something in the way that gives way when it is used (<see cref="WayClearer"/>): used, each once a walk, at the first failed step.</summary>
public sealed class BreakableStuckHandler : IStuckHandler
{
    private readonly WayClearer _clearer;

    /// <summary>A handler that has <paramref name="clearer"/> use it.</summary>
    public BreakableStuckHandler(WayClearer clearer)
    {
        ArgumentNullException.ThrowIfNull(clearer);
        _clearer = clearer;
    }

    /// <inheritdoc />
    public int Order => 50;

    /// <inheritdoc />
    public async Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        return await _clearer.TryClearAsync(context.Path, context.Session.Cleared, cancellationToken).ConfigureAwait(false) ? StuckResolution.Handled : StuckResolution.NotMine;
    }
}

/// <summary>
/// A wall the map does not show: teleported over it along the path (every third failed step, with a mobility that crosses
/// hidden walls, Teleport, and the mana for it);
/// back at the same one, blocked on the map and another way looked for; a third time, the Stuck.
/// </summary>
public sealed class HiddenWallStuckHandler : IStuckHandler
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
        TryCore(context, cancellationToken);

    private async Task<StuckResolution> TryCore(StuckContext context, CancellationToken cancellationToken)
    {
        var (grid, session, path) = (context.Grid, context.Session, context.Path);
        // (Stage 41: a mobility that crosses hidden walls and can be used, as Teleport with the mana for it was asked; its
        // move a plain one, not quick, not fleeing, as TeleportTo(beyond) was.)
        if (!(context.Failures % 3 == 0 && new MoveContext(_player.Player()) is var move
              && _mobilities.FirstOrDefault(m => m.CanUse(move)) is { } over
              && path.Skip(6).Take(20).Where(grid.IsWalkable).LastOrDefault() is { } beyond && beyond != default))
            return StuckResolution.NotMine;
        await _steps.MarkAsync("over a wall the map does not show", cancellationToken).ConfigureAwait(false);
        if (!await over.MoveToAsync(move, beyond, cancellationToken).ConfigureAwait(false))
            return StuckResolution.NotMine;
        // A wall the map does not show (the Durance of Hate's first level: a row the map has open, which the character
        // walked into for five minutes): teleported over it, along the path.
        session.Failures = 0;
        var from = _player.Player().Position;
        var before = session.OverWalls.Count(p => p.DistanceTo(from) <= 6);
        session.OverWalls.Add(from);
        Log($"Blocked: teleported over it to {beyond}.");
        if (before >= 2)
        {
            _screenshots.ScreenshotLater("stuck");
            throw new NavigationStuckException($"Blocked at {from} on the way to {context.Target} for the third time, though the character teleported over it each time.");
        }
        if (before == 1)
        {
            // Back at the same wall: the map's way through it is no way; another is looked for.
            grid.Block(path[Math.Min(4, path.Count - 1)], radius: 2);
            session.LastPath = null;
            Log($"Back at the same hidden wall: blocking it on the map, looking for another way to {context.Target}.");
        }

        return StuckResolution.Handled;
    }
}

/// <summary>
/// Their own mercenary in the way (in a doorway: they do not step aside), or one of the townsfolk: back the way the character came (every third
/// failed step), so the mercenary follows them out of it into the open, where the character goes round them, and one of the townsfolk
/// walks on; 800 ms for the mercenary, 3 s for one of the townsfolk. Neither is marked on the map: they walk about.
/// </summary>
public sealed class MercenaryInWayStuckHandler : IStuckHandler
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
        TryCore(context, cancellationToken);

    private async Task<StuckResolution> TryCore(StuckContext context, CancellationToken cancellationToken)
    {
        if (context.Failures % 3 != 0)
            return StuckResolution.NotMine;
        var (grid, path) = (context.Grid, context.Path);
        var here = _player.Player().Position;
        var ahead = path[Math.Min(3, path.Count - 1)];
        // Their own mercenary in the way (in a doorway: they do not step aside): back the way the character came, so they
        // follows them out of it into the open, where the character goes round them. Anything else: blocked on the map.
        // (One of the townsfolk the same: Alkor in the doorway of their hut, the character in its corner: the doorway was marked as blocked, then no way
        // led out of the hut, three times over 36 s, and the game was left; run4215 03:40:34-03:41:06, 27 December 2026, and run4114.)
        Monster? InWay(Point at) => _reader.ReadMonsters().FirstOrDefault(m => (m.IsMercenary || m.IsFriendlyNpc) && m.Position.DistanceTo(at) <= 4
            && m.Position.DistanceTo(ahead) < at.DistanceTo(ahead));
        if (InWay(here) is not { } inWay)
            return StuckResolution.NotMine;
        // (Stepped back for where they stand already, and there they stand: a few steps behind a doorway the character is in the way of one who wants in, and each waits for the
        // other. Atma filled that of their tavern, the character stepped back three steps 35 times in five minutes, until the game was left; run4566 04:01:35-04:06:28,
        // 31 December 2026.)
        if (!inWay.IsMercenary)
        {
            var times = context.Session.SteppedBackFor.TryGetValue(inWay.Id, out var before) && before.At.DistanceTo(inWay.Position) <= WalkedOn ? before.Times + 1 : 1;
            context.Session.SteppedBackFor[inWay.Id] = (inWay.Position, times);
            if (times > MostTimes)
                throw new NavigationStuckException($"{inWay.Class} stands in the only way to {context.Target} and does not walk on.");
            if (times > 1 && Aside(grid, here, ahead) is { } aside)
            {
                await _steps.MarkAsync($"stepping aside for {inWay.Class} to come through", cancellationToken).ConfigureAwait(false);
                for (var steps = 0; steps < 4 && _player.Player().Position.DistanceTo(aside) > 2 && await _walk.MoveToAsync(aside, cancellationToken).ConfigureAwait(false); steps++)
                {
                }

                NavigationLog.Line(_logger, $"{inWay.Class} still stands in the way: well aside, for them to come through.");
                await WalksOnAsync(inWay, TimeSpan.FromSeconds(6), cancellationToken).ConfigureAwait(false);
                return StuckResolution.Handled;
            }
        }

        var back = BackOff(grid, here, ahead);
        if (back != default)
        {
            await _steps.MarkAsync(inWay.IsMercenary ? "backing off for their mercenary to follow" : $"stepping back for {inWay.Class} to walk on", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(back, cancellationToken).ConfigureAwait(false);
            NavigationLog.Line(_logger, inWay.IsMercenary ? "Their mercenary is in the way: backing off for them to follow." : $"{inWay.Class} is in the way: stepping back for them to walk on.");
            // (Until they are out of their way; 800 ms, the fixed wait it was, caps a mercenary who stays. One of the townsfolk stands a while
            // between two walks, and the game does not tell when the next begins: 3 s cap one who stays, then the walk is tried again.)
            await (inWay.IsMercenary
                ? _clock.UntilAsync(() => InWay(_player.Player().Position) is null, TimeSpan.FromMilliseconds(800), "WalkToCore", cancellationToken)
                : WalksOnAsync(inWay, TimeSpan.FromSeconds(3), cancellationToken)).ConfigureAwait(false);
        }

        NavigationLog.Line(_logger, $"Blocked at {here}: going round.");
        return StuckResolution.Handled;
    }

    // As far as one of the townsfolk is from where they stood once they have walked on.
    private const int WalkedOn = 3;

    // As often one of them is stepped back or aside for at one spot: a new game has them elsewhere.
    private const int MostTimes = 3;

    // (The cap: the game does not tell when they walk next.)
    private ValueTask<bool> WalksOnAsync(Monster one, TimeSpan atMost, CancellationToken cancellationToken) =>
        _clock.UntilAsync(() => _reader.ReadMonsters().FirstOrDefault(m => m.Id == one.Id)?.Position.DistanceTo(one.Position) is not <= WalkedOn, atMost, "TownsfolkInWay", cancellationToken);

    /// <summary>
    /// Where the character stands out of the way of one who comes in from <paramref name="ahead"/>: some ten steps from <paramref name="here"/> in a clear line, as far beside the way in as
    /// there is room, and no nearer to it; null where there is none.
    /// </summary>
    internal static Point? Aside(MapGrid grid, Point here, Point ahead)
    {
        var (ax, ay) = (ahead.X - here.X, ahead.Y - here.Y);
        double Beside(Point p) => Math.Abs((p.X - here.X) * ay - (p.Y - here.Y) * ax) / Math.Max(1, Math.Sqrt(ax * ax + ay * ay));
        return Enumerable.Range(-12, 25).SelectMany(x => Enumerable.Range(-12, 25).Select(y => new Point(here.X + x, here.Y + y)))
            .Where(p => p.DistanceTo(here) is >= 6 and <= 12 && p.DistanceTo(ahead) > here.DistanceTo(ahead) + 2 && Beside(p) >= 5 && grid.HasRoomToStand(p) && grid.IsWalkClear(here, p))
            .OrderByDescending(Beside).Select(p => (Point?)p).FirstOrDefault();
    }

    /// <summary>
    /// Where the character backs off to from <paramref name="here"/>, the mercenary between them and <paramref name="ahead"/>:
    /// straight back 8 when that is walkable, else the free side step farthest from <paramref name="ahead"/>; none
    /// (default) when nothing round them is walkable.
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
/// The next steps lie right beside an object, with no room for the character, who takes up the subtiles round them too: blocked on the map at the first failed step, and the
/// walk goes round them.
/// </summary>
// (A path is of single subtiles, a character five. Beside a chest they had just opened the way to its gold led diagonally past its corner: 4 s of three stalls at the same step
// before the side step; run4365 18:05:16-18:05:21, 28 December 2026.)
public sealed class NoRoomStuckHandler : IStuckHandler
{
    private readonly HeartbeatPlayer _player;
    private readonly ILogger _logger;

    // How many steps ahead are looked at.
    private const int Ahead = 4;

    /// <summary>A handler for the character <paramref name="player"/> reads.</summary>
    public NoRoomStuckHandler(HeartbeatPlayer player, ILogger<NoRoomStuckHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        _player = player;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => 50;

    /// <inheritdoc />
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var here = _player.Player().Position;
        // (Not the way's own end: nothing leads round that.)
        var tight = context.Path.SkipLast(1).Where(p => p != here && p.DistanceTo(here) <= Ahead && BesideAnObject(context.Grid, p)).ToList();
        if (tight.Count == 0)
            return Task.FromResult(StuckResolution.NotMine);
        tight.ForEach(p => context.Grid.Block(p));
        NavigationLog.Line(_logger, $"No room for the character at {string.Join(", ", tight)}: going round.");
        return Task.FromResult(StuckResolution.Handled);
    }

    // (Only an object as the game's own collision holds it: a door shut has a flag of its own, and is opened.)
    private static bool BesideAnObject(MapGrid grid, Point p) =>
        new[] { p with { X = p.X - 1 }, p with { X = p.X + 1 }, p with { Y = p.Y - 1 }, p with { Y = p.Y + 1 } }.Any(n => (grid.LiveFlags(n) & CollisionMap.Object) > 0);
}

/// <summary>
/// Something the map does not show is in the way (a unit, a barrel): the spot ahead blocked on the map, a step back a
/// little in a free direction (every third failed step), and the walk goes round it.
/// </summary>
public sealed class SidestepStuckHandler : IStuckHandler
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

    /// <summary>The enemies about: one that stands in the only way on is fought from there, or left to the mercenary, and not taken for a wall; null: never.</summary>
    public MonsterQueries? Monsters { get; init; }

    /// <summary>Fights them, as a command; null: never.</summary>
    public Wolverine.IMessageBus? Bus { get; init; }

    /// <summary>Throws one back who stands in the way and whom nothing of the character's hurts (<see cref="Combat.PushAside"/>), false when it cannot; null: never.</summary>
    public Func<Monster, CancellationToken, Task<bool>>? Push { get; init; }

    /// <summary>Hops to a spot with a charge from the weapon swap, past those nothing of the character's reaches (<see cref="HopReady"/>); null: never.</summary>
    public Func<Point, CancellationToken, Task<bool>>? Hop { get; init; }

    /// <summary>Whether <see cref="Hop"/> has a charge left; null: no.</summary>
    public Func<bool>? HopReady { get; init; }

    /// <summary>Whether the fight leaves that one alone already (given up on, or not hurt by them), so that it is hopped past at once; null: none is.</summary>
    public Func<MainPlayer, Monster, bool>? LeftAlone { get; init; }

    // As far as a hop is cast, and as far from any of them as it ends.
    private const int HopReach = 18, HopClearOf = 4;

    /// <summary>The farthest spot of <paramref name="path"/> a hop reaches beyond the last of <paramref name="inTheWay"/>, none of <paramref name="about"/> near it; null where there is none.</summary>
    internal static Point? Beyond(MapGrid grid, IReadOnlyList<Point> path, Point here, IReadOnlyList<Point> inTheWay, IReadOnlyList<Point> about)
    {
        var last = -1;
        for (var i = 0; i < path.Count; i++)
            if (inTheWay.Any(m => m.DistanceTo(path[i]) <= BoneInTheWay))
                last = i;
        return last < 0 ? null : path.Skip(last + 1).TakeWhile(p => p.DistanceTo(here) <= HopReach).Where(p => grid.HasRoomToStand(p) && about.All(m => m.DistanceTo(p) >= HopClearOf))
            .Select(p => (Point?)p).LastOrDefault();
    }

    /// <summary>Whether a living mercenary is with the character, who kills what the character does not hurt; null: taken for so.</summary>
    public Func<bool>? MercenaryLives { get; init; }

    /// <summary>The game's clock, to wait for bones in the way to fall; null: they are gone round as anything else is.</summary>
    public IGameClock? Clock { get; init; }

    // How near the next steps a piece of bone stands that is what is in the way (a piece and the character take up three subtiles each).
    private const int BoneInTheWay = 2;

    // (A cap: bones stand 24 s (skills.txt), and the game does not count while nobody is in the level.)
    private static readonly TimeSpan BonesStand = TimeSpan.FromSeconds(25);

    // Bones conjured across the way fall of themselves: what is beyond them is fought over them, else they are waited for. No wall is marked, and the walk's failed steps do not count.
    private async Task<bool> WaitForBonesAsync(StuckContext context, Point here, CancellationToken cancellationToken)
    {
        if (Monsters is not { } monsters || Clock is not { } clock)
            return false;
        List<Point> next = [here, .. context.Path.Take(4)];
        bool Stand() => monsters.StandingBones(here, 10).Any(b => next.Exists(p => p.DistanceTo(b.Position) <= BoneInTheWay));
        if (!Stand())
            return false;
        bool ToFight() => _player.Player() is var me && monsters.Enemies(me.Position, FoughtOverBones).Any(m => context.Grid.IsLineClear(me.Position, m.Position) && !monsters.IsImmune(me, m));
        context.Session.Failures = 0;
        if (Bus is { } bus && ToFight())
        {
            NavigationLog.Line(_logger, $"Bones stand in the way at {here}: those beyond are fought over them.");
            await bus.InvokeAsync(new Combat.ClearAround(FoughtOverBones), cancellationToken).ConfigureAwait(false);
            return true;
        }

        // Conjured since the way was found, with a way round them: that one is walked. (Not where the way keeps off them already: then the bones hold the character fast.)
        var target = context.Session.Target;
        var across = Walker.Across(context.Grid, [.. monsters.StandingBones(here, Walker.BonesAhead).Select(b => b.Position)], here, target);
        var crossed = context.Path.Take(5).Any(across.Contains);
        var round = crossed ? context.Grid.FindPath(here, target, p => across.Contains(p) ? Walker.OverBones : 0) : null;
        if (round is not null && !round.Take(Walker.BonesAhead).Any(across.Contains))
        {
            NavigationLog.Line(_logger, $"Bones stand in the way at {here}: round them.");
            context.Session.LastPath = null;
            return true;
        }

        NavigationLog.Line(_logger, $"Bones stand in the way at {here}: waiting for them to fall ({(!crossed ? "the way keeps off them already" : round is null ? "no way round them" : $"the way round crosses them too, {round.TakeWhile(p => !across.Contains(p)).Count()} steps on")}).");
        await _steps.MarkAsync("waiting for the bones in the way to fall", cancellationToken).ConfigureAwait(false);
        // (Well back from them with a pack beyond: right behind the bones for 18 s, and as they fell the unique Death Beetle was 3 steps off; 94 % to 49 % of Osmund's life in half a second,
        // and out of the game; run4569 04:38:06-04:38:25, 31 December 2026.)
        var bones = monsters.StandingBones(here, 10).First().Position;
        for (var steps = 0; steps < BackSteps && monsters.Enemies(bones, PackBeyond).Any() && _player.Player().Position is var from && from.DistanceTo(bones) < WellBack; steps++)
        {
            if (BackFrom(context.Grid, from, bones) is not { } back || !await _walk.MoveToAsync(back, cancellationToken).ConfigureAwait(false))
                break;
        }

        await clock.UntilAsync(() => !Stand() || Bus is not null && ToFight(), BonesStand, "BonesFall", cancellationToken).ConfigureAwait(false);
        return true;
    }

    // How far from bones the character waits for them to fall, in how many steps at most the character goes there, and how near the bones a pack is waited for so.
    private const int WellBack = 16, BackSteps = 4, PackBeyond = 25;

    /// <summary>The spot farthest from <paramref name="bones"/> the character walks straight to from <paramref name="here"/>, ten steps at most and never past them; null where none is farther.</summary>
    // (A Rock Worm Young at the character's north-east in a lane of the Maggot Lair that turns north four steps behind them: farthest in a straight line was ten east, past the worm, and the
    // character pressed against it, "10 back" twice and not a step made; run4646 02:41:24-02:41:27, 2 January 2027.)
    internal static Point? BackFrom(MapGrid grid, Point here, Point bones) =>
        Enumerable.Range(-10, 21).SelectMany(x => Enumerable.Range(-10, 21).Select(y => new Point(here.X + x, here.Y + y)))
            .Where(p => p.DistanceTo(here) is >= 3 and <= 10 && p.DistanceTo(bones) >= here.DistanceTo(bones) + 2
                && (p.X - here.X) * (bones.X - here.X) + (p.Y - here.Y) * (bones.Y - here.Y) <= 0 && grid.HasRoomToStand(p) && grid.IsWalkClear(here, p))
            .OrderByDescending(p => p.DistanceTo(bones)).Select(p => (Point?)p).FirstOrDefault();

    // So often those in the only way on are fought with none of them hurt, and then so many steps are taken back from them; and so deep a fight for the way is fought within another.
    // (A lone Black Locusts in a lane of the Maggot Lair where no hammer comes: "cleared from here" for four and a half minutes, each fight's own walk to it blocked by it again, until the
    // watch over standing still ended the game; run4640 01:45:38-01:50:11, 2 January 2027.)
    private const int VainClears = 3, StepsBackFromThem = 2, ClearsWithin = 2;
    private int _clearing;

    // How near the spot ahead a monster stands that is what is in the way, and how far round them the fight goes.
    private const int InTheWay = 3, FoughtWithin = 12;

    // How far off those are fought while bones stand in the way: as far as a shot of theirs flies. (Three Abyss Knights 15 to 17 off in plain sight shot the character from 938 life to 395 as
    // they waited behind their own bones, home three times running and out of the game; run4591 12:48:59-12:50:06, 31 December 2026.)
    private const int FoughtOverBones = Data.MonsterStrength.ShotReach;

    // Whether every way to the target goes by the spot ahead or one of the monsters: with them blocked, there would be none. (Two Sand Warriors side by side fill a lane of the Maggot Lair, either alone does not.)
    internal static bool OnlyWayBy(MapGrid grid, Point here, Point target, Point ahead, IReadOnlyList<Point> monsters)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        bool At(Point p) => Math.Max(Math.Abs(p.X - ahead.X), Math.Abs(p.Y - ahead.Y)) <= 1 || Walker.InTheirWay(grid, p, monsters, here, target);
        return grid.FindPath(here, target, p => At(p) ? 1000f : 0f) is { } way && way.Any(At);
    }

    /// <summary>The steps aside tried, from where the character stands.</summary>
    internal static readonly ImmutableArray<(int X, int Y)> Steps = [(6, 0), (-6, 0), (0, 6), (0, -6), (5, 5), (-5, -5), (5, -5), (-5, 5)];

    /// <inheritdoc />
    public int Order => 400;

    /// <inheritdoc />
    public Task<StuckResolution> TryAsync(StuckContext context, CancellationToken cancellationToken = default) =>
        TryCore(context, cancellationToken);

    private async Task<StuckResolution> TryCore(StuckContext context, CancellationToken cancellationToken)
    {
        var (grid, path) = (context.Grid, context.Path);
        if (path.Count == 0)
            return StuckResolution.NotMine;
        var here = _player.Player().Position;
        var ahead = path[Math.Min(3, path.Count - 1)];
        if (await WaitForBonesAsync(context, here, cancellationToken).ConfigureAwait(false))
            return StuckResolution.Handled;
        // (A monster dies or moves on, a wall does not: one Scarab at 78 % life in a lane of the Maggot Lair was marked as a wall, no path was left, and all that was killed behind them
        // was given up for the way by the waypoint, to the same lane; run4428 12:50:54-12:51:29, 29 December 2026. A walk's tenth failed step still ends it.)
        // (At the first failed step, each a second pressed against them: looked for at every third only, 3 to 6 s each time, eight times in four minutes; run4430 13:30:00-13:33:56.)
        if (Monsters is { } monsters && Bus is { } bus && monsters.Enemies(here, FoughtWithin).Where(m => m.Position.DistanceTo(ahead) <= InTheWay).ToList() is { Count: > 0 and var standing } there
            && OnlyWayBy(grid, here, context.Target, ahead, [.. there.Select(m => m.Position)]))
        {
            // (Those nothing of the character's hurts are thrown back; where that cannot be, and no mercenary is there to kill them, they are gone round as anything else is, and the walk's
            // tenth failed step ends it: "cleared from here" 40 times in 53 s between two Jungle Hunters; run4443 16:47:25-16:48:18, 29 December 2026.)
            if (_player.Player() is var me && there.TrueForAll(m => monsters.IsImmune(me, m)))
            {
                if (Push is { } push && await push(there.MinBy(m => m.Position.DistanceTo(here))!, cancellationToken).ConfigureAwait(false))
                    return StuckResolution.Handled;
                if (MercenaryLives?.Invoke() == false && HopReady?.Invoke() != true)
                    return await AsideAsync(context, here, ahead, cancellationToken).ConfigureAwait(false);
            }

            var those = $"{standing} monster{(standing == 1 ? "" : "s")} in the only way on at {here}";
            var session = context.Session;
            // (Fought for once and none of them hurt, or all of them left alone by the fight already: past them, before any more blows are taken beside them. Cleared first all the same, a hop
            // came 2.4 to 3.9 s after the last step, four times in 23 s; run4653 04:14:15-04:14:37, 2 January 2027.)
            if ((session.ClearedInVain > 0 || LeftAlone is { } left && _player.Player() is var them && there.TrueForAll(m => left(them, m))) && Hop is { } hop && HopReady?.Invoke() == true
                && Beyond(grid, path, here, [.. there.Select(m => m.Position)], [.. monsters.Enemies(here, 2 * HopReach).Select(m => m.Position)]) is { } beyond)
            {
                await _steps.MarkAsync("teleporting past those in the way, with their staff", cancellationToken).ConfigureAwait(false);
                var over = await hop(beyond, cancellationToken).ConfigureAwait(false);
                NavigationLog.Line(_logger, $"{those}, and none of them hurt from here: a hop past them with their staff, {beyond.DistanceTo(here):F0} off, {(over ? "made" : "not made")}.");
                if (over)
                {
                    session.ClearedInVain = 0;
                    return StuckResolution.Handled;
                }
            }

            if (_clearing >= ClearsWithin || session.ClearedInVain >= VainClears)
            {
                if ((session.ClearedInVain = Math.Max(session.ClearedInVain, VainClears) + 1) > VainClears + StepsBackFromThem)
                    throw new NavigationStuckException($"{those}, and nothing of the character's reaches them.");
                if (BackFrom(grid, here, there.MinBy(m => m.Position.DistanceTo(here))!.Position) is not { } back)
                    return StuckResolution.NotMine;
                NavigationLog.Line(_logger, $"{those}, and none of them hurt from here: {back.DistanceTo(here):F0} back, so that they follow.");
                await _steps.MarkAsync("back from those in the way, so that they follow", cancellationToken).ConfigureAwait(false);
                await _walk.MoveToAsync(back, cancellationToken).ConfigureAwait(false);
                return StuckResolution.Handled;
            }

            NavigationLog.Line(_logger, $"{those}: cleared from here.");
            var lives = there.ToDictionary(m => m.Id, m => m.LifePercent);
            var (hops, before) = (Hop is not null && HopReady?.Invoke() == true, _player.Player().Experience);
            _clearing++;
            try
            {
                await bus.InvokeAsync(new Combat.ClearAround(FoughtWithin, hops ? WhileSomeDie(before) : null), cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _clearing--;
            }

            var still = monsters.Enemies(here, 2 * FoughtWithin).Where(m => lives.ContainsKey(m.Id)).ToList();
            session.ClearedInVain = (hops ? _player.Player().Experience == before : still.Count == lives.Count && still.TrueForAll(m => m.LifePercent >= lives[m.Id])) ? session.ClearedInVain + 1 : 0;
            return StuckResolution.Handled;
        }

        return await AsideAsync(context, here, ahead, cancellationToken).ConfigureAwait(false);
    }

    // With a hop past them at hand, they are fought only while one dies every few seconds: no longer worth it, the fight ends and the next failed step is a hop.
    // (At a bend of the Maggot Lair young maggots and locusts no hammer reached, struck at with a staff that hit one time in eight, a per cent of life at a time: a hundred seconds on one
    // spot, as each bit of life lost said that the clearing was not in vain; run4653 04:19:48-04:21:36, 2 January 2027.)
    private static readonly TimeSpan NoneDies = TimeSpan.FromSeconds(4);

    private Func<Monster, bool>? WhileSomeDie(uint experience)
    {
        if (Clock is not { } clock)
            return null;
        var since = clock.Time.GetUtcNow();
        return _ =>
        {
            if (_player.Player().Experience is var now && now != experience)
                (experience, since) = (now, clock.Time.GetUtcNow());
            return clock.Time.GetUtcNow() - since < NoneDies;
        };
    }

    private async Task<StuckResolution> AsideAsync(StuckContext context, Point here, Point ahead, CancellationToken cancellationToken)
    {
        var grid = context.Grid;
        if (context.Failures % 3 != 0)
            return StuckResolution.NotMine;
        // Something the map does not show is in the way (a unit, a barrel): step back a little in a free
        // direction, and go round the spot.
        grid.Block(ahead, radius: 1);
        var back = Steps
            .Select(d => new Point(here.X + d.X, here.Y + d.Y))
            .Where(grid.IsWalkable)
            .OrderBy(_ => _random.Next())
            .FirstOrDefault();
        if (back != default)
        {
            await _steps.MarkAsync("stepping round what is in their way", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(back, cancellationToken).ConfigureAwait(false);
        }

        NavigationLog.Line(_logger, $"Blocked at {here}: going round.");
        return StuckResolution.Handled;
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
        _screenshots.ScreenshotLater("stuck");
        throw new NavigationStuckException($"Stuck at {_player.Player().Position} on the way to {context.Target}.");
    }
}
