namespace D2Dotnet.Automation.Diagnostics;

// Stage 69 (step 22) of the architecture's migration: the SampleBot's RunningBot and BotWatcher (hosted services since stage 65)
// made the library's, without the Generic Host (no package references Microsoft.Extensions.Hosting, section 3.1): the
// watchers are services of the game's provider, started once the character is in a game and stopped as the provider is disposed.

/// <summary>
/// A watcher of the bot in play (the watchdog, the hang probe, the idle log, the screenshot trail): it only reads and
/// logs, on a thread or a timer of its own, and is told to stop as the game's provider is disposed (its threads are
/// background ones, and end with the process anyway).
/// </summary>
public abstract class GameWatcher : IDisposable
{
    private readonly CancellationTokenSource _stopping = new();

    /// <summary>Cancelled as the watcher stops.</summary>
    protected CancellationToken Stopping => _stopping.Token;

    /// <summary>Starts watching, on the bot's flow (<see cref="GameWatchers.Start"/>).</summary>
    public abstract void Start();

    /// <summary>Stops watching.</summary>
    public void Dispose()
    {
        Dispose(disposing: true);
        GC.SuppressFinalize(this);
    }

    /// <summary>Stops watching: <see cref="Stopping"/> cancelled.</summary>
    /// <param name="disposing">True from <see cref="Dispose()"/>.</param>
    protected virtual void Dispose(bool disposing)
    {
        // (Cancelled, not disposed: a watcher's thread may still ask the token.)
        if (disposing)
            _stopping.Cancel();
    }
}

/// <summary>
/// The watchers registered, started together once the character is in a game and the clock's waits are the heartbeat's safe points.
/// </summary>
/// <param name="watchers">The watchers, in the order they start.</param>
public sealed class GameWatchers(IEnumerable<GameWatcher> watchers)
{
    private readonly IReadOnlyList<GameWatcher> _watchers = [.. watchers];

    /// <summary>The watchers, in the order they start.</summary>
    public IReadOnlyList<GameWatcher> Watchers => _watchers;

    /// <summary>
    /// The bot plays: each watcher is started, in order, on the caller's flow (the idle log takes the caller's thread for
    /// the bot's).
    /// </summary>
    public void Start()
    {
        foreach (var watcher in _watchers)
            watcher.Start();
    }
}
