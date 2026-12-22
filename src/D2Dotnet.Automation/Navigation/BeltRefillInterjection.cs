using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of the architecture's migration: the last of WalkToCore's chores, the belt refilled when quiet (the refill was
// the bot's then).
// Stage 69 (step 11): the ILegacyWalk seam is retired; the refill is the IBeltRefill's (the BeltRefiller), the same call.

/// <summary>Refills the belt from the inventory when no monster is near; not between the hops of a trip by teleport.</summary>
public sealed class BeltRefillInterjection : IInterjection
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly IBeltRefill _belt;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Refills through <paramref name="belt"/>.</summary>
    public BeltRefillInterjection(IBeltRefill belt, IActivityReporter reporter, IGameClock clock, ILogger<BeltRefillInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(belt);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_belt, _reporter, _time) = (belt, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 400;

    /// <summary>
    /// Not while travelling by teleport (no belt refills between the hops; levelling still takes them).
    /// </summary>
    public bool Wants(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return !context.TravellingByTeleport;
    }

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it; stage 64: the refill, which opens the inventory, awaited.)</remarks>
    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        await Steps.MarkAsync($"{context.Session.Words} (refilling the belt)", cancellationToken).ConfigureAwait(false);
        await RunCoreAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCoreAsync(InterjectionContext context, CancellationToken cancellationToken)
    {
        using (new SlowTimer(_time, _logger, "refilling the belt on the way"))
            await _belt.RefillBeltWhenQuietAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
