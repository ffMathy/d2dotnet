using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>How long what a skill puts on its caster lasts, by skills.txt's <c>auralencalc</c> (Battle Orders: 30 seconds, 10 more a level, 5 for each point in the other shouts).</summary>
public sealed class SkillLengths
{
    private readonly Dictionary<SkillId, (string Formula, int[] Parameters)> _rows = [];
    private readonly Dictionary<string, SkillId> _byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads <paramref name="data"/>'s skills.txt.</summary>
    /// <param name="data">The game's tables.</param>
    public SkillLengths(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var table = data.GetRequiredTable("skills");
        var id = table.FindColumn("*Id", "Id");
        var name = table.GetRequiredColumnIndex("skill");
        var length = table.GetColumnIndex("auralencalc");
        for (var row = 0; row < table.RowCount; row++)
        {
            if (id < 0 || table.IsEmpty(row, name) || !table.TryGetInt64(row, id, out var value))
                continue;
            _byName.TryAdd(table.GetString(row, name), (SkillId)value);
            if (length >= 0 && !table.IsEmpty(row, length))
                _rows.TryAdd((SkillId)value, (table.GetString(row, length), [.. Enumerable.Range(1, 12).Select(i => table.GetInt32(row, $"Param{i}"))]));
        }
    }

    /// <summary>How long a cast of <paramref name="skill"/> lasts; null for a skill with no length, or one whose formula is not known here.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="level">Its level (points and what items add).</param>
    /// <param name="points">The points in each skill, which its synergies count.</param>
    public TimeSpan? Of(SkillId skill, int level, Func<SkillId, int> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (level < 1 || !_rows.TryGetValue(skill, out var row))
            return null;
        var frames = new SkillFormula(row.Formula, i => i >= 1 && i <= row.Parameters.Length ? row.Parameters[i - 1] : 0, level,
            name => _byName.TryGetValue(name, out var fed) ? points(fed) : 0).Value();
        // (The game's 25 frames a second.)
        return frames is > 0 and var f ? TimeSpan.FromSeconds(f / 25.0) : null;
    }
}
