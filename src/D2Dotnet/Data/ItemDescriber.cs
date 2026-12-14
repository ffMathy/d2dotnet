using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// An item in the game's own words: its name, and what it gives a line at a time ("+20% Faster Cast Rate"), from
/// itemstatcost.txt's descriptions (<c>descpriority</c>, <c>descfunc</c>, <c>descstrpos</c>...) and the string tables,
/// in the language of <see cref="GameDatabase.Localization"/>.
/// </summary>
/// <remarks>
/// Damage and defense come first, as on the game's tooltip, then the stats by the game's priority. A pair of least and
/// most damage is one line, four equal resistances or attributes are one, and a stat the game does not describe is left out.
/// </remarks>
public sealed partial class ItemDescriber
{
    private sealed record Description(int Priority, int Function, string Positive, string Negative, string Second);

    // The pairs shown as one line "Adds a-b ... Damage": the least, the most, and the string of the game's line.
    private static readonly ImmutableArray<(StatId Least, StatId Most, string Key, string Fallback)> Damages =
    [
        (StatId.FireMinDamage, StatId.FireMaxDamage, "strModFireDamageRange", "Adds %d-%d Fire Damage"),
        (StatId.LightningMinDamage, StatId.LightningMaxDamage, "strModLightningDamageRange", "Adds %d-%d Lightning Damage"),
        (StatId.ColdMinDamage, StatId.ColdMaxDamage, "strModColdDamageRange", "Adds %d-%d Cold Damage"),
        (StatId.MagicMinDamage, StatId.MagicMaxDamage, "strModMagicDamageRange", "Adds %d-%d Magic Damage"),
    ];

    private static readonly ImmutableArray<StatId> Resistances = [StatId.FireResist, StatId.ColdResist, StatId.LightningResist, StatId.PoisonResist];
    private static readonly ImmutableArray<StatId> Attributes = [StatId.Strength, StatId.Dexterity, StatId.Vitality, StatId.Energy];

    // Told first and in other words than a modifier's, or of no use to a reader.
    private static readonly ImmutableArray<StatId> ToldApart =
    [
        StatId.Defense, StatId.MinDamage, StatId.MaxDamage, StatId.TwoHandedMinDamage, StatId.TwoHandedMaxDamage,
        StatId.AttackRate, StatId.VelocityPercent, StatId.PoisonMinDamage, StatId.PoisonMaxDamage, StatId.ChanceToBlock,
    ];

    private readonly GameDatabase _data;
    private readonly Lazy<IReadOnlyDictionary<StatId, Description>> _descriptions;

    /// <summary>Descriptions from <paramref name="data"/>'s tables and strings.</summary>
    public ItemDescriber(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _descriptions = new(Load);
    }

    /// <summary>The item's name: a unique's or set piece's own ("Magefist"), a runeword's ("Leaf"), else its base's ("Grand Charm").</summary>
    public string Name(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var words = _data.Localization;
        if (item.IsRuneword && Runeword(item) is { } runeword)
            return words.Translate(runeword.Key, "item-runes.json") is { Length: > 0 } made && made != runeword.Key ? made : runeword.Name;
        var own = !item.IsIdentified ? null : item.Quality switch
        {
            ItemQuality.Unique => _data.UniqueItems.Find(item.FileIndex)?.Name,
            ItemQuality.Set => _data.SetItems.Find(item.FileIndex)?.Name,
            _ => null,
        };
        return Plain(own is { Length: > 0 } ? words.Translate(own, "item-names.json") ?? own : Base(item));
    }

    /// <summary>The base item's name ("Light Gauntlets").</summary>
    public string Base(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return Plain(_data.Localization.GetItemName(item.Class) ?? item.Info?.Name ?? item.Class.ToString());
    }

