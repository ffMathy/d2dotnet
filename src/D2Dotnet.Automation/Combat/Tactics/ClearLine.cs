using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: another monster in the line, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the attack and whether it stops at the first hit are the
// IAttackStrategy's, the way to a clear shot RangedPositioning's, the walk then the seam's (Bot.MoveTo), the time the clock's.
// Stage 69 (step 10): the ILegacyFight seam retired; the walk is the IStraightWalk's (Bot.Walking.MoveToAsync, the
// WalkMobility's, which the seam forwarded to), the same call.

/// <summary>
/// Another monster in the line of an attack that stops at the first hit: to where the line is free (4 times a fight),
/// else the one in front hit.
/// </summary>
public sealed class ClearLine : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly RangedPositioning _positioning;
    private readonly IAttackStrategy _attack;
    private readonly IStraightWalk _walk;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Clears the line to the target.</summary>
    /// <param name="monsters">The enemies near them, and the one in the way.</param>
    /// <param name="positioning">The way to a clear shot.</param>
    /// <param name="attack">The class's attack (and whether it stops at the first hit).</param>
    /// <param name="walk">The walk.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time of the first cast.</param>
    /// <param name="logger">The log lines.</param>
    public ClearLine(MonsterQueries monsters, RangedPositioning positioning, IAttackStrategy attack, IStraightWalk walk, IActivityReporter reporter,
        IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(positioning);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _positioning, _attack, _walk, _reporter, _time) = (monsters, positioning, attack, walk, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Hops past one that cannot be hurt when it is close (null: walked past).</summary>
    public IMovement? Movement { get; init; }

    /// <summary>Which landings a cast reaches (null: any).</summary>
    public TeleportPlanner? Casts { get; init; }

    /// <summary>Whether a hop is dear for the character now (<see cref="SkillMana.IsDearHop"/>): walked then (null: never).</summary>
    public Func<MainPlayer, bool>? HopIsDear { get; init; }

    // One that cannot be hurt is hopped away from within this of the character: it is beside them by the end of a walk of a few steps.
    private const int Beside = 14;

    /// <inheritdoc/>
    public int Order => 1400;

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        var (id, name) = (session.Id, session.Name);
        // Another monster in the line (Blood Raven's zombies, a shaman's Fallen): a bolt would hit it instead. Step
        // to where the line is free; with no such place near, or after a few tries, clear the way by hitting the
        // one in front.
        // (Only for a target that matters more than the one in front, or when that one takes no harm from them: one plain
        // monster is as good as the next. In the Chaos Sanctuary, 2026-12-14, the character stepped about 15 times in 80 s for a
        // line past one plain monster to another behind it, not casting, the pack closing in.)
        // (Nor round one that is itself on the move: by the end of the walk it is elsewhere, and another in the way. Of 50 such walks on 24 December 2026
        // half ended with one in the way again; the Infector of Souls's running guards took 1.4 s of a fight's 6 so, run4005 14:24:53.)
        if (_attack.StopsAtFirstHit(player, monster)
            && _monsters.Enemies(player.Position, 40).Concat(_monsters.ConjuredWalls(player.Position, 40)).ToList() is var around
            && MonsterQueries.InTheWay(player.Position, monster, around) is { } blocker)
        {
            // Close to one that cannot be hurt, a hop to a free line clear of them all, not steps beside it. (Five walks of 2 to 4 steps round one Doom
            // Knight in 1.2 s, not a shot, 57 % to 28 % life and out of the game with every seal open; run4040 23:51:40-23:51:42, 24 December 2026.)
            if (session.Repositions < 4 && Movement is { } movement && HopIsDear?.Invoke(player) != true && _monsters.IsImmune(player, blocker)
                && blocker.Position.DistanceTo(player.Position) <= Beside
                && movement.Can(MobilityKind.Blink, new MoveContext(player))
                && OutOfThePack.LandingAhead(context.Grid, player, [.. _monsters.Enemies(player.Position, 45)], _monsters,
                    p => Casts?.Reaches(player.Position, p) != false && p.DistanceTo(monster.Position) <= context.Reach
                        && context.Grid.IsLineClear(p, monster.Position, RangedPositioning.MissileHalfWidth) && MonsterQueries.InTheWay(p, monster, around) is null) is { } landing)
            {
                session.Repositions++;
                await Steps.MarkAsync($"hopping past the one in the way to {session.Said}", cancellationToken).ConfigureAwait(false);
                if (await movement.MoveAsync(new MoveRequest(landing) { CastTo = landing, Quick = true, Only = MobilityKind.Blink }, cancellationToken)
                        .ConfigureAwait(false) == MobilityKind.Blink)
                {
                    Log($"{blocker.Class} is in the way of {name}, and none of their skills hurts it: hopped to {landing} for a clear shot, {landing.DistanceTo(monster.Position):0} from the {name}.");
                    return TacticResult.Handled;
                }
            }

            if (session.Repositions < 4 && (Matters(monster) && !Matters(blocker) && !MonsterQueries.OnTheMove(blocker) || _monsters.IsImmune(player, blocker)) && _positioning.WayToClearShot(context.Grid, monster, around, context.Reach - 1) is { Count: > 1 } way)
            {
                session.Repositions++;
                Log($"{blocker.Class} is in the way of {name}: moving {way.Count - 1} steps for a clear shot.");
                await Steps.MarkAsync($"past the one in the way to {session.Said}", cancellationToken).ConfigureAwait(false);
                await _walk.MoveToAsync(way[Math.Min(8, way.Count - 1)], cancellationToken: cancellationToken).ConfigureAwait(false);
                return TacticResult.Handled;
            }

            // (Never one that none of their attacks hurts: the Chaos Sanctuary, 2026-12-14 12:10:01, the staff at a Doom Knight, 3 s
            // in the middle of their pack, 69% life to 58%. Another target, or on.)
            if (_monsters.IsImmune(player, blocker))
                return TacticResult.End("one the character cannot hurt in the way");

            session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
            await _attack.AttackAsync(player, blocker, cancellationToken: cancellationToken).ConfigureAwait(false);
            session.Attacks++;
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }

    private bool Matters(Monster monster) =>
        monster.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion || _monsters.IsSummoner(monster);
}
