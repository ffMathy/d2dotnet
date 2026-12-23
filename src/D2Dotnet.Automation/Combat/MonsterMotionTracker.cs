using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of the architecture's migration: ClassCombat's _seen, Observe and StandsStill (Combat.cs), moved verbatim with their
// comments: where each monster was seen lately, for telling which stand still (the Meteor's pack). The
// SkillTableAttack (ClassCombat's, moved) holds one; the times are the TimeProvider's (the system's, so the same as DateTime.UtcNow).

/// <summary>Where each monster was seen lately (the last two seconds), for telling which stand still.</summary>
public sealed class MonsterMotionTracker
{
    private readonly TimeProvider _time;

    // (The survival watch reads the monsters on its own thread too, while the bot's thread may be at a fight's reads.)
    private readonly Lock _gate = new();

    // Where each monster was seen lately (the last two seconds), for telling which stand still.
    private readonly Dictionary<UnitId, List<(DateTime At, Point Position)>> _seen = [];

    /// <summary>A tracker timed by <paramref name="time"/> (the system's by default).</summary>
    public MonsterMotionTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>A new game: its unit ids are other monsters.</summary>
    public void ForgetGame()
    {
        lock (_gate)
        {
            _seen.Clear();
            _since.Clear();
            _moments.Clear();
        }
    }

    // Where each monster stands, since when, and when it was last read there.
    private readonly Dictionary<UnitId, (Point At, DateTime Since, DateTime Read)> _since = [];

    // Where each was a moment ago (two reads kept, half a second apart at the least), for telling which come closer.
    private readonly Dictionary<UnitId, ((Point At, DateTime Read) Older, (Point At, DateTime Read) Newer)> _moments = [];

    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(400);

    // On one spot this long, a monster has stopped: a slow walk leaves each sooner.
    private static readonly TimeSpan Stopped = TimeSpan.FromMilliseconds(280);

    // Not read for this long, it may have been anywhere meanwhile: what it stood before is forgotten.
    private static readonly TimeSpan Unseen = TimeSpan.FromSeconds(3);

    /// <summary>Notes where every one of <paramref name="monsters"/> stands at each read of them, for <see cref="StillFor"/>.</summary>
    public void Read(IEnumerable<Monster> monsters)
    {
        lock (_gate)
        {
            ArgumentNullException.ThrowIfNull(monsters);
            var now = Now();
            foreach (var monster in monsters)
            {
                if (!_moments.TryGetValue(monster.Id, out var moments) || now - moments.Newer.Read > Unseen)
                    _moments[monster.Id] = ((monster.Position, now), (monster.Position, now));
                else if (now - moments.Newer.Read >= Moment)
                    _moments[monster.Id] = (moments.Newer, (monster.Position, now));
                _since[monster.Id] = (monster.Position, _since.TryGetValue(monster.Id, out var was) && was.At == monster.Position && now - was.Read <= Unseen ? was.Since : now, now);
            }

            if (_since.Count <= 500)
                return;
            foreach (var gone in _since.Where(kv => now - kv.Value.Read > Unseen).Select(kv => kv.Key).ToList())
            {
                _since.Remove(gone);
                _moments.Remove(gone);
            }
        }
    }

    /// <summary>
    /// True when the monster is nearer to <paramref name="to"/> than where it was half a second to a second ago, and is still on its way:
    /// one that has stood since is not coming.
    /// </summary>
    // (A Carver that had stopped a step out of reach was let come for 1.1 s without an input, run3943 19:23:26, 23 December 2026. A walk
    // of five subtiles a second leaves each in 200 ms.)
    public bool ComesCloser(Monster monster, Point to)
    {
        lock (_gate)
        {
            ArgumentNullException.ThrowIfNull(monster);
            return StillFor(monster) < Stopped && _moments.TryGetValue(monster.Id, out var moments) && moments.Older.At.DistanceTo(to) - monster.Position.DistanceTo(to) >= 1;
        }
    }

    /// <summary>How long the monster has stood on the very spot it is on, as far as it was read; zero for one not read there.</summary>
    public TimeSpan StillFor(Monster monster)
    {
        lock (_gate)
        {
            ArgumentNullException.ThrowIfNull(monster);
            return _since.TryGetValue(monster.Id, out var was) && was.At == monster.Position && Now() - was.Read <= Unseen ? Now() - was.Since : TimeSpan.Zero;
        }
    }

    /// <summary>
    /// How fast the monster goes and which way, in subtiles a second, from where it was half a second to a second ago:
    /// nothing for one that has stood a moment, null for one not watched that long.
    /// </summary>
    public (double X, double Y)? VelocityOf(Monster monster)
    {
        lock (_gate)
        {
            ArgumentNullException.ThrowIfNull(monster);
            var now = Now();
            if (!_moments.TryGetValue(monster.Id, out var moments) || now - moments.Older.Read < Moment || now - moments.Older.Read > Unseen)
                return null;
            if (StillFor(monster) >= Moment || moments.Older.At == monster.Position)
                return (0, 0);
            var seconds = (now - moments.Older.Read).TotalSeconds;
            return ((monster.Position.X - moments.Older.At.X) / seconds, (monster.Position.Y - moments.Older.At.Y) / seconds);
        }
    }

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>Notes where each of <paramref name="monsters"/> is now.</summary>
    public void Observe(IEnumerable<Monster> monsters)
    {
        lock (_gate)
        {
            ArgumentNullException.ThrowIfNull(monsters);
            var now = Now();
            foreach (var monster in monsters)
            {
                if (!_seen.TryGetValue(monster.Id, out var track))
                    _seen[monster.Id] = track = [];
                track.Add((now, monster.Position));
                track.RemoveAll(t => now - t.At > TimeSpan.FromSeconds(2));
            }

            if (_seen.Count > 500)
            {
                foreach (var gone in _seen.Where(kv => kv.Value.Count == 0 || now - kv.Value[^1].At > TimeSpan.FromSeconds(5)).Select(kv => kv.Key).ToList())
                    _seen.Remove(gone);
            }
        }
    }

    /// <summary>
    /// True when the monster has been seen for at least 0.4 s and has moved at most 2 subtiles in that time (standing,
    /// or fighting in place); unknown counts as moving.
    /// </summary>
    public bool StandsStill(Monster monster)
    {
        lock (_gate)
        {
            ArgumentNullException.ThrowIfNull(monster);
            return _seen.TryGetValue(monster.Id, out var track)
                   && track.Where(t => Now() - t.At >= TimeSpan.FromMilliseconds(400)).ToList() is { Count: > 0 } older
                   && older.All(t => t.Position.DistanceTo(monster.Position) <= 2);
        }
    }
}
