using D2Dotnet.Automation.Activities;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of docs/architecture.md, section 5.6: a goal lists its activities in priority order, a selector picks the next
// one with a reason. PriorityActivitySelector is the SampleBot's QuestRunner.Next (Quests.cs), moved verbatim: the first
// candidate not done, asked twice over (see Next). Levelling and gold farming first are not the selector's yet: the
// runner still asks for the level after the town chores (as QuestRunner.Run did), and gold farming is the first quest
// of the list; IRequiredLevelPolicy and IFundsRequests take them over at stage 52.

/// <summary>A desired end state that lists the activities that lead to it, in priority order.</summary>
public interface IGoal
{
    /// <summary>What she is after, as a player says it ("every quest up to Hell").</summary>
    string Name { get; }

    /// <summary>True when there is nothing left to do for it.</summary>
    bool IsAchieved(ActivityContext context);

    /// <summary>The activities that lead to it, first the one to do first.</summary>
    IEnumerable<IActivity> Candidates(ActivityContext context);
}

/// <summary>The activity picked to run next, and why, in plain words (for the panel and the log).</summary>
/// <param name="Activity">The activity.</param>
/// <param name="Reason">Why it is the one, as a player would say it.</param>
public sealed record ActivityChoice(IActivity Activity, string Reason);

/// <summary>Picks the next activity, with a reason.</summary>
public interface IActivitySelector
{
    /// <summary>The activity to run next among <paramref name="candidates"/> (in priority order), or null when none is left.</summary>
    ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context);
}

/// <summary>
/// The default selector: the first candidate that is not done and is ready, in the goal's order (the SampleBot's
/// QuestRunner.Next).
/// </summary>
public sealed class PriorityActivitySelector : IActivitySelector
{
    /// <inheritdoc />
    public ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        // Twice over: a later quest's check can ask for an earlier one (the Leaf staff asks for gold farming, listed first);
        // the first pass makes the request, the second sees it (once, a restart went to Izual with 38,000 gold, not to 50,000).
        _ = candidates.FirstOrDefault(a => Due(a, context));
        return candidates.FirstOrDefault(a => Due(a, context)) is { } next
            ? new ActivityChoice(next, $"the next quest not done: {next.Title}")
            : null;
    }

    // Not done, and ready (a candidate that is not ready yet or blocked is passed over, never taken as done).
    private static bool Due(IActivity activity, ActivityContext context) =>
        !activity.IsDone(context) && activity.Readiness(context).IsReady;
}
