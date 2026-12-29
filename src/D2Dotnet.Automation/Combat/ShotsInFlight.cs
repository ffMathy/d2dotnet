using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Their shots that have left their hand and not arrived yet, each with whom it went at, and the blasts of theirs still coming down:
/// what they will take off a monster by <see cref="SkillOnTarget"/>, against the life it has left. While that is enough to
/// kill it, not another is sent at it; once a shot has hit or missed, what is left of its life decides anew.
/// </summary>
/// <remarks>
/// A shot is known to be off by its missile in the game's memory, or by the mana it cost, whichever is seen first; it is over
/// when its missile is gone, or when it should have arrived. A Frozen Orb is one shot too: its centre is followed, and what
/// its bolts still to come will do to each monster about is told from the tables (<see cref="SprayForecast"/>). A Charged
/// Bolt's many wander, what they do to one target cannot be told, and with those the character fires on as before.
/// </remarks>
public sealed class ShotsInFlight
{
    // The mana and the missile of one cast are seen this close together (the fastest casts are 7 frames, 280 ms, apart).
    private static readonly TimeSpan SameCast = TimeSpan.FromMilliseconds(240);

    // How long after it should have arrived a missile still flying has missed; and how long one that has hit still counts, for the
    // monster's life to be read after it.
    private static readonly TimeSpan Late = TimeSpan.FromMilliseconds(250), ToBeRead = TimeSpan.FromMilliseconds(60);

    // A missile of theirs this near them was sent just now, in subtiles.
    private const int FromOwnHand = 12;

    // So far past where it was aimed, in subtiles, a missile has gone by what stands there: more than the widest monster and a look's flight.
    private const int WellPast = 5;

    private sealed class Shot(UnitId target, SkillId skill, Point at, int radius, DateTimeOffset off, DateTimeOffset arrives)
    {
        public UnitId Target { get; } = target;

        public SkillId Skill { get; } = skill;

        public Point At { get; } = at;

        public int Radius { get; } = radius;

        /// <summary>Its target's life when it left, in percent, whether it takes enough off that for it to be seen, and how much, in percent.</summary>
        public (int Life, bool Shows, double Takes) Before { get; init; }

        public DateTimeOffset Off { get; } = off;

        public DateTimeOffset Arrives { get; } = arrives;

        public UnitId? Missile { get; set; }

        public bool Paid { get; set; }

        /// <summary>For one that sends out others: how, from where it left, and when it burst (null: it flies).</summary>
        public MissileSpray? Spray { get; init; }

        public Point From { get; init; }

        public DateTimeOffset? Burst { get; set; }

        /// <summary>Where its missile was last seen.</summary>
        public Point? Seen { get; set; }

        /// <summary>When it counts no more.</summary>
        public DateTimeOffset Over { get; set; } = arrives + ToBeRead;
    }

    private readonly SkillOnTarget _on;
    private readonly SkillCooldowns _blasts;
    private readonly GameReader _reader;
    private readonly TimeProvider _time;
    private readonly Func<SkillTraits> _traits;
    // So many standard deviations below the middle: what is done at least in 95 of 100.
    private const double Sure = 1.645;

    private readonly SkillMana _mana;
    private readonly ILogger _logger;
    private readonly List<Shot> _shots = [];
    private HashSet<UnitId> _missiles = [];
    private (Monster Target, SkillId Skill, Point At, int Mana, Point From)? _aimed;

