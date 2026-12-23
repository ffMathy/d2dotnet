using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// Shut in by a Bone Prison, no step aside, out of a beam or home gets past the bars: a boss their skill lands on over the bars is struck
/// on, and else the nearest piece is broken before anything else. A character who can teleport is out without it.
/// </summary>
// (Diablo's, the Chaos Sanctuary, 22 December 2026, run3877 22:03:18: caged with the red lightning on them, the character tried to step
// aside and to walk to a portal 3 off beyond the bars, 100% to 38% in two seconds, and left the game with Diablo at 21%.
// Diablo at 3 %, 8 off, two casts from their end: both went at the bars, and the game was left; run3879 22:24:09, the same day.)
public sealed class BreakOut : IFightTactic
{
    private readonly MonsterQueries _monsters;
    private readonly IAttackStrategy _attack;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Breaks the bars with <paramref name="attack"/>.</summary>
    /// <param name="monsters">The pieces round them.</param>
    /// <param name="attack">The class's attack.</param>
    /// <param name="movement">Whether the character can teleport out.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time of the first cast.</param>
    /// <param name="logger">The log lines.</param>
    public BreakOut(MonsterQueries monsters, IAttackStrategy attack, IMovement movement, IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(attack);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _attack, _movement, _reporter, _time) = (monsters, attack, movement, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>
    /// Opens the way out between the bars, true when one was opened just now (null: none): first of all when a boss shuts them in, since the boss's
    /// next blow finds them with no step aside.
    /// </summary>
    public Func<CancellationToken, Task<bool>>? WayOut { get; init; }

    // One try a prison: the bars stand some seconds, and one that did not open is not tried under the blows.
    private static readonly TimeSpan OnePrison = TimeSpan.FromSeconds(10);
    private DateTimeOffset _wayOutTried = DateTimeOffset.MinValue;

    /// <inheritdoc/>
    public int Order => 50;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (session, player) = (context.Session, context.Player);
        if (_monsters.CagedBy(player.Position) is not { } bar || _movement.Can(MobilityKind.Blink))
            return TacticResult.Pass;
        var target = context.Target;
        if (WayOut is { } wayOut && target.Type is MonsterType.Unique or MonsterType.SuperUnique && _time.GetUtcNow() - _wayOutTried > OnePrison)
        {
            _wayOutTried = _time.GetUtcNow();
            await Steps.MarkAsync("a way out between the bars of the Bone Prison", cancellationToken).ConfigureAwait(false);
            if (await wayOut(cancellationToken).ConfigureAwait(false))
                return TacticResult.Handled;
        }

        if (target.Type is MonsterType.Unique or MonsterType.SuperUnique && !_attack.StopsAtFirstHit(player, target) && !_attack.Melees(player, target)
            && player.Position.DistanceTo(target.Position) <= context.Reach && context.Grid.IsLineClear(player.Position, target.Position, RangedPositioning.MissileHalfWidth))
        {
            await Steps.MarkAsync($"over the bars at {session.Said}", cancellationToken).ConfigureAwait(false);
            CombatLog.Line(_logger, $"Shut in by a Bone Prison: over its bars at {session.Name}, {player.Position.DistanceTo(target.Position):F1} off, {target.LifePercent}% of their life left.");
            session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
            await _attack.AttackAsync(player, target, cancellationToken: cancellationToken).ConfigureAwait(false);
            session.Attacks++;
            return TacticResult.Handled;
        }

        await Steps.MarkAsync("breaking out of the Bone Prison", cancellationToken).ConfigureAwait(false);
        CombatLog.Line(_logger, $"Shut in by a Bone Prison: breaking the piece {player.Position.DistanceTo(bar.Position):F1} off, {bar.LifePercent}% of its life left.");
        session.FirstCast ??= (_time.GetUtcNow().UtcDateTime - session.Started).TotalMilliseconds;
        await _attack.AttackAsync(player, bar, cancellationToken: cancellationToken).ConfigureAwait(false);
        session.Attacks++;
        return TacticResult.Handled;
    }
}
