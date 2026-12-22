using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of the architecture's migration: the corpse's two parts of the SampleBot's GameSession.NewGame, moved verbatim into a
// lifecycle handler of the one new-game path.
// Stage 69 (step 7): ILegacyDeath retired: the town is the Traveler's (Bot.Town forwarded to it), taken late (the travel's
// last leg is the new game this handler runs in).

/// <summary>
/// Their corpse around a new game: never out of a game with it lying in town unclaimed (another death could cost it), and
/// picked up at once when a new game brings it to town (whatever led there: a death while leaving too). Only around
/// <see cref="GameSessionManager.NewGameAsync"/>, as before (a start from the character selection does not look).
/// </summary>
public sealed partial class CorpsePickupHandler : IGameLifecycleHandler
{
    private readonly CorpseRecovery _corpses;
    private readonly GameReader _reader;
    private readonly Lazy<ITraveler> _traveler;
    private readonly ILogger _logger;

    /// <summary>After the skill keys are bound again (<see cref="Order"/> 200).</summary>
    public const int DefaultOrder = 200;

    /// <summary>The corpse picked up through <paramref name="corpses"/>.</summary>
    /// <param name="corpses">The marker and the pickup.</param>
    /// <param name="reader">The game's memory.</param>
    /// <param name="traveler">The town of the act the character is in (late: the travel's last leg is a new game).</param>
    /// <param name="logger">The log lines.</param>
    public CorpsePickupHandler(CorpseRecovery corpses, GameReader reader, Lazy<ITraveler> traveler, ILogger<CorpsePickupHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(traveler);
        (_corpses, _reader, _traveler) = (corpses, reader, traveler);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <inheritdoc />
    /// <remarks>(Stage 64: the corpse's pickup awaited.)</remarks>
    public async ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Kind != GameEntryKind.NewGame)
            return;
        // Never out of a game with their corpse lying in town unclaimed (another death could cost it): picked up first.
        if (_reader.ReadMainPlayer() is { } alive && (alive.GetStat(StatId.Life) ?? 0) > 0 && alive.Area == _traveler.Value.Town
            && _reader.ReadPlayers().Any(p => p.IsCorpse))
        {
            Log(_logger, "Their corpse lies in town: picked up before leaving the game.");
            await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    /// <inheritdoc />
    /// <remarks>(Stage 64: the corpse's pickup awaited.)</remarks>
    public async ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Kind != GameEntryKind.NewGame)
            return;
        // A corpse comes to town with a new game: picked up at once, whatever led here (a death while leaving too).
        if (_reader.ReadPlayers().Any(p => p.IsCorpse) || _corpses.Pending)
            await _corpses.PickUpAsync(cancellationToken).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
