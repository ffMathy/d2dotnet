using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

using Wolverine;

namespace D2Dotnet.Automation.Navigation;

// Stage 32 of the architecture's migration: the branches of the SampleBot's Bot.Travel loop (Bot.Travel.cs), each moved verbatim
// with its comments and log lines into an ITravelLeg, in the same precedence (Order). A leg that went on with the loop
// ("continue") returns true; one that fell through to the next branch returns false; the throws are the same.
// Stage 61: TryTravelAsync, the walks, waypoints, warps, seams and waits awaited, a token passed down; a leg that waits
// on nothing of its own is complete when it returns (the town portal trips and the new game turn asynchronous later).
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the retreat
// the IWalkState's, the click on the Arcane Sanctuary's portal and on a red portal the ObjectInteractor's (IObjectUse,
// through Lazy: it walks, and the walk's way out of a stall travels).
// Every leg marks a checkpoint before each step (.claude/rules/flow-and-interrupts.md), a journey or a waypoint taken
// first awaited whole (its marks the journey's). What the leg decides and logs is unchanged.

/// <summary>In another act: to this act's town, and the waypoint there to that act's town (a town's is always active).</summary>
public sealed class CrossActLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly GameDatabase _data;
    private readonly IActMap _act;
    private readonly WaypointTraveler _waypoints;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly ILogger _logger;

    /// <summary>The leg to another act's town by its waypoint.</summary>
    /// <param name="data">The levels' acts.</param>
    /// <param name="act">The act the character is in.</param>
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
        if (_data.Levels.Find(area)?.Act is not { } targetAct || targetAct == _act.Act.Act)
            return false;
        if (here != state.Town)
        {
            await state.TravelFirstToAsync(state.Town, cancellationToken).ConfigureAwait(false);
            return true;
        }

        var town = _data.Levels.Where(l => l.Act == targetAct).Select(l => l.Id).First(Areas.IsTown);
        NavigationLog.Line(_logger, $"{here} -> {town} by waypoint (on to {area}, in {targetAct}).");
        if (!await _waypoints.UseWaypointAsync(town, cancellationToken).ConfigureAwait(false))
            throw new AutomationStoppedException($"The waypoint did not take them to {town}.");
        await _steps.MarkAsync($"on the way to {state.NameOf(town)}", cancellationToken).ConfigureAwait(false);
        await _transitions.WaitWhileLoadingAsync(cancellationToken).ConfigureAwait(false);
        return true;
    }
}

/// <summary>The Arcane Sanctuary is a portal's, in the Palace Cellar's third level.</summary>
public sealed class ArcaneSanctuaryLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly IActMap _act;
    private readonly Wolverine.IMessageBus _bus;
    private readonly IAreaTransitionWaiter _transitions;

    /// <summary>The leg into the Arcane Sanctuary by its portal.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="act">The act's map.</param>
    /// <param name="bus">The walk up to the portal and its click, as commands.</param>
    /// <param name="transitions">The wait for the Sanctuary.</param>
    public ArcaneSanctuaryLeg(HeartbeatPlayer player, IPlayerGrid grid, IActMap act, Wolverine.IMessageBus bus, IAreaTransitionWaiter transitions)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(transitions);
        (_player, _act, _bus, _transitions) = (player, act, bus, transitions);
        _grid = grid;
    }

    /// <summary>Whether the Sanctuary's own waypoint takes them there from where they stand: then that leg does (null: by its portal always).</summary>
    public WaypointTraveler? Waypoints { get; init; }

    /// <inheritdoc/>
    public int Order => 200;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        if (area == AreaId.ArcaneSanctuary && Waypoints?.WaypointTowards(area) is not null)
            return false;
        // The Arcane Sanctuary is a portal's, in the Palace Cellar's third level.
        if (area == AreaId.ArcaneSanctuary && here != AreaId.PalaceCellarLevel3 && _act.Act.FindRoute(here, area) is null)
        {
            await state.TravelFirstToAsync(AreaId.PalaceCellarLevel3, cancellationToken).ConfigureAwait(false);
            return true;
        }

        if (area != AreaId.ArcaneSanctuary || here != AreaId.PalaceCellarLevel3)
            return false;
        // (Bot.PresetPosition: where the level places the object.)
        if (_act.Act[_player.Player().Area].FindPreset(ObjectId.ArcaneSanctuaryPortal) is { } portalSpot)
        {
            using (_steps.Task("walking to the portal to the Arcane Sanctuary"))
                await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), portalSpot, ArriveWithin: 6, Fight: state.Fight), cancellationToken).ConfigureAwait(false);
        }

        bool used;
        using (_steps.Task("taking the portal to the Arcane Sanctuary"))
            used = await _bus.InvokeAsync<bool>(new Interaction.UseObject(ObjectId.ArcaneSanctuaryPortal, Until: () => _player.Player().Area == AreaId.ArcaneSanctuary), cancellationToken).ConfigureAwait(false);
        if (!used)
            throw new NavigationStuckException("Could not take the portal to the Arcane Sanctuary.");
        await _transitions.WaitForAreaAsync(AreaId.ArcaneSanctuary, seconds: 10, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

/// <summary>A level with a waypoint the character lacks: that first, before going on (it never ends the hop).</summary>
public sealed class ActivatePassingWaypointLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly IWaypointActivation _waypoints;

    /// <summary>The waypoint of a level passed, activated.</summary>
    /// <param name="waypoints">The waypoints.</param>
    public ActivatePassingWaypointLeg(IWaypointActivation waypoints)
    {
        ArgumentNullException.ThrowIfNull(waypoints);
        _waypoints = waypoints;
    }

    /// <inheritdoc/>
    public int Order => 300;

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        // (Never ends the hop: took stays false. The activation's walk and click nested, under the journey.)
        await _waypoints.ActivateWaypointHereAsync(cancellationToken).ConfigureAwait(false);
        return false;
    }
}

