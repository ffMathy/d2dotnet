using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the second of WalkToCore's chores, the pick-up on the way (the pick-up itself is the
// bot's until the LootCollector of stage 33).
// Stage 69 (step 11): the ILegacyWalk seam is retired; the pick-up is the INearbyLoot's (the LootCollector, through Lazy:
// it walks to what it picks up), the same call.

/// <summary>Picks up what is worth it near the way.</summary>
public sealed class LootInterjection : IInterjection
{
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
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 63: the pick-up awaited, the bot's forward to the library's.)</remarks>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        _reporter.Step = $"{context.Session.Words} (picking up)";
        using (new SlowTimer(_time, _logger, "picking up on the way"))
            await _loot.Value.PickUpNearbyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
