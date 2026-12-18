using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 35 of the architecture's migration: the boss's rule of Bot.Fight's loop (Bot.Fight.cs), moved verbatim with its
// comments; the move is the IMovement's (stage 29).

/// <summary>A boss within 7, or one that comes that near within two of her casts: away from it before anything else, up to 40 times a fight.</summary>
public sealed class BossKite : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs the tactic when it is not nested in a fight's routine: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IActivityReporter _reporter;
    private readonly ILogger _logger;

    /// <summary>Moves away from a boss through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies near her.</param>
    /// <param name="movement">The move away: a teleport far off, else a walk.</param>
    /// <param name="player">Her, read afresh at a safe point (the heartbeat's guards checking each read).</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="logger">The log lines.</param>
    /// <param name="casts">Where a cast reaches in the window, if known: only landings it does reach.</param>
    public BossKite(MonsterQueries monsters, IMovement movement, HeartbeatPlayer player, IActivityReporter reporter, ILogger? logger = null, TeleportPlanner? casts = null)
    {
        _casts = casts;
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _movement, _player, _reporter) = (monsters, movement, player, reporter);
        _logger = logger ?? NullLogger.Instance;
    }

    private readonly TeleportPlanner? _casts;

    // How near a boss may stand: the 7 of the first rule (Andariel), what a melee boss swings from and a little.
    private const int NearestStand = 7;

    /// <summary>Where she has been, if noted: a landing back there before one on new ground.</summary>
    public WalkedGround? Walked { get; init; }

    /// <inheritdoc/>
    public int Order => 600;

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
        var (id, name) = (session.Id, session.Name);
        // A boss within 7 (Andariel), or one that comes that near before she is away: the cast she is in and the teleport
        // after it, two casts (Hephasto in Hell: 86 % to 41 % of her life in 2 s beside the Hellforge; asked one cast ahead,
        // he walked from 17 to 3 while her teleport waited for her cast to end, run3513, 11:17:48). Away from it before
        // anything else (the rules below would stand and trade blows beside it), to a few steps past that reach with a clear
        // line back at it (at least 11), else anywhere that far; never further than she shoots from. A boss that reaches
        // further than that in two casts is not run from early: she could only flee it, never shoot (a fast Jungle Hunter
        // fled from at 20 every half second, run3511, 11:03), so it counts within 7 only, as before.
        var casts = 2 * player.CastingFrames / 25.0;
        const int keepBeyond = 3;
        var farthest = context.Reach - 2;
        double Reach(Monster b) => NearestStand + _monsters.Comes(b, casts) is var r && r + keepBeyond <= farthest ? r : NearestStand;
        double Keep(Monster b) => Math.Clamp(Reach(b) + keepBeyond, 11, farthest);
        if (session.BossKites < 40
            && _monsters.Enemies(player.Position, 30).Where(m => m.Type is MonsterType.Unique or MonsterType.SuperUnique
                && player.Position.DistanceTo(m.Position) <= Reach(m)).ToList() is { Count: > 0 } bosses
            && _monsters.Enemies(player.Position, 30).ToList() is var all
            && context.Grid is var grid
            && (grid.FindPathTo(player.Position, p => all.All(m => p.DistanceTo(m.Position) >= (bosses.FirstOrDefault(b => b.Id == m.Id) is { } b ? Keep(b) : 6))
                    && grid.IsLineClear(p, bosses[0].Position, RangedPositioning.MissileHalfWidth), maxLength: 24)
                ?? grid.FindPathTo(player.Position, p => bosses.All(b => p.DistanceTo(b.Position) >= Keep(b)), maxLength: 30)) is { Count: > 1 } escape)
        {
            session.BossKites++;
            // With Teleport (Duriel outruns her, his aura slowing her): far off in one cast, 16 or more from the
            // boss with a clear line back at it, else where the walk would have gone.
            // Back where she came from first, clear of the others too: what lies ahead is not seen yet. (2026-12-14, 09:06:39:
            // from the Chaos Sanctuary's entrance she hopped 70 steps into it, away from its first unique.)
            bool Far(Point p) => bosses.All(b => p.DistanceTo(b.Position) >= Math.Clamp(Keep(b) + 5, Math.Min(16, context.Reach), context.Reach))
                && p.DistanceTo(player.Position) <= 24 && (_casts?.Reaches(player.Position, p) ?? true) && grid.IsLineClear(p, bosses[0].Position, RangedPositioning.MissileHalfWidth);
            var here = Walked?.Since(player.Area, player.Position) ?? int.MaxValue;
            var far = (Walked is null ? null : grid.FindPathTo(player.Position, p => Far(p) && all.All(m => p.DistanceTo(m.Position) >= 10) && Walked.Since(player.Area, p) <= here, maxLength: 40))
                ?? grid.FindPathTo(player.Position, Far, maxLength: 40);
            var to = far is { Count: > 1 } ? far[^1] : escape[^1];
            // (Stage 29 of the architecture's migration: IMovement.Move, a teleport to the far spot with the fight's mana too
            // (not quick), else a straight run to the near one; the walking line and step said before the walk.)
            void Said(bool teleported) =>
                Log($"{bosses[0].Class} at {player.Position.DistanceTo(bosses[0].Position):0.#}: {(teleported ? "teleported" : "walking")} to {to}, {to.DistanceTo(bosses[0].Position):0.#} from it (mana {_player.Player().GetStat(StatId.Mana)}).");
            await Runner.Scope.MarkAsync($"away from the boss, fighting the {name}", cancellationToken).ConfigureAwait(false);
            var moved = await _movement.MoveAsync(new MoveRequest(escape[^1])
            {
                CastTo = to, Fleeing = true, Quick = false,
                Trying = m =>
                {
                    if (m.Kind == MobilityKind.Walk)
                        Said(teleported: false);
                },
            }, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (moved == MobilityKind.Blink)
                Said(teleported: true);

            { result.Value = TacticResult.Handled; return; }
        }

        { result.Value = TacticResult.Pass; return; }
    }
}
