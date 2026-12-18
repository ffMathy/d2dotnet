using D2Dotnet.Data;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules, "the panel speaks to people"): a skill named as a player says it on the
// panel and in the log ("Frozen Armor", not FrozenArmor), the overlay's split of a name in words.

/// <summary>A skill's name as a player says it.</summary>
public static class SkillWords
{
    /// <summary>The skill's name in words: "Frozen Armor", "Battle Orders".</summary>
    public static string Of(SkillId skill) => NameWords.Of(skill.ToString());
}
