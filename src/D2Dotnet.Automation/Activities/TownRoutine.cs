using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Town;

namespace D2Dotnet.Automation.Activities;

// Stage 37 of the architecture's migration (.claude/rules/roles-and-registration.md): the SampleBot's TownChores.Run and SellingVisit as a pipeline. The
// profile's steps run in order, each within its reason (Bot.Because, the reporter's); a step whose task changed something
// runs its follow-ups; the visit ends, whatever happened, with the town's EndVisit (the old finally: the dialog, the
// panels and the cursor). What happens only in town (the full and quick visits; the selling one wherever the character is) and the
// full visit in place of the quick one with their corpse in town are TownChores.Run's first two checks, as they were.
// Stage 64: asynchronous (RunAsync), like the tasks it runs: each task and the visit's end awaited. Stage 69 (step 19): where
// the character is and the visit's end are the IVisitedTown's (the Town.TownVisitEnds), not the ILegacyTown seam's.
// 16 December 2026 (.claude/rules/flow-and-interrupts.md): the visit is a routine (Visit), a mark before each task, so a
// bigger routine can be made of it and stop it cleanly between two tasks; RunAsync runs it to its end, as before.

/// <summary>A town visit: the steps of a <see cref="TownVisitProfile"/> run in order, by the tasks they name.</summary>
public sealed class TownRoutine
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly Dictionary<string, ITownTask> _tasks;
    private readonly IVisitedTown _town;
    private readonly IActivityReporter _reporter;

    /// <summary>A routine that runs <paramref name="tasks"/> (by name; a later one of the same name replaces an earlier one).</summary>
    /// <param name="tasks">The tasks the profiles' steps name.</param>
    /// <param name="town">Where the character is, and the close of a visit.</param>
    /// <param name="reporter">Shows each step's reason while it runs.</param>
    /// <param name="state">What the visits keep between them; a new one when null.</param>
    public TownRoutine(IEnumerable<ITownTask> tasks, IVisitedTown town, IActivityReporter reporter, TownVisitState? state = null)
    {
        ArgumentNullException.ThrowIfNull(tasks);
        ArgumentNullException.ThrowIfNull(town);
        ArgumentNullException.ThrowIfNull(reporter);
        _tasks = new Dictionary<string, ITownTask>(StringComparer.Ordinal);
        foreach (var task in tasks)
            _tasks[task.Name] = task;
        (_town, _reporter, State) = (town, reporter, state ?? new TownVisitState());
    }

    /// <summary>What the visits keep between them (the mercenary's kind, whether they are dead).</summary>
    public TownVisitState State { get; }

    /// <summary>The tasks, by name.</summary>
    public IReadOnlyDictionary<string, ITownTask> Tasks => _tasks;

    /// <summary>
    /// Makes a visit of <paramref name="profile"/> (or of its <see cref="TownVisitProfile.WithCorpseInTown"/> with their
    /// corpse in town); nothing when the profile is <see cref="TownVisitProfile.InTownOnly"/> and the character is not in town.
    /// </summary>
    /// <returns>The visit, with the steps as they went.</returns>
    /// <exception cref="InvalidOperationException">A step names a task the routine does not have.</exception>
    public async Task<TownContext> RunAsync(TownVisitProfile profile, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (profile.InTownOnly && !_town.InTown)
            return new TownContext(profile, State);

        // Back from a hit-and-run fight: the quick visit, unless their corpse lies in town.
        if (profile.WithCorpseInTown is { } instead && _town.CorpseInTown)
            profile = instead;
        var context = new TownContext(profile, State);
        // (A task of the panel's tree, "the town chores", its chores under it: the visit ran with no task of its own, and
        // the tree showed the quest's last task over the shops, 17 December 2026.)
        using (Steps.Task("the town chores"))
            await VisitAsync(context, cancellationToken).ConfigureAwait(false);
        return context;
    }

    /// <summary>
    /// The visit of <paramref name="context"/>'s profile (.claude/rules/flow-and-interrupts.md): a mark before each task that
    /// runs, named by the step's <see cref="TownStep.Doing"/> or else its task; the visit's end (the dialog, the panels, the
    /// cursor) however it ends, broken off at a mark included.
    /// </summary>
    /// <param name="context">The visit, made for the profile it runs.</param>
    /// <param name="cancellationToken">The host's token.</param>
    /// <exception cref="InvalidOperationException">A step names a task the routine does not have.</exception>
    public async Task VisitAsync(TownContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Missing(context.Profile.Steps).FirstOrDefault() is { } missing)
            throw new InvalidOperationException($"The {context.Profile.Name} town visit has a step \"{missing}\", and no town task of that name.");
        try
        {
            await StepsAsync(context.Profile.Steps, context, 0, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await _town.EndVisitAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private IEnumerable<string> Missing(IEnumerable<TownStep> steps) =>
        steps.SelectMany(s => Missing(s.IfChanged).Prepend(s.Task)).Where(t => !_tasks.ContainsKey(t));

    private async Task StepsAsync(IReadOnlyList<TownStep> steps, TownContext context, int depth,
        CancellationToken cancellationToken)
    {
        foreach (var step in steps)
        {
            var task = _tasks[step.Task];
            using (step.Because is { } because ? _reporter.Because(because) : null)
            {
                if (!task.ShouldRun(context, out var reason))
                {
                    context.Record(new TownStepRun(step.Task, TownTaskResult.Skipped, reason, depth));
                    continue;
                }

                // (The panel named the walk before for as long as a step stood at the stash or the cube: told by the runner from
                // this mark, and the step before it given back by the runner when the visit ends.)
                // (A step with no words of its own is a safe point only: its task's name is no player's words.)
                await Steps.MarkAsync(step.Doing ?? "", cancellationToken).ConfigureAwait(false);
                var result = await task.RunAsync(context, cancellationToken).ConfigureAwait(false);
                context.Record(new TownStepRun(step.Task, result, reason, depth));
                if (result == TownTaskResult.Changed)
                {
                    await StepsAsync(step.IfChanged, context, depth + 1, cancellationToken).ConfigureAwait(false);
                }
            }
        }
    }
}
