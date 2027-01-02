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

    /// <summary>The time, for steps to where hammers come to more of a pack, one in a while (null: none are taken).</summary>
    public TimeProvider? Time { get; init; }

    /// <summary>Their own town portal standing in the level of a character on foot (null: none): a step to where hammers come to more of a pack stays by it, as every step aside does.</summary>
    public Func<D2Dotnet.Game.MainPlayer, Point?>? Portal { get; init; }

    private DateTimeOffset _steppedForMore;

    // What was foreseen of the hammers from one place, to be told beside what came of it.
    private (DateTimeOffset Since, Point From, int Hit, bool Stepped, IReadOnlyList<D2Dotnet.Game.Monster> Pack)? _foreseen;

    // How long the hammers from one place are given before it is counted whom they hurt.
    private static readonly TimeSpan Counted = TimeSpan.FromSeconds(1.5);

    // Two seconds of standing in a place are told: how many of those about its hammers were to come to, and how many were hurt.
    private void Tell(FightContext context, MonsterQueries monsters, DateTimeOffset now, IReadOnlyList<D2Dotnet.Game.Monster> pack)
    {
        var player = context.Player;
        if (_foreseen is { } was)
        {
            if (now - was.Since < Counted && player.Position == was.From)
                return;
            _foreseen = null;
            // (Left before its hammers had flown, or found again in another fight: nothing to count.)
            if (now - was.Since >= Counted && now - was.Since < 2 * Counted && player.Position == was.From)
            {
                var still = monsters.Enemies(player.Position, 3 * PackWithin).ToDictionary(m => m.Id);
                var (hurt, gone) = (was.Pack.Count(m => still.TryGetValue(m.Id, out var it) && it.LifePercent < m.LifePercent), was.Pack.Count(m => !still.ContainsKey(m.Id)));
                CombatLog.Line(_logger, $"Hammers from {was.From.X},{was.From.Y}{(was.Stepped ? ", stepped to" : "")}: to come to {was.Hit} of {was.Pack.Count}; {hurt} hurt and {gone} gone {(now - was.Since).TotalSeconds:F1} s on.");
            }
        }

        if (pack.Count >= 2)
            _foreseen = (now, player.Position, _hammers.WorthOf(player.Position, context.Grid, pack).Hit, now - _steppedForMore < Counted, pack);
    }

    // Those within so far are the pack the hammers' place is looked for.
    private const int PackWithin = 10;

    /// <summary>Whether a few steps bring the character's hammers to clearly more of those about, or sooner, than from where they stand.</summary>
    /// <param name="context">The fight.</param>
    public bool StepsForMore(FightContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        return ForMore(context) is not null;
    }

    // (One step, and then hammers from there until those about have moved: no dance round a pack.)
    private HammerPositioning.Place? ForMore(FightContext context)
    {
        var player = context.Player;
        if (_monsters is null || Time is null || PositioningFor(_profiles.For(player).Style.Kind) is not HammerPositioning)
            return null;
        var pack = _monsters.Enemies(player.Position, PackWithin).Where(m => !_monsters.IsImmune(player, m) && !_monsters.IsEgg(m) && context.Grid.IsLineClear(player.Position, m.Position)).ToList();
        Tell(context, _monsters, Time.GetUtcNow(), pack);
        if (pack.Count < 2 || Time.GetUtcNow() - _steppedForMore < TimeSpan.FromSeconds(HammerPositioning.StaysGood))
            return null;
        var bursts = pack.Where(_monsters.ExplodesOnDeath).ToList();
        // (Four steps to where the hammers came to three of five champion Blood Lords: their portal 14 off, and the game left at 48 % of their life, 666 a second; run4698 17:12:28.)
        var byPortal = ByOwnPortal.Spots(Portal?.Invoke(player), player.Position) is { } by && by(player.Position) ? by : null;
        return _hammers.BetterPlace(player.Position, context.Grid, pack, p => context.Session.BlockedSpots.Any(b => b.DistanceTo(p) < 2) || byPortal is not null && !byPortal(p)
            // (Nor up to one that blows up as it dies.)
            || bursts.Any(m => m.Position.DistanceTo(p) is < 4 and var off && off < m.Position.DistanceTo(player.Position)));
    }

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
        if (ForMore(context) is { } more && Time is { } time)
        {
            await Steps.MarkAsync("to where the hammers come to more of them", cancellationToken).ConfigureAwait(false);
            var from = player.Position;
            await _movement.MoveAsync(new MoveRequest(more.Way[^1]) { OnFootFirst = true, Quick = true, Straight = true, OnTheSpot = true }, cancellationToken).ConfigureAwait(false);
            _steppedForMore = time.GetUtcNow();
            var got = _player.Player().Position;
            CombatLog.Line(_logger, $"To where the hammers come to {more.Hit} of those about, and sooner, instead of {more.HitHere} (worth {more.Worth:F1}, here {more.WorthHere:F1}): "
                + $"{more.Way.Count - 1} steps, {got.DistanceTo(more.Way[^1]):F1} from it now ({from.X},{from.Y} to {more.Way[^1].X},{more.Way[^1].Y}, at {got.X},{got.Y}).");
            if (got.DistanceTo(from) < 1)
                session.BlockedSpots.Add(more.Way[^1]);
            session.MovesWithoutAttack++;
            return TacticResult.Handled;
        }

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
        await _movement.MoveAsync(new MoveRequest(way[Math.Min(StepsAtOnce, way.Count - 1)])
            {
                OnFootFirst = true, Quick = true, Straight = true, OnTheSpot = positioning is HammerPositioning && way.Count - 1 <= StepsAtOnce,
            }, cancellationToken).ConfigureAwait(false);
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
