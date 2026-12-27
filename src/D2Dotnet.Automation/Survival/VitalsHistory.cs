namespace D2Dotnet.Automation.Survival;

// Moved at stage 25 of the architecture's migration: the SampleBot's _lifeSeen queue (Bot.Survival), read by the survival check
// (how fast their life falls) and by the Diablo fight (their lightning). The potion controllers follow it since 2026-12-14.

/// <summary>Their life and mana as read at the survival checks of the last seconds, in one area: what the potion controllers follow.</summary>
public sealed class VitalsHistory
{
    /// <summary>How long a reading is kept: as long as a potion works (10 s), which is the integral's memory too.</summary>
    public static TimeSpan Kept { get; } = TimeSpan.FromSeconds(10);

    // The life seen in the last seconds, to see how fast it falls.
    private readonly Queue<LifeReading> _seen = new();
    private AreaId? _area;

    /// <summary>The readings kept, oldest first.</summary>
    public IReadOnlyCollection<LifeReading> Seen => _seen;

    /// <summary>Adds the life read at <paramref name="at"/>, and drops the readings older than <see cref="Kept"/>.</summary>
    public void Add(DateTime at, int life) => Add(new LifeReading(at, life));

    /// <summary>
    /// Adds a reading taken in <paramref name="area"/>; in another area than the last one's, the readings before it are
    /// forgotten (an area load, a new game, a death: what hurt them there is not here).
    /// </summary>
    public void Add(LifeReading reading, AreaId area)
    {
        if (_area != area)
            Clear();
        _area = area;
        Add(reading);
    }

    /// <summary>Forgets every reading.</summary>
    public void Clear() => _seen.Clear();

    /// <summary>The highest life read within <paramref name="within"/> before <paramref name="now"/>, or <paramref name="otherwise"/> with none.</summary>
    public int HighestWithin(DateTime now, TimeSpan within, int otherwise) =>
        _seen.Where(l => now - l.At < within).Select(l => l.Life).DefaultIfEmpty(otherwise).Max();

    /// <summary>The most life lost between two readings after one another, of those kept (0: none was).</summary>
    // (The checks come some 100 ms apart, so it is a blow, or two that met.)
    internal int HardestBlow => _seen.Zip(_seen.Skip(1), (a, b) => a.Life - b.Life).Append(0).Max();

    private void Add(LifeReading reading)
    {
        _seen.Enqueue(reading);
        while (_seen.Count > 0 && reading.At - _seen.Peek().At > Kept)
            _seen.Dequeue();
    }
}
