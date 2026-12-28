using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Goals;

// Stage 51 of the architecture's migration: QuestRunner.Run's catch ladder (the SampleBot's Quests.cs), cut into one handler per
// catch, moved verbatim, in the ladder's order: low life or too dangerous, an errand in town, a death, stuck; then the
// stop, which the ladder let pass (its last catch took every exception but a stop), and the unexpected error, which is
// no interrupt (the runner's own catch). The catches of an interrupt by name inside a handler are the ladder's nested
// ones: only the goal layer catches interrupts by name (NoSwallowedInterruptsTests). Stage 64: asynchronous (HandleAsync),
// the ways out of the game and to town awaited; the handlers that wait on nothing answer at once.

/// <summary>
/// Low life with nothing to drink, or something too dangerous: out of the game, and the activity again in a new one;
/// counted as driven out (beaten by an act boss: the level to reach before it goes up).
/// </summary>
public sealed class DangerInterruptHandler : IInterruptHandler
{
    private readonly IActivityPreparation _preparation;
    private readonly IRequiredLevelPolicy _levels;

    /// <summary>The handler, leaving the game through <paramref name="preparation"/> and counting with <paramref name="levels"/>.</summary>
    public DangerInterruptHandler(IActivityPreparation preparation, IRequiredLevelPolicy levels)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(levels);
        (_preparation, _levels) = (preparation, levels);
    }

    /// <inheritdoc />
    public bool CanHandle(AutomationInterruptedException interrupt) => interrupt is LowLifeException or TooDangerousException;

    /// <inheritdoc />
    public async Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interrupt);
        ArgumentNullException.ThrowIfNull(context);
        // Too much for now: out of the game, and the quest again in a new one. Beaten by the act boss: the level
        // to reach before it goes up by one every second time, from the level it was first tried at.
        try
        {
            // (For their life: called off when their life came back before Save and Exit, and the same activity goes on.)
            if (!await _preparation.LeaveForAsync(interrupt, cancellationToken).ConfigureAwait(false))
                return new InterruptResolution(InterruptResolutionKind.Resume);
        }
        catch (CharacterDiedException exitDeath)
        {
            _levels.Record(context.Activity, TryOutcome.DrivenOut);
            return new InterruptResolution(InterruptResolutionKind.NewGame, exitDeath);
        }

        _levels.Record(context.Activity, TryOutcome.DrivenOut);
        return new InterruptResolution(InterruptResolutionKind.NewGame);
    }
}

/// <summary>
/// An errand (selling, repairs, healing): to town by portal, and back to the activity. Fleeing for life or mana counts as
/// driven out.
/// </summary>
public sealed partial class NeedTownInterruptHandler : IInterruptHandler
{
    private readonly IActivityPreparation _preparation;
    private readonly IRequiredLevelPolicy _levels;
    private readonly ILogger _logger;

