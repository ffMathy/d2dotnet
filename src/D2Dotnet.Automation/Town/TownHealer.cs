using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim from the SampleBot's Bot.HealInTownAsync (Bot.Survival.cs) at stage 69 (step 5) of docs/architecture.md,
// with its comments. Its table, Bot.Healers (Bot.Tables.cs, a forwarder to the facts' TownNpcs since stage 9), is
// TownNpcs.Of(town).Healer. What it asked of the bot is given to it: her (Player), the talk (the INpcTalk, the
// NpcInteractor) and the failure picture. Its lines go through ILogger in the same words.

/// <summary>Heals her in town: talking to the town's healer heals.</summary>
public sealed partial class TownHealer : ITownHealerSteps
{
    private readonly Func<MainPlayer> _player;
    private readonly INpcTalk _npcs;
    private readonly Action<string> _failure;
    private readonly ILogger _logger;

    /// <summary>The healing through <paramref name="npcs"/>.</summary>
    /// <param name="player">Her, read anew.</param>
    /// <param name="npcs">The walk up to the healer and the talk.</param>
    /// <param name="failure">Logs a failure with a picture.</param>
    /// <param name="logger">Where its lines go.</param>
    public TownHealer(Func<MainPlayer> player, INpcTalk npcs, Action<string> failure, ILogger<TownHealer>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(npcs);
        ArgumentNullException.ThrowIfNull(failure);
        (_player, _npcs, _failure) = (player, npcs, failure);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>
    /// In town, talks to the healer when life or mana is below <paramref name="below"/> percent: walks up to them, clicks
    /// them (talking heals), and closes the dialog with Esc.
    /// </summary>
    /// <param name="below">The life or mana (percent) below which she is healed (90).</param>
    /// <param name="cancellationToken">Ends the walk and the talk early.</param>
    public Task HealInTownAsync(int below = 90, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Heal(below), cancellationToken: cancellationToken);

    /// <summary>Runs the healing's routine for <see cref="HealInTownAsync"/>; the one from DI shares the panel's tree.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private RoutineRunner? _runner;

    /// <inheritdoc/>
    public Routine Heal(int below = 90) => cancellationToken => HealCore(below, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> HealCore(int below, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var player = _player();
        // (The healer of each act's town: talking to them heals; Bot.Healers.)
        if (TownNpcs.Of(player.Area) is not { Healer: var healer } || (player.LifePercent >= below && player.ManaPercent >= below))
            yield break;
        var talked = new StrongBox<bool>();
        await foreach (var mark in NpcTalks.To(_npcs, healer, talked, speech: 0)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        if (talked.Value)
            Log(_logger, $"Talked to {healer}: life {_player().LifePercent}%, mana {_player().ManaPercent}%.");
        else
            _failure($"Could not talk to {healer}; going on with life {_player().LifePercent}%.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}
