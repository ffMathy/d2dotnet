using D2Dotnet.Automation.Characters;

namespace D2Dotnet.Automation.Town;

/// <summary>The list of mercenaries a hirer offers, read from the texts of its panel: which entry brings the skill the build's plan wants.</summary>
// (Hired blind from the top, four guards at 7,900 gold each, Defiance and three times Thorns, where Might was wanted: the game's Nightmare list
// mixes six auras; run4078 09:21:50-58, 25 December 2026.)
internal static class HireList
{
    // What tells the hirelings of one hirer apart, as hireling.txt's HireDesc names it on the list.
    private static readonly System.Collections.Immutable.ImmutableArray<string> Skills = ["Prayer", "Defiance", "Blessed Aim", "Thorns", "Holy Freeze", "Might", "Fire Arrow", "Cold Arrow"];

    /// <summary>The skill each entry names, from the top; empty when the panel's texts name none.</summary>
    /// <param name="texts">The panel's texts, in the order of its widgets, each with the widget it is in.</param>
    public static IReadOnlyList<string> Entries(IEnumerable<(string Path, string Text)> texts) =>
        [.. texts.Select(t => (t.Path, Skill: Skills.FirstOrDefault(s => t.Text.Contains(s, StringComparison.OrdinalIgnoreCase))))
            .Where(t => t.Skill is not null).DistinctBy(t => t.Path).Select(t => t.Skill!)];

    // (Hell's guards sell Holy Freeze and Might as Nightmare's do: hireling.txt's rows 33 to 35, difficulty 3, beside the 12 to 14 of Prayer, Defiance
    // and Blessed Aim. By the old list alone Ysmira's Holy Freeze guard was to be swapped for a Defiance one; run4188 21:57:09, 26 December 2026.)
    /// <summary>Whether Act 2's guards with Holy Freeze and Might, the guides' choice, are for hire on the difficulty: from Nightmare on.</summary>
    /// <param name="difficulty">The difficulty hired on.</param>
    public static bool SellsTheGuidesAuras(Difficulty difficulty) => difficulty != Difficulty.Normal;

    /// <summary>The skill a mercenary of the kind has on the difficulty.</summary>
    /// <param name="kind">The kind.</param>
    /// <param name="difficulty">The difficulty hired on.</param>
    public static string SkillOf(MercenaryKind kind, Difficulty difficulty) => (kind, SellsTheGuidesAuras(difficulty)) switch
    {
        (MercenaryKind.Act1Fire, _) => "Fire Arrow",
        (MercenaryKind.Act2Defensive, true) => "Holy Freeze",
        (MercenaryKind.Act2Defensive, false) => "Defiance",
        (_, true) => "Might",
        _ => "Blessed Aim",
    };
}
