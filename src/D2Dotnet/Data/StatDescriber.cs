using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Globalization;
using System.Text.RegularExpressions;
using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// Stats in the game's own words, a line each ("+20% Faster Cast Rate"), from itemstatcost.txt's descriptions
/// (<c>descpriority</c>, <c>descfunc</c>, <c>descstrpos</c>, the groups <c>dgrp</c>...) and the string tables.
/// </summary>
/// <remarks>
/// Every stat with a value is told: a pair of least and most damage as one line, the four resistances or attributes as
/// one when they are equal, and one the game has no description of by its name as words ("Stun Length: 5").
/// </remarks>
public sealed partial class StatDescriber
{
    // The pairs the game tells as one line: the least, the most, the string of a range and of one number.
    private static readonly ImmutableArray<(StatId Least, StatId Most, string Range, string One)> Pairs =
    [
        (StatId.FireMinDamage, StatId.FireMaxDamage, "strModFireDamageRange", "strModFireDamage"),
        (StatId.LightningMinDamage, StatId.LightningMaxDamage, "strModLightningDamageRange", "strModLightningDamage"),
        (StatId.ColdMinDamage, StatId.ColdMaxDamage, "strModColdDamageRange", "strModColdDamage"),
        (StatId.MagicMinDamage, StatId.MagicMaxDamage, "strModMagicDamageRange", "strModMagicDamage"),
        (StatId.MinDamage, StatId.MaxDamage, "strModMinDamageRange", "strModMinDamage"),
        (StatId.EnhancedDamage, StatId.EnhancedDamageMax, "", "strModEnhancedDamage"),
    ];

    private readonly GameDatabase _data;
    private readonly Lazy<FrozenDictionary<StatId, Description>> _descriptions;

    private sealed record Description(
        string Name, int Priority, int Function, int Value, string Positive, string Negative, string Second,
        int Group, string GroupText, int LevelShift, int ValueShift);

    /// <summary>The words of <paramref name="data"/>'s tables and strings.</summary>
    public StatDescriber(GameDatabase data)
    {
        ArgumentNullException.ThrowIfNull(data);
        _data = data;
        _descriptions = new(Load);
    }

    /// <summary>
    /// What <paramref name="stats"/> give, a line each, in the order the game lists them. The stats are as the game stores
    /// them (<see cref="Item.RawStats"/>): per-level ones in eighths of a point, lengths in frames.
    /// </summary>
    /// <param name="stats">The stats; those of value 0 are left out.</param>
    /// <param name="level">The level per-level stats are worked out for; null: told for one level.</param>
    public IReadOnlyList<string> Lines(IEnumerable<Stat> stats, int? level = null)
    {
        ArgumentNullException.ThrowIfNull(stats);
        var left = stats.Where(s => s.Value != 0).ToList();
        var told = new List<(int Priority, string Text)>();
        foreach (var pair in Pairs)
            Pair(left, told, pair.Least, pair.Most, pair.Range, pair.One);
        Poison(left, told);
        foreach (var group in left.Select(s => Of(s.Id)?.Group ?? 0).Where(g => g > 0).Distinct().ToList())
            Group(left, told, group);
        foreach (var stat in left)
            told.Add((Of(stat.Id)?.Priority ?? -1, Line(stat, level)));
        // (The sort is stable: stats of one priority stay as the item lists them.)
        return told.Where(t => t.Text.Length > 0).OrderByDescending(t => t.Priority).Select(t => t.Text).ToList();
    }

    /// <summary>One of the game's strings (item-modifiers.json) with its places filled, or <paramref name="fallback"/> so when the game lacks it.</summary>
    internal string Text(string key, string fallback, params object[] values) => Format(_data.Localization.Get(key) ?? fallback, values);

    /// <summary>A skill's name.</summary>
    internal string Skill(int id)
    {
        var skill = _data.Skills.Find((SkillId)id);
        var key = skill is null ? null : _data.GetTable("skilldesc") is { } table ? Cell(table, "skilldesc", skill.Description, "str name") : null;
        return (key is null ? null : _data.Localization.Get(key, "skills.json")) is { Length: > 0 } name ? Plain(name) : skill?.Name ?? $"skill {id}";
    }

