using System.Globalization;

namespace D2Dotnet.Automation.World;

/// <summary>
/// The watchdog of section 7.1 of the architecture's migration (stage 23): it only reads. Asked at a steady pace by a thread of
/// its own, it notes when the heartbeat's <see cref="IHeartbeat.LastBeat"/> falls more than <see cref="Threshold"/>
/// behind while the character is in play, and when the next beat comes gives the line to log: "No heartbeat for 1.2 s in Step
/// "..."." (the step the bot was in when the beat went missing). Such a gap is a stretch in which nothing could be
/// noticed (the stop key, a death, a potion to drink): every step that blocks that long shows, so the single-thread
/// model is checked, not assumed. Out of play (no game, a load, dead) there is no gap: the heartbeat does not run there.
/// </summary>
public sealed class HeartbeatGapMonitor
{
    private readonly IHeartbeat _heartbeat;
    private readonly TimeProvider _time;
    private DateTimeOffset? _inPlaySince;
    private (DateTimeOffset From, string Step)? _gap;

    /// <summary>A monitor of <paramref name="heartbeat"/>, timed by <paramref name="time"/> (the system's when none).</summary>
    public HeartbeatGapMonitor(IHeartbeat heartbeat, TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(heartbeat);
        (_heartbeat, _time) = (heartbeat, time ?? TimeProvider.System);
    }

    /// <summary>Over this without a beat, in play, is a gap: 500 ms.</summary>
    public TimeSpan Threshold { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>
    /// Looks at the heartbeat now: <paramref name="inPlay"/> whether the character is in play (in a game, alive, no load),
    /// <paramref name="step"/> what the bot is doing. Returns the line to log when a gap over <see cref="Threshold"/>
    /// has just ended with a beat, else null.
    /// </summary>
    public string? Observe(bool inPlay, string step)
    {
        var now = _time.GetUtcNow();
        if (!inPlay)
        {
            (_inPlaySince, _gap) = (null, null);
            return null;
        }

        _inPlaySince ??= now;
        var last = _heartbeat.LastBeat;
        // (A beat from before the character came into play does not start a gap: the time out of play is none.)
        var from = last > _inPlaySince.Value ? last : _inPlaySince.Value;
        if (_gap is { } gap)
        {
            if (from <= gap.From)
                return null;
            _gap = null;
            return string.Create(CultureInfo.InvariantCulture, $"No heartbeat for {(from - gap.From).TotalSeconds:0.0} s in Step \"{gap.Step}\".");
        }

        if (now - from > Threshold)
            _gap = (from, step);
        return null;
    }
}
