namespace D2Dotnet.Automation.World;

/// <summary>
/// The only way the automation waits (docs/architecture.md, principle 3 and section 5.1). Each call is measured, names
/// its reason, and logs a Slow line when it took over 200 ms more than it was meant to (<see cref="GameClock"/>), so
/// the delay rule of .claude/rules shows in the log and can be tested with a fake <see cref="TimeProvider"/>.
/// <c>Thread.Sleep</c> and a <c>Task.Delay</c> without a <see cref="TimeProvider"/> are banned in the automation
/// projects (BannedWaits.txt). Each wait also observes cancellation, and from stage 23 it can be a safe point that beats
/// the heartbeat (<see cref="ClockOptions.BeatOnWait"/>, on a thread given one by <see cref="BeatOn"/>).
/// </summary>
/// <remarks>
/// Default <see cref="GameClock"/>, as <see cref="ClockOptions"/> says (whether a wait is a safe point too).
/// Register one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/WorldRoles.cs" region="IGameClock"/></example>
public interface IGameClock
{
    /// <summary>Where the clock's times come from.</summary>
    TimeProvider Time { get; }

    /// <summary>
    /// A synchronous wait, for the code moved verbatim from the SampleBot: on the system's clock it is the same wait
    /// as <c>Thread.Sleep(duration)</c> (also its exception for a negative duration); with a token that can be
    /// cancelled it waits on the token's handle and throws <see cref="OperationCanceledException"/> when cancelled.
    /// </summary>
    /// <param name="duration">How long to wait.</param>
    /// <param name="why">Why it waits (the method that waits, or a few plain words): named in the log and the idle log.</param>
    /// <param name="cancellationToken">Ends the wait early, with an <see cref="OperationCanceledException"/>.</param>
    void Sleep(TimeSpan duration, string why, CancellationToken cancellationToken = default);

    /// <summary>An asynchronous wait on <see cref="Time"/>, measured and named as <see cref="Sleep"/>.</summary>
    ValueTask DelayAsync(TimeSpan duration, string why, CancellationToken cancellationToken = default);

    /// <summary>
    /// Waits until <paramref name="done"/> holds, checking it at once and then every <see cref="GameClock.PollInterval"/>;
    /// false when <paramref name="timeout"/> passes first. A Slow line is logged when the wait took over 200 ms.
    /// </summary>
    /// <remarks>
    /// <see cref="GameStateWaits.UntilAsync(IGameClock, IGameState, Func{IGameState, bool}, TimeSpan, string, CancellationToken)"/>
    /// is the wait over the game state, checked once a generation.
    /// </remarks>
    ValueTask<bool> UntilAsync(Func<bool> done, TimeSpan timeout, string why, CancellationToken cancellationToken = default);

    /// <summary>The wait running now on the thread with this managed id (null when it is not waiting through the clock).</summary>
    ClockWait? WaitOn(int managedThreadId);

    /// <summary>
    /// Makes the waits on the calling thread safe points of <paramref name="heartbeat"/> until the scope returned is
    /// disposed (the heartbeat it replaced, if any, is then given back): with <see cref="ClockOptions.BeatOnWait"/> each
    /// wait beats it after waiting, and every <see cref="ClockOptions.BeatEvery"/> within a longer wait, at most once a
    /// <see cref="ClockOptions.BeatEvery"/> (its own last beat counts) and never inside a beat. The beat's exception (an
    /// <see cref="AutomationInterruptedException"/>) ends the wait there. From stage 60 the calling flow takes it too (an
    /// <see cref="AsyncLocal{T}"/>): a wait made after an <c>await</c> that resumed on a pool thread still beats it.
    /// Waits on other threads (a hover writer, a probe, a timer or pool work started with the flow suppressed:
    /// <see cref="DetachedStart"/>) never beat it.
    /// </summary>
    IDisposable BeatOn(IHeartbeat heartbeat);
}

/// <summary>A wait in progress: why, how long it was meant to last, and when it began (one instance a wait).</summary>
public sealed class ClockWait
{
    /// <summary>
    /// A wait for <paramref name="why"/>, meant to last <paramref name="duration"/>, begun at <paramref name="startedAt"/>.
    /// </summary>
    public ClockWait(string why, TimeSpan duration, DateTimeOffset startedAt)
    {
        ArgumentNullException.ThrowIfNull(why);
        (Why, Duration, StartedAt) = (why, duration, startedAt);
    }

    /// <summary>The reason given to the clock.</summary>
    public string Why { get; }

    /// <summary>How long it was meant to last (the timeout, for <see cref="IGameClock.UntilAsync"/>).</summary>
    public TimeSpan Duration { get; }

    /// <summary>When it began, on the clock's <see cref="IGameClock.Time"/>.</summary>
    public DateTimeOffset StartedAt { get; }

    /// <summary>The wait in plain words for a log line: "Method, 300 ms".</summary>
    public override string ToString() => $"{Why}, {Duration.TotalMilliseconds:F0} ms";
}
