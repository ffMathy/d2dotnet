using D2Dotnet.Automation.Migration;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 34 of docs/architecture.md: the SampleBot's Bot.Oncoming (Bot.Walk.cs, with OncomingRange and _lastSeenAt) and
// Bot.MonsterToFight (Bot.Fight.cs), moved verbatim with their comments. The travel flag and the walk under way are
// the seam's (ILegacyCombat: the Traveler and the Walker are L3), the grid the one the bot last made (Bot._grid, not a
// new one), the missile's half width given by the composition (RangedPositioning.MissileHalfWidth, L3). The times are
// the clock's (the system's in the bot, so the same as DateTime.UtcNow). The bot's members forward here.

/// <summary>The monsters that threaten her walk: a monster to fight now, and those coming at her along the way ahead.</summary>
public sealed class ThreatTracker
{
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly ILegacyCombat _legacy;
    private readonly TimeProvider _time;
    private readonly float _missileHalfWidth;

    // Where each monster near her was seen last, for telling which come at her.
    private readonly Dictionary<UnitId, (Point At, DateTime When)> _lastSeenAt = [];

    /// <summary>Threats read through <paramref name="monsters"/>.</summary>
    /// <param name="monsters">The enemies, their immunities and experience.</param>
    /// <param name="blacklist">The monsters given up on.</param>
    /// <param name="legacy">Her read, the grid, the travel flag and the walk under way.</param>
    /// <param name="clock">When each monster was seen.</param>
    /// <param name="missileHalfWidth">Half a missile's width, for a clear line (RangedPositioning.MissileHalfWidth).</param>
    public ThreatTracker(MonsterQueries monsters, TargetBlacklist blacklist, ILegacyCombat legacy, IGameClock clock, float missileHalfWidth)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _blacklist, _legacy, _time, _missileHalfWidth) = (monsters, blacklist, legacy, clock.Time, missileHalfWidth);
    }

    /// <summary>How far a monster coming at her along the way is fought from, in subtiles (further than FightRange).</summary>
    public const int OncomingRange = 25;

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The monsters within <see cref="OncomingRange"/> ahead of her on the way to <paramref name="target"/> (within 45°
    /// of where the path leads 10 steps on, or within 5 of the path's next 40 points) that are coming at her (moved a
    /// subtile or more towards her since last seen, in the last 3 s), or ahead and already within 12.
    /// </summary>
    public List<Monster> Oncoming(Point me, Point target, IReadOnlyList<Point>? path)
    {
        var now = Now();
        var ahead = path is { Count: > 0 } ? path[Math.Min(10, path.Count - 1)] : target;
        double ax = ahead.X - me.X, ay = ahead.Y - me.Y;
        var aheadLength = Math.Sqrt(ax * ax + ay * ay);
        var next = path?.Take(40).ToList() ?? [];
        var found = new List<Monster>();
        foreach (var m in _monsters.Enemies(me, OncomingRange))
        {
            double mx = m.Position.X - me.X, my = m.Position.Y - me.Y;
            var distance = Math.Sqrt(mx * mx + my * my);
            var inFront = (aheadLength >= 1 && distance >= 1 && (mx * ax + my * ay) / (distance * aheadLength) >= Math.Cos(Math.PI / 4))
                          || next.Any(p => p.DistanceTo(m.Position) <= 5);
            var coming = _lastSeenAt.TryGetValue(m.Id, out var was) && now - was.When < TimeSpan.FromSeconds(3)
                         && was.At.DistanceTo(m.Position) >= 1
                         && (m.Position.X - was.At.X) * -mx + (m.Position.Y - was.At.Y) * -my > 0;
            if (!_lastSeenAt.TryGetValue(m.Id, out var last) || now - last.When > TimeSpan.FromSeconds(0.4))
                _lastSeenAt[m.Id] = (m.Position, now);
            if (inFront && (coming || distance <= 12))
                found.Add(m);
        }

        if (_lastSeenAt.Count > 300)
        {
            foreach (var old in _lastSeenAt.Where(kv => now - kv.Value.When > TimeSpan.FromSeconds(10)).Select(kv => kv.Key).ToList())
                _lastSeenAt.Remove(old);
        }

        return found;
    }

    /// <summary>
    /// A monster she would fight now in range with a clear line (what ends a walk step early); or one coming at her
    /// along the way ahead, from further.
    /// </summary>
    public bool MonsterToFight()
    {
        var me = _legacy.Player();
        var grid = _legacy.KnownGrid;
        return _monsters.Enemies(me.Position, _legacy.FightRange).Any(m => !_monsters.IsImmune(me, m) && (!_legacy.Travelling || _monsters.GivesExperience(me, m))
            && (grid is null || grid.IsLineClear(me.Position, m.Position, _missileHalfWidth)))
            || (_legacy.CurrentWalk is var walk && Oncoming(me.Position, walk?.Target ?? default, walk?.Path).Any(m => !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m)));
    }
}
