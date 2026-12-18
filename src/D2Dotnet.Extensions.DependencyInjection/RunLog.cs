using D2Dotnet.Automation.Diagnostics;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// The log of a run, the first of the process's singletons (.claude/rules/design.md, stage 14): made before the game's
/// provider, so that what is logged before it (the hook's installation) and after is one log, its lines the overlay's last
/// events from the start. <see cref="GameServiceCollectionExtensions.AddRunLog"/> gives it to the provider.
/// </summary>
public sealed class RunLog : IDisposable
{
    /// <summary>A log written to <paramref name="output"/>.</summary>
    /// <param name="output">Where each line is written (the console, in the bot).</param>
    public RunLog(TextWriter output)
    {
        ArgumentNullException.ThrowIfNull(output);
        Activity = new ActivityLog(Reporter, Events, output);
        Loggers = new LoggerFactory([new ActivityLoggerProvider(Activity)]);
    }

    /// <summary>What the bot does, where and why; when a line was last logged.</summary>
    public ActivityReporter Reporter { get; } = new();

    /// <summary>Where each line is published.</summary>
    public AutomationEventBus Events { get; } = new();

    /// <summary>The log.</summary>
    public ActivityLog Activity { get; }

    /// <summary>Loggers writing to it, for what is made before the provider.</summary>
    public ILoggerFactory Loggers { get; }

    /// <inheritdoc />
    public void Dispose() => Loggers.Dispose();
}
