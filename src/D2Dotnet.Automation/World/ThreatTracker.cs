using D2Dotnet.Game;
using D2Dotnet.Maps;

namespace D2Dotnet.Automation.World;

// Stage 34 of the architecture's migration: the SampleBot's Bot.Oncoming (Bot.Walk.cs, with OncomingRange and _lastSeenAt) and
// Bot.MonsterToFight (Bot.Fight.cs), moved verbatim with their comments. The travel flag and the walk under way were
// the seam's then (ILegacyCombat: the Traveler and the Walker are L3), the grid the one the bot last made (Bot._grid, not a
// new one), the missile's half width given by the composition (RangedPositioning.MissileHalfWidth, L3). The times are
// the clock's (the system's in the bot, so the same as DateTime.UtcNow). The bot's members forwarded here until stage 69.
// Stage 69 (step 9): the seam is retired. Their read is the HeartbeatPlayer's, the grid last made the IPlayerGrid's
// KnownGrid, the travel flag and the walk under way the IWalkState's (the only way this L1 read knows about the walk), and
// the fight's range the constant FightRange below (Bot.FightRange, moved; the clear's refers to it).

/// <summary>The monsters that threaten them walk: a monster to fight now, and those coming at them along the way ahead.</summary>
public sealed class ThreatTracker
{
    private readonly MonsterQueries _monsters;
    private readonly TargetBlacklist _blacklist;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IWalkState _walk;
    private readonly TimeProvider _time;
    private readonly float _missileHalfWidth;

    // Where each monster near them was seen last, for telling which come at them.
    private readonly Dictionary<UnitId, (Point At, DateTime When)> _lastSeenAt = [];

    /// <summary>Threats read through <paramref name="monsters"/>.</summary>
    /// <param name="monsters">The enemies, their immunities and experience.</param>
    /// <param name="blacklist">The monsters given up on.</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="walk">Their travel and retreat flags, and the walk under way.</param>
    /// <param name="clock">When each monster was seen.</param>
    /// <param name="missileHalfWidth">Half a missile's width, for a clear line (RangedPositioning.MissileHalfWidth).</param>
    public ThreatTracker(MonsterQueries monsters, TargetBlacklist blacklist, HeartbeatPlayer player, IPlayerGrid grid, IWalkState walk, IGameClock clock, float missileHalfWidth)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(blacklist);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _blacklist, _player, _grid, _walk, _time, _missileHalfWidth) = (monsters, blacklist, player, grid, walk, clock.Time, missileHalfWidth);
    }

    /// <summary>A new game: its unit ids are other monsters.</summary>
    public void ForgetGame()
    {
        _lastSeenAt.Clear();
        _reached.Clear();
    }

    /// <summary>How near a monster is fought, in subtiles: monsters nearer than this are fought (Bot.FightRange, moved).</summary>
    public const int FightRange = 18;

    /// <summary>How far a monster coming at them along the way is fought from, in subtiles (further than FightRange).</summary>
    public const int OncomingRange = 25;

    /// <summary>Which monsters are worth stopping for now, made anew at each look (null: those worth their experience).</summary>
    public Func<MainPlayer, Func<Monster, bool>>? Worth { get; init; }

    // What CanReach answered last for each monster, from where to where and when (a door opened since changes it).
    private readonly Dictionary<UnitId, (Point From, Point To, bool Reached, DateTime When)> _reached = [];

    /// <summary>
    /// True when a fight with <paramref name="monster"/> can begin from where the character stands: a clear line to it within casting range, or a way there not
    /// over twice <see cref="FightRange"/>. One behind a wall and far round is left by the fight, so nothing is to wait for it.
    /// </summary>
    /// <remarks>
    /// (The Ruined Fane, 2026-12-14, 21:13 to 21:18: 225 hops to and fro in five minutes. At one end something the character came for was
    /// within 18 behind a wall: the character did not hop on, and the fight left it; ten steps on foot round the wall it was out of reach,
    /// and the character hopped back.)
    /// </remarks>
    /// <param name="me">Them, as just read.</param>
    /// <param name="monster">The monster.</param>
    public bool CanReach(MainPlayer me, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(me);
        ArgumentNullException.ThrowIfNull(monster);
        if (_grid.KnownGrid is not { } grid)
            return true;
        if (_reached.TryGetValue(monster.Id, out var last) && last.From == me.Position && last.To == monster.Position && Now() - last.When < TimeSpan.FromSeconds(1))
            return last.Reached;
        var reached = InReach(grid, me.Position, monster.Position, _missileHalfWidth);
        _reached[monster.Id] = (me.Position, monster.Position, reached, Now());
        return reached;
    }

    /// <summary>The same on <paramref name="grid"/>, from one spot to another, for a missile <paramref name="missileHalfWidth"/> wide to each side.</summary>
    public static bool InReach(MapGrid grid, Point from, Point to, float missileHalfWidth)
    {
        ArgumentNullException.ThrowIfNull(grid);
        // (A search limited to the fight distance: a full one across a big level, for a monster on the far side of
        // a wall, takes seconds each.)
        // (A clear line only as far as a cast flies: a World Killer 28 off across the lava had one, and the way nearer to it led round for
        // more than 4 s; the character walked at it and back three times, and was sent to town for walking to and fro, River of Flame,
        // run3877 22:04:37 to 22:08:36, 22 December 2026.)
        return from.DistanceTo(to) <= Combat.RangedPositioning.CastRange && grid.IsLineClear(from, to, missileHalfWidth) || grid.FindPathTo(from, p => p.DistanceTo(to) <= 2, maxLength: 2 * FightRange) is not null;
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>
    /// The monsters within <see cref="OncomingRange"/> ahead of them on the way to <paramref name="target"/> (within 45°
    /// of where the path leads 10 steps on, or within 5 of the path's next 40 points) that are coming at them (moved a
    /// subtile or more towards them since last seen, in the last 3 s), or ahead and already within 12.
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
    /// A monster the character would fight now in range with a clear line (what ends a walk step early); or one coming at them
    /// along the way ahead, from further.
    /// </summary>
    public bool MonsterToFight()
    {
        var me = _player.Player();
        var grid = _grid.KnownGrid;
        // (What is to be passed by ends no step: each would end where it began.)
        var worth = Worth?.Invoke(me);
        return _monsters.Enemies(me.Position, FightRange).Any(m => !_monsters.IsImmune(me, m) && (worth?.Invoke(m) ?? (!_walk.Travelling || _monsters.GivesExperience(me, m)))
            && (grid is null || grid.IsLineClear(me.Position, m.Position, _missileHalfWidth)))
            || (_walk.CurrentWalk is var walk && Oncoming(me.Position, walk?.Target ?? default, walk?.Path).Any(m => worth?.Invoke(m) != false && !_monsters.IsImmune(me, m) && !_blacklist.GivenUp(m.Id) && !_blacklist.Hopeless(me, m)));
    }
}
