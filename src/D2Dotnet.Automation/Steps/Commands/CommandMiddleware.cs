using System.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Automation.Steps.Commands;

/// <summary>
/// The middleware of the commands, each for a marker: written once, run around every command that has the marker. The
/// methods follow the bus's conventions (<c>Before</c>, <c>Finally</c>; what <c>Before</c> gives is handed to <c>Finally</c>).
/// </summary>
public static partial class CommandMiddleware
{
    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);

    /// <summary>The task of the panel's tree opened for an <see cref="ITellsPanel"/> command, to be closed after it.</summary>
    /// <param name="Open">The task, closed by disposing it.</param>
    public sealed record OpenTask(IDisposable Open);

    /// <summary>When a <see cref="ITimed"/> command started (<see cref="Stopwatch.GetTimestamp"/>).</summary>
    /// <param name="At">The timestamp.</param>
    public sealed record Started(long At);

    /// <summary>The panel's tree: an <see cref="ITellsPanel"/> command is a task of it while it runs.</summary>
    public static class TaskTree
    {
        /// <summary>Opens the command's task in the run it is sent in.</summary>
        /// <param name="command">The command.</param>
        /// <param name="runner">The one runner, whose scope marks in the run the sender is in.</param>
        public static OpenTask Before(ITellsPanel command, RoutineRunner runner)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(runner);
            return new OpenTask(runner.Scope.Task(command.Doing));
        }

        /// <summary>Closes it, however the command ended.</summary>
        /// <param name="open">The task opened.</param>
        public static void Finally(OpenTask? open) => open?.Open.Dispose();
    }

    /// <summary>The time: an <see cref="ITimed"/> command over its budget says so.</summary>
    public static class Timing
    {
        /// <summary>Notes the start.</summary>
        public static Started Before() => new(Stopwatch.GetTimestamp());

        /// <summary>Says how long it took when that was more than its budget.</summary>
        /// <param name="command">The command.</param>
        /// <param name="started">When it started.</param>
        /// <param name="logger">The log.</param>
        public static void Finally(ITimed command, Started started, ILogger<Started> logger)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(started);
            var took = Stopwatch.GetElapsedTime(started.At);
            if (took > command.Budget)
                Log(logger, $"Slow: {(command as ITellsPanel)?.Doing ?? command.GetType().Name} took {took.TotalMilliseconds:F0} ms (budget {command.Budget.TotalMilliseconds:F0}).");
        }
    }
}
