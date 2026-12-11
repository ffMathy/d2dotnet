namespace D2Dotnet.Automation.Survival;

// Moved at stage 25 of docs/architecture.md: the SampleBot's _lifeSeen queue (Bot.Survival), read by the survival check
// (how fast her life falls) and by the Diablo fight (his lightning).

/// <summary>Her life as read at the survival checks of the last 3 seconds, to see how fast it falls.</summary>
public sealed class VitalsHistory
{
    /// <summary>How long a reading is kept.</summary>
    public static TimeSpan Kept { get; } = TimeSpan.FromSeconds(3);

    // The life seen in the last seconds, to see how fast it falls.
    private readonly Queue<LifeReading> _seen = new();

    /// <summary>The readings kept, oldest first.</summary>
    public IReadOnlyCollection<LifeReading> Seen => _seen;

    /// <summary>Adds the life read at <paramref name="at"/>, and drops the readings older than <see cref="Kept"/>.</summary>
    public void Add(DateTime at, int life)
    {
        _seen.Enqueue(new LifeReading(at, life));
        while (_seen.Count > 0 && at - _seen.Peek().At > Kept)
            _seen.Dequeue();
    }

    /// <summary>Forgets every reading (a rejuvenation healed her at once: the fall before it is over).</summary>
    public void Clear() => _seen.Clear();

    /// <summary>The highest life read within <paramref name="within"/> before <paramref name="now"/>, or <paramref name="otherwise"/> with none.</summary>
    public int HighestWithin(DateTime now, TimeSpan within, int otherwise) =>
        _seen.Where(l => now - l.At < within).Select(l => l.Life).DefaultIfEmpty(otherwise).Max();
}
