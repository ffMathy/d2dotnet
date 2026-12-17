using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of docs/architecture.md: the casts that do nothing, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the walk was the seam's (Bot.MoveTo), the time the clock's. Its life
// falling is noted (and the fight put off) on every tick that reaches it, as the old loop did, and passes on.
// Stage 69 (step 10): the ILegacyFight seam retired; the walk is the IStraightWalk's (Bot.Walking.MoveToAsync, the
// WalkMobility's, which the seam forwarded to), the same call.

/// <summary>
/// Eight attacks that did not hurt the target (something the map does not show in the way): to another spot with a
/// clear shot, else a few steps closer. A target being hurt is fought a while longer.
/// </summary>
public sealed class NoDamageReposition : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly MonsterQueries _monsters;
    private readonly IStraightWalk _walk;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Moves when the casts do nothing.</summary>
    /// <param name="monsters">The enemies near her and the target's resistances (for the log).</param>
    /// <param name="walk">The walk.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The fight's deadline put off.</param>
    /// <param name="logger">The log lines.</param>
    public NoDamageReposition(MonsterQueries monsters, IStraightWalk walk, IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _walk, _reporter, _time) = (monsters, walk, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1500;

    private void Log(string line) => CombatLog.Line(_logger, line);

    private const int CastRange = RangedPositioning.CastRange;

    private const float MissileHalfWidth = RangedPositioning.MissileHalfWidth;

    /// <inheritdoc/>
    public ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default) =>
        TacticTries.RunAsync(this, context, Runner, cancellationToken);

    /// <inheritdoc/>
    public Routine Try(FightContext context, StrongBox<TacticResult> result) => cancellationToken => TryCore(context, result, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> TryCore(FightContext context, StrongBox<TacticResult> result, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var (id, name) = (session.Id, session.Name);
        // Casts that do nothing: something the map does not show is in the way (a low stone wall, a fence end).
        // Walk a few steps towards the monster and try again from there.
        if ((monster.LifePercent ?? 100) < session.LastLife)
        {
            (session.LastLife, session.CastsWithoutDamage) = (monster.LifePercent ?? 100, 0);
            // Hurting it: keep at it a while longer (up to a minute and a half in all), not give up at 5%.
            var later = _time.GetUtcNow().UtcDateTime.AddSeconds(6);
            if (later > session.Deadline && later < session.Started.AddSeconds(90))
                session.Deadline = later;
        }
        else if (session.CastsWithoutDamage >= 8 && grid.FindPath(player.Position, monster.Position) is { Count: > 3 } closer)
        {
            var others = _monsters.Enemies(player.Position, 40).ToList();
            Log($"{session.CastsWithoutDamage} attacks did not hurt {name}: moving closer. It is {player.Position.DistanceTo(monster.Position):F1} away at {monster.Position} (me {player.Position}), " +
                $"line {(grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth) ? "clear" : "blocked")}, in the way {MonsterQueries.InTheWay(player.Position, monster, others)?.Class.ToString() ?? "nothing"}, " +
                $"close {string.Join("/", _monsters.Enemies(player.Position, 3).Select(m => m.Class))}, mana {player.GetStat(StatId.Mana)}, right skill {player.RightSkill}, " +
                $"resistances fire {_monsters.Resistance(monster, StatId.FireResist)} cold {_monsters.Resistance(monster, StatId.ColdResist)} lightning {_monsters.Resistance(monster, StatId.LightningResist)}, type {monster.Type}.");
            session.CastsWithoutDamage = 0;
            // Another spot with a clear shot (not this one), else a few steps closer.
            var here = player.Position;
            var elsewhere = grid.FindPathTo(here, p =>
                p.DistanceTo(here) >= 3 && p.DistanceTo(monster.Position) is var d && d >= 4 && d <= CastRange - 2
                && grid.IsLineClear(p, monster.Position, MissileHalfWidth) && MonsterQueries.InTheWay(p, monster, others) is null, maxLength: 12);
            yield return new RoutineMark($"to another spot: her casts are not hurting the {name}");
            await _walk.MoveToAsync(elsewhere is { Count: > 1 } ? elsewhere[^1] : closer[Math.Min(4, closer.Count - 2)], cancellationToken: cancellationToken).ConfigureAwait(false);
            { result.Value = TacticResult.Handled; yield break; }
        }

        { result.Value = TacticResult.Pass; yield break; }
    }
}
