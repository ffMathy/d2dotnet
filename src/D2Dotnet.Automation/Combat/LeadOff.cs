using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Combat;

// (Run4038 23:13:15-19, 24 December 2026: Lord De Seis's seal opened among 14 Doom Knights immune to all the character casts, which the mercenary
// had not killed; 94 % to dead within four seconds. A Doom Knight runs some 8 a second, a hop covers 24 in a third of one.)

/// <summary>
/// Monsters the character cannot get killed about a spot they need (a seal, an altar), led off it: a few hops away, waited for at each so that they
/// come after, and straight back over them. They need several seconds for the way the character hops in one.
/// </summary>
public sealed class LeadOff
{
    /// <summary>How many about the spot are worth leading off.</summary>
    public const int AtLeast = 4;

    /// <summary>How far from the spot they are led.</summary>
    public const int Away = 50;

    // How near they are let come before the next hop: a second's run and a little, out of a blow's reach.
    private const int Comes = 12;

    // How clear of them all a landing is, on the way out and on the way back.
    private const int ClearOut = 13, ClearBack = 8;

    // How near them the character shows themselves when none comes: in sight of them, and clear of them all.
    private const int InSight = 14;

    // Those this near have seen the character, though they fight the mercenary for now: led off with the first hop, which takes the mercenary along.
    private const int Seen = 20;

    // So many beside the character are enough to go on: the others are on their way too, or do not come.
    private const int Enough = 4;

    // The hops out and back at the most, and where the way back is over.
    private const int MostOut = 5, MostBack = 5, There = 6;

    // The hops nearer at the most to those that none comes from: the second only while the nearest is still too far off to have seen the character.
    // (47 from the Infector of Souls' twelve, one hop nearer left them 25 off, and they were taken for ones who do not come; run4053 02:41:18, 25 December 2026.)
    private const int MostNearer = 2;

    // A cap on the wait for them at each stop, over once none of them has got nearer for this long: those do not follow. (A hop leaves them some 35 behind, 3 s of a Doom
    // Knight's run to within Comes: at 2.5 s they were given up on the way, 4 of 4 still at the seal; run4046 00:59:37, 25 December 2026.)
    private static readonly TimeSpan Follow = TimeSpan.FromSeconds(6), Stands = TimeSpan.FromSeconds(0.8);

    private readonly MonsterQueries _monsters;
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IMovement _movement;
    private readonly IGameClock _clock;
    private readonly ILogger _logger;
    private readonly IActivityReporter _reporter;
    private StepScope? _steps;

    /// <summary>Monsters led off through <paramref name="movement"/>.</summary>
    /// <param name="monsters">The enemies about.</param>
    /// <param name="player">The character, read afresh at a safe point.</param>
    /// <param name="grid">The walkable grid of the level the character stands in.</param>
    /// <param name="movement">The hops.</param>
    /// <param name="reporter">The step on the panel.</param>
    /// <param name="clock">The waits for them to come.</param>
    /// <param name="logger">The log lines.</param>
    public LeadOff(MonsterQueries monsters, HeartbeatPlayer player, IPlayerGrid grid, IMovement movement, IActivityReporter reporter, IGameClock clock, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(clock);
        (_monsters, _player, _grid, _movement, _reporter, _clock) = (monsters, player, grid, movement, reporter, clock);
        _logger = logger ?? NullLogger.Instance;
    }

    /// <summary>Its checkpoints: the one step scope of dependency injection, which tells the panel; left unset, one of its own.</summary>
    public StepScope Steps { get => _steps ??= new StepScope(_reporter); init => _steps = value; }

    /// <summary>Where a cast reaches in the window, if known.</summary>
    public TeleportPlanner? Casts { get; init; }

    /// <summary>Where the character has been, if noted: led back over it before any other ground.</summary>
    public WalkedGround? Walked { get; init; }

    /// <summary>
    /// Leads what stands within <see cref="ThreatTracker.OncomingRange"/> of <paramref name="spot"/> off it and comes back; false when there is too little to lead,
    /// the character has no hop, or none of them comes after.
    /// </summary>
    /// <param name="spot">The spot to be cleared.</param>
    /// <param name="what">What is there, for the panel and the log.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    public Task<bool> OffAsync(Point spot, string what, CancellationToken cancellationToken = default) => OffAsync(spot, what, AtLeast, cancellationToken);

