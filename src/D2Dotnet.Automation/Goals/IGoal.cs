using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Farming;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of the architecture's migration (.claude/rules/roles-and-registration.md): a goal lists its activities in priority order, a selector picks the next
// one with a reason. PriorityActivitySelector is the SampleBot's QuestRunner.Next (Quests.cs), moved verbatim: the first
// candidate not done, asked twice over (see Next). Levelling first is not the selector's: the runner
// asks for the level after the town chores (as QuestRunner.Run did); gold farming is the first of the list.
// Stage 52: the twice over is gone. With an IFundsRequests, the selector asks once, and when a request is open after that
// ask (a check made it), the activity that answers it (IFundsActivity, the gold farming) comes first if it is due: what
// the second ask found, since the gold farming is the first of the list. Without one it asks twice over as before.

/// <summary>A desired end state that lists the activities that lead to it, in priority order.</summary>
/// <remarks>
/// The defaults are made by <see cref="Goals"/>; registered when nothing else is: every quest of the difficulty,
/// with the <see cref="PlacedActivity"/>s in their places, then the next one (<see cref="Goals.CompleteEachDifficulty"/>).
/// Register one of your own before <c>AddD2Automation</c> and the <see cref="QuestRunner"/> runs it, or run one with
/// <see cref="GameAgent"/>'s <c>RunGoalAsync</c>. The run ends when none of <see cref="Candidates"/> is due;
/// <see cref="IsAchieved"/> is asked after it, and ends nothing: a goal with more candidates than it needs gives none once
/// it is achieved.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IGoal"/></example>
public interface IGoal
{
    /// <summary>What the character is after, as a player says it ("every quest up to Hell").</summary>
    string Name { get; }

    /// <summary>True when it is reached: asked when its run has ended.</summary>
    bool IsAchieved(ActivityContext context);

    /// <summary>The activities that lead to it, first the one to do first; none once nothing more is to be done for it.</summary>
    IEnumerable<IActivity> Candidates(ActivityContext context);
}

/// <summary>The activity picked to run next, and why, in plain words (for the panel and the log).</summary>
/// <param name="Activity">The activity.</param>
/// <param name="Reason">Why it is the one, as a player would say it.</param>
public sealed record ActivityChoice(IActivity Activity, string Reason);

/// <summary>Picks the next activity, with a reason.</summary>
/// <remarks>
/// Default <see cref="PriorityActivitySelector"/>: an <see cref="D2Dotnet.Automation.Farming.IFundsActivity"/>
/// while gold is asked for, else the first candidate that is not done and is ready,
/// else the first that was put off (<see cref="ReadinessKind.PutOff"/>). Register one of your own before
/// <c>AddD2Automation</c>, and every consumer takes it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/GoalRoles.cs" region="IActivitySelector"/></example>
public interface IActivitySelector
{
    /// <summary>The activity to run next among <paramref name="candidates"/> (in priority order), or null when none is left.</summary>
    ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context);
}

/// <summary>
/// The default selector: the first candidate that is not done and is ready, in the goal's order (the SampleBot's
/// QuestRunner.Next); with none left, the first that was put off.
/// </summary>
public sealed class PriorityActivitySelector : IActivitySelector
{
    private readonly IFundsRequests? _funds;

    /// <summary>A selector; with <paramref name="funds"/>, an open request for gold puts the gold farming first.</summary>
    public PriorityActivitySelector(IFundsRequests? funds = null) => _funds = funds;

    /// <summary>Which activities come only after all the others, though they are ready (null: none).</summary>
    // (Hell's Forge, a side quest a trapper of level 76 was driven out of for five and a half hours, while Diablo and Act 5 waited behind it; run4466-4491, 30 December 2026.)
    public Func<IActivity, bool>? Last { get; init; }

    /// <inheritdoc />
    public ActivityChoice? Next(IReadOnlyList<IActivity> candidates, ActivityContext context)
    {
        ArgumentNullException.ThrowIfNull(candidates);
        _checks.Clear();
        _putOff = null;
        if (_funds is null)
        {
            // Twice over: a later quest's check can ask for an earlier one (the Leaf staff asks for gold farming, listed
            // first); the first pass makes the request, the second sees it (once, a restart went to Izual with 38,000
            // gold, not to 50,000).
            _ = candidates.FirstOrDefault(a => Due(a, context));
            return Choice(candidates.FirstOrDefault(a => Due(a, context))) ?? PutOffUntilNow();
        }

        var first = candidates.FirstOrDefault(a => Due(a, context));
        // A request made by a check on the way (the Izual case): the gold farming first, as the second pass found it.
        if (first is not IFundsActivity && _funds.Open is not null
            && candidates.OfType<IFundsActivity>().FirstOrDefault(a => Due(a, context)) is { } farming)
            return Choice(farming);
        return Choice(first) ?? PutOffUntilNow();
    }

    private ActivityChoice? PutOffUntilNow() =>
        _putOff is { } last ? new ActivityChoice(last.Activity, $"everything else is done; put off until now: {last.Activity.Title} ({last.Reason})") : null;

    // The first of the last choice that can run but was put off behind the others.
    private (IActivity Activity, string Reason)? _putOff;

    private static ActivityChoice? Choice(IActivity? next) =>
        next is not null ? new ActivityChoice(next, $"the next quest not done: {next.Title}") : null;

    // Not done, and ready (a candidate that is not ready yet or blocked is passed over, never taken as done). Each check's
    // time kept for the last choice (Checks), to find what makes a choice slow.
    private bool Due(IActivity activity, ActivityContext context)
    {
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        var readiness = activity.IsDone(context) ? (Readiness?)null : activity.Readiness(context);
        if (readiness is { IsReady: true } && Last?.Invoke(activity) == true)
            readiness = Activities.Readiness.PutOff("asked for after all the others");
        if (readiness is { Kind: ReadinessKind.PutOff } later)
            _putOff ??= (activity, later.Reason);
        var due = readiness is { IsReady: true };
        _checks.Add((activity.Title, (long)System.Diagnostics.Stopwatch.GetElapsedTime(started).TotalMilliseconds));
        return due;
    }

    private readonly List<(string Title, long Milliseconds)> _checks = [];

    /// <summary>The candidates' checks of the last choice, each with the milliseconds it took, in the order asked.</summary>
    public IReadOnlyList<(string Title, long Milliseconds)> Checks => [.. _checks];
}
