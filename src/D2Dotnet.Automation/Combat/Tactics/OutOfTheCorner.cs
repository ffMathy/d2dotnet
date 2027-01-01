using D2Dotnet.Automation.Characters;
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
/// One whose hammers circle them, with a pack in sight and a wall beside them that ends every hammer: a step or two into the open first.
/// </summary>
/// <remarks>
/// For a stationary build alone: no other's attack goes round the character. (Three times in seven minutes a Paladin stood beside a wall with 5 to 7
/// Dark Archers in sight and threw no hammer that came to one, and each time was driven out two seconds later; run4631 23:18:37, 23:21:56 and 23:23:13,
/// 1 January 2027.)
/// </remarks>
public sealed class OutOfTheCorner : IFightTactic
{
    private StepScope? _steps;

    /// <summary>Its checkpoints: the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    // So near are those the hammers are for, and so few steps away is the open ground looked for: a wall is beside them, not round them.
    private const int PackWithin = 14, StepsAway = 6;

    // A fight's steps out: where the first ended beside a wall again, or was blocked, one more.
    private const int MostSteps = 2;

    // The walk is over when it has begun (the game walks on to the spot): waited for till they stand in the open or stand still. The cap is for a game that answers
    // neither: six subtiles take less.
    private static readonly TimeSpan MostOfTheWay = TimeSpan.FromMilliseconds(400);

    // How near a step of the way one stands whose body is in it, in subtiles.
    private const double BodyWithin = 1.5;

    // No place is taken at arm's length of one of them.
    private const double ArmsLength = 2;

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;

    /// <summary>Takes the steps through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies about them.</param>
    /// <param name="movement">The few steps.</param>
    /// <param name="player">Where they have got to.</param>
    /// <param name="clock">The wait till they are there.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="profiles">Whether their attack goes round them.</param>
    /// <param name="logger">The log lines.</param>
    public OutOfTheCorner(MonsterQueries monsters, IMovement movement, HeartbeatPlayer player, IGameClock clock, IActivityReporter reporter, ICharacterProfileProvider profiles, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(profiles);
        (_monsters, _movement, _player, _clock, _reporter, _profiles) = (monsters, movement, player, clock, reporter, profiles);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 890;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, grid, session) = (context.Player, context.Grid, context.Session);
        if (_profiles.For(player).Style.Kind != CombatKind.Stationary || session.StepsOutOfTheCorner >= MostSteps || HammerPositioning.IsOpen(player.Position, grid))
            return TacticResult.Pass;
        var pack = _monsters.Enemies(player.Position, PackWithin).Where(m => !_monsters.IsImmune(player, m) && grid.IsLineClear(player.Position, m.Position)).ToList();
        // (One the hammers come to from here all the same is thrown at.)
        if (pack.Count < HammerPositioning.CrowdAbout || pack.Exists(m => HammerPositioning.Passes(player.Position, m.Position, grid))
            || grid.FindPathTo(player.Position, p => HammerPositioning.IsOpen(p, grid) && !session.BlockedSpots.Contains(p)
                && !pack.Exists(m => m.Position.DistanceTo(p) < ArmsLength), maxLength: StepsAway) is not { Count: > 0 } way
            // (Nor is one walked through: ten Burning Dead round a Paladin, two steps into them, 2 s and no hammer thrown; run4633 23:56:44, 1 January 2027.)
            || way.Any(p => p != player.Position && _monsters.Enemies(player.Position, PackWithin).Any(m => m.Position.DistanceTo(p) < BodyWithin)))
            return TacticResult.Pass;
        session.StepsOutOfTheCorner++;
        session.BlockedSpots.Add(way[^1]);
        await Steps.MarkAsync($"into the open, for the hammers at {pack.Count} about", cancellationToken).ConfigureAwait(false);
        await _movement.MoveAsync(new MoveRequest(way[^1]) { OnFootFirst = true, Quick = true, Straight = true }, cancellationToken).ConfigureAwait(false);
        // (Seen beside the wall still, a tick later, and the second step of the fight spent on it: run4632 23:37:29, 1 January 2027.)
        await _clock.UntilAsync(() => _player.Player() is var now && (HammerPositioning.IsOpen(now.Position, grid) || now.Mode is not (2 or 3 or 6)), MostOfTheWay, "OutOfTheCorner.There", cancellationToken).ConfigureAwait(false);
        var there = HammerPositioning.IsOpen(_player.Player().Position, grid);
        // (Something the map does not show is in the way: not pressed against a second time.)
        if (!there)
            session.StepsOutOfTheCorner = MostSteps;
        CombatLog.Line(_logger, $"Into the open: a wall beside them that ends the hammers, {pack.Count} in sight; {player.Position.DistanceTo(way[^1]):F1} off, {(there ? "there" : "not there")}.");
        return TacticResult.Handled;
    }
}