    /// <summary>What a trip is to, as it is said after "the": "a seal" is the seal, "where Lord De Seis was last seen" the spot where, "on through River of Flame" the way on through it.</summary>
    internal static string Place(string what) => what.Split(' ', 2) switch
    {
        ["the" or "a" or "an", var rest] => rest,
        ["where", _] => "spot " + what,
        ["on", _] => "way " + what,
        _ => what,
    };

    /// <summary>Whether the character has the hop to lead any off now.</summary>
    internal bool Can() => _movement.Can(MobilityKind.Blink, new MoveContext(_player.Player(), Fleeing: true)) && (_couldOnce = true);

    private bool _couldOnce;

    /// <summary>Whether the character has such a hop at all, though the mana for it may be gone just now.</summary>
    public bool Knows => _couldOnce || Can();

    /// <summary>
    /// As above, from <paramref name="atLeast"/> of them on; over as soon as the character is <paramref name="ready"/> (null: once back), and back no nearer to
    /// the spot than <paramref name="there"/>. With <paramref name="now"/>, where the spot is by now (a boss moves too), it is followed, and the character goes back to it
    /// as soon as they are ready. The landings back are clear of all but those <paramref name="beside"/> tells (null: of all). It is broken off once it is
    /// <paramref name="over"/>, and what is to be done while they come is done <paramref name="meanwhile"/>, with none of them near the character yet.
    /// </summary>
    internal async Task<bool> OffAsync(Point spot, string what, int atLeast, CancellationToken cancellationToken, Func<bool>? ready = null, int there = There, Func<Point?>? now = null, Func<Monster, bool>? beside = null,
        Func<bool>? over = null, Func<CancellationToken, Task>? meanwhile = null)
    {
        var me = _player.Player();
        // (Those about the spot, not any monster: two Storm Casters chasing the character passed for them, and the ten Knights at De Seis's seal
        // stayed where they were; run4040 23:41:57, 24 December 2026.)
        var those = _monsters.Enemies(spot, ThreatTracker.OncomingRange).Select(m => m.Id).ToHashSet();
        var before = those.Count;
        int Come() => _monsters.Enemies(_player.Player().Position, Comes).Count(m => those.Contains(m.Id));
        // (Nor stood for among others: thirteen Doom Knights chasing the character closed in while three about the Grand Vizier's seal, 40 off, were waited for, twice
        // 5 s; the mercenary dead and the character from 100 % to 51 %; run4055 03:29:41-03:29:51, 25 December 2026.)
        bool Crowded() => _monsters.Enemies(_player.Player().Position, Comes).Count(m => !those.Contains(m.Id)) >= OutOfThePack.PackByBoss;
        List<Monster> Those() => [.. _monsters.Enemies(_player.Player().Position, 100).Where(m => those.Contains(m.Id))];
        // (Nearer than each was before, not merely on the move: five fighting the mercenary 15 off passed for on their way, and the character stood 6 s for them, from
        // 100 % life to 61 %, the mercenary dead; run4048 01:08:37-01:08:43, 25 December 2026.)
        var stoppedAt = _clock.Time.GetTimestamp();
        Dictionary<UnitId, double> nearest = [];
        Dictionary<UnitId, long> nearerAt = [];
        Dictionary<UnitId, double> farAt = [];
        // (So many on their way as are waited for, not any one of them: one after the other of fifteen about Lord De Seis got a step nearer, and the character stood
        // 6 s twice while the mercenary died among them; run4059 04:21:22-04:21:34, 25 December 2026.)
        var enough = Math.Clamp(before / 3, 1, Enough);
        bool TooFewCome()
        {
            var me = _player.Player().Position;
            foreach (var m in Those())
            {
                var off = m.Position.DistanceTo(me);
                if (nearest.TryGetValue(m.Id, out var was) && off > was - 1)
                    continue;
                if (nearest.ContainsKey(m.Id))
                    nearerAt[m.Id] = _clock.Time.GetTimestamp();
                nearest[m.Id] = off;
                farAt.TryAdd(m.Id, off);
            }

            // (Those beside the character already have come, moving or not.)
            // (And only those who will be here within the wait at the pace they have come so far: eleven about Lord De Seis crept nearer a step now and then, and the
            // character stood the whole 6 s for none; run4069 07:17:36-07:17:42, 25 December 2026.)
            var waited = _clock.Time.GetElapsedTime(stoppedAt);
            bool InTime(Monster m) => farAt.TryGetValue(m.Id, out var from) && from - m.Position.DistanceTo(me) is > 0 and var closed
                && (m.Position.DistanceTo(me) - Comes) / closed * waited <= Follow - waited;
            return waited >= Stands
                && Those().Count(m => m.Position.DistanceTo(me) <= Comes || (nearerAt.TryGetValue(m.Id, out var at) && _clock.Time.GetElapsedTime(at) < Stands && InTime(m))) < enough;
        }
        if (before < atLeast || !_movement.Can(MobilityKind.Blink, new MoveContext(me, Fleeing: true)))
            return false;
        var (started, hops, outs, nearer, farthest) = (_clock.Time.GetTimestamp(), 0, 0, 0, 0.0);
        bool BrokenOff()
        {
            CombatLog.Line(_logger, $"Leading {before} monsters off the {what} broken off after {_clock.Time.GetElapsedTime(started).TotalSeconds:0.0} s, {hops} hops: there is nothing to lead them off for.");
            return true;
        }

        var why = "do not come after the character";
        await Steps.MarkAsync($"leading {before} monsters away from the {what}", cancellationToken).ConfigureAwait(false);
        while (hops < MostOut)
        {
            stoppedAt = _clock.Time.GetTimestamp();
            nearest.Clear();
            nearerAt.Clear();
            farAt.Clear();
            // (No wait at all for those too far off to have seen the character: nearer first. Nor for those near enough to have: 4 to 8 s at the first stop for a third of
            // 14 and of 22 at the Grand Vizier of Chaos, who fought the mercenary meanwhile, their last potions drunk; run4057 03:39:31-03:39:42 and 03:40:02-03:40:10,
            // 25 December 2026.)
            var from = _player.Player().Position;
            var first = Those().Select(m => m.Position.DistanceTo(from)).DefaultIfEmpty(100).Min();
            if (hops > 0 && meanwhile is not null && first > Comes && !_monsters.Enemies(_player.Player().Position, Comes).Any())
                await meanwhile(cancellationToken).ConfigureAwait(false);
            if (hops > 0 || first is > Seen and <= Away)
                await _clock.UntilAsync(() => over?.Invoke() == true || Come() >= enough || TooFewCome() || Crowded() || (outs > 0 && ready?.Invoke() == true), Follow, "LeadOff.LetThemCome", cancellationToken).ConfigureAwait(false);
            if (over?.Invoke() == true)
                return BrokenOff();
            me = _player.Player();
            spot = now?.Invoke() ?? spot;
            if (outs > 0 && ready?.Invoke() == true)
                break;
            var come = Come() > 0 || (hops == 0 && _monsters.Enemies(me.Position, Seen).Any(m => those.Contains(m.Id)));
            var nearestOff = Those().Select(m => m.Position.DistanceTo(me.Position)).DefaultIfEmpty(100).Min();
            if (!come)
                CombatLog.Line(_logger, $"None of the {before} about the {what} comes after {hops} hops: the nearest {nearestOff:0} off.");
            // None comes: from far off they have not seen the character yet, so once nearer, in sight of them; else they stay where they are.
            if (!come)
            {
                if (outs > 0 || nearer >= (nearestOff > Seen ? MostNearer : 1) || Nearer(me, spot, InSight) is not { } sight || !await HopAsync(sight, cancellationToken).ConfigureAwait(false))
                    break;
                hops++;
                nearer++;
                continue;
            }

            farthest = Math.Max(farthest, me.Position.DistanceTo(spot));
            if (me.Position.DistanceTo(spot) >= Away)
                break;
            if (Out(me, spot) is not { } to)
            {
                why = "leave no landing clear of them on the way out";
                break;
            }

            if (!await HopAsync(to, cancellationToken).ConfigureAwait(false))
            {
                why = "were not hopped away from";
                break;
            }

            hops++;
            outs++;
        }

        if (outs == 0)
        {
            CombatLog.Line(_logger, $"The {before} monsters about the {what} {why}: not led off.");
            return false;
        }

        await Steps.MarkAsync($"back to the {what}, ahead of the monsters led away", cancellationToken).ConfigureAwait(false);
        for (var back = 0; back < MostBack; back++, hops++)
        {
            if (over?.Invoke() == true)
                return BrokenOff();
            me = _player.Player();
            spot = now?.Invoke() ?? spot;
            if (me.Position.DistanceTo(spot) <= there || (now is null && ready?.Invoke() == true) || Nearer(me, spot, ClearBack, beside is not null ? 2 : there > There ? there : 0, beside) is not { } to || !await HopAsync(to, cancellationToken).ConfigureAwait(false))
                break;
        }

        CombatLog.Line(_logger, $"Led {before} monsters off the {what}: {About(spot)} still about it, {farthest:0} away and back in {_clock.Time.GetElapsedTime(started).TotalSeconds:0.0} s, {hops} hops; {_player.Player().Position.DistanceTo(spot):0} from it now.");
        _last = (spot, _clock.Time.GetTimestamp());
        return About(spot) < before || ready?.Invoke() == true;
    }