    /// <summary>"(Sorceress Only)"; empty for a class the game does not know.</summary>
    internal string OnlyOf(CharacterClass characterClass) => ClassText(characterClass, "StrClassOnly") ?? $"({characterClass} Only)";

    /// <summary>The class of the game's three letters for it ("sor"), or null.</summary>
    internal static CharacterClass? ClassOf(string code) => code.Length != 3 ? null
        : Enum.GetValues<CharacterClass>().Where(c => c.ToString().StartsWith(code, StringComparison.OrdinalIgnoreCase)).Select(c => (CharacterClass?)c).FirstOrDefault();

    private Description? Of(StatId stat) => _descriptions.Value.GetValueOrDefault(stat);

    private static Stat? Take(List<Stat> left, StatId id)
    {
        var at = left.FindIndex(s => s.Id == id);
        if (at < 0)
            return null;
        var stat = left[at];
        left.RemoveAt(at);
        return stat;
    }

    // The least and the most damage as one line.
    private void Pair(List<Stat> left, List<(int, string)> told, StatId least, StatId most, string range, string one)
    {
        if (!left.Exists(s => s.Id == least) || !left.Exists(s => s.Id == most))
            return;
        var (low, high) = (left.Find(s => s.Id == least).Value, left.Find(s => s.Id == most).Value);
        // (No range of percent: one of another size stays two lines.)
        if (low != high && range.Length == 0)
            return;
        _ = (Take(left, least), Take(left, most));
        told.Add((Of(most)?.Priority ?? 0, low == high ? Text(one, "%+d damage", high) : Text(range, "Adds %d-%d damage", low, high)));
        if (least == StatId.ColdMinDamage && Take(left, StatId.ColdLength) is { } chill)
            told.Add((Of(most)?.Priority ?? 0, $"Chills for {Seconds(chill.Value)}"));
    }

    // Poison is stored as 256ths of a point a frame, over its length; several sources add their lengths up.
    private void Poison(List<Stat> left, List<(int, string)> told)
    {
        if (!left.Exists(s => s.Id == StatId.PoisonMinDamage) || !left.Exists(s => s.Id == StatId.PoisonMaxDamage) || !left.Exists(s => s.Id == StatId.PoisonLength))
            return;
        var (low, high, length) = (Take(left, StatId.PoisonMinDamage)!.Value.Value, Take(left, StatId.PoisonMaxDamage)!.Value.Value, Take(left, StatId.PoisonLength)!.Value.Value);
        var frames = length / Math.Max(1, Take(left, StatId.PoisonCount)?.Value ?? 1);
        int Whole(int rate) => (int)(((long)rate * frames + 128) / 256);
        var seconds = Math.Max(1, frames / 25);
        told.Add((Of(StatId.PoisonMaxDamage)?.Priority ?? 0, Whole(low) == Whole(high)
            ? Text("strModPoisonDamage", "%+d poison damage over %d seconds", Whole(high), seconds)
            : Text("strModPoisonDamageRange", "Adds %d-%d poison damage over %d seconds", Whole(low), Whole(high), seconds)));
    }

    // Every stat of the group there and equal: one line instead of four.
    private void Group(List<Stat> left, List<(int, string)> told, int group)
    {
        var members = _descriptions.Value.Where(d => d.Value.Group == group).ToList();
        var values = members.Select(m => left.Where(s => s.Id == m.Key).Select(s => s.Value).FirstOrDefault()).Distinct().ToList();
        if (values is not [not 0] || _data.Localization.Get(members[0].Value.GroupText) is not { Length: > 0 } text)
            return;
        left.RemoveAll(s => members.Exists(m => m.Key == s.Id));
        told.Add((members.Max(m => m.Value.Priority), Format(text, values[0])));
    }

