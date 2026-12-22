using D2Dotnet.Automation.Persistence;

namespace D2Dotnet.Automation.Activities;

// Stage 52 of the architecture's migration (.claude/rules/state-lifetimes.md): the SampleBot's QuestRunner kept the areas that drove them out while
// levelling (_tooHardToLevel, kept in too-hard-to-level.txt, and _drivenOutOnce, the first flight at a level, kept only
// for the run). Moved verbatim here; the levelling's area choice and the level policy share one memory.

/// <summary>How a flight out of a levelling area was counted.</summary>
public enum DrivenOutCount
{
    /// <summary>The first time at this level: a trip to town to heal, not an area too hard.</summary>
    FirstTime,

    /// <summary>The second time at this level: the area is too hard until the character gains one (newly kept).</summary>
    TooHard,

    /// <summary>Already known as too hard at this level.</summary>
    AlreadyTooHard,

    /// <summary>Not counted: the trip gave a good part of a level all the same.</summary>
    WorthIt,

    /// <summary>Not counted: what the place is to them is judged by what its monsters can do (<see cref="AreaDifficultyMemory.DangerIsJudged"/>).</summary>
    Judged,
}

/// <summary>
/// The areas the character was driven out of while levelling, with the level the character had: left out until the character gains one. Kept across
/// restarts in an <see cref="IAreaDifficultyStore"/>. And what each area gave: its experience over the time its
/// trips took, the flights and the way back included, kept too (<see cref="Yields"/>).
/// </summary>
public sealed class AreaDifficultyMemory
{
    private readonly IAreaDifficultyStore _store;

    // The areas the character was driven out of while levelling, with the level the character had (left out until the character gains one).
    // (Kept in a file: a restart of the bot sent them back through Act 4's four areas, an hour of flights, before the
    // levelling went to Act 3 again.)
    private readonly HashSet<(AreaId Area, int Level)> _tooHardToLevel;

    private readonly HashSet<(AreaId, int)> _drivenOutOnce = [];

    // What each area's trips gave and took, and the last trip: when it began and ended (its end open till the next begins:
    // the town, the new game and the way back are its price), and the part of a level it gave.
    private readonly Dictionary<AreaId, (double Experience, TimeSpan Time, int Trips)> _trips = [];
    private (AreaId Area, DateTime Began, DateTime? Ended, double LevelShare)? _last;

    /// <summary>The part of a level a trip gives from which a flight at its end does not count against the area.</summary>
    public const double WorthAFlight = 0.05;

    // The most a trip is charged for what comes after it: a quest or an errand in between is not its price.
    private static readonly TimeSpan MostAfter = TimeSpan.FromMinutes(5);

    /// <summary>
    /// True when the levelling's places are chosen by what their monsters can do to them (<c>IPlaceDanger</c> over
    /// <c>IThreatAssessment</c>): then no flight closes one, as that is the one judgement of danger, and what the flights cost
    /// is in the experience a minute (<see cref="RateOf"/>). Only a death does, the first one, until the character gains a level: it shows
    /// that the judgement missed something there.
    /// </summary>
    // (Durance of Hate 2 gave 200,000 a minute, four times any other place, and was closed at level 66 for two flights from the
    // Stygian Dolls' blasts, which are dodged and counted since. 14 December 2026.)
    public bool DangerIsJudged { get; init; }

    /// <summary>What the areas gave, kept across restarts. Null: known for this run only.</summary>
    public IAreaYieldStore? Yields { get; init; }

    /// <summary>Whose the yields are, and on which difficulty; null while it cannot be told.</summary>
    public Func<(string Character, Difficulty Difficulty)?>? Who { get; init; }

    // What an area gave is tried anew after so long: what made it poor (a fault of the bot's, worse gear) may be gone.
    private static readonly TimeSpan Remembered = TimeSpan.FromHours(6);

    private readonly Dictionary<AreaId, DateTime> _lastTrip = [];
    private (string Character, Difficulty Difficulty)? _whose;
    private int _level;

    // The trips at other levels: what they gave tells nothing now, how long they took does.
    private readonly Dictionary<AreaId, AreaYield> _before = [];

    /// <summary>
    /// The character chooses where to level at <paramref name="level"/>: what the areas gave them at it before a restart is known again. (It
    /// takes two trips to tell, and at each restart the character made them in the poor areas again: 73 % of the time in those two that gave
    /// a quarter of the others, 14 December 2026.)
    /// </summary>
    public void Recall(int level, DateTime now)
    {
        // (What an area gave at the level before is not what it gives now: ten levels above its monsters the character gets a tenth.)
        if (_level != level && _level > 0)
        {
            foreach (var (area, sum) in _trips)
                _before[area] = new AreaYield(area, _level, sum.Experience, sum.Time, sum.Trips, _lastTrip.GetValueOrDefault(area));
            _trips.Clear();
        }

        _level = level;
        if (Yields is not { } yields || Who?.Invoke() is not { } who || who == _whose)
            return;
        if (_whose is not null) // (another difficulty: its monsters are others)
        {
            _trips.Clear();
            _lastTrip.Clear();
            _before.Clear();
        }

        _whose = who;
        var kept = yields.Load(who.Character, who.Difficulty);
        foreach (var other in kept.Where(y => y.Level != level || now - y.Last >= Remembered))
            _before.TryAdd(other.Area, other);
        foreach (var known in kept.Where(y => y.Level == level && now - y.Last < Remembered))
            if (_trips.TryAdd(known.Area, (known.Experience, known.Time, known.Trips)))
                _lastTrip[known.Area] = known.Last;
    }

