using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration: the third of WalkToCore's chores, the chests and shrines on the way (their use
// was the bot's then, the ShrineUser's since stage 33). Never started again while it runs (the InterjectionRunner), which was
// UseNearbyObjects's _usingObject flag.
// Stage 69 (step 11): the ILegacyWalk seam is retired; the chests and shrines are the INearbyObjects' (the ShrineUser,
// through Lazy: it walks to them), the same calls.

/// <summary>Opens the chests and uses the shrines near the way; travelling by teleport, the shrines alone.</summary>
public sealed class ShrineAndChestInterjection : IInterjectionSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (.claude/rules/flow-and-interrupts.md). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly Lazy<INearbyObjects> _objects;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Uses the objects through <paramref name="objects"/> (through Lazy: the use walks).</summary>
    public ShrineAndChestInterjection(Lazy<INearbyObjects> objects, IActivityReporter reporter, IGameClock clock, ILogger<ShrineAndChestInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_objects, _reporter, _time) = (objects, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 300;

    /// <summary>Always: the chests and shrines look for themselves.</summary>
    public bool Wants(InterjectionContext context) => true;

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 63: the chests and shrines awaited.)</remarks>
    /// <inheritdoc/>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Routine Run(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Routines.Do(context.TravellingByTeleport ? $"{context.Session.Words} (shrines)" : $"{context.Session.Words} (chests and shrines)", cancellationToken => RunCoreAsync(context, cancellationToken));
    }

    private async Task RunCoreAsync(InterjectionContext context, CancellationToken cancellationToken)
    {
        // (Travelling by teleport: no detours to chests and shrines, no belt refills between the hops;
        // levelling still takes them.)
        if (context.TravellingByTeleport)
        {
            using (new SlowTimer(_time, _logger, "shrines on the way"))
                await _objects.Value.UseNearbyObjectsAsync(shrinesOnly: true, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
        else
        {
            using (new SlowTimer(_time, _logger, "chests and shrines on the way"))
                await _objects.Value.UseNearbyObjectsAsync(shrinesOnly: false, cancellationToken: cancellationToken).ConfigureAwait(false);
        }
    }
}
