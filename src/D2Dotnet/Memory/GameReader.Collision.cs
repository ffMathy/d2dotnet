using D2Dotnet.Game;

namespace D2Dotnet.Memory;

/// <summary>
/// One room's collision as the running game holds it: the room's place in world subtiles and its flag words, row by
/// row (the same <c>COLLIDE_*</c> flags as <see cref="Maps.CollisionMap"/>).
/// </summary>
/// <param name="Area">The level the room belongs to.</param>
/// <param name="Bounds">The room, in world subtiles.</param>
/// <param name="Cells">The flags, row by row (<see cref="Rect.Width"/> × <see cref="Rect.Height"/>).</param>
public sealed record RoomCollision(AreaId Area, Rect Bounds, ushort[] Cells)
{
    /// <summary>The flags at a world subtile inside <see cref="Bounds"/>.</summary>
    public ushort this[Point world] => Cells[(world.Y - Bounds.Y) * Bounds.Width + (world.X - Bounds.X)];
}

/// <summary>
/// One room of the player's level as the running game generated it (all the level's rooms exist while the character is in it,
/// loaded or not).
/// </summary>
/// <param name="Bounds">The room, in world tiles.</param>
/// <param name="PresetType">The room's preset type: 2 for a room of a preset (DS1) map.</param>
/// <param name="LevelPreset">For a room of a preset map: its lvlprest.txt row; -1 otherwise.</param>
/// <param name="MapFile">For a room of a preset map: which of the row's files the game built it from; -1 otherwise.</param>
public sealed record LevelRoom(Rect Bounds, int PresetType, int LevelPreset, int MapFile);

public sealed partial class GameReader
{
    // The player's active room (path +0x20) and the rooms the game has loaded round it. Observed in a running game
    // (Reign of the Warlock): room +0x00 points to the array of nearby rooms (the room itself among them) and +0x40
    // holds their count; room +0x18 is the room's map room (its level at +0x90, the level id at +0x1F8); room +0x38
    // points to the collision grid: the room's subtile x, y, width, height (4 ints), its tile x, y, width, height, and
    // at +0x20 the pointer to width × height 16-bit flag words.
    internal const nuint RoomsNearOffset = 0x00;
    internal const nuint RoomsNearCountOffset = 0x40;
    internal const nuint RoomCollisionOffset = 0x38;
    internal const nuint CollisionCellsOffset = 0x20;

    // A map room (room1 +0x18): +0x40 its type data (for a preset room: the lvlprest row, then at +0x08 its map, whose
    // second int is the file picked), +0x48 the level's next map room, +0x60 tile x, y, +0x68 width, height, +0x74 the
    // preset type, +0x90 its level. A level: +0x10 its first map room, +0x1F8 its id. Observed in a running game
    // (Reign of the Warlock): Kurast Docks' 48 rooms walked in the generator's order, each with the generator's row.
    internal const nuint RoomDataOffset = 0x40;
    internal const nuint RoomNextOffset = 0x48;
    internal const nuint RoomTilesOffset = 0x60;
    internal const nuint RoomPresetTypeOffset = 0x74;
    internal const nuint LevelFirstRoomOffset = 0x10;

    /// <summary>
    /// The collision of the rooms the game has loaded round the main player (the room the character stands in and its
    /// neighbours), as the game holds it: what is really in the way there, whatever the generated map says. Empty when
    /// not in a game.
    /// </summary>
    public IReadOnlyList<RoomCollision> ReadRoomCollisions() => Source is { } source ? source.Read<IReadOnlyList<RoomCollision>>("RoomCollisions") : Observed("RoomCollisions", ReadRoomCollisionsCore());

