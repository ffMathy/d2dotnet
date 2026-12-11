using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 30 of docs/architecture.md: the SampleBot's Bot.WalkTo and WalkToCore (Bot.Walk.cs), with the danger cost of a
// retreat (Danger), the way round monsters on the way (MonstersOnWay), the path kept while she is still on it and the
// teleport path's next landing (Bot.NextTeleport, with its write of _walkPath), moved verbatim with their comments. What
// changed: the walk's state is a WalkSession made by the call (was the bot's _walkTarget, _walkPath and _walkingToName,
// and the loop's locals the chores read), so a walk inside a walk no longer overwrites the outer one's path; the chores
// at each step (the fight on the way, the pick-up, the chests and shrines, the belt) are the interjections, run by the
// InterjectionRunner at the same point and in the same order, with the same step lines and Slow lines; the hit noted on
// the way is the walker's (was Bot._hitWhileWalking). The way out of a stall (a door, a hidden wall, the mercenary, a
// side step, giving up) stays here, verbatim, until the stuck chain of stage 31. Departures: the times come from the
// clock's TimeProvider (the system's in the bot, so the same); the log lines go through [LoggerMessage] in the same
// words; the stall's Stuck is the library's NavigationStuckException (the SampleBot's Stuck, by that name there).

/// <summary>
/// Walks along the level's paths to a spot, a few subtiles at a time (or by teleport along the teleport path), running
/// the interjections at each step when fighting, and getting round what blocks her.
/// </summary>
public sealed class Walker
{
    private readonly ILegacyMovement _movement;
    private readonly ILegacyWalk _legacy;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IActivityReporter _reporter;
    private readonly TeleportPlanner _planner;
    private readonly TeleportMobility _teleport;
    private readonly WalkMobility _walk;
    private readonly InterjectionRunner _interjections;
    private readonly ILogger _logger;