    private void Keep()
    {
        if (Yields is { } yields && _whose is { } who)
            yields.Save(who.Character, who.Difficulty, _trips.Select(t => new AreaYield(t.Key, _level, t.Value.Experience, t.Value.Time, t.Value.Trips, _lastTrip.GetValueOrDefault(t.Key)))
                .Concat(_before.Values.Where(b => !_trips.ContainsKey(b.Area))));
    }

    /// <summary>A trip to level in <paramref name="area"/> begins (the last one's price is known now).</summary>
    public void TripBegins(AreaId area, DateTime now)
    {
        Settle(now);
        _last = (area, now, null, 0);
    }

    /// <summary>The trip ended, having given <paramref name="experience"/>, <paramref name="levelShare"/> of a level (1: a whole one).</summary>
    public void TripEnds(double experience, double levelShare, DateTime now)
    {
        if (_last is not { Ended: null } trip)
            return;
        _last = trip with { Ended = now, LevelShare = levelShare };
        var sum = _trips.GetValueOrDefault(trip.Area);
        _trips[trip.Area] = (sum.Experience + Math.Max(0, experience), sum.Time + (now - trip.Began), sum.Trips + 1);
        _lastTrip[trip.Area] = now;
        Keep();
    }

    private void Settle(DateTime now)
    {
        if (_last is not { Ended: { } ended } trip || !_trips.TryGetValue(trip.Area, out var sum))
            return;
        var after = now - ended;
        _trips[trip.Area] = sum with { Time = sum.Time + (after < MostAfter ? after : MostAfter) };
        _last = null;
        Keep();
    }

    /// <summary>The experience a minute <paramref name="area"/> gave, over two trips or more; null when not known yet.</summary>
    public double? RateOf(AreaId area) =>
        _trips.TryGetValue(area, out var sum) && sum.Trips >= 2 && sum.Time > TimeSpan.Zero ? sum.Experience / sum.Time.TotalMinutes : null;

    /// <summary>
    /// How long a trip to <paramref name="area"/> takes, the way there and back and the new game with it, at whatever level it was
    /// made; where the character has not levelled yet, as long as those the character knows take; null when there are none.
    /// </summary>
    /// <param name="area">The area.</param>
    public TimeSpan? TripTo(AreaId area)
    {
        (TimeSpan Time, int Trips) Of(AreaId place) => _trips.TryGetValue(place, out var now) ? (now.Time, now.Trips)
            : _before.TryGetValue(place, out var then) ? (then.Time, then.Trips) : default;
        var own = Of(area);
        if (own.Trips > 0)
            return own.Time / own.Trips;
        var all = _trips.Keys.Union(_before.Keys).Select(Of).Where(t => t.Trips > 0).ToList();
        return all.Count == 0 ? null : all.Aggregate(TimeSpan.Zero, (sum, t) => sum + t.Time) / all.Sum(t => t.Trips);
    }

    /// <summary>A memory read from, and kept in, <paramref name="store"/>.</summary>
    public AreaDifficultyMemory(IAreaDifficultyStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _tooHardToLevel = [.. store.Load()];
    }

    /// <summary>True when <paramref name="area"/> drove them out twice at <paramref name="level"/>.</summary>
    public bool IsTooHard(AreaId area, int level) => _tooHardToLevel.Contains((area, level));

    /// <summary>
    /// Counts a flight out of <paramref name="area"/> at <paramref name="level"/>: the first is only noted, the second
    /// makes the area too hard at that level (kept in the store). A trip that gave <see cref="WorthAFlight"/> of a level or
    /// more does not count, unless the character <paramref name="died"/>: what an area gives decides, not that the character comes home hurt.
    /// </summary>
    // (At 60 and 61 the River of Flame, the City of the Damned and the Plains of Despair came off the list by their second
    // flight, after trips of 2 million and more, a third of a level in 3 minutes.)
    public DrivenOutCount DrivenOut(AreaId area, int level, bool died = false)
    {
        if (DangerIsJudged && !died)
            return DrivenOutCount.Judged;
        if (!died && _last is { Ended: not null } trip && trip.Area == area && trip.LevelShare >= WorthAFlight)
            return DrivenOutCount.WorthIt;
        // (The second time at the level: once is a trip to town to heal, not an area too hard. On the first each,
        // the character went from the Throne of Destruction down to the Glacial Trail at level 42, levelling for next to nothing.)
        if (_drivenOutOnce.Add((area, level)) && !DangerIsJudged)
            return DrivenOutCount.FirstTime;
        if (!_tooHardToLevel.Add((area, level)))
            return DrivenOutCount.AlreadyTooHard;
        _store.Save(_tooHardToLevel); // only a memory across restarts
        return DrivenOutCount.TooHard;
    }
}
