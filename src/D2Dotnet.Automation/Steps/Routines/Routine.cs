using System.Runtime.CompilerServices;
namespace D2Dotnet.Automation.Steps.Routines;

// docs/architecture/supervisor.md, 7.4: routines as sequences. The user, 16 December 2026: "Perhaps we can have more
// abstractions be based on yield return IEnumerables. Maybe that'll make the full bot more flexible and composable."

/// <summary>A safe point a routine reaches: what she does next, in a player's words ("picking up the Ring").</summary>
/// <param name="Doing">What she does next, for the panel.</param>
public readonly record struct RoutineMark(string Doing)
{
    private readonly IReadOnlyList<string>? _within;

    /// <summary>
    /// The tasks this mark is part of, outermost first (<see cref="Routines.Under"/>): the panel shows them as a tree, each
    /// task above the ones it is made of. Empty at a routine's top.
    /// </summary>
    public IReadOnlyList<string> Within
    {
        get => _within ?? [];
        init => _within = value;
    }
}

/// <summary>
/// A routine: plain async code that yields a <see cref="RoutineMark"/> at each point where it may be stopped. Run by
/// <see cref="RoutineRunner"/>; made of smaller ones with <see cref="Routines"/>.
/// </summary>
/// <param name="cancellationToken">The host's token: stop, nobody needs this any more.</param>
public delegate IAsyncEnumerable<RoutineMark> Routine(CancellationToken cancellationToken);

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
    /// <summary>A routine of one step: <paramref name="act"/>, after the mark that says it.</summary>
    /// <param name="doing">What the step does, for the panel.</param>
    /// <param name="act">The step.</param>
    public static Routine Do(string doing, Func<CancellationToken, Task> act)
    {
        ArgumentNullException.ThrowIfNull(doing);
        ArgumentNullException.ThrowIfNull(act);
        return cancellationToken => One(doing, act, cancellationToken);
    }

    /// <summary><paramref name="first"/>, then <paramref name="next"/>: the marks of both come through.</summary>
    /// <param name="first">What runs first.</param>
    /// <param name="next">What runs after it.</param>
    public static Routine Then(this Routine first, Routine next)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(next);
        return cancellationToken => Both(first, next, cancellationToken);
    }

    /// <summary>A routine for each of <paramref name="items"/>, one after the other.</summary>
    /// <param name="items">What each is for.</param>
    /// <param name="each">The routine for one.</param>
    public static Routine Each<T>(IEnumerable<T> items, Func<T, Routine> each)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(each);
        return cancellationToken => All(items, each, cancellationToken);
    }

    /// <summary><paramref name="routine"/>, stopped at the first mark at which <paramref name="done"/> holds (it is done then).</summary>
    /// <param name="routine">The routine.</param>
    /// <param name="done">Whether what it is for is reached.</param>
    public static Routine Until(this Routine routine, Func<bool> done)
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(done);
        return cancellationToken => UntilDone(routine, done, cancellationToken);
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
        return cancellationToken => Within(task, routine, cancellationToken);
    }

    // (A mark with no words opens the task before its first step and another closes it after its last: the tree does not
    // wait for the next step to show what she is at now.)
    private static async IAsyncEnumerable<RoutineMark> Within(string task, Routine routine,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RoutineMark("") { Within = [task] };
        await foreach (var mark in routine(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark with { Within = [task, .. mark.Within] };
        yield return new RoutineMark("");
    }

    private static async IAsyncEnumerable<RoutineMark> One(string doing, Func<CancellationToken, Task> act,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        yield return new RoutineMark(doing);
        await act(cancellationToken).ConfigureAwait(false);
    }

    private static async IAsyncEnumerable<RoutineMark> Both(Routine first, Routine next,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        await foreach (var mark in first(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        await foreach (var mark in next(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    private static async IAsyncEnumerable<RoutineMark> All<T>(IEnumerable<T> items, Func<T, Routine> each,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var item in items)
        {
            await foreach (var mark in each(item)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    /// <summary>
    /// <paramref name="routine"/>, ended where it throws a <typeparamref name="TException"/> that <paramref name="when"/>
    /// accepts: the exception is put in <paramref name="caught"/> for what follows to answer, and the routine ends there.
    /// </summary>
    /// <remarks>
    /// C# allows no <c>yield</c> in a <c>try</c> with a <c>catch</c>: this is where a routine catches, instead. Name the type
    /// at the call (<c>Catching&lt;NavigationStuckException&gt;(stuck)</c>): the rule against swallowed interrupts counts a
    /// routine's catches by it, as it counts a <c>catch</c>.
    /// </remarks>
    /// <param name="routine">The routine.</param>
    /// <param name="caught">Where the exception goes; left as it was when none is thrown.</param>
    /// <param name="when">Which ones are caught (null: all of that type); the others go on up.</param>
    public static Routine Catching<TException>(this Routine routine, StrongBox<TException?> caught, Func<TException, bool>? when = null)
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(routine);
        ArgumentNullException.ThrowIfNull(caught);
        return cancellationToken => CatchingCore(routine, caught, when, cancellationToken);
    }

    private static async IAsyncEnumerable<RoutineMark> CatchingCore<TException>(Routine routine, StrongBox<TException?> caught, Func<TException, bool>? when,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        where TException : Exception
    {
        var marks = routine(cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (marks.ConfigureAwait(false))
        {
            while (true)
            {
                try
                {
                    if (!await marks.MoveNextAsync().ConfigureAwait(false))
                        yield break;
                }
                catch (TException e) when (when?.Invoke(e) != false)
                {
                    caught.Value = e;
                    yield break;
                }

                yield return marks.Current;
            }
        }
    }

    private static async IAsyncEnumerable<RoutineMark> UntilDone(Routine routine, Func<bool> done,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (done())
            yield break;
        // (The awaited steps inside it (supervisor.md 7.5) see the end too: each of their checkpoints asks it, and the one
        // that finds it done throws back to here. A yielded Until saw only the marks it pulled.)
        var owner = new object();
        var marks = routine(cancellationToken).GetAsyncEnumerator(cancellationToken);
        await using (marks.ConfigureAwait(false))
        {
            while (true)
            {
                bool more;
                try
                {
                    using (StepUntils.Push(done, owner))
                        more = await marks.MoveNextAsync().ConfigureAwait(false);
                }
                catch (StepBrokenOffException e) when (ReferenceEquals(e.Run, owner))
                {
                    yield break;
                }

                if (!more || done())
                    yield break;
                yield return marks.Current;
            }
        }
    }
}

/// <summary>
/// Runs a <see cref="Routine"/>: at each mark tells the panel what she does and within which tasks
/// (<see cref="RoutineMark.Within"/>, each a level of the reporter's reasons while it lasts), and stops pulling when it must
/// break off. Stopping disposes the sequence, so its <c>finally</c> blocks run: a broken-off routine holds nothing.
/// </summary>
/// <param name="reporter">Where the step is told (the panel); null: nowhere.</param>
public sealed class RoutineRunner(Diagnostics.IActivityReporter? reporter = null)
{
    /// <summary>Runs <paramref name="routine"/> to its end, or until <paramref name="breakOff"/> gives a reason at a mark.</summary>
    /// <param name="routine">The routine.</param>
    /// <param name="breakOff">Asked at each mark: why it must stop now, or null to go on.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public async Task<RoutineResult> RunAsync(Routine routine, Func<string?>? breakOff = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(routine);
        var scope = Scope;
        // In the step scope (docs/architecture/supervisor.md 7.5): its run takes the break-off, so a checkpoint of a step
        // awaited inside the routine is asked it too, and at each mark what runs between steps runs.
        var marks = 0;
        var run = await scope.RunAsync(async ct => marks = (await PullAsync(routine, null, scope, ct).ConfigureAwait(false)).Marks,
            breakOff, cancellationToken).ConfigureAwait(false);
        return run.BrokenOff ? run : run with { Marks = marks };
    }

    /// <summary>
    /// The step scope the routines run in (docs/architecture/supervisor.md 7.5): each mark is one of its checkpoints. Left
    /// unset, one of its own with the reporter (the runs of another scope are not asked then).
    /// </summary>
    public StepScope Scope { get => _scope ??= new StepScope(reporter); init => _scope = value; }

    private StepScope? _scope;

    private async Task<RoutineResult> PullAsync(Routine routine, Func<string?>? breakOff, StepScope? scope, CancellationToken cancellationToken)
    {
        var marks = 0;
        // The tasks open now, outermost first, each with its level of the reporter's reasons and the step the panel showed
        // when it opened (put back when it closes: what she was at before it is what she is at again).
        var open = new List<(string Task, IDisposable Level, string Before)>();
        // (And the step shown before the whole run, put back after it, as a routine run from a plain task ends.)
        var before = reporter?.Step;
        try
        {
            await foreach (var mark in routine(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                if (breakOff?.Invoke() is { } why)
                    return new RoutineResult(true, why, marks);
                if (scope is not null)
                    await scope.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
                marks++;
                if (reporter is null)
                    continue;
                Open(reporter, open, mark.Within);
                // (A mark with no words is a safe point inside a step the panel already tells: a stride of a walk.)
                if (!string.IsNullOrEmpty(mark.Doing) && reporter.Step != mark.Doing)
                    reporter.Step = mark.Doing;
            }

            return new RoutineResult(false, null, marks);
        }
        finally
        {
            Close(reporter, open, 0);
            if (reporter is not null && !string.IsNullOrEmpty(before) && reporter.Step != before)
                reporter.Step = before;
        }
    }

    /// <summary>
    /// A leaf, one action in the game, told on the panel as <paramref name="doing"/> (under the task <paramref name="because"/>,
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

    // Leaves open the tasks the mark shares with those open, closes the others (innermost first) and opens the mark's new ones.
    // A task opened shows as the step until a step of it has words ("fighting the Flayer" from the first look).
    private static void Open(Diagnostics.IActivityReporter reporter, List<(string Task, IDisposable Level, string Before)> open, IReadOnlyList<string> within)
    {
        var shared = 0;
        while (shared < open.Count && shared < within.Count && open[shared].Task == within[shared])
            shared++;
        Close(reporter, open, shared);
        for (var i = shared; i < within.Count; i++)
        {
            open.Add((within[i], reporter.Because(within[i]), reporter.Step));
            reporter.Step = within[i];
        }
    }

    private static void Close(Diagnostics.IActivityReporter? reporter, List<(string Task, IDisposable Level, string Before)> open, int from)
    {
        for (var i = open.Count - 1; i >= from; i--)
        {
            open[i].Level.Dispose();
            if (reporter is not null && !string.IsNullOrEmpty(open[i].Before) && reporter.Step != open[i].Before)
                reporter.Step = open[i].Before;
            open.RemoveAt(i);
        }
    }
}
