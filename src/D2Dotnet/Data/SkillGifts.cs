using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>What a skill puts on its caster while it lasts, in stats, by skills.txt's <c>aurastat</c> columns (Fade at level 15: 61 to each resistance, and less damage taken).</summary>
public sealed class SkillGifts
{
    private readonly GameDatabase _data;
    private readonly Dictionary<SkillId, int> _rows = [];
    private readonly Dictionary<string, SkillId> _byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads <paramref name="data"/>'s skills.txt.</summary>
    /// <param name="data">The game's tables.</param>
    public SkillGifts(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        var table = data.GetRequiredTable("skills");
        var id = table.FindColumn("*Id", "Id");
        var name = table.GetRequiredColumnIndex("skill");
        for (var row = 0; row < table.RowCount; row++)
        {
            if (id < 0 || table.IsEmpty(row, name) || !table.TryGetInt64(row, id, out var value))
                continue;
            _byName.TryAdd(table.GetString(row, name), (SkillId)value);
            // (One with a state for others, a curse such as Terror or Slow Missiles, gives its caster nothing.)
            if (table.GetString(row, "aurastate").Length > 0 && table.GetString(row, "auratargetstate").Length == 0)
                _rows.TryAdd((SkillId)value, row);
        }
    }

    /// <summary>The stats a cast of <paramref name="skill"/> gives its caster; empty for a skill that gives none, and without those whose formula is not known here.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="level">Its level.</param>
    /// <param name="points">The points in each skill, which its synergies count.</param>
    public IReadOnlyList<Stat> Of(SkillId skill, int level, Func<SkillId, int> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (level < 1 || !_rows.TryGetValue(skill, out var row))
            return [];
        var table = _data.GetRequiredTable("skills");
        var gifts = new List<Stat>();
        for (var i = 1; i <= 6; i++)
        {
            if (table.GetString(row, $"aurastat{i}") is not { Length: > 0 } name || !_data.StatIds.TryGetValue(name, out var stat))
                continue;
            var value = new SkillFormula(table.GetString(row, $"aurastatcalc{i}"), n => table.GetInt32(row, $"Param{n}"), level,
                fed => _byName.TryGetValue(fed, out var of) ? points(of) : 0).Value();
            if (value is > 0 and var given)
                gifts.Add(new Stat(stat, given));
        }

        return gifts;
    }
}
