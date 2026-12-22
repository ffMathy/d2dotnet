namespace D2Dotnet.Automation.Diagnostics;

/// <summary>
/// The time a part of their work takes, with that of the parts inside it apart ("picking up on the way took 39 s" was a trip
/// to town to sell within it): each ends with its own time, and adds its whole to the one round it.
/// </summary>
public sealed class SpentTime : IDisposable
{
    private static readonly AsyncLocal<SpentTime?> Now = new();

    private readonly TimeProvider _time;
    private readonly string _what;
    private readonly long _start;
    private readonly SpentTime? _outer;
    private readonly List<(string What, double Milliseconds)> _within = [];

    /// <summary>Begins <paramref name="what"/>, until disposed.</summary>
    /// <param name="time">The time.</param>
    /// <param name="what">The part, as the lines name it.</param>
    public SpentTime(TimeProvider time, string what)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(what);
        (_time, _what, _outer) = (time, what, Now.Value);
        _start = time.GetTimestamp();
        Now.Value = this;
    }

    /// <summary>What it took so far, the parts inside it left out.</summary>
    public double OwnMilliseconds => _time.GetElapsedTime(_start).TotalMilliseconds - _within.Sum(w => w.Milliseconds);

    /// <summary>The parts inside it of over 100 ms, the longest first: " (and 5,200 ms of fighting)"; empty when there was none.</summary>
    public string Within()
    {
        var parts = _within.GroupBy(w => w.What, StringComparer.Ordinal).Select(g => (g.Key, Milliseconds: g.Sum(w => w.Milliseconds)))
            .Where(w => w.Milliseconds > 100).OrderByDescending(w => w.Milliseconds).Select(w => FormattableString.Invariant($"{w.Milliseconds:F0} ms of {w.Key}")).ToList();
        return parts.Count == 0 ? "" : $" (and {string.Join(", ", parts)})";
    }

    /// <summary>Ends it.</summary>
    public void Dispose()
    {
        _outer?._within.Add((_what, _time.GetElapsedTime(_start).TotalMilliseconds));
        Now.Value = _outer;
    }
}
