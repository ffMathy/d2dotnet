using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>A mercenary without their gear, at a level.</summary>
/// <param name="Life">Their life.</param>
/// <param name="Defense">Their own defence, a quarter of their Dexterity in it.</param>
/// <param name="Shoots">True for one whose skills are shots and spells (a Rogue, an Iron Wolf): they fight from afar.</param>
public sealed record HirelingInfo(double Life, double Defense, bool Shoots);

/// <summary>A mercenary told from a character's save.</summary>
/// <param name="Kind">Their class.</param>
/// <param name="Level">Their level.</param>
/// <param name="Strength">Their strength without gear.</param>
/// <param name="Dexterity">Their dexterity without gear.</param>
/// <param name="Skills">What they use.</param>
public sealed record SavedHireling(MonsterId Kind, int Level, int Strength, int Dexterity, IReadOnlyList<SkillId> Skills);

/// <summary>
/// What a mercenary is by themselves, from hireling.txt: each row gives their life, defence and Dexterity at a level and what each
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
    /// <param name="kind">Their class.</param>
    /// <param name="level">Their level.</param>
    /// <param name="difficulty">The difficulty played.</param>
    public HirelingInfo? Find(MonsterId kind, int level, Difficulty difficulty)
    {
        var them = _rows.Value.Where(r => r.Kind == kind).ToList();
        if (them.Count == 0)
            return null;
        // (The expansion's rows, and of them the one of the level reached last.)
        them = [.. them.Where(r => r.Version == them.Max(v => v.Version))];
        if (them.Exists(r => r.Difficulty == difficulty))
            them = [.. them.Where(r => r.Difficulty == difficulty)];
        var row = them.Where(r => r.Level <= level).MaxBy(r => r.Level) ?? them.MinBy(r => r.Level)!;
        var more = level - row.Level;
        return new HirelingInfo(Math.Max(1, row.Life + more * row.LifePerLevel),
            Math.Max(0, row.Defense + more * row.DefensePerLevel + (row.Dexterity + more * row.DexterityPerLevel / 8.0) / 4), row.Shoots);
    }

    /// <summary>The mercenary a character's save tells of, alive or dead; null for a type the table does not know.</summary>
    /// <param name="saved">What the save says of them.</param>
    // (Their level is the most whose level² × (level + 1) × Exp/Lvl they have: 47,495,656 is 73 at the 120 of a guard hired in Nightmare. Strength and
    // dexterity grow by eighths of a point a level, as the table's own rows of the later levels show.)
    public SavedHireling? Of(SavedMercenary saved)
    {
        ArgumentNullException.ThrowIfNull(saved);
        var rows = _rows.Value.Where(r => r.Id == saved.Type).ToList();
        if (rows.Count == 0)
            return null;
        rows = [.. rows.Where(r => r.Version == rows.Max(v => v.Version)).OrderBy(r => r.Level)];
        var level = LevelOf(rows[0]);
        var row = rows.LastOrDefault(r => r.Level <= level) ?? rows[0];
        level = Math.Max(row.Level, LevelOf(row));
        var more = level - row.Level;
        return new SavedHireling(row.Kind, level, row.Strength + more * row.StrengthPerLevel / 8, row.Dexterity + more * row.DexterityPerLevel / 8, row.Skills);

        int LevelOf(Row of)
        {
            if (of.ExperiencePerLevel <= 0)
                return of.Level;
            long level = 1;
            while (level < 99 && (level + 1) * (level + 1) * (level + 2) * of.ExperiencePerLevel <= saved.Experience)
                level++;
            return (int)level;
        }
    }

    /// <summary>
    /// The most bringing a dead mercenary back costs at <paramref name="level"/>: hireling.txt's <c>resurrectcostmultiplier</c>
    /// times the level squared over <c>resurrectcostdivisor</c>, at most <c>resurrectcostmax</c> (15, 2 and 50,000 in every
    /// row of the game's own table). Null when the table does not give them.
    /// </summary>
    /// <param name="level">Their level (theirs at most, as they grow with them).</param>
    public int? ResurrectionCostAtMost(int level)
    {
        if (_data.GetTable("hireling") is not { } t || t.GetColumnIndex("resurrectcostmultiplier") < 0)
            return null;
        var row = Enumerable.Range(0, t.RowCount).FirstOrDefault(r => t.GetInt32(r, "Class") > 0 && t.GetInt32(r, "resurrectcostdivisor") > 0, -1);
        if (row < 0)
            return null;
        var (times, over, most) = (t.GetInt32(row, "resurrectcostmultiplier"), t.GetInt32(row, "resurrectcostdivisor"), t.GetInt32(row, "resurrectcostmax"));
        return Math.Min(level * level / over * times, most);
    }

    /// <summary>
    /// The most hiring one of the kind costs: hireling.txt's <c>Gold</c>, by the dearest of the rows of the level reached last, and
    /// <see cref="HirePricePerLevel"/> of it more for each level above the row's; null for a monster that is none.
    /// </summary>
    /// <param name="kind">Their class.</param>
    /// <param name="level">The level of the character who hires.</param>
    /// <param name="difficulty">The difficulty played.</param>
    // (Measured: an Act 2 mercenary for 612 gold at level 15, 350 at the row's 9, run3858 17:12:26, 22 December 2026. The table does
    // not say it: 15 % a level for one a level below the character, or 12.5 % for one of theirs, both make 612; the more.)
    public int? HirePriceAtMost(MonsterId kind, int level, Difficulty difficulty)
    {
        var them = _rows.Value.Where(r => r.Kind == kind && r.Difficulty == difficulty && r.Gold > 0).ToList();
        if (them.Count == 0)
            return null;
        them = [.. them.Where(r => r.Version == them.Max(v => v.Version))];
        var reached = them.Where(r => r.Level <= level).Select(r => r.Level).DefaultIfEmpty(them.Min(r => r.Level)).Max();
        return (int)Math.Ceiling(them.Where(r => r.Level == reached).Max(r => r.Gold) * (1 + HirePricePerLevel * Math.Max(0, level - reached)));
    }

    /// <summary>What a level above the row's adds to a hire's price, as a share of it.</summary>
    public const double HirePricePerLevel = 0.15;

    private IReadOnlyList<Row> Load()
    {
        if (_data.GetTable("hireling") is not { } t)
            return [];
        var skills = _data.Skills.DistinctBy(s => s.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(s => s.Name, s => s.Id, StringComparer.OrdinalIgnoreCase);
        return [.. Enumerable.Range(0, t.RowCount).Where(row => t.GetInt32(row, "Class") > 0).Select(row => new Row((MonsterId)t.GetInt32(row, "Class"), t.GetInt32(row, "Version"),
            (Difficulty)(t.GetInt32(row, "Difficulty") - 1), t.GetInt32(row, "Level"), t.GetInt32(row, "HP"), t.GetInt32(row, "HP/Lvl"), t.GetInt32(row, "Defense"), t.GetInt32(row, "Def/Lvl"),
            t.GetInt32(row, "Dex"), t.GetInt32(row, "Dex/Lvl"), Shoots(row), t.GetInt32(row, "Gold"))
            {
                Id = t.GetColumnIndex("Id") < 0 ? -1 : t.GetInt32(row, "Id"),
                ExperiencePerLevel = t.GetColumnIndex("Exp/Lvl") < 0 ? 0 : t.GetInt32(row, "Exp/Lvl"),
                Strength = t.GetColumnIndex("Str") < 0 ? 0 : t.GetInt32(row, "Str"),
                StrengthPerLevel = t.GetColumnIndex("Str/Lvl") < 0 ? 0 : t.GetInt32(row, "Str/Lvl"),
                Skills = [.. Enumerable.Range(1, 6).Select(n => t.GetColumnIndex($"Skill{n}") is >= 0 and var column && skills.TryGetValue(t.GetString(row, column), out var skill)
                    ? skill : (SkillId?)null).OfType<SkillId>()],
            })];

        // Most of what they use (by its Chance) flies.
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

    private sealed record Row(MonsterId Kind, int Version, Difficulty Difficulty, int Level, int Life, int LifePerLevel, int Defense, int DefensePerLevel, int Dexterity, int DexterityPerLevel, bool Shoots, int Gold)
    {
        public int Id { get; init; }

        public int ExperiencePerLevel { get; init; }

        public int Strength { get; init; }

        public int StrengthPerLevel { get; init; }

        public IReadOnlyList<SkillId> Skills { get; init; } = [];
    }
}
