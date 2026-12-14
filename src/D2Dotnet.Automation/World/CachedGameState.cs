using D2Dotnet.Game;
using D2Dotnet.Memory;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The <see cref="IGameState"/> over a <see cref="GameReader"/>, caching each part for one generation of
/// <see cref="GameStateGeneration"/> (stage 16 of docs/architecture.md). Each part is read through the reader's own
/// public read (<see cref="GameReader.ReadMainPlayer"/>, <see cref="GameReader.ReadMonsters"/>...), so a recorder
/// (<see cref="GameReader.Observer"/>) sees the same reads, and a replay (<see cref="GameReader.Source"/>) answers them.
/// Thread-safe: a cached part is one immutable entry (its generation and value), replaced whole.
/// </summary>
public sealed class CachedGameState : IGameState
{
    private readonly GameReader _reader;
    private readonly GameStateGeneration _generation;
    private Entry<GameSnapshot>? _snapshot;
    private Entry<MainPlayer?>? _player;
    private Entry<IReadOnlyList<Monster>>? _monsters;
    private Entry<Inventory>? _inventory;
    private Entry<IReadOnlyList<GameObject>>? _objects;
    private Entry<IReadOnlyDictionary<QuestId, QuestStatus>>? _quests;
    private Entry<OpenMenus>? _menus;

    /// <summary>The state of the game <paramref name="reader"/> reads, cached by <paramref name="generation"/>.</summary>
    public CachedGameState(GameReader reader, GameStateGeneration generation)
    {
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(generation);
        (_reader, _generation) = (reader, generation);
    }

    /// <inheritdoc />
    public long Generation => _generation.Current;

    /// <inheritdoc />
    public GameSnapshot Snapshot => Cached(ref _snapshot, static r => r.ReadSnapshot());

    /// <inheritdoc />
    /// <remarks>The message of the exception is the one <c>Bot.Player()</c> gave: "Not in a game any more.".</remarks>
    public MainPlayer Player =>
        Cached(ref _player, static r => r.ReadMainPlayer()) ?? throw new AutomationStoppedException("Not in a game any more.");

    /// <summary>The main player, or null when no game is running (the read <see cref="Player"/> throws on).</summary>
    public MainPlayer? PlayerOrNull => Cached(ref _player, static r => r.ReadMainPlayer());

    /// <inheritdoc />
    public IReadOnlyList<Monster> Monsters => Cached(ref _monsters, static r => r.ReadMonsters());

    /// <inheritdoc />
    public Inventory Inventory => Cached(ref _inventory, static r => r.ReadInventory());

    /// <inheritdoc />
    public IReadOnlyList<GameObject> Objects => Cached(ref _objects, static r => r.ReadObjects());

    /// <inheritdoc />
    public IReadOnlyDictionary<QuestId, QuestStatus> Quests => Cached(ref _quests, static r => r.ReadQuests());

    /// <inheritdoc />
    public OpenMenus Menus => Cached(ref _menus, static r => r.ReadMenus());

    /// <inheritdoc />
    public void Invalidate() => _generation.Advance();

    // The part as cached for the generation now, else read again (and kept for this generation).
    private T Cached<T>(ref Entry<T>? slot, Func<GameReader, T> read)
    {
        var generation = _generation.Current;
        var entry = Volatile.Read(ref slot);
        if (entry is not null && entry.Generation == generation)
            return entry.Value;
        var value = read(_reader);
        Volatile.Write(ref slot, new Entry<T>(generation, value));
        return value;
    }

    private sealed record Entry<T>(long Generation, T Value);
}