    /// <summary>A walker that moves through <paramref name="walk"/> and <paramref name="teleport"/>.</summary>
    /// <param name="movement">The player's read, the fights' reads, the casts' mana and the panels.</param>
    /// <param name="legacy">What the walk still borrows from the bot (the fight, the chores, the doors).</param>
    /// <param name="reader">The panels, the objects and the monsters.</param>
    /// <param name="clock">The waits and the times.</param>
    /// <param name="reporter">The step, for the panel.</param>
    /// <param name="planner">The teleport path.</param>
    /// <param name="teleport">The hops.</param>
    /// <param name="walk">The steps on foot.</param>
    /// <param name="interjections">The chores at each step.</param>
    /// <param name="logger">The log lines.</param>
    public Walker(ILegacyMovement movement, ILegacyWalk legacy, GameReader reader, IGameClock clock, IActivityReporter reporter,
        TeleportPlanner planner, TeleportMobility teleport, WalkMobility walk, InterjectionRunner interjections, ILogger<Walker>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(movement);
        ArgumentNullException.ThrowIfNull(legacy);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(reporter);
        ArgumentNullException.ThrowIfNull(planner);
        ArgumentNullException.ThrowIfNull(teleport);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(interjections);
        (_movement, _legacy, _reader, _clock, _reporter, _planner, _teleport, _walk, _interjections) =
            (movement, legacy, reader, clock, reporter, planner, teleport, walk, interjections);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The walk in progress (the innermost, when one is made inside another); null when she is not walking.</summary>
    public WalkSession? Current { get; private set; }

    /// <summary>Where <see cref="WalkTo"/> is taking her now; null when she is not on her way anywhere.</summary>
    public Point? WalkingTo => Current?.Target;

    /// <summary>
    /// True when she was hit on the way (life down, an enemy close): the walk fights back at its next step. Cleared then,
    /// and at the start of a walk that is not made inside another.
    /// </summary>
    public bool HitWhileWalking { get; set; }

    /// <summary>Notes that she was hit on the way: the walk fights back after this step.</summary>
    public void NoteHitWhileWalking() => HitWhileWalking = true;

    /// <summary>Walks along a path to <paramref name="target"/>, a few subtiles at a time, fighting on the way when asked.</summary>
    /// <param name="grid">The level's walkable grid.</param>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="fight">Whether to fight on the way (and run the chores); false on a retreat.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="what">What is there, by name, for the panel (else what stands at the spot).</param>
    public void WalkTo(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        // (The overlay draws the way while she is on it: teleporting, she never walked a path, and the gold markers
        // were never set; the violet hops went out 3 s after the last, at each fight or pick-up on the way.)
        var outer = Current;
        // A hit noted on an earlier walk is not this one's to answer: set while teleporting (that walk never fights) or
        // on the last step before a walk ended, it stayed, and the next game's first walk in town "fought back" at full
        // life (run2254: hit in the Pit at 02:41:19, left the game, "Hit while walking (life 100%)" in the Rogue
        // Encampment at 02:42:38). A walk inside a walk (a pick-up on the way) keeps the outer walk's.
        if (outer is null)
            HitWhileWalking = false;
        var session = new WalkSession(target, what ?? _legacy.Describe(target), outer);
        Current = session;
        try
        {
            WalkToCore(grid, session, arriveWithin, fight, until);
        }
        finally
        {
            Current = outer;
        }
    }

    private MainPlayer Player() => _movement.Player();

    private IEnumerable<Monster> Enemies(Point from, int range) => _movement.Enemies(from, range);

    private string Step
    {
        set => _reporter.Step = value;
    }

    private DateTime Now() => _clock.Time.GetUtcNow().UtcDateTime;

    private SlowTimer Timed(string what) => new(_clock.Time, _logger, what);

    private void Log(string line) => NavigationLog.Line(_logger, line);

    // How far along the path a travelling teleport goes (TeleportOptions.Hop).
    private int TeleportHop => _planner.Options.Hop;

    /// <summary>
    /// The next landing on the teleport path to the session's target (worked out again when she is not at one of
    /// its landings, or the target or level changed); null when there is none or it is close enough to walk.
    /// </summary>
    // (Was Bot.NextTeleport, Bot.Teleport.cs; its write of _walkPath is the session's.)
    private Point? NextTeleport(MapGrid grid, WalkSession session)
    {
        var next = _planner.NextTeleport(grid, session.Target, session.Path?.Count ?? 0, out var ahead);
        // What lies ahead is the teleport path now (monsters coming at her along it).
        if (ahead is not null)
            session.Path = ahead;
        return next;
    }

    private void WalkToCore(MapGrid grid, WalkSession session, int arriveWithin, bool fight, Func<bool>? until)
    {
        var target = session.Target;
        Step = session.Words;
        _legacy.ClearCursor();
        _movement.ClosePanels();
        var near = 0;
        var fightThrough = 0;
        // Fights from here at a pack where the next hop lands that thinned it out not at all (monsters out of reach of
        // her bolts): three, then the hop is taken all the same.
        var packsAhead = 0;
        var lastPack = (Landing: default(Point), Count: int.MaxValue);
        // The spots she teleported over a wall the map does not show from: landing on the wrong side of it, the path led
        // round and back to the same spot (the Flayer Jungle: 90 minutes of it).
        var overWalls = new List<Point>();
        var hops = 0;
        var teleportMs = 0.0;
        DateTime? hopsSince = null;
        try
        {
            while (Player().Position.DistanceTo(target) > arriveWithin && until?.Invoke() != true)
            {
                _legacy.NotePassing();
                Step = $"{session.Words} (looking round)";
                // A click near an NPC can open their dialog, which then takes the clicks: close it.
                if (_reader.ReadMenus().IsAnyPanelOpen)
                    _movement.ClosePanels();

                // MoveTo counts 3 subtiles as there: closer than that, a few tries are enough (else this loops for ever).
                if (Player().Position.DistanceTo(target) <= 3 && ++near > 3)
                    return;

                // (With the mana to teleport, nothing on the way is fought: she hops past it; only a pack where a hop
                // lands is, below.)
                // (Stage 30: the fight on the way, the pick-up, the chests and shrines and the belt are the interjections,
                // run here in that order: OncomingThreat, Loot, ShrineAndChest, BeltRefill.)
                if (fight && !_legacy.TeleportTravel(Player()))
                    _interjections.Run(new InterjectionContext(this, session, () => _legacy.Travelling && _legacy.TeleportTravel(Player())));

                // A click can take a portal or stairs on the way (a town portal left standing): the walk is over.
                if (grid.LevelAt(Player().Position) is null)
                    return;
                Step = $"{session.Words} (finding the path)";

                // Doors in sight count as passable (the map holds a closed door as solid; it is opened on the way).
                foreach (var door in _reader.ReadObjects().Where(o => o.IsDoor))
                {
                    // A door that would not open (the game never takes a click on it: one in Andariel's level) is a wall.
                    if (_legacy.IsStuckDoor(Player().Area, door.Position) && door.Mode != 2)
                        grid.Block(door.Position, radius: 2);
                    else
                        grid.Open(door.Position, radius: 2);
                }

                // Not fighting (a retreat): keep away from the monsters where the map leaves room.
                var dangers = fight ? [] : Enemies(Player().Position, 40).Select(m => m.Position).ToList();
                IReadOnlyList<Point>? found = null;
                // The last path while she is still on it (within 2 of one of its next 15 points), for 1.5 s: each step
                // searched it again (0.1 to 0.2 s, standing).
                var at = Player().Position;
                if (dangers.Count == 0 && session.LastPath is { } lastPath && Now() - session.LastPathAt < TimeSpan.FromSeconds(1.5)
                    && lastPath.Take(15).Select((p, i) => (p, i)).Where(t => t.p.DistanceTo(at) <= 2).Select(t => t.i).DefaultIfEmpty(-1).Max() is var on and >= 0)
                    found = lastPath.Skip(on).ToList();
                if (found is null)
                {
                    using (Timed($"finding the path to {target}"))
                        found = dangers.Count > 0 ? grid.FindPath(at, target, p => Danger(p, dangers)) : grid.FindPath(at, target);
                    (session.LastPath, session.LastPathAt) = (found, Now());
                }
                session.Path = found;
                var path = found ?? throw new NavigationStuckException($"No path from {Player().Position} to {target}.");
                _walk.ShowRoute(path);
                // An unwalkable target (in a wall, past the stairs) gets a path to the nearest walkable subtile: when that
                // ends where the character stands, it is as close as it gets (else this loops for ever, never "stuck").
                if (path[^1].DistanceTo(Player().Position) <= 3)
                    return;
                // Monsters standing on the way ahead: round them when there is a way not much longer; with none (a corridor
                // or doorway full of them), fighting at once instead of walking into them until the moves fail (seconds).
                (int Count, IReadOnlyList<Point>? Around)? walled;
                using (Timed("monsters on the way"))
                    walled = fight && !_legacy.TeleportTravel(Player()) && fightThrough < 3 && Enemies(Player().Position, 30).Any() ? MonstersOnWay(grid, path, target) : null;
                if (walled is { } blocked)
                {
                    if (blocked.Around is { } around)
                    {
                        path = around;
                    }
                    else
                    {
                        fightThrough++;
                        Log($"The way to {target} is walled off by {blocked.Count} monsters: fighting through.");
                        _legacy.FightNearby(12);
                        continue;
                    }
                }

                // Travelling with Teleport and the mana for it: hops along the path past the packs (walking, every pack on the
                // way was fought, and those of the Outer Steppes and the Plains of Despair sent her to town every try).
                Step = $"{session.Words} (teleporting)";
                // A pack where the next hop lands: fought from here, not teleported into (in Nightmare's Tower Cellar
                // she landed among the Countess's Dark Stalkers, and died from 89% in 3 s).
                // Where the hop really lands: the teleport path's next landing (over walls and water), not the walking
                // path's, which can lie elsewhere; she hopped into twenty Flayers the walking path did not pass. And on
                // every hop, not the first three of a trip only: after three packs fought, the 31-hop trip through
                // the Flayer Jungle checked none, and she landed in a pack (51% to 26% in two seconds).
                if (fight && _legacy.TeleportTravel(Player()) && path.Count > 8
                    && (NextTeleport(grid, session) is { } next ? [next] : path.Skip(6).Take(TeleportHop).ToList()) is var reach
                    && Enemies(Player().Position, TeleportHop + 12).Where(m => !_legacy.IsImmune(Player(), m) && !_legacy.GivenUp(m.Id))
                        .Count(m => reach.Any(p => p.DistanceTo(m.Position) <= 8)) is var waiting && waiting >= 4
                    && (packsAhead < 3 || reach[^1] != lastPack.Landing))
                {
                    // (The same landing, no fewer there after a fight: one that does nothing; three, and on.)
                    packsAhead = reach[^1] == lastPack.Landing && waiting >= lastPack.Count ? packsAhead + 1 : 0;
                    lastPack = (reach[^1], waiting);
                    // A Meteor into them first, at the pack's middle where the hop lands (they burn before she is there).
                    var hopEnd = reach[^1];
                    var there = Enemies(hopEnd, 8).Where(m => !_legacy.IsImmune(Player(), m)).ToList();
                    var middle = there.Count > 0
                        ? new Point((int)Math.Round(there.Average(m => m.Position.X)), (int)Math.Round(there.Average(m => m.Position.Y)))
                        : hopEnd;
                    var meteor = middle.DistanceTo(Player().Position) <= 25 && _legacy.MeteorAt(Player(), middle);
                    Log($"{waiting} monsters where the next teleport lands: {(meteor ? $"a Meteor at {middle}, then " : "")}fighting them from here first.");
                    _legacy.FightNearby(TeleportHop + 12);
                    continue;
                }

                // Along the teleport path first (over walls, water and the void: the hops a cast reaches); a hop that
                // fails leaves that landing out, and the hop along the walking path is tried.
                if (_legacy.TeleportTravel(Player()) && path.Count > 8 && NextTeleport(grid, session) is { } landing)
                {
                    if (_teleport.TimedTeleport(landing, ref teleportMs, raw: true))
                    {
                        session.Failures = 0;
                        hops++;
                        hopsSince ??= Now();
                        continue;
                    }

                    _planner.RejectLanding(Player().Area, landing);
                    Log($"The teleport to {landing} did not move her: that landing is left out of the teleport path.");
                }

                if (_legacy.TeleportTravel(Player()) && path.Count > 12
                    && path.Take(Math.Min(TeleportHop, path.Count)).Skip(6).Where(grid.IsWalkable).LastOrDefault() is { } hop && hop != default
                    && (_teleport.TimedTeleport(hop, ref teleportMs) || (path.Take(Math.Min(TeleportHop / 2 + 3, path.Count)).Skip(5).Where(grid.IsWalkable).LastOrDefault() is { } nearer
                    && nearer != default && _teleport.TimedTeleport(nearer, ref teleportMs))))
                {
                    session.Failures = 0;
                    hops++;
                    hopsSince ??= Now();
                    continue;
                }

                var step = path[Math.Min(WalkMobility.StepLength, path.Count - 1)];
                using (Timed("a door on the way"))
                    _legacy.OpenDoorInWay(path);
                Step = $"{session.Words} (moving to {step}, {path.Count} steps left, at {Player().Position})";
                if (_walk.FollowPath(path, WalkMobility.StepLength, fight && (!_legacy.Travelling || !_legacy.TeleportTravel(Player())) ? _legacy.MonsterToFight : null))
                {
                    session.Failures = 0;
                }
                else if (++session.Failures >= 10)
                {
                    _legacy.Screenshot("stuck");
                    throw new NavigationStuckException($"Stuck at {Player().Position} on the way to {target}.");
                }
                else if (session.Failures % 3 == 0 && !_legacy.OpeningDoor
                         && _reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && Player().Position.DistanceTo(o.Position) <= 6)
                             .MinBy(o => Player().Position.DistanceTo(o.Position)) is { } door)
                {
                    // A closed door is what is in the way.
                    Log($"Blocked by a {door.Class}: opening it.");
                    _legacy.OpenBlockingDoor(door);
                }
                else if (session.Failures % 3 == 0 && _movement.CanCast(Player(), SkillId.Teleport, fleeing: false)
                         && path.Skip(6).Take(20).Where(grid.IsWalkable).LastOrDefault() is { } beyond && beyond != default
                         && _teleport.TeleportTo(beyond))
                {
                    // A wall the map does not show (the Durance of Hate's first level: a row the map has open, which she
                    // walked into for five minutes): teleported over it, along the path.
                    session.Failures = 0;
                    var from = Player().Position;
                    var before = overWalls.Count(p => p.DistanceTo(from) <= 6);
                    overWalls.Add(from);
                    Log($"Blocked: teleported over it to {beyond}.");
                    if (before >= 2)
                    {
                        _legacy.Screenshot("stuck");
                        throw new NavigationStuckException($"Blocked at {from} on the way to {target} for the third time, though she teleported over it each time.");
                    }
                    if (before == 1)
                    {
                        // Back at the same wall: the map's way through it is no way; another is looked for.
                        grid.Block(path[Math.Min(4, path.Count - 1)], radius: 2);
                        session.LastPath = null;
                        Log($"Back at the same hidden wall: blocking it on the map, looking for another way to {target}.");
                    }
                }
                else if (session.Failures % 3 == 0)
                {
                    // Something the map does not show is in the way (a unit, a barrel): step back a little in a free
                    // direction, and go round the spot.
                    var here = Player().Position;
                    var ahead = path[Math.Min(3, path.Count - 1)];
                    // Her own mercenary in the way (in a doorway: he does not step aside): back the way she came, so he
                    // follows her out of it into the open, where she goes round him. Anything else: blocked on the map.
                    var mercenaryInWay = _reader.ReadMonsters().Any(m => m.IsMercenary && m.Position.DistanceTo(here) <= 4
                        && m.Position.DistanceTo(ahead) < here.DistanceTo(ahead));
                    if (!mercenaryInWay)
                        grid.Block(ahead, radius: 1);
                    var (ax, ay) = (ahead.X - here.X, ahead.Y - here.Y);
                    var length = Math.Max(1, Math.Sqrt(ax * ax + ay * ay));
                    var straightBack = new Point(here.X - (int)Math.Round(ax / length * 8), here.Y - (int)Math.Round(ay / length * 8));
                    var back = (mercenaryInWay && grid.IsWalkable(straightBack) ? [straightBack] : Array.Empty<Point>())
                        .Concat(new[] { (6, 0), (-6, 0), (0, 6), (0, -6), (5, 5), (-5, -5), (5, -5), (-5, 5) }
                            .Select(d => new Point(here.X + d.Item1, here.Y + d.Item2))
                            .Where(grid.IsWalkable)
                            .OrderBy(p => mercenaryInWay ? -p.DistanceTo(ahead) : Random.Shared.Next()))
                        .FirstOrDefault();
                    if (back != default)
                    {
                        _walk.MoveTo(back);
                        if (mercenaryInWay)
                        {
                            Log("Her mercenary is in the way: backing off for him to follow.");
                            _clock.Sleep(TimeSpan.FromMilliseconds(800), "WalkToCore");
                        }
                    }
                    Log($"Blocked at {here}: going round.");
                }
            }
        }
        finally
        {
            if (hops > 0 && hopsSince is not null)
            {
                // (Stage 28: the line and the telemetry are the TeleportMobility's.)
                _teleport.EndTrip(target, hops, teleportMs);
            }
        }
    }

