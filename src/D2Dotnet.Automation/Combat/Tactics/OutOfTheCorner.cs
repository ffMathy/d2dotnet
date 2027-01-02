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

    /// <summary>Their mercenary, whom those wait for who stand before them; unset: none.</summary>
    public Func<Monster?>? Mercenary { get; init; }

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

    // One in the middle of a blow ends it before it follows: nobody nearer after so long, and nobody comes.
    // (After one second a brood of Rock Worms still stood where the character had left them, 5 off and nobody holding them: back and forth nine times in four minutes; run4642 02:06:43-02:09:57.)
    private static readonly TimeSpan NobodyNearer = TimeSpan.FromSeconds(2);

    // The mercenary runs back to the character first, and those they held come after them: this near they are back, and so long a subtile may take them.
    private const double MercenaryBack = 8;
    private static readonly TimeSpan MercenaryASubtile = TimeSpan.FromMilliseconds(150);

    // A place nobody followed from is not gone back from again so soon.
    private static readonly TimeSpan NotAgainFor = TimeSpan.FromSeconds(30);

    // Where nobody followed last, and when. (Their mercenary held six Sand Warriors in the mouth of a tunnel: back round the corner seven times in 46 s, 3 s of waiting each, and
    // nobody came; run4638 01:08:27-01:09:13, 2 January 2027.)
    private (AreaId Area, Point From, DateTimeOffset At)? _nobodyCame;

    // A step back is under way. (Its way blocked by a Sand Warrior, the walk had them cleared away, that fight stepped back the same way, and so on, fifteen fights deep: 75 s and not
    // one hammer, then 45 s of waiting as each of them ended; run4639 01:28:29-01:29:43, and run4640 01:41:38-01:42:00 from 90 % to 37 % life, 2 January 2027.)
    private bool _underWay;

    // A fight's steps out: where the first ended beside a wall again, or was blocked, one more.
    private const int MostSteps = 2;

    // The walk is over when it has begun (the game walks on to the spot): waited for till they stand in the open or stand still. The cap is for a game that answers
    // neither: six subtiles take less.
    private static readonly TimeSpan MostOfTheWay = TimeSpan.FromMilliseconds(400);

    // How near a step of the way one stands whose body is in it, in subtiles.
    private const double BodyWithin = 1.5;

    // So much of their life gone from one look to the next, in hundredths, is a blow.
    private const int Blow = 5;

    // No place is taken at arm's length of one of them.
    private const double ArmsLength = 2;

    private readonly MonsterQueries _monsters;
    private readonly IMovement _movement;
    private readonly HeartbeatPlayer _player;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly ICharacterProfileProvider _profiles;
    private readonly ILogger _logger;
    private readonly HammerPositioning _hammers;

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
        _hammers = new HammerPositioning { Within = monsters.HitWithin, Room = monsters.RoomBeside };
    }

    /// <inheritdoc/>
    public int Order => 890;

    /// <inheritdoc/>
    public async ValueTask<TacticResult> TryAsync(FightContext context, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(context);
        var (player, grid, session) = (context.Player, context.Grid, context.Session);
        if (_underWay || _profiles.For(player).Style.Kind != CombatKind.Stationary || session.StepsOutOfTheCorner >= MostSteps || HammerPositioning.IsOpen(player.Position, grid))
            return TacticResult.Pass;
        var pack = _monsters.Enemies(player.Position, PackWithin).Where(m => !_monsters.IsImmune(player, m) && !_monsters.IsEgg(m) && grid.IsLineClear(player.Position, m.Position)).ToList();
        // (One the hammers come to from here all the same is thrown at. One alone is stepped round first; where that step brought no hammer to it, or there is no place for one, it is drawn back too: a Sand
        // Warrior due south in a tunnel, where no hammer comes, took half of their life in 10 s and none was thrown; run4638 01:05:20-01:05:30, 2 January 2027.
        // Two of them and no place round either: 9 s without a hammer, until a third came in sight, the character went back, and all three were dead in 11 s; run4639 01:27:56-01:28:27.)
        if (pack.Count < (session.MovesWithoutAttack > 0 || pack.Count > 0 && _hammers.SpotToAttackFrom(player, context.Target, grid, session.BlockedSpots, pack) is null ? 1 : HammerPositioning.CrowdAbout) || pack.Exists(m => HammerPositioning.Passes(player.Position, m.Position, grid, _monsters.HitWithin(m))))
            return TacticResult.Pass;
        var near = Way(BesideAWall, StepsAway);
        // (Only from one who is upon them: a pack that has not noticed them stays where it is. Fifteen times back to a room 8 to 17 steps off and 3 s of waiting there for
        // scarabs that stood 14 away, and not one came; run4637 00:55:30-00:56:34, 2 January 2027.)
        if (near is null && !pack.Exists(m => m.Position.DistanceTo(player.Position) <= HammerPositioning.HitRange))
            return TacticResult.Pass;
        if (near is null && _nobodyCame is { } place && place.Area == player.Area && place.From.DistanceTo(player.Position) <= PackWithin && _clock.Time.GetUtcNow() - place.At < NotAgainFor)
            return TacticResult.Pass;
        if ((near ?? HammerPositioning.WayWhereTheyFollow(player.Position, grid, StepsBack, RoomWithin, [.. pack.Select(m => m.Position)],
                session.BlockedSpots.Contains, pack.Min(_monsters.HitWithin), pack.Max(_monsters.RoomBeside))) is not { } way)
            return TacticResult.Pass;
        var back = near is null;
        session.StepsOutOfTheCorner++;
        session.BlockedSpots.Add(way[^1]);
        await Steps.MarkAsync($"into the open, for the hammers at {pack.Count} about", cancellationToken).ConfigureAwait(false);
        _underWay = true;
        try
        {
            await _movement.MoveAsync(new MoveRequest(way[^1]) { OnFootFirst = true, Quick = true, Straight = !back }, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _underWay = false;
        }

        // (Seen beside the wall still, a tick later, and the second step of the fight spent on it: run4632 23:37:29, 1 January 2027.)
        await _clock.UntilAsync(() => _player.Player() is var now && (IsThere(now.Position) || now.Mode is not (2 or 3 or 6)), MostOfTheWay, "OutOfTheCorner.There", cancellationToken).ConfigureAwait(false);
        var there = IsThere(_player.Player().Position);
        // (Something the map does not show is in the way: not pressed against a second time.)
        if (!there)
            session.StepsOutOfTheCorner = MostSteps;
        CombatLog.Line(_logger, $"Into the open: a wall beside them that ends the hammers, {pack.Count} in sight; {(back ? "back where they follow, " : "")}{player.Position.DistanceTo(way[^1]):F1} off, {(there ? "there" : "not there")}.");
        if (!back)
            return TacticResult.Handled;
        var (came, left, struck, first, last, life) = (false, false, false, (double?)null, 0d, _player.Player().LifePercent ?? 0);
        if (there)
        {
            var (nearest, since) = (double.PositiveInfinity, _clock.Time.GetUtcNow());
            await _clock.UntilAsync(() =>
            {
                var (at, now) = (_player.Player().Position, _player.Player().LifePercent ?? 0);
                // (Waited for no longer once they strike the character: two seconds stood without a hammer, Pindleskin's pack 4 off taking 28 % in one blow in the midst of
                // them; run4667 11:12:34-11:12:36, 2 January 2027.)
                struck = now <= life - Blow;
                life = now;
                var followers = _monsters.Enemies(at, PackWithin + (int)player.Position.DistanceTo(way[^1])).ToList();
                came = followers.Any(m => HammerPositioning.Passes(at, m.Position, grid, _monsters.HitWithin(m)));
                // (Nobody is left to come: the mercenary killed the last of them.)
                left = followers.Count == 0;
                last = followers.Select(m => m.Position.DistanceTo(at)).DefaultIfEmpty(double.PositiveInfinity).Min();
                first ??= last;
                if (last <= nearest - 1)
                    (nearest, since) = (last, _clock.Time.GetUtcNow());
                return came || left || struck || _clock.Time.GetUtcNow() - since >= NobodyNearer && MercenaryOff(at) is null or <= MercenaryBack;
            }, MostWaitedFor + MercenaryASubtile * (Mercenary is null ? 0 : player.Position.DistanceTo(way[^1])), "OutOfTheCorner.TheyFollow", cancellationToken).ConfigureAwait(false);
        }

        if (came)
            CombatLog.Line(_logger, $"They follow: the nearest {first:F1} off, then {last:F1}, on the hammers' way.");
        if (!came && !left)
        {
            _nobodyCame = (player.Area, player.Position, _clock.Time.GetUtcNow());
            CombatLog.Line(_logger, $"{(struck ? "Struck while waiting for them" : "Nobody followed")} {player.Position.DistanceTo(way[^1]):F0} off{(first is null ? "" : $", the nearest {first:F1} away and then {last:F1}")}{(MercenaryOff(_player.Player().Position) is { } off ? $", the mercenary {off:F0} away" : "")}: not back from there again for {NotAgainFor.TotalSeconds:F0} s.");
        }

        return TacticResult.Handled;

        double? MercenaryOff(Point at) => Mercenary?.Invoke() is { LifePercent: > 0 } mercenary ? mercenary.Position.DistanceTo(at) : null;

        bool IsThere(Point at) => back ? at.DistanceTo(way[^1]) < BodyWithin : HammerPositioning.IsOpen(at, grid);

        // (Nor is one of them walked through: ten Burning Dead round a Paladin, two steps into them, 2 s and no hammer thrown; run4633 23:56:44, 1 January 2027.)
        IReadOnlyList<Point>? Way(int open, int steps) =>
            grid.FindPathTo(player.Position, p => HammerPositioning.IsOpen(p, grid, open) && !session.BlockedSpots.Contains(p)
                && !pack.Exists(m => m.Position.DistanceTo(p) < ArmsLength), maxLength: steps) is { Count: > 0 } found
            && !found.Any(p => p != player.Position && _monsters.Enemies(p, (int)ArmsLength).Any(m => m.Position.DistanceTo(p) < BodyWithin)) ? found : null;
    }
}
