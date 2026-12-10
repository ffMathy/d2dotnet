using D2Dotnet.Game;

namespace D2Dotnet.Memory;

/// <summary>
/// Sees each part of the game state a <see cref="GameReader"/> reads through its public reads, as it was read: a
/// recorder that writes them down, so a run can be replayed in tests later.
/// </summary>
/// <remarks>
/// Called on the thread that read, right after the read, from every thread that reads. The values are immutable; an
/// observer that keeps them does not copy them. An observer must be quick: it is called on the reader's thread.
/// </remarks>
public interface IGameReadObserver
{
    /// <summary>
    /// <paramref name="value"/> was read. <paramref name="read"/> names the part: <c>Snapshot</c> (a
    /// <see cref="GameSnapshot"/>), <c>MainPlayer</c>, <c>Players</c>, <c>Monsters</c>, <c>Corpses</c>, <c>Objects</c>,
    /// <c>Missiles</c>, <c>Warps</c>, <c>Inventory</c>, <c>Party</c>, <c>Hover</c>, <c>Menus</c>, <c>Widgets</c>,
    /// <c>Quests</c>, <c>KeyBindings</c> or <c>Map</c>, as the read method of that name returned it (null included).
    /// </summary>
    void Observed(string read, object? value);
}