    /// <summary>What the item gives, a line each, in the game's order; empty for one that gives nothing (a potion, a gem, a key).</summary>
    public IReadOnlyList<string> Lines(Item item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (!item.IsIdentified && item.Quality is not (ItemQuality.Normal or ItemQuality.Superior or ItemQuality.LowQuality))
            return ["Unidentified"];
        var lines = new List<string>();
        int? Of(StatId stat) => item.GetStat(stat);
        if (Of(StatId.TwoHandedMaxDamage) is > 0 and var most)
            lines.Add($"Damage {Of(StatId.TwoHandedMinDamage) ?? 0}-{most}");
        else if (Of(StatId.MaxDamage) is > 0 and var one)
            lines.Add(Of(StatId.MinDamage) is { } least and > 0 && least <= one ? $"Damage {least}-{one}" : $"+{one} to Maximum Damage");
        if (Of(StatId.Defense) is > 0 and var defense)
            lines.Add($"Defense {defense}");

        var left = item.Stats.Where(s => s.Value != 0 && !ToldApart.Contains(s.Id)).ToList();
        var told = new List<(int Priority, string Text)>();
        foreach (var (least, highest, key, fallback) in Damages)
        {
            if (left.Where(s => s.Id == least).Select(s => (int?)s.Value).FirstOrDefault() is not { } low
                || left.Where(s => s.Id == highest).Select(s => (int?)s.Value).FirstOrDefault() is not { } high)
                continue;
            left.RemoveAll(s => s.Id == least || s.Id == highest);
            told.Add((Priority(highest), low == high
                ? Single(highest, high) ?? Format(_data.Localization.Get(key) ?? fallback, low, high)
                : Format(_data.Localization.Get(key) ?? fallback, low, high)));
        }

        Together(left, told, Resistances, "strModAllResistances", "All Resistances +%d");
        Together(left, told, Attributes, "Moditem2allattrib", "+%d to all Attributes");
        foreach (var stat in left)
        {
            if (Describe(stat) is { Length: > 0 } text)
                told.Add((Priority(stat.Id), text));
        }

        // (The sort is stable: stats of one priority stay as the item lists them.)
        lines.AddRange(told.OrderByDescending(t => t.Priority).Select(t => t.Text));
        return lines;
    }

    // The four of them equal: one line instead of four, as the game's tooltip has it.
    private void Together(List<Stat> left, List<(int, string)> told, ImmutableArray<StatId> stats, string key, string fallback)
    {
        var values = stats.Select(id => left.Where(s => s.Id == id).Select(s => s.Value).FirstOrDefault()).Distinct().ToList();
        if (values is not [not 0])
            return;
        left.RemoveAll(s => stats.Contains(s.Id));
        told.Add((Priority(stats[0]), Format(_data.Localization.Get(key) ?? fallback, values[0])));
    }

    private int Priority(StatId stat) => _descriptions.Value.GetValueOrDefault(stat)?.Priority ?? 0;

    private string? Single(StatId stat, int value) => Describe(new Stat(stat, value));

    private string? Describe(Stat stat)
    {
        if (stat.Id == StatId.NumSockets)
            return $"Socketed ({stat.Value})";
        if (_descriptions.Value.GetValueOrDefault(stat.Id) is not { } how)
            return null;
        var text = stat.Value < 0 && how.Negative.Length > 0 ? how.Negative : how.Positive;
        if (_data.Localization.Get(text) is not { Length: > 0 } words)
            return null;
        var (skill, level) = (stat.Layer >> 6, stat.Layer & 63);
        var line = how.Function switch
        {
            // A class's skills: the string is the class's own ("+%d to Sorceress Skill Levels").
            13 => $"+{stat.Value} to {(CharacterClass)stat.Layer} Skill Levels",
            14 => $"+{stat.Value} to {_data.Localization.GetSkillTreeName((CharacterClass)(stat.Layer >> 3), PageOfTab(stat.Layer)) ?? "Class"} Skills",
            15 => Format(words, stat.Value, level, Skill(skill)),
            16 => Format(words, stat.Value, Skill(stat.Layer)),
            24 => $"Level {level} {Skill(skill)} ({stat.Value & 0xFF}/{stat.Value >> 8} Charges)",
            27 or 28 => $"+{stat.Value} to {Skill(stat.Layer)}",
            // By type of monster, by the time of day: not worth a line.
            17 or 18 or 22 or 23 => null,
            _ => Format(words, stat.Value),
        };
        // (Its only second string is "(Based on Character Level)"; the value is what one level gives.)
        return how.Second.Length > 0 && line is not null ? $"{line} per level" : line;
    }

