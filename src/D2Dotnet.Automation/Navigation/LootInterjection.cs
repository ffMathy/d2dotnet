using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the second of WalkToCore's chores, the pick-up on the way (the pick-up itself is the
// bot's until the LootCollector of stage 33).

/// <summary>Picks up what is worth it near the way.</summary>
public sealed class LootInterjection : IInterjection
{
    private readonly ILegacyWalk _legacy;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Picks up through the seam.</summary>
    public LootInterjection(ILegacyWalk legacy, IActivityReporter reporter, IGameClock clock, ILogger<LootInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_legacy, _reporter, _time) = (legacy, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 200;

    /// <summary>Always: the pick-up looks for itself.</summary>
    public bool Wants(InterjectionContext context) => true;

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it; the errand waits on nothing of its own, and is done when it returns.)</remarks>
    public Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        Run(context);
        return Task.CompletedTask;
    }

    private void Run(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        _reporter.Step = $"{context.Session.Words} (picking up)";
        using (new SlowTimer(_time, _logger, "picking up on the way"))
            _legacy.PickUpNearby();
    }
}