    // How much a subtile near monsters costs on a retreat: up to 60 for one next to a monster, nothing from 15 away.
    // The monsters on the next 25 steps of the path (within 2 of it), and a way round them (each subtile within 2 of one
    // made very dear) when one exists that is at most 40 steps longer and keeps off them; null when none is on the way.
    private (int Count, IReadOnlyList<Point>? Around)? MonstersOnWay(MapGrid grid, IReadOnlyList<Point> path, Point target)
    {
        var me = Player().Position;
        var monsters = Enemies(me, 30).Select(m => m.Position).ToList();
        return MonstersOnWay(grid, me, monsters, path, target);
    }

    /// <summary>
    /// The monsters (at <paramref name="monsters"/>) standing on the next 25 steps of <paramref name="path"/> (within 2
    /// of it), and a way round them from <paramref name="me"/> when one exists that is at most 40 steps longer and keeps
    /// off them; null when none is on the way.
    /// </summary>
    public static (int Count, IReadOnlyList<Point>? Around)? MonstersOnWay(MapGrid grid, Point me, IReadOnlyList<Point> monsters,
        IReadOnlyList<Point> path, Point target)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(monsters);
        ArgumentNullException.ThrowIfNull(path);
        if (monsters.Count == 0)
            return null;
        static bool On(Point p, IReadOnlyList<Point> at) => at.Any(m => p.DistanceTo(m) < 2);
        var ahead = path.Take(25).ToList();
        var blocking = monsters.Where(m => ahead.Any(p => p.DistanceTo(m) < 2)).ToList();
        if (blocking.Count == 0)
            return null;
        var around = grid.FindPath(me, target, p => On(p, monsters) ? 1000f : 0f);
        var clear = around is not null && around.Count <= path.Count + 40 && !around.Take(25).Any(p => On(p, monsters));
        return (blocking.Count, clear ? around : null);
    }

    /// <summary>How much a subtile near <paramref name="monsters"/> costs on a retreat: up to 60 for one next to a monster, nothing from 15 away.</summary>
    public static float Danger(Point p, IReadOnlyList<Point> monsters)
    {
        ArgumentNullException.ThrowIfNull(monsters);
        var cost = 0f;
        foreach (var m in monsters)
        {
            var d = (float)p.DistanceTo(m);
            if (d < 15)
                cost += (15 - d) * 4;
        }

        return cost;
    }
}
