using D2Dotnet.Automation.Steps.Routines;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration (.claude/rules/roles-and-registration.md): runs the interjections at a walk's step. "Never nested"
// replaces the SampleBot's _usingObject flag: an interjection is never started again while it runs (the walk to a chest
// ran the chests again, and four chests were clicked in one second, none waited for). The others still run in a walk
// made inside one (the fight and the pick-up on the way to a chest, as before); the doors' _openingDoor is the
// DoorService's Opening (stage 31).
// Stage 61: RunAsync, each interjection awaited in turn (none started again while it runs, as before).

/// <summary>Runs the wanted interjections by priority, none of them inside itself.</summary>
public sealed class InterjectionRunner
{
    // The checkpoints: inside the walk's run they are that run's (StepScope's frame is the flow's).
    private readonly StepScope _steps = new();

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

    /// <summary>Runs each interjection that is not running already and wants to, in order, a checkpoint before each.</summary>
    /// <remarks>
    /// Steps with awaited checkpoints (.claude/rules/flow-and-interrupts.md): each errand is awaited as it is, its own
    /// marks told in the walk's run.
    /// </remarks>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        foreach (var interjection in _interjections)
        {
            // (Once it is settled that nothing is fought here: asked after items, chests and the belt one by one, with no key pressed, the character stood for 250 to 750 ms, seven times in
            // ten minutes; run4701 17:50:21-17:57:48, 2 January 2027.)
            if (interjection.Priority > OncomingThreatInterjection.Order)
                context.RunOn?.Invoke();
            if (_running.Contains(interjection) || !interjection.Wants(context))
                continue;
            _running.Add(interjection);
            try
            {
                await _steps.MarkAsync(new Checkpoint(""), cancellationToken).ConfigureAwait(false);
                await interjection.RunAsync(context, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                _running.Remove(interjection);
            }
        }
    }
}
