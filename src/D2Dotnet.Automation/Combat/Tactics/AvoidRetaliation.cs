using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the rule of Bot.Fight's loop for a monster that throws lightning when hit
// (Bot.Fight.cs), moved verbatim with its comments: first whether a step off can be done at all, then the step.
// Stage 69 (step 10): the ILegacyFight seam retired; the walk is the IStraightWalk's (Bot.Walking.MoveToAsync, the
// WalkMobility's, which the seam forwarded to), the same call.

/// <summary>
/// One that throws lightning when hit (Lightning Enchanted, a scarab's charged bolts): a few steps off first, to 10 or
/// more with a clear shot, at most 3 times a fight; not when it cannot be done.
/// </summary>
public sealed class AvoidRetaliation : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly MonsterQueries _monsters;
    private readonly IStraightWalk _walk;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Steps off a lightning thrower through the walk of <paramref name="walk"/>.</summary>
    /// <param name="monsters">The enemies near her (pinned by others).</param>
    /// <param name="walk">The walk to the spot off it.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    public AvoidRetaliation(MonsterQueries monsters, IStraightWalk walk, IActivityReporter reporter, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _walk, _reporter) = (monsters, walk, reporter);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 800;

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
        var player = context.Player;
        var monster = context.Target;
        var (id, name) = (session.Id, session.Name);
        // One that throws lightning when hit (Lightning Enchanted, a scarab's charged bolts): a few steps off first, to
        // 10 or more with a clear shot, so the bolts its hits let loose spread out before they reach her (at most 3
        // times a fight: the beetles follow).
        // Not when it cannot be done: pinned by others at arm's length, or the last step off did not get her anywhere
        // (the narrow tunnels, monsters on every side: she stepped and stepped and was hit meanwhile): she fights
        // from where she stands instead.
        if (MonsterQueries.ShocksWhenHit(monster) && session.ShockSteps < 3 && player.Position.DistanceTo(monster.Position) < 8
            && (_monsters.Enemies(player.Position, 3).Any(m => m.Id != monster.Id) || session.ShockFrom is { } from && from.DistanceTo(player.Position) < 3))
        {
            Log($"{name} throws lightning when hit, but she cannot get off it ({(session.ShockFrom is null ? "pinned by others" : "the last step got her nowhere")}): fighting from here.");
            session.ShockSteps = 3;
        }

        if (MonsterQueries.ShocksWhenHit(monster) && player.Position.DistanceTo(monster.Position) < 8 && session.ShockSteps < 3
            && context.Grid is var grid
            && grid.FindPathTo(player.Position, p => p.DistanceTo(monster.Position) >= 10 && p.DistanceTo(player.Position) <= 15
                && grid.IsLineClear(p, monster.Position, RangedPositioning.MissileHalfWidth), maxLength: 30) is { Count: > 1 } off)
        {
            session.ShockSteps++;
            session.ShockFrom = player.Position;
            Log($"{name} throws lightning when hit: stepping off to {off[^1]} first ({off[^1].DistanceTo(monster.Position):F0} from it).");
            await Runner.Scope.MarkAsync($"keeping off the line of the {name}'s lightning", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(off[^1], cancellationToken: cancellationToken).ConfigureAwait(false);
            { result.Value = TacticResult.Handled; return; }
        }

        { result.Value = TacticResult.Pass; return; }
    }
}
