using D2Dotnet.Data;
using D2Dotnet.Automation.Steps.Routines;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace D2Dotnet.Automation.Navigation;

// Stage 32 of docs/architecture.md: the SampleBot's Bot.Waypoints.cs (ActivateWaypointHere, ActivateWaypoint,
// ActivateWaypointHereOnce, TakeWaypointTowards, UseWaypoint and PresetWaypoint; Bot.cs:491-680 before the split), moved
// verbatim with their comments. What the character has is the IWaypointRegistry's (World), the waypoints and warps that
// failed her the NavigationMemory's, the panel's clicks the IWaypointMenu's (Steps.Panels.WaypointPanel). Departures:
// the plan put UseWaypoint on WaypointPanel, but it walks up to the waypoint and clicks it (L3 work: the Walker and the
// object click), which an L2 panel may not do; it is here, over the panel's Choose and CloseIfOpen, as the warps are the
// WarpTraveler's. TakeWaypointTowards's choice is WaypointTowards (no game action), so it can be asked and tested on its
// own; the lines go through [LoggerMessage] in the same words.
// Stage 61: the members that walk, click and wait are asynchronous (ActivateWaypointHereAsync, ActivateWaypointAsync,
// TakeWaypointTowardsAsync, UseWaypointAsync), the menu's members awaited, not bridged; the choice (WaypointTowards) and
// the map's spot (PresetWaypoint) stay synchronous; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the retreat
// the IWalkState's, the click on a waypoint the ObjectInteractor's (IObjectUse, through Lazy: it walks, and the walk
// travels), the dialog closed after a waypoint that did not take her the INpcDialogOpener's (the NpcInteractor, through
// Lazy: it travels), the failure the ProofTrail's.

/// <summary>The waypoint a journey takes: where to, how many levels it leaves to walk, and how many the walk was.</summary>
/// <param name="Area">The waypoint's area.</param>
/// <param name="Left">The levels left to walk from it.</param>
/// <param name="Walking">The levels to walk from where she is.</param>
public readonly record struct WaypointChoice(AreaId Area, int Left, int Walking);

