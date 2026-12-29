using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the casts that do nothing, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the walk was the seam's (Bot.MoveTo), the time the clock's. Its life
// falling is noted (and the fight put off) on every tick that reaches it, as the old loop did, and passes on.
// Stage 69 (step 10): the ILegacyFight seam retired; the walk is the IStraightWalk's (Bot.Walking.MoveToAsync, the
// WalkMobility's, which the seam forwarded to), the same call.

/// <summary>
/// Eight attacks that did not hurt the target (something the map does not show in the way): to another spot with a
/// clear shot, else a few steps closer. A target being hurt is fought a while longer.
/// </summary>
public sealed class NoDamageReposition : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints (.claude/rules/flow-and-interrupts.md): the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    private readonly MonsterQueries _monsters;
    private readonly IStraightWalk _walk;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;

    /// <summary>Moves when the casts do nothing.</summary>
    /// <param name="monsters">The enemies near them and the target's resistances (for the log).</param>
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


    private const float MissileHalfWidth = RangedPositioning.MissileHalfWidth;

    /// <summary>Whether the ground from a spot to the target stops an attack of the character's that runs along it (<see cref="SkillTableAttack.GroundStops"/>); null: not asked.</summary>
    public Func<MainPlayer, Monster, Point, bool>? GroundStops { get; init; }

    /// <summary>Whether their last shots at the target all ended before it and took nothing off it (<see cref="ShotsInFlight.StoppedShort"/>); null: not asked.</summary>
    public Func<MainPlayer, Monster, bool>? ShotsStopped { get; init; }

    // Casts in a row that hurt nothing before the character moves: fewer where the ground stops another attack of theirs, which a spot beside lets through.
    private const int Useless = 8;
    private const int UselessWithGroundBetween = 3;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var session = context.Session;
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var (id, name) = (session.Id, session.Name);
        // (A line at every twelfth attack on one: 88 on a Crush Biest a step away from them, 54 s, told nothing of why so few hurt it, run3883
        // 23:47:36, 22 December 2026.)
        if (session.Attacks >= session.AttacksTold + 12)
        {
            session.AttacksTold = session.Attacks;
            Log($"{name}: {session.Attacks} attacks in {(_time.GetUtcNow().UtcDateTime - session.Started).TotalSeconds:F0} s and {monster.LifePercent}% of its life left. It is "
                + $"{player.Position.DistanceTo(monster.Position):F1} away at {monster.Position}, mode {monster.Mode} (me {player.Position}), line {(grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth) ? "clear" : "blocked")}, "
                + $"on foot {grid.FindPath(player.Position, monster.Position)?.Count.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "no way"}, resistances fire {_monsters.Resistance(monster, StatId.FireResist)} cold {_monsters.Resistance(monster, StatId.ColdResist)}, "
                + $"right skill {player.RightSkill}.");
        }

        // Casts that do nothing: something the map does not show is in the way (a low stone wall, a fence end).
        // Walk a few steps towards the monster and try again from there.
        if ((monster.LifePercent ?? 100) < session.LastLife)
        {
            (session.LastLife, session.CastsWithoutDamage) = (monster.LifePercent ?? 100, 0);
            // Hurting it: keep at it a while longer (up to a minute and a half in all), not give up at 5%.
            var later = _time.GetUtcNow().UtcDateTime.AddSeconds(6);
            if (later > session.Deadline && later < session.Started.AddSeconds(90) && !session.GoesNowhere(session.LastLife, _time.GetUtcNow().UtcDateTime))
                session.Deadline = later;
        }
        else if (ShotsStopped?.Invoke(player, monster) == true && Elsewhere(context, overTheGround: false) is { } clear)
        {
            Log($"Their shots at {name}, {player.Position.DistanceTo(monster.Position):F0} away at {monster.Position}, all end before it or go past it (me {player.Position}): something is in the way that the map does not show, or they swerve into a wall; to {clear[^1]}.");
            session.CastsWithoutDamage = 0;
            await Steps.MarkAsync($"to another spot: their shots do not get to {session.Said} from here", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(clear[^1], cancellationToken: cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }
        else if (session.CastsWithoutDamage >= UselessWithGroundBetween
            && (session.CastsWithoutDamage >= Useless || GroundStops?.Invoke(player, monster, player.Position) == true && Elsewhere(context, overTheGround: true) is not null) && grid.FindPath(player.Position, monster.Position) is { Count: > 3 } closer)
        {
            var others = _monsters.Enemies(player.Position, 40).ToList();
            Log($"{session.CastsWithoutDamage} attacks did not hurt {name}: moving closer. It is {player.Position.DistanceTo(monster.Position):F1} away at {monster.Position} (me {player.Position}), " +
                $"line {(grid.IsLineClear(player.Position, monster.Position, MissileHalfWidth) ? "clear" : "blocked")}, in the way {MonsterQueries.InTheWay(player.Position, monster, others)?.Class.ToString() ?? "nothing"}, " +
                $"close {string.Join("/", _monsters.Enemies(player.Position, 3).Select(m => m.Class))}, mana {player.GetStat(StatId.Mana)}, right skill {player.RightSkill}, " +
                $"resistances fire {_monsters.Resistance(monster, StatId.FireResist)} cold {_monsters.Resistance(monster, StatId.ColdResist)} lightning {_monsters.Resistance(monster, StatId.LightningResist)}, type {monster.Type}.");
            session.CastsWithoutDamage = 0;
            // Another spot with a clear shot (not this one), else a few steps closer.
            // (One from which those that run along the ground reach it, when there is one.)
            var elsewhere = Elsewhere(context, overTheGround: true) ?? Elsewhere(context, overTheGround: false);
            await Steps.MarkAsync($"to another spot: their casts are not hurting {session.Said}", cancellationToken).ConfigureAwait(false);
            await _walk.MoveToAsync(elsewhere is not null ? elsewhere[^1] : closer[Math.Min(4, closer.Count - 2)], cancellationToken: cancellationToken).ConfigureAwait(false);
            return TacticResult.Handled;
        }

        return TacticResult.Pass;
    }

    private IReadOnlyList<Point>? Elsewhere(FightContext context, bool overTheGround)
    {
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var others = _monsters.Enemies(player.Position, 40).ToList();
        return grid.FindPathTo(player.Position, p =>
            p.DistanceTo(player.Position) >= 3 && p.DistanceTo(monster.Position) is var d && d >= 4 && d <= context.Reach - 2
            && grid.IsLineClear(p, monster.Position, MissileHalfWidth) && MonsterQueries.InTheWay(p, monster, others) is null
            && !(overTheGround && GroundStops?.Invoke(player, monster, p) == true), maxLength: 12) is { Count: > 1 } way ? way : null;
    }
}