    // The spot last led off, and when the character was back at it.
    private (Point Spot, long At)? _last;

    // How long the head start is: those led off run a second and a half for each hop back, two or more of them.
    private static readonly TimeSpan HeadStart = TimeSpan.FromSeconds(4);

    /// <summary>Whether the character has just come back to <paramref name="spot"/> from leading those about it off: what is to be done there is done now.</summary>
    internal bool JustLedOff(Point spot) => _last is { } last && last.Spot == spot && _clock.Time.GetElapsedTime(last.At) < HeadStart;

    /// <summary>
    /// The character goes straight to the boss among its guards, no nearer to it than <paramref name="there"/> once there: the mercenary comes out beside them. Its landings are clear
    /// of blows alone. False when there was no such hop.
    /// </summary>
    /// <param name="boss">Where the boss stands by now (null: no longer seen).</param>
    /// <param name="there">Near enough.</param>
    /// <param name="isBoss">The boss, whom a landing need not be clear of.</param>
    /// <param name="cancellationToken">Cancels it.</param>
    internal async Task<bool> StraightToAsync(Func<Point?> boss, int there, Func<Monster, bool> isBoss, CancellationToken cancellationToken)
    {
        var hopped = false;
        for (var hop = 0; hop < MostBack; hop++)
        {
            var me = _player.Player();
            if (boss() is not { } at || me.Position.DistanceTo(at) <= there || Nearer(me, at, ClearOfBlows, 2, isBoss) is not { } to || !await HopAsync(to, cancellationToken).ConfigureAwait(false))
                break;
            hopped = true;
        }

        return hopped;
    }

