namespace D2Dotnet.Automation.World;

/// <summary>The clock's waits on the game state (.claude/rules/roles-and-registration.md).</summary>
public static class GameStateWaits
{
    /// <summary>
    /// Waits until <paramref name="done"/> holds for <paramref name="state"/>, checked at once and then at each new
    /// generation (the clock's poll is a wait, which moves the generation on, so each check reads afresh); false when
    /// <paramref name="timeout"/> passes first. Measured and logged as <see cref="IGameClock.UntilAsync"/>.
    /// </summary>
    /// <remarks>
    /// The state is passed in rather than held by the clock: the clock is one for the process, made before any game is
    /// read, and the state is the game's.
    /// </remarks>
    public static ValueTask<bool> UntilAsync(this IGameClock clock, IGameState state, Func<IGameState, bool> done,
        TimeSpan timeout, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(done);
        var seen = long.MinValue;
        var met = false;
        return clock.UntilAsync(() =>
        {
            // Checked once a generation: the same generation reads the same cached state.
            var generation = state.Generation;
            if (generation == seen)
                return met;
            seen = generation;
            return met = done(state);
        }, timeout, why, cancellationToken);
    }
}
