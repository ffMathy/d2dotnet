using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the last of WalkToCore's chores, the belt refilled when quiet (the refill is the
// bot's until the belt moves).

/// <summary>Refills the belt from the inventory when no monster is near; not between the hops of a trip by teleport.</summary>
public sealed class BeltRefillInterjection : IInterjection
{
    private readonly ILegacyWalk _legacy;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Refills through the seam.</summary>
    public BeltRefillInterjection(ILegacyWalk legacy, IActivityReporter reporter, IGameClock clock, ILogger<BeltRefillInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_legacy, _reporter, _time) = (legacy, reporter, clock.Time);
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
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        _reporter.Step = $"{context.Session.Words} (refilling the belt)";
        using (new SlowTimer(_time, _logger, "refilling the belt on the way"))
            await _legacy.RefillBeltWhenQuietAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
