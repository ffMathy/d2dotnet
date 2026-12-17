using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md (sections 5.5 and 7.1): runs the interjections at a walk's step. "Never nested"
// replaces the SampleBot's _usingObject flag: an interjection is never started again while it runs (the walk to a chest
// ran the chests again, and four chests were clicked in one second, none waited for). The others still run in a walk
// made inside one (the fight and the pick-up on the way to a chest, as before); the doors' _openingDoor is the
// DoorService's Opening (stage 31).
// Stage 61: RunAsync, each interjection awaited in turn (none started again while it runs, as before).

/// <summary>Runs the wanted interjections by priority, none of them inside itself.</summary>
public sealed class InterjectionRunner
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private readonly IReadOnlyList<IInterjection> _interjections;
    private readonly HashSet<IInterjection> _running = [];

    /// <summary>Runs <paramref name="interjections"/>, lowest priority first (in the given order at the same priority).</summary>
    public InterjectionRunner(IEnumerable<IInterjection> interjections)
    {
        ArgumentNullException.ThrowIfNull(interjections);
        _interjections = interjections.Select((i, n) => (i, n)).OrderBy(t => t.i.Priority).ThenBy(t => t.n).Select(t => t.i).ToList();
    }

    /// <summary>The interjections, in the order they run.</summary>
    public IReadOnlyList<IInterjection> Interjections => _interjections;

    /// <summary>True while <paramref name="interjection"/> runs.</summary>
    public bool IsRunning(IInterjection interjection) => _running.Contains(interjection);

    /// <summary>Runs each interjection that is not running already and wants to, in order.</summary>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <summary>
    /// <see cref="RunAsync"/> as a routine (docs/architecture/supervisor.md 7.4): each wanted interjection's marks, an
    /// <see cref="IInterjectionSteps"/>'s own, or one mark with no words before any other's.
    /// </summary>
    /// <param name="context">The walk they run in.</param>
    public Routine Run(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return cancellationToken => RunCore(context, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> RunCore(InterjectionContext context, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        foreach (var interjection in _interjections)
        {
            if (_running.Contains(interjection) || !interjection.Wants(context))
                continue;
            _running.Add(interjection);
            try
            {
                if (interjection is IInterjectionSteps steps)
                {
                    await foreach (var mark in steps.Run(context)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                }
                else
                {
                    yield return new RoutineMark("");
                    await interjection.RunAsync(context, cancellationToken).ConfigureAwait(false);
                }
            }
            finally
            {
                _running.Remove(interjection);
            }
        }
    }
}
