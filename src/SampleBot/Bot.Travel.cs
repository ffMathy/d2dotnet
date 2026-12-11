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

                var town = data.Levels.Where(l => l.Act == targetAct).Select(l => l.Id).First(Areas.IsTown);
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
            if (area == Town && !Retreating && (Act.FindRoute(here, area)?.Count ?? int.MaxValue) > 1 && TownPortals() >= 3)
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
                if (here != Town && _newGameBudget.TryTake())
                {
                    Log($"No way from {here} to {area}, no portal and no waypoint: a new game, in town.");
                    Session.NewGame();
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

    // (Stage 31 of docs/architecture.md: TakeWarp, with the ways in that would not take her (_failedWarps), moved
    // verbatim to the library's Navigation.WarpTraveler; a forwarder until stage 69.)
    private void TakeWarp(RouteStep step, bool fight, Point? entry = null) => Warps.Take(step, fight, entry);

    // (Stage 31: SeamWalkable and MainRegion, with their caches, moved verbatim to the library's Navigation.SeamCrosser;
    // forwarders until stage 69.)
    /// <summary>True when a walk leads from the main part of the step's level into the main part of the next.</summary>
    private bool SeamWalkable(RouteStep step) => Seams.IsWalkable(step);

    // Seams (by act seed, from and to) that found no way through on foot.
    private readonly HashSet<(uint Seed, AreaId From, AreaId To)> _failedSeams = [];

    // Walks into the next level (stage 31: moved verbatim, with DistanceToOtherLevel, to the library's
    // Navigation.SeamCrosser; a forwarder until stage 69).
    private void CrossSeam(RouteStep step, bool fight) => Seams.Cross(step, fight);

    /// <summary>Enters a level warp near the map's spot <paramref name="around"/>, past what is in the way of it.</summary>
    // (Stage 31: moved verbatim to the library's Navigation.WarpTraveler, the lever, the trap door over it, standing on
    // it and a town portal over it its IWarpObstacleHandlers; a forwarder until stage 69.)
    public void EnterWarp(Point around, AreaId destination, Point? entry = null) => Warps.EnterWarp(around, destination, entry);

    // While searching the screen for a warp (seconds of cursor moves): a potion when needed (and out of the game when it
    // is too much), and the monsters close by fought.
    private void ClearAround()
    {
        if (Retreating)
            return;
        var me = Player();
        DrinkIfNeeded(me);
        if (Enemies(me.Position, 8).Any())
            FightNearby(10);
    }

    // (Stage 31: WaitWhileIn, WaitForArea and WaitWhileLoading moved verbatim to the library's
    // Navigation.AreaTransitionWaiter; forwarders until stage 69.)
    public bool WaitForArea(AreaId area, int seconds) => Transitions.WaitForArea(area, seconds);

    // Waits for the loading screen between areas to go.
    internal void WaitWhileLoading() => Transitions.WaitWhileLoading();

    /// <summary>The act's town.</summary>
    public AreaId Town => Act.Levels.First(l => l.Id.IsTown()).Id;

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

            Clock.Sleep(TimeSpan.FromMilliseconds(200), "WaitThroughCinematic");
        }

        return reader.ReadMainPlayer()?.Area == area;
    }
}