    /// <summary>The handler, going to town through <paramref name="preparation"/> and counting with <paramref name="levels"/>.</summary>
    public NeedTownInterruptHandler(IActivityPreparation preparation, IRequiredLevelPolicy levels, ILogger<NeedTownInterruptHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        ArgumentNullException.ThrowIfNull(levels);
        (_preparation, _levels) = (preparation, levels);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The portal home, told when a quest was broken off for it (<see cref="Town.PortalTracker.QuestWaits"/>); null: nobody is told.</summary>
    public Town.PortalTracker? Portal { get; init; }

    /// <summary>Whether what drove them home makes going back pointless in this game; null: the character always goes back.</summary>
    public DrainersInTheWay? Drainers { get; init; }

    /// <inheritdoc />
    public bool CanHandle(AutomationInterruptedException interrupt) => interrupt is NeedTownException;

    /// <inheritdoc />
    public async Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interrupt);
        ArgumentNullException.ThrowIfNull(context);
        var errand = interrupt;
        // An errand (selling, repairs): to town by portal, and back to the quest. (Fleeing the act boss counts
        // as a beating.)
        // (Looked at here, before the way home: what drove them off still stands about.)
        var pointless = errand is NeedTownException { ForOwnLife: true } or NeedTownException { ForMana: true } ? Drainers?.DrivenHome() : null;
        // (Told by the exception, not by its words: they were matched for "Life", and the survival controller's say "life"; and every trip for
        // mana out of a fight was taken for one to heal; run4151 07:44:23, 26 December 2026.)
        if (errand is NeedTownException { ForOwnLife: true })
            _levels.Record(context.Activity, TryOutcome.HealedInTown);
        else if (errand is NeedTownException { ForMana: true })
            _levels.Record(context.Activity, TryOutcome.OutOfMana);
        try
        {
            await (errand is NeedTownException { Errand: true } ? _preparation.GoOnErrandAsync(errand.Message, cancellationToken)
                : _preparation.RetreatAsync(errand.Message, cancellationToken)).ConfigureAwait(false);
            if (context.Activity is Activities.IQuestActivity { IsErrand: false })
                Portal?.BrokenOff();
            if (pointless is not null)
            {
                // (From town: a game left among the monsters takes seconds, in which they go on striking.)
                Log(_logger, pointless);
                await _preparation.ExitAndRetryAsync(pointless, cancellationToken).ConfigureAwait(false);
                return new InterruptResolution(InterruptResolutionKind.NewGame);
            }
        }
        catch (CharacterDiedException retreatDeath)
        {
            return new InterruptResolution(InterruptResolutionKind.Resume, retreatDeath);
        }
        catch (NavigationStuckException stuck)
        {
            // No way to town on foot from here, and no portal: a new game, which starts in town. (Trying the same walk again
            // went to and fro for five minutes, then the run ended, run3669 22:10:43-22:15:37, 19 December 2026.)
            Log(_logger, $"{stuck.Message} (going to town) Out of the game instead: a new one starts in town.");
            try
            {
                await _preparation.ExitAndRetryAsync($"stuck on the way to town: {stuck.Message}", cancellationToken).ConfigureAwait(false);
            }
            catch (CharacterDiedException exitDeath)
            {
                return new InterruptResolution(InterruptResolutionKind.NewGame, exitDeath);
            }

            return new InterruptResolution(InterruptResolutionKind.NewGame);
        }
        catch (AutomationInterruptedException danger) when (danger is LowLifeException or TooDangerousException)
        {
            // Hurt too much on the way to town: out of the game (called off when their life came back before Save and Exit).
            try
            {
                if (!await _preparation.LeaveForAsync(danger, cancellationToken).ConfigureAwait(false))
                    return new InterruptResolution(InterruptResolutionKind.Resume);
                _levels.Record(context.Activity, TryOutcome.DrivenOut);
            }
            catch (CharacterDiedException exitDeath)
            {
                return new InterruptResolution(InterruptResolutionKind.NewGame, exitDeath);
            }

            return new InterruptResolution(InterruptResolutionKind.NewGame);
        }

        return new InterruptResolution(InterruptResolutionKind.Resume);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}

/// <summary>A death: counted as driven out; the runner brings them back to life and to their corpse.</summary>
public sealed class DiedInterruptHandler : IInterruptHandler
{
    private readonly IRequiredLevelPolicy _levels;

    /// <summary>The handler, counting with <paramref name="levels"/>.</summary>
    public DiedInterruptHandler(IRequiredLevelPolicy levels)
    {
        ArgumentNullException.ThrowIfNull(levels);
        _levels = levels;
    }

    /// <inheritdoc />
    public bool CanHandle(AutomationInterruptedException interrupt) => interrupt is CharacterDiedException;

    /// <inheritdoc />
    public Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        _levels.Record(context.Activity, TryOutcome.Died);
        return Task.FromResult(new InterruptResolution(InterruptResolutionKind.Reselect, (CharacterDiedException)interrupt));
    }
}

/// <summary>
/// Stuck on the way: counted as a try, the next starting from where the character is, on the map without the spots the walk marked as
/// blocked; stuck three times in a row, a new game.
/// </summary>
public sealed partial class StuckInterruptHandler : IInterruptHandler
{
    private readonly IActivityPreparation _preparation;
    private readonly ILogger _logger;

