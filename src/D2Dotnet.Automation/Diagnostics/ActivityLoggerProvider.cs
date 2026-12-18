using Microsoft.Extensions.Logging;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Diagnostics;

// Moved verbatim from the SampleBot's BotLogger<T>.Log (BotClock.cs) at stage 69 (step 1) of the architecture's migration: the
// library's ILogger lines go to the bot's log as its own lines do, Information and up, the message alone, an
// exception's message appended.

/// <summary>
/// An <see cref="ILoggerProvider"/> whose loggers write to an <see cref="ActivityLog"/>: Information and up, the message
/// alone (an exception's message appended), as the bot's own lines are.
/// </summary>
public sealed class ActivityLoggerProvider : ILoggerProvider
{
    private readonly ActivityLog _log;

    /// <summary>Loggers writing to <paramref name="log"/>.</summary>
    /// <param name="log">The bot's log.</param>
    public ActivityLoggerProvider(ActivityLog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        _log = log;
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName) => new ActivityLogger(_log);

    /// <inheritdoc />
    public void Dispose()
    {
    }

    private sealed class ActivityLogger(ActivityLog log) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Information && logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel) || IsInterruptPassingThrough(state, exception))
                return;
            ArgumentNullException.ThrowIfNull(formatter);
            var message = formatter(state, exception);
            log.Write(exception is null ? message : $"{message} {exception.Message}");
        }

        // The bus's "Invocation of ... failed!" for an interrupt or a cancellation on its way through a command: the flow, not a
        // failure; the interrupt is written once where it is taken. (Stage 6 of the commands: one flight to town wrote it for
        // every command on the stack, four lines of "failed!" at a time, run3564 21:52:46.)
        private static bool IsInterruptPassingThrough<TState>(TState state, Exception? exception) =>
            exception is AutomationInterruptedException or OperationCanceledException
            && state is IReadOnlyList<KeyValuePair<string, object?>> values
            && values.Any(v => v.Key == "{OriginalFormat}" && v.Value is string format && format.StartsWith("Invocation of ", StringComparison.Ordinal));
    }
}
