using D2Dotnet;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // ---- Moving ----

    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    public string Describe(Point at)
    {
        try
        {
            if (reader.ReadMonsters().Where(m => m.Position.DistanceTo(at) <= 4).MinBy(m => m.Position.DistanceTo(at)) is { } who)
                return who.IsFriendlyNpc ? who.Class.ToString()
                    : who.IsMercenary ? "her mercenary"
                    : $"{(who.Type == MonsterType.Normal ? "" : who.Type + " ")}{who.Class}";
            if (reader.ReadObjects().Where(o => o.Position.DistanceTo(at) <= 4).MinBy(o => o.Position.DistanceTo(at)) is { } thing)
                return $"the {thing.Class}";
            if (reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(at) <= 3)
                    .MinBy(i => i.Position.DistanceTo(at)) is { } item)
                return item.Class == ItemId.Gold ? "gold on the ground" : $"a {item.Quality} {item.Class} on the ground";
            // The map: a way to another level, an NPC's or object's place, near the spot or else the nearest named one.
            var me = reader.ReadMainPlayer();
            if (me is not null && Act.Levels.FirstOrDefault(l => l.Id == me.Area) is { } level)
            {
                var named = level.Exits.Select(e => (Name: $"the way to {e.Destination}", e.Position))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Npc && Enum.IsDefined((MonsterId)p.ClassId))
                        .Select(p => (Name: ((MonsterId)p.ClassId).ToString(), p.Position)))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object && Enum.IsDefined((ObjectId)p.ClassId))
                        .Select(p => (Name: $"the {(ObjectId)p.ClassId}", p.Position)))
                    .MinBy(n => n.Position.DistanceTo(at));
                if (named.Name is { } name)
                    return named.Position.DistanceTo(at) <= 8 ? name
                        : named.Position.DistanceTo(at) <= 30 ? $"a spot near {name}"
                        : $"on through {me.Area}";
            }

            if (me is not null)
                return $"on through {me.Area}";
        }
        catch (Exception e) when (e is not BotStopped)
        {
        }

        return "a spot ahead";
    }

    /// <summary>Walks along a path to <paramref name="target"/>, a few subtiles at a time, fighting on the way when asked.</summary>
    // (Stage 30 of docs/architecture.md: WalkTo and WalkToCore, with MonstersOnWay and Danger, moved verbatim to the
    // library's Navigation.Walker, the chores at each step to its interjections; a forwarder until stage 69.)
    public void WalkTo(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null) =>
        Walker.WalkTo(grid, target, arriveWithin, fight, until, what);

    /// <summary>Where <see cref="WalkTo"/> is taking her now; null when she is not on her way anywhere.</summary>
    public Point? WalkingTo => Walker.WalkingTo;

    /// <summary>Subtiles in a tile: how far ahead on the path each move aims.</summary>
    // (Stage 28 of docs/architecture.md: the WalkMobility's.)
    public const int TileSubtiles = WalkMobility.TileSubtiles;

    /// <summary>
    /// Walks along <paramref name="path"/> (from the player) to its point <paramref name="upTo"/> steps on: every move
    /// aims one tile ahead of where the player is on the path, so the character keeps to the path (round corners and
    /// walls as the search found it) instead of the game's own way to a farther point. True when it got there, or at
    /// least nearer, within 2.5 seconds.
    /// </summary>
    // (Stage 28: moved verbatim to the library's WalkMobility; a forwarder until stage 69.)
    public bool FollowPath(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt = null) => Walking.FollowPath(path, upTo, interrupt);

    // (Stage 28: moved verbatim to the library's WalkMobility; a forwarder until stage 69.)
    public bool MoveTo(Point point) => Walking.MoveTo(point);

    // ---- Exploring ----

    // (Stage 31 of docs/architecture.md: ExploreLevel and RoomCentre, with the spots passed on the way (_passed), moved
    // verbatim to the library's Navigation.LevelExplorer; forwarders until stage 69.)
    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    public void ExploreLevel(Func<bool>? until = null) => Explorer.Explore(until);

    public static Point RoomCentre(MapLevel level, MapRoom room) => LevelExplorer.RoomCentre(level, room);

    /// <summary>The walkable grid of the player's level, made once per level.</summary>
    public MapGrid GridHere()
    {
        var level = Act[Player().Area];
        if (_grid?.Levels[0] != level)
        {
            _grid = new MapGrid(level);
            _liveRead = DateTime.MinValue;
        }

        OverlayLiveCollision(_grid);
        return _grid;
    }

    // What the game makes of the bot's input while a walk stalls (mode 5 for 40 s after a swap, every move key ignored
    // until a new game, cause not yet known): its reads of the cursor and keys since the step began, what it hovers,
    // whether the aim reaches it (a town NPC near her peeked at), the move key, the window.
    private string StallInput(MainPlayer player, (int Cursor, int KeyState, int AsyncKeyState, int CursorInfo, int MessagePos, int KeyboardState, int RawInput)? callsAtStart)
    {
        var hover = reader.ReadHover();
        var npc = reader.ReadMonsters().Where(m => player.Position.DistanceTo(m.Position) is > 2 and < 16)
            .OrderBy(m => player.Position.DistanceTo(m.Position)).FirstOrDefault();
        var peeked = npc is null ? "no unit near to peek at"
            : input.Peek(Aim(player.Position, npc.Position, window.AimHeight), reader.ReadHover) is { } h
                ? $"peeking at {npc.Class} {npc.Id} hovers {h.Type} {h.Id}{(h.Id == npc.Id ? " (it)" : " (not it)")}"
                : $"peeking at {npc.Class} {npc.Id} hovers nothing";
        var reads = hook is { } installed && callsAtStart is { } was && installed.Calls() is var now
            ? $"the game's reads since the step began: cursor {now.Cursor - was.Cursor}, cursor info {now.CursorInfo - was.CursorInfo}, "
              + $"message pos {now.MessagePos - was.MessagePos}, key state {now.KeyState - was.KeyState}, async key state "
              + $"{now.AsyncKeyState - was.AsyncKeyState}, keyboard state {now.KeyboardState - was.KeyboardState}, raw input "
              + $"{now.RawInput - was.RawInput}; aim told {installed.AimOn}"
            : "no hook";
        return $"{reads}; hovered "
               + $"{(hover is { } it ? $"{it.Type} {it.Id}" : "nothing")}; {peeked}; force move key 0x{KeyOf(Keys.ForceMove):X2}; "
               + $"window foreground {Interop.GetForegroundWindow() == window.Handle}, minimized {Interop.IsIconic(window.Handle)}, "
               + $"client {window.ClientArea()}";
    }

    // The game's collision flags (hex) from one subtile to another, a subtile at a time (why a walk the map holds open
    // stalls).
    private string StallFlags(Point from, Point to)
    {
        var grid = GridHere();
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        return string.Join(" ", Enumerable.Range(0, steps + 1)
            .Select(i => new Point(from.X + (to.X - from.X) * i / Math.Max(1, steps), from.Y + (to.Y - from.Y) * i / Math.Max(1, steps)))
            .Select(p => grid.LiveFlags(p) is { } f ? f.ToString("X") : "?"));
    }

    private MapGrid? _grid;
    private DateTime _liveRead = DateTime.MinValue;
    private readonly HashSet<(AreaId, Rect)> _liveLogged = [];

    // The game's own collision of the rooms loaded round her laid over the generated map (twice a second at most):
    // where the generator is wrong (a row of the Durance of Hate's first level the map holds open is a wall in the
    // game; she walked into it for five minutes) the walk goes by what is really there. A room that differs is logged
    // once, with the subtiles.
    private void OverlayLiveCollision(MapGrid grid)
    {
        if (DateTime.UtcNow - _liveRead < TimeSpan.FromMilliseconds(500))
            return;
        _liveRead = DateTime.UtcNow;
        foreach (var room in reader.ReadRoomCollisions())
        {
            if (!grid.Levels.Any(l => l.Id == room.Area))
                continue;
            var differ = grid.Overlay(room.Bounds, room.Cells);
            if (differ.Count > 0 && _liveLogged.Add((room.Area, room.Bounds)))
                Log($"The game's collision differs from the map in {differ.Count} subtiles of {room.Area}'s room at {room.Bounds.X},{room.Bounds.Y} ({room.Bounds.Width}x{room.Bounds.Height}): " +
                    string.Join(" ", differ.Take(40).Select(p => $"{p.X},{p.Y}:{(grid.IsWalkable(p) ? "open" : "wall")}")) + (differ.Count > 40 ? " ..." : ""));
        }
    }

    // How far a monster coming at her along the way is fought from, in subtiles (further than FightRange).
    private const int OncomingRange = 25;

    // Where each monster near her was seen last, for telling which come at her.
    private readonly Dictionary<UnitId, (Point At, DateTime When)> _lastSeenAt = [];

    /// <summary>
    /// The monsters within <see cref="OncomingRange"/> ahead of her on the way to <paramref name="target"/> (within 45°
    /// of where the path leads 10 steps on, or within 5 of the path's next 40 points) that are coming at her (moved a
    /// subtile or more towards her since last seen, in the last 3 s), or ahead and already within 12.
    /// </summary>
    private List<Monster> Oncoming(Point me, Point target, IReadOnlyList<Point>? path)
    {
        var now = DateTime.UtcNow;
        var ahead = path is { Count: > 0 } ? path[Math.Min(10, path.Count - 1)] : target;
        double ax = ahead.X - me.X, ay = ahead.Y - me.Y;
        var aheadLength = Math.Sqrt(ax * ax + ay * ay);
        var next = path?.Take(40).ToList() ?? [];
        var found = new List<Monster>();
        foreach (var m in Enemies(me, OncomingRange))
        {
            double mx = m.Position.X - me.X, my = m.Position.Y - me.Y;
            var distance = Math.Sqrt(mx * mx + my * my);
            var inFront = (aheadLength >= 1 && distance >= 1 && (mx * ax + my * ay) / (distance * aheadLength) >= Math.Cos(Math.PI / 4))
                          || next.Any(p => p.DistanceTo(m.Position) <= 5);
            var coming = _lastSeenAt.TryGetValue(m.Id, out var was) && now - was.When < TimeSpan.FromSeconds(3)
                         && was.At.DistanceTo(m.Position) >= 1
                         && (m.Position.X - was.At.X) * -mx + (m.Position.Y - was.At.Y) * -my > 0;
            if (!_lastSeenAt.TryGetValue(m.Id, out var last) || now - last.When > TimeSpan.FromSeconds(0.4))
                _lastSeenAt[m.Id] = (m.Position, now);
            if (inFront && (coming || distance <= 12))
                found.Add(m);
        }

        if (_lastSeenAt.Count > 300)
        {
            foreach (var old in _lastSeenAt.Where(kv => now - kv.Value.When > TimeSpan.FromSeconds(10)).Select(kv => kv.Key).ToList())
                _lastSeenAt.Remove(old);
        }

        return found;
    }

    /// <summary>
    /// Goes to the spot as a traveller (by teleport where she can, past the packs; fighting only what hems her in), for
    /// a boss whose place the level gives.
    /// </summary>
    public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        var outer = _travelling;
        _travelling = true;
        try
        {
            WalkTo(GridHere(), target, arriveWithin, fight: true, until);
        }
        finally
        {
            _travelling = outer;
        }
    }
}
