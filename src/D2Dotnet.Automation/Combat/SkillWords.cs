using System.Text.RegularExpressions;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of docs/architecture.md (CLAUDE.md, "the panel speaks to people"): a skill named as a player says it on the
// panel and in the log ("Frozen Armor", not FrozenArmor), the overlay's split of a name in words.

/// <summary>A skill's name as a player says it.</summary>
public static partial class SkillWords
{
    /// <summary>The skill's name in words: "Frozen Armor", "Battle Orders".</summary>
    public static string Of(SkillId skill) => SmallWords().Replace(Words().Replace(skill.ToString(), " "), m => m.Value.ToLowerInvariant());

    // (Stage 49 of docs/architecture.md: "Burst of Speed", "Wake of Fire", as the game writes them, not "Burst Of Speed".)
    [GeneratedRegex(@"(?<= )(Of|The)(?= )")]
    private static partial Regex SmallWords();

    // (The Overlay's split: a capital or a digit after a small letter, a capital after a digit.)
    [GeneratedRegex(@"(?<=[a-z])(?=[A-Z0-9])|(?<=[0-9])(?=[A-Z])")]
    private static partial Regex Words();
}
