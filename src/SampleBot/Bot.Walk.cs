using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // ---- Moving ----

    // What she walks to, for the panel: given by the caller, else what stands at the spot.
    private string _walkingToName = "";

    // The walk in words: "walking to Akara", but "walking on through KurastDocks" when no place has a name there.
    private string WalkingWords => _walkingToName.StartsWith("on through ") ? $"walking {_walkingToName}" : $"walking to {_walkingToName}";

    /// <summary>What is at a spot, by name: an NPC, an object, an item on the ground, a monster; else the spot itself.</summary>
    public string Describe(Point at)
    {
        try
        {
            if (reader.ReadMonsters().Where(m => m.Position.DistanceTo(at) <= 4).MinBy(m => m.Position.DistanceTo(at)) is { } who)
                return who.IsFriendlyNpc ? who.Class.ToString()
                    : who.IsMercenary ? "her mercenary"
                    : $"{(who.Type == MonsterType.Normal ? "" : who.Type + " ")}{who.Class}";
            if (reader.ReadObjects().Where(o => o.Position.DistanceTo(at) <= 4).MinBy(o => o.Position.DistanceTo(at)) is { } thing)
                return $"the {thing.Class}";
            if (reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Ground && i.Position.DistanceTo(at) <= 3)
                    .MinBy(i => i.Position.DistanceTo(at)) is { } item)
                return item.Class == ItemId.Gold ? "gold on the ground" : $"a {item.Quality} {item.Class} on the ground";
            // The map: a way to another level, an NPC's or object's place, near the spot or else the nearest named one.
            var me = reader.ReadMainPlayer();
            if (me is not null && Act.Levels.FirstOrDefault(l => l.Id == me.Area) is { } level)
            {
                var named = level.Exits.Select(e => (Name: $"the way to {e.Destination}", e.Position))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Npc && Enum.IsDefined((MonsterId)p.ClassId))
                        .Select(p => (Name: ((MonsterId)p.ClassId).ToString(), p.Position)))
                    .Concat(level.Presets.Where(p => p.Kind == PresetKind.Object && Enum.IsDefined((ObjectId)p.ClassId))
                        .Select(p => (Name: $"the {(ObjectId)p.ClassId}", p.Position)))
                    .MinBy(n => n.Position.DistanceTo(at));
                if (named.Name is { } name)
                    return named.Position.DistanceTo(at) <= 8 ? name
                        : named.Position.DistanceTo(at) <= 30 ? $"a spot near {name}"
                        : $"on through {me.Area}";
            }

            if (me is not null)
                return $"on through {me.Area}";
        }
        catch (Exception e) when (e is not BotStopped)
        {
        }

        return "a spot ahead";
    }

    /// <summary>Walks along a path to <paramref name="target"/>, a few subtiles at a time, fighting on the way when asked.</summary>
    public void WalkTo(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until = null, string? what = null)
    {
        // (The overlay draws the way while she is on it: teleporting, she never walked a path, and the gold markers
        // were never set; the violet hops went out 3 s after the last, at each fight or pick-up on the way.)
        var outer = WalkingTo;
        var outerName = _walkingToName;
        // A hit noted on an earlier walk is not this one's to answer: set while teleporting (that walk never fights) or
        // on the last step before a walk ended, it stayed, and the next game's first walk in town "fought back" at full
        // life (run2254: hit in the Pit at 02:41:19, left the game, "Hit while walking (life 100%)" in the Rogue
        // Encampment at 02:42:38). A walk inside a walk (a pick-up on the way) keeps the outer walk's.
        if (outer is null)
            _hitWhileWalking = false;
        WalkingTo = target;
        _walkingToName = what ?? Describe(target);
        try
        {
            WalkToCore(grid, target, arriveWithin, fight, until);
        }
        finally
        {
            WalkingTo = outer;
            _walkingToName = outerName;
        }
    }

    /// <summary>Where <see cref="WalkTo"/> is taking her now; null when she is not on her way anywhere.</summary>
    public Point? WalkingTo { get; private set; }

    private void WalkToCore(MapGrid grid, Point target, int arriveWithin, bool fight, Func<bool>? until)
    {
        Step = WalkingWords;
        ClearCursor();
        ClosePanels();
        var failures = 0;
        var near = 0;
        var fightThrough = 0;
        // Fights from here at a pack where the next hop lands that thinned it out not at all (monsters out of reach of
        // her bolts): three, then the hop is taken all the same.
        var packsAhead = 0;
        var lastPack = (Landing: default(Point), Count: int.MaxValue);
        // The spots she teleported over a wall the map does not show from: landing on the wrong side of it, the path led
        // round and back to the same spot (the Flayer Jungle: 90 minutes of it).
        var overWalls = new List<Point>();
        IReadOnlyList<Point>? lastPath = null;
        var lastPathAt = DateTime.MinValue;
        var hops = 0;
        var teleportMs = 0.0;
        DateTime? hopsSince = null;
        try
        {
            while (Player().Position.DistanceTo(target) > arriveWithin && until?.Invoke() != true)
            {
                if (_passed is { Count: < 20000 })
                    _passed.Add(Player().Position);
                Step = $"{WalkingWords} (looking round)";
                // A click near an NPC can open their dialog, which then takes the clicks: close it.
                if (reader.ReadMenus().IsAnyPanelOpen)
                    ClosePanels();

                // MoveTo counts 3 subtiles as there: closer than that, a few tries are enough (else this loops for ever).
                if (Player().Position.DistanceTo(target) <= 3 && ++near > 3)
                    return;

                // (With the mana to teleport, nothing on the way is fought: she hops past it; only a pack where a hop
                // lands is, below.)
                if (fight && !TeleportTravel(Player()))
                {
                    // Travelling: only monsters worth their experience, unless a crowd hems the character in or the way is
                    // blocked (then everything close).
                    var me = Player();
                    // (Or being hurt: what is run past still shoots from behind, the skeleton mages of the Jail.)
                    // (Or hit on the way, by whatever it was: one passed over as too low to be worth it hits back all the same.)
                    var hemmed = failures > 0 || Enemies(me.Position, 5).Count() >= 4 || me.LifePercent < 75 || _hitWhileWalking;
                    if (_hitWhileWalking)
                        Log($"Hit while walking (life {me.LifePercent}%): fighting back.");
                    _hitWhileWalking = false;
                    using (new Timed("looking for a fight on the way"))
                    {
                        // Monsters coming at her from where she is going: fought first and at once, whatever their
                        // level, and from further (25), before they reach her (walked or teleported past, they met her
                        // head on: a pack of World Killers in the River of Flame).
                        var oncoming = Oncoming(me.Position, target, lastPath).Where(m => !IsImmune(me, m) && !GivenUp(m.Id) && !Hopeless(me, m)).Select(m => m.Id).ToHashSet();
                        if (oncoming.Count > 0)
                        {
                            Log($"{oncoming.Count} coming at her along the way ahead: fighting them first.");
                            FightNearby(OncomingRange, m => oncoming.Contains(m.Id));
                            me = Player();
                        }

                        if (!_travelling || hemmed)
                            FightNearby(_travelling && me.LifePercent >= 75 ? 8 : FightRange);
                        else if (!TeleportTravel(me))
                            FightNearby(FightRange, m => GivesExperience(me, m));
                    }
                    Step = $"{WalkingWords} (picking up)";
                    using (new Timed("picking up on the way"))
                        PickUpNearby();
                    // (Travelling by teleport: no detours to chests and shrines, no belt refills between the hops;
                    // levelling still takes them.)
                    if (_travelling && TeleportTravel(Player()))
                    {
                        Step = $"{WalkingWords} (shrines)";
                        using (new Timed("shrines on the way"))
                            UseNearbyObjects(shrinesOnly: true);
                    }
                    else
                    {
                        Step = $"{WalkingWords} (chests and shrines)";
                        using (new Timed("chests and shrines on the way"))
                            UseNearbyObjects();
                        Step = $"{WalkingWords} (refilling the belt)";
                        using (new Timed("refilling the belt on the way"))
                            RefillBeltWhenQuiet();
                    }
                }

                // A click can take a portal or stairs on the way (a town portal left standing): the walk is over.
                if (grid.LevelAt(Player().Position) is null)
                    return;
                Step = $"{WalkingWords} (finding the path)";

                // Doors in sight count as passable (the map holds a closed door as solid; it is opened on the way).
                foreach (var door in reader.ReadObjects().Where(o => o.IsDoor))
                {
                    // A door that would not open (the game never takes a click on it: one in Andariel's level) is a wall.
                    if (_stuckDoors.Contains((Player().Area, door.Position)) && door.Mode != 2)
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
                if (dangers.Count == 0 && lastPath is not null && DateTime.UtcNow - lastPathAt < TimeSpan.FromSeconds(1.5)
                    && lastPath.Take(15).Select((p, i) => (p, i)).Where(t => t.p.DistanceTo(at) <= 2).Select(t => t.i).DefaultIfEmpty(-1).Max() is var on and >= 0)
                    found = lastPath.Skip(on).ToList();
                if (found is null)
                {
                    using (new Timed($"finding the path to {target}"))
                        found = dangers.Count > 0 ? grid.FindPath(at, target, p => Danger(p, dangers)) : grid.FindPath(at, target);
                    (lastPath, lastPathAt) = (found, DateTime.UtcNow);
                }
                (_walkTarget, _walkPath) = (target, found);
                var path = found ?? throw new Stuck($"No path from {Player().Position} to {target}.");
                (Route, RouteAt) = (path, DateTime.UtcNow);
                // An unwalkable target (in a wall, past the stairs) gets a path to the nearest walkable subtile: when that
                // ends where the character stands, it is as close as it gets (else this loops for ever, never "stuck").
                if (path[^1].DistanceTo(Player().Position) <= 3)
                    return;
                // Monsters standing on the way ahead: round them when there is a way not much longer; with none (a corridor
                // or doorway full of them), fighting at once instead of walking into them until the moves fail (seconds).
                (int Count, IReadOnlyList<Point>? Around)? walled;
                using (new Timed("monsters on the way"))
                    walled = fight && !TeleportTravel(Player()) && fightThrough < 3 && Enemies(Player().Position, 30).Any() ? MonstersOnWay(grid, path, target) : null;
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
                        FightNearby(12);
                        continue;
                    }
                }

                // Travelling with Teleport and the mana for it: hops along the path past the packs (walking, every pack on the
                // way was fought, and those of the Outer Steppes and the Plains of Despair sent her to town every try).
                Step = $"{WalkingWords} (teleporting)";
                // A pack where the next hop lands: fought from here, not teleported into (in Nightmare's Tower Cellar
                // she landed among the Countess's Dark Stalkers, and died from 89% in 3 s).
                // Where the hop really lands: the teleport path's next landing (over walls and water), not the walking
                // path's, which can lie elsewhere; she hopped into twenty Flayers the walking path did not pass. And on
                // every hop, not the first three of a trip only: after three packs fought, the 31-hop trip through
                // the Flayer Jungle checked none, and she landed in a pack (51% to 26% in two seconds).
                if (fight && TeleportTravel(Player()) && path.Count > 8
                    && (NextTeleport(grid, target) is { } next ? [next] : path.Skip(6).Take(TeleportHop).ToList()) is var reach
                    && Enemies(Player().Position, TeleportHop + 12).Where(m => !IsImmune(Player(), m) && !GivenUp(m.Id))
                        .Count(m => reach.Any(p => p.DistanceTo(m.Position) <= 8)) is var waiting && waiting >= 4
                    && (packsAhead < 3 || reach[^1] != lastPack.Landing))
                {
                    // (The same landing, no fewer there after a fight: one that does nothing; three, and on.)
                    packsAhead = reach[^1] == lastPack.Landing && waiting >= lastPack.Count ? packsAhead + 1 : 0;
                    lastPack = (reach[^1], waiting);
                    // A Meteor into them first, at the pack's middle where the hop lands (they burn before she is there).
                    var hopEnd = reach[^1];
                    var there = Enemies(hopEnd, 8).Where(m => !IsImmune(Player(), m)).ToList();
                    var middle = there.Count > 0
                        ? new Point((int)Math.Round(there.Average(m => m.Position.X)), (int)Math.Round(there.Average(m => m.Position.Y)))
                        : hopEnd;
                    var meteor = middle.DistanceTo(Player().Position) <= 25 && Combat.MeteorAt(this, Player(), middle);
                    Log($"{waiting} monsters where the next teleport lands: {(meteor ? $"a Meteor at {middle}, then " : "")}fighting them from here first.");
                    FightNearby(TeleportHop + 12);
                    continue;
                }

                // Along the teleport path first (over walls, water and the void: the hops a cast reaches); a hop that
                // fails leaves that landing out, and the hop along the walking path is tried.
                if (TeleportTravel(Player()) && path.Count > 8 && NextTeleport(grid, target) is { } landing)
                {
                    if (TimedTeleport(landing, ref teleportMs, raw: true))
                    {
                        failures = 0;
                        hops++;
                        hopsSince ??= DateTime.UtcNow;
                        continue;
                    }

                    _badLandings.Add((Player().Area, landing));
                    _teleportPath = null;
                    Log($"The teleport to {landing} did not move her: that landing is left out of the teleport path.");
                }

                if (TeleportTravel(Player()) && path.Count > 12
                    && path.Take(Math.Min(TeleportHop, path.Count)).Skip(6).Where(grid.IsWalkable).LastOrDefault() is { } hop && hop != default
                    && (TimedTeleport(hop, ref teleportMs) || (path.Take(Math.Min(TeleportHop / 2 + 3, path.Count)).Skip(5).Where(grid.IsWalkable).LastOrDefault() is { } nearer
                    && nearer != default && TimedTeleport(nearer, ref teleportMs))))
                {
                    failures = 0;
                    hops++;
                    hopsSince ??= DateTime.UtcNow;
                    continue;
                }

                var step = path[Math.Min(StepLength, path.Count - 1)];
                using (new Timed("a door on the way"))
                    OpenDoorInWay(path);
                Step = $"{WalkingWords} (moving to {step}, {path.Count} steps left, at {Player().Position})";
                if (FollowPath(path, StepLength, fight && (!_travelling || !TeleportTravel(Player())) ? MonsterToFight : null))
                {
                    failures = 0;
                }
                else if (++failures >= 10)
                {
                    Screenshot("stuck");
                    throw new Stuck($"Stuck at {Player().Position} on the way to {target}.");
                }
                else if (failures % 3 == 0 && !_openingDoor
                         && reader.ReadObjects().Where(o => o.IsDoor && o.IsSelectable && Player().Position.DistanceTo(o.Position) <= 6)
                             .MinBy(o => Player().Position.DistanceTo(o.Position)) is { } door)
                {
                    // A closed door is what is in the way.
                    Log($"Blocked by a {door.Class}: opening it.");
                    _openingDoor = true;
                    try
                    {
                        UseObject(door.Class, until: () => !reader.ReadObjects().Any(o => o.Id == door.Id && o.IsSelectable), only: door.Id);
                    }
                    finally
                    {
                        _openingDoor = false;
                    }
                }
                else if (failures % 3 == 0 && CanCast(Player(), SkillId.Teleport)
                         && path.Skip(6).Take(20).Where(grid.IsWalkable).LastOrDefault() is { } beyond && beyond != default
                         && TeleportTo(beyond))
                {
                    // A wall the map does not show (the Durance of Hate's first level: a row the map has open, which she
                    // walked into for five minutes): teleported over it, along the path.
                    failures = 0;
                    var from = Player().Position;
                    var before = overWalls.Count(p => p.DistanceTo(from) <= 6);
                    overWalls.Add(from);
                    Log($"Blocked: teleported over it to {beyond}.");
                    if (before >= 2)
                    {
                        Screenshot("stuck");
                        throw new Stuck($"Blocked at {from} on the way to {target} for the third time, though she teleported over it each time.");
                    }
                    if (before == 1)
                    {
                        // Back at the same wall: the map's way through it is no way; another is looked for.
                        grid.Block(path[Math.Min(4, path.Count - 1)], radius: 2);
                        lastPath = null;
                        Log($"Back at the same hidden wall: blocking it on the map, looking for another way to {target}.");
                    }
                }
                else if (failures % 3 == 0)
                {
                    // Something the map does not show is in the way (a unit, a barrel): step back a little in a free
                    // direction, and go round the spot.
                    var here = Player().Position;
                    var ahead = path[Math.Min(3, path.Count - 1)];
                    // Her own mercenary in the way (in a doorway: he does not step aside): back the way she came, so he
                    // follows her out of it into the open, where she goes round him. Anything else: blocked on the map.
                    var mercenaryInWay = reader.ReadMonsters().Any(m => m.IsMercenary && m.Position.DistanceTo(here) <= 4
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
                        MoveTo(back);
                        if (mercenaryInWay)
                        {
                            Log("Her mercenary is in the way: backing off for him to follow.");
                            Clock.Sleep(TimeSpan.FromMilliseconds(800), "WalkToCore");
                        }
                    }
                    Log($"Blocked at {here}: going round.");
                }
            }
        }
        finally
        {
            if (hops > 0 && hopsSince is { } since)
            {
                Log($"Teleported {hops} times on the way to {target}: a cast {teleportMs / hops / 1000:F2} s, "
                    + $"between hops {(hops > 1 ? _hopGapMs / (hops - 1) / 1000 : 0):F2} s, {_failedHops} casts that did not move her ({_failedHopMs / 1000:F1} s).");
                _hopGapMs = _failedHopMs = 0;
                _failedHops = 0;
                _lastHopEnd = null;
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
        if (monsters.Count == 0)
            return null;
        static bool On(Point p, List<Point> at) => at.Any(m => p.DistanceTo(m) < 2);
        var ahead = path.Take(25).ToList();
        var blocking = monsters.Where(m => ahead.Any(p => p.DistanceTo(m) < 2)).ToList();
        if (blocking.Count == 0)
            return null;
        var around = grid.FindPath(me, target, p => On(p, monsters) ? 1000f : 0f);
        var clear = around is not null && around.Count <= path.Count + 40 && !around.Take(25).Any(p => On(p, monsters));
        return (blocking.Count, clear ? around : null);
    }

    private static float Danger(Point p, List<Point> monsters)
    {
        var cost = 0f;
        foreach (var m in monsters)
        {
            var d = (float)p.DistanceTo(m);
            if (d < 15)
                cost += (15 - d) * 4;
        }

        return cost;
    }

    /// <summary>Subtiles in a tile: how far ahead on the path each move aims.</summary>
    public const int TileSubtiles = 5;

    /// <summary>
    /// Walks along <paramref name="path"/> (from the player) to its point <paramref name="upTo"/> steps on: every move
    /// aims one tile ahead of where the player is on the path, so the character keeps to the path (round corners and
    /// walls as the search found it) instead of the game's own way to a farther point. True when it got there, or at
    /// least nearer, within 2.5 seconds.
    /// </summary>
    public bool FollowPath(IReadOnlyList<Point> path, int upTo, Func<bool>? interrupt = null)
    {
        (Route, RouteAt) = (path, DateTime.UtcNow);
        var last = Math.Min(upTo, path.Count - 1);
        var goal = path[last];
        var start = Player().Position;
        var lifeAtStart = Player().GetStat(StatId.Life) ?? 0;
        var stepStart = DateTime.UtcNow;
        // (The game's reads of the cursor and keys at the step's start: a stall logs them again, to see whether the game
        // still asks for the cursor.)
        var callsAtStart = hook?.Calls();
        var deadline = DateTime.UtcNow.AddSeconds(2.5);
        var at = 0;
        // A step's goal short of the path's end counts reached 4 off, so the next step's move comes while she still walks
        // (reached at 2, she stopped there each step: half a second idle each).
        var reachedWithin = last < path.Count - 1 ? 4 : 2;
        while (DateTime.UtcNow < deadline)
        {
            var player = Player();
            if (player.Position.DistanceTo(goal) <= reachedWithin)
            {
                // Short of the path's end: one more move a step further on along it (in a straight line from her), so she
                // runs on while the walk looks round between steps (the last move aimed at this goal, 4 off: she
                // stopped there whenever the look took longer, half a second standing a step).
                if (last < path.Count - 1 && path[Math.Min(last + StepLength, path.Count - 1)] is var on
                    && GridHere().IsLineClear(player.Position, on))
                {
                    Aim(player.Position, on, aimHeight: 0);
                    Press(Keys.ForceMove);
                }

                return true;
            }

            // Hit on the way (life down, an enemy close): noted, and the walk fights back after this step. (The step goes
            // on: ending it at once, as progress, looped for ever without a move when nothing could be fought, a pack
            // behind a wall in Tal Rasha's tomb.)
            if ((player.GetStat(StatId.Life) ?? 0) < lifeAtStart && Enemies(player.Position, 12).Any())
                _hitWhileWalking = true;
            // A monster to fight in range: the step ends there (counted as progress once she has moved a little), not
            // walked to its end first (a second or two before the first cast).
            Where = "walking: looking for a fight";
            if (interrupt is not null && player.Position.DistanceTo(start) >= 2 && interrupt())
                return true;

            Where = "walking: potions";
            DrinkIfNeeded(player);
            Where = "walking: the next move";
            // Where the player is on the path (never back; a few steps on at a time, so a later stretch close through a
            // wall at a bend does not count), and the point a tile on from there.
            for (var i = at + 1; i <= Math.Min(last, at + 8); i++)
            {
                if (path[i].DistanceTo(player.Position) <= path[at].DistanceTo(player.Position))
                    at = i;
            }

            NoteFirstMove(player.Area, "walking");

            // Not a subtile moved after 0.4 s of pressing: the step ends (she stood 2.5 s pressing move, a dialog or a
            // panel in the way of the keys), and the walk looks again.
            if (DateTime.UtcNow - stepStart > TimeSpan.FromMilliseconds(400) && player.Position == start)
            {
                var panel = reader.ReadMenus().IsAnyPanelOpen;
                // (Why she stood: logged to find the cause of these stalls.)
                Log($"Walk stalled at {player.Position} (mode {player.Mode}) aiming at {path[Math.Min(at + TileSubtiles, last)]}: "
                    + $"walkable {GridHere().IsWalkable(path[Math.Min(at + TileSubtiles, last)])}, panel {panel}, "
                    + $"monsters within 3: {Enemies(player.Position, 3).Count()}, objects within 3: "
                    + $"{string.Join("/", reader.ReadObjects().Where(o => o.Position.DistanceTo(player.Position) <= 3).Select(o => o.Class))}, "
                    + $"the game's flags on the way: {StallFlags(player.Position, path[Math.Min(at + TileSubtiles, last)])}.");
                Log($"Walk stalled: {StallInput(player, callsAtStart)}.");
                if (panel)
                    ClosePanels();
                else
                    // A panel the flags do not show (the mercenary's: open over the left half in Harrogath, the walk
                    // stalled under it three times and the game was left): Space closes every panel, and does nothing
                    // with none open.
                    input.PressKey(0x20);
                return false;
            }

            Aim(player.Position, path[Math.Min(at + TileSubtiles, last)], aimHeight: 0);
            Press(Keys.ForceMove);
            Clock.Sleep(TimeSpan.FromMilliseconds(120), "FollowPath");
        }

        return Player().Position.DistanceTo(goal) < start.DistanceTo(goal) - 2;
    }

    public bool MoveTo(Point point)
    {
        var start = Player().Position;
        var began = DateTime.UtcNow;
        var deadline = DateTime.UtcNow.AddSeconds(2.5);
        while (DateTime.UtcNow < deadline)
        {
            var player = Player();
            if (player.Position.DistanceTo(point) <= 3)
                return true;
            // Not a subtile moved after 0.4 s of pressing (against a wall the map does not show, a monster in the way):
            // given up, not pressed for the whole 2.5 s (4.5 s stood "round the wall" in a fight, twice over).
            if (DateTime.UtcNow - began > TimeSpan.FromMilliseconds(400) && player.Position == start)
                return false;
            DrinkIfNeeded(player);
            Aim(player.Position, point, aimHeight: 0);
            Press(Keys.ForceMove);
            Clock.Sleep(TimeSpan.FromMilliseconds(120), "MoveTo");
        }

        return Player().Position.DistanceTo(point) < start.DistanceTo(point) - 2;
    }

    // ---- Exploring ----

    // Where she stood on her way while exploring a level (each step of a walk), for the rooms passed through; null otherwise.
    private List<Point>? _passed;

    // How near the middle of a room she has to come for it to count as looked at (its monsters read from the game).
    private const int RoomSeenWithin = 35;

    /// <summary>Visits every room of the player's level (nearest first), fighting what it meets, until <paramref name="until"/> holds.</summary>
    public void ExploreLevel(Func<bool>? until = null)
    {
        var level = Act[Player().Area];
        var grid = new MapGrid(level);
        if (!grid.IsWalkable(Player().Position) && grid.NearestWalkable(Player().Position, 5) is null)
            throw new BotStopped($"The player at {Player().Position} is not on the generated {level.Id}: the map does not match the game.");

        var rooms = level.Rooms
            .Select(r => grid.NearestWalkable(level.ToWorld(RoomCentre(level, r)), 25))
            .OfType<Point>()
            .Where(p => grid.FindPath(Player().Position, p) is not null)
            .ToList();
        var visited = new HashSet<int>();
        _passed = [];
        var quietRooms = 0;
        DateTime? roomDone = null;
        while (visited.Count < rooms.Count && until?.Invoke() != true)
        {
            // While levelling, 15 rooms in a row without a monster in sight: this game's monsters here are dead.
            if (until is not null && quietRooms >= 15)
            {
                Log($"{level.Id}: no monster in the last {quietRooms} rooms; it looks cleared.");
                break;
            }

            if (roomDone is { } done && (DateTime.UtcNow - done).TotalMilliseconds > 100)
                Log($"Slow: {(DateTime.UtcNow - done).TotalMilliseconds:F0} ms between two rooms.");
            var here = Player().Position;
            // A room is not for walking into: it is a place monsters may be, and the game holds the monsters of the rooms
            // round her (read up to 70 off). Every room she passed within 35 of the middle of (on the way to another, or
            // arrived at) is looked at: what was in it was seen, and gone after (the walk to the nearest seen monster
            // below). Walking to the middle of each one made a zigzag of the whole level.
            _passed.Add(here);
            var passedBy = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i) && _passed.Any(p => p.DistanceTo(rooms[i]) <= RoomSeenWithin)).ToList();
            visited.UnionWith(passedBy);
            _passed.Clear();
            if (visited.Count >= rooms.Count)
                break;
            // Monsters in sight beyond the fight's reach (the game holds those within a few rooms of her): the room by the
            // nearest of them next, not the nearest room (every room of Tal Rasha's tomb was walked while farming). The
            // walk there fights them on the way.
            var unvisited = Enumerable.Range(0, rooms.Count).Where(i => !visited.Contains(i)).ToList();
            var seen = Enemies(here, 70).Where(m => here.DistanceTo(m.Position) > FightRange).MinBy(m => here.DistanceTo(m.Position));
            var next = seen is not null
                ? unvisited.MinBy(i => seen.Position.DistanceTo(rooms[i]))
                : unvisited.MinBy(i => here.DistanceTo(rooms[i]));
            Log($"{level.Id}: room {visited.Count + 1} of {rooms.Count}{(seen is not null ? $" (towards {seen.Class}, {here.DistanceTo(seen.Position):F0} away)" : "")}.");
            TownChores.CheckMercenaryKind(this);
            try
            {
                WalkTo(grid, rooms[next], arriveWithin: 8, fight: true, until: until);
            }
            catch (Stuck stuck)
            {
                Log($"{stuck.Message} Skipping the room.");
            }

            roomDone = DateTime.UtcNow;

            // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
            if (LowestDurability() < 0.15 && !_retreating && DateTime.UtcNow > _nextRepairTrip
                && reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() >= 200 && RepairsAffordable())
            {
                _nextRepairTrip = DateTime.UtcNow.AddMinutes(10);
                throw new NeedTown($"Equipment is nearly broken ({LowestDurability():P0} durability left): to town for repairs.");
            }
            quietRooms = Enemies(Player().Position, 35).Any() ? 0 : quietRooms + 1;
            here = Player().Position;
            for (var i = 0; i < rooms.Count; i++)
            {
                if (here.DistanceTo(rooms[i]) <= RoomSeenWithin)
                    visited.Add(i);
            }

            visited.Add(next);
        }

        _passed = null;
        if (until?.Invoke() != true)
            FightNearby(range: 30);
    }

    public static Point RoomCentre(MapLevel level, MapRoom room) => new(
        (room.Bounds.X - level.Bounds.X) * MapLevel.SubtilesPerTile + room.Bounds.Width * MapLevel.SubtilesPerTile / 2,
        (room.Bounds.Y - level.Bounds.Y) * MapLevel.SubtilesPerTile + room.Bounds.Height * MapLevel.SubtilesPerTile / 2);

    /// <summary>The walkable grid of the player's level, made once per level.</summary>
    public MapGrid GridHere()
    {
        var level = Act[Player().Area];
        if (_grid?.Levels[0] != level)
        {
            _grid = new MapGrid(level);
            _liveRead = DateTime.MinValue;
        }

        OverlayLiveCollision(_grid);
        return _grid;
    }

    // What the game makes of the bot's input while a walk stalls (mode 5 for 40 s after a swap, every move key ignored
    // until a new game, cause not yet known): its reads of the cursor and keys since the step began, what it hovers,
    // whether the aim reaches it (a town NPC near her peeked at), the move key, the window.
    private string StallInput(MainPlayer player, (int Cursor, int KeyState, int AsyncKeyState, int CursorInfo, int MessagePos, int KeyboardState, int RawInput)? callsAtStart)
    {
        var hover = reader.ReadHover();
        var npc = reader.ReadMonsters().Where(m => player.Position.DistanceTo(m.Position) is > 2 and < 16)
            .OrderBy(m => player.Position.DistanceTo(m.Position)).FirstOrDefault();
        var peeked = npc is null ? "no unit near to peek at"
            : input.Peek(Aim(player.Position, npc.Position, window.AimHeight), reader.ReadHover) is { } h
                ? $"peeking at {npc.Class} {npc.Id} hovers {h.Type} {h.Id}{(h.Id == npc.Id ? " (it)" : " (not it)")}"
                : $"peeking at {npc.Class} {npc.Id} hovers nothing";
        var reads = hook is { } installed && callsAtStart is { } was && installed.Calls() is var now
            ? $"the game's reads since the step began: cursor {now.Cursor - was.Cursor}, cursor info {now.CursorInfo - was.CursorInfo}, "
              + $"message pos {now.MessagePos - was.MessagePos}, key state {now.KeyState - was.KeyState}, async key state "
              + $"{now.AsyncKeyState - was.AsyncKeyState}, keyboard state {now.KeyboardState - was.KeyboardState}, raw input "
              + $"{now.RawInput - was.RawInput}; aim told {installed.AimOn}"
            : "no hook";
        return $"{reads}; hovered "
               + $"{(hover is { } it ? $"{it.Type} {it.Id}" : "nothing")}; {peeked}; force move key 0x{KeyOf(Keys.ForceMove):X2}; "
               + $"window foreground {Interop.GetForegroundWindow() == window.Handle}, minimized {Interop.IsIconic(window.Handle)}, "
               + $"client {window.ClientArea()}";
    }

    // The game's collision flags (hex) from one subtile to another, a subtile at a time (why a walk the map holds open
    // stalls).
    private string StallFlags(Point from, Point to)
    {
        var grid = GridHere();
        var steps = Math.Max(Math.Abs(to.X - from.X), Math.Abs(to.Y - from.Y));
        return string.Join(" ", Enumerable.Range(0, steps + 1)
            .Select(i => new Point(from.X + (to.X - from.X) * i / Math.Max(1, steps), from.Y + (to.Y - from.Y) * i / Math.Max(1, steps)))
            .Select(p => grid.LiveFlags(p) is { } f ? f.ToString("X") : "?"));
    }

    private MapGrid? _grid;
    private DateTime _liveRead = DateTime.MinValue;
    private readonly HashSet<(AreaId, Rect)> _liveLogged = [];

    // The game's own collision of the rooms loaded round her laid over the generated map (twice a second at most):
    // where the generator is wrong (a row of the Durance of Hate's first level the map holds open is a wall in the
    // game; she walked into it for five minutes) the walk goes by what is really there. A room that differs is logged
    // once, with the subtiles.
    private void OverlayLiveCollision(MapGrid grid)
    {
        if (DateTime.UtcNow - _liveRead < TimeSpan.FromMilliseconds(500))
            return;
        _liveRead = DateTime.UtcNow;
        foreach (var room in reader.ReadRoomCollisions())
        {
            if (!grid.Levels.Any(l => l.Id == room.Area))
                continue;
            var differ = grid.Overlay(room.Bounds, room.Cells);
            if (differ.Count > 0 && _liveLogged.Add((room.Area, room.Bounds)))
                Log($"The game's collision differs from the map in {differ.Count} subtiles of {room.Area}'s room at {room.Bounds.X},{room.Bounds.Y} ({room.Bounds.Width}x{room.Bounds.Height}): " +
                    string.Join(" ", differ.Take(40).Select(p => $"{p.X},{p.Y}:{(grid.IsWalkable(p) ? "open" : "wall")}")) + (differ.Count > 40 ? " ..." : ""));
        }
    }

    // How far a monster coming at her along the way is fought from, in subtiles (further than FightRange).
    private const int OncomingRange = 25;

    private Point _walkTarget;
    private IReadOnlyList<Point>? _walkPath;

    // Where each monster near her was seen last, for telling which come at her.
    private readonly Dictionary<UnitId, (Point At, DateTime When)> _lastSeenAt = [];

    /// <summary>
    /// The monsters within <see cref="OncomingRange"/> ahead of her on the way to <paramref name="target"/> (within 45°
    /// of where the path leads 10 steps on, or within 5 of the path's next 40 points) that are coming at her (moved a
    /// subtile or more towards her since last seen, in the last 3 s), or ahead and already within 12.
    /// </summary>
    private List<Monster> Oncoming(Point me, Point target, IReadOnlyList<Point>? path)
    {
        var now = DateTime.UtcNow;
        var ahead = path is { Count: > 0 } ? path[Math.Min(10, path.Count - 1)] : target;
        double ax = ahead.X - me.X, ay = ahead.Y - me.Y;
        var aheadLength = Math.Sqrt(ax * ax + ay * ay);
        var next = path?.Take(40).ToList() ?? [];
        var found = new List<Monster>();
        foreach (var m in Enemies(me, OncomingRange))
        {
            double mx = m.Position.X - me.X, my = m.Position.Y - me.Y;
            var distance = Math.Sqrt(mx * mx + my * my);
            var inFront = (aheadLength >= 1 && distance >= 1 && (mx * ax + my * ay) / (distance * aheadLength) >= Math.Cos(Math.PI / 4))
                          || next.Any(p => p.DistanceTo(m.Position) <= 5);
            var coming = _lastSeenAt.TryGetValue(m.Id, out var was) && now - was.When < TimeSpan.FromSeconds(3)
                         && was.At.DistanceTo(m.Position) >= 1
                         && (m.Position.X - was.At.X) * -mx + (m.Position.Y - was.At.Y) * -my > 0;
            if (!_lastSeenAt.TryGetValue(m.Id, out var last) || now - last.When > TimeSpan.FromSeconds(0.4))
                _lastSeenAt[m.Id] = (m.Position, now);
            if (inFront && (coming || distance <= 12))
                found.Add(m);
        }

        if (_lastSeenAt.Count > 300)
        {
            foreach (var old in _lastSeenAt.Where(kv => now - kv.Value.When > TimeSpan.FromSeconds(10)).Select(kv => kv.Key).ToList())
                _lastSeenAt.Remove(old);
        }

        return found;
    }

    /// <summary>
    /// Goes to the spot as a traveller (by teleport where she can, past the packs; fighting only what hems her in), for
    /// a boss whose place the level gives.
    /// </summary>
    public void GoTo(Point target, int arriveWithin, Func<bool>? until = null)
    {
        var outer = _travelling;
        _travelling = true;
        try
        {
            WalkTo(GridHere(), target, arriveWithin, fight: true, until);
        }
        finally
        {
            _travelling = outer;
        }
    }
}
