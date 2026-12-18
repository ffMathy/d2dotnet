using System.Collections.Immutable;
namespace D2Dotnet.Automation.Activities;

// Stage 52 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's LevellingGuide (LevellingGuide.cs), moved verbatim behind
// ILevellingPlan: the level wanted before each act boss, and where the guides level by difficulty, act and level.

/// <summary>The levels to reach before the act bosses, and where to level for a level.</summary>
/// <remarks>
/// Default <see cref="GuideLevellingPlan"/>: the levels and areas the guides give, by difficulty and act. Register
/// one of your own before <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="ILevellingPlan"/></example>
public interface ILevellingPlan
{
    /// <summary>The level to reach before the act boss's quest (Andariel, Duriel, Mephisto, Diablo, Baal); 0 for another quest.</summary>
    int BossLevel(Difficulty difficulty, QuestId quest);

    /// <summary>The levelling areas of the act for the level, or none when the plan names none there.</summary>
    IReadOnlyList<AreaId> Areas(Difficulty difficulty, ActId act, int characterLevel);
}

/// <summary>
/// The levels and places of the online levelling guides (read 2026-11-29):
/// <list type="bullet">
/// <item>Maxroll, "Leveling Strategies" (maxroll.gg/d2/resources/general-leveling): Den of Evil to ~5, Tristram or the
/// Countess to 13-15, Tomb runs from 13 to ~23.5, Travincal to ~23.75, Normal Baal runs 25-40, Nightmare Baal runs
/// 41-60, Hell Chaos and Baal runs 60+.</item>
/// <item>Maxroll, "Sorceress Leveling Guide" (maxroll.gg/d2/guides/sorceress-leveling): Act 1 Normal up to 13, "reach
/// Level 18 before you go to Act 3", "the end of Act 3 is at least Level 19.8", Normal ends at 25-26; Nightmare at
/// ~38-40 and Hell at 65+ (its hardcore targets).</item>
/// <item>DiabloBytes, "Leveling Guide" (diablobytes.com/d2-resurrected/guides/leveling-guide): Normal Tristram 1-15,
/// Tombs 15-20 (to 24), the Ancients 24-25, Baal 25-40; Nightmare at 40, its story 40-48, Chaos Sanctuary 48-58, Baal
/// 58-70; Hell at 70, the Pit 70-75, Chaos 75-82, Baal 82+.</item>
/// </list>
/// None gives a level per act boss: the boss levels here are the guides' act milestones (the level an act is left at,
/// and the level a difficulty is entered at).
/// </summary>
public sealed class GuideLevellingPlan : ILevellingPlan
{
    /// <summary>The one plan (it keeps nothing).</summary>
    public static GuideLevellingPlan Instance { get; } = new();

    /// <inheritdoc/>
    public int BossLevel(Difficulty difficulty, QuestId quest) => (difficulty, quest) switch
    {
        // Normal: Act 1 left at 13; 18 before Act 3; 19.8 at the end of Act 3; Travincal to ~24; Normal left at 26.
        (Difficulty.Normal, QuestId.Act1SistersToTheSlaughter) => 13,
        (Difficulty.Normal, QuestId.Act2TheSevenTombs) => 18,
        (Difficulty.Normal, QuestId.Act3TheGuardian) => 20,
        (Difficulty.Normal, QuestId.Act4TerrorsEnd) => 24,
        (Difficulty.Normal, QuestId.Act5EveOfDestruction) => 26,
        // Nightmare, entered at 38-40: its story to 48, the Chaos Sanctuary 48-58, Baal from 58 (the Ancients at 60).
        (Difficulty.Nightmare, QuestId.Act1SistersToTheSlaughter) => 40,
        (Difficulty.Nightmare, QuestId.Act2TheSevenTombs) => 44,
        (Difficulty.Nightmare, QuestId.Act3TheGuardian) => 48,
        (Difficulty.Nightmare, QuestId.Act4TerrorsEnd) => 55,
        (Difficulty.Nightmare, QuestId.Act5EveOfDestruction) => 62,
        // Hell, entered at 65-70: the Pit 70-75, Chaos 75-82, Baal from 82.
        (Difficulty.Hell, QuestId.Act1SistersToTheSlaughter) => 70,
        (Difficulty.Hell, QuestId.Act2TheSevenTombs) => 72,
        (Difficulty.Hell, QuestId.Act3TheGuardian) => 75,
        (Difficulty.Hell, QuestId.Act4TerrorsEnd) => 80,
        (Difficulty.Hell, QuestId.Act5EveOfDestruction) => 85,
        _ => 0,
    };

    private static readonly ImmutableArray<AreaId> Tombs =
    [
        AreaId.TalRashasTomb1, AreaId.TalRashasTomb2, AreaId.TalRashasTomb3, AreaId.TalRashasTomb4,
        AreaId.TalRashasTomb5, AreaId.TalRashasTomb6, AreaId.TalRashasTomb7,
    ];

    // Where the guides level, by difficulty, act and level range (from, up to but not with): Act 1 Normal's Den of Evil,
    // Tristram and the Countess stay with LevellingAreaSelector.Choose (they depend on the quests done).
    private static readonly ImmutableArray<(Difficulty Difficulty, ActId Act, int From, int To, ImmutableArray<AreaId> Areas)> Spots =
    [
        (Difficulty.Normal, ActId.Act2, 13, 25, Tombs),
        (Difficulty.Normal, ActId.Act3, 20, 25, [AreaId.Travincal]),
        (Difficulty.Normal, ActId.Act5, 25, 41, [AreaId.ThroneOfDestruction]),
        (Difficulty.Nightmare, ActId.Act4, 48, 58, [AreaId.ChaosSanctuary]),
        // (To the end of Nightmare: Baal's waves stay the fastest there once Hell is put off, the user, 15 December 2026.)
        (Difficulty.Nightmare, ActId.Act5, 58, 100, [AreaId.ThroneOfDestruction]),
        (Difficulty.Hell, ActId.Act1, 70, 75, [AreaId.PitLevel1, AreaId.PitLevel2]),
        (Difficulty.Hell, ActId.Act4, 75, 82, [AreaId.ChaosSanctuary]),
        (Difficulty.Hell, ActId.Act5, 82, 100, [AreaId.ThroneOfDestruction]),
    ];

    /// <inheritdoc/>
    public IReadOnlyList<AreaId> Areas(Difficulty difficulty, ActId act, int characterLevel) =>
        Spots.Where(s => s.Difficulty == difficulty && s.Act == act && characterLevel >= s.From && characterLevel < s.To)
            .SelectMany(s => s.Areas)
            .ToList();
}
