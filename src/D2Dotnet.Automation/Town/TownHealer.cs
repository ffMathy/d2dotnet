using D2Dotnet.Automation.Steps.Commands;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Data;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Town;

// Moved verbatim from the SampleBot's Bot.HealInTownAsync (Bot.Survival.cs) at stage 69 (step 5) of the architecture's migration,
// with its comments. Its table, Bot.Healers (Bot.Tables.cs, a forwarder to the facts' TownNpcs since stage 9), is
// TownNpcs.Of(town).Healer. What it asked of the bot is given to it: her (Player), the talk (the INpcTalk, the
// NpcInteractor) and the failure picture. Its lines go through ILogger in the same words.

/// <summary>Heals her in town: talking to the town's healer heals.</summary>
public sealed partial class TownHealer : ITownHealer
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
        Bus is { } bus ? bus.InvokeAsync(new HealInTown(below), cancellationToken) : HealWorkAsync(below, cancellationToken);

    /// <summary>The commands' bus the healing is sent through; none (built by hand), and it runs here.</summary>
    public Wolverine.IMessageBus? Bus { get; init; }

    /// <summary>The step scope the healing runs in; the one from DI shares the panel's tree.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(); init => _runner = value; }

    private RoutineRunner? _runner;

    // The healing itself, which HealInTown's handler runs.
    internal async Task HealWorkAsync(int below, CancellationToken cancellationToken)
    {
        var player = _player();
        // (The healer of each act's town: talking to them heals; Bot.Healers.)
        if (TownNpcs.Of(player.Area) is not { Healer: var healer } || (player.LifePercent >= below && player.ManaPercent >= below))
            return;
        var talked = new StrongBox<bool>();
        await Runner.Scope.PullAsync(NpcTalks.To(_npcs, healer, talked, speech: 0), cancellationToken).ConfigureAwait(false);
        if (talked.Value)
            Log(_logger, $"Talked to {healer}: life {_player().LifePercent}%, mana {_player().ManaPercent}%.");
        else
            _failure($"Could not talk to {healer}; going on with life {_player().LifePercent}%.");
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Line}")]
    private static partial void Log(ILogger logger, string line);
}

/// <summary>Being healed in town: talked to the town's healer when her life or mana is below <see cref="Below"/> percent.</summary>
/// <param name="Below">The life or mana (percent) below which she is healed.</param>
public sealed record HealInTown(int Below) : ITellsPanel, ITimed
{
    /// <inheritdoc/>
    public string Doing => "being healed";

    /// <inheritdoc/>
    // (A walk across a town and a talk: the longest town, Lut Gholein, some 8 s.)
    public TimeSpan Budget => TimeSpan.FromSeconds(10);
}

/// <summary>Runs <see cref="HealInTown"/>.</summary>
public static class HealInTownHandler
{
    /// <summary>Heals her by <paramref name="healer"/>.</summary>
    /// <param name="command">The command.</param>
    /// <param name="healer">The town's healing.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static Task Handle(HealInTown command, TownHealer healer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(healer);
        return healer.HealWorkAsync(command.Below, cancellationToken);
    }
}
