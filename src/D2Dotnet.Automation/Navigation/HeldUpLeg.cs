using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

/// <summary>Out of town only while nothing holds the bot up (<see cref="HeldUpWatch"/>): before any other leg she waits it out there.</summary>
public sealed partial class HeldUpLeg : ITravelLegSteps
{
    private readonly HeldUpWatch _watch;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>The wait in town.</summary>
    /// <param name="watch">Whether the bot is held up.</param>
    /// <param name="clock">The wait.</param>
    /// <param name="reporter">The panel's words.</param>
    /// <param name="logger">The log lines.</param>
    public HeldUpLeg(HeldUpWatch watch, IGameClock clock, IActivityReporter reporter, ILogger<HeldUpLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(watch);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        (_watch, _clock, _reporter) = (watch, clock, reporter);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 0;

    /// <inheritdoc/>
    public Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default) =>
        TravelLegSteps.RunAsync(this, state, cancellationToken);

    /// <inheritdoc/>
    public Routine Take(TravelState state, StrongBox<bool> took)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(took);
        return cancellationToken => TakeCore(state, cancellationToken);
    }

    // (Never ends the hop: took stays false; the journey goes on once the computer keeps up.)
    private async IAsyncEnumerable<RoutineMark> TakeCore(TravelState state, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!state.Here.IsTown() || state.Area.IsTown() || !_watch.IsHeldUp)
            yield break;
        var since = _clock.Time.GetUtcNow();
        Log(_logger, $"The computer is too busy: the bot was held up {_watch.Lately.TotalSeconds:F1} s of the last {HeldUpWatch.Within.TotalSeconds:F0}. Waiting in town until it is not.");
        _reporter.Step = "waiting in town: the computer is too busy to fight safely";
        yield return new RoutineMark("waiting in town: the computer is too busy to fight safely");
        while (_watch.IsHeldUp)
            await _clock.DelayAsync(TimeSpan.FromMilliseconds(100), "HeldUp", cancellationToken).ConfigureAwait(false);
        Log(_logger, $"The computer keeps up again, after {(_clock.Time.GetUtcNow() - since).TotalSeconds:F0} s: on.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
