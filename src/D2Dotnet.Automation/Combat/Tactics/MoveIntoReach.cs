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
public sealed class MoveIntoReach : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>The monsters' widths, for a place whose hammers come to this one (null: each as wide as most are).</summary>
    public MonsterQueries? Monsters
    {
        init => (_monsters, _hammers) = (value, value is null ? new HammerPositioning() : new HammerPositioning { Within = value.HitWithin, Room = value.RoomBeside });
    }

    private readonly MonsterQueries? _monsters;

    private readonly ICharacterProfileProvider _profiles;
    private readonly MeleePositioning _melee;
    private readonly HammerPositioning _hammers;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Walks through <paramref name="movement"/> to the spot of their style's positioning.</summary>
    /// <param name="movement">The walk (or a hop, the movement's choice).</param>
    /// <param name="player">Them, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="profiles">Their style (the built-in profiles when none is given).</param>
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

    /// <summary>The positioning of <paramref name="kind"/>: melee or the hammers' (null for the others: a ranged build's tactics place them).</summary>
    public IPositioning? PositioningFor(CombatKind kind) => kind switch
    {
        CombatKind.Melee => _melee,
        CombatKind.Stationary => _hammers,
        _ => null,
    };

    // A spot as near as this is walked to round a corner or two (as Approach's), and so many steps of the way before the next look.
    private const int NearBy = 15, StepsAtOnce = 8;

    // How often a build that has to stand just so walks round one target before an attack.
    private const int WalksRoundIt = 2;

    // So many attacks in a row from one place, two or three hammers each, and nothing off its life: another place is taken.
    // (A Rock Worm Egg two west and two north, on the hammers' way by the map and by the hammers followed in the game's memory: 45 of them in 23 s and not one hurt it, while fifteen came
    // up; run4649 03:30:15-03:30:38. A Sand Maggot Egg at the same side, 14 hammers, then dead in 5 s from another; run4646 02:54:32-02:54:50, 2 January 2027.)
    private const int InVain = 4;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (PositioningFor(_profiles.For(context.Player).Style.Kind) is not { } positioning)
            return TacticResult.Pass;
        var (player, target, session) = (context.Player, context.Target, context.Session);
        if (positioning is HammerPositioning && session.CastsWithoutDamage >= InVain && session.VainSpots.Add(player.Position))
        {
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value}: {session.CastsWithoutDamage} attacks from {player.Position} took nothing off it, {target.Position.X - player.Position.X},{target.Position.Y - player.Position.Y} from them: another place.");
            session.BlockedSpots.Add(player.Position);
            (session.CastsWithoutDamage, session.MovesWithoutAttack) = (0, 0);
        }

        var vain = session.VainSpots.Contains(player.Position);
        if (!vain && positioning.HasShot(player, target, context.Grid))
            return TacticResult.Pass;
        // A target near them that moves as they do is not danced round: two walks, then the hammers all the same, which come round wider.
        // Nor one no spot is left for. (Witch Doctor Endugu 2 off, given up at 59 % of its life, run3960 22:49:25.) A spot whose way is blocked is
        // left out, and another tried after the next attack. (One blocked step, and they stood 1.4 off the hammers' way for the rest of two
        // fights with an Abyss Knight, 20 hammers and not one hit: run3963 23:36:34-56.)
        var beside = positioning is HammerPositioning && HammerPositioning.IsNear(player.Position, target.Position, context.Grid);
        // (Nor one in the body of any of them: a step to where a Sand Warrior stood, again and again; run4637 01:00:16, 2 January 2027.)
        IReadOnlyCollection<D2Dotnet.Game.Monster> about = positioning is HammerPositioning && _monsters is not null ? [target, .. _monsters.Enemies(player.Position, NearBy).Where(m => m.Id != target.Id)] : [target];
        var hammersSpot = beside && session.MovesWithoutAttack < WalksRoundIt ? _hammers.SpotToAttackFrom(player, target, context.Grid, session.BlockedSpots, about) : null;
        if (beside && hammersSpot is null)
            return vain && session.MovesWithoutAttack < WalksRoundIt ? TacticResult.End("not hurt from here") : TacticResult.Pass;
        // Two walks that moved them nowhere (here or in Approach): once, no third walk but the swing, which walks in itself with the
        // target hovered, the game's own pathing round what blocks them. (Approach handed over to the swing, and this walk failed
        // again first and gave the target up before a swing: a Siege Beast and Imps 3 to 5 off, run3710 17:43-17:49.)
        if (!beside && session.ApproachFailures == 2)
        {
            session.ApproachFailures++;
            return TacticResult.Pass;
        }

        // (Nor is a spot walked to again whose way was blocked, for one a step further off: the same spot behind a pack of Vile Hunters clicked for half
        // a second a time, 14 s of the fight round it, and hardly a hammer thrown; run4629 22:46:20-22:46:34, 1 January 2027.)
        var place = hammersSpot ?? (positioning is HammerPositioning
            ? _hammers.SpotToAttackFrom(player, target, context.Grid, session.BlockedSpots, about)
            : positioning.SpotToAttackFrom(player, target, context.Grid));
        if (place is not { } spot || spot == player.Position)
        {
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value}: no place in reach of it to stand ({player.Position.DistanceTo(target.Position):F0} away): giving it up.");
            return TacticResult.End("no shot");
        }

        // Only a short way, and a few steps of it at a time: the target moves. (An Unraveler 19 off behind the tomb's wall: walked all the
        // way round to where it had stood, 42 s to and fro past others and no blow struck; run3954 21:32:42-21:33:25, 23 December 2026.)
        if (Movement.ShortWalk.To(context.Grid, player.Position, spot, Math.Max(NearBy, player.Position.DistanceTo(spot))) is not { } way)
        {
            // (A shaman 1 off beside a jungle stream, left alone for the way round it: run3960 22:51:06.)
            if (beside)
                return TacticResult.Pass;
            CombatLog.Line(_logger, $"{session.Name} {session.Id.Value}: too long a way round to it, though only {player.Position.DistanceTo(target.Position):F0} off: left for now.");
            return TacticResult.End("no shot");
        }

        await Steps.MarkAsync($"walking into reach of {session.Said}", cancellationToken).ConfigureAwait(false);
        var before = player.Position;
        await _movement.MoveAsync(new MoveRequest(way[Math.Min(StepsAtOnce, way.Count - 1)]) { OnFootFirst = true, Quick = true, Straight = true }, cancellationToken).ConfigureAwait(false);
        if (beside && _player.Player().Position.DistanceTo(before) < 1)
        {
            session.BlockedSpots.Add(spot);
            session.MovesWithoutAttack++;
            return TacticResult.Handled;
        }

        if (positioning is HammerPositioning && _player.Player().Position.DistanceTo(before) < 1)
            session.BlockedSpots.Add(spot);

        // Not a step nearer, twice: given up (as Approach does).
        if (_player.Player().Position.DistanceTo(before) < 1 && ++session.ApproachFailures == 2)
        {
            CombatLog.Line(_logger, $"The walk into reach of {session.Name} is blocked: swinging at it instead, the game walking in.");
            session.ApproachFailures++;
            return TacticResult.Pass;
        }

        if (_player.Player().Position.DistanceTo(before) < 1 && session.ApproachFailures > 2)
        {
            CombatLog.Line(_logger, $"Could not get into reach of {session.Name} ({_player.Player().Position.DistanceTo(target.Position):F0} away): giving it up.");
            return TacticResult.End("no shot");
        }

        session.MovesWithoutAttack++;
        return TacticResult.Handled;
    }
}
