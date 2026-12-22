using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): the Buffs interjection. At each step of a walk it asks whether one of
// their buffs is missing (it lapsed, or the character arrived in an area without it) or one of their summons is down with no enemy
// near, and puts them back. After the fight on the way (100), before the pick-up (200): a buff is worth more than an
// item. A build without buffs or summons (every built-in one before Frozen Armor) is never interrupted.

/// <summary>Puts their buffs back on, and their summons back up, at a step of a walk.</summary>
public sealed class BuffInterjection : IInterjection
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(); init => _steps = value; }

    private readonly IBuffStrategy _buffs;
    private readonly ISummonStrategy? _summons;
    private readonly HeartbeatPlayer _player;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private AreaId? _area;
    private bool _arrived;

    /// <summary>Keeps <paramref name="buffs"/> and <paramref name="summons"/> up.</summary>
    /// <param name="buffs">Their buffs.</param>
    /// <param name="summons">Their summons (none: only the buffs).</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="clock">The slow line's times.</param>
    /// <param name="logger">The log lines.</param>
    public BuffInterjection(IBuffStrategy buffs, ISummonStrategy? summons, HeartbeatPlayer player, IGameClock clock, ILogger<BuffInterjection>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(buffs);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(clock);
        (_buffs, _summons, _player, _time) = (buffs, summons, player, clock.Time);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Priority => 150;

    /// <summary>The moment the next run is at: their arrival in an area since the last one, else a buff that lapsed.</summary>
    public BuffMoment Moment => _arrived ? BuffMoment.Arrival : BuffMoment.Lapsed;

    /// <inheritdoc/>
    public bool Wants(InterjectionContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = _player.Player();
        if (_area != player.Area)
            (_area, _arrived) = (player.Area, true);
        var wants = _buffs.Wants(player) || _summons?.Wants(player, BuffMoment.Lapsed) == true;
        // (Nothing missing on arrival: a later lapse is a lapse.)
        if (!wants)
            _arrived = false;
        return wants;
    }

    /// <inheritdoc/>
    /// <remarks>(Stage 61: asynchronous, as section 5.5 has it. Stage 62: the buffs' and the summons' casts awaited.)</remarks>
    /// <inheritdoc/>
    public async Task RunAsync(InterjectionContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        await Steps.MarkAsync("putting their buffs back on", cancellationToken).ConfigureAwait(false);
        await RunCoreAsync(context, cancellationToken).ConfigureAwait(false);
    }

    private async Task RunCoreAsync(InterjectionContext context, CancellationToken cancellationToken)
    {
        var moment = Moment;
        _arrived = false;
        using (new SlowTimer(_time, _logger, "putting their buffs back on"))
        {
            await _buffs.KeepUpAsync(moment, cancellationToken).ConfigureAwait(false);
            if (_summons is not null)
                await _summons.MaintainAsync(moment, cancellationToken).ConfigureAwait(false);
        }
    }
}
