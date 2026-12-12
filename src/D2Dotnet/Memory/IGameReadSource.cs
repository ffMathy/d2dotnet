using D2Dotnet.Game;

namespace D2Dotnet.Memory;

/// <summary>
/// Where the public reads of a <see cref="GameReader"/> come from instead of the game's memory: a recording replayed
/// (<see cref="IGameReadObserver"/> wrote it down), so code that reads through a reader can be run over it in tests.
/// </summary>
/// <remarks>
/// Called on the thread that reads, from every thread that reads. A reader with a source reads nothing of the process
/// and tells its <see cref="GameReader.Observer"/> nothing.
/// </remarks>
public interface IGameReadSource
{
    /// <summary>
    /// The part named <paramref name="read"/> (a name of <see cref="IGameReadObserver.Observed"/>: <c>Snapshot</c>,
    /// <c>MainPlayer</c>, <c>Monsters</c>, <c>Inventory</c>...) as the read method of that name would return it, null
    /// included, as a <typeparamref name="T"/>: a <see cref="GameSnapshot"/> for <c>Snapshot</c>, a
    /// <see cref="MainPlayer"/> or null for <c>MainPlayer</c>, and so on.
    /// </summary>
    T Read<T>(string read);
}
