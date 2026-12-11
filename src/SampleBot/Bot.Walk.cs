using D2Dotnet;
using D2Dotnet.Automation.Movement;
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

    // Where she stood on her way while exploring a level (each step of a walk), for the rooms passed through; null otherwise.
    private List<Point>? _passed;

    // How near the middle of a room she has to come for it to count as looked at (its monsters read from the game).
    private const int RoomSeenWithin = 35;

    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    public void ExploreLevel(Func<bool>? until = null)
    {
        var level = Act[Player().Area];
        var grid = new MapGrid(level);
        if (!grid.IsWalkable(Player().Position) && grid.NearestWalkable(Player().Position, 5) is null)
            throw new BotStopped($"The player at {Player().Position} is not on the generated {level.Id}: the map does not match the game.");

        var rooms = level.Rooms
            .Select(r => grid.NearestWalkable(level.ToWorld(RoomCentre(level, r)), 25))
            .OfType<Point>()
            .Where(p => grid.FindPath(Player().Position, p) is not null)
            .ToList();
        var visited = new HashSet<int>();
        _passed = [];
        var quietRooms = 0;
        DateTime? roomDone = null;
        while (visited.Count < rooms.Count && until?.Invoke() != true)
        {
            // While levelling, 15 rooms in a row without a monster in sight: this game's monsters here are dead.
            if (until is not null && quietRooms >= 15)
            {
                Log($"{level.Id}: no monster in the last {quietRooms} rooms; it looks cleared.");
                break;
            }

            if (roomDone is { } done && (DateTime.UtcNow - done).TotalMilliseconds > 100)
                Log($"Slow: {(DateTime.UtcNow - done).TotalMilliseconds:F0} ms between two rooms.");
            var here = Player().Position;
            // A room is not for walking into: it is a place monsters may be, and the game holds the monsters of the rooms
            // round her (read up to 70 off). Every room she passed within 35 of the middle of (on the way to another, or
            // arrived at) is looked at: what was in it was seen, and gone after (the walk to the nearest seen monster
            // below). Walking to the middle of each one made a zigzag of the whole level.
            _passed.Add(here);
            var passedBy = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i) && _passed.Any(p => p.DistanceTo(rooms[i]) <= RoomSeenWithin)).ToList();
            visited.UnionWith(passedBy);
            _passed.Clear();
            if (visited.Count >= rooms.Count)
                break;
            // Monsters in sight beyond the fight's reach (the game holds those within a few rooms of her): the room by the
            // nearest of them next, not the nearest room (every room of Tal Rasha's tomb was walked while farming). The
            // walk there fights them on the way.
            var unvisited = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i)).ToList();
            var seen = Enemies(here, 70).Where(m => here.DistanceTo(m.Position) > FightRange).MinBy(m => here.DistanceTo(m.Position));
            var next = seen is not null
                ? unvisited.MinBy(i => seen.Position.DistanceTo(rooms[i]))
                : unvisited.MinBy(i => here.DistanceTo(rooms[i]));
            Log($"{level.Id}: room {visited.Count + 1} of {rooms.Count}{(seen is not null ? $" (towards {seen.Class}, {here.DistanceTo(seen.Position):F0} away)" : "")}.");
            TownChores.CheckMercenaryKind(this);
            try
            {
                WalkTo(grid, rooms[next], arriveWithin: 8, fight: true, until: until);
            }
            catch (Stuck stuck)
            {
                Log($"{stuck.Message} Skipping the room.");
            }

            roomDone = DateTime.UtcNow;

            // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
            if (LowestDurability() < 0.15 && !Retreating && DateTime.UtcNow > _nextRepairTrip
                && reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() >= 200 && RepairsAffordable())
            {
                _nextRepairTrip = DateTime.UtcNow.AddMinutes(10);
                throw new NeedTown($"Equipment is nearly broken ({LowestDurability():P0} durability left): to town for repairs.");
            }
            quietRooms = Enemies(Player().Position, 35).Any() ? 0 : quietRooms + 1;
            here = Player().Position;
            for (var i = 0; i < rooms.Count; i++)
            {
                if (here.DistanceTo(rooms[i]) <= RoomSeenWithin)
                    visited.Add(i);
            }

            visited.Add(next);
        }

        _passed = null;
        if (until?.Invoke() != true)
            FightNearby(range: 30);
    }

    public static Point RoomCentre(MapLevel level, MapRoom room) => new(
        (room.Bounds.X - level.Bounds.X) * MapLevel.SubtilesPerTile + room.Bounds.Width * MapLevel.SubtilesPerTile / 2,
        (room.Bounds.Y - level.Bounds.Y) * MapLevel.SubtilesPerTile + room.Bounds.Height * MapLevel.SubtilesPerTile / 2);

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
