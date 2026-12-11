namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The inputs sent to the game so far and when the last went, for the hang probe and the idle log (busy, or ignored).
/// Interlocked: the input is sent on the bot's thread and read on theirs (the SampleBot's static Bot.InputCount and
/// LastInputAt were read unsynchronised; docs/architecture.md, section 8.1).
/// </summary>
public sealed class InputStats(TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private int _count;
    private long _lastTicks;

    /// <summary>The inputs sent so far.</summary>
    public int Count => Volatile.Read(ref _count);

    /// <summary>When the last input went (UTC; <see cref="DateTime.MinValue"/> before the first).</summary>
    public DateTime LastAt => new(Interlocked.Read(ref _lastTicks), DateTimeKind.Utc);

    /// <summary>Notes an input sent now.</summary>
    public void Record()
    {
        Interlocked.Increment(ref _count);
        Interlocked.Exchange(ref _lastTicks, _time.GetUtcNow().UtcDateTime.Ticks);
    }
}
