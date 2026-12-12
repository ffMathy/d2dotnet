using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 32 of docs/architecture.md: the branches of the SampleBot's Bot.Travel loop (Bot.Travel.cs), each moved verbatim
// with its comments and log lines into an ITravelLeg, in the same precedence (Order). A leg that went on with the loop
// ("continue") returns true; one that fell through to the next branch returns false; the throws are the same.
// Stage 61: TryTravelAsync, the walks, waypoints, warps, seams and waits awaited, a token passed down; a leg that waits
// on nothing of its own is complete when it returns (the town portal trips and the new game turn asynchronous later).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the retreat
// the IWalkState's, the click on the Arcane Sanctuary's portal and on a red portal the ObjectInteractor's (IObjectUse,
// through Lazy: it walks, and the walk's way out of a stall travels).

/// <summary>In another act: to this act's town, and the waypoint there to that act's town (a town's is always active).</summary>
public sealed class CrossActLeg : ITravelLeg
{
    private readonly GameDatabase _data;
    private readonly IActMap _act;
    private readonly WaypointTraveler _waypoints;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly ILogger _logger;

    /// <summary>The leg to another act's town by its waypoint.</summary>
    /// <param name="data">The levels' acts.</param>
    /// <param name="act">The act she is in.</param>
    /// <param name="waypoints">The waypoint taken.</param>
    /// <param name="transitions">The loading screen after it.</param>
    /// <param name="logger">The log lines.</param>
    public CrossActLeg(GameDatabase data, IActMap act, WaypointTraveler waypoints, IAreaTransitionWaiter transitions,
        ILogger<CrossActLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(data);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(waypoints);
        ArgumentNullException.ThrowIfNull(transitions);
        (_data, _act, _waypoints, _transitions) = (data, act, waypoints, transitions);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 100;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        // In another act: to this act's town, and the waypoint there to that act's town (a town's is always active).
        if (_data.Levels.Find(area)?.Act is { } targetAct && targetAct != _act.Act.Act)
        {
            if (here != state.Town)
            {
                await state.TravelFirstToAsync(state.Town, cancellationToken).ConfigureAwait(false);
                return true;
            }

            var town = _data.Levels.Where(l => l.Act == targetAct).Select(l => l.Id).First(Areas.IsTown);
            NavigationLog.Line(_logger, $"{here} -> {town} by waypoint (on to {area}, in {targetAct}).");
            if (!await _waypoints.UseWaypointAsync(town, cancellationToken).ConfigureAwait(false))
                throw new AutomationStoppedException($"The waypoint did not take her to {town}.");
            await _transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
            return true;
        }

        return false;
    }
}

/// <summary>The Arcane Sanctuary is a portal's, in the Palace Cellar's third level.</summary>
public sealed class ArcaneSanctuaryLeg : ITravelLeg
{
    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IActMap _act;
    private readonly Lazy<IObjectUse> _objects;
    private readonly Walker _walker;
    private readonly IAreaTransitionWaiter _transitions;

    /// <summary>The leg into the Arcane Sanctuary by its portal.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where she stands.</param>
    /// <param name="act">The act's map.</param>
    /// <param name="objects">The portal's click (the ObjectInteractor), taken late.</param>
    /// <param name="walker">The walk up to the portal.</param>
    /// <param name="transitions">The wait for the Sanctuary.</param>
    public ArcaneSanctuaryLeg(HeartbeatPlayer player, IPlayerGrid grid, IActMap act, Lazy<IObjectUse> objects, Walker walker, IAreaTransitionWaiter transitions)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(transitions);
        (_player, _act, _objects, _walker, _transitions) = (player, act, objects, walker, transitions);
        _grid = grid;
    }

    /// <inheritdoc/>
    public int Order => 200;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        // The Arcane Sanctuary is a portal's, in the Palace Cellar's third level.
        if (area == AreaId.ArcaneSanctuary && here != AreaId.PalaceCellarLevel3 && _act.Act.FindRoute(here, area) is null)
        {
            await state.TravelFirstToAsync(AreaId.PalaceCellarLevel3, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (area == AreaId.ArcaneSanctuary && here == AreaId.PalaceCellarLevel3)
        {
            // (Bot.PresetPosition: where the level places the object.)
            if (_act.Act[_player.Player().Area].FindPreset(ObjectId.ArcaneSanctuaryPortal) is { } portalSpot)
                await _walker.WalkToAsync(_grid.GridHere(), portalSpot, arriveWithin: 6, fight: state.Fight, cancellationToken: cancellationToken).ConfigureAwait(false);
            if (!await _objects.Value.UseObjectAsync(ObjectId.ArcaneSanctuaryPortal, until: () => _player.Player().Area == AreaId.ArcaneSanctuary, cancellationToken: cancellationToken).ConfigureAwait(false))
                throw new NavigationStuckException("Could not take the portal to the Arcane Sanctuary.");
            await _transitions.WaitForAreaAsync(AreaId.ArcaneSanctuary, seconds: 10, cancellationToken).ConfigureAwait(false);
            return true;
        }

        return false;
    }
}

