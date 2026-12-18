namespace D2Dotnet.Automation.World;

/// <summary>
/// How many times the game may have changed under the automation's feet: the number <see cref="IGameState"/> caches
/// its reads by (.claude/rules/roles-and-registration.md). It moves on at every input sent (<c>InstrumentedGameInput</c>),
/// at the end of every wait of the <see cref="GameClock"/> and at <see cref="IGameState.Invalidate"/>, so a read after
/// a click or a pause is always fresh. One for the process; thread-safe.
/// </summary>
public sealed class GameStateGeneration
{
    private long _current;

    /// <summary>The generation now.</summary>
    public long Current => Interlocked.Read(ref _current);

    /// <summary>Moves on to a new generation and returns it: what was read before is stale from now on.</summary>
    public long Advance() => Interlocked.Increment(ref _current);
}
