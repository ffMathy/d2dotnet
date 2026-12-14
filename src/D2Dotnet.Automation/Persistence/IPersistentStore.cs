namespace D2Dotnet.Automation.Persistence;

/// <summary>
/// One keyed store under <c>%LOCALAPPDATA%\D2Dotnet</c> (<see cref="DataFolder"/>), for what the bot learns and must
/// keep across restarts. The files the SampleBot kept before (waypoints, click points, socket counts...) keep their
/// paths and formats through the typed stores of this namespace (<see cref="IWaypointStore"/>,
/// <see cref="ICorpseStore"/>, <see cref="ISocketCountStore"/>, <see cref="ILearnedClickStore"/>,
/// <see cref="D2Dotnet.Memory.IGameOffsetsStore"/>...), so no learned data is lost; new values go here.
/// </summary>
/// <remarks>
/// Default <see cref="JsonFileStore"/>. The library's own stores are typed and keep their own files, so nothing
/// registers one: make it over the <see cref="DataFolder"/> for what your bot keeps.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/SessionRoles.cs" region="IPersistentStore"/></example>
public interface IPersistentStore
{
    /// <summary>The value kept under <paramref name="key"/>, or the default of <typeparamref name="T"/> when there is none.</summary>
    T? Get<T>(StoreKey key);

    /// <summary>Keeps <paramref name="value"/> under <paramref name="key"/> (written through at once).</summary>
    void Set<T>(StoreKey key, T value);

    /// <summary>Forgets the value under <paramref name="key"/>. False when there was none.</summary>
    bool Remove(StoreKey key);
}