    // Those that should die of what is on its way: their life then, the share of it expected, and whether the character has left them for another.
    // Gone: when the last of it was over with the monster still standing, and its life then.
    private readonly Dictionary<UnitId, (Monster Then, double Share, double OfBlasts, DateTimeOffset Since, bool Left, (DateTimeOffset At, int Life)? Gone)> _doomed = [];
    private readonly Dictionary<UnitId, string> _ended = [];
    // Those their shots fly through where they stand: how many did, where it stood, and in which mode.
    private readonly Dictionary<UnitId, (int Times, Point At, uint Mode)> _flownThrough = [];
    // Shots that are over, until the life they took shows; and those at whom shot after shot ended before it and took nothing: how many, where it
    // stood, and from where they went.
    private readonly List<(Shot Shot, DateTimeOffset At)> _toJudge = [];
    private readonly Dictionary<UnitId, (int Times, Point At, Point From)> _stopped = [];
    // Those that lived through what came down on them, and stand there still: where, and the share of it that was done.
    // (A champion Bone Archer beside a wall lived through "enough" seven times, 112 to 200 % of its life from above each time: 52 s, 16 of them
    // waiting for the storm and the rest mostly Ice Bolts for the little said to be left; run4194 23:41:54-23:42:46, 26 December 2026.
    // Of 49 such survivors since run4160 a storm had done nothing at all to 26.)
    private readonly Dictionary<UnitId, (Point At, double Share)> _livedThrough = [];
    private int _counted, _died, _fromAbove, _fromAboveDied;

    // So many of those in a row are something in the way that the map does not show, not a miss.
    private const int Stopped = 3;

    // So long after the last of it is over, the life it took is looked for: told a survivor sooner, half of them were dead a
    // moment later without another shot (live, 2026-12-14).
    private static readonly TimeSpan ToShow = TimeSpan.FromMilliseconds(400);

    /// <summary>The shots, read from the game.</summary>
    /// <param name="onTarget">What a skill takes off a monster, and the life that has left.</param>
    /// <param name="blasts">What of theirs is still to come down.</param>
    /// <param name="reader">The missiles and the monsters.</param>
    /// <param name="mana">What a cast costs.</param>
    /// <param name="time">The time.</param>
    /// <param name="traits">Each skill's missiles and their speed.</param>
    /// <param name="logger">The log lines.</param>
    public ShotsInFlight(SkillOnTarget onTarget, SkillCooldowns blasts, GameReader reader, SkillMana mana, TimeProvider time, Func<SkillTraits> traits, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(onTarget);
        ArgumentNullException.ThrowIfNull(blasts);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(mana);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(traits);
        (_on, _blasts, _reader, _mana, _time, _traits, _logger) = (onTarget, blasts, reader, mana, time, traits, logger ?? NullLogger.Instance);
    }

    /// <summary>A new game: its monsters and missiles are others.</summary>
    public void ForgetGame()
    {
        _shots.Clear();
        _missiles.Clear();
        _doomed.Clear();
        _ended.Clear();
        _flownThrough.Clear();
        _toJudge.Clear();
        _stopped.Clear();
        _livedThrough.Clear();
        _aimed = null;
    }

    /// <summary>The character casts <paramref name="skill"/> at <paramref name="target"/> from now on: the next shot seen is for it.</summary>
    /// <param name="player">Them, with the mana the character has before it.</param>
    /// <param name="skill">The skill.</param>
    /// <param name="target">The monster.</param>
    /// <param name="at">Where the cast is aimed: the monster, or ahead of it.</param>
    /// <param name="starts">True at the first click of a burst: what their mana fell by before it (a teleport, a Meteor) is no shot.</param>
    public void Aimed(MainPlayer player, SkillId skill, Monster target, Point at, bool starts = false)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(target);
        if (_on.FamilyOf(skill) is not (SkillFamily.Flying or SkillFamily.Spraying))
        {
            _aimed = null;
            return;
        }