    private string Line(Stat stat, int? level)
    {
        if (Of(stat.Id) is not { } how || how.Function == 0 || _data.Localization.Get(stat.Value < 0 && how.Negative.Length > 0 ? how.Negative : how.Positive) is not { Length: > 0 } words)
            return Named(stat);
        var (skill, skillLevel) = (stat.Layer >> 6, stat.Layer & 63);
        if (how.LevelShift > 0 && how.Second.Length > 0)
        {
            // Worth its value times the level, shifted down (op param 3: the value is in eighths of a point).
            if (level is { } at)
                return $"{Format(words, (int)((long)stat.Value * at >> how.LevelShift >> how.ValueShift))} {Text(how.Second, "(Based on Character Level)")}";
            return $"{Format(words, stat.Value / (double)(1L << how.LevelShift + how.ValueShift))} per level";
        }

        return how.Function switch
        {
            11 => Replenishes(stat.Value),
            12 => stat.Value > 1 ? $"{Format(words)} +{stat.Value}" : Format(words),
            13 => ClassText((CharacterClass)stat.Layer, "StrAllSkills") is { } all ? Format(all, stat.Value) : $"+{stat.Value} to {(CharacterClass)stat.Layer} Skill Levels",
            14 => Tab(stat),
            15 => Format(words, stat.Value, skillLevel, Skill(skill)),
            16 => Format(words, stat.Value, Skill(stat.Layer)),
            17 or 18 => ByTime(stat.Value, words),
            22 => $"{Format(words, stat.Value)} {MonsterKind(stat.Layer)}",
            23 => $"{stat.Value}% Reanimate as: {_data.Localization.GetMonsterName((MonsterId)stat.Layer) ?? "a monster"}",
            24 => Format(words, skillLevel, Skill(skill), stat.Value & 0xFF, stat.Value >> 8),
            27 => OfClass(stat, words),
            28 => Format(words, stat.Value, Skill(stat.Layer)),
            // (The string says which way it goes.)
            29 => Format(words, Math.Abs(stat.Value)),
            _ when stat.Id == StatId.FireSkills && Element(stat.Layer) is { } element => Format(words, stat.Value).Replace("Fire", element, StringComparison.Ordinal),
            _ => Format(words, words.StartsWith("-%", StringComparison.Ordinal) ? Math.Abs(stat.Value) : stat.Value),
        };
    }

    // "+3 to Fire Bolt (Sorceress Only)".
    private string OfClass(Stat stat, string words)
    {
        var only = _data.Skills.Find((SkillId)stat.Layer) is { } skill && ClassOf(skill.CharacterClass) is { } itsClass ? OnlyOf(itsClass) : "";
        return Format(words, stat.Value, Skill(stat.Layer), only);
    }

    // "+1 to Cold Skills (Sorceress Only)": the layer is the class (by 8) and which of its three tabs.
    private string Tab(Stat stat)
    {
        var characterClass = (CharacterClass)(stat.Layer >> 3);
        return ClassText(characterClass, $"StrSkillTab{(stat.Layer & 7) + 1}") is { } tab
            ? $"{Format(tab, stat.Value)} {OnlyOf(characterClass)}"
            : $"+{stat.Value} to {characterClass} Skills";
    }

    private string? ClassText(CharacterClass characterClass, string column) =>
        _data.GetTable("charstats") is { } table && Cell(table, "class", characterClass.ToString(), column) is { Length: > 0 } key ? _data.Localization.Get(key) : null;

    // "+ to Fire Skills" with another element's number as its layer (the game's order of elements).
    private static string? Element(int layer) => layer switch { 2 => "Lightning", 3 => "Magic", 4 => "Cold", 5 => "Poison", _ => null };

    // A hundredth of a point of durability a second for each: "Repairs 1 durability in 20 seconds". (0: the rate is not known.)
    private string Replenishes(int rate) => rate switch
    {
        <= 0 => "Repairs durability",
        > 100 => Text("ModStre9t", "Repairs %d durability per second", rate / 100),
        _ => Text("ModStre9u", "Repairs %d durability in %d seconds", 1, 100 / rate),
    };

    // Packed: the time of day it is most at (2 bits), the least and the most (10 bits each).
    private string ByTime(int value, string words)
    {
        var (key, fallback) = (value & 3) switch
        {
            0 => ("ModStre9e", "%s (Increases During Daytime)"),
            1 => ("ModStre9g", "%s (Increases Near Dusk)"),
            2 => ("ModStre9d", "%s (Increases During Nighttime)"),
            _ => ("ModStre9f", "%s (Increases Near Dawn)"),
        };
        return Text(key, fallback, Format(words, value >> 12 & 0x3FF));
    }

