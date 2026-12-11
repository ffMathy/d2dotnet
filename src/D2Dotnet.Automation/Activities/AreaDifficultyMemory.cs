using D2Dotnet.Automation.Persistence;

namespace D2Dotnet.Automation.Activities;

// Stage 52 of docs/architecture.md, section 8.2: the SampleBot's QuestRunner kept the areas that drove her out while
// levelling (_tooHardToLevel, kept in too-hard-to-level.txt, and _drivenOutOnce, the first flight at a level, kept only
// for the run). Moved verbatim here; the levelling's area choice and the level policy share one memory.

/// <summary>How a flight out of a levelling area was counted.</summary>
public enum DrivenOutCount
{
    /// <summary>The first time at this level: a trip to town to heal, not an area too hard.</summary>
    FirstTime,

    /// <summary>The second time at this level: the area is too hard until she gains one (newly kept).</summary>
    TooHard,

    /// <summary>Already known as too hard at this level.</summary>
    AlreadyTooHard,
}

/// <summary>
/// The areas she was driven out of while levelling, with the level she had: left out until she gains one. Kept across
/// restarts in an <see cref="IAreaDifficultyStore"/>.
/// </summary>
public sealed class AreaDifficultyMemory
{
    private readonly IAreaDifficultyStore _store;

    // The areas she was driven out of while levelling, with the level she had (left out until she gains one).
    // (Kept in a file: a restart of the bot sent her back through Act 4's four areas, an hour of flights, before the
    // levelling went to Act 3 again.)
    private readonly HashSet<(AreaId Area, int Level)> _tooHardToLevel;

    private readonly HashSet<(AreaId, int)> _drivenOutOnce = [];

    /// <summary>A memory read from, and kept in, <paramref name="store"/>.</summary>
    public AreaDifficultyMemory(IAreaDifficultyStore store)
    {
        ArgumentNullException.ThrowIfNull(store);
        _store = store;
        _tooHardToLevel = [.. store.Load()];
    }

    /// <summary>True when <paramref name="area"/> drove her out twice at <paramref name="level"/>.</summary>
    public bool IsTooHard(AreaId area, int level) => _tooHardToLevel.Contains((area, level));

    /// <summary>
    /// Counts a flight out of <paramref name="area"/> at <paramref name="level"/>: the first is only noted, the second
    /// makes the area too hard at that level (kept in the store).
    /// </summary>
    public DrivenOutCount DrivenOut(AreaId area, int level)
    {
        // (The second time at the level: once is a trip to town to heal, not an area too hard. On the first each,
        // she went from the Throne of Destruction down to the Glacial Trail at level 42, levelling for next to nothing.)
        if (_drivenOutOnce.Add((area, level)))
            return DrivenOutCount.FirstTime;
        if (!_tooHardToLevel.Add((area, level)))
            return DrivenOutCount.AlreadyTooHard;
        _store.Save(_tooHardToLevel); // only a memory across restarts
        return DrivenOutCount.TooHard;
    }
}
