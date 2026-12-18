using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Steps.Routines;

// docs/architecture/supervisor.md, 7.5: steps with awaited checkpoints. The user, 18 December 2026, of the yielded
// routines: "seems awkward ... meant to make it easier to handle cross cutting concerns such as potions in between steps,
// and also meant to make it easier for a step to randomly suggest sub steps". A step is plain async code that awaits
// MarkAsync where it may be stopped; what the RoutineRunner did at a yielded mark happens there, and more: the
// between-steps pipeline and the steps offered.

/// <summary>What kind of thing a step does, for what runs between steps to judge it by.</summary>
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
/// A safe point a step reaches: what she does next, in a player's words, and as facts (what kind of step, at whom, where)
/// for what runs between steps.
/// </summary>
/// <param name="Doing">What she does next, for the panel ("picking up the Ring"); empty for a safe point inside a step the panel already tells.</param>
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

/// <summary>When an offered step runs.</summary>
public enum Urgency
{
    /// <summary>At the next checkpoint: before the step that comes next.</summary>
    NextMark,

    /// <summary>When the task it was offered in is over (at the first checkpoint after, or the run's end).</summary>
    AfterTask,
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

/// <summary>What runs between steps sees: the checkpoint reached, the tasks open, and a way to offer a step.</summary>
public sealed class StepPoint
{
    private readonly StepScope _scope;

    internal StepPoint(StepScope scope, Checkpoint next, IReadOnlyList<string> tasks) => (_scope, Next, Tasks) = (scope, next, tasks);

    /// <summary>The step that comes next.</summary>
    public Checkpoint Next { get; }

    /// <summary>The tasks open, outermost first.</summary>
    public IReadOnlyList<string> Tasks { get; }

    /// <summary>Offers a step, as <see cref="StepScope.Offer"/>.</summary>
    /// <param name="doing">What it does, in a player's words.</param>
    /// <param name="step">The step.</param>
    /// <param name="urgency">When it runs.</param>
    public void Offer(string doing, Func<CancellationToken, Task> step, Urgency urgency = Urgency.NextMark) => _scope.Offer(doing, step, urgency);
}

/// <summary>
/// What runs between two steps (a potion, the belt, a buff, the mercenary's potion, what lies on the way): asked at every
/// checkpoint, in <see cref="Order"/>, before the step that comes next. What it does is a step itself, told on the panel.
/// </summary>
/// <remarks>
/// It differs by concern and a user adds their own: an interface, registered in dependency injection. It is not asked again
/// while one of its kind runs (a potion's own checkpoints do not drink again).
/// </remarks>
/// <example><code source="../../../../docs/samples/Roles/StepRoles.cs" region="IBetweenSteps"/></example>
public interface IBetweenSteps
{
    /// <summary>Lower runs first.</summary>
    int Order { get; }

