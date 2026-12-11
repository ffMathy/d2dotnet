using D2Dotnet;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using D2Dotnet.Screen;

internal sealed partial class Bot
{
    // ---- Waypoints ----

    // The waypoint panel (waypointspaneloriginalhd.json and its expansion version, a left panel): five act tabs from
    // (148, 201), 174 by 70 with -1 between; the act's waypoints from (152, 264), 123 apart.
    private const int WaypointTabX = 148, WaypointTabY = 201, WaypointTabWidth = 173, WaypointTabHeight = 70;
    private const int WaypointRowX = 152, WaypointRowY = 264, WaypointRowStep = 123;

    /// <summary>
    /// Activates the waypoint of the level the player is in when it is not activated yet and close by (40 subtiles):
    /// a click on it opens the waypoint menu, which is closed again.
    /// </summary>
    public void ActivateWaypointHere()
    {
        // A level with a waypoint the character lacks: that first, before going on (it saves the walk next time).
        ActivateWaypoint(force: false);
    }

    /// <summary>
    /// Activates the waypoint of the level she stands in (walking to it and clicking it): unless forced, only one not on
    /// record yet. True when it is on record afterwards.
    /// </summary>
    public bool ActivateWaypoint(bool force)
    {
        var player = Player();
        if (force && !Healers.ContainsKey(player.Area) && data.Levels.Find(player.Area) is { Waypoint: < 255 } && PresetWaypoint() is { } at)
        {
            Log($"Activating the {player.Area} waypoint.");
            WalkTo(GridHere(), at, arriveWithin: 6, fight: true);
            if (reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class is { } wp && UseObject(wp, until: () => reader.ReadMenus().Waypoint))
            {
                RememberWaypoint(player.Area);
                Thread.Sleep(400);
                ClosePanels();
                return true;
            }

            Failure($"Could not activate the {player.Area} waypoint.");
            return false;
        }

        ActivateWaypointHereOnce(player);
        return HasWaypoint(Player(), player.Area);
    }

    private void ActivateWaypointHereOnce(MainPlayer player)
    {
        if (_retreating || Healers.ContainsKey(player.Area) || HasWaypoint(player, player.Area)
            || data.Levels.Find(player.Area) is not { Waypoint: < 255 } || PresetWaypoint() is not { } spot)
            return;
        Log($"Activating the {player.Area} waypoint.");
        WalkTo(GridHere(), spot, arriveWithin: 6, fight: true);
        if (reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class is { } waypoint
            && UseObject(waypoint, until: () => reader.ReadMenus().Waypoint))
        {
            RememberWaypoint(player.Area);
            Thread.Sleep(400);
            ClosePanels();
        }
        else
        {
            Failure($"Could not activate the {player.Area} waypoint.");
        }
    }

    // ---- The waypoints the character has: what memory says (it can miss them), and what the bot saw ----

    private HashSet<AreaId>? _knownWaypoints;
    private Difficulty? _knownWaypointsOf;
    private readonly HashSet<AreaId> _failedWaypoints = [];

    private string WaypointsFile(string character) =>
        Path.Combine(BotFiles.Folder, $"waypoints-{character}{(reader.ReadMapContext()?.Difficulty is { } d and not Difficulty.Normal ? $"-{d}" : "")}.txt");

    private HashSet<AreaId> KnownWaypoints(MainPlayer player)
    {
        // (Per difficulty: Nightmare's waypoints are not Normal's.)
        var difficulty = reader.ReadMapContext()?.Difficulty;
        if (_knownWaypoints is not null && _knownWaypointsOf == difficulty)
            return _knownWaypoints;
        _knownWaypointsOf = difficulty;
        _knownWaypoints = [];
        try
        {
            foreach (var line in File.Exists(WaypointsFile(player.Name)) ? File.ReadAllLines(WaypointsFile(player.Name)) : [])
            {
                if (Enum.TryParse<AreaId>(line, out var area))
                    _knownWaypoints.Add(area);
            }
        }
        catch (IOException)
        {
        }

        return _knownWaypoints;
    }

    /// <summary>True when the character has the waypoint: in memory's list, or activated or used by the bot before.</summary>
    public bool HasWaypoint(MainPlayer player, AreaId area) =>
        Healers.ContainsKey(area) || player.AvailableWaypoints.Contains(area) || KnownWaypoints(player).Contains(area);

    /// <summary>
    /// True once she has been in the act: she stands in it or a later one, or the bot has a waypoint of it on record
    /// (towns are recorded on every visit). The way on to an act is not taken again to come back to it.
    /// </summary>
    public bool HasBeenInAct(ActId act) =>
        Act.Act >= act || KnownWaypoints(Player()).Any(w => data.Levels.Find(w)?.Act is { } a && a >= act);

    /// <summary>The waypoint areas of the act, its town's left out.</summary>
    public IReadOnlyList<AreaId> WaypointsOf(ActId act) =>
        data.Levels.Where(l => l.Act == act && l.Waypoint < 255 && !Healers.ContainsKey(l.Id)).Select(l => l.Id).ToList();

