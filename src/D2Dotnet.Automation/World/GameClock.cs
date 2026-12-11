using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The <see cref="IGameClock"/> on a <see cref="TimeProvider"/> (stage 15 of docs/architecture.md). On the system's
/// clock a <see cref="Sleep"/> is the very wait the SampleBot made with <c>Thread.Sleep</c> (it sets the timer period
/// to 1 ms, so both wake on the same millisecond); on any other provider (a test's fake time) it waits on that
/// provider's timer. Every wait is noted for its thread while it runs (<see cref="WaitOn"/>: the idle log names the
/// wait she stood in) and measured when it ends:
/// <list type="bullet">
/// <item>a wait that took over <see cref="SlowThreshold"/> longer than asked logs "Slow: the wait in Why took N ms
/// (M ms asked)." (Information: the thread was held up, not the wait itself);</item>
/// <item>a wait asked for <see cref="SlowThreshold"/> or more logs "Idle: a wait of N ms in Why." at Debug level (the
/// deliberate waits; the bot's log shows Information and up, so its lines stay as they were);</item>
/// <item><see cref="UntilAsync"/> logs "Slow: waiting for Why took N ms." when it took over the threshold, and "Slow:
/// waiting for Why gave up after N ms." on a timeout.</item>
/// </list>
/// Each wait moves the game state's <see cref="GameStateGeneration"/> on as it ends (stage 16). The heartbeat at
/// waits stays off until stage 23.
/// </summary>
public sealed partial class GameClock : IGameClock
{
    private readonly ILogger _logger;
    private readonly GameStateGeneration? _generation;
    private readonly ConcurrentDictionary<int, ClockWait> _waits = new();

    /// <summary>
    /// A clock on <paramref name="time"/> (the system's when none is given), logging to <paramref name="logger"/>; each
    /// wait, as it ends, moves <paramref name="generation"/> on (stage 16: a read after a pause is fresh).
    /// </summary>
    public GameClock(TimeProvider? time = null, ILogger<GameClock>? logger = null, GameStateGeneration? generation = null)
    {
        Time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _generation = generation;
    }

    /// <summary>The generation of the game state each wait moves on as it ends, or null.</summary>
    public GameStateGeneration? Generation => _generation;

    /// <inheritdoc />
    public TimeProvider Time { get; }

    /// <summary>Over this a wait is logged (CLAUDE.md: every delay over 200 ms is a bug to look at).</summary>
    public TimeSpan SlowThreshold { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>How often <see cref="UntilAsync"/> checks its condition.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(25);

    /// <inheritdoc />
    public void Sleep(TimeSpan duration, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(why);
        cancellationToken.ThrowIfCancellationRequested();
        var start = Time.GetTimestamp();
        if (ReferenceEquals(Time, TimeProvider.System))
        {
            var wait = Begin(why, duration);
            try
            {
                SleepOnSystem(duration, cancellationToken);
            }
            finally
            {
                End(wait);
            }
        }
        else
            SleepOnTimer(why, duration, cancellationToken);

        Measured(why, duration, Time.GetElapsedTime(start));
    }

    /// <inheritdoc />
    public async ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(why);
        var start = Time.GetTimestamp();
        var wait = Begin(why, duration);
        try
        {
            // (The overload with a TimeProvider: the only Task.Delay the ban lets through.)
            await Task.Delay(duration, Time, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            End(wait);
        }

        Measured(why, duration, Time.GetElapsedTime(start));
    }

    /// <inheritdoc />
    public async ValueTask<bool> UntilAsync(Func<bool> done, TimeSpan timeout, string why,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(why);
        var start = Time.GetTimestamp();
        var wait = Begin(why, timeout);
        bool met;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (done())
                {
                    met = true;
                    break;
                }

                var left = timeout - Time.GetElapsedTime(start);
                if (left <= TimeSpan.Zero)
                {
                    met = false;
                    break;
                }

                await Task.Delay(left < PollInterval ? left : PollInterval, Time, cancellationToken).ConfigureAwait(false);
                // (Each poll is a wait: the game may have changed, so the next check reads afresh.)
                _generation?.Advance();
            }
        }
        finally
        {
            End(wait);
        }

