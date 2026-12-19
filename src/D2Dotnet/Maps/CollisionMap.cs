namespace D2Dotnet.Maps;

/// <summary>
/// A level's collision map: one cell per subtile, holding the game's raw collision flags (the engine's per-room
/// collision maps put together over the level). Cells no room covers hold <see cref="Uncovered"/>.
/// </summary>
/// <remarks>
/// Each covered cell is the game's <c>COLLIDE_*</c> flag word: <see cref="BlockPlayer"/> (0x01) blocks walking, and the
/// other bits block line of sight, missiles and so on. <see cref="IsWalkable(int, int)"/> is the common reading; read
/// the raw flags for anything finer. Coordinates are level-local subtiles. The map is immutable.
/// </remarks>
public sealed class CollisionMap
{
    /// <summary>The value of a subtile no room covers.</summary>
    public const ushort Uncovered = 0xFFFF;

    /// <summary>The flag that blocks walking (<c>COLLIDE_BLOCK_PLAYER</c>; the engine's <c>COLBIT_WALL</c>).</summary>
    public const ushort BlockPlayer = 0x01;

    /// <summary>The flag that blocks line of sight and light (<c>COLBIT_VISIBLE</c>).</summary>
    public const ushort BlockSight = 0x02;

    /// <summary>The flag that blocks missiles but not walking (<c>COLBIT_MISSILE_BARRIER</c>).</summary>
    public const ushort MissileBarrier = 0x04;

    /// <summary>
    /// The flag the running game sets under an object standing on the floor (a barrel, a corpse on a stake, a stash, a
    /// statue: <c>COLLIDE_OBJECT</c>): it blocks walking as a wall does. A generated map does not hold it (objects are
    /// placed when the game spawns them); <see cref="MapGrid.Overlay"/> reads it from the game's own collision.
    /// Observed in a running game (Reign of the Warlock): a DeadVillager2 lay under a 3x3 block of it.
    /// </summary>
    public const ushort Object = 0x400;

    /// <summary>
    /// What blocks walking in the running game's own collision: <see cref="BlockPlayer"/> and <see cref="Object"/>
    /// (units, the player's own 0x80 and 0x1000 among them, move and are left out).
    /// </summary>
    public const ushort BlockWalking = BlockPlayer | Object;

    /// <summary>
    /// What stops a missile in flight in the running game's collision: <see cref="MissileBarrier"/>. Walls hold it
    /// (0x0007, 0x0005); lava, water and the void round a walkway block only walking (0x0001: 7,272 such cells in the
    /// Chaos Sanctuary's loaded rooms), and a Fire Ball flies over them.
    /// </summary>
    public const ushort MissileFlight = MissileBarrier;

    /// <summary>
    /// What stops a leap in the running game's collision: what blocks sight or missiles (walls hold both, 0x0007 and
    /// 0x0005). A leap goes over water, the void and objects (a crate, a barrel: <see cref="Object"/>), which block only
    /// walking. (The guides: Leap crosses rivers, ledges and obstacles in narrow corridors, but nothing that blocks line of
    /// sight; diablo2.diablowiki.net/Leap and /Leap_Attack.)
    /// </summary>
    public const ushort LeapFlight = BlockSight | MissileBarrier;

    /// <summary>
    /// What a leap is taken to be stopped by in a generated map, where the game's own flags are not known: anything not
    /// walkable as well, the cautious reading.
    /// </summary>
    public const ushort LeapFlightGenerated = BlockPlayer | BlockSight | MissileBarrier;

    /// <summary>
    /// What a missile is taken to be stopped by in a generated map, where the game's own flags are not known: walls and
    /// anything not walkable (<see cref="BlockPlayer"/> and <see cref="MissileBarrier"/>), the cautious reading.
    /// </summary>
    public const ushort MissileFlightGenerated = BlockPlayer | MissileBarrier;

    private readonly ushort[] _cells;

    /// <summary>A map over row-major cells.</summary>
    /// <param name="width">The width, in subtiles.</param>
    /// <param name="height">The height, in subtiles.</param>
    /// <param name="cells">The cells, row by row (<paramref name="width"/> × <paramref name="height"/>); the map keeps
    /// this array, so do not change it afterwards.</param>
    /// <exception cref="ArgumentException"><paramref name="cells"/> does not hold width × height cells.</exception>
    public CollisionMap(int width, int height, ushort[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        ArgumentOutOfRangeException.ThrowIfNegative(width);
        ArgumentOutOfRangeException.ThrowIfNegative(height);
        if (cells.Length != (long)width * height)
            throw new ArgumentException("The map needs width × height cells.", nameof(cells));
        Width = width;
        Height = height;
        _cells = cells;
    }

    /// <summary>The width, in subtiles.</summary>
    public int Width { get; }

    /// <summary>The height, in subtiles.</summary>
    public int Height { get; }

    /// <summary>The cells, row by row.</summary>
    public ReadOnlySpan<ushort> Cells => _cells;

    /// <summary>The raw flags at (<paramref name="x"/>, <paramref name="y"/>).</summary>
    /// <exception cref="ArgumentOutOfRangeException">The subtile is outside the map.</exception>
    public ushort this[int x, int y]
    {
        get
        {
            if ((uint)x >= (uint)Width)
                throw new ArgumentOutOfRangeException(nameof(x));
            if ((uint)y >= (uint)Height)
                throw new ArgumentOutOfRangeException(nameof(y));
            return _cells[y * Width + x];
        }
    }

    /// <summary>The raw flags at <paramref name="subtile"/>.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The subtile is outside the map.</exception>
    public ushort this[Point subtile] => this[subtile.X, subtile.Y];

    /// <summary>True when (<paramref name="x"/>, <paramref name="y"/>) is inside the map.</summary>
    public bool Contains(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;

    /// <summary>True when the subtile is inside the map and a room covers it.</summary>
    public bool IsCovered(int x, int y) => Contains(x, y) && _cells[y * Width + x] != Uncovered;

    /// <summary>True when the subtile is inside the map, covered, and <see cref="BlockPlayer"/> is clear.</summary>
    public bool IsWalkable(int x, int y)
    {
        if (!Contains(x, y))
            return false;
        var cell = _cells[y * Width + x];
        return cell != Uncovered && (cell & BlockPlayer) == 0;
    }

    /// <summary>True when <paramref name="subtile"/> is inside the map, covered, and <see cref="BlockPlayer"/> is clear.</summary>
    public bool IsWalkable(Point subtile) => IsWalkable(subtile.X, subtile.Y);

    /// <inheritdoc/>
    public override string ToString() => $"{Width}x{Height} subtiles";
}
