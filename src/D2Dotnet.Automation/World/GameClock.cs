using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The <see cref="IGameClock"/> on a <see cref="TimeProvider"/> (stage 15 of the architecture's migration). On the system's
/// clock a <see cref="Sleep"/> is the very wait the SampleBot made with <c>Thread.Sleep</c> (it sets the timer period
/// to 1 ms, so both wake on the same millisecond); on any other provider (a test's fake time) it waits on that
/// provider's timer. Every wait is noted for its thread while it runs (<see cref="WaitOn"/>: the idle log names the
/// wait the character stood in) and measured when it ends:
/// <list type="bullet">
/// <item>a wait that took over <see cref="SlowThreshold"/> longer than asked logs "Slow: the wait in Why took N ms
/// (M ms asked)." (Information: the thread was held up, not the wait itself);</item>
/// <item>a wait asked for <see cref="SlowThreshold"/> or more logs "Idle: a wait of N ms in Why." at Debug level (the
/// deliberate waits; the bot's log shows Information and up, so its lines stay as they were);</item>
/// <item><see cref="UntilAsync"/> logs "Slow: waiting for Why took N ms." when it took over the threshold, and "Slow:
/// waiting for Why gave up after N ms." on a timeout.</item>
/// </list>
/// Each wait moves the game state's <see cref="GameStateGeneration"/> on as it ends (stage 16). With
/// <see cref="ClockOptions.BeatOnWait"/> (stage 23) each wait on a thread given a heartbeat (<see cref="BeatOn"/>) is a
/// safe point: the heartbeat is beaten after the wait, and every <see cref="ClockOptions.BeatEvery"/> within a longer
/// one, never more often than that, never inside a beat; a guard's exception ends the wait there. From stage 60 the safe
/// point is the flow's as well as the thread's: <see cref="BeatOn"/> also sets it on the calling flow (an
/// <see cref="AsyncLocal{T}"/>), so an awaited wait that goes on after an <c>await</c> resumed on a pool thread still
/// beats the heartbeat of the thread that began the flow, and is shown as that thread's wait (<see cref="WaitOn"/>). A
/// thread started from the flow with the flow not suppressed carries it too: only a pool thread (where an await resumes)
/// takes it; a dedicated thread of its own (a probe, the hover writer) never does, and the bot starts its timers and
/// pool work with the flow suppressed (<see cref="DetachedStart"/>).
/// </summary>
public sealed partial class GameClock : IGameClock
{
    private readonly ILogger _logger;
    private readonly GameStateGeneration? _generation;
    private readonly ConcurrentDictionary<int, ClockWait> _waits = new();
    private readonly ConcurrentDictionary<int, SafePoint> _safePoints = new();

    // The safe point of the flow (stage 60): set by BeatOn with the thread's, so the flow takes it on to the pool thread
    // an await resumes it on.
    private readonly AsyncLocal<SafePoint?> _flowPoint = new();

    // True on a thread while the clock beats a heartbeat there: a wait inside the beat (a guard's screenshot) is no
    // safe point of its own.
    [ThreadStatic]
    private static bool t_inSafePoint;

    /// <summary>
    /// A clock on <paramref name="time"/> (the system's when none is given), logging to <paramref name="logger"/>; each
    /// wait, as it ends, moves <paramref name="generation"/> on (stage 16: a read after a pause is fresh); waiting as
    /// <paramref name="options"/> say (stage 23: whether a wait beats the heartbeat).
    /// </summary>
    public GameClock(TimeProvider? time = null, ILogger<GameClock>? logger = null, GameStateGeneration? generation = null,
        ClockOptions? options = null)
    {
        Time = time ?? TimeProvider.System;
        _logger = (ILogger?)logger ?? NullLogger.Instance;
        _generation = generation;
        Options = options ?? new ClockOptions();
    }

    /// <summary>Told of every wait, for whether something holds the bot up; null: nobody is.</summary>
    public HeldUpWatch? HeldUp { get; init; }

    /// <summary>How the clock waits: whether its waits beat the heartbeat (stage 23), and how often.</summary>
    public ClockOptions Options { get; }

    /// <summary>The generation of the game state each wait moves on as it ends, or null.</summary>
    public GameStateGeneration? Generation => _generation;

    /// <inheritdoc />
    public TimeProvider Time { get; }

    /// <summary>Over this a wait is logged (.claude/rules: every delay over 200 ms is a bug to look at).</summary>
    public TimeSpan SlowThreshold { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>How often <see cref="UntilAsync"/> checks its condition.</summary>
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromMilliseconds(25);

    /// <inheritdoc />
    public void Sleep(TimeSpan duration, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(why);
        cancellationToken.ThrowIfCancellationRequested();
        var point = SafePointHere();
        var start = Time.GetTimestamp();
        if (point is not null && IsLong(duration))
            SleepInSlices(why, duration, point, start, cancellationToken);
        else if (ReferenceEquals(Time, TimeProvider.System))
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
        Beat(point);
    }

    /// <inheritdoc />
    public async ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(why);
        // (The safe point is the flow's, taken as the wait begins: it beats it whichever thread it goes on after; stage 60.)
        var point = SafePointHere();
        var start = Time.GetTimestamp();
        var wait = Begin(why, duration);
        try
        {
            if (point is not null && IsLong(duration))
            {
                CheckDuration(duration);
                while (true)
                {
                    var left = Left(duration, start) ?? Options.BeatEvery;
                    if (left <= TimeSpan.Zero)
                        break;
                    await Task.Delay(left < Options.BeatEvery ? left : Options.BeatEvery, Time, cancellationToken).ConfigureAwait(false);
                    if (Left(duration, start) is { } rest && rest <= TimeSpan.Zero)
                        break;
                    _generation?.Advance();
                    Beat(point);
                }
            }
            else
                // (The overload with a TimeProvider: the only Task.Delay the ban lets through.)
                await Task.Delay(duration, Time, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            End(wait);
        }

        Measured(why, duration, Time.GetElapsedTime(start));
        Beat(point);
    }

    /// <inheritdoc />
    public async ValueTask<bool> UntilAsync(Func<bool> done, TimeSpan timeout, string why,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(done);
        ArgumentNullException.ThrowIfNull(why);
        var point = SafePointHere();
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
                Beat(point);
            }
        }
        finally
        {
            End(wait);
        }

        var took = Time.GetElapsedTime(start);
        // A cap below the slow threshold is a pace (a loop's lap: "let them come", a step's settle), not a stall: its end is
        // not told. (Run2945, 23:13:15: "waiting for BossRounds.LetThemCome gave up after 68 ms" ten times in a second, once
        // the fixed laps of 50 ms became waits on the game's signal with their old time as the cap.)
        if (!met && timeout >= SlowThreshold)
            LogGaveUp(_logger, why, took.TotalMilliseconds);
        else if (took > SlowThreshold)
            LogSlowUntil(_logger, why, took.TotalMilliseconds);
        Beat(point);
        return met;
    }

    /// <inheritdoc />
    public ClockWait? WaitOn(int managedThreadId) => _waits.TryGetValue(managedThreadId, out var wait) ? wait : null;

    /// <inheritdoc />
    public IDisposable BeatOn(IHeartbeat heartbeat)
    {
        ArgumentNullException.ThrowIfNull(heartbeat);
        var thread = Environment.CurrentManagedThreadId;
        var point = new SafePoint(heartbeat, _safePoints.TryGetValue(thread, out var outer) ? outer : null, thread, _flowPoint.Value);
        _safePoints[thread] = point;
        // (Stage 60: the flow's too, so an await that resumes on a pool thread keeps it.)
        _flowPoint.Value = point;
        return new SafePointScope(this, thread, point);
    }

    /// <summary>The heartbeat the waits on the thread with this managed id beat (null when none was given).</summary>
    public IHeartbeat? HeartbeatOn(int managedThreadId) =>
        _safePoints.TryGetValue(managedThreadId, out var point) ? point.Heartbeat : null;

    // The safe point of a wait begun on this thread: none with the beat at waits off, without a heartbeat for the
    // thread, or inside a beat (a guard that waits).
    private SafePoint? SafePointHere() =>
        Options.BeatOnWait && !InBeat && PointOfThisFlow() is { } point
            ? point
            : null;

    // The safe point of the code running here: the flow's (stage 60) on the thread that began it or on a pool thread an
    // await resumed it on, never on a dedicated thread of its own that inherited the flow (a probe, the hover writer);
    // else the thread's own.
    private SafePoint? PointOfThisFlow()
    {
        var thread = Thread.CurrentThread;
        if (_flowPoint.Value is { Ended: false } flow && (ReferenceEquals(flow.Owner, thread) || thread.IsThreadPoolThread))
            return flow;
        // (The very thread, not its id alone: the flow goes on after the thread that began it has ended, and the next
        // thread started took that id. The hover writer did: it beat the bot's heartbeat, and its waits hid theirs.)
        return _safePoints.TryGetValue(thread.ManagedThreadId, out var point) && ReferenceEquals(point.Owner, thread) ? point : null;
    }

    // The thread a wait beginning here is shown on (WaitOn): the flow's (stage 60: an awaited wait on a pool thread is
    // the wait the bot's thread stands in), but a wait inside a beat is its own thread's (it must not hide the wait it
    // is inside).
    private int WaitThread() =>
        !InBeat && PointOfThisFlow() is { } point ? point.Thread : Environment.CurrentManagedThreadId;

    private static bool InBeat => t_inSafePoint || Heartbeat.BeatingOnThisThread;

    // Long enough to be cut into slices with a beat between: over one BeatEvery, or infinite.
    private bool IsLong(TimeSpan duration) => duration > Options.BeatEvery || duration == Timeout.InfiniteTimeSpan;

    // What is left of a wait begun at start (null: an infinite wait, never over).
    private TimeSpan? Left(TimeSpan duration, long start) =>
        duration == Timeout.InfiniteTimeSpan ? null : duration - Time.GetElapsedTime(start);

    // Beats the safe point's heartbeat unless it (or this clock) beat it less than BeatEvery ago. Its exception (the stop
    // key, a death) is the wait's.
    private void Beat(SafePoint? point)
    {
        if (point is null || InBeat)
            return;
        var now = Time.GetUtcNow();
        var last = point.Heartbeat.LastBeat;
        var tried = point.LastTry;
        if (now - (last > tried ? last : tried) < Options.BeatEvery)
            return;
        point.LastTry = now;
        t_inSafePoint = true;
        try
        {
            point.Heartbeat.Beat();
        }
        finally
        {
            t_inSafePoint = false;
        }
    }

    // A long wait on a safe point: slices of BeatEvery (the last what is left), each shown on the thread while it runs
    // and moving the generation on as it ends, a beat between two; the beat after the last is Sleep's. The slices end
    // when the whole duration has passed, so the beats' own time is inside the wait, not added to it.
    private void SleepInSlices(string why, TimeSpan duration, SafePoint point, long start, CancellationToken cancellationToken)
    {
        CheckDuration(duration);
        var wait = new ClockWait(why, duration, Time.GetUtcNow());
        while (true)
        {
            var left = Left(duration, start) ?? Options.BeatEvery;
            if (left <= TimeSpan.Zero)
                return;
            WaitSlice(wait, left < Options.BeatEvery ? left : Options.BeatEvery, cancellationToken);
            if (Left(duration, start) is { } rest && rest <= TimeSpan.Zero)
                return;
            Beat(point);
        }
    }

    // One slice of a long wait: on the system's clock the same wait as a short one; on another provider its timer, the
    // wait shown once the timer runs (as SleepOnTimer).
    private void WaitSlice(ClockWait wait, TimeSpan slice, CancellationToken cancellationToken)
    {
        if (ReferenceEquals(Time, TimeProvider.System))
        {
            Show(wait);
            try
            {
                SleepOnSystem(slice, cancellationToken);
            }
            finally
            {
                End(wait);
            }

            return;
        }

        using var elapsed = new ManualResetEventSlim();
        using var timer = Time.CreateTimer(static state => ((ManualResetEventSlim)state!).Set(), elapsed, slice,
            Timeout.InfiniteTimeSpan);
        Show(wait);
        try
        {
            elapsed.Wait(cancellationToken);
        }
        finally
        {
            End(wait);
        }
    }

    // A thread's heartbeat for its waits, the one it replaced (given back when the scope ends), and when a wait last
    // tried to beat it; the thread it was given on and the flow's safe point it replaced (stage 60).
    private sealed class SafePoint(IHeartbeat heartbeat, SafePoint? outer, int thread, SafePoint? flowOuter)
    {
        private long _lastTryTicks = DateTimeOffset.MinValue.UtcTicks;
        private int _ended;

        public IHeartbeat Heartbeat { get; } = heartbeat;

        public SafePoint? Outer { get; } = outer;

        public int Thread { get; } = thread;

        // The thread itself: held, its id is given to no other thread while the safe point stands.
        public Thread Owner { get; } = System.Threading.Thread.CurrentThread;

        public SafePoint? FlowOuter { get; } = flowOuter;

        // True once its scope ended: a flow that kept it (a task begun inside the scope, running on) no longer beats it.
        public bool Ended
        {
            get => Volatile.Read(ref _ended) != 0;
            set => Volatile.Write(ref _ended, value ? 1 : 0);
        }

        public DateTimeOffset LastTry
        {
            get => new(Interlocked.Read(ref _lastTryTicks), TimeSpan.Zero);
            set => Interlocked.Exchange(ref _lastTryTicks, value.UtcTicks);
        }
    }

    private sealed class SafePointScope(GameClock clock, int thread, SafePoint point) : IDisposable
    {
        private int _disposed;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) != 0)
                return;
            point.Ended = true;
            if (ReferenceEquals(clock._flowPoint.Value, point))
                clock._flowPoint.Value = point.FlowOuter;
            if (point.Outer is { } outer)
                clock._safePoints.TryUpdate(thread, outer, point);
            else
                clock._safePoints.TryRemove(new KeyValuePair<int, SafePoint>(thread, point));
        }
    }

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
        Show(wait);
        return wait;
    }

    private void Show(ClockWait wait)
    {
        _waits[WaitThread()] = wait;
        if (!InBeat && PointOfThisFlow() is not null && !ReferenceEquals(wait, _flowBegun))
            (_flowEndedBefore, _flowBegun) = (_flowEnded, wait);
    }

    // The flow's waits: the one last ended, and the one last begun with the one ended before it (for telling what ran in a
    // stretch without a beat: the code between those two waits).
    private volatile ClockWait? _flowEnded, _flowEndedBefore, _flowBegun;

    /// <summary>
    /// The flow's last wait begun and the wait it ended before that: the code that ran between them held the flow without a
    /// wait (null where there was none). Read by the pack ledger for its longest gap between two beats.
    /// </summary>
    public (string? EndedBefore, string? Begun) FlowWaits => (_flowEndedBefore?.Why, _flowBegun?.Why);

    /// <summary>The wait the flow is in now; null when it is in none (its last one ended, or none yet).</summary>
    public ClockWait? FlowWait => _flowBegun is { } begun && !ReferenceEquals(begun, _flowEnded) ? begun : null;

    /// <summary>
    /// Where the flow is now, for a hang's line: in which of the clock's waits and for how long, or in none since the last
    /// one ended (then what holds it awaits outside the clock, or runs without a wait).
    /// </summary>
    public string FlowNow
    {
        get
        {
            var (begun, ended) = (_flowBegun, _flowEnded);
            if (begun is null)
                return "no wait of the flow yet";
            return ReferenceEquals(begun, ended)
                ? $"in none of the clock's waits since {begun.Why} ended"
                : $"in the clock's wait {begun.Why} for {(Time.GetUtcNow() - begun.StartedAt).TotalSeconds:0} s";
        }
    }

    // Removes this wait only (an async wait may end on another thread, which may be in a wait of its own by then), and
    // moves the game state's generation on: what was read before the wait is stale.
    private void End(ClockWait wait)
    {
        _generation?.Advance();
        if (!InBeat && PointOfThisFlow() is not null)
            _flowEnded = wait;
        foreach (var entry in _waits)
            if (ReferenceEquals(entry.Value, wait))
            {
                _waits.TryRemove(entry);
                return;
            }
    }

    private void Measured(string why, TimeSpan asked, TimeSpan took)
    {
        HeldUp?.Waited(asked, took);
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
