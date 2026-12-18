using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration: the second of WalkToCore's chores, the pick-up on the way (the pick-up itself was
// the bot's then, the LootCollector's since stage 33).
// Stage 69 (step 11): the ILegacyWalk seam is retired; the pick-up is the INearbyLoot's (the LootCollector, through Lazy:
// it walks to what it picks up), the same call.

/// <summary>Picks up what is worth it near the way.</summary>
public sealed class LootInterjection : IInterjectionSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (.claude/rules/flow-and-interrupts.md). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly Lazy<INearbyLoot> _loot;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Picks up through <paramref name="loot"/> (through Lazy: the pick-up walks).</summary>
    public LootInterjection(Lazy<INearbyLoot> loot, IActivityReporter reporter, IGameClock clock, ILogger<LootInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(loot);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_loot, _reporter, _time) = (loot, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 200;

    /// <summary>Always: the pick-up looks for itself.</summary>
    public bool Wants(InterjectionContext context) => true;

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 63: the pick-up awaited.)</remarks>
    /// <inheritdoc/>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Run(context), cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Routine Run(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return Routines.Do($"{context.Session.Words} (picking up)", cancellationToken => RunCoreAsync(context, cancellationToken));
    }

    private async Task RunCoreAsync(InterjectionContext context, CancellationToken cancellationToken)
    {
        using (new SlowTimer(_time, _logger, "picking up on the way"))
            await _loot.Value.PickUpNearbyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
