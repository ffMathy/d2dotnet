using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Session;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Survival;

// Stage 26 of docs/architecture.md: the corpse's two parts of the SampleBot's GameSession.NewGame, moved verbatim into a
// lifecycle handler of the one new-game path.

/// <summary>
/// Her corpse around a new game: never out of a game with it lying in town unclaimed (another death could cost it), and
/// picked up at once when a new game brings it to town (whatever led there: a death while leaving too). Only around
/// <see cref="GameSessionManager.NewGameAsync"/>, as before (a start from the character selection does not look).
/// </summary>
public sealed partial class CorpsePickupHandler : IGameLifecycleHandler
{
    private readonly CorpseRecovery _corpses;
    private readonly GameReader _reader;
    private readonly ILegacyDeath _legacy;
    private readonly ILogger _logger;

    /// <summary>After the skill keys are bound again (<see cref="Order"/> 200).</summary>
    public const int DefaultOrder = 200;

    /// <summary>The corpse picked up through <paramref name="corpses"/>.</summary>
    /// <param name="corpses">The marker and the pickup.</param>
    /// <param name="reader">The game's memory.</param>
    /// <param name="legacy">The town she is in.</param>
    /// <param name="logger">The log lines.</param>
    public CorpsePickupHandler(CorpseRecovery corpses, GameReader reader, ILegacyDeath legacy, ILogger<CorpsePickupHandler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(corpses);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(legacy);
        (_corpses, _reader, _legacy) = (corpses, reader, legacy);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc />
    public int Order => DefaultOrder;

    /// <inheritdoc />
    /// <remarks>(Stage 63: the corpse's pickup is the bot's, which waits on its own; done when this returns.)</remarks>
    public ValueTask BeforeLeavingAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        BeforeLeaving(context);
        return default;
    }

    private void BeforeLeaving(GameLifecycleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Kind != GameEntryKind.NewGame)
            return;
        // Never out of a game with her corpse lying in town unclaimed (another death could cost it): picked up first.
        if (_reader.ReadMainPlayer() is { } alive && (alive.GetStat(StatId.Life) ?? 0) > 0 && alive.Area == _legacy.Town
            && _reader.ReadPlayers().Any(p => p.IsCorpse))
        {
            Log(_logger, "Her corpse lies in town: picked up before leaving the game.");
            _corpses.PickUp();
        }
    }

    /// <inheritdoc />
    /// <remarks>(Stage 63: the corpse's pickup is the bot's, which waits on its own; done when this returns.)</remarks>
    public ValueTask AfterEnteringAsync(GameLifecycleContext context, CancellationToken cancellationToken = default)
    {
        AfterEntering(context);
        return default;
    }

    private void AfterEntering(GameLifecycleContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.Kind != GameEntryKind.NewGame)
            return;
        // A corpse comes to town with a new game: picked up at once, whatever led here (a death while leaving too).
        if (_reader.ReadPlayers().Any(p => p.IsCorpse) || _corpses.Pending)
            _corpses.PickUp();
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
