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

    // The hops out and back at the most, and where the way back is over.
    private const int MostOut = 5, MostBack = 5, There = 6;

    // A cap on the wait for them at each stop, over once none of them has gone a step for this long: those do not follow. (A hop leaves them some 35 behind, 3 s of a Doom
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
    internal bool Can() => _movement.Can(MobilityKind.Blink, new MoveContext(_player.Player(), Fleeing: true));

    /// <summary>As above, from <paramref name="atLeast"/> of them on.</summary>
    internal async Task<bool> OffAsync(Point spot, string what, int atLeast, CancellationToken cancellationToken)
    {
        var me = _player.Player();
        // (Those about the spot, not any monster: two Storm Casters chasing the character passed for them, and the ten Knights at De Seis's seal
        // stayed where they were; run4040 23:41:57, 24 December 2026.)
        var those = _monsters.Enemies(spot, ThreatTracker.OncomingRange).Select(m => m.Id).ToHashSet();
        var before = those.Count;
        int Come() => _monsters.Enemies(_player.Player().Position, Comes).Count(m => those.Contains(m.Id));
        // (The game's monster modes: 2 walking, 15 running.)
        List<Monster> OnTheirWay() => [.. _monsters.Enemies(_player.Player().Position, 100).Where(m => those.Contains(m.Id) && m.Mode is 2 or 15)];
        var stoodSince = _clock.Time.GetTimestamp();
        bool NoneComes()
        {
            if (OnTheirWay().Count > 0)
                stoodSince = _clock.Time.GetTimestamp();
            return _clock.Time.GetElapsedTime(stoodSince) >= Stands;
        }
        if (before < atLeast || !_movement.Can(MobilityKind.Blink, new MoveContext(me, Fleeing: true)))
            return false;
        var (started, hops, outs, farthest) = (_clock.Time.GetTimestamp(), 0, 0, 0.0);
        await Steps.MarkAsync($"leading {before} monsters away from the {what}", cancellationToken).ConfigureAwait(false);
        while (hops < MostOut)
        {
            stoodSince = _clock.Time.GetTimestamp();
            await _clock.UntilAsync(() => Come() >= Math.Max(1, before / 3) || NoneComes(), Follow, "LeadOff.LetThemCome", cancellationToken).ConfigureAwait(false);
            var come = Come() > 0;
            me = _player.Player();
            if (!come)
                CombatLog.Line(_logger, $"None of the {before} about the {what} comes after {hops} hops: the nearest {_monsters.Enemies(me.Position, 100).Where(m => those.Contains(m.Id)).Select(m => m.Position.DistanceTo(me.Position)).DefaultIfEmpty(100).Min():0} off, {OnTheirWay().Count} on their way.");
            // None comes: from far off they have not seen the character yet, so once nearer, in sight of them; else they stay where they are.
            if (!come)
            {
                if (hops > 0 || Nearer(me, spot, InSight) is not { } sight || !await HopAsync(sight, cancellationToken).ConfigureAwait(false))
                    break;
                hops++;
                continue;
            }

            farthest = Math.Max(farthest, me.Position.DistanceTo(spot));
            if (me.Position.DistanceTo(spot) >= Away || Out(me, spot) is not { } to || !await HopAsync(to, cancellationToken).ConfigureAwait(false))
                break;
            hops++;
            outs++;
        }

        if (outs == 0)
        {
            CombatLog.Line(_logger, $"The {before} monsters about the {what} do not come after the character: not led off.");
            return false;
        }

        await Steps.MarkAsync($"back to the {what}, ahead of the monsters led away", cancellationToken).ConfigureAwait(false);
        for (var back = 0; back < MostBack; back++, hops++)
        {
            me = _player.Player();
            if (me.Position.DistanceTo(spot) <= There || Nearer(me, spot, ClearBack) is not { } to || !await HopAsync(to, cancellationToken).ConfigureAwait(false))
                break;
        }

        CombatLog.Line(_logger, $"Led {before} monsters off the {what}: {About(spot)} still about it, {farthest:0} away and back in {_clock.Time.GetElapsedTime(started).TotalSeconds:0.0} s, {hops} hops; {_player.Player().Position.DistanceTo(spot):0} from it now.");
        return About(spot) < before;
    }

    private int About(Point spot) => _monsters.Enemies(spot, ThreatTracker.OncomingRange).Count();

    // The next hop away from the spot: clear of them all, over ground the character knows before any other.
    private Point? Out(MainPlayer me, Point spot)
    {
        var off = me.Position.DistanceTo(spot);
        return OutOfThePack.LandingAhead(_grid.GridHere(), me, [.. _monsters.Enemies(me.Position, OutOfThePack.Reach + 45)], _monsters,
            p => p.DistanceTo(spot) >= off + 8 && Casts?.Reaches(me.Position, p) != false,
            Walked is null ? null : p => Walked.Since(me.Area, p), ClearOut);
    }

    // The landing nearest the spot that is that clear of them all.
    private Point? Nearer(MainPlayer me, Point spot, int clear)
    {
        var (grid, off) = (_grid.GridHere(), me.Position.DistanceTo(spot));
        var enemies = _monsters.Enemies(me.Position, OutOfThePack.Reach + 45).Select(m => m.Position).ToList();
        var steps = Enumerable.Range(-OutOfThePack.Reach, 2 * OutOfThePack.Reach + 1);
        return steps.SelectMany(x => steps.Select(y => new Point(me.Position.X + x, me.Position.Y + y)))
            .Where(p => p.DistanceTo(me.Position) <= OutOfThePack.Reach && p.DistanceTo(spot) < off - 4 && grid.IsWalkable(p))
            .OrderBy(p => p.DistanceTo(spot))
            .Where(p => enemies.All(e => e.DistanceTo(p) >= clear) && Casts?.Reaches(me.Position, p) != false)
            .Select(p => (Point?)p).FirstOrDefault();
    }

    private async Task<bool> HopAsync(Point to, CancellationToken cancellationToken) =>
        await _movement.MoveAsync(new MoveRequest(to) { CastTo = to, Fleeing = true, Quick = true, Only = MobilityKind.Blink }, cancellationToken).ConfigureAwait(false) == MobilityKind.Blink;
}
