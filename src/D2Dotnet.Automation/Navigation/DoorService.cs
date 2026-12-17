using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of docs/architecture.md: the SampleBot's doors, moved verbatim with their comments: Bot.OpenDoorInWay and
// ClosedDoorOnLine (Bot.Objects.cs), the door that blocks a walk (Bot.Walker.cs's OpenBlockingDoor, from WalkToCore) and
// the door between her and a monster (Bot.Fight's), with the doors that would not open (_stuckDoors) and the flag of a
// door being opened (_openingDoor, Opening here). The click was still the bot's UseObject then (the seam's).
// Stage 61: the door between her and a monster, which waits, is asynchronous (OpenBetweenAsync, the wait awaited on the
// clock as it was); OpenInWay and OpenBlocking stayed synchronous pass-throughs to the seam's object click.
// Stage 63: the object click turned asynchronous with Interaction (UseObjectAsync), and so did
// OpenInWayAsync and OpenBlockingAsync, which await it; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the click on a door is the ObjectInteractor's, as IObjectUse
// through Lazy (it walks, and the walk opens doors with this).

/// <summary>The closed doors on her way: opened with a click, or a wall from then on when they do not open.</summary>
public sealed class DoorService
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly Lazy<IObjectUse> _objects;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    // Doors that would not open, by level (the same game's layout; a new game keeps the same map).
    private readonly HashSet<(AreaId, Point)> _stuckDoors = [];

    /// <summary>Doors opened through <paramref name="objects"/>' object click.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where she stands.</param>
    /// <param name="objects">The object click (the ObjectInteractor), taken late.</param>
    /// <param name="reader">The doors in sight.</param>
    /// <param name="clock">The wait after a door between her and a monster.</param>
    /// <param name="logger">The log lines.</param>
    public DoorService(HeartbeatPlayer player, IPlayerGrid grid, Lazy<IObjectUse> objects, GameReader reader, IGameClock clock, ILogger<DoorService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _objects, _reader, _clock) = (player, objects, reader, clock);
        _grid = grid;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>True while a door is being opened (the walk up to it must not open it again).</summary>
    public bool Opening { get; private set; }

    /// <summary>True when the door at <paramref name="at"/> in <paramref name="area"/> would not open (a wall from now on).</summary>
    public bool IsStuck(AreaId area, Point at) => _stuckDoors.Contains((area, at));

    private void Log(string line) => NavigationLog.Line(_logger, line);

    private MainPlayer Player() => _player.Player();

    /// <summary>
    /// Opens a closed door on the next stretch of <paramref name="path"/> (the map counts its doorway as open);
    /// throws the Stuck when it does not open (a wall from then on, blocked on the level's grid).
    /// </summary>
    // A closed door on the next stretch of the path (the map counts its doorway as open: the Monastery Gate's): opened
    // with a click first.
    public Task OpenInWayAsync(IReadOnlyList<Point> path, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(OpenInWay(path), cancellationToken: cancellationToken);

    /// <summary><see cref="OpenInWayAsync"/> as a routine: "opening the door", the walk up to it and the clicks under it.</summary>
    /// <param name="path">The path she is on.</param>
    public Routine OpenInWay(IReadOnlyList<Point> path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return cancellationToken => OpenInWayCore(path, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> OpenInWayCore(IReadOnlyList<Point> path, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // (Opening it walks up to it: that walk must not open it again.)
        if (Opening)
            yield break;
        var me = Player().Position;
        var ahead = path.Take(WalkMobility.StepLength + 6).ToList();
        var area = Player().Area;
        if (_reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && me.DistanceTo(o.Position) <= 15
                && !_stuckDoors.Contains((area, o.Position))
                && ahead.Any(p => p.DistanceTo(o.Position) <= 3)).MinBy(o => me.DistanceTo(o.Position)) is not { } door)
            yield break;
        Log($"Opening a {door.Class} at {door.Position}.");
        Opening = true;
        try
        {
            var opened = new StrongBox<bool>();
            await foreach (var mark in Routines.Under("opening the door in her way", ObjectUses.Use(_objects.Value, door.Class, opened,
                               until: () => !_reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), only: door.Id))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            if (!opened.Value)
            {
                // Not opened: a wall from now on in this level, and the way goes round it.
                Log($"The {door.Class} at {door.Position} does not open: going round it.");
                _stuckDoors.Add((area, door.Position));
                _grid.GridHere().Block(door.Position, radius: 2);
                throw new NavigationStuckException($"The {door.Class} at {door.Position} does not open.");
            }
        }
        finally
        {
            Opening = false;
        }
    }

    /// <summary>Opens <paramref name="door"/>, which blocks her (the walk up to it opens no door).</summary>
    // (Was WalkToCore's, then Bot.Walker.cs's OpenBlockingDoor.)
    public Task OpenBlockingAsync(GameObject door, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(OpenBlocking(door), cancellationToken: cancellationToken);

    /// <summary><see cref="OpenBlockingAsync"/> as a routine: "opening the door that blocks her", the clicks under it.</summary>
    /// <param name="door">The door.</param>
    public Routine OpenBlocking(GameObject door)
    {
        ArgumentNullException.ThrowIfNull(door);
        return cancellationToken => OpenBlockingCore(door, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> OpenBlockingCore(GameObject door, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        Opening = true;
        try
        {
            await foreach (var mark in Routines.Under("opening the door that blocks her", ObjectUses.Use(_objects.Value, door.Class, new StrongBox<bool>(),
                               until: () => !_reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), only: door.Id))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
        finally
        {
            Opening = false;
        }
    }

    /// <summary>
    /// True when <paramref name="door"/> is worth a try between her and a monster: no door is being opened and it is
    /// not one that would not open.
    /// </summary>
    public bool CanTry(AreaId area, GameObject door)
    {
        ArgumentNullException.ThrowIfNull(door);
        return !Opening && !_stuckDoors.Contains((area, door.Position));
    }

    /// <summary>
    /// Opens the closed <paramref name="door"/> between her and <paramref name="name"/> (bolts burst on it); one that is
    /// not clicked is a wall from then on, blocked on <paramref name="grid"/>.
    /// </summary>
    // (Was Bot.Fight's: a closed door on the line, or one beside her while her moves get no shot.)
    public Task OpenBetweenAsync(GameObject door, string name, AreaId area, MapGrid grid, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(OpenBetween(door, name, area, grid), cancellationToken: cancellationToken);

    /// <summary><see cref="OpenBetweenAsync"/> as a routine: "opening the door between her and …", the clicks under it.</summary>
    /// <param name="door">The door.</param>
    /// <param name="name">What is behind it.</param>
    /// <param name="area">Where she is.</param>
    /// <param name="grid">The level's grid, where a door that does not open is blocked.</param>
    public Routine OpenBetween(GameObject door, string name, AreaId area, MapGrid grid)
    {
        ArgumentNullException.ThrowIfNull(door);
        ArgumentNullException.ThrowIfNull(grid);
        return cancellationToken => OpenBetweenCore(door, name, area, grid, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> OpenBetweenCore(GameObject door, string name, AreaId area, MapGrid grid, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var closedDoor = door;
        Log($"A closed {closedDoor.Class} at {closedDoor.Position} is between her and {name}: opening it.");
        Opening = true;
        try
        {
            var clicked = new StrongBox<bool>();
            await foreach (var mark in Routines.Under($"opening the door between her and {name}", ObjectUses.Use(_objects.Value, closedDoor.Class, clicked,
                               until: () => !_reader.ReadObjects().Any(o => o.Id == closedDoor.Id && o.IsSelectable), only: closedDoor.Id))(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
            var opened = clicked.Value;
            // (Until it is open, its mode 2; 500 ms, the fixed wait it was, caps it. Not clicked: nothing to wait for.)
            if (opened)
                await _clock.OpenedAsync(_reader.ReadObjects, o => o.Id == closedDoor.Id, TimeSpan.FromMilliseconds(500), "Fight", cancellationToken).ConfigureAwait(false);
            var after = _reader.ReadObjects().FirstOrDefault(o => o.Id == closedDoor.Id);
            Log($"The {closedDoor.Class} at {closedDoor.Position}: {(opened ? "clicked" : "not clicked")}, mode now {after?.Mode.ToString() ?? "gone"}.");
            if (!opened)
            {
                _stuckDoors.Add((area, closedDoor.Position));
                grid.Block(closedDoor.Position, radius: 2);
            }
        }
        finally
        {
            Opening = false;
        }
    }

    /// <summary>A closed door (one that can still be clicked) within 2 subtiles of the line from a to b, if any.</summary>
    public GameObject? ClosedDoorOnLine(Point a, Point b) => ClosedDoorOnLine(_reader.ReadObjects(), a, b);

    /// <summary>Of <paramref name="objects"/>, a closed door within 2 subtiles of the line from a to b, if any.</summary>
    public static GameObject? ClosedDoorOnLine(IEnumerable<GameObject> objects, Point a, Point b)
    {
        ArgumentNullException.ThrowIfNull(objects);
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        return objects.Where(o => o.IsDoor && o.IsSelectable).FirstOrDefault(o =>
        {
            var t = length == 0 ? 0 : Math.Clamp(((o.Position.X - a.X) * dx + (o.Position.Y - a.Y) * dy) / length, 0, 1);
            double px = a.X + t * dx - o.Position.X, py = a.Y + t * dy - o.Position.Y;
            return px * px + py * py <= 4;
        });
    }
}
