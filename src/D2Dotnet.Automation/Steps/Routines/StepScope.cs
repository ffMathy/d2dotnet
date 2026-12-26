using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Routines;

// .claude/rules/flow-and-interrupts.md: steps with awaited checkpoints. The user, 18 December 2026, of the yielded
// routines: "seems awkward ... meant to make it easier to handle cross cutting concerns such as potions in between steps,
// and also meant to make it easier for a step to randomly suggest sub steps". A step is plain async code that awaits
// MarkAsync where it may be stopped. (Stage 6 of the commands, 18 December 2026: the routines, their runner and
// combinators, the between-steps pipeline and the steps offered are gone; the actions are commands, the checkpoint stays.)

/// <summary>What kind of thing a step does.</summary>
public enum StepKind
{
    /// <summary>Not said.</summary>
    Other,

    /// <summary>A walk.</summary>
    Walk,

    /// <summary>A teleport or another blink.</summary>
    Blink,

    /// <summary>A cast or an attack.</summary>
    Attack,

    /// <summary>A click on a unit: a door, a chest, a portal, a waypoint.</summary>
    Use,

    /// <summary>A talk with an NPC, a shop, a menu.</summary>
    Talk,

    /// <summary>An item picked up, dropped or moved.</summary>
    Item,

    /// <summary>A wait for the game.</summary>
    Wait,
}

/// <summary>
/// A safe point a step reaches: what the character does next, in a player's words, and as facts (what kind of step, at whom, where).
/// </summary>
/// <param name="Doing">What the character does next, for the panel ("picking up the Ring"); empty for a safe point inside a step the panel already tells.</param>
public readonly record struct Checkpoint(string Doing)
{
    /// <summary>What kind of step comes next.</summary>
    public StepKind Kind { get; init; }

    /// <summary>The unit it is aimed at, if any.</summary>
    public UnitId? Target { get; init; }

    /// <summary>Where it leads or is aimed, if anywhere.</summary>
    public Point? At { get; init; }

    /// <summary>A mark of <paramref name="doing"/>.</summary>
    public static implicit operator Checkpoint(string doing) => new(doing);
}

/// <summary>
/// Thrown at a checkpoint when the run it belongs to must break off: caught by that run (<see cref="StepScope.RunAsync"/>),
/// the <c>finally</c> blocks on the way out run. One of the interrupts' family so no broad catch on the way swallows it;
/// it never leaves its run.
/// </summary>
public sealed class StepBrokenOffException : AutomationInterruptedException
{
    internal StepBrokenOffException(string why, object run)
        : base(why) => Run = run;

    internal object Run { get; }
}

/// <summary>How a run ended.</summary>
/// <param name="BrokenOff">True when it was stopped at a checkpoint before its end.</param>
/// <param name="Why">Why it was broken off, in a player's words; null when it ran to its end.</param>
/// <param name="Marks">The checkpoints it reached.</param>
public sealed record RunResult(bool BrokenOff, string? Why, int Marks)
{
    /// <summary>True when it ran to its end.</summary>
    public bool Done => !BrokenOff;
}

/// <summary>A run's end, and what its body gave back.</summary>
/// <typeparam name="T">What the body gives.</typeparam>
/// <param name="Result">How it ended.</param>
/// <param name="Value">What it gave; default when it was broken off.</param>
public sealed record StepRun<T>(RunResult Result, T? Value);

/// <summary>
/// The checkpoints of the steps that run in it: each tells the panel and asks every run it is inside whether it must break
/// off. Plain async code: results are returned, exceptions caught, as
/// anywhere.
/// </summary>
/// <remarks>
/// Where the steps are is carried with the flow of the code (an <see cref="AsyncLocal{T}"/>): a method awaited inside a run
/// marks in that run without being handed anything, so an interface that shipped gains checkpoints without a new parameter.
/// Any scope inside a run is that run's: its panel and its break-offs (the outermost run's scope, the one of dependency
/// injection in the bot), so a class with a scope of its own still marks where it runs. A checkpoint
/// outside any run only tells this scope's panel.
/// </remarks>
/// <param name="reporter">Where the step is told (the panel); null: nowhere.</param>
public sealed class StepScope(IActivityReporter? reporter = null)
{
    // (The flow's own, as a [ThreadStatic] is one call's: set around a run and put back after it.)
    private static readonly AsyncLocal<Frame?> Current = new();