/// <summary>The waypoints: activated on the way, and taken towards where she is going.</summary>
public sealed class WaypointTraveler : IWaypointActivationSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(Reporter); init => _runner = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly PanelCloser _panels;
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly Lazy<IObjectUse> _objects;
    private readonly Lazy<INpcDialogOpener> _dialogs;
    private readonly ProofTrail _proof;
    private readonly IWalker _walker;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IWaypointMenu _menu;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly IWaypointRegistry _registry;
    private readonly NavigationMemory _memory;
    private readonly ILogger _logger;

    /// <summary>The waypoints, walked to and clicked, the menu clicked through <paramref name="menu"/>.</summary>
    /// <param name="player">Her, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where she stands.</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="act">The act's map.</param>
    /// <param name="walk">The retreat (no waypoint taken while retreating).</param>
    /// <param name="objects">The click on a waypoint (the ObjectInteractor), taken late.</param>
    /// <param name="dialogs">The dialog closed after a waypoint that did not take her (the NpcInteractor), taken late.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="walker">The walk up to a waypoint.</param>
    /// <param name="reader">The waypoint object and the menus.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="menu">The waypoint menu's clicks.</param>
    /// <param name="transitions">The wait for the destination.</param>
    /// <param name="registry">The waypoints she has.</param>
    /// <param name="memory">The waypoints and warps that failed her.</param>
    /// <param name="logger">The log lines.</param>
    public WaypointTraveler(HeartbeatPlayer player, IPlayerGrid grid, PanelCloser panels, IActMap act, IWalkState walk, Lazy<IObjectUse> objects,
        Lazy<INpcDialogOpener> dialogs, ProofTrail proof, IWalker walker, GameReader reader, IGameClock clock,
        IWaypointMenu menu, IAreaTransitionWaiter transitions, IWaypointRegistry registry, NavigationMemory memory,
        ILogger<WaypointTraveler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(objects);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(walker);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(memory);
        (_player, _walker, _reader, _clock, _menu, _transitions, _registry, _memory) =
            (player, walker, reader, clock, menu, transitions, registry, memory);
        (_act, _walk, _objects, _dialogs, _proof) = (act, walk, objects, dialogs, proof);
        (_grid, _panels) = (grid, panels);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The waypoints she has.</summary>
    public IWaypointRegistry Registry => _registry;

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <summary>
    /// Activates the waypoint of the level the player is in when it is not activated yet and close by (40 subtiles):
    /// a click on it opens the waypoint menu, which is closed again.
    /// </summary>
    public Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default) =>
        // A level with a waypoint the character lacks: that first, before going on (it saves the walk next time).
        ActivateWaypointAsync(force: false, cancellationToken);

    /// <summary>
    /// Activates the waypoint of the level she stands in (walking to it and clicking it): unless forced, only one not on
    /// record yet. True when it is on record afterwards.
    /// </summary>
    public async Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default)
    {
        var activated = new StrongBox<bool>();
        await Runner.RunAsync(Activate(force, activated), cancellationToken: cancellationToken).ConfigureAwait(false);
        return activated.Value;
    }

    /// <inheritdoc/>
    public Routine Activate(bool force, StrongBox<bool> activated)
    {
        ArgumentNullException.ThrowIfNull(activated);
        return cancellationToken => ActivateCore(force, activated, cancellationToken);
    }

    // (The forced activation and the one on the way were two copies of the walk and the click; one now, the forced one
    // only not stopped by a waypoint on record or a retreat.)
    private async IAsyncEnumerable<RoutineMark> ActivateCore(bool force, StrongBox<bool> activated, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var player = Player();
        if (player.Area.IsTown() || !WaypointPanel.HasWaypoint(player.Area) || (!force && (_walk.Retreating || _registry.Has(player, player.Area)))
            || PresetWaypoint() is not { } spot)
        {
            activated.Value = _registry.Has(Player(), player.Area);
            yield break;
        }

        Log($"Activating the {player.Area} waypoint.");
        await foreach (var mark in Walks.To(_walker, _grid.GridHere(), spot, 6, fight: true, what: "the waypoint")(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
        var used = new StrongBox<bool>();
        if (_reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class is { } waypoint)
        {
            await foreach (var mark in ObjectUses.Use(_objects.Value, waypoint, used, until: () => _reader.ReadMenus().Waypoint)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (used.Value)
        {
            Remember(player.Area);
            // (Activated the moment its menu is up, which was waited for: closed at once; it was 400 ms more.)
            _panels.ClosePanels();
            activated.Value = true;
        }
        else
        {
            _proof.Failure($"Could not activate the {player.Area} waypoint.");
            activated.Value = false;
        }
    }

    /// <summary>
    /// The waypoint to take towards <paramref name="area"/>: the player's level has one, the player has the waypoint
    /// that leaves the fewest levels to walk, and it saves at least two of them, close enough for what it saves. Null
    /// when there is none; nothing is done.
    /// </summary>
    public WaypointChoice? WaypointTowards(AreaId area)
    {
        var player = Player();
        var act = _act.Act;
        if (_walk.Retreating || act[player.Area].Waypoints.Count == 0 || act.Find(area) is null)
            return null;
        if (PresetWaypoint() is not { } waypoint)
            return null;
        var toWaypoint = player.Position.DistanceTo(waypoint);
        // The activated waypoints are not in memory's list (Reign of the Warlock): the bot's own record of them counts.
        var walking = act.FindRoute(player.Area, area)?.Count ?? int.MaxValue;
        var best = player.AvailableWaypoints.Concat(_registry.Known(player)).Distinct()
            .Where(w => w != player.Area && act.Find(w) is not null && !_memory.FailedWaypoints.Contains(w)
                && !(act.FindRoute(w, area) is { Count: > 0 } way && _memory.StuckWarps.Contains((act.Seed, w, way[0].To.Id))))
            .Select(w => (Area: w, Left: act.FindRoute(w, area)?.Count ?? int.MaxValue))
            .Where(w => w.Left != int.MaxValue)
            .OrderBy(w => w.Left)
            .FirstOrDefault();
        if (best.Area == default || best.Left > walking - 2)
            return null;
        // Only a waypoint close enough for what it saves: 60 subtiles, and 60 more for each level saved past two (a
        // walk across a level to one, through its monsters, is no shortcut for one level). In town, any.
        if (!player.Area.IsTown() && toWaypoint > 60 + 60 * Math.Max(0, walking - best.Left - 2))
            return null;
        return new WaypointChoice(best.Area, best.Left, walking);
    }

    /// <summary>
    /// Takes a waypoint towards <paramref name="area"/> when the player's level has one, the player has the waypoint
    /// that leaves the fewest levels to walk, and it saves at least two of them. True when it took one.
    /// </summary>
    public async Task<bool> TakeWaypointTowardsAsync(AreaId area, CancellationToken cancellationToken = default)
    {
        var went = new StrongBox<bool>();
        await Runner.RunAsync(TakeWaypointTowards(area, went), cancellationToken: cancellationToken).ConfigureAwait(false);
        return went.Value;
    }

    /// <summary>
    /// <see cref="TakeWaypointTowardsAsync"/> as a routine: the waypoint's own task ("taking the waypoint to …") when there is
    /// one worth taking; <paramref name="went"/> is true when it took her there.
    /// </summary>
    /// <param name="area">Where she is going.</param>
    /// <param name="went">Set when a waypoint took her on.</param>
    public Routine TakeWaypointTowards(AreaId area, StrongBox<bool> went)
    {
        ArgumentNullException.ThrowIfNull(went);
        return cancellationToken => TakeWaypointTowardsCore(area, went, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> TakeWaypointTowardsCore(AreaId area, StrongBox<bool> went, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (WaypointTowards(area) is not { } best)
            yield break;
        Log($"Taking the waypoint to {best.Area} ({best.Left} levels from {area}, instead of {best.Walking} on foot).");
        await foreach (var mark in UseWaypoint(best.Area, went)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
            yield return mark;
    }

    /// <summary>Uses the level's waypoint to go to <paramref name="destination"/>, which the player must have.</summary>
    public async Task<bool> UseWaypointAsync(AreaId destination, CancellationToken cancellationToken = default)
    {
        var went = new StrongBox<bool>();
        await Runner.RunAsync(UseWaypoint(destination, went), cancellationToken: cancellationToken).ConfigureAwait(false);
        return went.Value;
    }

    /// <summary>Where a waypoint taken is a task of the panel's tree ("taking the waypoint to the Catacombs"); null: none.</summary>
    public IActivityReporter? Reporter { get; init; }

    /// <summary>The game's names of the areas, for the panel; null: the area's kind is shown.</summary>
    public Localization? Names { get; init; }

    // What a player calls an area, from the game's strings.
    private string Name(AreaId area) => Names?.NameOf(area) ?? area.ToString();

    /// <summary>
    /// <see cref="UseWaypointAsync"/> as a routine, the task "taking the waypoint to …" of the panel's tree: a mark before the
    /// walk to it, its opening, the choice and the wait to arrive; <paramref name="went"/> is true when she got there.
    /// </summary>
    /// <param name="destination">Where to (she must have its waypoint).</param>
    /// <param name="went">Set when she arrived.</param>
    public Routine UseWaypoint(AreaId destination, StrongBox<bool> went)
    {
        ArgumentNullException.ThrowIfNull(went);
        return Routines.Under($"taking the waypoint to {Name(destination)}", cancellationToken => UseWaypointCore(destination, went, cancellationToken));
    }

    private async IAsyncEnumerable<RoutineMark> UseWaypointCore(AreaId destination, StrongBox<bool> went, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (!WaypointPanel.HasWaypoint(destination))
            yield break;

        var waypoint = _reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        if (waypoint is null)
        {
            if (PresetWaypoint() is { } spot)
            {
                await foreach (var mark in Routines.Under("walking to the waypoint", Walks.To(_walker, _grid.GridHere(), spot, arriveWithin: 6, fight: true))(cancellationToken)
                                   .WithCancellation(cancellationToken).ConfigureAwait(false))
                    yield return mark;
            }

            waypoint = _reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        }

        var open = new StrongBox<bool>();
        if (waypoint is { } wp)
        {
            await foreach (var mark in Routines.Under("opening the waypoint", ObjectUses.Use(_objects.Value, wp, open, until: () => _reader.ReadMenus().Waypoint))(cancellationToken)
                               .WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }

        if (!open.Value)
        {
            _proof.Failure("Could not open the waypoint.");
            yield break;
        }

        yield return new RoutineMark($"choosing {Name(destination)} on the waypoint");
        await _menu.ChooseAsync(destination, cancellationToken).ConfigureAwait(false);
        yield return new RoutineMark($"on the way to {Name(destination)}");
        if (await _transitions.WaitForAreaAsync(destination, seconds: 10, cancellationToken).ConfigureAwait(false))
        {
            Remember(destination);
            went.Value = true;
            yield break;
        }

        Log($"The waypoint did not take the player to {destination}.");
        _memory.FailedWaypoints.Add(destination); // not activated after all: not tried again
        if (_registry.Forget(destination))
            Log($"Forgetting the {destination} waypoint.");
        yield return new RoutineMark("closing the waypoint");
        await _dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _menu.CloseIfOpenAsync(cancellationToken).ConfigureAwait(false);
    }

    // She has the waypoint: known from here on, whatever it did before.
    private void Remember(AreaId area)
    {
        _registry.Remember(area);
        _memory.FailedWaypoints.Remove(area);
    }

    /// <summary>Where the player's level places its waypoint, in world subtiles; null when it has none.</summary>
    public Point? PresetWaypoint()
    {
        var level = _act.Act[Player().Area];
        return level.Waypoints.Count > 0 ? level.ToWorld(level.Waypoints[0].Position) : null;
    }
}