/// <summary>
/// To town from more than a level away, or from far off its gate in the level beside it: a town portal is quicker than the walk (a few scrolls kept for flight). And on the way to
/// another level, when a waypoint taken from town leaves at least two levels fewer to walk (<see cref="WaypointTraveler.ByTown"/>).
/// </summary>
public sealed class TownPortalHomeLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly ITownPortalTrips _portals;
    private readonly IMessageBus _bus;
    private readonly ILogger _logger;

    /// <summary>The leg home by town portal.</summary>
    /// <param name="act">The act's map.</param>
    /// <param name="walk">The retreat.</param>
    /// <param name="portals">The scrolls.</param>
    /// <param name="bus">The commands' bus: the portal home (<see cref="TakePortalHome"/>).</param>
    /// <param name="logger">The log lines.</param>
    public TownPortalHomeLeg(IActMap act, IWalkState walk, ITownPortalTrips portals, IMessageBus bus, ILogger<TownPortalHomeLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(bus);
        (_act, _walk, _portals, _bus) = (act, walk, portals, bus);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The waypoints, for the way to another level by town; null: only town itself is gone to by portal.</summary>
    public WaypointTraveler? Waypoints { get; init; }

    /// <summary>The scrolls kept for flight: no portal home to save a walk with fewer.</summary>
    public const int KeptForFlight = 3;

    /// <inheritdoc/>
    public int Order => 400;

    // As far as one runs in the three to four seconds a portal takes to open and to be stepped into.
    private const int AsFastAsAPortal = 50;

    // How far the nearest way into town is, as the crow flies; null when the map shows none.
    private double? ToTheGate(TravelState state)
    {
        var level = _act.Act[state.Here];
        return level.Exits.Where(e => e.Destination == state.Area).Select(e => (double?)state.Entry.DistanceTo(level.ToWorld(e.Position))).Min();
    }

    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        if (area != state.Town && !_walk.Retreating && _portals.ScrollsCarried() >= KeptForFlight && Waypoints?.ByTown(area) is { } by)
        {
            NavigationLog.Line(_logger, $"{here} -> {area} by town portal and the waypoint to {by.Area}: {by.Left} levels to walk from there, {by.Walking} on foot.");
            if (!await _bus.InvokeAsync<bool>(new TakePortalHome($"on to {state.NameOf(area)} by way of town: a portal and a waypoint are quicker than the walk"), cancellationToken).ConfigureAwait(false))
                return false;
            // (Not back through the portal just come by: it leads where the walk is longer.)
            _portals.ForgetPortal();
            // The town they pass through is a visit as any between two quests. (Aldren went through Lut Gholein with no healing potion
            // left, 60% life and 9,700 gold, and stood in the Lost City at 21% half a minute later; run3950 20:47:12, 23 December 2026.)
            await _bus.InvokeAsync(new VisitTown(TownVisitProfile.Full), cancellationToken).ConfigureAwait(false);
            await _bus.InvokeAsync(new HealInTown(), cancellationToken).ConfigureAwait(false);
            return true;
        }

        // To town from more than a level away: a town portal is quicker than any walk (a few scrolls kept for flight). In the level beside it, from where the gate is
        // farther than it is run to while a portal opens and is stepped into.
        // (Home from Shenk through all of the Bloody Foothills on foot, seventy seconds, eight portals opened on the way for the flight and none taken; run4402 04:25:20-04:26:30,
        // 29 December 2026.)
        if (area != state.Town || _walk.Retreating || _portals.ScrollsCarried() < KeptForFlight
            || (_act.Act.FindRoute(here, area)?.Count ?? int.MaxValue) <= 1 && ToTheGate(state) is not > AsFastAsAPortal)
            return false;
        NavigationLog.Line(_logger, $"{here} -> {area} by town portal.");
        return await _bus.InvokeAsync<bool>(new TakePortalHome($"to town from {state.NameOf(here)} for {state.NameOf(area)}: a portal is quicker than the walk"), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>From town, back through the town portal the character came home by, when it leads there or on the way.</summary>
public sealed class PortalBackLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly IMessageBus _bus;

    /// <summary>The leg back through the portal.</summary>
    /// <param name="bus">The commands' bus: the portal back (<see cref="TakePortalBack"/>).</param>
    public PortalBackLeg(IMessageBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
    }

    /// <inheritdoc/>
    public int Order => 500;

    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        // (A mark with no words: whether a portal back leads there is the trip's to know, and it tells the panel itself.)
        return await _bus.InvokeAsync<bool>(new TakePortalBack(state.Area), cancellationToken).ConfigureAwait(false);
    }
}