/// <summary>A level with a waypoint the character lacks: that first, before going on (it never ends the hop).</summary>
public sealed class ActivatePassingWaypointLeg : ITravelLeg
{
    private readonly WaypointTraveler _waypoints;

    /// <summary>The waypoint of a level passed, activated.</summary>
    /// <param name="waypoints">The waypoints.</param>
    public ActivatePassingWaypointLeg(WaypointTraveler waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        _waypoints = waypoints;
    }

    /// <inheritdoc/>
    public int Order => 300;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        await _waypoints.ActivateWaypointHereAsync(cancellationToken).ConfigureAwait(false);
        return false;
    }
}

/// <summary>To town from more than a level away: a town portal is quicker than any walk (a few scrolls kept for flight).</summary>
public sealed class TownPortalHomeLeg : ITravelLeg
{
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly ITownPortalTrips _portals;
    private readonly ILogger _logger;

    /// <summary>The leg home by town portal.</summary>
    /// <param name="act">The act's map.</param>
    /// <param name="walk">The retreat.</param>
    /// <param name="portals">The scrolls and the portal home.</param>
    /// <param name="logger">The log lines.</param>
    public TownPortalHomeLeg(IActMap act, IWalkState walk, ITownPortalTrips portals, ILogger<TownPortalHomeLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(portals);
        (_act, _walk, _portals) = (act, walk, portals);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The scrolls kept for flight: no portal home to save a walk with fewer.</summary>
    public const int KeptForFlight = 3;

    /// <inheritdoc/>
    public int Order => 400;

    /// <inheritdoc/>
    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        // To town from more than a level away: a town portal is quicker than any walk (a few scrolls kept for flight).
        if (area == state.Town && !_walk.Retreating && (_act.Act.FindRoute(here, area)?.Count ?? int.MaxValue) > 1 && _portals.ScrollsCarried() >= KeptForFlight)
        {
            NavigationLog.Line(_logger, $"{here} -> {area} by town portal.");
            if (await _portals.TownPortalHomeAsync($"to town from {here}: a portal is quicker than the walk", cancellationToken: cancellationToken).ConfigureAwait(false))
                return true;
        }

        return false;
    }
}

/// <summary>From town, back through the town portal she came home by, when it leads there or on the way.</summary>
public sealed class PortalBackLeg : ITravelLeg
{
    private readonly ITownPortalTrips _portals;

    /// <summary>The leg back through the portal.</summary>
    /// <param name="portals">The portal back.</param>
    public PortalBackLeg(ITownPortalTrips portals)
    {
        ArgumentNullException.ThrowIfNull(portals);
        _portals = portals;
    }

    /// <inheritdoc/>
    public int Order => 500;

