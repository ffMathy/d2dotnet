using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // ---- Travel ----

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    public void TravelTo(AreaId area, bool fight = true)
    {
        var outer = _travelling;
        _travelling = true;
        try
        {
            Travel(area, fight);
        }
        finally
        {
            _travelling = outer;
        }
    }

    // On the way somewhere (not clearing a level): monsters too low to give good experience are run past.
    private bool _travelling;

    private void Travel(AreaId area, bool fight = true)
    {
        var hops = 0;
        while (Player().Area != area)
        {
            if (++hops > 40)
                throw new BotStopped($"Travelling to {area} takes too many steps.");
            var here = Player().Area;
            var entry = Player().Position; // where the player came into the level (the way back is there)
            // In another act: to this act's town, and the waypoint there to that act's town (a town's is always active).
            if (data.Levels.Find(area)?.Act is { } targetAct && targetAct != Act.Act)
            {
                if (here != Town)
                {
                    Travel(Town, fight);
                    continue;
                }

                var town = data.Levels.Where(l => l.Act == targetAct).Select(l => l.Id).First(Healers.ContainsKey);
                Log($"{here} -> {town} by waypoint (on to {area}, in {targetAct}).");
                if (!UseWaypoint(town))
                    throw new BotStopped($"The waypoint did not take her to {town}.");
                WaitWhileLoading();
                continue;
            }

            // The Arcane Sanctuary is a portal's, in the Palace Cellar's third level.
            if (area == AreaId.ArcaneSanctuary && here != AreaId.PalaceCellarLevel3 && Act.FindRoute(here, area) is null)
            {
                Travel(AreaId.PalaceCellarLevel3, fight);
                continue;
            }

            if (area == AreaId.ArcaneSanctuary && here == AreaId.PalaceCellarLevel3)
            {
                if (PresetPosition(ObjectId.ArcaneSanctuaryPortal) is { } portalSpot)
                    WalkTo(GridHere(), portalSpot, arriveWithin: 6, fight: fight);
                if (!UseObject(ObjectId.ArcaneSanctuaryPortal, until: () => Player().Area == AreaId.ArcaneSanctuary))
                    throw new Stuck("Could not take the portal to the Arcane Sanctuary.");
                WaitForArea(AreaId.ArcaneSanctuary, seconds: 10);
                continue;
            }

            ActivateWaypointHere();
            // To town from more than a level away: a town portal is quicker than any walk (a few scrolls kept for flight).
            if (area == Town && !_retreating && (Act.FindRoute(here, area)?.Count ?? int.MaxValue) > 1 && TownPortals() >= 3)
            {
                Log($"{here} -> {area} by town portal.");
                if (TownPortalHome($"to town from {here}: a portal is quicker than the walk"))
                    continue;
            }
            if (TakePortalBack(area))
                continue;
            if (TakeWaypointTowards(area))
                continue;
            // Only over seams a walk crosses: the map joins the Spider Forest and the Flayer Jungle, but no walkable way
            // leads from one into the other, and each run began with that walk, a portal home and the way round.
            var route = Act.FindRoute(here, area, _failedSeams.Where(f => f.Seed == Act.Seed).Select(f => (f.From, f.To)).ToHashSet());
            while (route?.Where(s => s.Exits[0].Kind != ExitKind.Warp && !SeamWalkable(s)).Select(s => (RouteStep?)s).FirstOrDefault() is { } closed)
            {
                Log($"The map joins {closed.From.Id} and {closed.To.Id}, but no walkable way leads from one into the other: round it.");
                _failedSeams.Add((Act.Seed, closed.From.Id, closed.To.Id));
                route = Act.FindRoute(here, area, _failedSeams.Where(f => f.Seed == Act.Seed).Select(f => (f.From, f.To)).ToHashSet());
            }

            if (route is null)
            {
                // Tristram and other levels a portal leads to have no exits: take the red portal back.
                if (reader.ReadObjects().FirstOrDefault(o => o.IsRedPortal) is { } portal)
                {
                    Log($"No way from {here} to {area} on foot: taking the red portal.");
                    UseObject(portal.Class, until: () => Player().Area != here);
                    WaitForArea(Player().Area, seconds: 8);
                    continue;
                }

                // No way on foot from here (the Lost City to the Canyon of the Magi, past the Arcane Sanctuary): to town,
                // where the waypoints are, and on from there.
                if (here != Town && area != Town && TownPortals() > 0)
                {
                    Log($"No way from {here} to {area} on foot: to town by town portal first.");
                    if (TownPortalHome($"no way from {here} to {area} on foot: to the waypoints in town"))
                        continue;
                }

                // No portal either (the Lost City with no scrolls: the bot stopped at each of 23 restarts): the waypoint
                // home, else a new game, which starts in town.
                if (here != Town && TakeWaypointTowards(Town))
                    continue;
                if (here != Town && !_newGameForRoute)
                {
                    _newGameForRoute = true;
                    Log($"No way from {here} to {area}, no portal and no waypoint: a new game, in town.");
                    GameSession.NewGame(this);
                    continue;
                }

                throw new BotStopped($"No route from {here} to {area}.");
            }

            var step = route[0];
            Log($"{here} -> {step.To.Id}{(route.Count > 1 ? $" (then {string.Join(", ", route.Skip(1).Select(s => s.To.Id))})" : "")}.");
            try
            {
                if (step.Exits[0].Kind == ExitKind.Warp)
                    TakeWarp(step, fight, entry);
                else
                    CrossSeam(step, fight);
            }
            catch (Stuck stuck) when (here != Town && !_portalAfterStuck && TownPortals() > 0)
            {
                // No way to the next level on foot (the Durance of Hate's first level: the map puts its stairs back to
                // Travincal where no path leads, and a new game followed, again and again): home by portal, and on by
                // waypoint from there.
                Log($"{stuck.Message} To town by town portal, and on by waypoint.");
                // Not by a waypoint that leads to the same warp again (Catacombs 2's stairs up, never under the cursor:
                // the waypoint back to them and the same failure, twenty minutes round).
                if (step.Exits[0].Kind == ExitKind.Warp)
                    _stuckWarps.Add((Act.Seed, here, step.To.Id));
                // A seam that found no way through (the Spider Forest into the Flayer Jungle: the map joins them, but no
                // path led there, and the portal home and the walk back failed the same, 40 times, until the bot stopped):
                // another way round next time (by the Great Marsh).
                else
                    _failedSeams.Add((Act.Seed, here, step.To.Id));
                _portalAfterStuck = true;
                try
                {
                    if (!TownPortalHome($"stuck on the way from {here}: to town, to go round another way"))
                        throw;
                    // Not back through it: it leads to where she was stuck (at 09:44 the portal took her straight back
                    // into the Durance, and the same no-path ended the game).
                    ForgetPortal();
                }
                finally
                {
                    _portalAfterStuck = false;
                }
            }
        }
    }

    // True while a stuck walk is being left by portal (not again from inside it).
    private bool _portalAfterStuck;

    private void TakeWarp(RouteStep step, bool fight, Point? entry = null)
    {
        var grid = new MapGrid(step.From);
        // The nearest way in, but not one that would not take her before (Lut Gholein's trap door by a guard: the other
        // way into the sewers works), while there is another.
        var exits = step.Exits.Where(e => !_failedWarps.Contains((step.From.Id, step.From.ToWorld(e.Position)))).ToList();
        var exit = (exits.Count > 0 ? exits : step.Exits).MinBy(e => Player().Position.DistanceTo(step.From.ToWorld(e.Position)));
        var warp = step.From.ToWorld(exit.Position);
        // Up to the map's spot while the game has not loaded the warp itself (it is read from memory once it has).
        if (!reader.ReadWarps().Any(w => w.Position.DistanceTo(warp) <= 40))
        {
            try
            {
                WalkTo(grid, warp, arriveWithin: 6, fight);
            }
            catch (Stuck) when (reader.ReadWarps().Where(w => w.Position.DistanceTo(Player().Position) <= 15 && !_failedWarps.Contains((step.From.Id, w.Position)))
                                    .MinBy(w => w.Position.DistanceTo(Player().Position)) is { } beside)
            {
                // No way to the map's spot, a warp beside her (she has just come through it): the stairs from the
                // Durance of Hate's first level back to Travincal are where she arrives, but the map placed them 180 away
                // behind walls, and three new games in a row went on it.
                Log($"No way to {step.To.Id}'s warp at {warp}: taking the one beside her at {beside.Position}.");
                EnterWarp(beside.Position, step.To.Id, entry);
                // (One that led elsewhere is not taken again: the Durance's stairs down, five times in a row.)
                if (Player().Area != step.To.Id)
                    _failedWarps.Add((step.From.Id, beside.Position));
                return;
            }
        }

        try
        {
            EnterWarp(warp, step.To.Id, entry);
        }
        catch (Stuck) when (step.Exits.Count > 1)
        {
            _failedWarps.Add((step.From.Id, warp));
            throw;
        }
    }

    // Ways into a level that would not take her (by level and map spot), for the rest of the run.
    private readonly HashSet<(AreaId, Point)> _failedWarps = [];

    // Seams found walkable or not, by act seed, from and to.
    private readonly Dictionary<(uint Seed, AreaId From, AreaId To), bool> _walkableSeams = [];

    /// <summary>True when a walk leads from the main part of the step's level into the main part of the next.</summary>
    private bool SeamWalkable(RouteStep step)
    {
        var key = (Act.Seed, step.From.Id, step.To.Id);
        if (_walkableSeams.TryGetValue(key, out var known))
            return known;
        var (from, to) = (MainRegion(step.From), MainRegion(step.To));
        var grid = new MapGrid(step.From, step.To);
        var walkable = from.Count == 0 || to.Count == 0
                       || grid.FindPathTo(from.First(), p => to.Contains(p)) is not null;
        return _walkableSeams[key] = walkable;
    }

    // The largest walkable part of each level (world subtiles), by act seed and level.
    private readonly Dictionary<(uint Seed, Difficulty Difficulty, AreaId Area), HashSet<Point>> _mainRegions = [];

    /// <summary>
    /// The level's largest walkable part, its subtiles reached from one another on foot (steps as the path search takes
    /// them): small pockets walled off from the rest are left out.
    /// </summary>
    private HashSet<Point> MainRegion(MapLevel level)
    {
        var key = (Act.Seed, Act.Difficulty, level.Id);
        if (_mainRegions.TryGetValue(key, out var known))
            return known;
        var grid = new MapGrid(level);
        var seen = new HashSet<Point>();
        HashSet<Point> best = [];
        int left = level.Bounds.Left * 5, top = level.Bounds.Top * 5, right = level.Bounds.Right * 5, bottom = level.Bounds.Bottom * 5;
        for (var y = top; y < bottom; y++)
        {
            for (var x = left; x < right; x++)
            {
                var start = new Point(x, y);
                if (!grid.IsWalkable(start) || !seen.Add(start))
                    continue;
                var part = new HashSet<Point> { start };
                var queue = new Queue<Point>([start]);
                while (queue.Count > 0)
                {
                    var c = queue.Dequeue();
                    for (var dy = -1; dy <= 1; dy++)
                    {
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            var n = new Point(c.X + dx, c.Y + dy);
                            if ((dx, dy) == (0, 0) || n.X < left || n.Y < top || n.X >= right || n.Y >= bottom || !grid.IsWalkable(n)
                                || (dx != 0 && dy != 0 && (!grid.IsWalkable(new Point(c.X + dx, c.Y)) || !grid.IsWalkable(new Point(c.X, c.Y + dy)))))
                                continue;
                            if (seen.Add(n))
                            {
                                part.Add(n);
                                queue.Enqueue(n);
                            }
                        }
                    }
                }

                if (part.Count > best.Count)
                    best = part;
            }
        }

        return _mainRegions[key] = best;
    }

    // Seams (by act seed, from and to) that found no way through on foot.
    private readonly HashSet<(uint Seed, AreaId From, AreaId To)> _failedSeams = [];

    // Walks into the next level: along the shortest path to the first of its subtiles that is a little way past the
    // border (searched outwards from the player, so a fenced town is entered through its gate), until the game says
    // the player is there.
    private void CrossSeam(RouteStep step, bool fight)
    {
        var grid = new MapGrid(step.From, step.To);
        // Into the level's main walkable part, not the nearest spot past the border: the Great Marsh's nearest is a
        // pocket walled off from the rest (the game's collision the same as the map's), and every walk on from it found
        // no path; three new games in a row on the same seed. The nearest spot only when no way leads into the main part.
        var main = MainRegion(step.To);
        var path = grid.FindPathTo(Player().Position, p => grid.LevelAt(p) == step.To && DistanceToOtherLevel(grid, step.To, p) >= 6 && main.Contains(p))
                   ?? grid.FindPathTo(Player().Position, p => grid.LevelAt(p) == step.To && DistanceToOtherLevel(grid, step.To, p) >= 6);
        // No way into the level from here at all (the Spider Forest into the Flayer Jungle): stuck, not a stop, so the
        // route goes round by another level.

        if (path is null)
            throw new Stuck($"No way from {Player().Position} into {step.To.Id}.");
        var inside = path[^1];
        var from = Player().Area;
        WalkTo(grid, inside, arriveWithin: 4, fight, until: () => Player().Area == step.To.Id);
        if (Player().Area != step.To.Id && !WaitForArea(step.To.Id, seconds: 3))
        {
            // Into another level on the way (back over a border close by: the Monastery Gate's to the Tamoe
            // Highland): the route starts again from there.
            if (Player().Area != from)
            {
                Log($"Crossed into {Player().Area} instead of {step.To.Id}; finding the way from there.");
                return;
            }

            throw new Stuck($"Walked to {inside} but the game does not say the player is in {step.To.Id}.");
        }
    }

    // How far a point is from the nearest subtile that is not in the level (up to 20), along the four axes.
    private static int DistanceToOtherLevel(MapGrid grid, MapLevel level, Point p)
    {
        for (var d = 1; d <= 20; d++)
        {
            foreach (var (dx, dy) in new[] { (d, 0), (-d, 0), (0, d), (0, -d) })
            {
                if (grid.LevelAt(new Point(p.X + dx, p.Y + dy)) != level)
                    return d;
            }
        }

        return 20;
    }

    /// <summary>
    /// Enters a level warp: the warp as the game has it (a tile unit read from memory, where it really is: the map
    /// places some at their room's centre), the loaded one nearest the map's spot <paramref name="around"/> (of two, the
    /// one away from where the player came in, <paramref name="entry"/>: the Forgotten Tower's ladder and stairs),
    /// walked up to and clicked at its selection box (lvlwarp.txt; see <see cref="ClickTargets"/>).
    /// </summary>
    public void EnterWarp(Point around, AreaId destination, Point? entry = null)
    {
        var start = Player().Area;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            ClearAround();
            var grid = GridHere();
            var warps = reader.ReadWarps().Where(w => w.Position.DistanceTo(around) <= 40).ToList();
            if (warps.Count == 0)
            {
                // Not loaded yet: up to the map's spot, where it is.
                if (grid.FindPathTo(Player().Position, p => p.DistanceTo(around) <= 4, maxLength: 400) is { Count: > 1 } toSpot)
                    WalkTo(grid, toSpot[^1], arriveWithin: 1, fight: true);
                continue;
            }

            var warp = entry is { } e && warps.Count > 1
                ? warps.OrderByDescending(w => w.Position.DistanceTo(e)).First()
                : warps.MinBy(w => w.Position.DistanceTo(around));
            // To 5 to 7 of it, not onto it: a click within 3 of a warp took her nowhere (42 first clicks of 139 in a day,
            // every one from 3 or nearer, then 8 s waited; from 4 to 8 away every one took her in).
            if (Player().Position.DistanceTo(warp.Position) > 7
                && (grid.FindPathTo(Player().Position, p => p.DistanceTo(warp.Position) is >= 5 and <= 7, maxLength: 300)
                    ?? grid.FindPathTo(Player().Position, p => p.DistanceTo(warp.Position) <= 3, maxLength: 300)) is { Count: > 1 } way)
            {
                Step = $"walking to the way into {destination}";
                WalkTo(grid, way[^1], arriveWithin: 1, fight: true, what: $"the way into {destination}");
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }
            }

            // A lever that opens the way (the Kurast Sewers' first level: its stairs down stay shut until it is pulled):
            // pulled first, wherever in sight it is.
            if (reader.ReadObjects().FirstOrDefault(o => o.IsWarpLever && o.IsSelectable) is { } lever)
            {
                Log($"Pulling the lever at {lever.Position} that opens the way to {destination}.");
                if (!UseObject(lever.Class, until: () => !reader.ReadObjects().Any(o => o.Id == lever.Id && o.IsSelectable), only: lever.Id))
                    Log($"The lever at {lever.Position} did not move.");
                Thread.Sleep(1500); // the stairs open
            }

            // A trap door or stairs over the warp (the Ancient Tunnels', the sewers'): opened, then clicked again, which
            // takes her down (the warp tile under it takes no click: measured at the Lost City's trap door).
            // (After a click on the warp that took her nowhere: a door on it clicked instead, the Worldstone Keep's,
            // opened, standing on its entrance.)
            if (reader.ReadObjects().Where(o => (o.OpensWarp || attempt > 0 && o.IsDoor && o.Position.DistanceTo(warp.Position) <= 3)
                        && o.Position.DistanceTo(warp.Position) <= 6)
                    .MinBy(o => o.Position.DistanceTo(warp.Position)) is { } cover)
            {
                if (cover.IsSelectable)
                {
                    Log($"Opening the {cover.Class} at {cover.Position} over the warp to {destination}.");
                    if (!UseObject(cover.Class, until: () => !reader.ReadObjects().Any(o => o.Id == cover.Id && o.IsSelectable), only: cover.Id))
                        Log($"The {cover.Class} at {cover.Position} did not open.");
                    Thread.Sleep(500);
                }

                Log($"Entering {destination} through the {cover.Class} at {cover.Position}.");
                var coverBox = data.Objects.Find(cover.Class)?.Selection;
                if (Clicks.Click($"Object:{(int)cover.Class}", UnitType.Object, cover.Id, cover.Position, coverBox is { IsEmpty: false } cb ? cb.Centre : null, (0, -30)))
                {
                    WaitWhileIn(start, seconds: 8);
                    WaitWhileLoading();
                    if (Player().Area != start)
                    {
                        if (Player().Area != destination)
                            LogOther(destination);
                        return;
                    }
                }

                continue;
            }

            // After a click that took her nowhere, standing on the warp: a few steps off it, below it on the screen, so
            // her own figure does not cover it (the sewers' stairs down, Nightmare, two minutes of clicks 2 away, and
            // nothing under the cursor anywhere).
            if (Player().Position.DistanceTo(warp.Position) < 5
                && GridHere() is var offGrid
                && offGrid.FindPathTo(Player().Position, p => p.DistanceTo(warp.Position) is >= 6 and <= 9
                    && p.X + p.Y > warp.Position.X + warp.Position.Y + 4, maxLength: 40) is { Count: > 1 } off)
            {
                Log($"Standing on the warp to {destination}: stepping {off.Count - 1} off it, to {off[^1]}.");
                WalkTo(offGrid, off[^1], arriveWithin: 1, fight: true);
            }

            Log($"Entering {destination} (the warp at {warp.Position}).");
            if (attempt > 0)
                Log($"Warps about: {string.Join(", ", warps.Select(w => $"{w.Class} {w.Id} at {w.Position}"))}; objects by it: "
                    + string.Join(", ", reader.ReadObjects().Where(o => o.Position.DistanceTo(warp.Position) <= 12)
                        .Select(o => $"{o.Class} at {o.Position}{(o.IsSelectable ? "" : " (not selectable)")}")) + ".");
            var box = data.Warps.Find(warp.Class)?.Selection;
            // A town portal standing on the warp (hers, cast there when she was driven out: the Worldstone Keep's way down
            // was never under the cursor for a minute, the portal drawn over it): the warp aimed at on its far side.
            var aimAt = warp.Position;
            if (reader.ReadObjects().Where(o => o.Class == ObjectId.TownPortal && o.Position.DistanceTo(warp.Position) <= 3)
                    .MinBy(o => o.Position.DistanceTo(warp.Position)) is { } portal)
            {
                aimAt = new Point(warp.Position.X + 2 * Math.Sign(warp.Position.X - portal.Position.X),
                    warp.Position.Y + 2 * Math.Sign(warp.Position.Y - portal.Position.Y));
                Log($"A town portal at {portal.Position} stands on the warp to {destination}: aiming at {aimAt}, past it.");
            }

            // (After a click that took her nowhere: the warp found on the screen, see ClickTargets.Click.)
            // After a click that took her nowhere: the hooked click again, aimed elsewhere on the warp (the search on the
            // screen never once found a warp under the cursor in 150 runs, and the sewers' stairs down in Nightmare took
            // two minutes of it each time).
            var aims = new (int X, int Y)[] { (0, -20), (0, 15), (0, -70), (-45, -30), (45, -30), (0, -120) };
            var clicked = true;
            if (attempt == 0)
                clicked = Clicks.Click($"Warp:{warp.Class}", UnitType.Tile, warp.Id, aimAt, aimAt == warp.Position && box is { IsEmpty: false } b ? b.Centre : null, (0, -40));
            else
            {
                foreach (var aim in aims.Skip(1 + (attempt - 1) * 3).Take(3))
                {
                    var before = Player().Position;
                    Log($"The warp to {destination}: the hooked click aimed {aim} from its spot.");
                    Clicks.Interact(UnitType.Tile, warp.Id, aimAt, aim: aim);
                    WaitWhileIn(start, seconds: 3);
                    // (What the click did, for the warps never entered: the Flayer Dungeon's stairs up, the Ancient
                    // Tunnels' trapdoor, the Worldstone Keep's ways down.)
                    if (Player().Area == start)
                        Log($"  No way in: she stood at {before} ({before.DistanceTo(warp.Position):F0} from the warp), now at {Player().Position} "
                            + $"({Player().Position.DistanceTo(warp.Position):F0}), mode {Player().Mode}; the warp {(reader.ReadWarps().Any(w => w.Id == warp.Id) ? "still read" : "no longer read")}.");
                    if (Player().Area != start)
                        break;
                }
            }

            if (clicked)
            {
                WaitWhileIn(start, seconds: 8, stillFor: 1.2);
                WaitWhileLoading();
                if (Player().Area != start)
                {
                    if (Player().Area != destination)
                        LogOther(destination);
                    return;
                }
            }
            else
            {
                Log($"The warp to {destination} at {warp.Position} was never under the cursor.");
            }
        }

        Failure($"Could not find the entrance to {destination} near {around}.");
        throw new Stuck($"Could not find the entrance to {destination} near {around}.");
    }

    private bool LogOther(AreaId destination)
    {
        Log($"That warp led to {Player().Area}, not {destination}.");
        return true;
    }

    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    private void ClearAround()
    {
        if (_retreating)
            return;
        var me = Player();
        DrinkIfNeeded(me);
        if (Enemies(me.Position, 8).Any())
            FightNearby(10);
    }

    // After a warp's click: until the player is out of the level, a loading screen (however long) not counting as
    // the click having failed (it was taken for one after 8 seconds, and the warp clicked again mid-load).
    // Until she leaves the area (or the time is up). With stillFor: also over once she has stood still, in the same spot,
    // that long with no loading screen: a click that took her nowhere (8 s waited for nothing, each time).
    private void WaitWhileIn(AreaId start, int seconds, double? stillFor = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var (spot, since) = (reader.ReadMainPlayer()?.Position ?? default, DateTime.UtcNow);
        while (DateTime.UtcNow < deadline && reader.ReadMainPlayer() is var me && (me?.Area ?? start) == start)
        {
            if (reader.ReadMenus().LoadingScreen)
            {
                deadline = new DateTime(Math.Max(deadline.Ticks, DateTime.UtcNow.AddSeconds(3).Ticks), DateTimeKind.Utc);
                since = DateTime.UtcNow;
            }
            else if (me is not null && me.Position.DistanceTo(spot) > 1)
                (spot, since) = (me.Position, DateTime.UtcNow);
            else if (stillFor is { } still && DateTime.UtcNow - since > TimeSpan.FromSeconds(still))
                return;
            Thread.Sleep(100);
        }
    }

    public bool WaitForArea(AreaId area, int seconds)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        while (DateTime.UtcNow < deadline)
        {
            Thread.Sleep(150);
            if (reader.ReadMenus().LoadingScreen)
            {
                deadline = new DateTime(Math.Max(deadline.Ticks, DateTime.UtcNow.AddSeconds(3).Ticks), DateTimeKind.Utc);
                continue;
            }

            if (reader.ReadMainPlayer() is { } p && p.Area == area)
            {
                Thread.Sleep(300); // the level's units load
                return true;
            }
        }

        return false;
    }

    // Waits for the loading screen between areas to go.
    internal void WaitWhileLoading()
    {
        var deadline = DateTime.UtcNow.AddSeconds(15);
        Thread.Sleep(300);
        while (DateTime.UtcNow < deadline && reader.ReadMenus().LoadingScreen)
            Thread.Sleep(200);
    }

    /// <summary>The act's town.</summary>
    public AreaId Town => Act.Levels.First(l => Healers.ContainsKey(l.Id)).Id;

    /// <summary>Runs back to the act's town without fighting (low life and nothing to drink), and heals there.</summary>
    /// <summary>
    /// Waits to be in <paramref name="area"/>, skipping an act's closing cinematic on the way (Space every 3 seconds
    /// while no menu is open: Space only closes panels in the game, Escape would open its menu). The Hell Gate's played
    /// four minutes while the bot tried to walk on.
    /// </summary>
    public bool WaitThroughCinematic(AreaId area, int seconds = 300, Func<bool>? done = null)
    {
        var deadline = DateTime.UtcNow.AddSeconds(seconds);
        var nextSkip = DateTime.UtcNow.AddSeconds(2);
        while (DateTime.UtcNow < deadline)
        {
            if (reader.ReadMainPlayer()?.Area == area || done?.Invoke() == true)
                return true;
            if (DateTime.UtcNow >= nextSkip && !reader.ReadMenus().NpcInteract && !reader.ReadMenus().LoadingScreen)
            {
                input.PressKey(0x20);
                nextSkip = DateTime.UtcNow.AddSeconds(3);
            }

            Thread.Sleep(200);
        }

        return reader.ReadMainPlayer()?.Area == area;
    }
}
