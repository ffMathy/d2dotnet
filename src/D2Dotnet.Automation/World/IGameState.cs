using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

/// <summary>
/// Reads the running game (.claude/rules/roles-and-registration.md). Pure: no input, no screenshots, no reaction to what it
/// reads (the reactions are the <see cref="IHeartbeat"/>'s guards).
/// </summary>
/// <remarks>
/// Caches each part once per <see cref="Generation"/>. The generation moves on with every input sent and every clock
/// wait (<see cref="GameStateGeneration"/>), so a read after a click or a pause is always fresh; between them the same
/// part is read from the game's memory once. <see cref="Invalidate"/> moves it on by hand.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IGameState"/></example>
public interface IGameState
{
    /// <summary>The generation the cached parts belong to.</summary>
    long Generation { get; }

    /// <summary>The whole game state, read in one go.</summary>
    GameSnapshot Snapshot { get; }

    /// <summary>The main player.</summary>
    /// <exception cref="AutomationStoppedException">No game is running ("Not in a game any more."): there is no player to read.</exception>
    MainPlayer Player { get; }

    /// <summary>The living monsters round them.</summary>
    IReadOnlyList<Monster> Monsters { get; }

    /// <summary>Their items, and the ground's, the belt's, the stash's, the cube's.</summary>
    Inventory Inventory { get; }

    /// <summary>The objects round them (chests, shrines, doors, waypoints...).</summary>
    IReadOnlyList<GameObject> Objects { get; }

    /// <summary>The status of every quest.</summary>
    IReadOnlyDictionary<QuestId, QuestStatus> Quests { get; }

    /// <summary>The panels and dialogs open.</summary>
    OpenMenus Menus { get; }

    /// <summary>Drops the cache (a new generation): the next read of each part goes to memory.</summary>
    void Invalidate();
}