    /// <inheritdoc/>
    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        return await _portals.TakePortalBackAsync(state.Area, cancellationToken: cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>A waypoint towards where she goes, when it saves at least two levels.</summary>
public sealed class WaypointShortcutLeg : ITravelLeg
{
    private readonly WaypointTraveler _waypoints;

    /// <summary>The leg by a waypoint on the way.</summary>
    /// <param name="waypoints">The waypoints.</param>
    public WaypointShortcutLeg(WaypointTraveler waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        _waypoints = waypoints;
    }

    /// <inheritdoc/>
    public int Order => 600;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        return await _waypoints.TakeWaypointTowardsAsync(state.Area, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>
/// The route over the act's exits: the next level's warp taken or its seam crossed; stuck on the way, home by portal to
/// go round another way. False (on to the fallbacks) when no route leads there.
/// </summary>
public sealed class RouteLeg : ITravelLeg
{
    private readonly IActMap _act;
    private readonly SeamCrosser _seams;
    private readonly WarpTraveler _warps;
    private readonly NavigationMemory _memory;
    private readonly ITownPortalTrips _portals;
    private readonly ILogger _logger;

    // True while a stuck walk is being left by portal (not again from inside it).
    private bool _portalAfterStuck;

    /// <summary>The leg along the route.</summary>
    /// <param name="act">The act's map.</param>
    /// <param name="seams">The seams walked over.</param>
    /// <param name="warps">The warps taken.</param>
    /// <param name="memory">The crossings that failed her.</param>
    /// <param name="portals">The portal home after a stuck walk.</param>
    /// <param name="logger">The log lines.</param>
    public RouteLeg(IActMap act, SeamCrosser seams, WarpTraveler warps, NavigationMemory memory, ITownPortalTrips portals,
        ILogger<RouteLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(seams);
        ArgumentNullException.ThrowIfNull(warps);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(portals);
        (_act, _seams, _warps, _memory, _portals) = (act, seams, warps, memory, portals);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 700;

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <summary>
    /// The route from <paramref name="here"/> to <paramref name="area"/> over seams a walk crosses (the ones that are
    /// not are noted as failed and gone round); null when there is none.
    /// </summary>
    public IReadOnlyList<RouteStep>? Route(AreaId here, AreaId area)
    {
        var act = _act.Act;
        // Only over seams a walk crosses: the map joins the Spider Forest and the Flayer Jungle, but no walkable way
        // leads from one into the other, and each run began with that walk, a portal home and the way round.
        var route = act.FindRoute(here, area, _memory.FailedSeamsOf(act.Seed));
        while (route?.Where(s => s.Exits[0].Kind != ExitKind.Warp && !_seams.IsWalkable(s)).Select(s => (RouteStep?)s).FirstOrDefault() is { } closed)
        {
            Log($"The map joins {closed.From.Id} and {closed.To.Id}, but no walkable way leads from one into the other: round it.");
            _memory.FailedSeams.Add((act.Seed, closed.From.Id, closed.To.Id));
            route = act.FindRoute(here, area, _memory.FailedSeamsOf(act.Seed));
        }

        return route;
    }

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here, fight, entry) = (state.Area, state.Here, state.Fight, state.Entry);
        var route = Route(here, area);
        if (route is null)
            return false;

        var step = route[0];
        Log($"{here} -> {step.To.Id}{(route.Count > 1 ? $" (then {string.Join(", ", route.Skip(1).Select(s => s.To.Id))})" : "")}.");
        try
        {
            if (step.Exits[0].Kind == ExitKind.Warp)
                await _warps.TakeAsync(step, fight, entry, cancellationToken).ConfigureAwait(false);
            else
                await _seams.CrossAsync(step, fight, cancellationToken).ConfigureAwait(false);
        }
        catch (NavigationStuckException stuck) when (here != state.Town && !_portalAfterStuck && _portals.ScrollsCarried() > 0)
        {
            // No way to the next level on foot (the Durance of Hate's first level: the map puts its stairs back to
            // Travincal where no path leads, and a new game followed, again and again): home by portal, and on by
            // waypoint from there.
            Log($"{stuck.Message} To town by town portal, and on by waypoint.");
            // Not by a waypoint that leads to the same warp again (Catacombs 2's stairs up, never under the cursor:
            // the waypoint back to them and the same failure, twenty minutes round).
            if (step.Exits[0].Kind == ExitKind.Warp)
                _memory.StuckWarps.Add((_act.Act.Seed, here, step.To.Id));
            // A seam that found no way through (the Spider Forest into the Flayer Jungle: the map joins them, but no
            // path led there, and the portal home and the walk back failed the same, 40 times, until the bot stopped):
            // another way round next time (by the Great Marsh).
            else
                _memory.FailedSeams.Add((_act.Act.Seed, here, step.To.Id));
            _portalAfterStuck = true;
            try
            {
                if (!await _portals.TownPortalHomeAsync($"stuck on the way from {here}: to town, to go round another way", cancellationToken: cancellationToken).ConfigureAwait(false))
                    throw;
                // Not back through it: it leads to where she was stuck (at 09:44 the portal took her straight back
                // into the Durance, and the same no-path ended the game).
                _portals.ForgetPortal();
            }
            finally
            {
                _portalAfterStuck = false;
            }
        }

        return true;
    }
}

/// <summary>Tristram and other levels a portal leads to have no exits: take the red portal back.</summary>
public sealed class RedPortalLeg : ITravelLeg
{
    private readonly HeartbeatPlayer _player;
    private readonly Lazy<IObjectUse> _objects;
    private readonly GameReader _reader;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly ILogger _logger;

    /// <summary>The leg back through a red portal.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="objects">The portal's click (the ObjectInteractor), taken late.</param>
    /// <param name="reader">The objects in sight.</param>
    /// <param name="transitions">The wait for the next area.</param>
    /// <param name="logger">The log lines.</param>
    public RedPortalLeg(HeartbeatPlayer player, Lazy<IObjectUse> objects, GameReader reader, IAreaTransitionWaiter transitions,
        ILogger<RedPortalLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(transitions);
        (_player, _objects, _reader, _transitions) = (player, objects, reader, transitions);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 800;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        // Tristram and other levels a portal leads to have no exits: take the red portal back.
        if (_reader.ReadObjects().FirstOrDefault(o => o.IsRedPortal) is { } portal)
        {
            NavigationLog.Line(_logger, $"No way from {here} to {area} on foot: taking the red portal.");
            await _objects.Value.UseObjectAsync(portal.Class, until: () => _player.Player().Area != here, cancellationToken: cancellationToken).ConfigureAwait(false);
            await _transitions.WaitForAreaAsync(_player.Player().Area, seconds: 8, cancellationToken).ConfigureAwait(false);
            return true;
        }

        return false;
    }
}

/// <summary>
/// No way on foot from here (the Lost City to the Canyon of the Magi, past the Arcane Sanctuary): to town, where the
/// waypoints are, and on from there.
/// </summary>
public sealed class NoRoutePortalHomeLeg : ITravelLeg
{
    private readonly ITownPortalTrips _portals;
    private readonly ILogger _logger;

    /// <summary>The leg home by town portal when no route leads on.</summary>
    /// <param name="portals">The scrolls and the portal home.</param>
    /// <param name="logger">The log lines.</param>
    public NoRoutePortalHomeLeg(ITownPortalTrips portals, ILogger<NoRoutePortalHomeLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(portals);
        _portals = portals;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 810;

    /// <inheritdoc/>
    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        // No way on foot from here (the Lost City to the Canyon of the Magi, past the Arcane Sanctuary): to town,
        // where the waypoints are, and on from there.
        if (here != state.Town && area != state.Town && _portals.ScrollsCarried() > 0)
        {
            NavigationLog.Line(_logger, $"No way from {here} to {area} on foot: to town by town portal first.");
            if (await _portals.TownPortalHomeAsync($"no way from {here} to {area} on foot: to the waypoints in town", cancellationToken: cancellationToken).ConfigureAwait(false))
                return true;
        }

        return false;
    }
}

/// <summary>No portal either (the Lost City with no scrolls): the waypoint home.</summary>
public sealed class WaypointHomeLeg : ITravelLeg
{
    private readonly WaypointTraveler _waypoints;

    /// <summary>The leg home by waypoint when no route leads on.</summary>
    /// <param name="waypoints">The waypoints.</param>
    public WaypointHomeLeg(WaypointTraveler waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        _waypoints = waypoints;
    }

    /// <inheritdoc/>
    public int Order => 820;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        // No portal either (the Lost City with no scrolls: the bot stopped at each of 23 restarts): the waypoint
        // home, else a new game, which starts in town.
        return state.Here != state.Town && await _waypoints.TakeWaypointTowardsAsync(state.Town, cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>No way, no portal and no waypoint: a new game, which starts in town (once a process).</summary>
public sealed class NewGameLeg : ITravelLeg
{
    private readonly NewGameFallbackBudget _budget;
    private readonly GameSessionManager _session;
    private readonly ILogger _logger;

    /// <summary>The leg by a new game when nothing else leads on.</summary>
    /// <param name="budget">The one new game a process may start for want of a route.</param>
    /// <param name="session">The new game.</param>
    /// <param name="logger">The log lines.</param>
    public NewGameLeg(NewGameFallbackBudget budget, GameSessionManager session, ILogger<NewGameLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(session);
        (_budget, _session) = (budget, session);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 830;

    /// <inheritdoc/>
    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        if (here != state.Town && _budget.TryTake())
        {
            NavigationLog.Line(_logger, $"No way from {here} to {area}, no portal and no waypoint: a new game, in town.");
            await _session.NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
            return true;
        }

        return false;
    }
}
