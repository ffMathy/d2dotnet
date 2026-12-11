using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// Stage 36 of docs/architecture.md: the wall between them, of what stage 35 left as the SampleBot's LegacyFightTail
// (Bot.Fight.cs), moved verbatim with its comments; the closed door the DoorOnLine found (and could not try) is the
// tick's (FightContext.ClosedDoor), the move the IMovement's (stage 29), the teleport's hop the planner's options.

/// <summary>
/// A wall (or a closed door) between her and the target: to the nearest spot with a clear shot, else round the wall
/// towards it, never into a crowd.
/// </summary>
public sealed class LineOfSight : IFightTactic
{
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

    private void Log(string line) => CombatLog.Line(_logger, line);

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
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
            return TacticResult.Pass;

        session.MovesWithoutAttack++;
        if (session.MovesWithoutAttack <= 4 && _positioning.WayToClearShot(grid, monster, _monsters.Enemies(player.Position, 40).ToList()) is { Count: > 1 } shot)
        {
            _reporter.Step = $"fighting {name} {id.Value} (to a clear shot)";
            // Walked, else (held behind a tomb pillar: moves that never moved her, 11 s standing) teleported
            // straight to the spot with the shot.
            // (Stage 29 of docs/architecture.md: IMovement.Move, the straight run first, then a quick teleport.)
            if ((await _movement.MoveAsync(new MoveRequest(shot[Math.Min(8, shot.Count - 1)]) { CastTo = shot[^1], OnFootFirst = true, Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false))
                == MobilityKind.Blink)
                Log($"Could not walk to a clear shot at {name}: teleported to {shot[^1]}.");
            return TacticResult.Handled;
        }

        if (grid.FindPath(player.Position, monster.Position) is not { Count: > 1 } path)
        {
            return TacticResult.End("no way to it");
        }

        // Never round the wall into a crowd: where the walk leads (8 steps on) with three or more monsters
        // within 8 of it, the target is given up and the fight comes to her (round a wall in the River of Flame
        // she walked into a pack of World Killers, poisoned and stunned to 55%).
        var ahead = path[Math.Min(8, path.Count - 1)];
        var crowd = _monsters.Enemies(ahead, 8).Count(m => m.Id != id);
        if (crowd >= 2 || _monsters.Enemies(ahead, 4).Any(m => m.Id != id))
        {
            Log($"Round the wall to {name}: {crowd + 1} monsters where the way leads ({ahead}); not walking into them.");
            return TacticResult.End("no shot");
        }

        _reporter.Step = $"fighting {name} {id.Value} (round the wall)";
        // (Stage 29 of docs/architecture.md: IMovement.Move, the straight run first, then a quick teleport along the
        // path when it has a landing past the walk's spot.)
        var hop = path.Take(Math.Min(_teleportHop, path.Count)).Skip(4).Where(grid.IsWalkable).LastOrDefault();
        if ((await _movement.MoveAsync(new MoveRequest(path[Math.Min(4, path.Count - 1)])
                { CastTo = hop, Cast = hop != default, OnFootFirst = true, Quick = true, Straight = true }, cancellationToken: cancellationToken).ConfigureAwait(false)) == MobilityKind.Blink)
            Log($"Could not walk round the wall to {name}: teleported to {hop}.");
        return TacticResult.Handled;
    }
}