/// <summary>A waypoint towards where the character goes, when it saves at least two levels.</summary>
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
    public Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        return _waypoints.TakeWaypointTowardsAsync(state.Area, cancellationToken);
    }

}

/// <summary>
/// The route over the act's exits: the next level's warp taken or its seam crossed; stuck on the way, home by portal to
/// go round another way. False (on to the fallbacks) when no route leads there.
/// </summary>
public sealed class RouteLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly IActMap _act;
    private readonly SeamCrosser _seams;
    private readonly WarpTraveler _warps;
    private readonly NavigationMemory _memory;
    private readonly ITownPortalTrips _portals;
    private readonly IMessageBus _bus;
    private readonly ILogger _logger;

    // True while a stuck walk is being left by portal (not again from inside it).
    private bool _portalAfterStuck;

    /// <summary>The leg along the route.</summary>
    /// <param name="act">The act's map.</param>
    /// <param name="seams">The seams walked over.</param>
    /// <param name="warps">The warps taken.</param>
    /// <param name="memory">The crossings that failed them.</param>
    /// <param name="portals">The scrolls, and the portal forgotten.</param>
    /// <param name="bus">The commands' bus: the portal home after a stuck walk (<see cref="TakePortalHome"/>).</param>
    /// <param name="logger">The log lines.</param>
    public RouteLeg(IActMap act, SeamCrosser seams, WarpTraveler warps, NavigationMemory memory, ITownPortalTrips portals, IMessageBus bus,
        ILogger<RouteLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(seams);
        ArgumentNullException.ThrowIfNull(warps);
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(bus);
        (_act, _seams, _warps, _memory, _portals, _bus) = (act, seams, warps, memory, portals, bus);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 700;

    /// <summary>The waypoints, for a level walked to first for its waypoint (null: the route is always walked).</summary>
    public WaypointTraveler? Waypoints { get; init; }

    /// <summary>What the character puts on and calls in town before the character walks out of it (null: nothing).</summary>
    public Func<CancellationToken, Task>? Ready { get; init; }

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

        // The only way left over a seam that failed them before (a walk to and fro in fire or among monsters, not a closed
        // way): walked again, a few times, rather than to town and back to it by waypoint without end.
        if (route is null && OnlyWay(here, area) is { } failed
            && _memory.OnlyWayRetries.GetValueOrDefault((act.Seed, failed.From.Id, failed.To.Id)) < NavigationMemory.OnlyWayRetryLimit)
        {
            var key = (act.Seed, failed.From.Id, failed.To.Id);
            _memory.OnlyWayRetries[key] = _memory.OnlyWayRetries.GetValueOrDefault(key) + 1;
            _memory.FailedSeams.Remove(key);
            Log($"The only way to {area} is from {failed.From.Id} into {failed.To.Id}, which failed them before: tried again ({_memory.OnlyWayRetries[key]} of {NavigationMemory.OnlyWayRetryLimit}).");
            route = Route(here, area);
        }

        return route;
    }

    // The step of the map's way to the area that failed them before, though a walk crosses it; null when the way holds none.
    private RouteStep? OnlyWay(AreaId here, AreaId area)
    {
        var act = _act.Act;
        return act.FindRoute(here, area)?.Where(s => _memory.FailedSeams.Contains((act.Seed, s.From.Id, s.To.Id))
            && (s.Exits[0].Kind == ExitKind.Warp || _seams.IsWalkable(s))).Select(s => (RouteStep?)s).FirstOrDefault();
    }

    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here, fight, entry) = (state.Area, state.Here, state.Fight, state.Entry);
        // To a level with a waypoint first, when the way by it is shorter; there the waypoint leg takes it.
        if (Waypoints?.WaypointLevelTowards(area) is { } byWaypoint && Route(here, byWaypoint) is { } toWaypoint)
        {
            Log($"To {byWaypoint} for its waypoint: {toWaypoint.Count} levels on foot, then by waypoint, instead of {Route(here, area)?.Count.ToString() ?? "no way"} on foot to {area}.");
            area = byWaypoint;
        }

        var route = Route(here, area);
        // (The only way, walked as often as it is worth in this game: stuck, so a new game with its monsters elsewhere, not to town and
        // back by waypoint until the journey's limit stops the bot: River of Flame, run3877 22:07:06 to 22:08:36, 22 December 2026.)
        if (route is null && here != state.Town && OnlyWay(here, area) is { } spent)
            throw new NavigationStuckException($"The only way to {area}, from {spent.From.Id} into {spent.To.Id}, failed them {NavigationMemory.OnlyWayRetryLimit + 1} times in this game.");
        if (route is null)
            return false;

        var step = route[0];
        Log($"{here} -> {step.To.Id}{(route.Count > 1 ? $" (then {string.Join(", ", route.Skip(1).Select(s => s.To.Id))})" : "")}.");
        if (Ready is { } ready && here.IsTown() && !step.To.Id.IsTown())
            await ready(cancellationToken).ConfigureAwait(false);
        // The warp's own steps (its marks the journey's), or the walk over the seam as one step.
        NavigationStuckException? stuck = null;
        try
        {
            if (step.Exits[0].Kind == ExitKind.Warp)
                await _warps.TakeAsync(step, fight, entry, cancellationToken).ConfigureAwait(false);
            else
            {
                using (_steps.Task($"walking into {state.NameOf(step.To.Id)}"))
                    await _seams.CrossAsync(step, fight, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (NavigationStuckException e) when (here != state.Town && !_portalAfterStuck && _portals.ScrollsCarried() > 0)
        {
            stuck = e;
        }

        if (stuck is not null)
        {
            // No way to the next level on foot (the Durance of Hate's first level: the map puts its stairs back to
            // Travincal where no path leads, and a new game followed, again and again): home by portal, and on by
            // waypoint from there.
            // (Once back by the portal where the waypoint only leads to the same way again: what was killed stays dead, and what stood in it moves. In the Maggot Lair one Scarab
            // stood in the lane: run4428 12:50:56-12:51:29, 29 December 2026.)
            var again = step.Exits[0].Kind == ExitKind.Warp && Waypoints?.LeadsBackTo(here, step.To.Id, state.Area) == true
                && !_memory.StuckWarps.Contains((_act.Act.Seed, here, step.To.Id));
            Log($"{stuck.Message} To town by town portal, and {(again ? "back by it, seen to: the waypoint leads to the same way" : "on by waypoint")}.");
            // Not by a waypoint that leads to the same warp again (Catacombs 2's stairs up, never under the cursor:
            // the waypoint back to them and the same failure, twenty minutes round).
            if (step.Exits[0].Kind == ExitKind.Warp)
                _memory.StuckWarps.Add((_act.Act.Seed, here, step.To.Id));
            // A seam that found no way through (the Spider Forest into the Flayer Jungle: the map joins them, but no
            // path led there, and the portal home and the walk back failed the same, 40 times, until the bot stopped):
            // another way round next time (by the Great Marsh).
            else
                _memory.FailedSeams.Add((_act.Act.Seed, here, step.To.Id));
            // (Seen to in town first: back in at once as hurt as before and the mercenary dead still, before three Scarabs in the lane, and home again 4 s later at 47 % life, the
            // portal then given up as they stood round it; Maggot Lair Level 2, run4430 13:36:13-13:36:26, 29 December 2026.)
            if (again)
                throw new NeedTownException($"{stuck.Message} The waypoint leads to the same way: to town to be seen to, and back by the portal.") { Errand = true };
            _portalAfterStuck = true;
            try
            {
                var home = await _bus.InvokeAsync<bool>(new TakePortalHome($"no way on foot into {state.NameOf(step.To.Id)}: a town portal, to go round another way"), cancellationToken).ConfigureAwait(false);
                if (!home)
                    ExceptionDispatchInfo.Throw(stuck);
                // Not back through it: it leads to where the character was stuck (at 09:44 the portal took them straight back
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
    private readonly StepScope _steps = new();

    private readonly HeartbeatPlayer _player;
    private readonly Wolverine.IMessageBus _bus;
    private readonly GameReader _reader;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly ILogger _logger;

    /// <summary>The leg back through a red portal.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="bus">The portal's click (the ObjectInteractor), taken late.</param>
    /// <param name="reader">The objects in sight.</param>
    /// <param name="transitions">The wait for the next area.</param>
    /// <param name="logger">The log lines.</param>
    public RedPortalLeg(HeartbeatPlayer player, Wolverine.IMessageBus bus, GameReader reader, IAreaTransitionWaiter transitions,
        ILogger<RedPortalLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(transitions);
        (_player, _bus, _reader, _transitions) = (player, bus, reader, transitions);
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
        if (_reader.ReadObjects().FirstOrDefault(o => o.IsRedPortal) is not { } portal)
            return false;
        NavigationLog.Line(_logger, $"No way from {here} to {area} on foot: taking the red portal.");
        using (_steps.Task($"taking the red portal out of {state.NameOf(here)}"))
            await _bus.InvokeAsync<bool>(new Interaction.UseObject(portal.Class, Until: () => _player.Player().Area != here), cancellationToken).ConfigureAwait(false);
        await _transitions.WaitForAreaAsync(_player.Player().Area, seconds: 8, cancellationToken).ConfigureAwait(false);
        return true;
    }
}

/// <summary>
/// No way on foot from here (the Lost City to the Canyon of the Magi, past the Arcane Sanctuary): to town, where the
/// waypoints are, and on from there.
/// </summary>
public sealed class NoRoutePortalHomeLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly ITownPortalTrips _portals;
    private readonly IMessageBus _bus;
    private readonly ILogger _logger;

    /// <summary>The leg home by town portal when no route leads on.</summary>
    /// <param name="portals">The scrolls.</param>
    /// <param name="bus">The commands' bus: the portal home (<see cref="TakePortalHome"/>).</param>
    /// <param name="logger">The log lines.</param>
    public NoRoutePortalHomeLeg(ITownPortalTrips portals, IMessageBus bus, ILogger<NoRoutePortalHomeLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(portals);
        ArgumentNullException.ThrowIfNull(bus);
        (_portals, _bus) = (portals, bus);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 810;

    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        // No way on foot from here (the Lost City to the Canyon of the Magi, past the Arcane Sanctuary): to town,
        // where the waypoints are, and on from there.
        if (here == state.Town || area == state.Town || _portals.ScrollsCarried() <= 0)
            return false;
        NavigationLog.Line(_logger, $"No way from {here} to {area} on foot: to town by town portal first.");
        return await _bus.InvokeAsync<bool>(new TakePortalHome($"no way on foot from {state.NameOf(here)} to {state.NameOf(area)}: a town portal to the waypoints"), cancellationToken).ConfigureAwait(false);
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
    public Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        // No portal either (the Lost City with no scrolls: the bot stopped at each of 23 restarts): the waypoint
        // home, else a new game, which starts in town.
        return state.Here != state.Town ? _waypoints.TakeWaypointTowardsAsync(state.Town, cancellationToken) : Task.FromResult(false);
    }

}

/// <summary>No way, no portal and no waypoint: a new game, which starts in town (once a process).</summary>
public sealed class NewGameLeg : ITravelLeg
{
    private readonly StepScope _steps = new();

    private readonly NewGameFallbackBudget _budget;
    private readonly INewGames _session;
    private readonly ILogger _logger;

    /// <summary>The leg by a new game when nothing else leads on.</summary>
    /// <param name="budget">The one new game a process may start for want of a route.</param>
    /// <param name="session">The new game.</param>
    /// <param name="logger">The log lines.</param>
    public NewGameLeg(NewGameFallbackBudget budget, INewGames session, ILogger<NewGameLeg>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(budget);
        ArgumentNullException.ThrowIfNull(session);
        (_budget, _session) = (budget, session);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <inheritdoc/>
    public int Order => 830;

    // (Stage 63: the town portal trips and the new game awaited; was the synchronous TryTravel run to a completed task.)
    /// <inheritdoc/>
    public async Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(state);
        var (area, here) = (state.Area, state.Here);
        if (here == state.Town || !_budget.TryTake())
            return false;
        NavigationLog.Line(_logger, $"No way from {here} to {area}, no portal and no waypoint: a new game, in town.");
        await _steps.MarkAsync($"a new game: no way to {state.NameOf(area)}, no portal and no waypoint", cancellationToken).ConfigureAwait(false);
        await _session.NewGameAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        return true;
    }
}
