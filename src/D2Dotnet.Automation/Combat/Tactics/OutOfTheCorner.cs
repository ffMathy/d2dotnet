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
/// One whose hammers circle them, with a pack in sight and a wall beside them that ends every hammer: a step or two into the open first,
/// and with none so near (a tunnel), back to open ground, where those who follow are waited for.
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

    // In a tunnel: so far back is a place looked for where those who follow walk into the hammers, open ground or a passage that leads them there, and so wide it is, for a pack to gather round them and a walk that ends a little short.
    // (A tunnel of the Maggot Lair four wide, a room 25 steps back: two and a half minutes in front of a Rock Worm with 31 about, and not one hammer thrown; run4635
    // 00:21:16-00:23:43, 2 January 2027.)
    private const int StepsBack = 40, RoomWithin = 4;

    // So wide is the open ground a few steps off: a turn wider than the hammers' first, not the corner of two tunnels. (Seven such corners in 30 s of the same tunnel, and
    // hardly one killed from them; run4635 00:25:55-00:26:14.)
    private const int BesideAWall = 3;

    // Those who follow come onto the hammers' way, and that ends the wait for them; a cap, for those who do not follow.
    private static readonly TimeSpan MostWaitedFor = TimeSpan.FromSeconds(3);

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
        var pack = _monsters.Enemies(player.Position, PackWithin).Where(m => !_monsters.IsImmune(player, m) && !_monsters.IsEgg(m) && grid.IsLineClear(player.Position, m.Position)).ToList();
        // (One the hammers come to from here all the same is thrown at. One alone is stepped round first; where that step brought no hammer to it, it is drawn back too: a Sand
        // Warrior due south in a tunnel, where no hammer comes, took half of their life in 10 s and none was thrown; run4638 01:05:20-01:05:30, 2 January 2027.)
        if (pack.Count < (session.MovesWithoutAttack > 0 ? 1 : HammerPositioning.CrowdAbout) || pack.Exists(m => HammerPositioning.Passes(player.Position, m.Position, grid, _monsters.HitWithin(m))))
            return TacticResult.Pass;
        var near = Way(BesideAWall, StepsAway);
        // (Only from one who is upon them: a pack that has not noticed them stays where it is. Fifteen times back to a room 8 to 17 steps off and 3 s of waiting there for
        // scarabs that stood 14 away, and not one came; run4637 00:55:30-00:56:34, 2 January 2027.)
        if (near is null && !pack.Exists(m => m.Position.DistanceTo(player.Position) <= HammerPositioning.HitRange))
            return TacticResult.Pass;
        if ((near ?? HammerPositioning.WayWhereTheyFollow(player.Position, grid, StepsBack, RoomWithin, [.. pack.Select(m => m.Position)],
                session.BlockedSpots.Contains)) is not { } way)
            return TacticResult.Pass;
        var back = near is null;
        session.StepsOutOfTheCorner++;
        session.BlockedSpots.Add(way[^1]);
        await Steps.MarkAsync($"into the open, for the hammers at {pack.Count} about", cancellationToken).ConfigureAwait(false);
        await _movement.MoveAsync(new MoveRequest(way[^1]) { OnFootFirst = true, Quick = true, Straight = !back }, cancellationToken).ConfigureAwait(false);
        // (Seen beside the wall still, a tick later, and the second step of the fight spent on it: run4632 23:37:29, 1 January 2027.)
        await _clock.UntilAsync(() => _player.Player() is var now && (IsThere(now.Position) || now.Mode is not (2 or 3 or 6)), MostOfTheWay, "OutOfTheCorner.There", cancellationToken).ConfigureAwait(false);
        var there = IsThere(_player.Player().Position);
        // (Something the map does not show is in the way: not pressed against a second time.)
        if (!there)
            session.StepsOutOfTheCorner = MostSteps;
        CombatLog.Line(_logger, $"Into the open: a wall beside them that ends the hammers, {pack.Count} in sight; {(back ? "back where they follow, " : "")}{player.Position.DistanceTo(way[^1]):F1} off, {(there ? "there" : "not there")}.");
        if (back && there)
            await _clock.UntilAsync(() => _player.Player().Position is var at && _monsters.Enemies(at, HammerPositioning.HitRange).Any(m => HammerPositioning.Passes(at, m.Position, grid, _monsters.HitWithin(m))),
                MostWaitedFor, "OutOfTheCorner.TheyFollow", cancellationToken).ConfigureAwait(false);
        return TacticResult.Handled;

        bool IsThere(Point at) => back ? at.DistanceTo(way[^1]) < BodyWithin : HammerPositioning.IsOpen(at, grid);

        // (Nor is one of them walked through: ten Burning Dead round a Paladin, two steps into them, 2 s and no hammer thrown; run4633 23:56:44, 1 January 2027.)
        IReadOnlyList<Point>? Way(int open, int steps) =>
            grid.FindPathTo(player.Position, p => HammerPositioning.IsOpen(p, grid, open) && !session.BlockedSpots.Contains(p)
                && !pack.Exists(m => m.Position.DistanceTo(p) < ArmsLength), maxLength: steps) is { Count: > 0 } found
            && !found.Any(p => p != player.Position && _monsters.Enemies(p, (int)ArmsLength).Any(m => m.Position.DistanceTo(p) < BodyWithin)) ? found : null;
    }
}
