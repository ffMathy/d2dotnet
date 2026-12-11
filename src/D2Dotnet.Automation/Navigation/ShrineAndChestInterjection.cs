using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the third of WalkToCore's chores, the chests and shrines on the way (their use is
// the bot's until the ShrineUser of stage 33). Never started again while it runs (the InterjectionRunner), which was
// UseNearbyObjects's _usingObject flag.

/// <summary>Opens the chests and uses the shrines near the way; travelling by teleport, the shrines alone.</summary>
public sealed class ShrineAndChestInterjection : IInterjection
{
    private readonly ILegacyWalk _legacy;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Uses the objects through the seam.</summary>
    public ShrineAndChestInterjection(ILegacyWalk legacy, IActivityReporter reporter, IGameClock clock, ILogger<ShrineAndChestInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_legacy, _reporter, _time) = (legacy, reporter, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 300;

    /// <summary>Always: the chests and shrines look for themselves.</summary>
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
        // (Travelling by teleport: no detours to chests and shrines, no belt refills between the hops;
        // levelling still takes them.)
        if (context.TravellingByTeleport)
        {
            _reporter.Step = $"{context.Session.Words} (shrines)";
            using (new SlowTimer(_time, _logger, "shrines on the way"))
                _legacy.UseNearbyObjects(shrinesOnly: true);
        }
        else
        {
            _reporter.Step = $"{context.Session.Words} (chests and shrines)";
            using (new SlowTimer(_time, _logger, "chests and shrines on the way"))
                _legacy.UseNearbyObjects(shrinesOnly: false);
        }
    }
}