    /// <summary>Records the town she stands in (a town's waypoint is always active): she has been in its act.</summary>
    public void RememberTown()
    {
        if (Player().Area is var area && Healers.ContainsKey(area))
            RememberWaypoint(area);
    }

    public void RememberWaypoint(AreaId area)
    {
        var player = Player();
        if (!KnownWaypoints(player).Add(area))
            return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(WaypointsFile(player.Name))!);
            File.WriteAllLines(WaypointsFile(player.Name), KnownWaypoints(player).Select(a => a.ToString()));
        }
        catch (IOException)
        {
        }
    }

    // Warps that could not be entered (the map's seed, from, to): no waypoint that leads straight back to one.
    private readonly HashSet<(uint Seed, AreaId From, AreaId To)> _stuckWarps = [];

    /// <summary>
    /// Takes a waypoint towards <paramref name="area"/> when the player's level has one, the player has the waypoint
    /// that leaves the fewest levels to walk, and it saves at least two of them. True when it took one.
    /// </summary>
    private bool TakeWaypointTowards(AreaId area)
    {
        var player = Player();
        var act = Act;
        if (_retreating || act[player.Area].Waypoints.Count == 0 || act.Find(area) is null)
            return false;
        if (PresetWaypoint() is not { } waypoint)
            return false;
        var toWaypoint = player.Position.DistanceTo(waypoint);
        // The activated waypoints are not in memory's list (Reign of the Warlock): the bot's own record of them counts.
        var walking = act.FindRoute(player.Area, area)?.Count ?? int.MaxValue;
        var best = player.AvailableWaypoints.Concat(KnownWaypoints(player)).Distinct()
            .Where(w => w != player.Area && act.Find(w) is not null && !_failedWaypoints.Contains(w)
                && !(act.FindRoute(w, area) is { Count: > 0 } way && _stuckWarps.Contains((act.Seed, w, way[0].To.Id))))
            .Select(w => (Area: w, Left: act.FindRoute(w, area)?.Count ?? int.MaxValue))
            .Where(w => w.Left != int.MaxValue)
            .OrderBy(w => w.Left)
            .FirstOrDefault();
        if (best.Area == default || best.Left > walking - 2)
            return false;
        // Only a waypoint close enough for what it saves: 60 subtiles, and 60 more for each level saved past two (a
        // walk across a level to one, through its monsters, is no shortcut for one level). In town, any.
        if (!Healers.ContainsKey(player.Area) && toWaypoint > 60 + 60 * Math.Max(0, walking - best.Left - 2))
            return false;

        Log($"Taking the waypoint to {best.Area} ({best.Left} levels from {area}, instead of {walking} on foot).");
        return UseWaypoint(best.Area);
    }

    /// <summary>Uses the level's waypoint to go to <paramref name="destination"/>, which the player must have.</summary>
    public bool UseWaypoint(AreaId destination)
    {
        if (data.Levels.Find(destination) is not { Waypoint: < 255 } info)
            return false;
        var first = data.Levels.Where(l => l.Act == info.Act && l.Waypoint < 255).Min(l => l.Waypoint);
        var row = info.Waypoint - first;
        var tab = (int)info.Act;

        var waypoint = reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        if (waypoint is null)
        {
            if (PresetWaypoint() is { } spot)
                WalkTo(GridHere(), spot, arriveWithin: 6, fight: true);
            waypoint = reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        }

        if (waypoint is null || !UseObject(waypoint.Value, until: () => reader.ReadMenus().Waypoint))
        {
            Failure("Could not open the waypoint.");
            return false;
        }

        Thread.Sleep(400);
        Ui.ClickLeftPanel((WaypointTabX + WaypointTabWidth * tab + WaypointTabWidth / 2, WaypointTabY + WaypointTabHeight / 2));
        Thread.Sleep(300);
        Ui.ClickLeftPanel((WaypointRowX + 300, WaypointRowY + WaypointRowStep * row + WaypointRowStep / 2));
        if (WaitForArea(destination, seconds: 10))
        {
            RememberWaypoint(destination);
            return true;
        }

        Log($"The waypoint did not take the player to {destination}.");
        _failedWaypoints.Add(destination); // not activated after all: not tried again
        if (_knownWaypoints?.Remove(destination) == true)
        {
            Log($"Forgetting the {destination} waypoint.");
            try
            {
                File.WriteAllLines(WaypointsFile(Player().Name), _knownWaypoints.Select(a => a.ToString()));
            }
            catch (IOException)
            {
            }
        }
        CloseDialog();
        if (reader.ReadMenus().Waypoint)
        {
            input.PressKey(Native.VkEscape);
            Thread.Sleep(300);
        }

        return false;
    }

    // Where the player's level places its waypoint, in world subtiles.
    private Point? PresetWaypoint()
    {
        var level = Act[Player().Area];
        return level.Waypoints.Count > 0 ? level.ToWorld(level.Waypoints[0].Position) : null;
    }
}
