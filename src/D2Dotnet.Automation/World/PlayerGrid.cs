using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.World;

// Stage 69 of the architecture's migration (step 8): the ILegacyMovement seam's GridHere and StallFlags, which the SampleBot's Bot
// answered as WorldGrid.GridHere(Player().Area) and WorldGrid.StallFlags(Player().Area, from, to): the level the character stands
// in read afresh through the heartbeat, then the WorldGrid's grid of it. A role of its own (IPlayerGrid) so the
// movement's, the navigation's and the interaction's tests give a grid without the game's files the WorldGrid's act map
// generates from.

/// <summary>The walkable grid of the level the character stands in, the game's own collision laid over it.</summary>
/// <remarks>
/// Default <see cref="PlayerGrid"/>. Register one of your own before <c>AddD2Automation</c>, and every consumer
/// takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IPlayerGrid"/></example>
public interface IPlayerGrid
{
    /// <summary>The walkable grid of the level the character stands in (their read afresh first).</summary>
    MapGrid GridHere();

    /// <summary>The game's collision flags (hex) from one subtile to another of their level, a subtile at a time.</summary>
    /// <param name="from">The first subtile.</param>
    /// <param name="to">The last subtile.</param>
    string StallFlags(Point from, Point to);

    /// <summary>The grid last made by <see cref="GridHere"/>, without making one (nor reading them); null before the first.</summary>
    /// <remarks>(Stage 69, step 9: was ILegacyCombat.KnownGrid, the bot's WorldGrid.KnownGrid.)</remarks>
    MapGrid? KnownGrid { get; }
}

/// <summary>The <see cref="IPlayerGrid"/>: the <see cref="WorldGrid"/>'s grid of the level <see cref="HeartbeatPlayer"/> reads them in.</summary>
public sealed class PlayerGrid : IPlayerGrid
{
    private readonly WorldGrid _grid;
    private readonly HeartbeatPlayer _player;

    /// <summary>The grid of <paramref name="grid"/> where <paramref name="player"/> reads them.</summary>
    /// <param name="grid">The levels' grids, the game's live collision over them.</param>
    /// <param name="player">Them, read afresh at a safe point.</param>
    public PlayerGrid(WorldGrid grid, HeartbeatPlayer player)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(player);
        (_grid, _player) = (grid, player);
    }

    /// <inheritdoc/>
    public MapGrid GridHere()
    {
        var character = _player.Player();
        return _grid.GridHere(character.Area).With(Costs?.Invoke(character));
    }

    /// <summary>
    /// What the dangerous ground near their costs a path (<see cref="Combat.HazardService.Costs"/>), weighed in every search over
    /// <see cref="GridHere"/>'s grid: walks, approaches, kites, landings; null: not weighed.
    /// </summary>
    public Func<MainPlayer, GroundCosts?>? Costs { get; init; }

    /// <inheritdoc/>
    public string StallFlags(Point from, Point to) => _grid.StallFlags(_player.Player().Area, from, to);

    /// <inheritdoc/>
    public MapGrid? KnownGrid => _grid.KnownGrid;
}
