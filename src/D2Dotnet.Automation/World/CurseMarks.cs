using System.Collections.Concurrent;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.World;

// Stage 47 of the architecture's migration: the Lower Resist wand rule. A monster their attacks do not hurt is cursed with Lower
// Resist (a Wand of Lower Resistance's charges on the weapon swap, the Amazon's), and is hurt once the curse brings its
// resistance under the mark. The curse is not read off the monster (no monster's states are read yet): the cast is noted
// here, by the monster's id, for the curse's time, and its resistances are counted lower meanwhile. The research's rule:
// a curse works at a fifth of its strength on an immune monster (a resistance of 100 or more), so it breaks only a
// resistance a little above 100.

/// <summary>The curses the character cast at monsters lately (Lower Resist), and what they take off their resistances.</summary>
public sealed class CurseMarks
{
    /// <summary>How long a mark holds: under the curse's own time (Lower Resist lasts 20 seconds at its first level, longer after).</summary>
    public static readonly TimeSpan Holds = TimeSpan.FromSeconds(15);

    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<UnitId, (SkillId Curse, int Level, DateTimeOffset At)> _marks = [];

    /// <summary>Marks timed by <paramref name="time"/> (the system's clock when null).</summary>
    public CurseMarks(TimeProvider? time = null) => _time = time ?? TimeProvider.System;

    /// <summary>A new game: its unit ids are other monsters, none of them cursed.</summary>
    public void ForgetGame() => _marks.Clear();

    /// <summary>Notes that <paramref name="curse"/> at <paramref name="level"/> was cast at <paramref name="monster"/> now.</summary>
    public void Note(UnitId monster, SkillId curse, int level)
    {
        foreach (var old in _marks.Where(m => _time.GetUtcNow() - m.Value.At > Holds).Select(m => m.Key).ToList())
            _marks.TryRemove(old, out _);
        _marks[monster] = (curse, Math.Max(level, 1), _time.GetUtcNow());
    }

    /// <summary>The level of the Lower Resist on <paramref name="monster"/> now, or null when none was cast at it lately.</summary>
    public int? LowerResistOn(UnitId monster) =>
        _marks.TryGetValue(monster, out var mark) && mark.Curse == SkillId.LowerResist && _time.GetUtcNow() - mark.At <= Holds ? mark.Level : null;

    /// <summary>
    /// What Lower Resist at <paramref name="level"/> takes off a monster's fire, cold, lightning and poison resistances
    /// (the Amazon Basin's table: 31 at its first level, 70 at most): 25 plus 45 times the game's diminishing share of the
    /// levels (110 × level ÷ (level + 6), in hundredths).
    /// </summary>
    public static int LowerResistReduction(int level)
    {
        var levels = Math.Max(level, 1);
        return Math.Min(70, 25 + 45 * (110 * levels / (levels + 6)) / 100);
    }

    /// <summary>
    /// A resistance with the curse on: <paramref name="resistance"/> less the curse's reduction, a fifth of it for an
    /// immune monster (100 or more).
    /// </summary>
    public static int Cursed(int resistance, int level)
    {
        var reduction = LowerResistReduction(level);
        return resistance - (resistance >= 100 ? reduction / 5 : reduction);
    }
}
