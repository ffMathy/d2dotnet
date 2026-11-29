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

    /// <summary>
    /// The collision of the rooms the game has loaded round the main player (the room she stands in and its
    /// neighbours), as the game holds it: what is really in the way there, whatever the generated map says. Empty when
    /// not in a game.
    /// </summary>
    public IReadOnlyList<RoomCollision> ReadRoomCollisions()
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
}