    private string MonsterKind(int layer)
    {
        if (_data.GetTable("montype") is not { } table || layer >= table.RowCount)
            return "some monsters";
        return (_data.Localization.Get(table.GetString(layer, "strplur"), "monsters.json") ?? AsWords(table.GetString(layer, "type"))) is { Length: > 0 } name ? name : "some monsters";
    }

    // A stat the game has no words for, by its name.
    private string Named(Stat stat)
    {
        if (_data.StatIds.GetValueOrDefault("questitemdifficulty") == stat.Id && stat.Value is >= 0 and <= 2)
            return $"From {(Difficulty)stat.Value} difficulty";
        var name = Enum.IsDefined(stat.Id) && !stat.Id.ToString().StartsWith("Unused", StringComparison.Ordinal) ? stat.Id.ToString()
            : Of(stat.Id)?.Name is { Length: > 0 } column ? Regex.Replace(column, "^item_", "") : $"Stat {(int)stat.Id}";
        return stat.Id is StatId.ColdLength or StatId.PoisonLength ? $"{AsWords(name)}: {Seconds(stat.Value)}" : $"{AsWords(name)}: {stat.Value}";
    }

    private static string Seconds(int frames) =>
        frames is >= 25 and < 50 ? "1 second" : $"{(frames / 25.0).ToString("0.#", CultureInfo.InvariantCulture)} seconds";

    // "StunLength" and "stun_length" as "Stun Length".
    internal static string AsWords(string name) =>
        Regex.Replace(Regex.Replace(name.Replace('_', ' '), "(?<=[a-z])(?=[A-Z0-9])", " "), @"\b[a-z]", m => m.Value.ToUpperInvariant());

    private static string? Cell(ExcelTable table, string keyColumn, string key, string column)
    {
        var (by, wanted) = (table.GetColumnIndex(keyColumn), table.GetColumnIndex(column));
        for (var row = 0; by >= 0 && wanted >= 0 && row < table.RowCount; row++)
        {
            if (string.Equals(table.GetString(row, by), key, StringComparison.OrdinalIgnoreCase))
                return table.GetString(row, wanted);
        }

        return null;
    }

    private FrozenDictionary<StatId, Description> Load()
    {
        var found = new Dictionary<StatId, Description>();
        if (_data.GetTable("itemstatcost") is not { } table)
            return found.ToFrozenDictionary();
        string Text(int row, string column) => table.HasColumn(column) ? table.GetString(row, column) : "";
        int Number(int row, string column) => table.HasColumn(column) ? table.GetInt32(row, column) : 0;
        for (var row = 0; row < table.RowCount; row++)
        {
            var name = Text(row, "Stat");
            if (_data.StatIds.TryGetValue(name, out var id))
                found.TryAdd(id, new Description(name, Number(row, "descpriority"), Number(row, "descfunc"), Number(row, "descval"),
                    Text(row, "descstrpos"), Text(row, "descstrneg"), Text(row, "descstr2"), Number(row, "dgrp"), Text(row, "dgrpstrpos"),
                    Number(row, "op param"), Number(row, "ValShift")));
        }

        return found.ToFrozenDictionary();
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
            var (digits, positive) = value switch
            {
                int whole => (whole.ToString(CultureInfo.InvariantCulture), whole >= 0),
                double part => (part.ToString("0.##", CultureInfo.InvariantCulture), part >= 0),
                _ => (string.Format(CultureInfo.InvariantCulture, "{0}", value), false),
            };
            return mark.Value.Contains('+', StringComparison.Ordinal) && positive ? "+" + digits : digits;
        });
        return Plain(filled);
    }

    /// <summary>A string of the game's without its colour codes and line breaks.</summary>
    internal static string Plain(string text) => Colour().Replace(text, "").Replace('\n', ' ').Trim();

    [GeneratedRegex(@"%%|\+?%[+]?\d*[dsiu]")]
    private static partial Regex Mark();

    [GeneratedRegex("ÿc.|\\[\\w+\\]")]
    private static partial Regex Colour();
}
