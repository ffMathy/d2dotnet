using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.World;

// Moved verbatim from the SampleBot's Bot.GridHere, _grid (ILegacyCombat.KnownGrid), _liveRead, _liveLogged,
// OverlayLiveCollision and StallFlags (Bot.Walk.cs), with NearestWalkable (Bot.Quests.cs's ILegacyActQuests body), at
// stage 69 (step 1) of the architecture's migration. What changed: the level the character stands in (Bot.Player().Area, read through the
// heartbeat) is the caller's, passed in; the time of the last live read is the registered TimeProvider's (the system's,
// as DateTime.UtcNow was); the differing room's line goes through ILogger in the same words.

/// <summary>
/// The walkable grid of the player's level, made once per level, with the game's own collision of the rooms loaded
/// round them laid over it.
/// </summary>
public sealed partial class WorldGrid : IWalkableGround
{
    private readonly IActMap _maps;
    private readonly GameReader _reader;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private MapGrid? _grid;
    private DateTime _liveRead = DateTime.MinValue;
    private readonly HashSet<(AreaId, Rect)> _liveLogged = [];

    // The doors listed at the last live read, of the level of _grid.
    private readonly HashSet<Point> _doors = [];

    /// <summary>The grids of the act maps of <paramref name="maps"/>, the live collision read by <paramref name="reader"/>.</summary>
    /// <param name="maps">The act's generated map.</param>
    /// <param name="reader">Reads the game's collision of the rooms loaded round them.</param>
    /// <param name="time">The time (the system's when null).</param>
    /// <param name="logger">Where a room that differs from the map is logged.</param>
    public WorldGrid(IActMap maps, GameReader reader, TimeProvider? time = null, ILogger<WorldGrid>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(maps);
        ArgumentNullException.ThrowIfNull(reader);
        (_maps, _reader) = (maps, reader);
        _time = time ?? TimeProvider.System;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The grid made last, without reading the game (null before the first).</summary>
    public MapGrid? KnownGrid => _grid;

    /// <summary>The walkable grid of the player's level, made once per level.</summary>
    /// <param name="here">The level the character stands in.</param>
    public MapGrid GridHere(AreaId here)
    {
        var level = _maps.Act[here];
        if (_grid?.Levels[0] != level)
        {
            _grid = new MapGrid(level);
            _liveRead = DateTime.MinValue;
            _doors.Clear();
        }

        OverlayLiveCollision(_grid);
        return _grid;
    }

    /// <summary>The walkable subtile nearest <paramref name="target"/> within <paramref name="within"/> subtiles, or null.</summary>
    /// <param name="here">The level the character stands in.</param>
    /// <param name="target">The spot.</param>
    /// <param name="within">How far to look.</param>
    public Point? NearestWalkable(AreaId here, Point target, int within) => GridHere(here).NearestWalkable(target, within);

    /// <summary>
    /// The game's collision flags (hex) from one subtile to another, a subtile at a time, and of the ground within
    /// four of the first, row by row (why a walk the map holds open stalls).
    /// </summary>
    /// <param name="here">The level the character stands in.</param>
    /// <param name="from">The first subtile.</param>
    /// <param name="to">The last subtile.</param>
    public string StallFlags(AreaId here, Point from, Point to)
    {
        var grid = GridHere(here);
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        string Flags(Point p) => grid.LiveFlags(p) is { } f ? f.ToString("X", System.Globalization.CultureInfo.InvariantCulture) : "?";
        var way = string.Join(" ", Enumerable.Range(0, steps + 1)
            .Select(i => Flags(new Point(from.X + (to.X - from.X) * i / Math.Max(1, steps), from.Y + (to.Y - from.Y) * i / Math.Max(1, steps)))));
        // (A character takes up more than the subtile they stand on: 40 stalls in Lut Gholein, the Durance and the Pandemonium Fortress
        // had nothing on the line itself, 24 December 2026.)
        var ground = string.Join(" / ", Enumerable.Range(-GroundRound, 2 * GroundRound + 1)
            .Select(y => string.Join(" ", Enumerable.Range(-GroundRound, 2 * GroundRound + 1).Select(x => Flags(new Point(from.X + x, from.Y + y))))));
        return $"{way}; round them, north to south: {ground}";
    }

    // How far from its middle a door is opened on the grid, as the walk does.
    private const int DoorHalfWidth = 2;

    // How far round where the character stands the ground is told.
    private const int GroundRound = 4;

    // The game's own collision of the rooms loaded round them laid over the generated map (twice a second at most):
    // where the generator is wrong (a row of the Durance of Hate's first level the map holds open is a wall in the
    // game; the character walked into it for five minutes) the walk goes by what is really there. A room that differs is logged
    // once, with the subtiles.
    // A shut gate is a wall in it, which the walk holds open while it sees the gate. Out of sight again, its room no longer loaded, the wall
    // stayed: a fight had taken in the rooms ahead, a step back lost them, and there was "no path" through the Jail, a trip to town and on
    // by waypoint, 40 s each; run4124 00:07:12 and 00:09:08, 26 December 2026. So a door that goes out of sight is held passable then.
    private void OverlayLiveCollision(MapGrid grid)
    {
        var now = _time.GetUtcNow().UtcDateTime;
        if (now - _liveRead < TimeSpan.FromMilliseconds(500))
            return;
        _liveRead = now;
        foreach (var room in _reader.ReadRoomCollisions())
        {
            if (!grid.Levels.Any(l => l.Id == room.Area))
                continue;
            var differ = grid.Overlay(room.Bounds, room.Cells);
            if (differ.Count > 0 && _liveLogged.Add((room.Area, room.Bounds)))
                LogDiffers(_logger, differ.Count, room.Area, room.Bounds.X, room.Bounds.Y, room.Bounds.Width, room.Bounds.Height,
                    string.Join(" ", differ.Take(40).Select(p => $"{p.X},{p.Y}:{(grid.IsWalkable(p) ? "open" : "wall")}")) + (differ.Count > 40 ? " ..." : ""));
        }

        var inSight = _reader.ReadObjects().Where(o => o.IsDoor && grid.LevelAt(o.Position) is not null).Select(o => o.Position).ToHashSet();
        foreach (var gone in _doors.Where(d => !inSight.Contains(d)).ToList())
        {
            grid.Open(gone, DoorHalfWidth);
            _doors.Remove(gone);
        }

        _doors.UnionWith(inSight);
    }

    [LoggerMessage(Level = LogLevel.Information,
        Message = "The game's collision differs from the map in {Count} subtiles of {Area}'s room at {X},{Y} ({Width}x{Height}): {Subtiles}")]
    private static partial void LogDiffers(ILogger logger, int count, AreaId area, int x, int y, int width, int height, string subtiles);
}
