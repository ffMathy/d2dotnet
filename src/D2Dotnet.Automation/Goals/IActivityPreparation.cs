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

    /// <summary>Her level as the memory has it (no safe point), or null when she is not read.</summary>
    int? ReadLevel();

    /// <summary>Her level, read anew (a safe point: the heartbeat's guards run).</summary>
    int Level();

    /// <summary>A try of <paramref name="activity"/> begins (the panel's title, the potions rule, the input hook's tally).</summary>
    void Trying(IActivity activity);

    /// <summary>
    /// What comes before a try, out of town and in it: the first look at the game, the healer, points, skills, rewards and
    /// books, and the town chores (unless <paramref name="choresDone"/>: just run for another activity put first). May
    /// throw an interrupt.
    /// </summary>
    Task PrepareAsync(IActivity activity, bool choresDone, CancellationToken cancellationToken = default);

    /// <summary>Levels in the act's wilderness until her level is <paramref name="level"/>.</summary>
    Task LevelUpAsync(int level, CancellationToken cancellationToken = default);

    /// <summary><paramref name="activity"/> starts (its proof and title).</summary>
    void Starting(IActivity activity);

    /// <summary><paramref name="activity"/> is done after its run (its proof).</summary>
    void Completed(IActivity activity);

    /// <summary>Talks to the givers of the rewards the quest log says are waiting (in town only).</summary>
    Task CollectRewardsAsync(CancellationToken cancellationToken = default);

    /// <summary>Out of the game and into a new one, for <paramref name="reason"/>.</summary>
    Task ExitAndRetryAsync(string reason, CancellationToken cancellationToken = default);

    /// <summary>To town by portal for <paramref name="reason"/>, and back.</summary>
    Task RetreatAsync(string reason, CancellationToken cancellationToken = default);

    /// <summary>Back to life after <paramref name="death"/>, in town, and the corpse picked up.</summary>
    Task RespawnAsync(CharacterDiedException death, CancellationToken cancellationToken = default);

    /// <summary>The spots the walk marked as blocked forgotten (a door that then opened).</summary>
    void ClearWalkBlocks();

    /// <summary>A screenshot named for <paramref name="reason"/>.</summary>
    void Screenshot(string reason);
}

/// <summary>An <see cref="IActivityPreparation"/> whose preparation and levelling are routines (.claude/rules/flow-and-interrupts.md).</summary>
/// <remarks>
/// <see cref="IActivityPreparation"/> shipped, so the routines are this interface's (the <see cref="ActivityPreparation"/> is
/// one). The goal runs them through <see cref="Preparations"/>, so the way to town, the town visit and the levelling's
/// trips show on the panel under the try they prepare.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IActivityPreparationSteps"/></example>
public interface IActivityPreparationSteps : IActivityPreparation
{
    /// <summary><see cref="IActivityPreparation.PrepareAsync"/> as a routine.</summary>
    /// <param name="activity">The activity about to be tried.</param>
    /// <param name="choresDone">Whether the town chores were done for it already.</param>
    Routine Prepare(IActivity activity, bool choresDone);

    /// <summary><see cref="IActivityPreparation.LevelUpAsync"/> as a routine.</summary>
    /// <param name="level">The level wanted.</param>
    Routine LevelUp(int level);
}

/// <summary>The preparations as routines, of any <see cref="IActivityPreparation"/>.</summary>
public static class Preparations
{
    /// <summary>What comes before a try of <paramref name="activity"/>: the routine, or one step that awaits the task.</summary>
    /// <param name="preparation">Who prepares.</param>
    /// <param name="activity">The activity about to be tried.</param>
    /// <param name="choresDone">Whether the town chores were done for it already.</param>
    public static Routine Prepare(IActivityPreparation preparation, IActivity activity, bool choresDone)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        return preparation is IActivityPreparationSteps steps
            ? steps.Prepare(activity, choresDone)
            : Routines.Do("", cancellationToken => preparation.PrepareAsync(activity, choresDone, cancellationToken));
    }

    /// <summary>The levelling to <paramref name="level"/>: the routine, or one step that awaits the task.</summary>
    /// <param name="preparation">Who levels.</param>
    /// <param name="level">The level wanted.</param>
    public static Routine LevelUp(IActivityPreparation preparation, int level)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        return preparation is IActivityPreparationSteps steps
            ? steps.LevelUp(level)
            : Routines.Do($"levelling to {level}", cancellationToken => preparation.LevelUpAsync(level, cancellationToken));
    }
}
