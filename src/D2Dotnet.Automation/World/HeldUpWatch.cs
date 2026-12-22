namespace D2Dotnet.Automation.World;

/// <summary>
/// Whether something holds the bot up: the machine busy, a stall, the system. Told of every wait of the clock, it reckons how
/// much of the last seconds its threads were kept from running, whatever the cause. The character cannot be defended by a bot that is
/// not running, so held up the character leaves a fight and stays in town until it is over
/// (<see cref="Survival.DefaultSurvivalPolicy"/>, <see cref="Navigation.HeldUpLeg"/>).
/// </summary>
/// <remarks>
/// (14 December 2026, run 2697, 13:35:15 to 13:36:02: builds on every core, waits of 50 ms took up to 516, nothing pressed for
/// four seconds, dead from 76% life with potions in the belt. In that run 72 seconds had <see cref="TooLong"/> or more behind
/// them; in the 37 minutes of the four runs before it, on a quiet machine, none.)
/// </remarks>
public sealed class HeldUpWatch
{
    /// <summary>The last seconds looked at.</summary>
    public static readonly TimeSpan Within = TimeSpan.FromSeconds(5);

    /// <summary>Held up that long within them: too long to fight.</summary>
    public static readonly TimeSpan TooLong = TimeSpan.FromSeconds(1);

    // Later than this a wait is logged as slow (GameClock.SlowThreshold), and counts here; less is ordinary.
    private static readonly TimeSpan Ordinary = TimeSpan.FromMilliseconds(200);

    private readonly TimeProvider _time;
    private readonly Lock _lock = new();
    private readonly List<(DateTimeOffset From, DateTimeOffset To)> _late = [];

    /// <summary>A watch on <paramref name="time"/>.</summary>
    public HeldUpWatch(TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(time);
        _time = time;
    }

    /// <summary>A wait that has just ended.</summary>
    /// <param name="asked">How long it was to be.</param>
    /// <param name="took">How long it was.</param>
    public void Waited(TimeSpan asked, TimeSpan took)
    {
        if (asked < TimeSpan.Zero || took - asked <= Ordinary)
            return;
        var now = _time.GetUtcNow();
        lock (_lock)
        {
            _late.RemoveAll(l => now - l.To > Within);
            _late.Add((now - (took - asked), now));
        }
    }

    /// <summary>How long the character was held up within the last seconds (the same moment on two threads counted once).</summary>
    public TimeSpan Lately
    {
        get
        {
            var now = _time.GetUtcNow();
            var (since, total) = (now - Within, TimeSpan.Zero);
            lock (_lock)
            {
                var counted = since;
                foreach (var (from, to) in _late.OrderBy(l => l.From))
                {
                    if (to <= counted)
                        continue;
                    total += to - (from > counted ? from : counted);
                    counted = to;
                }
            }

            return total;
        }
    }

    /// <summary>True while the character is held up too much to fight.</summary>
    public bool IsHeldUp => Lately >= TooLong;
}