        var took = Time.GetElapsedTime(start);
        if (!met)
            LogGaveUp(_logger, why, took.TotalMilliseconds);
        else if (took > SlowThreshold)
            LogSlowUntil(_logger, why, took.TotalMilliseconds);
        return met;
    }

    /// <inheritdoc />
    public ClockWait? WaitOn(int managedThreadId) => _waits.TryGetValue(managedThreadId, out var wait) ? wait : null;

    // The system's clock: Thread.Sleep itself when nothing can cancel the wait (the same wait as before the move, and its
    // ArgumentOutOfRangeException for a negative duration), else the token's handle with the same check.
    private static void SleepOnSystem(TimeSpan duration, CancellationToken cancellationToken)
    {
        if (!cancellationToken.CanBeCanceled)
        {
#pragma warning disable RS0030 // The one Thread.Sleep left: the clock's own, on the system's clock.
            Thread.Sleep(duration);
#pragma warning restore RS0030
            return;
        }

        CheckDuration(duration);
        cancellationToken.WaitHandle.WaitOne(duration);
        cancellationToken.ThrowIfCancellationRequested();
    }

    // Any other provider: its timer sets an event the thread waits on (a fake time's Advance fires it). The wait is
    // shown on its thread only once the timer runs, so whoever moves the time on seeing it moves the timer too.
    private void SleepOnTimer(string why, TimeSpan duration, CancellationToken cancellationToken)
    {
        CheckDuration(duration);
        if (duration == TimeSpan.Zero)
        {
            Thread.Yield();
            _generation?.Advance();
            return;
        }

        using var elapsed = new ManualResetEventSlim();
        using var timer = Time.CreateTimer(static state => ((ManualResetEventSlim)state!).Set(), elapsed, duration,
            Timeout.InfiniteTimeSpan);
        var wait = Begin(why, duration);
        try
        {
            elapsed.Wait(cancellationToken);
        }
        finally
        {
            End(wait);
        }
    }

    // As Thread.Sleep: a negative duration other than the infinite one is out of range.
    private static void CheckDuration(TimeSpan duration)
    {
        if (duration < TimeSpan.Zero && duration != Timeout.InfiniteTimeSpan)
            throw new ArgumentOutOfRangeException(nameof(duration), duration,
                "A wait lasts zero or more milliseconds, or is infinite.");
    }

    private ClockWait Begin(string why, TimeSpan duration)
    {
        var wait = new ClockWait(why, duration, Time.GetUtcNow());
        _waits[Environment.CurrentManagedThreadId] = wait;
        return wait;
    }

    // Removes this wait only (an async wait may end on another thread, which may be in a wait of its own by then), and
    // moves the game state's generation on: what was read before the wait is stale.
    private void End(ClockWait wait)
    {
        _generation?.Advance();
        foreach (var entry in _waits)
            if (ReferenceEquals(entry.Value, wait))
            {
                _waits.TryRemove(entry);
                return;
            }
    }

    private void Measured(string why, TimeSpan asked, TimeSpan took)
    {
        if (asked >= SlowThreshold)
            LogIdle(_logger, asked.TotalMilliseconds, why);
        if (asked != Timeout.InfiniteTimeSpan && took - asked > SlowThreshold)
            LogSlow(_logger, why, took.TotalMilliseconds, asked.TotalMilliseconds);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Idle: a wait of {Asked:F0} ms in {Why}.")]
    private static partial void LogIdle(ILogger logger, double asked, string why);

    [LoggerMessage(Level = LogLevel.Information, Message = "Slow: the wait in {Why} took {Took:F0} ms ({Asked:F0} ms asked).")]
    private static partial void LogSlow(ILogger logger, string why, double took, double asked);

    [LoggerMessage(Level = LogLevel.Information, Message = "Slow: waiting for {Why} took {Took:F0} ms.")]
    private static partial void LogSlowUntil(ILogger logger, string why, double took);

    [LoggerMessage(Level = LogLevel.Information, Message = "Slow: waiting for {Why} gave up after {Took:F0} ms.")]
    private static partial void LogGaveUp(ILogger logger, string why, double took);
}
