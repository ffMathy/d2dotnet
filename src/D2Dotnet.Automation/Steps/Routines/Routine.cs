using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;

namespace D2Dotnet.Automation.Steps.Routines;

// .claude/rules/flow-and-interrupts.md and 7.5: routines began as sequences (the user, 16 December 2026: "Perhaps we can
// have more abstractions be based on yield return IEnumerables"); they are awaited code now, each safe point a checkpoint
// of the step scope they run in (the user, 18 December 2026: "Go with the full redesign").

/// <summary>
/// A routine: plain async code that marks each point where it may be stopped with <see cref="StepScope.MarkAsync"/>. Run by
/// <see cref="RoutineRunner"/> or pulled into the run it is in with <see cref="StepScope.PullAsync"/>; made of smaller ones
/// with <see cref="Routines"/>.
/// </summary>
/// <param name="cancellationToken">The host's token: stop, nobody needs this any more.</param>
public delegate Task Routine(CancellationToken cancellationToken);

/// <summary>How a routine ended.</summary>
/// <param name="BrokenOff">True when it was stopped at a mark before its end.</param>
/// <param name="Why">Why it was broken off, in a player's words; null when it ran to its end.</param>
/// <param name="Marks">The marks it reached.</param>
public sealed record RoutineResult(bool BrokenOff, string? Why, int Marks)
{
    /// <summary>True when it ran to its end.</summary>
    public bool Done => !BrokenOff;
}

/// <summary>Routines made of smaller ones.</summary>
public static class Routines
{
    // The run's scope, whichever it is: a scope marks in the run it is inside (StepScope's frame), so one of no reporter
    // serves every routine made here.
    private static readonly StepScope Steps = new();

    /// <summary>A routine of one step: <paramref name="act"/>, after the mark that says it.</summary>
    /// <param name="doing">What the step does, for the panel.</param>
    /// <param name="act">The step.</param>
    public static Routine Do(string doing, Func<CancellationToken, Task> act)
    {
        ArgumentNullException.ThrowIfNull(doing);
        ArgumentNullException.ThrowIfNull(act);
        return async cancellationToken =>
        {
            await Steps.MarkAsync(doing, cancellationToken).ConfigureAwait(false);
            await act(cancellationToken).ConfigureAwait(false);
        };
    }

    /// <summary><paramref name="first"/>, then <paramref name="next"/>.</summary>
    /// <param name="first">What runs first.</param>
    /// <param name="next">What runs after it.</param>
    public static Routine Then(this Routine first, Routine next)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(next);
        return async cancellationToken =>
        {
            await first(cancellationToken).ConfigureAwait(false);
            await next(cancellationToken).ConfigureAwait(false);
        };
    }

    /// <summary>A routine for each of <paramref name="items"/>, one after the other.</summary>
    /// <param name="items">What each is for.</param>
    /// <param name="each">The routine for one.</param>
    public static Routine Each<T>(IEnumerable<T> items, Func<T, Routine> each)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(each);
        return async cancellationToken =>
        {
            foreach (var item in items)
                await each(item)(cancellationToken).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// <paramref name="routine"/>, stopped at the first checkpoint inside it at which <paramref name="done"/> holds (it is
    /// done then); not begun when it holds already.
    /// </summary>
    /// <param name="routine">The routine.</param>
    /// <param name="done">Whether what it is for is reached.</param>
    public static Routine Until(this Routine routine, Func<bool> done)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(done);
        return async cancellationToken =>
        {
            if (done())
                return;
            // (Each checkpoint inside it asks the end, and the one that finds it done throws back to here.)
            var owner = new object();
            try
            {
                using (StepUntils.Push(done, owner))
                    await routine(cancellationToken).ConfigureAwait(false);
            }
            catch (StepBrokenOffException e) when (ReferenceEquals(e.Run, owner))
            {
            }
        };
    }

    /// <summary>
    /// <paramref name="routine"/> as one task of the tree, <paramref name="task"/>: the panel shows it above the steps it is
    /// made of from its start to its end (the user, 17 December 2026: "a dynamic tree of tasks instead of the current why").
    /// </summary>
    /// <param name="task">The task, in a player's words ("levelling in the Halls of Pain").</param>
    /// <param name="routine">What it is made of.</param>
    public static Routine Under(string task, Routine routine)
    {
        ArgumentNullException.ThrowIfNull(task);
        ArgumentNullException.ThrowIfNull(routine);
        return async cancellationToken =>
        {
            using (Steps.Task(task))
                await routine(cancellationToken).ConfigureAwait(false);
        };
    }

    /// <summary>
    /// <paramref name="routine"/>, ended where it throws a <typeparamref name="TException"/> that <paramref name="when"/>
    /// accepts: the exception is put in <paramref name="caught"/> for what follows to answer, and the routine ends there.
    /// </summary>
    /// <remarks>
    /// Name the type at the call (<c>Catching&lt;NavigationStuckException&gt;(stuck)</c>): the rule against swallowed
    /// interrupts counts a catch of one only where an interrupt handler catches it.
    /// </remarks>
    /// <param name="routine">The routine.</param>
    /// <param name="caught">Where the exception goes; left as it was when none is thrown.</param>
    /// <param name="when">Which of them to take; null: all.</param>
    public static Routine Catching<TException>(this Routine routine, StrongBox<TException?> caught, Func<TException, bool>? when = null)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(caught);
        return async cancellationToken =>
        {
            try
            {
                await routine(cancellationToken).ConfigureAwait(false);
            }
            catch (TException e) when (when?.Invoke(e) != false)
            {
                caught.Value = e;
            }
        };
    }
}

/// <summary>
/// Runs a <see cref="Routine"/> in a run of its <see cref="Scope"/>: each of its checkpoints tells the panel what she does,
/// runs what waits between steps and asks whether the run must break off; a broken-off routine's <c>finally</c> blocks run,
/// so it holds nothing.
/// </summary>
/// <param name="reporter">Where the step is told (the panel); null: nowhere.</param>
public sealed class RoutineRunner(IActivityReporter? reporter = null)
{
    /// <summary>Runs <paramref name="routine"/> to its end, or until <paramref name="breakOff"/> gives a reason at a mark.</summary>
    /// <param name="routine">The routine.</param>
    /// <param name="breakOff">Asked at each mark: why it must stop now, or null to go on.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public Task<RoutineResult> RunAsync(Routine routine, Func<string?>? breakOff = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(routine);
        return Scope.RunAsync(ct => routine(ct), breakOff, cancellationToken);
    }

    /// <summary>
    /// The step scope the routines run in (.claude/rules/flow-and-interrupts.md): each mark is one of its checkpoints. Left
    /// unset, one of its own with the reporter (inside another scope's run, it marks in that run).
    /// </summary>
    public StepScope Scope { get => _scope ??= new StepScope(reporter); init => _scope = value; }

    private StepScope? _scope;

    /// <summary>
    /// One action as a routine of one step, <paramref name="doing"/> told on the panel (under <paramref name="because"/>
    /// when given) while it runs, the step before it put back after: <see cref="Routines.Do"/> on this runner.
    /// </summary>
    /// <param name="doing">What she does, in a player's words.</param>
    /// <param name="act">The action.</param>
    /// <param name="because">Why, as a task of the panel's tree; null: none of its own.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public Task<RoutineResult> StepAsync(string doing, Func<CancellationToken, Task> act, string? because = null, CancellationToken cancellationToken = default)
    {
        var step = Routines.Do(doing, act);
        return RunAsync(because is null ? step : Routines.Under(because, step), cancellationToken: cancellationToken);
    }
}