    /// <summary>Acts, or offers a step, before <paramref name="point"/>'s next step; most of the time nothing.</summary>
    /// <param name="point">The checkpoint reached.</param>
    /// <param name="cancellationToken">The host's token.</param>
    ValueTask AtAsync(StepPoint point, CancellationToken cancellationToken);
}

/// <summary>A run's end, and what its body gave back.</summary>
/// <typeparam name="T">What the body gives.</typeparam>
/// <param name="Result">How it ended.</param>
/// <param name="Value">What it gave; default when it was broken off.</param>
public sealed record StepRun<T>(RoutineResult Result, T? Value);

/// <summary>
/// The checkpoints of the steps that run in it: each tells the panel, asks every run it is inside whether it must break off,
/// and runs what comes between steps and the steps offered. Plain async code: results are returned, exceptions caught, as
/// anywhere.
/// </summary>
/// <remarks>
/// Where the steps are is carried with the flow of the code (an <see cref="AsyncLocal{T}"/>): a method awaited inside a run
/// marks in that run without being handed anything, so an interface that shipped gains checkpoints without a new parameter.
/// Any scope inside a run is that run's: its panel, its break-offs, what runs between its steps (the outermost run's scope,
/// the one of dependency injection in the bot), so a class with a scope of its own still marks where it runs. A checkpoint
/// outside any run only tells this scope's panel.
/// </remarks>
/// <param name="reporter">Where the step is told (the panel); null: nowhere.</param>
/// <param name="between">What runs between steps; null: nothing.</param>
public sealed class StepScope(IActivityReporter? reporter = null, IEnumerable<IBetweenSteps>? between = null)
{
    // (The flow's own, as a [ThreadStatic] is one call's: set around a run and put back after it.)
    private static readonly AsyncLocal<Frame?> Current = new();
    private readonly IReadOnlyList<IBetweenSteps> _between = (between ?? []).OrderBy(b => b.Order).ToList();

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
    public async Task<RoutineResult> RunAsync(Func<CancellationToken, Task> body, Func<string?>? breakOff = null, CancellationToken cancellationToken = default)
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
    public async Task<StepRun<T>> RunForAsync<T>(Func<CancellationToken, Task<T>> body, Func<string?>? breakOff = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(body);
        var parent = Current.Value;
        if (parent is not null && !ReferenceEquals(parent.Owner, this))
            return await parent.Owner.RunForAsync(body, breakOff, cancellationToken).ConfigureAwait(false);
        var frame = new Frame(parent, breakOff, this);
        // (The step shown before the run, put back after it.)
        var before = _reporter?.Step;
        Current.Value = frame;
        try
        {
            var value = await body(cancellationToken).ConfigureAwait(false);
            await RunOffersAsync(frame, all: true, cancellationToken).ConfigureAwait(false);
            return new StepRun<T>(new RoutineResult(false, null, frame.Marks), value);
        }
        catch (StepBrokenOffException e) when (ReferenceEquals(e.Run, frame))
        {
            return new StepRun<T>(new RoutineResult(true, e.Message, frame.Marks), default);
        }
        finally
        {
            frame.CloseAll(_reporter);
            Current.Value = parent;
            if (_reporter is not null && !string.IsNullOrEmpty(before) && _reporter.Step != before)
                _reporter.Step = before;
        }
    }

    /// <summary>A checkpoint: what she does next, told on the panel, where the run may break off and what comes between steps runs.</summary>
    /// <param name="next">What she does next.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public async ValueTask MarkAsync(Checkpoint next, CancellationToken cancellationToken = default)
    {
        // (No throw on a cancelled token here: the waits observe it, measured, as the yielded marks left it to them.)
        StepUntils.ThrowIfDone();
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
        foreach (var run in frame.Chain())
        {
            if (run.BreakOff?.Invoke() is { } why)
                throw new StepBrokenOffException(why, run);
        }

        frame.Marks++;
        await BetweenAsync(frame, next, cancellationToken).ConfigureAwait(false);
        Tell(next.Doing);
    }

