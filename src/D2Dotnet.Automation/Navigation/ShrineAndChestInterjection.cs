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
public sealed class ShrineAndChestInterjection : IInterjection
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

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

    /// <summary>Unless a door is being opened: the chests and shrines look for themselves.</summary>
    // (Not while a door is being opened: the walk up to it is on its way somewhere, and the detour may need that door. The
    // walk to a door between them and a Banished went to a chest behind it, stood 15 s at it, "Blocked: going round", as the
    // door being opened is skipped by the stuck handler and the path's doors; 34 s in all, run3821 22:29:39-22:30:25,
    // 21 December 2026.)
    public bool Wants(InterjectionContext context) => Doors is not { Opening: true };

    /// <summary>The doors: none of this while one is being opened (null: always).</summary>
    public DoorService? Doors { get; init; }

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 63: the chests and shrines awaited.)</remarks>
    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        await Steps.MarkAsync(context.TravellingByTeleport ? $"{context.Session.Words} (shrines)" : $"{context.Session.Words} (chests and shrines)", cancellationToken).ConfigureAwait(false);
        await RunCoreAsync(context, cancellationToken).ConfigureAwait(false);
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
