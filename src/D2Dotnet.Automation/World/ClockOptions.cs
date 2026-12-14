namespace D2Dotnet.Automation.World;

/// <summary>
/// How the <see cref="GameClock"/> waits (docs/architecture.md, sections 5.8 and 7.1). From stage 23 a wait can be a
/// safe point: on a thread given a heartbeat (<see cref="IGameClock.BeatOn"/>), each wait beats it, so the stop key, a
/// death, an arrival and a stall are noticed during long waits too, not only at the next read of the player.
/// </summary>
public sealed record ClockOptions
{
    /// <summary>
    /// Whether the waits on a thread given a heartbeat beat it: after the wait, and every <see cref="BeatEvery"/> within
    /// a longer one (a guard's exception then ends the wait there). Off by default: the library's clock waits as before
    /// stage 23 unless a bot turns it on (the SampleBot does).
    /// </summary>
    public bool BeatOnWait { get; init; }

    /// <summary>
    /// The least time between two beats a wait makes (the heartbeat's own last beat counts, so a loop that reads the
    /// player between short waits adds none), and the slice a longer wait is cut into: 100 ms, well inside the 500 ms
    /// the watchdog of section 7.1 calls a gap.
    /// </summary>
    public TimeSpan BeatEvery { get; init; } = TimeSpan.FromMilliseconds(100);
}
