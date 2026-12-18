using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of the architecture's migration: the wall between them, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the closed door the DoorOnLine found (and could not try) is the
// tick's (FightContext.ClosedDoor), the move the IMovement's (stage 29), the teleport's hop the planner's options.

/// <summary>
/// A wall (or a closed door) between her and the target: to the nearest spot with a clear shot, else round the wall
/// towards it, never into a crowd.
/// </summary>
public sealed class LineOfSight : IFightTacticSteps
{
    private RoutineRunner? _runner;

    /// <summary>Runs <see cref="Try"/> when the tactic is tried on its own: the one runner from dependency injection; left unset, one with the reporter.</summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(_reporter); init => _runner = value; }

    private readonly MonsterQueries _monsters;
    private readonly RangedPositioning _positioning;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly int _teleportHop;
    private readonly ILogger _logger;

    /// <summary>Moves for a shot past a wall through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies near her and where the walk leads.</param>
    /// <param name="positioning">The way to a clear shot.</param>
    /// <param name="movement">The walk, else a quick teleport.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="teleportHop">How far one teleport goes along a path, in steps (the planner's <c>TeleportOptions.Hop</c>).</param>
    /// <param name="logger">The log lines.</param>
    public LineOfSight(MonsterQueries monsters, RangedPositioning positioning, IMovement movement, IActivityReporter reporter, int teleportHop,
        ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(positioning);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        (_monsters, _positioning, _movement, _reporter, _teleportHop) = (monsters, positioning, movement, reporter, teleportHop);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1100;

    /// <summary>The ground a fight holds: while held, no move round a wall leaves it. Null: never held.</summary>
    public HeldGround? Ground { get; init; }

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
        var (player, monster, grid) = (context.Player, context.Target, context.Grid);
        var (id, name) = (session.Id, session.Name);
        var closedDoor = context.ClosedDoor;
        // A wall between them: to the nearest spot with a clear shot from a distance, not up to the monster (in
        // cluttered ground the line only clears right next to it); with none near, round the wall towards it.
        // After a few such moves without a cast (the wide check too strict among rocks and bushes), the thin line
        // is enough.
        var blocked = closedDoor is not null || (session.MovesWithoutAttack < 4
            ? !grid.IsLineClear(player.Position, monster.Position, RangedPositioning.MissileHalfWidth)
            : !grid.IsLineClear(player.Position, monster.Position));
        if (!blocked)
            { result.Value = TacticResult.Pass; return; }

        // The ground held (HeldGround): no move off it for a shot; the cast goes from here, or the fight's own give-up ends it.
        if (Ground?.Now is not null)
            { result.Value = TacticResult.Pass; return; }

        session.MovesWithoutAttack++;
        if (session.MovesWithoutAttack <= 4 && _positioning.WayToClearShot(grid, monster, _monsters.Enemies(player.Position, 40).ToList(), context.Reach - 1) is { Count: > 1 } shot)
        {
            await Runner.Scope.MarkAsync($"to a clear shot at the {name}", cancellationToken).ConfigureAwait(false);
            // Walked, else (held behind a tomb pillar: moves that never moved her, 11 s standing) teleported
            // straight to the spot with the shot.
            // (Stage 29 of the architecture's migration: IMovement.Move, the straight run first, then a quick teleport.)
            if ((await _movement.MoveAsync(new MoveRequest(shot[Math.Min(8, shot.Count - 1)]) { CastTo = shot[^1], OnFootFirst = true, Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false))
                == MobilityKind.Blink)
                Log($"Could not walk to a clear shot at {name}: teleported to {shot[^1]}.");
            { result.Value = TacticResult.Handled; return; }
        }

        if (grid.FindPath(player.Position, monster.Position) is not { Count: > 1 } path)
        {
            { result.Value = TacticResult.End("no way to it"); return; }
        }

        // Never round the wall into a crowd (MonsterQueries.Crowding): where the walk leads (8 steps on), the target is given
        // up and the fight comes to her.
        var ahead = path[Math.Min(8, path.Count - 1)];
        if (_monsters.Crowding(ahead, id) is { Count: > 0 } crowd)
        {
            Log($"Round the wall to {name}: {crowd.Count + 1} monsters where the way leads ({ahead}); not walking into them.");
            { result.Value = TacticResult.End("no shot"); return; }
        }

        await Runner.Scope.MarkAsync($"round the wall to the {name}", cancellationToken).ConfigureAwait(false);
        // (Stage 29 of the architecture's migration: IMovement.Move, the straight run first, then a quick teleport along the
        // path when it has a landing past the walk's spot.)
        var hop = path.Take(Math.Min(_teleportHop, path.Count)).Skip(4).Where(grid.IsWalkable).LastOrDefault();
        if ((await _movement.MoveAsync(new MoveRequest(path[Math.Min(4, path.Count - 1)])
                { CastTo = hop, Cast = hop != default, OnFootFirst = true, Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false)) == MobilityKind.Blink)
            Log($"Could not walk round the wall to {name}: teleported to {hop}.");
        { result.Value = TacticResult.Handled; return; }
    }
}
