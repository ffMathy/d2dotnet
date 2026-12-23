// The raw reverse-engineering probes that only read (stage 67 of the architecture's migration): the SampleBot's D2_UI_FLAGS
// (--ui-flags), --walls, D2_WARPS, D2_MERCS, D2_CURSOR, D2_QUESTS, D2_COLL, D2_LEVELS, D2_LEVELSCAN, D2_ROOM2 and
// D2_ROOM, moved verbatim from Program.cs (GoalHost.Run.cs at stage 65) with their comments, as `d2dotnet re ...`. What
// they read of the SampleBot's Bot (its Act, GridHere and Player, and --walls' screenshot) is the LiveGame's; the console
// is the context's output. They attach without a hook and send nothing, so they run beside a playing bot. The raw probes
// that sent input (D2_MOVE, D2_POTSTAT...) were the SampleBot's own until stage 69 deleted them.
using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Tools.Commands;

/// <summary><c>d2dotnet re ui-flags</c> (was D2_UI_FLAGS=1 and the SampleBot's --ui-flags).</summary>
public sealed class UiFlagsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re ui-flags";

    /// <inheritdoc />
    public override string Usage => ": the non-zero bytes of the panel flags (open a panel, run it, close it, run it again)";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process) = (game.Reader, game.Process);
        // The non-zero bytes of the panel flags (from 0x14 before the UI offset), to find a panel's flag: open it, run this,
        // close it, run it again.
        var flags = process.ReadBytes(unchecked(process.ModuleBaseAddress + reader.Offsets.UI - 0x14), 0x40);
        context.Output.WriteLine(string.Join(" ", flags.Select((b, i) => (b, i)).Where(x => x.b != 0).Select(x => $"0x{x.i:X2}={x.b}")));
        return 0;
    }
}

/// <summary><c>d2dotnet re walls</c> (was the SampleBot's --walls).</summary>
public sealed class WallsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re walls";

    /// <inheritdoc />
    public override string Usage => ": the collision flags round them, a character a subtile, the level's flag counts, and a screenshot";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // The collision flags around the player, a character per subtile (hex of the low nibble, '.' for 0, ' ' uncovered;
        // '@' the player, 'm' monsters), the counts of each flag value in the level, and a screenshot to compare with.
        var player = reader.ReadMainPlayer()!;
        var level = game.Act[player.Area];
        var map = level.Collision!;
        var local = level.ToLocal(player.Position);
        var monsters = reader.ReadMonsters().Where(m => m.IsEnemy).Select(m => level.ToLocal(m.Position)).ToHashSet();
        output.WriteLine($"{player.Area} at {player.Position} (local {local}); flag values in the level:");
        foreach (var group in map.Cells.ToArray().GroupBy(c => c).OrderBy(g => g.Key))
            output.WriteLine($"  0x{group.Key:X4}: {group.Count()}");
        for (var y = local.Y - 25; y <= local.Y + 25; y++)
        {
            var line = new System.Text.StringBuilder();
            for (var x = local.X - 40; x <= local.X + 40; x++)
            {
                var p = new Point(x, y);
                line.Append(p == local ? '@' : monsters.Contains(p) ? 'm'
                    : x < 0 || y < 0 || x >= map.Width || y >= map.Height || map[x, y] == CollisionMap.Uncovered ? ' '
                    : map[x, y] == 0 ? '.' : "0123456789ABCDEF"[map[x, y] & 0xF]);
            }

            output.WriteLine(line);
        }

        game.Screenshot("walls", output);
        return 0;
    }
}

/// <summary><c>d2dotnet re warps</c> (was D2_WARPS=1).</summary>
public sealed class WarpsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re warps";

    /// <inheritdoc />
    public override string Usage => ": the warps the game has loaded, and the level's exits as the map has them";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // The warps (tile units) the game has loaded, and the level's exits as the map has them.
        var me = reader.ReadMainPlayer()!;
        var level = game.Act[me.Area];
        output.WriteLine($"{me.Area} at {me.Position}; map exits: {string.Join("; ", level.Exits.Select(e => $"{e.Destination} at {level.ToWorld(e.Position)}"))}");
        foreach (var warp in reader.ReadWarps())
            output.WriteLine($"  warp {warp.Id.Value} class {warp.Class} at {warp.Position} ({me.Position.DistanceTo(warp.Position):F0} away)");
        return 0;
    }
}

