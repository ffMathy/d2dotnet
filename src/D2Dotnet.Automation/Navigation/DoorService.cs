using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 31 of the architecture's migration: the SampleBot's doors, moved verbatim with their comments: Bot.OpenDoorInWay and
// ClosedDoorOnLine (Bot.Objects.cs), the door that blocks a walk (Bot.Walker.cs's OpenBlockingDoor, from WalkToCore) and
// the door between them and a monster (Bot.Fight's), with the doors that would not open (_stuckDoors) and the flag of a
// door being opened (_openingDoor, Opening here). The click was still the bot's UseObject then (the seam's).
// Stage 61: the door between them and a monster, which waits, is asynchronous (OpenBetweenAsync, the wait awaited on the
// clock as it was); OpenInWay and OpenBlocking stayed synchronous pass-throughs to the seam's object click.
// Stage 63: the object click turned asynchronous with Interaction (UseObjectAsync), and so did
// OpenInWayAsync and OpenBlockingAsync, which await it; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the click on a door is the ObjectInteractor's, as IObjectUse
// through Lazy (it walks, and the walk opens doors with this).

/// <summary>The closed doors on their way: opened with a click, or a wall from then on when they do not open.</summary>
public sealed class DoorService
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly Wolverine.IMessageBus _bus;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;

    // Doors that would not open, by level (the same game's layout; a new game keeps the same map).
    private readonly HashSet<(AreaId, Point)> _stuckDoors = [];

    /// <summary>Doors opened by the object use sent on <paramref name="bus"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="bus">The object click (the ObjectInteractor), taken late.</param>
    /// <param name="reader">The doors in sight.</param>
    /// <param name="clock">The wait after a door between them and a monster.</param>
    /// <param name="logger">The log lines.</param>
    public DoorService(HeartbeatPlayer player, IPlayerGrid grid, Wolverine.IMessageBus bus, GameReader reader, IGameClock clock, ILogger<DoorService>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        (_player, _bus, _reader, _clock) = (player, bus, reader, clock);
        _grid = grid;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// Whether <paramref name="door"/> is the way out of the level itself, nothing of the level behind it: the Worldstone Keep's, shut until the Ancients are beaten. The
    /// warp's own click opens it; it is in no one's way here.
    /// </summary>
    // (Korlic, the last of the Ancients, at 20 % life and the character unhurt for 75 s: "is between them", 17 s pressed against it, 58 to 36 % of their life and the last
    // rejuvenation; run4274 19:59:01-19:59:18, 27 December 2026.)
    internal static bool LeadsOut(GameObject door) => door.Class == ObjectId.ArreatSummitDoorToWorldstone;

    /// <summary>True while a door is being opened (the walk up to it must not open it again).</summary>
    public bool Opening => _opening.Count > 0;

    // The doors being opened: the walk up to one does not open it again, but opens any other on its way. (One flag for all
    // doors kept every door shut while one was opened: the walk to a TombDoorRight between them and an Unraveler stopped for
    // gold on the way, and that walk stood 74 s at two other closed doors, "Blocked: going round", Tal Rasha's Tomb, run3777
    // 12:04:30-12:06:01, 21 December 2026.)
    private readonly HashSet<UnitId> _opening = [];

    // Those a fight is opening. (Not the ones a walk is: a fight on the way up to a door opens it itself. Black Locusts behind a Slime Door the walk
    // had begun to open: 12 s pressed against it and three of them given up, "blocked", run4126 00:32:15-28, 26 December 2026.)
    private readonly HashSet<UnitId> _openingInFight = [];

    // The monsters behind a door a fight is opening: none is fought on the few steps up to it, where nothing reaches them.
    private readonly HashSet<UnitId> _behind = [];

    /// <summary>True for a monster behind a door that is being opened to get at it: left alone until it is open.</summary>
    // (Andariel's Ghouls behind their door: the walk up to it stopped to fight them, a fight that could not open the door as it was being
    // opened, and pressed against it for 11 s, one Ghoul after another given up; run4159 09:48:20-09:48:32, 26 December 2026.)
    public bool IsShutOff(UnitId monster) => _behind.Contains(monster);

    /// <summary>True while <paramref name="door"/> itself is being opened.</summary>
    internal bool IsOpening(UnitId door) => _opening.Contains(door);

    /// <summary>A new game: its doors are other units (an opening cut off by leaving the game is not one any more).</summary>
    public void ForgetGame()
    {
        _opening.Clear();
        _openingInFight.Clear();
        _behind.Clear();
    }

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
        OpenInWayCore(path, cancellationToken);

    private async Task OpenInWayCore(IReadOnlyList<Point> path, CancellationToken cancellationToken)
    {
        var me = Player().Position;
        var ahead = path.Take(WalkMobility.StepLength + 6).ToList();
        var area = Player().Area;
        if (_reader.ReadObjects().Where(o => o.IsDoor && !LeadsOut(o) && o.IsSelectable && me.DistanceTo(o.Position) <= 15
                // (Opening it walks up to it: that walk must not open it again.)
                && !_opening.Contains(o.Id) && !_stuckDoors.Contains((area, o.Position))
                && ahead.Any(p => p.DistanceTo(o.Position) <= 3)).MinBy(o => me.DistanceTo(o.Position)) is not { } door)
            return;
        Log($"Opening a {door.Class} at {door.Position}.");
        _opening.Add(door.Id);
        try
        {
            bool opened = default;
            using (Steps.Task("opening the door in their way"))
                opened = await _bus.InvokeAsync<bool>(new Interaction.UseObject(door.Class, Until: () => !_reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), Only: door.Id), cancellationToken).ConfigureAwait(false);
            if (!opened)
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
            _opening.Remove(door.Id);
        }
    }

    /// <summary>Opens <paramref name="door"/>, which blocks them (the walk up to it opens no door).</summary>
    // (Was WalkToCore's, then Bot.Walker.cs's OpenBlockingDoor.)
    public Task OpenBlockingAsync(GameObject door, CancellationToken cancellationToken = default) =>
        OpenBlockingCore(door, cancellationToken);

    private async Task OpenBlockingCore(GameObject door, CancellationToken cancellationToken)
    {
        _opening.Add(door.Id);
        try
        {
            using (Steps.Task("opening the door that blocks them"))
                await _bus.InvokeAsync<bool>(new Interaction.UseObject(door.Class, Until: () => !_reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), Only: door.Id), cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _opening.Remove(door.Id);
        }
    }

    /// <summary>
    /// True when <paramref name="door"/> is worth a try between them and a monster: no fight is opening it already (a walk
    /// that a fight broke into may be) and it is not one that would not open.
    /// </summary>
    public bool CanTry(AreaId area, GameObject door)
    {
        ArgumentNullException.ThrowIfNull(door);
        return !_openingInFight.Contains(door.Id) && !_stuckDoors.Contains((area, door.Position));
    }

    /// <summary>
    /// Opens the closed <paramref name="door"/> between them and <paramref name="name"/> (bolts burst on it); one that is
    /// not clicked is a wall from then on, blocked on <paramref name="grid"/>.
    /// </summary>
    // (Was Bot.Fight's: a closed door on the line, or one beside them while their moves get no shot.)
    public Task OpenBetweenAsync(GameObject door, string name, AreaId area, MapGrid grid, CancellationToken cancellationToken = default) =>
        OpenBetweenCore(door, name, area, grid, cancellationToken);

    private async Task OpenBetweenCore(GameObject door, string name, AreaId area, MapGrid grid, CancellationToken cancellationToken)
    {
        var closedDoor = door;
        Log($"A closed {closedDoor.Class} at {closedDoor.Position} is between them and {name}: opening it.");
        var walkOpens = !_opening.Add(closedDoor.Id);
        _openingInFight.Add(closedDoor.Id);
        var here = Player().Position;
        _behind.UnionWith(_reader.ReadMonsters().Where(m => ClosedDoorOnLine([closedDoor], here, m.Position, Size) is not null).Select(m => m.Id));
        try
        {
            bool opened;
            using (Steps.Task($"opening the door between them and {name}"))
                opened = await _bus.InvokeAsync<bool>(new Interaction.UseObject(closedDoor.Class, Until: () => !_reader.ReadObjects().Any(o => o.Id == closedDoor.Id && o.IsSelectable), Only: closedDoor.Id), cancellationToken).ConfigureAwait(false);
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
            _openingInFight.Remove(closedDoor.Id);
            _behind.Clear();
            if (!walkOpens)
                _opening.Remove(closedDoor.Id);
        }
    }

    /// <summary>A closed door (one that can still be clicked) within 2 subtiles of the line from a to b, if any.</summary>
    public GameObject? ClosedDoorOnLine(Point a, Point b) => ClosedDoorOnLine(_reader.ReadObjects(), a, b, Size);

    /// <summary>Of <paramref name="objects"/>, a closed door within 2 subtiles of the line from a to b, if any (of its middle).</summary>
    // (Andariel's door is 9 subtiles wide: measured from its middle only, a Barbarian pressed against it for 11 s walking at
    // the Afflicted behind it, "closer, still out of range", and it was never opened, run3673 22:33:05-22:33:20.)
    public static GameObject? ClosedDoorOnLine(IEnumerable<GameObject> objects, Point a, Point b) => ClosedDoorOnLine(objects, a, b, null);

    /// <summary>
    /// Of <paramref name="objects"/>, a closed door within 2 subtiles of the line from a to b, if any, measured from every
    /// subtile it covers by <paramref name="size"/> (null: its middle only).
    /// </summary>
    public static GameObject? ClosedDoorOnLine(IEnumerable<GameObject> objects, Point a, Point b, Func<ObjectId, (int X, int Y)>? size)
    {
        ArgumentNullException.ThrowIfNull(objects);
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        return objects.Where(o => o.IsDoor && !LeadsOut(o) && o.IsSelectable).FirstOrDefault(o => Footprint(o, size).Any(p =>
        {
            var t = length == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / length, 0, 1);
            double px = a.X + t * dx - p.X, py = a.Y + t * dy - p.Y;
            return px * px + py * py <= 4;
        }));
    }

    /// <summary>How far <paramref name="at"/> is from the nearest subtile of <paramref name="door"/>.</summary>
    public double DistanceTo(GameObject door, Point at)
    {
        ArgumentNullException.ThrowIfNull(door);
        return Footprint(door, Size).Min(p => p.DistanceTo(at));
    }

    /// <summary>The game's objects table, for how wide each door is (null: a door is taken as one subtile).</summary>
    public GameDatabase? Data { get; init; }

    private (int X, int Y) Size(ObjectId id) =>
        Data?.Objects.TryGet(id, out var info) == true ? (info!.SizeX, info.SizeY) : (1, 1);

    // The subtiles a door covers, round its position.
    private static IEnumerable<Point> Footprint(GameObject door, Func<ObjectId, (int X, int Y)>? size)
    {
        var (w, h) = size?.Invoke(door.Class) ?? (1, 1);
        for (var y = 0; y < Math.Max(1, h); y++)
            for (var x = 0; x < Math.Max(1, w); x++)
                yield return new Point(door.Position.X + x - (w - 1) / 2, door.Position.Y + y - (h - 1) / 2);
    }
}
