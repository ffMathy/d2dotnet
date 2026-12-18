using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using D2Dotnet.Automation.World;

namespace D2Dotnet.Automation.Combat;

// Stage 43 of the architecture's migration (.claude/rules/class-profiles.md): a melee build walks into the reach of a swing (MeleePositioning), a
// stationary one (the Hammerdin) to where the target is on the hammers' first turn, in the open (HammerPositioning).
// Where a ranged build's LineOfSight and Approach stand, for the kinds they are turned off for. New: no melee or
// stationary build has played live (stage 44 proves it on the Paladin).

/// <summary>A melee or stationary build out of reach of the target: walks to the spot its positioning gives.</summary>
public sealed class MoveIntoReach : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly ICharacterProfileProvider _profiles;
    private readonly MeleePositioning _melee;
    private readonly HammerPositioning _hammers;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Walks through <paramref name="movement"/> to the spot of her style's positioning.</summary>
    /// <param name="movement">The walk (or a hop, the movement's choice).</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Her style (the built-in profiles when none is given).</param>
    public MoveIntoReach(IMovement movement, HeartbeatPlayer player, IActivityReporter reporter, ILogger? logger = null, ICharacterProfileProvider? profiles = null)
    {
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reporter);
        (_movement, _player, _reporter) = (movement, player, reporter);
        _profiles = profiles ?? CharacterProfileProvider.Default;
        _melee = new MeleePositioning(_profiles);
        _hammers = new HammerPositioning();
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1250;

    /// <summary>The positioning of <paramref name="kind"/>: melee or the hammers' (null for the others: a ranged build's tactics place her).</summary>
    public IPositioning? PositioningFor(CombatKind kind) => kind switch
    {
        CombatKind.Melee => _melee,
        CombatKind.Stationary => _hammers,
        _ => null,
    };

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => Routines.Do("", cancellationToken => TryCore(context, result, cancellationToken));

    private async Task TryCore(FightContext context, StrongBox<TacticResult> result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (PositioningFor(_profiles.For(context.Player).Style.Kind) is not { } positioning)
            { result.Value = TacticResult.Pass; return; }
        var (player, target, session) = (context.Player, context.Target, context.Session);
        if (positioning.HasShot(player, target, context.Grid))
            { result.Value = TacticResult.Pass; return; }
        if (positioning.SpotToAttackFrom(player, target, context.Grid) is not { } spot || spot == player.Position)
        {
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value}: no place in reach of it to stand ({player.Position.DistanceTo(target.Position):F0} away): giving it up.");
            { result.Value = TacticResult.End("no shot"); return; }
        }

        await Runner.Scope.MarkAsync($"walking into reach of the {session.Name}", cancellationToken).ConfigureAwait(false);
        var before = player.Position;
        await _movement.MoveToAsync(spot, cancellationToken: cancellationToken).ConfigureAwait(false);
        // Not a step nearer, twice: given up (as Approach does).
        if (_player.Player().Position.DistanceTo(before) < 1 && ++session.ApproachFailures >= 2)
        {
            CombatLog.Line(_logger, $"Could not get into reach of {session.Name} ({_player.Player().Position.DistanceTo(target.Position):F0} away): giving it up.");
            { result.Value = TacticResult.End("no shot"); return; }
        }

        session.MovesWithoutAttack++;
        { result.Value = TacticResult.Handled; return; }
    }
}