/// <summary><c>d2dotnet re mercs</c> (was D2_MERCS=1).</summary>
public sealed class MercsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re mercs";

    /// <inheritdoc />
    public override string Usage => ": every hireling the reader lists, and who owns the items worn by someone else than them";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // Every hireling-class monster the reader lists, and who owns the items worn by someone other than the player.
        foreach (var m in reader.ReadMonsters().Where(m => m.IsMercenary))
            output.WriteLine($"Hireling {m.Class} id {m.Id.Value} at {m.Position}: life {m.GetStat(StatId.Life)}, level {m.GetStat(StatId.Level)}, experience {m.GetStat(StatId.Experience)}, skills {string.Join(", ", reader.ReadSkillsOf(m.Id).Select(s => $"{s.Key} {s.Value.Level}"))}");
        var mainId = game.Player().Id.Value;
        foreach (var u in reader.ReadItemUnits().Where(u => u.Where == 1 && u.Owner != mainId))
            output.WriteLine($"Worn by {u.Owner}: {u}");
        output.WriteLine($"Mercenary-located items: [{string.Join(", ", reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Mercenary).Select(i => $"{i.Quality} {i.Class}"))}]");
        return 0;
    }
}

/// <summary><c>d2dotnet re cursor</c> (was D2_CURSOR=1).</summary>
public sealed class CursorProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re cursor";

    /// <inheritdoc />
    public override string Usage => ": the pointers of their inventory record that lead to an item unit (the one held on the cursor among them)";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // The main player's inventory record (unit +0x90): every pointer in its first 0x100 bytes that leads to an item
        // unit, to find the one to the item held on the cursor.
        var unit = reader.ReadPlayers().First(p => p.IsMainPlayer);
        var inventory = process.ReadPointer(unchecked(unit.Address + 0x90));
        output.WriteLine($"Inventory record at 0x{inventory:X}, signature 0x{process.ReadUInt32(inventory):X8}.");
        for (var o = 0; o < 0x100; o += 8)
        {
            var ptr = process.ReadPointer(unchecked(inventory + (nuint)o));
            if (ptr < 0x10000 || ptr > 0x7FFFFFFFFFFF)
            {
                output.WriteLine($"  +0x{o:X2}: 0x{ptr:X}");
                continue;
            }

            uint type = 99, cls = 0, id = 0, mode = 0;
            try
            {
                type = process.ReadUInt32(ptr);
                cls = process.ReadUInt32(ptr + 4);
                id = process.ReadUInt32(ptr + 8);
                mode = process.ReadUInt32(ptr + 0xC);
            }
            catch (Exception error) when (error is not D2Dotnet.Automation.World.AutomationInterruptedException)
            {
            }

            output.WriteLine($"  +0x{o:X2}: 0x{ptr:X} -> type {type}{(type == 4 ? $" item {(ItemId)cls} id {id} mode {mode}" : "")}");
        }

        return 0;
    }
}

/// <summary><c>d2dotnet re quests</c> (was D2_QUESTS=1).</summary>
public sealed class QuestsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re quests";

    /// <inheritdoc />
    public override string Usage => ": every quest's status flags as the game has them";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        // Every quest's status flags as the game has them.
        foreach (var (quest, status) in game.Reader.ReadQuests())
            context.Output.WriteLine($"  {quest}: {status} (0x{(ushort)status:X4})");
        return 0;
    }
}

/// <summary><c>d2dotnet re collision</c> (was D2_COLL=1).</summary>
public sealed class CollisionProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re collision";

    /// <inheritdoc />
    public override string Usage => ": the loaded rooms' collision against the generated map, per room, where they differ on walking";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, output) = (game.Reader, context.Output);
        // The game's collision of the loaded rooms against the generated map: cells where they differ on walking (0x01),
        // per room, and the first few of them.
        var grid = game.GridHere();
        foreach (var room in reader.ReadRoomCollisions())
        {
            var differ = new List<string>();
            var cells = 0;
            for (var y = room.Bounds.Y; y < room.Bounds.Bottom; y++)
            {
                for (var x = room.Bounds.X; x < room.Bounds.Right; x++)
                {
                    var p = new Point(x, y);
                    var open = (room[p] & 1) == 0;
                    cells++;
                    if (open != grid.IsWalkable(p))
                        differ.Add($"{x},{y} game {room[p]:X4} map {(grid.IsWalkable(p) ? "open" : "wall")}");
                }
            }

            output.WriteLine($"{room.Area} {room.Bounds.X},{room.Bounds.Y} {room.Bounds.Width}x{room.Bounds.Height}: {differ.Count} of {cells} differ{(differ.Count > 0 ? ": " + string.Join("; ", differ.Take(8)) : "")}");
        }

        return 0;
    }
}

