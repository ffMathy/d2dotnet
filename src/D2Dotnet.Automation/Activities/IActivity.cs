using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.Activities;

// Stage 51 of the architecture's migration (.claude/rules/roles-and-registration.md): the unit of work the goal runner chooses. Departures from the plan's
// shape, and why: RunAsync (asynchronous since stage 64, like every step round it: the walks, the fights, the town
// tasks) returns no outcome (the runner asks IsDone after it, as QuestRunner.Run asked the quest, so a check that throws does
// so where it did); a LogName beside the Title (the log's lines name a quest by its id: "Trying Act1DenOfEvil again.").
// The context carries the reporter only: the difficulty, the act and the catalogue are given to the activities and goals
// that read them (QuestServices, stages 52 to 59).

/// <summary>Whether an activity can run now.</summary>
public enum ReadinessKind
{
    /// <summary>It can run.</summary>
    Ready,

    /// <summary>Not yet (a level to reach, gold to find): another one runs first.</summary>
    NotYet,

    /// <summary>It cannot run in this game (a way that is shut): it is passed over, never counted as done.</summary>
    Blocked,

    /// <summary>It can run, but badly as the character is now (monsters they cannot hurt): everything else comes first, and it runs once nothing else is left.</summary>
    PutOff,
}

/// <summary>Whether an activity can run now, and why not, in plain words.</summary>
/// <param name="Kind">Ready, not yet, blocked, or put off.</param>
/// <param name="Reason">Why not, as a player would say it (empty when ready).</param>
public readonly record struct Readiness(ReadinessKind Kind, string Reason)
{
    /// <summary>It can run.</summary>
    public static Readiness Ready { get; } = new(ReadinessKind.Ready, "");

    /// <summary>Not yet, for <paramref name="reason"/>.</summary>
    public static Readiness NotYet(string reason) => new(ReadinessKind.NotYet, reason);

    /// <summary>Blocked in this game, for <paramref name="reason"/>.</summary>
    public static Readiness Blocked(string reason) => new(ReadinessKind.Blocked, reason);

    /// <summary>Put off behind everything else, for <paramref name="reason"/>.</summary>
    public static Readiness PutOff(string reason) => new(ReadinessKind.PutOff, reason);

    /// <summary>True when it can run and nothing speaks against it.</summary>
    public bool IsReady => Kind == ReadinessKind.Ready;
}

/// <summary>What every activity of a run shares: the reporter the reasons go to.</summary>
public sealed class ActivityContext
{
    /// <summary>A context whose reasons go to <paramref name="reporter"/>.</summary>
    public ActivityContext(IActivityReporter reporter)
    {
        ArgumentNullException.ThrowIfNull(reporter);
        Reporter = reporter;
    }

    /// <summary>What the character is doing and why, for the panel and the log.</summary>
    public IActivityReporter Reporter { get; }
}

/// <summary>A unit of work the goal runner can choose: a quest, a town routine, levelling, a farm run.</summary>
/// <remarks>
/// The defaults are the quests and errands of the <see cref="D2Dotnet.Automation.Quests.QuestCatalog"/>, the
/// <see cref="LevellingActivity"/>, and the farming runs (<see cref="D2Dotnet.Automation.Farming.BossRun"/>,
/// <see cref="D2Dotnet.Automation.Farming.GoldFarmRun"/>) a bot registers itself. One of your own joins the goal as
/// a <see cref="D2Dotnet.Automation.Goals.PlacedActivity"/>, or is run alone by <see cref="GameAgent"/>'s
/// <c>RunAsync</c>.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IActivity"/></example>
public interface IActivity
{
    /// <summary>What it is, as a player says it ("Sisters' Burial Grounds"), for the panel and the log.</summary>
    string Title { get; }

    /// <summary>Its name in the log's lines (a quest's id: "Act1DenOfEvil").</summary>
    string LogName { get; }

    /// <summary>True when nothing is left to do: the quest is done, or its goal is (only the reward is left).</summary>
    bool IsDone(ActivityContext context);

    /// <summary>Whether it can run now.</summary>
    Readiness Readiness(ActivityContext context);

    /// <summary>The character level wanted before it is tried; below it, the character levels first.</summary>
    int MinimumLevel(ActivityContext context);

    /// <summary>Who gives the reward once its goal is met (talked to while the quest log says it is pending).</summary>
    IReadOnlyList<MonsterId> RewardGivers { get; }

    /// <summary>Runs it. May throw an <see cref="World.AutomationInterruptedException"/>, which the goal runner handles.</summary>
    Task RunAsync(ActivityContext context, CancellationToken cancellationToken = default);
}