    // How clear of each a landing among them is: none of them right beside it.
    private const int ClearOfBlows = 3;

    private int About(Point spot) => _monsters.Enemies(spot, ThreatTracker.OncomingRange).Count();

    // The next hop away from the spot: clear of them all, over ground the character knows before any other.
    // (Clear of them as on the way back where nothing is as clear as that: five Doom Knights all round the Grand Vizier's seal left no landing 13 off
    // them all, and stayed; run4053 02:45:03, 25 December 2026.)
    private Point? Out(MainPlayer me, Point spot) => Out(me, spot, ClearOut) ?? Out(me, spot, ClearBack);

    private Point? Out(MainPlayer me, Point spot, int clear)
    {
        var off = me.Position.DistanceTo(spot);
        return OutOfThePack.LandingAhead(_grid.GridHere(), me, [.. _monsters.Enemies(me.Position, OutOfThePack.Reach + 45)], _monsters,
            p => p.DistanceTo(spot) >= off + 8 && Casts?.Reaches(me.Position, p) != false,
            Walked is null ? null : p => Walked.Since(me.Area, p), clear);
    }

    // The landing nearest the spot, no nearer to it than that, that is that clear of them all.
    private Point? Nearer(MainPlayer me, Point spot, int clear, int noNearer = 0, Func<Monster, bool>? beside = null)
    {
        var (grid, off) = (_grid.GridHere(), me.Position.DistanceTo(spot));
        var enemies = _monsters.Enemies(me.Position, OutOfThePack.Reach + 45).Where(m => beside?.Invoke(m) != true).Select(m => m.Position).ToList();
        var steps = Enumerable.Range(-OutOfThePack.Reach, 2 * OutOfThePack.Reach + 1);
        return steps.SelectMany(x => steps.Select(y => new Point(me.Position.X + x, me.Position.Y + y)))
            .Where(p => p.DistanceTo(me.Position) <= OutOfThePack.Reach && p.DistanceTo(spot) < off - 4 && p.DistanceTo(spot) >= noNearer && grid.IsWalkable(p))
            .OrderBy(p => p.DistanceTo(spot))
            .Where(p => enemies.All(e => e.DistanceTo(p) >= clear) && Casts?.Reaches(me.Position, p) != false)
            .Select(p => (Point?)p).FirstOrDefault();
    }

    private async Task<bool> HopAsync(Point to, CancellationToken cancellationToken) =>
        await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) == MobilityKind.Blink;
}
