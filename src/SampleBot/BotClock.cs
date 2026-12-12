global using static BotClock;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;

/// <summary>
/// The process's <see cref="GameClock"/>, the one wait of the bot (stage 15 of docs/architecture.md): every
/// <c>Thread.Sleep(n)</c> the SampleBot made is now <c>Clock.Sleep(TimeSpan.FromMilliseconds(n), "Method")</c>, the
/// same wait on the system's clock, named after the method that waits (the idle log names the wait she stood in).
/// <c>Thread.Sleep</c> and a bare <c>Task.Delay</c> are banned in the SampleBot (BannedSymbols.Waits.txt). The
/// composition root registers this same instance; a static until the forwarders go at stage 69.
/// </summary>
internal static class BotClock
{
    // (Before Clock: static fields start in the order they are written.)
    /// <summary>
    /// The game state's generation (stage 16): moved on by every wait of <see cref="Clock"/> and every input sent
    /// (<see cref="InstrumentedGameInput"/>); the bots' <see cref="D2Dotnet.Automation.World.CachedGameState"/>s cache by it.
    /// </summary>
    public static GameStateGeneration Generation { get; } = new();

    /// <summary>
    /// The bot's clock, on the system's time, logging its Slow lines to the bot's log; every wait on the bot's thread a
    /// safe point of its heartbeat (stage 23: Program.cs gives it <see cref="BotHeartbeat.AtWaits"/>), so End, a death,
    /// an arrival and a stall are noticed during a long wait too, within <see cref="ClockOptions.BeatEvery"/>.
    /// </summary>
    public static GameClock Clock { get; } = new(TimeProvider.System, new BotLogger<GameClock>(), Generation,
        new ClockOptions { BeatOnWait = true });
}

/// <summary>
/// An <see cref="ILogger{T}"/> that writes to the bot's log (<see cref="Bot.Log"/>: the console and the overlay),
/// Information and up, the message alone, as the bot's own lines are.
/// </summary>
internal sealed class BotLogger<T> : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
            return;
        var message = formatter(state, exception);
        Bot.Log(exception is null ? message : $"{message} {exception.Message}");
    }
}
