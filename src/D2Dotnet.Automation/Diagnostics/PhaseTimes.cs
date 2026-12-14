namespace D2Dotnet.Automation.Diagnostics;

/// <summary>How long each phase of something long took, in a line: "leaving 1,200 ms, the menus 900 ms, loading 14,000 ms".</summary>
/// <param name="time">The time; the first phase begins now.</param>
public sealed class PhaseTimes(TimeProvider time)
{
    private readonly List<string> _phases = [];
    private long _since = time.GetTimestamp();

    /// <summary>The phase now over was <paramref name="phase"/>; the next begins.</summary>
    /// <param name="phase">Its name in the line.</param>
    public void Ended(string phase)
    {
        _phases.Add(FormattableString.Invariant($"{phase} {time.GetElapsedTime(_since).TotalMilliseconds:F0} ms"));
        _since = time.GetTimestamp();
    }

    /// <summary>The phases so far.</summary>
    public override string ToString() => string.Join(", ", _phases);
}
