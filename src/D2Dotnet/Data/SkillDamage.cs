using System.Collections.Immutable;
using System.Text.RegularExpressions;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// What skills.txt says a skill's level is worth: the damage of a cast by its level (with its synergies), and what a
/// mastery's level adds to the damage of an element. The damage of the weapon swung is not in it.
/// </summary>
public sealed partial class SkillDamage
{
    // The levels from which the next of a skill's five steps a level counts (MinLevDam1 for levels 2 to 8, MinLevDam2 for 9
    // to 16...), as the game has them; a poison's length has the first three.
    private static readonly ImmutableArray<int> StepsFrom = [1, 8, 16, 22, 28];

    private readonly Dictionary<SkillId, Row> _rows = [];
    private readonly Dictionary<SkillId, MasteryRow> _masteries = [];
    private readonly Dictionary<SkillId, BlowRow> _blows = [];
    private readonly Dictionary<string, SkillId> _byName;

    /// <summary>Reads <paramref name="data"/>'s skills.txt.</summary>
    public SkillDamage(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        var table = data.GetRequiredTable("skills");
        var traits = data.SkillTraits;
        var id = table.FindColumn("*Id", "Id");
        var name = table.GetRequiredColumnIndex("skill");
        var byName = new Dictionary<string, SkillId>(StringComparer.OrdinalIgnoreCase);
        for (var row = 0; row < table.RowCount; row++)
        {
            if (id >= 0 && !table.IsEmpty(row, name) && table.TryGetInt64(row, id, out var value))
                byName.TryAdd(table.GetString(row, name), (SkillId)value);
        }

        _byName = byName;
        for (var row = 0; row < table.RowCount; row++)
        {
            if (!byName.TryGetValue(table.GetString(row, name), out var skill) || _rows.ContainsKey(skill))
                continue;
            int Cell(string column) => table.GetInt32(row, column);
            Steps Read(string first, string step, int steps = 5) => new(Cell(first), [.. Enumerable.Range(1, steps).Select(i => Cell($"{step}{i}"))]);

            // "(skill('Fire Bolt'.blvl)+skill('Meteor'.blvl))*par8": each skill's points by the parameter that follows it.
            List<(SkillId Skill, int Percent)> Fed(string column)
            {
                var calculation = table.GetString(row, column);
                return BaseLevels().Matches(calculation).Where(m => byName.ContainsKey(m.Groups[1].Value))
                    .Select(m => (byName[m.Groups[1].Value], Parameter().Match(calculation, m.Index + m.Length) is { Success: true } p ? Cell($"Param{p.Groups[1].Value}") : 0)).ToList();
            }

            // (What a formula of the row is for, the table says beside it: "Damage %" of the weapon's, "# of hits" of a Zeal.)
            string Formula(string purpose) => Enumerable.Range(1, 4).Where(i => table.GetColumnIndex($"*calc{i} desc") >= 0
                && table.GetString(row, $"*calc{i} desc").Trim() == purpose).Select(i => table.GetString(row, $"calc{i}")).FirstOrDefault("");
            if (Cell("SrcDam") > 0)
                _blows.TryAdd(skill, new BlowRow(Formula("Damage %"), Formula("# of hits"), [.. Enumerable.Range(1, 9).Select(i => Cell($"Param{i}"))]));

            var scale = Math.Pow(2, Cell("HitShift") - 8);
            var poison = traits.Find(skill)?.Element == Element.Poison;
            _rows[skill] = new Row(
                scale,
                Read("MinDam", "MinLevDam"), Read("MaxDam", "MaxLevDam"), Fed("DmgSymPerCalc"),
                Read("EMin", "EMinLev"), Read("EMax", "EMaxLev"), Fed("EDmgSymPerCalc"),
                poison ? Read("ELen", "ELevLen", 3) : null);

            // "ln12": the first parameter, and the second for each level past the first.
            for (var i = 1; i <= 5; i++)
            {
                if (MasteryStat().Match(table.GetString(row, $"passivestat{i}")) is { Success: true } stat
                    && SkillTraits.ElementOf(stat.Groups[1].Value) is { } element
                    && Linear().Match(table.GetString(row, $"passivecalc{i}")) is { Success: true } line)
                {
                    _masteries.TryAdd(skill, new MasteryRow(element, stat.Groups[2].Value == "pierce", Cell($"Param{line.Groups[1].Value}"), Cell($"Param{line.Groups[2].Value}")));
                    break;
                }
            }
        }
    }

    /// <summary>True when the tables give the skill a damage of its own.</summary>
    public bool Deals(SkillId skill) => At(skill, 1, _ => 0) > 0;