    /// <summary>Where the step is told; null: nowhere.</summary>
    public IActivityReporter? Reporter => Current.Value is { } f ? f.Owner._reporter : _reporter;

    private readonly IActivityReporter? _reporter = reporter;


    /// <summary>True inside a run.</summary>
    public bool InRun => Current.Value is not null;

    /// <summary>The tasks open in the run, outermost first (those of the runs it is inside first).</summary>
    public IReadOnlyList<string> Tasks => Current.Value is { } f ? f.AllTasks() : [];

    /// <summary>Runs <paramref name="body"/> to its end, or until <paramref name="breakOff"/> gives a reason at a checkpoint.</summary>
    /// <param name="body">The steps.</param>
    /// <param name="breakOff">Asked at each checkpoint, also in steps nested in other runs inside this one: why it must stop now, or null.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public async Task<RunResult> RunAsync(Func<CancellationToken, Task> body, Func<string?>? breakOff = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        var run = await RunForAsync<bool>(async ct => { await body(ct).ConfigureAwait(false); return true; }, breakOff, cancellationToken).ConfigureAwait(false);
        return run.Result;
    }

    /// <summary>Runs <paramref name="body"/> as <see cref="RunAsync"/>, and gives back what it returns.</summary>
    /// <typeparam name="T">What the body gives.</typeparam>
    /// <param name="body">The steps.</param>
    /// <param name="breakOff">Why it must stop now, or null.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public Task<StepRun<T>> RunForAsync<T>(Func<CancellationToken, Task<T>> body, Func<string?>? breakOff = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return RunCoreAsync(body, breakOff, cancellationToken);
    }

    /// <summary>
    /// Runs <paramref name="body"/> as one piece: the runs it is inside are not asked at its checkpoints whether to break off, but at the first one
    /// after it. For what must not end half way: a trip to town for a find that lies where the character left, and back.
    /// </summary>
    /// <typeparam name="T">What the body gives.</typeparam>
    /// <param name="body">The steps.</param>
    /// <param name="cancellationToken">The host's token.</param>
    // (A walk of a gold hunt ends once the gold is there: the sale in town that made room for a Lance with five sockets, the base of the mercenary's
    // Obedience, brought that gold, the trip ended at Charsi's, and the Lance stayed in the Jail; run4188 22:08:55-22:09:27, 26 December 2026.)
    public async Task<T> WholeAsync<T>(Func<CancellationToken, Task<T>> body, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        return (await RunCoreAsync(body, null, cancellationToken, whole: true).ConfigureAwait(false)).Value!;
    }

    private async Task<StepRun<T>> RunCoreAsync<T>(Func<CancellationToken, Task<T>> body, Func<string?>? breakOff, CancellationToken cancellationToken, bool whole = false)
    {
        var parent = Current.Value;
        if (parent is not null && !ReferenceEquals(parent.Owner, this))
            return await parent.Owner.RunCoreAsync(body, breakOff, cancellationToken, whole).ConfigureAwait(false);
        var frame = new Frame(parent, breakOff, this, whole);
        // (The step shown before the run, put back after it.)
        var before = _reporter?.Step;
        Current.Value = frame;
        try
        {
            var value = await body(cancellationToken).ConfigureAwait(false);
            return new StepRun<T>(new RunResult(false, null, frame.Marks), value);
        }
        catch (StepBrokenOffException e) when (ReferenceEquals(e.Run, frame))
        {
            return new StepRun<T>(new RunResult(true, e.Message, frame.Marks), default);
        }
        finally
        {
            frame.CloseAll(_reporter);
            Current.Value = parent;
            if (_reporter is not null && !string.IsNullOrEmpty(before) && _reporter.Step != before)
                _reporter.Step = before;
        }
    }

    /// <summary>
    /// One action as a run of one step: <paramref name="doing"/> told on the panel (under <paramref name="because"/> when
    /// given) while it runs, the step before it put back after.
    /// </summary>
    /// <param name="doing">What the character does, in a player's words.</param>
    /// <param name="act">The action.</param>
    /// <param name="because">Why, as a task of the panel's tree; null: none of its own.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public Task<RunResult> StepAsync(string doing, Func<CancellationToken, Task> act, string? because = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(act);
        return RunAsync(async ct =>
        {
            using (because is null ? null : Task(because))
            {
                await MarkAsync(doing, ct).ConfigureAwait(false);
                await act(ct).ConfigureAwait(false);
            }
        }, cancellationToken: cancellationToken);
    }

    /// <summary>A checkpoint: what the character does next, told on the panel, where the run may break off.</summary>
    /// <param name="next">What the character does next.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public async ValueTask MarkAsync(Checkpoint next, CancellationToken cancellationToken = default)
    {
        // (No throw on a cancelled token here: the waits observe it, measured, as the yielded marks left it to them.)
        if (Current.Value is { } owned && !ReferenceEquals(owned.Owner, this))
        {
            await owned.Owner.MarkAsync(next, cancellationToken).ConfigureAwait(false);
            return;
        }

        if (Current.Value is not { } frame)
        {
            Tell(next.Doing);
            return;
        }

        // Every run it is inside is asked, the outermost first: the one that must stop takes the steps under it with it.
        foreach (var run in frame.Asked())
        {
            if (run.BreakOff?.Invoke() is { } why)
                throw new StepBrokenOffException(why, run);
        }

        frame.Marks++;
        Tell(next.Doing);
    }

    /// <summary>
    /// Opens the task <paramref name="task"/> of the panel's tree until the handle is disposed: the steps marked meanwhile
    /// show under it.
    /// </summary>
    /// <param name="task">The task, in a player's words ("fighting Mephisto").</param>
    public IDisposable Task(string task)
    {
        ArgumentNullException.ThrowIfNull(task);
        var frame = Current.Value;
        if (frame is not null && !ReferenceEquals(frame.Owner, this))
            return frame.Owner.Task(task);
        var level = _reporter?.Because(task);
        var before = _reporter?.Step;
        if (_reporter is not null && !string.IsNullOrEmpty(task))
            _reporter.Step = task;
        var open = new OpenTask(task, level, before, frame?.Tasks.Count ?? 0);
        frame?.Tasks.Add(open);
        return new Closing(() =>
        {
            frame?.Close(open, _reporter);
            if (frame is null)
                OpenTask.Close(open, _reporter);
        });
    }

    private void Tell(string doing)
    {
        if (_reporter is not null && !string.IsNullOrEmpty(doing) && _reporter.Step != doing)
            _reporter.Step = doing;
    }

    private sealed record OpenTask(string Task, IDisposable? Level, string? Before, int Depth)
    {
        public static void Close(OpenTask open, IActivityReporter? reporter)
        {
            open.Level?.Dispose();
            if (reporter is not null && !string.IsNullOrEmpty(open.Before) && reporter.Step != open.Before)
                reporter.Step = open.Before;
        }
    }

    private sealed class Closing(Action close) : IDisposable
    {
        private Action? _close = close;

        public void Dispose()
        {
            _close?.Invoke();
            _close = null;
        }
    }

    // One run: its break-off and its open tasks; a run inside another keeps its parent.
    private sealed class Frame(Frame? parent, Func<string?>? breakOff, StepScope owner, bool whole)
    {
        // The scope whose panel the run's checkpoints use (the outermost run's).
        public StepScope Owner { get; } = owner;

        public Frame? Parent { get; } = parent;

        public Func<string?>? BreakOff { get; } = breakOff;

        public List<OpenTask> Tasks { get; } = [];

        public int Marks { get; set; }

        // Outermost first.
        public IEnumerable<Frame> Chain() => Parent is null ? [this] : Parent.Chain().Append(this);

        // Those asked at a checkpoint: out to the innermost piece that is run whole.
        public IEnumerable<Frame> Asked() => Parent is null || whole ? [this] : Parent.Asked().Append(this);

        public IReadOnlyList<string> AllTasks() => Chain().SelectMany(f => f.Tasks.Select(t => t.Task)).ToList();

        // Closes the task and the ones opened inside it after it (innermost first).
        public void Close(OpenTask open, IActivityReporter? reporter)
        {
            var at = Tasks.IndexOf(open);
            if (at < 0)
                return;
            for (var i = Tasks.Count - 1; i >= at; i--)
            {
                OpenTask.Close(Tasks[i], reporter);
                Tasks.RemoveAt(i);
            }
        }

        public void CloseAll(IActivityReporter? reporter)
        {
            if (Tasks.Count > 0)
                Close(Tasks[0], reporter);
        }
    }
}
