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
public sealed class ClearLine : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly MonsterQueries _monsters;
    private readonly RangedPositioning _positioning;
    private readonly IAttackStrategy _attack;
    private readonly IStraightWalk _walk;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Clears the line to the target.</summary>
    /// <param name="monsters">The enemies near her, and the one in the way.</param>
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

    /// <inheritdoc/>
    public int Order => 1400;

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => Routines.Do("", cancellationToken => TryCore(context, result, cancellationToken));

    private async Task TryCore(FightContext context, StrongBox<TacticResult> result, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster) = (context.Player, context.Target);
        var (id, name) = (session.Id, session.Name);
        // Another monster in the line (Blood Raven's zombies, a shaman's Fallen): a bolt would hit it instead. Step
        // to where the line is free; with no such place near, or after a few tries, clear the way by hitting the
        // one in front.
        // (Only for a target that matters more than the one in front, or when that one takes no harm from her: one plain
        // monster is as good as the next. In the Chaos Sanctuary, 2026-12-14, she stepped about 15 times in 80 s for a
        // line past one plain monster to another behind it, not casting, the pack closing in.)
        if (_attack.StopsAtFirstHit(player, monster)
            && _monsters.Enemies(player.Position, 40).ToList() is var around
            && MonsterQueries.InTheWay(player.Position, monster, around) is { } blocker)
        {
            if (session.Repositions < 4 && (Matters(monster) && !Matters(blocker) || _monsters.IsImmune(player, blocker)) && _positioning.WayToClearShot(context.Grid, monster, around, context.Reach - 1) is { Count: > 1 } way)
            {
                session.Repositions++;
                Log($"{blocker.Class} is in the way of {name}: moving {way.Count - 1} steps for a clear shot.");
                await Runner.Scope.MarkAsync($"past the one in the way to the {name}", cancellationToken).ConfigureAwait(false);
                await _walk.MoveToAsync(way[Math.Min(8, way.Count - 1)], cancellationToken: cancellationToken).ConfigureAwait(false);
                { result.Value = TacticResult.Handled; return; }
            }

            // (Never one that none of her attacks hurts: the Chaos Sanctuary, 2026-12-14 12:10:01, the staff at a Doom Knight, 3 s
            // in the middle of his pack, 69% life to 58%. Another target, or on.)
            if (_monsters.IsImmune(player, blocker))
                { result.Value = TacticResult.End("one she cannot hurt in the way"); return; }

            session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
            await _attack.AttackAsync(player, blocker, cancellationToken: cancellationToken).ConfigureAwait(false);
            session.Attacks++;
            { result.Value = TacticResult.Handled; return; }
        }

        { result.Value = TacticResult.Pass; return; }
    }

    private bool Matters(Monster monster) =>
        monster.Type is MonsterType.Unique or MonsterType.SuperUnique or MonsterType.Champion || _monsters.IsSummoner(monster);
}
