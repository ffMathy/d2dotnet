using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Migration;

// A migration seam (docs/architecture.md, section 12.1): the goal runner (Goals.GoalRunner) and its interrupt handlers
// moved at stage 51 out of the SampleBot's QuestRunner.Run, before what the loop does round each try: the first
// look at the game (calibration, the start out of town, the quest log and timings logged), the town chores before a
// quest (TownRoutine and the rewards and books, stages 52 to 58), the levelling (stage 52 moved it to Activities.LevellingActivity; it is still called here, after the town chores), the proofs and the overlay
// (ProofTrail, stage 60), and the ways out (Bot.ExitAndRetry, Retreat, Respawn). The SampleBot's QuestRunner implements
// it; it goes when the last of these moves.

/// <summary>What the goal runner still borrows from the SampleBot.</summary>
public interface ILegacyGoalRunner
{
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
