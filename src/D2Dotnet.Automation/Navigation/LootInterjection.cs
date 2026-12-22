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
public sealed class LootInterjection : IInterjection
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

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

    /// <summary>Unless a door is being opened: the pick-up looks for itself.</summary>
    // (Not while a door is being opened: the walk up to it is on its way somewhere, and the detour may need that door. The
    // walk to a door between them and a Banished went to a chest behind it, stood 15 s at it, "Blocked: going round", as the
    // door being opened is skipped by the stuck handler and the path's doors; 34 s in all, run3821 22:29:39-22:30:25,
    // 21 December 2026.)
    public bool Wants(InterjectionContext context) => Doors is not { Opening: true };

    /// <summary>The doors: none of this while one is being opened (null: always).</summary>
    public DoorService? Doors { get; init; }

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 63: the pick-up awaited.)</remarks>
    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        await Steps.MarkAsync($"{context.Session.Words} (picking up)", cancellationToken).ConfigureAwait(false);
        await RunCoreAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCoreAsync(InterjectionContext context, CancellationToken cancellationToken)
    {
        using (new SlowTimer(_time, _logger, "picking up on the way"))
            await _loot.Value.PickUpNearbyAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}