/// <summary><c>d2dotnet re levels</c> (was D2_LEVELS=1).</summary>
public sealed class LevelsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re levels";

    /// <inheritdoc />
    public override string Usage => ": pointers to level structs in their level and the act misc, and the levels' chain";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // Pointers to level structs (an id at +0x1F8 between 1 and 136, and a first room at +0x10) in the player's level
        // and in the act misc; then the list walked through each candidate next pointer.
        var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
        var room2 = process.ReadPointer(process.ReadPointer(process.ReadPointer(me.Address + 0x38) + 0x20) + 0x18);
        var levelPtr = process.ReadPointer(room2 + 0x90);
        var actMisc = process.ReadPointer(process.ReadPointer(me.Address + 0x20) + 0x70);
        bool LooksLikeLevel(nuint l) => l > 0x10000 && l < 0x7FFFFFFFFFFF && process.ReadUInt32(l + 0x1F8) is > 0 and < 137;
        foreach (var (name, baseAddr, size) in new[] { ("level", levelPtr, 0x400), ("actmisc", actMisc, 0x1000) })
        {
            for (nuint off = 0; off < (nuint)size; off += 8)
            {
                var ptr = process.ReadPointer(baseAddr + off);
                if (ptr != levelPtr && LooksLikeLevel(ptr))
                    output.WriteLine($"  {name} +0x{off:X}: level {process.ReadUInt32(ptr + 0x1F8)}");
            }
        }

        var firstLevel = process.ReadPointer(actMisc + 0x868);
        for (nuint off = 0; off < 0x400; off += 8)
        {
            var ptr = process.ReadPointer(firstLevel + off);
            if (LooksLikeLevel(ptr))
                output.WriteLine($"  first level +0x{off:X}: level {(AreaId)process.ReadUInt32(ptr + 0x1F8)}");
        }

        var chain = new List<string>();
        for (var l = process.ReadPointer(actMisc + 0x868); LooksLikeLevel(l) && chain.Count < 200; l = process.ReadPointer(l + 0x1B8))
            chain.Add($"{(AreaId)process.ReadUInt32(l + 0x1F8)}{(LooksLikeLevel(process.ReadPointer(l + 0x10)) ? "" : process.ReadPointer(l + 0x10) == 0 ? "(no rooms)" : "")}");
        output.WriteLine($"chain: {string.Join(" ", chain)}");

        return 0;
    }
}

/// <summary><c>d2dotnet re level-rooms</c> (was D2_LEVELSCAN=1).</summary>
public sealed class LevelRoomsProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re level-rooms";

    /// <inheritdoc />
    public override string Usage => ": pointers in their level and their map room to things shaped like a map room, and the rooms' lists";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // The player's level (room2 +0x90): pointers in its first 0x400 bytes to something shaped like a map room (tile
        // position and size at +0x60/+0x68 inside the level's bounds); and in their room2, pointers to other such rooms.
        var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
        var room1 = process.ReadPointer(process.ReadPointer(me.Address + 0x38) + 0x20);
        var room2 = process.ReadPointer(room1 + 0x18);
        var levelPtr = process.ReadPointer(room2 + 0x90);
        var bounds = game.Act[me.Area].Bounds;
        bool LooksLikeRoom(nuint r)
        {
            if (r < 0x10000 || r > 0x7FFFFFFFFFFF)
                return false;
            int x = (int)process.ReadUInt32(r + 0x60), y = (int)process.ReadUInt32(r + 0x64);
            int w = (int)process.ReadUInt32(r + 0x68), h = (int)process.ReadUInt32(r + 0x6C);
            return bounds.Contains(x, y) && w is > 0 and <= 64 && h is > 0 and <= 64;
        }

        output.WriteLine($"level 0x{levelPtr:X} (id {process.ReadUInt32(levelPtr + 0x1F8)}), room2 0x{room2:X}");
        for (nuint off = 0; off < 0x400; off += 8)
        {
            var ptr = process.ReadPointer(levelPtr + off);
            if (LooksLikeRoom(ptr))
                output.WriteLine($"  level +0x{off:X}: room at {process.ReadUInt32(ptr + 0x60)},{process.ReadUInt32(ptr + 0x64)}");
        }

        for (nuint off = 0; off < 0x100; off += 8)
        {
            var ptr = process.ReadPointer(room2 + off);
            if (LooksLikeRoom(ptr))
                output.WriteLine($"  room2 +0x{off:X}: room at {process.ReadUInt32(ptr + 0x60)},{process.ReadUInt32(ptr + 0x64)}");
        }

        foreach (nuint next in new nuint[] { 0x38, 0x48 })
        {
            var walk = new List<string>();
            for (var r = process.ReadPointer(levelPtr + 0x10); LooksLikeRoom(r) && walk.Count < 80; r = process.ReadPointer(r + next))
                walk.Add($"{process.ReadUInt32(r + 0x60)},{process.ReadUInt32(r + 0x64)}");
            output.WriteLine($"  next +0x{next:X}: {walk.Count} rooms: {string.Join(" ", walk.Take(8))}");
        }

        return 0;
    }
}

