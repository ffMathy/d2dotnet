using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Activities;

// Stage 37 of the architecture's migration (.claude/rules/roles-and-registration.md): one step of a town visit, which TownRoutine runs in the order of a
// TownVisitProfile. Departures from the plan's shape, and why: RunAsync since stage 64 (synchronous before it, like
// every step round it until the activities turned asynchronous); no Order, because the visit runs some
// steps more than once (the repair before spending and again after it, the upgrades worn after each purchase): the
// profile is the sequence of steps, each naming its task, and a task of one's own goes in by naming it in a profile.

/// <summary>What one run of a town task did.</summary>
public enum TownTaskResult
{
    /// <summary>Not run: its <see cref="ITownTask.ShouldRun"/> said no.</summary>
    Skipped,

    /// <summary>Run; nothing that asks for more (nothing bought, worn or made).</summary>
    Done,

    /// <summary>Run, and something changed that the step's follow-ups see to (an item bought or made: worn, the mercenary geared).</summary>
    Changed,
}

/// <summary>One task of a town visit (identify, repair, sell, stash the gold...). <see cref="TownRoutine"/> runs the profile's steps in order.</summary>
/// <remarks>
/// The defaults are <see cref="TownTasks"/>' list, named by <see cref="D2Dotnet.Automation.Town.TownTaskNames"/>.
/// The list is fixed: a task of your own goes into a <see cref="TownRoutine"/> you make with it and a
/// <see cref="D2Dotnet.Automation.Town.TownVisitProfile"/> that names it, run by a handler of
/// <see cref="D2Dotnet.Automation.Town.VisitTown"/> of your own.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/TownRoles.cs" region="ITownTask"/></example>
public interface ITownTask
{
    /// <summary>The name a <see cref="TownVisitProfile"/>'s steps call it by (see <see cref="TownTaskNames"/>).</summary>
    string Name { get; }

    /// <summary>True when the task is to run now; <paramref name="reason"/> says why it runs or why not, as a player would.</summary>
    bool ShouldRun(TownContext context, out string reason);

    /// <summary>Runs the task.</summary>
    Task<TownTaskResult> RunAsync(TownContext context, CancellationToken cancellationToken = default);
}
