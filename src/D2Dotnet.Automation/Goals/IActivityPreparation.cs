using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Goals;

// Stage 69 (step 20) of the architecture's migration: the ILegacyGoalRunner seam, through which the goal runner (Goals.GoalRunner)
// and its interrupt handlers asked the SampleBot's QuestRunner what its loop did round each try since stage 51, is a role of
// the library now: the same members, answered by ActivityPreparation over the library's roles. A role of its own so the
// runner's tests fake it (convention (d)). BeginRun and CollectRewardsAsync joined it: what QuestRunner.Run did before and
// after the goal.

/// <summary>What the goal runner does round each try: what comes before it, its proofs, and the ways out of it.</summary>
/// <remarks>
/// Default <see cref="ActivityPreparation"/>. Register one of your own before <c>AddD2Automation</c>, and every
/// consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IActivityPreparation"/></example>
public interface IActivityPreparation
{
    /// <summary>A run of a goal begins: the first look at the game (the aim, a start out of town) is taken again.</summary>
    void BeginRun();

    /// <summary>Their level as the memory has it (no safe point), or null when the character is not read.</summary>
    int? ReadLevel();

    /// <summary>Their level, read anew (a safe point: the heartbeat's guards run).</summary>
    int Level();

    /// <summary>A try of <paramref name="activity"/> begins (the panel's title, the potions rule, the input hook's tally).</summary>
    void Trying(IActivity activity);

    /// <summary>
    /// What comes before a try, out of town and in it: the first look at the game, the healer, points, skills, rewards and
    /// books, and the town chores (unless <paramref name="choresDone"/>: just run for another activity put first). May
    /// throw an interrupt.
    /// </summary>
    Task PrepareAsync(IActivity activity, bool choresDone, CancellationToken cancellationToken = default);

    /// <summary>Levels in the act's wilderness until their level is <paramref name="level"/>.</summary>
    Task LevelUpAsync(int level, CancellationToken cancellationToken = default);

    /// <summary><paramref name="activity"/> starts (its proof and title).</summary>
    void Starting(IActivity activity);

    /// <summary><paramref name="activity"/> is done after its run (its proof).</summary>
    Task CompletedAsync(IActivity activity, CancellationToken cancellationToken = default);

    /// <summary>Talks to the givers of the rewards the quest log says are waiting (in town only).</summary>
    Task CollectRewardsAsync(CancellationToken cancellationToken = default);

    /// <summary>Out of the game and into a new one, for <paramref name="reason"/>.</summary>
    Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default);

    /// <summary>To town by portal for <paramref name="reason"/>, and back.</summary>
    Task RetreatAsync(string reason, CancellationToken cancellationToken = default);

    /// <summary>To town by portal for <paramref name="reason"/>, an errand (<see cref="NeedTownException.Errand"/>): as <see cref="RetreatAsync"/>, unless told apart.</summary>
    Task GoOnErrandAsync(string reason, CancellationToken cancellationToken = default) => RetreatAsync(reason, cancellationToken);

    /// <summary>Back to life after <paramref name="death"/>, in town, and the corpse picked up.</summary>
    Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default);

    /// <summary>The spots the walk marked as blocked forgotten (a door that then opened).</summary>
    void ClearWalkBlocks();

    /// <summary>A screenshot named for <paramref name="reason"/>.</summary>
    void Screenshot(string reason);
}
