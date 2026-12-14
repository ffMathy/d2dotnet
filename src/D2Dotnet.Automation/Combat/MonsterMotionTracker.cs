using D2Dotnet.Game;

namespace D2Dotnet.Automation.Combat;

// Stage 34 of docs/architecture.md: ClassCombat's _seen, Observe and StandsStill (Combat.cs), moved verbatim with their
// comments: where each monster was seen lately, for telling which stand still (the Meteor's pack). The
// SkillTableAttack (ClassCombat's, moved) holds one; the times are the TimeProvider's (the system's, so the same as DateTime.UtcNow).

/// <summary>Where each monster was seen lately (the last two seconds), for telling which stand still.</summary>
public sealed class MonsterMotionTracker
{
    private readonly TimeProvider _time;

    // Where each monster was seen lately (the last two seconds), for telling which stand still.
    private readonly Dictionary<UnitId, List<(DateTime At, Point Position)>> _seen = [];

    /// <summary>A tracker timed by <paramref name="time"/> (the system's by default).</summary>
    public MonsterMotionTracker(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>A new game: its unit ids are other monsters.</summary>
    public void ForgetGame() => _seen.Clear();

    private DateTime Now() => _time.GetUtcNow().UtcDateTime;

    /// <summary>Notes where each of <paramref name="monsters"/> is now.</summary>
    public void Observe(IEnumerable<Monster> monsters)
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

    /// <summary>
    /// True when the monster has been seen for at least 0.4 s and has moved at most 2 subtiles in that time (standing,
    /// or fighting in place); unknown counts as moving.
    /// </summary>
    public bool StandsStill(Monster monster)
    {
        ArgumentNullException.ThrowIfNull(monster);
        return _seen.TryGetValue(monster.Id, out var track)
               && track.Where(t => Now() - t.At >= TimeSpan.FromMilliseconds(400)).ToList() is { Count: > 0 } older
               && older.All(t => t.Position.DistanceTo(monster.Position) <= 2);
    }
}
