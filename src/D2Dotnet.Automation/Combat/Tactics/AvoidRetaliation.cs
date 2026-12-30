using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the rule of Bot.Fight's loop for a monster that throws lightning when hit
// (Bot.Fight.cs), moved verbatim with its comments: first whether a step off can be done at all, then the step.
// Stage 69 (step 10): the ILegacyFight seam retired; the walk is the IStraightWalk's (Bot.Walking.MoveToAsync, the
// WalkMobility's, which the seam forwarded to), the same call.

/// <summary>
/// One that throws lightning when hit (Lightning Enchanted, a scarab's charged bolts): a few steps off first, to 10 or
/// more with a clear shot, at most 3 times a fight; not from one of a pack, nor when it cannot be done.
/// </summary>
public sealed class AvoidRetaliation : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly IStraightWalk _walk;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Steps off a lightning thrower through the walk of <paramref name="walk"/>.</summary>
    /// <param name="monsters">The enemies near them (pinned by others).</param>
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

    /// <summary>Where their own town portal stands here, for one on foot (null: none known): the step off stays by it where it can.</summary>
    public Func<MainPlayer, Point?>? Portal { get; init; }

    // How far off it the character steps.
    private const int OffBy = 10;

    // From this many others coming with it the step gains nothing: they follow as one, and the next target of them asks for its own steps.
    private const int Pack = 3;

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var player = context.Player;
        var monster = context.Target;
        var (id, name) = (session.Id, session.Name);
        // Not one whose skill does not reach from there: off it, nothing is cast at it. (Tornado, cast from 7: eight steps off to 10 from Korlic in one
        // fight, each walked back from; run4090 12:53:00-12:54:14, 25 December 2026.)
        if (context.Reach < OffBy)
            return TacticResult.Pass;
        // Nor from one of a pack. (Ten Sand Warriors in a tunnel of the Maggot Lair: five steps off in ten seconds, each for the next target, four casts
        // between them, 100 % to 38 % of the life; run4195 23:54:03-23:54:15, 26 December 2026.)
        if (MonsterQueries.ShocksWhenHit(monster) && _monsters.Enemies(player.Position, OffBy + 5).Count(m => m.Id != monster.Id) >= Pack)
            return TacticResult.Pass;

        // One that throws lightning when hit (Lightning Enchanted, a scarab's charged bolts): a few steps off first, to
        // 10 or more with a clear shot, so the bolts its hits let loose spread out before they reach them (at most 3
        // times a fight: the beetles follow).
        // Not when it cannot be done: pinned by others at arm's length, or the last step off did not get them anywhere
        // (the narrow tunnels, monsters on every side: the character stepped and stepped and was hit meanwhile): the character fights
        // from where the character stands instead.
        if (MonsterQueries.ShocksWhenHit(monster) && session.ShockSteps < 3 && player.Position.DistanceTo(monster.Position) < 8
            && (_monsters.Enemies(player.Position, 3).Any(m => m.Id != monster.Id) || session.ShockFrom is { } from && from.DistanceTo(player.Position) < 3))
        {
            Log($"{name} throws lightning when hit, but the character cannot get off it ({(session.ShockFrom is null ? "pinned by others" : "the last step got them nowhere")}): fighting from here.");
            session.ShockSteps = 3;
        }

        if (MonsterQueries.ShocksWhenHit(monster) && player.Position.DistanceTo(monster.Position) < 8 && session.ShockSteps < 3
            && ((ByOwnPortal.Spots(Portal?.Invoke(player), player.Position) is { } byPortal ? Off(byPortal) : null) ?? Off(_ => true)) is { Count: > 1 } off)
        {
            session.ShockSteps++;
            session.ShockFrom = player.Position;
            Log($"{name} throws lightning when hit: stepping off to {off[^1]} first ({off[^1].DistanceTo(monster.Position):F0} from it).");
            await Steps.MarkAsync($"keeping off the line of {session.Said}'s lightning", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(off[^1], cancellationToken: cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        return TacticResult.Pass;

        IReadOnlyList<Point>? Off(Func<Point, bool> there) => context.Grid.FindPathTo(player.Position, p => p.DistanceTo(monster.Position) >= OffBy && p.DistanceTo(player.Position) <= 15
            && there(p) && context.Grid.IsLineClear(p, monster.Position, RangedPositioning.MissileHalfWidth), maxLength: 30) is { Count: > 1 } way ? way : null;
    }
}