    /// <summary>The handler, clearing the walk's blocks and leaving the game through <paramref name="preparation"/>.</summary>
    public StuckInterruptHandler(IActivityPreparation preparation, ILogger<StuckInterruptHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        _preparation = preparation;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public bool CanHandle(AutomationInterruptedException interrupt) => interrupt is NavigationStuckException;

    /// <inheritdoc />
    public async Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(interrupt);
        ArgumentNullException.ThrowIfNull(context);
        var stuck = interrupt;
        // Counted as a try: the next one starts from where the character is, on the map without the spots the
        // walk marked as blocked (a door that then opened). Stuck three times in a row: a new game.
        _preparation.ClearWalkBlocks();
        context.State.StuckInRow++;
        if (context.State.StuckInRow >= 3)
        {
            context.State.StuckInRow = 0;
            try
            {
                await _preparation.ExitAndRetryAsync($"{stuck.Message} Stuck three times in a row.", cancellationToken).ConfigureAwait(false);
            }
            catch (CharacterDiedException exitDeath)
            {
                return new InterruptResolution(InterruptResolutionKind.NewGame, exitDeath);
            }

            return new InterruptResolution(InterruptResolutionKind.NewGame);
        }

        Log(_logger, $"{stuck.Message} Trying {context.Activity.LogName} again.");
        return new InterruptResolution(InterruptResolutionKind.Resume);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}

/// <summary>A stop on purpose (End pressed, the game gone, too many tries): the run stops.</summary>
public sealed class StoppedInterruptHandler : IInterruptHandler
{
    /// <inheritdoc />
    // (Stuck is a stop too, by its type: the stuck handler, before this one, takes it.)
    public bool CanHandle(AutomationInterruptedException interrupt) => interrupt is AutomationStoppedException;

    /// <inheritdoc />
    public Task<InterruptResolution> HandleAsync(AutomationInterruptedException interrupt, InterruptContext context,
        CancellationToken cancellationToken = default) => Task.FromResult(InterruptResolution.Stop);
}

/// <summary>
/// A bug (no interrupt): logged with its stack and a picture, out of the game and the activity again; five within ten
/// minutes, the run stops (the error goes on).
/// </summary>
public sealed partial class UnexpectedErrorHandler
{
    private readonly IActivityPreparation _preparation;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    // When unexpected errors happened (the last ten minutes').
    private readonly List<DateTime> _unexpected = [];

    /// <summary>The handler, leaving the game through <paramref name="preparation"/>.</summary>
    public UnexpectedErrorHandler(IActivityPreparation preparation, TimeProvider? time = null, ILogger<UnexpectedErrorHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(preparation);
        _preparation = preparation;
        _time = time ?? TimeProvider.System;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>Recovers from <paramref name="unexpected"/>, thrown by a try of <paramref name="context"/>'s activity.</summary>
    public async Task<InterruptResolution> HandleAsync(Exception unexpected, InterruptContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(unexpected);
        ArgumentNullException.ThrowIfNull(context);
        // A bug (a skill list empty at 3 mana stopped the whole run): logged with its stack and a picture, out of
        // the game and the quest again. Five within ten minutes: something keeps failing, the bot stops.
        var now = _time.GetUtcNow().UtcDateTime;
        _unexpected.Add(now);
        _unexpected.RemoveAll(t => now - t > TimeSpan.FromMinutes(10));
        Log(_logger, $"Unexpected error in {context.Activity.LogName}: {unexpected}");
        _preparation.Screenshot($"error {unexpected.GetType().Name}");
        if (_unexpected.Count >= 5)
            return InterruptResolution.Stop;
        try
        {
            await _preparation.ExitAndRetryAsync($"Unexpected error: {unexpected.Message}", cancellationToken).ConfigureAwait(false);
        }
        catch (CharacterDiedException exitDeath)
        {
            return new InterruptResolution(InterruptResolutionKind.NewGame, exitDeath);
        }

        return new InterruptResolution(InterruptResolutionKind.NewGame);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