    private IReadOnlyList<RoomCollision> ReadRoomCollisionsCore()
    {
        var rooms = new List<RoomCollision>();
        if (ReadPlayers(null).FirstOrDefault(p => p.IsMainPlayer) is not { } player)
            return rooms;
        unchecked
        {
            var path = Process.ReadPointer(player.Address + 0x38);
            var room = Process.ReadPointer(path + 0x20);
            if (room == 0)
                return rooms;
            var near = Process.ReadPointer(room + RoomsNearOffset);
            var count = (int)Process.ReadUInt32(room + RoomsNearCountOffset);
            if (near == 0 || count is <= 0 or > 64)
                return rooms;
            for (var i = 0; i < count; i++)
            {
                var other = Process.ReadPointer(near + (nuint)(i * 8));
                if (other != 0 && ReadRoomCollision(other) is { } collision)
                    rooms.Add(collision);
            }
        }

        return rooms;
    }

    private RoomCollision? ReadRoomCollision(nuint room)
    {
        unchecked
        {
            var grid = Process.ReadPointer(room + RoomCollisionOffset);
            if (grid == 0)
                return null;
            var header = Process.ReadBytes(grid, 16);
            int x = BitConverter.ToInt32(header, 0), y = BitConverter.ToInt32(header, 4);
            int width = BitConverter.ToInt32(header, 8), height = BitConverter.ToInt32(header, 12);
            if (width is <= 0 or > 1000 || height is <= 0 or > 1000)
                return null;
            var cells = Process.ReadPointer(grid + CollisionCellsOffset);
            if (cells == 0)
                return null;
            var bytes = Process.ReadBytes(cells, width * height * 2);
            var words = new ushort[width * height];
            Buffer.BlockCopy(bytes, 0, words, 0, bytes.Length);
            var room2 = Process.ReadPointer(room + 0x18);
            var level = room2 == 0 ? 0 : Process.ReadPointer(room2 + 0x90);
            var area = level == 0 ? AreaId.None : (AreaId)Process.ReadUInt32(level + 0x1F8);
            return new RoomCollision(area, new Rect(x, y, width, height), words);
        }
    }

    /// <summary>
    /// The rooms of the main player's level as the game generated them: where each is, and for a room of a preset map
    /// the lvlprest.txt row and the file the game built it from (what a generated map can be checked against). Empty
    /// when not in a game.
    /// </summary>
    public IReadOnlyList<LevelRoom> ReadLevelRooms() => Source is { } source ? source.Read<IReadOnlyList<LevelRoom>>("LevelRooms") : Observed("LevelRooms", ReadLevelRoomsCore());

    private IReadOnlyList<LevelRoom> ReadLevelRoomsCore()
    {
        var rooms = new List<LevelRoom>();
        if (ReadPlayers(null).FirstOrDefault(p => p.IsMainPlayer) is not { } player)
            return rooms;
        unchecked
        {
            var room1 = Process.ReadPointer(Process.ReadPointer(player.Address + 0x38) + 0x20);
            var room2 = room1 == 0 ? 0 : Process.ReadPointer(room1 + 0x18);
            var level = room2 == 0 ? 0 : Process.ReadPointer(room2 + 0x90);
            if (level == 0)
                return rooms;
            for (var room = Process.ReadPointer(level + LevelFirstRoomOffset); room != 0 && rooms.Count < 1000;
                 room = Process.ReadPointer(room + RoomNextOffset))
            {
                var tiles = Process.ReadBytes(room + RoomTilesOffset, 16);
                var bounds = new Rect(BitConverter.ToInt32(tiles, 0), BitConverter.ToInt32(tiles, 4),
                    BitConverter.ToInt32(tiles, 8), BitConverter.ToInt32(tiles, 12));
                var presetType = (int)Process.ReadUInt32(room + RoomPresetTypeOffset);
                int levelPreset = -1, mapFile = -1;
                var data = Process.ReadPointer(room + RoomDataOffset);
                if (presetType == 2 && data != 0)
                {
                    levelPreset = (int)Process.ReadUInt32(data);
                    var map = Process.ReadPointer(data + 8);
                    if (map != 0)
                        mapFile = (int)Process.ReadUInt32(map + 4);
                }

                rooms.Add(new LevelRoom(bounds, presetType, levelPreset, mapFile));
            }
        }

        return rooms;
    }
}
