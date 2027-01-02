using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

/// <summary>
/// A fighter in melee with a crowd round them in the open: a few steps to a spot with walls behind and beside them (a
/// corner, a corridor, the edge of a wall), so that fewer of them reach them at once and those that do come from the front.
/// </summary>
/// <remarks>
/// Registered for the melee builds (<see cref="ForCombatKinds"/>): what a melee player does against a pack, "fight with your
/// back to a wall or in a doorway so only a few can hit you" (the Arreat Summit's and the levelling guides' advice against
/// packs for melee characters). (A Barbarian among 10 to 17 Flayers in the open of the Flayer Jungle lost 99 to 149 life a
/// second and was driven out of Khalim's Brain four times in ten minutes, run3702 04:41-04:48, 20 December 2026.)
/// </remarks>
public sealed class BackToTheWall : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints: the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>From how many enemies within reach of a blow the character looks for a wall.</summary>
    public const int Crowd = 4;

    /// <summary>How far the character goes for one: a few steps, never through the pack.</summary>
    public const int Within = 6;

    // How many cells round a spot (two each way) are open ground: 24 in the open, fewer with walls about.
    private const int Round = 2;

    // A spot worth the steps: at most this share of the open ground round them now.
    private const double Fewer = 0.6;

    // A fight's moves to a wall: at most so many, and not again within so long (their blows come first).
    private const int MostMoves = 2;
    private static readonly TimeSpan Between = TimeSpan.FromSeconds(3);

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly IActivityReporter _reporter;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ConditionalWeakTable<FightSession, Moves> _moves = [];

    private sealed class Moves
    {
        public int Count { get; set; }

        public DateTimeOffset Last { get; set; }

        public bool Told { get; set; }
    }

    /// <summary>Moves them to a wall through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies about them.</param>
    /// <param name="movement">The few steps.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The time between moves.</param>
    /// <param name="logger">The log lines.</param>
    public BackToTheWall(MonsterQueries monsters, IMovement movement, IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _movement, _reporter, _time) = (monsters, movement, reporter, clock.Time);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 1290;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var player = context.Player;
        var around = _monsters.Enemies(player.Position, 3).ToList();
        if (around.Count < Crowd)
            return TacticResult.Pass;
        var moves = _moves.GetOrCreateValue(context.Session);
        var now = _time.GetUtcNow();
        if (moves.Count >= MostMoves || now - moves.Last < Between)
            return TacticResult.Pass;
        var grid = context.Grid;
        var here = Open(grid, player.Position);
        var near = _monsters.Enemies(player.Position, Within + 4).ToList();
        if (Spot(grid, player.Position, here, near) is not { } spot)
        {
            // (Once a fight: why none was taken, for the open ground it found.)
            if (moves.Count == 0 && !moves.Told)
            {
                moves.Told = true;
                CombatLog.Line(_logger, $"No wall within {Within} to back to: {around.Count} about them, {here} of 24 cells round them open.");
            }

            return TacticResult.Pass;
        }

        moves.Count++;
        moves.Last = now;
        await Steps.MarkAsync($"to the wall, out of the open among {around.Count}", cancellationToken).ConfigureAwait(false);
        await _movement.MoveAsync(new MoveRequest(spot.At) { Quick = true, Straight = true, OnTheSpot = true }, cancellationToken: cancellationToken).ConfigureAwait(false);
        CombatLog.Line(_logger, $"Back to the wall: {around.Count} about them in the open ({here} of 24 cells round them open), "
            + $"to a spot {player.Position.DistanceTo(spot.At):F1} off with {spot.Open} open.");
        return TacticResult.Handled;
    }

    /// <summary>
    /// The spot within <see cref="Within"/> with the fewest open cells round it, at most <see cref="Fewer"/> of
    /// <paramref name="here"/>'s, reached in a straight walk and with no monster on it; null when none.
    /// </summary>
    /// <param name="grid">The walls.</param>
    /// <param name="character">Where the character stands.</param>
    /// <param name="here">The open cells round them.</param>
    /// <param name="near">The enemies about.</param>
    public static (Point At, int Open)? Spot(MapGrid grid, Point character, int here, IReadOnlyCollection<Monster> near)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(near);
        (Point At, int Open, double Score)? best = null;
        for (var dx = -Within; dx <= Within; dx++)
        {
            for (var dy = -Within; dy <= Within; dy++)
            {
                var at = new Point(character.X + dx, character.Y + dy);
                var off = character.DistanceTo(at);
                if (off < 2 || off > Within || !grid.IsWalkable(at) || near.Any(m => m.Position.DistanceTo(at) < 1.5))
                    continue;
                var open = Open(grid, at);
                // (Not a pocket the character cannot swing from: a blow needs a cell beside them.)
                if (open < 3 || open > here * Fewer || !grid.IsWalkClear(character, at))
                    continue;
                // The fewer open cells the better, then the nearer.
                var score = open + off / Within;
                if (best is null || score < best.Value.Score)
                    best = (at, open, score);
            }
        }

        return best is { } found ? (found.At, found.Open) : null;
    }

    /// <summary>How many of the cells round <paramref name="at"/> (two each way) are walkable: 24 in the open.</summary>
    public static int Open(MapGrid grid, Point at)
    {
        ArgumentNullException.ThrowIfNull(grid);
        var open = 0;
        for (var dx = -Round; dx <= Round; dx++)
        {
            for (var dy = -Round; dy <= Round; dy++)
            {
                if ((dx != 0 || dy != 0) && grid.IsWalkable(new Point(at.X + dx, at.Y + dy)))
                    open++;
            }
        }

        return open;
    }
}
