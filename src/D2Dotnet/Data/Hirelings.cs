using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>A mercenary without his gear, at a level.</summary>
/// <param name="Life">His life.</param>
/// <param name="Defense">His own defence, a quarter of his Dexterity in it.</param>
/// <param name="Shoots">True for one whose skills are shots and spells (a Rogue, an Iron Wolf): he fights from afar.</param>
public sealed record HirelingInfo(double Life, double Defense, bool Shoots);

/// <summary>
/// What a mercenary is by himself, from hireling.txt: each row gives his life, defence and Dexterity at a level and what each
/// level more adds (Dexterity in eighths).
/// </summary>
public sealed class Hirelings
{
    private readonly GameDatabase _data;
    private readonly Lazy<IReadOnlyList<Row>> _rows;

    /// <summary>The mercenaries of <paramref name="data"/>'s tables.</summary>
    public Hirelings(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _rows = new(Load);
    }

    /// <summary>The mercenary of the kind at the level, as the difficulty hires them; null for a monster that is none.</summary>
    /// <param name="kind">His class.</param>
    /// <param name="level">His level.</param>
    /// <param name="difficulty">The difficulty played.</param>
    public HirelingInfo? Find(MonsterId kind, int level, Difficulty difficulty)
    {
        var his = _rows.Value.Where(r => r.Kind == kind).ToList();
        if (his.Count == 0)
            return null;
        // (The expansion's rows, and of them the one of the level reached last.)
        his = [.. his.Where(r => r.Version == his.Max(v => v.Version))];
        if (his.Exists(r => r.Difficulty == difficulty))
            his = [.. his.Where(r => r.Difficulty == difficulty)];
        var row = his.Where(r => r.Level <= level).MaxBy(r => r.Level) ?? his.MinBy(r => r.Level)!;
        var more = level - row.Level;
        return new HirelingInfo(Math.Max(1, row.Life + more * row.LifePerLevel),
            Math.Max(0, row.Defense + more * row.DefensePerLevel + (row.Dexterity + more * row.DexterityPerLevel / 8.0) / 4), row.Shoots);
    }

    private IReadOnlyList<Row> Load()
    {
        if (_data.GetTable("hireling") is not { } t)
            return [];
        var skills = _data.Skills.DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(s => s.Name, s => s.Id, StringComparer.OrdinalIgnoreCase);
        return [.. Enumerable.Range(0, t.RowCount).Where(row => t.GetInt32(row, "Class") > 0).Select(row => new Row((MonsterId)t.GetInt32(row, "Class"), t.GetInt32(row, "Version"),
            (Difficulty)(t.GetInt32(row, "Difficulty") - 1), t.GetInt32(row, "Level"), t.GetInt32(row, "HP"), t.GetInt32(row, "HP/Lvl"), t.GetInt32(row, "Defense"), t.GetInt32(row, "Def/Lvl"),
            t.GetInt32(row, "Dex"), t.GetInt32(row, "Dex/Lvl"), Shoots(row)))];

        // Most of what he uses (by its Chance) flies.
        bool Shoots(int row)
        {
            var (shots, all) = (0, 0);
            for (var n = 1; n <= 6; n++)
            {
                if (t.GetColumnIndex($"Skill{n}") is not (>= 0 and var column) || !skills.TryGetValue(t.GetString(row, column), out var skill))
                    continue;
                var chance = t.GetInt32(row, $"Chance{n}");
                all += chance;
                shots += _data.SkillTraits.Find(skill) is { Missiles.Count: > 0 } ? chance : 0;
            }

            return shots * 2 > all;
        }
    }

    private sealed record Row(MonsterId Kind, int Version, Difficulty Difficulty, int Level, int Life, int LifePerLevel, int Defense, int DefensePerLevel, int Dexterity, int DexterityPerLevel, bool Shoots);
}