/// <summary><c>d2dotnet re room2</c> (was D2_ROOM2=1).</summary>
public sealed class Room2Probe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re room2";

    /// <inheritdoc />
    public override string Usage => ": their map room's first bytes and where its pointers lead (the preset data)";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // The main player's map room (room1 +0x18): its first 0x100 bytes as ints, and for each pointer in it the first
        // 8 ints it points to (looking for the preset data: lvlprest row, file).
        var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
        var room1 = process.ReadPointer(process.ReadPointer(me.Address + 0x38) + 0x20);
        var room2 = process.ReadPointer(room1 + 0x18);
        output.WriteLine($"player at {me.Position}, room2 0x{room2:X}");
        for (nuint off = 0; off < 0x100; off += 8)
        {
            var lo = (int)process.ReadUInt32(room2 + off);
            var hi = (int)process.ReadUInt32(room2 + off + 4);
            var ptr = process.ReadPointer(room2 + off);
            var target = ptr > 0x10000 && ptr < 0x7FFFFFFFFFFF
                ? string.Join(" ", Enumerable.Range(0, 8).Select(i => (int)process.ReadUInt32(ptr + (nuint)(i * 4))))
                : "";
            output.WriteLine($"  +0x{off:X2}: {lo} {hi}   {target}");
        }

        var preset = process.ReadPointer(room2 + 0x40);
        var map = process.ReadPointer(preset + 8);
        output.WriteLine($"preset data: {string.Join(" ", Enumerable.Range(0, 8).Select(i => (int)process.ReadUInt32(preset + (nuint)(i * 4))))}");
        output.WriteLine($"its map: {string.Join(" ", Enumerable.Range(0, 16).Select(i => (int)process.ReadUInt32(map + (nuint)(i * 4))))}");
        return 0;
    }
}

/// <summary><c>d2dotnet re room</c> (was D2_ROOM=1).</summary>
public sealed class RoomProbe : LiveProbeCommand
{
    /// <inheritdoc />
    public override string Name => "re room";

    /// <inheritdoc />
    public override string Usage => ": the pointers of their room whose target holds their position as (x, y, width, height)";

    /// <inheritdoc />
    protected override int Probe(DiagnosticContext context, LiveGame game, DiagnosticArguments arguments)
    {
        var (reader, process, output) = (game.Reader, game.Process, context.Output);
        // Room1 of the main player (unit +0x38 path, +0x20 room): each pointer in its first 0x100 bytes whose target starts
        // with four ints that hold the player's subtile position as (x, y, width, height).
        var me = reader.ReadPlayers().First(p => p.IsMainPlayer);
        var path = process.ReadPointer(me.Address + 0x38);
        var room1 = process.ReadPointer(path + 0x20);
        output.WriteLine($"player at {me.Position}, room1 0x{room1:X}");
        for (nuint off = 0; off < 0x100; off += 8)
        {
            var ptr = process.ReadPointer(room1 + off);
            if (ptr < 0x10000)
                continue;
            var ints = Enumerable.Range(0, 12).Select(i => (int)process.ReadUInt32(ptr + (nuint)(i * 4))).ToArray();
            var hit = ints[0] <= me.Position.X && me.Position.X < ints[0] + ints[2] && ints[1] <= me.Position.Y && me.Position.Y < ints[1] + ints[3];
            output.WriteLine($"  +0x{off:X2} -> 0x{ptr:X}: {string.Join(" ", ints)}{(hit ? "   <== holds the player" : "")}");
        }

        return 0;
    }
}
