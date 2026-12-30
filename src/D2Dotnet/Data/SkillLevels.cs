using D2Dotnet.Game;

namespace D2Dotnet.Data;

/// <summary>
/// The level a skill works at, as the game's skill tree has it: the points spent on it and everything that adds to them
/// (gear, charms, a shrine). The game's memory keeps only the points with the skill
/// (<see cref="SkillPoints.Level"/>); what adds to them is in the player's stats, summed over all the character wears and carries.
/// </summary>
public static class SkillLevels
{
    // The most a "+3 to Battle Orders" meant for any class adds for the class whose own skill it is.
    private const int MostOfOwn = 3;

    /// <summary>
    /// The level <paramref name="skill"/> works at for <paramref name="player"/>. What adds to all skills, their class's, a
    /// tree's or an element's counts only for a skill the character has (points spent, or given by an item); "+3 to Teleport" for any
    /// class gives them the skill itself.
    /// </summary>
    public static int Total(GameDatabase data, MainPlayer player, SkillId skill)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(player);
        var spent = player.Skills.TryGetValue(skill, out var points) ? points.Learned : 0;
        if (data.Skills.Find(skill) is not { CharacterClass.Length: > 0 } info)
            return spent;

        int Given(StatId stat, int layer = 0) => player.Stats.GetValue(stat, (ushort)layer) ?? 0;
        var own = StatDescriber.ClassOf(info.CharacterClass) == player.Class;
        var granted = Given(StatId.NonClassSkill, (int)skill);
        var has = spent + (own ? Math.Min(granted, MostOfOwn) : granted);
        if (has == 0)
            return 0;
        var added = Given(StatId.AllSkills) + (ElementOf(info.Element) is > 0 and var element ? Given(StatId.FireSkills, element) : 0);
        if (own)
        {
            added += Given(StatId.AddClassSkills, (int)player.Class) + Given(StatId.SingleSkill, (int)skill);
            if (data.SkillDescriptions.Find(info.Description) is { Page: > 0 and var page })
                added += Given(StatId.AddSkillTab, TabLayer(player.Class, page));
        }

        return has + added;
    }

    /// <summary>
    /// The layer <see cref="StatId.AddSkillTab"/> has ("+1 to Traps") for a page of a class's skill tree: eight numbers a class, though it has
    /// three pages. (Immortal King's Will, a Barbarian's Warcries: 34.)
    /// </summary>
    /// <param name="characterClass">The class.</param>
    /// <param name="page">The page, from 1 (skilldesc.txt's SkillPage).</param>
    public static int TabLayer(CharacterClass characterClass, int page) => (int)characterClass * 8 + page - 1;

    // The number the stat of "+3 to Fire Skills" has for an element (its layer), in the game's order of elements.
    private static int ElementOf(string code) => code switch { "fire" => 1, "ltng" => 2, "mag" => 3, "cold" => 4, "pois" => 5, _ => 0 };
}
