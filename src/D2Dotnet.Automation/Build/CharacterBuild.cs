using System.Collections.Frozen;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Build;

// Stage 40 of the architecture's migration: the tables are the profile's (Profiles.FireSorceress.Plan, copied from here with
// their comments; SorceressProfileTests hold them equal). This record is the plan's runtime: ByClass is built from the
// built-in profiles, the PointSpender reads the game scope's profile.
// Stage 69 (step 17): moved verbatim out of the SampleBot's CharacterBuild.cs; what spends the points by it (SpendPointsAsync,
// NextStat, StrengthFor, NextSkill, Spendable) is the PointSpender's. The Strength goal takes the difficulty played and their
// level, which were all it read of the bot and the player.

/// <summary>
/// Where a class spends its points: stats by targets, skills by a plan of (skill, level) steps taken in order. A step
/// whose skill needs a level the character does not have yet waits; one whose skill needs other skills first spends
/// on those (skills.txt <c>reqskill</c>), so the plan only names the skills it wants.
/// </summary>
/// <param name="Stats">The stat targets, in order: each stat up to its value.</param>
/// <param name="RestOfTheStats">Where the points go once every target is reached.</param>
/// <param name="Skills">The skill plan's steps, in order: each skill up to its level.</param>
/// <param name="StrengthGoal">The Strength wanted (in all, gear counted) by the difficulty played and their level, or null for none.</param>
/// <param name="GearStrengthCap">The most Strength their gear may ask for.</param>
public sealed record CharacterBuild(
    IReadOnlyList<(StatId Stat, int UpTo)> Stats,
    StatId RestOfTheStats,
    IReadOnlyList<(SkillId Skill, int Level)> Skills,
    Func<Difficulty, int, int>? StrengthGoal = null,
    int GearStrengthCap = 156)
{
    // (Stage 44 of the architecture's migration: the Hammerdin's level a stat target starts at, and the skill steps the points are
    // saved for; none for the Fire Sorceress, whose spending is unchanged.)

    /// <summary>The level each stat target of <see cref="Stats"/> starts at (none: level 1 for every one).</summary>
    public IReadOnlyList<int> StatsFromLevel { get; init; } = [];

    /// <summary>Whether the points wait for each step of <see cref="Skills"/> while it cannot take one (none: no step waits).</summary>
    public IReadOnlyList<bool> SavePoints { get; init; } = [];

    /// <summary>The difficulty from which Dexterity is raised until the shield stops three blows in four, or null for never.</summary>
    public Difficulty? FullBlockFrom { get; init; }

    /// <summary>The builds per class: those of the built-in profiles with a plan.</summary>
    public static IReadOnlyDictionary<CharacterClass, CharacterBuild> ByClass { get; } =
        Profiles.Builtin.Values.Where(p => p.Plan is not null).ToFrozenDictionary(p => p.Class, p => From(p.Plan!));

    /// <summary>The runtime of a profile's plan: its Strength goal by the difficulty played and their level.</summary>
    public static CharacterBuild From(BuildPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return new(
            [.. plan.Stats.Select(s => (s.Stat, s.UpTo))],
            plan.RestOfTheStats,
            [.. plan.Skills.Select(s => (s.Skill, s.Level))],
            plan.StrengthGoal.Count == 0 ? null : (difficulty, level) => plan.StrengthGoalAt(difficulty, level) ?? 0,
            plan.GearStrengthCap)
        {
            StatsFromLevel = [.. plan.Stats.Select(s => s.FromLevel)],
            FullBlockFrom = plan.FullBlockFrom,
            SavePoints = [.. plan.Skills.Select(s => s.SavePoints)],
        };
    }
}