        // (The missiles there before the first shot of a burst are not of it.)
        if (_aimed is not { } before || before.Skill != skill)
            _missiles = [.. Character(skill, player.Position).Select(m => m.Id)];
        _aimed = (target, skill, at, !starts && _aimed is { } same && same.Skill == skill ? same.Mana : player.GetStat(StatId.Mana) ?? 0, player.Position);
    }

    /// <summary>Reads which shots have left since the last look, and which have hit or missed.</summary>
    /// <param name="player">Them, read now.</param>
    public void Look(MainPlayer player)
    {
        ArgumentNullException.ThrowIfNull(player);
        var now = _time.GetUtcNow();
        var mana = player.GetStat(StatId.Mana) ?? 0;
        if (_aimed is { } aimed)
        {
            var character = Character(aimed.Skill, player.Position);
            // (Two tables of units may both have the missile of one cast: those seen at once are one shot.)
            var fresh = character.Where(m => !_missiles.Contains(m.Id) && m.Position.DistanceTo(player.Position) <= FromOwnHand).ToList();
            if (fresh.Count > 0)
            {
                var shot = _shots.FindLast(s => s.Skill == aimed.Skill && s.Missile is null && now - s.Off <= SameCast) ?? Off(player, aimed, now);
                shot.Missile = fresh[^1].Id;
            }

            var cost = _mana.ManaCostOf(player, aimed.Skill);
            // (The character stands to cast: somewhere else now, the mana went on getting there.)
            if (cost > 0 && player.Position.DistanceTo(aimed.From) <= 2 && aimed.Mana - mana >= Math.Max(1, cost / 2))
            {
                var shot = _shots.FindLast(s => s.Skill == aimed.Skill && !s.Paid && now - s.Off <= SameCast) ?? Off(player, aimed, now);
                shot.Paid = true;
            }

            _aimed = aimed with { Mana = mana };
            _missiles = [.. character.Select(m => m.Id)];
        }

        if (_shots.Count > 0)
        {
            var flying = new Dictionary<UnitId, Point>();
            foreach (var missile in _reader.ReadMissiles())
                flying[missile.Id] = missile.Position;
            foreach (var shot in _shots.Where(s => s.Missile is not null))
            {
                if (flying.TryGetValue(shot.Missile!.Value, out var seen))
                    shot.Seen = seen;
                if (shot.Spray is { } spray)
                {
                    // (Gone, it has burst: early on a wall, else at the end of its way. What it sent out flies on.)
                    if (shot.Burst is null && !flying.ContainsKey(shot.Missile!.Value))
                        (shot.Burst, shot.Over) = (now, now + SprayForecast.After(spray));
                    continue;
                }

                // (Gone is hit, that or something in its way; still there long after is past it.)
                shot.Over = flying.ContainsKey(shot.Missile!.Value) ? shot.Arrives + Late : shot.Over < now + ToBeRead ? shot.Over : now + ToBeRead;
            }

            NoteHowTheyEnded(now);
            NoteFlownThrough(now);
            _toJudge.AddRange(_shots.Where(s => s.Over <= now && s.Spray is null && s.Before.Shows
                && s.Seen is { } seen && seen.DistanceTo(s.From) <= s.At.DistanceTo(s.From)).Select(s => (s, now + ToShow)));
            _shots.RemoveAll(s => s.Over <= now);
        }

        NoteStopped(now);
        TellWhatBecameOfThem(player, now);
    }

    // A shot that ended before one standing still and took next to nothing of what it takes: something is in the way that the map does not
    // show. (Ten Bone Spears in a row at a Devilkin 11 away, its life 25 % to 24 % by the golem's blows: run4117 22:31:48-22:31:55.)
    private void NoteStopped(DateTimeOffset now)
    {
        if (!_toJudge.Exists(j => j.At <= now))
            return;
        var about = _reader.ReadMonsters().ToDictionary(m => m.Id);
        foreach (var (shot, _) in _toJudge.Where(j => j.At <= now))
        {
            if (!about.TryGetValue(shot.Target, out var target) || !(target.LifePercent > 0) || target.Position.DistanceTo(shot.At) > 1.5
                || shot.Before.Life - target.LifePercent > shot.Before.Takes / 10)
                _stopped.Remove(shot.Target);
            else
                _stopped[shot.Target] = _stopped.TryGetValue(shot.Target, out var known) && known.At == target.Position && known.From.DistanceTo(shot.From) <= 1.5
                    ? known with { Times = known.Times + 1 } : (1, target.Position, shot.From);
        }

        _toJudge.RemoveAll(j => j.At <= now);
    }

    /// <summary>
    /// True when their last shots at the monster, from where the character stands to where it stands, all ended before it and took nothing off it:
    /// something the map does not show is in the way. A yes is said once; the shots after it are counted anew.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster, as read now.</param>
    public bool StoppedShort(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        return _stopped.TryGetValue(monster.Id, out var known) && known.Times >= Stopped && known.At == monster.Position
            && known.From.DistanceTo(player.Position) <= 1.5 && _stopped.Remove(monster.Id);
    }

    // So near one that wanders comes to what it hits; further off it went by. (Of 660 bursts of Tornados, those that came within 2 hurt their target
    // four times as often as those that stayed 4 off or more; runs 4406 to 4413, 29 December 2026.)
    private const int WentPast = 3;

    /// <summary>
    /// A burst of missiles that wander (a Druid's Tornado zigzags as a Charged Bolt does) is over: when none came near one that stood still, nor hurt it, it counts as a shot that
    /// ended before it (<see cref="StoppedShort"/>). From one spot they swerve the same way again, into a wall beside a line that is clear.
    /// (Thirteen Tornados at a Spike Fiend 6 off, each two steps to one side into the wall three steps beside the line: run4413 08:35:39-08:35:52, 29 December 2026.)
    /// </summary>
    /// <param name="from">Where the character cast from.</param>
    /// <param name="before">The target as the burst began.</param>
    /// <param name="after">The target now; null when it is gone.</param>
    /// <param name="nearest">How near the nearest of them came to it; null when none was seen.</param>
    internal void WentBy(Point from, Monster before, Monster? after, double? nearest)
    {
        if (after is null || after.Position.DistanceTo(before.Position) > 1.5 || after.LifePercent < before.LifePercent - 1)
            _stopped.Remove(before.Id);
        else if (nearest >= WentPast)
            _stopped[before.Id] = _stopped.TryGetValue(before.Id, out var known) && known.At == after.Position && known.From.DistanceTo(from) <= 1.5
                ? known with { Times = known.Times + 1 } : (1, after.Position, from);
    }

    // Where the last shot at each that should die of it ended, for the line of one that lived: short of it on something in the way,
    // past it, or at it (the look before a hit is up to a look's flight short).
    private void NoteHowTheyEnded(DateTimeOffset now)
    {
        var over = _shots.Where(s => s.Over <= now && s.Spray is null && _doomed.ContainsKey(s.Target)).ToList();
        if (over.Count == 0)
            return;
        var about = _reader.ReadMonsters();
        foreach (var shot in over)
        {
            if (shot.Seen is not { } last)
            {
                _ended[shot.Target] = $"{shot.Skill}: its missile not seen";
                continue;
            }

            var target = about.FirstOrDefault(m => m.Id == shot.Target);
            var other = about.Where(m => m.Id != shot.Target && m.LifePercent > 0).MinBy(m => m.Position.DistanceTo(last));
            _ended[shot.Target] = $"{shot.Skill}: last seen {last.DistanceTo(shot.From):F0} of {shot.At.DistanceTo(shot.From):F0} on its way, {last.DistanceTo(shot.At):F0} from where it was aimed"
                + (target is null ? "" : $", {last.DistanceTo(target.Position):F0} from its target, which is {target.Position.DistanceTo(shot.At):F0} from there (mode {target.Mode})")
                + (other is null ? "" : $"; the {other.Class} {other.Position.DistanceTo(last):F0} from it");
        }
    }

    // A shot that went on past one standing where it was aimed, and took nothing off it, went through it: it is hidden, under the
    // water or the ground, whatever its mode says. (A Slime Prince lay in the mode of one standing, with 16 Fire Balls and Meteors
    // put through it in 30 s, live, 2026-12-15.)
    private void NoteFlownThrough(DateTimeOffset now)
    {
        var over = _shots.Where(s => s.Over <= now && s.Spray is null && s.Before.Shows && s.Seen is { } seen
            && seen.DistanceTo(s.From) >= s.At.DistanceTo(s.From) + WellPast).ToList();
        if (over.Count == 0)
            return;
        var about = _reader.ReadMonsters().ToDictionary(m => m.Id);
        foreach (var shot in over)
        {
            if (!about.TryGetValue(shot.Target, out var target) || target.Position.DistanceTo(shot.At) > 1.5)
                continue;
            if ((target.LifePercent ?? 0) < shot.Before.Life)
            {
                _flownThrough.Remove(shot.Target);
                continue;
            }

            var times = _flownThrough.TryGetValue(shot.Target, out var known) && known.At == target.Position && known.Mode == target.Mode ? known.Times + 1 : 1;
            _flownThrough[shot.Target] = (times, target.Position, target.Mode);
            if (times == ToBelieve(target))
                Log($"{target.Class} {target.Id.Value} cannot be hit where it is: {times} of their shots went through it (mode {target.Mode}). Left until it moves.");
        }
    }

    // (One that hides under the water: the first says it. Any other may have been missed by a hair once.)
    private static int ToBelieve(Monster monster) => monster.CanSubmerge ? 1 : 2;

    /// <summary>True while their shots fly through the monster: until it moves, or does something else than it did then.</summary>
    /// <param name="monster">The monster's id.</param>
    public bool FliesThrough(UnitId monster)
    {
        if (!_flownThrough.TryGetValue(monster, out var known) || _reader.ReadMonsters().FirstOrDefault(m => m.Id == monster) is not { } now)
            return false;
        if (now.Position == known.At && now.Mode == known.Mode)
            return known.Times >= ToBelieve(now);
        _flownThrough.Remove(monster);
        return false;
    }

    // What a shot shows on the life of the one it is at: a twentieth of what that has left, or more.
    private (int Life, bool Shows, double Takes) LifeBefore(MainPlayer player, (Monster Target, SkillId Skill, Point At, int Mana, Point From) aimed)
    {
        var percent = aimed.Target.LifePercent ?? 0;
        if (_on.LifeLeft(player, aimed.Target) is not (> 0 and var life))
            return (percent, false, 0);
        var share = _on.DamageTo(player, aimed.Skill, aimed.Target) / life;
        return (percent, share >= 0.05, Math.Min(1, share) * percent);
    }

    private Shot Off(MainPlayer player, (Monster Target, SkillId Skill, Point At, int Mana, Point From) aimed, DateTimeOffset now)
    {
        var trait = _traits().Find(aimed.Skill);
        if (trait?.Spray is { } spray)
        {
            var burst = now + TimeSpan.FromSeconds(spray.Frames / 25.0);
            var sprayed = new Shot(aimed.Target.Id, aimed.Skill, aimed.At, 0, now, burst) { Spray = spray, From = player.Position, Over = burst + SprayForecast.After(spray) };
            _shots.Add(sprayed);
            return sprayed;
        }

        var velocity = trait?.MissileVelocity ?? 0;
        var flight = velocity > 0 ? player.Position.DistanceTo(aimed.At) / (velocity * ShotLead.SubtilesPerVelocity) : 0;
        var shot = new Shot(aimed.Target.Id, aimed.Skill, aimed.At, _on.RadiusOf(aimed.Skill), now, now + TimeSpan.FromSeconds(flight)) { From = player.Position, Before = LifeBefore(player, aimed) };
        _shots.Add(shot);
        return shot;
    }

    private List<Missile> Character(SkillId skill, Point from)
    {
        var names = _traits().Find(skill)?.Missiles ?? [];
        return names.Count == 0 ? [] : [.. _reader.ReadMissiles().Where(m => m.Name is { } name && names.Contains(name, StringComparer.OrdinalIgnoreCase)).OrderByDescending(m => m.Position.DistanceTo(from))];
    }

    /// <summary>Which way the monsters go: a blast counts for those that will be under it. Null: for those there now.</summary>
    public MonsterMotionTracker? Motion { get; init; }

    /// <summary>What is on its way to take off <paramref name="monster"/> on average, in points: the shots at it or beside it, and the blasts coming down where it stands.</summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster.</param>
    public double Expected(MainPlayer player, Monster monster) => Coming(player, monster).Middle;

    /// <summary>
    /// What the shots on their way take off <paramref name="monster"/> on average, in points, without what comes down on the spot: what the next
    /// shot at it is chosen by, which is for when that misses.
    /// </summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster.</param>
    // (A third of those a Blizzard was to kill lived through it. Reckoned dead, they were worth the cheapest bolt alone: 19 attacks, Ice Bolts most of
    // them, at a Sand Warrior in a tunnel of the Maggot Lair, 100 % of its life left; run4196 00:07:16-23, 27 December 2026.)
    public double ExpectedOfShots(MainPlayer player, Monster monster) => Coming(player, monster, blasts: false).Middle;

    // With how far it may stray: each hit is rolled between its least and its most by itself.
    private (double Middle, double Variance) Coming(MainPlayer player, Monster monster, bool blasts = true)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        var now = _time.GetUtcNow();
        var (sum, variance) = (0.0, 0.0);
        void Add(SkillId skill, double hit, double hits)
        {
            sum += hit * hits;
            var swing = hit * _on.SwingOf(player, skill);
            variance += hits * swing * swing / 3;
        }

        foreach (var s in _shots.Where(s => s.Over > now && s.Spray is null && (s.Target == monster.Id || s.Radius > 0 && s.At.DistanceTo(monster.Position) <= s.Radius)))
            Add(s.Skill, _on.DamageTo(player, s.Skill, monster), 1);
        foreach (var s in _shots.Where(s => s.Over > now && s.Spray is not null))
            Add(s.Skill, _on.DamageOfAHit(player, s.Skill, monster), SprayForecast.Hits(s.Spray!, s.From, s.At, monster.Position, now - s.Off, s.Burst - s.Off));
        // (One at them is not left for a blast two seconds off.)
        if (blasts && monster.Position.DistanceTo(player.Position) > SummonersFirstSelector.CloseBy)
            foreach (var b in _blasts.Falling(monster.Position, Motion?.VelocityOf(monster)))
                Add(b.Skill, _on.DamageTo(player, b.Skill, monster), b.Left * DoneThere(monster));
        return (sum, variance);
    }

    // The share of what comes down that is done to the monster where it stands: all of it, until it has lived through some there.
    private double DoneThere(Monster monster) =>
        _livedThrough.TryGetValue(monster.Id, out var known) && known.At.DistanceTo(monster.Position) <= 1.5 ? known.Share : 1;

    /// <summary>True when a blast that was to kill <paramref name="monster"/> where it stands did less than half of that: the next one there does no better.</summary>
    /// <param name="monster">The monster, as read now.</param>
    // (Within two steps of a wall 43 storms failed one they were to kill and 57 did not, 6 % of its life gone by those that failed; three and more
    // off it 27 failed and 79 did not; the logs of 26 December 2026.)
    public bool MissesThere(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return DoneThere(monster) < 0.5;
    }

    /// <summary>True when what is on its way takes half of what <paramref name="monster"/> has left or more, or its life is not known.</summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster, as read now.</param>
    internal bool TakesMost(MainPlayer player, Monster monster) =>
        _on.LifeLeft(player, monster) is not { } life || Coming(player, monster).Middle >= life / 2;

    /// <summary>True when what is on its way kills <paramref name="monster"/>: another shot at it would be wasted.</summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster, as read now.</param>
    public bool Enough(MainPlayer player, Monster monster)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        // (Nineteen times in twenty, not every other: on live fights 100 to 105% of its life on its way left a Council Member standing
        // again and again, 2026-12-14.)
        var (middle, variance) = Coming(player, monster);
        return middle > 0 && _on.LifeLeft(player, monster) is { } life && middle - Sure * Math.Sqrt(variance) >= life;
    }

    /// <summary><paramref name="monster"/> is left to what is on its way: what becomes of it is told in the log.</summary>
    /// <param name="player">Them.</param>
    /// <param name="monster">The monster.</param>
    /// <param name="forAnother">True when the character turns to another meanwhile: its death is then told here, the fight with it being over.</param>
    public void LeaveToThem(MainPlayer player, Monster monster, bool forAnother)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(monster);
        if (_doomed.TryGetValue(monster.Id, out var known))
            _doomed[monster.Id] = known with { Left = known.Left || forAnother };
        else if (_on.LifeLeft(player, monster) is > 0 and var life)
            _doomed[monster.Id] = (monster, Expected(player, monster) / life, OfBlasts(player, monster) / life, _time.GetUtcNow(), forAnother, null);
    }

    // Of what is expected, what comes down on the spot: the monster can walk out from under that.
    private double OfBlasts(MainPlayer player, Monster monster) =>
        monster.Position.DistanceTo(player.Position) <= SummonersFirstSelector.CloseBy ? 0
            : _blasts.Falling(monster.Position, Motion?.VelocityOf(monster)).Sum(b => _on.DamageTo(player, b.Skill, monster) * b.Left) * DoneThere(monster);

    // How good the count is: those that were to die, and did or did not.
    private void TellWhatBecameOfThem(MainPlayer player, DateTimeOffset now)
    {
        if (_doomed.Count == 0)
            return;
        var about = _reader.ReadMonsters().ToDictionary(m => m.Id);
        foreach (var (id, known) in _doomed.ToList())
        {
            var (then, share, ofBlasts, since, left, gone) = known;
            var alive = about.TryGetValue(id, out var monster) && monster.LifePercent > 0;
            if (alive && Enough(player, monster!))
            {
                _doomed[id] = known with { Gone = null };
                continue;
            }

            // (Over, and it stands: its life may not show it yet.)
            if (alive && gone is null)
                _doomed[id] = known with { Gone = (now, monster!.LifePercent ?? 0) };
            if (alive && now - (gone?.At ?? now) < ToShow)
                continue;
            _doomed.Remove(id);
            _ended.Remove(id, out var ended);
            _counted++;
            var blast = ofBlasts > share / 2;
            if (blast)
                _fromAbove++;
            // (One that has walked since was missed, and says nothing of the spot it is on now.)
            if (alive && blast && monster!.Position.DistanceTo(then.Position) <= 1.5 && then.LifePercent is > 0 and var before)
                _livedThrough[id] = (monster.Position, DoneThere(monster) * Math.Clamp((before - gone!.Value.Life) / (before * share), 0, 1));
            if (alive)
                Log($"{then.Class} {id.Value} lived through what was to kill it: {then.LifePercent}% of its life left then, {share:P0} of that on its way ({ofBlasts:P0} from above), {gone!.Value.Life}% when it was over, {monster!.LifePercent}% now." + (ended is null ? "" : $" The last shot, {ended}."));
            else
            {
                _died++;
                if (blast)
                    _fromAboveDied++;
                if (gone is { } over)
                    Log($"{then.Class} {id.Value}: dead {(now - over.At).TotalMilliseconds:F0} ms after the last of what was on its way was over ({ofBlasts:P0} of {share:P0} from above).");
                if (left)
                    Log($"{then.Class} {id.Value}: killed after {(now - since).TotalSeconds:F1} s by the shots on their way, while the character shot at others.");
            }

            if (_counted % 20 == 0)
                Log($"Shots counted: {_died} of {_counted} died of what was on its way ({_fromAboveDied} of {_fromAbove} of what came from above).");
        }
    }

    private void Log(string line) => CombatLog.Line(_logger, line);
}
