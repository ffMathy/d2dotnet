namespace D2Dotnet.Overlay;

/// <summary>
/// A value read again at most once per <see cref="Interval"/> (the monsters ten times a second, the character and the
/// quests once a second), shared by the contributors (docs/architecture.md, section 8.1). The read is given the last
/// value, which it may keep (a read while the game loads). Not thread-safe: one contributor's, on the overlay's thread.
/// </summary>
/// <typeparam name="T">The value.</typeparam>
public sealed class Throttled<T>
{
    private DateTime? _readAt;

    /// <summary>A value read at most once per <paramref name="interval"/>, <paramref name="initial"/> until the first read.</summary>
    public Throttled(TimeSpan interval, T initial)
    {
        Interval = interval;
        Value = initial;
    }

    /// <summary>The least time between two reads.</summary>
    public TimeSpan Interval { get; }

    /// <summary>The value last read.</summary>
    public T Value { get; private set; }

    /// <summary>
    /// The value: read by <paramref name="read"/> (given the last) when <see cref="Interval"/> passed since the last read
    /// at <paramref name="now"/>, else the last. The time of the read is kept before it runs, so a read that throws is
    /// not tried again before the interval passed (as the SampleBot's overlay did).
    /// </summary>
    public T Get(DateTime now, Func<T, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);
        if (_readAt is { } at && now - at < Interval)
            return Value;
        _readAt = now;
        Value = read(Value);
        return Value;
    }
}