    /// <summary>
    /// The middle damage of a cast of <paramref name="skill"/> at <paramref name="level"/> (points and what items add), by
    /// <paramref name="points"/>, the points spent in each skill, which its synergies count; a poison's over its whole
    /// length. 0 at level 0, and for a skill with no damage of its own.
    /// </summary>
    public double At(SkillId skill, int level, Func<SkillId, int> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        if (level < 1 || !_rows.TryGetValue(skill, out var row))
            return 0;
        double Synergies(List<(SkillId Skill, int Percent)> fed) => 1 + fed.Sum(f => points(f.Skill) * f.Percent) / 100.0;
        var physical = (row.Min.At(level) + row.Max.At(level)) / 2.0 * Synergies(row.Fed);
        var elemental = (row.ElementMin.At(level) + row.ElementMax.At(level)) / 2.0 * Synergies(row.ElementFed);
        return (physical + elemental * (row.Length?.At(level) ?? 1)) * row.Scale;
    }

    /// <summary>
    /// What <paramref name="skill"/> adds to the damage of the weapon it is struck with at <paramref name="level"/>, in percent
    /// (Sacrifice's 180 and 15 a level past the first), its synergies counted; 0 for one that adds none.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <param name="level">Its level (points and what items add).</param>
    /// <param name="points">The points spent in each skill.</param>
    public int WeaponPercent(SkillId skill, int level, Func<SkillId, int> points) =>
        _blows.TryGetValue(skill, out var blow) ? Worked(blow.Percent, blow, level, points) ?? 0 : 0;

    /// <summary>How many times one attack with <paramref name="skill"/> strikes at <paramref name="level"/> (Zeal: 2 at the first, 5 from the fourth); 1 for any other.</summary>
    /// <param name="skill">The skill.</param>
    /// <param name="level">Its level (points and what items add).</param>
    public int Strikes(SkillId skill, int level) =>
        _blows.TryGetValue(skill, out var blow) ? Math.Max(1, Worked(blow.Hits, blow, level, _ => 0) ?? 1) : 1;

    private int? Worked(string formula, BlowRow blow, int level, Func<SkillId, int> points)
    {
        ArgumentNullException.ThrowIfNull(points);
        return formula.Length == 0 || level < 1 ? null
            : new SkillFormula(formula, i => i >= 1 && i <= blow.Parameters.Length ? blow.Parameters[i - 1] : 0, level,
                name => _byName.TryGetValue(name, out var fed) ? points(fed) : 0).Value();
    }

    /// <summary>
    /// How far a cast's damage strays from its middle either way, as a share of it: 0.1 for one that does 90 to 110. 0 for a
    /// skill with no damage of its own.
    /// </summary>
    /// <param name="skill">The skill.</param>
    /// <param name="level">Its level.</param>
    public double SwingOf(SkillId skill, int level)
    {
        if (level < 1 || !_rows.TryGetValue(skill, out var row))
            return 0;
        double least = row.Min.At(level) + row.ElementMin.At(level), most = row.Max.At(level) + row.ElementMax.At(level);
        return least + most <= 0 ? 0 : Math.Clamp((most - least) / (most + least), 0, 1);
    }

    /// <summary>
    /// The element <paramref name="skill"/> is the mastery of (Fire Mastery, Cold Mastery), or null for a skill that is
    /// none; with whether it lowers the enemies' resistance instead of adding to the damage.
    /// </summary>
    public (Element Element, bool Pierces)? MasteryOf(SkillId skill) =>
        _masteries.TryGetValue(skill, out var mastery) ? (mastery.Element, mastery.Pierces) : null;

    /// <summary>What the mastery adds to the damage (or takes off the resistance) at <paramref name="level"/>, in percent; 0 at level 0.</summary>
    public int Mastery(SkillId skill, int level) =>
        level >= 1 && _masteries.TryGetValue(skill, out var mastery) ? mastery.Base + mastery.PerLevel * (level - 1) : 0;

    [GeneratedRegex(@"skill\('([^']+)'\.blvl\)", RegexOptions.CultureInvariant)]
    private static partial Regex BaseLevels();

    [GeneratedRegex(@"par?(\d+)", RegexOptions.CultureInvariant)]
    private static partial Regex Parameter();

    [GeneratedRegex("^passive_(fire|cold|ltng|pois|mag)_(mastery|pierce)$", RegexOptions.CultureInvariant)]
    private static partial Regex MasteryStat();

    [GeneratedRegex(@"^ln(\d)(\d)$", RegexOptions.CultureInvariant)]
    private static partial Regex Linear();

    // A value at level 1 and what each level past it adds, by the bracket the level is in.
    private sealed record Steps(int First, ImmutableArray<int> PerLevel)
    {
        public int At(int level)
        {
            var value = First;
            for (var i = 0; i < PerLevel.Length; i++)
            {
                var to = i + 1 < PerLevel.Length ? StepsFrom[i + 1] : int.MaxValue;
                value += PerLevel[i] * Math.Max(0, Math.Min(level, to) - StepsFrom[i]);
            }

            return value;
        }
    }

    private sealed record Row(double Scale, Steps Min, Steps Max, List<(SkillId Skill, int Percent)> Fed,
        Steps ElementMin, Steps ElementMax, List<(SkillId Skill, int Percent)> ElementFed, Steps? Length);

    private sealed record BlowRow(string Percent, string Hits, ImmutableArray<int> Parameters);

    private sealed record MasteryRow(Element Element, bool Pierces, int Base, int PerLevel);
}