    /// <summary>
    /// Runs a yielded routine (docs/architecture/supervisor.md 7.4) in the run it is called in: each of its marks a checkpoint,
    /// its tasks (<see cref="RoutineMark.Within"/>) opened under the tasks open now. The bridge while the routines move.
    /// </summary>
    /// <param name="routine">The routine.</param>
    /// <param name="cancellationToken">The host's token.</param>
    /// <returns>The marks it reached.</returns>
    public async Task<int> PullAsync(Routine routine, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(routine);
        if (Current.Value is { } owned && !ReferenceEquals(owned.Owner, this))
            return await owned.Owner.PullAsync(routine, cancellationToken).ConfigureAwait(false);
        var names = new List<string>();
        var opened = new List<IDisposable>();
        var marks = 0;
        try
        {
            await foreach (var mark in routine(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            {
                var shared = 0;
                while (shared < names.Count && shared < mark.Within.Count && names[shared] == mark.Within[shared])
                    shared++;
                for (var i = names.Count - 1; i >= shared; i--)
                {
                    opened[i].Dispose();
                    (names, opened) = (names[..i], opened[..i]);
                }

                for (var i = shared; i < mark.Within.Count; i++)
                {
                    opened.Add(Task(mark.Within[i]));
                    names.Add(mark.Within[i]);
                }

                await MarkAsync(new Checkpoint(mark.Doing), cancellationToken).ConfigureAwait(false);
                marks++;
            }
        }
        finally
        {
            for (var i = opened.Count - 1; i >= 0; i--)
                opened[i].Dispose();
        }

        return marks;
    }

    /// <summary>
    /// Opens the task <paramref name="task"/> of the panel's tree until the handle is disposed: the steps marked meanwhile
    /// show under it (as <see cref="Routines.Under"/>).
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

    /// <summary>
    /// Offers a step to the run: it runs at the next checkpoint (<see cref="Urgency.NextMark"/>) or once the task it was offered
    /// in is over (<see cref="Urgency.AfterTask"/>), each under a task of its own; not at all when the run breaks off first.
    /// Outside a run it is dropped.
    /// </summary>
    /// <param name="doing">What it does, in a player's words.</param>
    /// <param name="step">The step.</param>
    /// <param name="urgency">When it runs.</param>
    public void Offer(string doing, Func<CancellationToken, Task> step, Urgency urgency = Urgency.NextMark)
    {
        ArgumentNullException.ThrowIfNull(doing);
        ArgumentNullException.ThrowIfNull(step);
        if (Current.Value is { } frame)
            frame.Offers.Add(new Offered(doing, step, urgency, frame.Tasks.Count));
    }

    private void Tell(string doing)
    {
        if (_reporter is not null && !string.IsNullOrEmpty(doing) && _reporter.Step != doing)
            _reporter.Step = doing;
    }

    // What runs between steps, then the steps offered; not again while it runs (its own checkpoints).
    private async ValueTask BetweenAsync(Frame frame, Checkpoint next, CancellationToken cancellationToken)
    {
        if (frame.Between || (_between.Count == 0 && frame.Offers.Count == 0))
            return;
        frame.Between = true;
        try
        {
            if (_between.Count > 0)
            {
                var point = new StepPoint(this, next, frame.AllTasks());
                foreach (var b in _between)
                    await b.AtAsync(point, cancellationToken).ConfigureAwait(false);
            }

            await RunOffersAsync(frame, all: false, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            frame.Between = false;
        }
    }

    private async ValueTask RunOffersAsync(Frame frame, bool all, CancellationToken cancellationToken)
    {
        while (frame.Offers.FirstOrDefault(o => all || o.Urgency == Urgency.NextMark || o.Depth > frame.Tasks.Count) is { } offer)
        {
            frame.Offers.Remove(offer);
            using (Task(offer.Doing))
                await offer.Step(cancellationToken).ConfigureAwait(false);
        }
    }

    private sealed record Offered(string Doing, Func<CancellationToken, Task> Step, Urgency Urgency, int Depth);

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

    // One run: its break-off, its open tasks and offers; a run inside another keeps its parent.
    private sealed class Frame(Frame? parent, Func<string?>? breakOff, StepScope owner)
    {
        // The scope whose panel and between-steps the run's checkpoints use (the outermost run's).
        public StepScope Owner { get; } = owner;

        public Frame? Parent { get; } = parent;

        public Func<string?>? BreakOff { get; } = breakOff;

        public List<OpenTask> Tasks { get; } = [];

        public List<Offered> Offers { get; } = [];

        public int Marks { get; set; }

        public bool Between { get; set; }

        // Outermost first.
        public IEnumerable<Frame> Chain() => Parent is null ? [this] : Parent.Chain().Append(this);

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

/// <summary>
/// The routines' <see cref="Routines.Until"/> ends around the flow of the code: the awaited steps' checkpoints inside such a
/// routine ask them, the outermost first, and throw for the one that is done.
/// </summary>
internal static class StepUntils
{
    // (The flow's own: set around one pull of the routine and put back after it, as a [ThreadStatic] is around one call.)
    private static readonly AsyncLocal<Link?> Current = new();

    private sealed record Link(Func<bool> Done, object Owner, Link? Parent);

    public static IDisposable Push(Func<bool> done, object owner)
    {
        var before = Current.Value;
        Current.Value = new Link(done, owner, before);
        return new Restore(before);
    }

    public static void ThrowIfDone()
    {
        Link? outermost = null;
        for (var link = Current.Value; link is not null; link = link.Parent)
        {
            if (link.Done())
                outermost = link;
        }

        if (outermost is not null)
            throw new StepBrokenOffException("", outermost.Owner);
    }

    private sealed class Restore(Link? before) : IDisposable
    {
        public void Dispose() => Current.Value = before;
    }
}