    // charstats.txt's tabs (0 to 2) name the pages of skilldesc.txt in order.
    private static int PageOfTab(int layer) => (layer & 7) + 1;

    private string Skill(int id)
    {
        var skill = _data.Skills.Find((SkillId)id);
        var key = skill is null ? null : _data.GetTable("skilldesc") is { } table ? SkillNameKey(table, skill.Description) : null;
        return (key is null ? null : _data.Localization.Get(key, "skills.json")) is { Length: > 0 } name ? Plain(name) : skill?.Name ?? $"skill {id}";
    }

    private static string? SkillNameKey(ExcelTable table, string description)
    {
        var (row, name) = (table.GetColumnIndex("skilldesc"), table.GetColumnIndex("str name"));
        if (row < 0 || name < 0)
            return null;
        for (var r = 0; r < table.RowCount; r++)
        {
            if (string.Equals(table.GetString(r, row), description, StringComparison.OrdinalIgnoreCase))
                return table.GetString(r, name);
        }

        return null;
    }

    // The runeword the stats are of: of those that go into the base, the one whose own stats the item has all of, the one with most.
    private RunewordInfo? Runeword(Item item) =>
        _data.Runewords.Where(r => r.Enabled && r.Types.Any(t => _data.IsItemType(item.TypeCode ?? "", t)))
            .Select(r => (Word: r, Stats: _data.StatsOf(r.Properties)))
            .Where(r => r.Stats.Count > 0 && r.Stats.All(s => item.Stats.Contains(s.Id, s.Layer)))
            .OrderByDescending(r => r.Stats.Count).Select(r => r.Word).FirstOrDefault();

    private IReadOnlyDictionary<StatId, Description> Load()
    {
        var found = new Dictionary<StatId, Description>();
        if (_data.GetTable("itemstatcost") is not { } table || !table.HasColumn("descfunc"))
            return found;
        int stat = table.GetColumnIndex("Stat"), priority = table.GetColumnIndex("descpriority"), function = table.GetColumnIndex("descfunc");
        int positive = table.GetColumnIndex("descstrpos"), negative = table.GetColumnIndex("descstrneg"), second = table.GetColumnIndex("descstr2");
        string Text(int row, int column) => column < 0 ? "" : table.GetString(row, column);
        for (var row = 0; row < table.RowCount; row++)
        {
            if (_data.StatIds.TryGetValue(table.GetString(row, stat), out var id) && Text(row, positive).Length > 0)
                found.TryAdd(id, new Description(table.ParseInt32(row, priority), table.ParseInt32(row, function), Text(row, positive), Text(row, negative), Text(row, second)));
        }

        return found;
    }

    /// <summary>
    /// A string of the game's with its places filled: C's printf marks ("%+d", "%d%%", "%s"), as many as there are values
    /// for, and without the colour codes ("ÿc3") and line breaks. "%+d" gives a sign; one that has "+" before "%d" keeps it for
    /// a value above 0 only.
    /// </summary>
    internal static string Format(string text, params object[] values)
    {
        var next = 0;
        var filled = Mark().Replace(text, mark =>
        {
            if (mark.Value == "%%")
                return "%";
            if (next >= values.Length)
                return "";
            var value = values[next++];
            if (value is not int number)
                return string.Format(CultureInfo.InvariantCulture, "{0}", value);
            var digits = number.ToString(CultureInfo.InvariantCulture);
            return mark.Value.Contains('+', StringComparison.Ordinal) && number >= 0 ? "+" + digits : digits;
        });
        return Plain(filled);
    }

    private static string Plain(string text) => Colour().Replace(text, "").Replace('\n', ' ').Trim();

    [GeneratedRegex(@"%%|\+?%[+]?\d*[dsiu]")]
    private static partial Regex Mark();

    [GeneratedRegex("ÿc.|\\[\\w+\\]")]
    private static partial Regex Colour();
}
