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

// Stage 32 of the architecture's migration: the SampleBot's Bot.Waypoints.cs (ActivateWaypointHere, ActivateWaypoint,
// ActivateWaypointHereOnce, TakeWaypointTowards, UseWaypoint and PresetWaypoint; Bot.cs:491-680 before the split), moved
// verbatim with their comments. What the character has is the IWaypointRegistry's (World), the waypoints and warps that
// failed them the NavigationMemory's, the panel's clicks the IWaypointMenu's (Steps.Panels.WaypointPanel). Departures:
// the plan put UseWaypoint on WaypointPanel, but it walks up to the waypoint and clicks it (L3 work: the Walker and the
// object click), which an L2 panel may not do; it is here, over the panel's Choose and CloseIfOpen, as the warps are the
// WarpTraveler's. TakeWaypointTowards's choice is WaypointTowards (no game action), so it can be asked and tested on its
// own; the lines go through [LoggerMessage] in the same words.
// Stage 61: the members that walk, click and wait are asynchronous (ActivateWaypointHereAsync, ActivateWaypointAsync,
// TakeWaypointTowardsAsync, UseWaypointAsync), the menu's members awaited, not bridged; the choice (WaypointTowards) and
// the map's spot (PresetWaypoint) stay synchronous; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map is the IActMap (the ActMapCache), the retreat
// the IWalkState's, the click on a waypoint the ObjectInteractor's (IObjectUse, through Lazy: it walks, and the walk
// travels), the dialog closed after a waypoint that did not take them the INpcDialogOpener's (the NpcInteractor, through
// Lazy: it travels), the failure the ProofTrail's.

/// <summary>The waypoint a journey takes: where to, how many levels it leaves to walk, and how many the walk was.</summary>
/// <param name="Area">The waypoint's area.</param>
/// <param name="Left">The levels left to walk from it.</param>
/// <param name="Walking">The levels to walk from where the character is.</param>
public readonly record struct WaypointChoice(AreaId Area, int Left, int Walking);

/// <summary>The waypoints: activated on the way, and taken towards where the character is going.</summary>
public sealed class WaypointTraveler : IWaypointActivation
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel what
    /// the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own with the reporter.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(Reporter); init => _steps = value; }

    private readonly HeartbeatPlayer _player;
    private readonly IPlayerGrid _grid;
    private readonly PanelCloser _panels;
    private readonly IActMap _act;
    private readonly IWalkState _walk;
    private readonly Wolverine.IMessageBus _bus;
    private readonly Lazy<INpcDialogOpener> _dialogs;
    private readonly ProofTrail _proof;
    private readonly GameReader _reader;
    private readonly IGameClock _clock;
    private readonly IWaypointMenu _menu;
    private readonly IAreaTransitionWaiter _transitions;
    private readonly IWaypointRegistry _registry;
    private readonly NavigationMemory _memory;
    private readonly ILogger _logger;

    /// <summary>The waypoints, walked to and clicked, the menu clicked through <paramref name="menu"/>.</summary>
    /// <param name="player">Them, read afresh at a safe point.</param>
    /// <param name="grid">The level's grid where the character stands.</param>
    /// <param name="panels">The panels closed with Escape.</param>
    /// <param name="act">The act's map.</param>
    /// <param name="walk">The retreat (no waypoint taken while retreating).</param>
    /// <param name="bus">The walk up to a waypoint and its click, as commands.</param>
    /// <param name="dialogs">The dialog closed after a waypoint that did not take them (the NpcInteractor), taken late.</param>
    /// <param name="proof">The failure, pictured.</param>
    /// <param name="reader">The waypoint object and the menus.</param>
    /// <param name="clock">The waits.</param>
    /// <param name="menu">The waypoint menu's clicks.</param>
    /// <param name="transitions">The wait for the destination.</param>
    /// <param name="registry">The waypoints the character has.</param>
    /// <param name="memory">The waypoints and warps that failed them.</param>
    /// <param name="logger">The log lines.</param>
    public WaypointTraveler(HeartbeatPlayer player, IPlayerGrid grid, PanelCloser panels, IActMap act, IWalkState walk, Wolverine.IMessageBus bus,
        Lazy<INpcDialogOpener> dialogs, ProofTrail proof, GameReader reader, IGameClock clock,
        IWaypointMenu menu, IAreaTransitionWaiter transitions, IWaypointRegistry registry, NavigationMemory memory,
        ILogger<WaypointTraveler>? logger = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(panels);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(walk);
        ArgumentNullException.ThrowIfNull(bus);
        ArgumentNullException.ThrowIfNull(dialogs);
        ArgumentNullException.ThrowIfNull(proof);
        ArgumentNullException.ThrowIfNull(reader);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(menu);
        ArgumentNullException.ThrowIfNull(transitions);
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(memory);
        (_player, _reader, _clock, _menu, _transitions, _registry, _memory) =
            (player, reader, clock, menu, transitions, registry, memory);
        (_act, _walk, _bus, _dialogs, _proof) = (act, walk, bus, dialogs, proof);
        (_grid, _panels) = (grid, panels);
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The waypoints the character has.</summary>
    public IWaypointRegistry Registry => _registry;

    private MainPlayer Player() => _player.Player();

    private void Log(string line) => NavigationLog.Line(_logger, line);

    /// <summary>
    /// Activates the waypoint of the level the player is in when it is not activated yet, wherever in the level it is:
    /// a click on it opens the waypoint menu, which is closed again.
    /// </summary>
    public Task ActivateWaypointHereAsync(CancellationToken cancellationToken = default) =>
        // A level with a waypoint the character lacks: that first, before going on (it saves the walk next time).
        ActivateWaypointAsync(force: false, cancellationToken);

    /// <summary>
    /// Activates the waypoint of the level the character stands in (walking to it and clicking it): unless forced, only one not on
    /// record yet. True when it is on record afterwards.
    /// </summary>
    // (The forced activation and the one on the way were two copies of the walk and the click; one now, the forced one
    // only not stopped by a waypoint on record or a retreat.)
    public async Task<bool> ActivateWaypointAsync(bool force, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => ActivateWaypointCoreAsync(force, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    /// <summary>What the character puts on and calls in town before a waypoint takes them out of it (null: nothing).</summary>
    public Func<CancellationToken, Task>? Ready { get; init; }

    /// <summary>Runs for the waypoint past the monsters where that is worth it (null: never).</summary>
    public RunPast? Past { get; init; }

    private async Task<bool> ActivateWaypointCoreAsync(bool force, CancellationToken cancellationToken)
    {
        var player = Player();
        if (player.Area.IsTown() || !WaypointPanel.HasWaypoint(player.Area) || (!force && (_walk.Retreating || _registry.Has(player, player.Area)))
            || PresetWaypoint() is not { } spot)
            return _registry.Has(Player(), player.Area);

        Log($"On the way to the {player.Area} waypoint, to activate it.");
        if (Past is { } past)
            await past.RunAsync(_grid.GridHere(), spot, 6, "the waypoint", cancellationToken: cancellationToken).ConfigureAwait(false);
        await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), spot, 6, Fight: true, What: "the waypoint"), cancellationToken).ConfigureAwait(false);
        var used = _reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class is { } waypoint
            && await _bus.InvokeAsync<bool>(new Interaction.UseObject(waypoint, Until: () => _reader.ReadMenus().Waypoint), cancellationToken).ConfigureAwait(false);
        if (used)
        {
            Remember(player.Area);
            // (Activated the moment its menu is up, which was waited for: closed at once; it was 400 ms more.)
            _panels.ClosePanels();
            return true;
        }

        // (Over the border on the way, for a chest's gold: the journey finds its way back in, and to the waypoint, from there.)
        if (Player().Area is var now && now != player.Area)
        {
            Log($"In {now} on the way to the {player.Area} waypoint: from there again.");
            return false;
        }

        _proof.Failure($"Could not activate the {player.Area} waypoint.");
        return false;
    }

    /// <summary>
    /// The waypoint to take towards <paramref name="area"/>: the player's level has one, the player has the waypoint
    /// that leaves the fewest levels to walk, and it saves at least two of them, close enough for what it saves; from town also
    /// one that saves a single level, when it lies nearer the way on than the way in on foot does. Null when there is none;
    /// nothing is done.
    /// </summary>
    public WaypointChoice? WaypointTowards(AreaId area)
    {
        var player = Player();
        var act = _act.Act;
        // (A retreat too: with no portal, the waypoint home is the quickest way there; 19 levels were walked instead,
        // Catacombs Level 4 to the Rogue Encampment, run3669 22:10, 19 December 2026.)
        if (act[player.Area].Waypoints.Count == 0 || act.Find(area) is null)
            return null;
        if (PresetWaypoint() is not { } waypoint)
            return null;
        var toWaypoint = player.Position.DistanceTo(waypoint);
        // The activated waypoints are not in memory's list (Reign of the Warlock): the bot's own record of them counts.
        var walking = act.FindRoute(player.Area, area)?.Count ?? int.MaxValue;
        var best = Nearest(player, player.Area, area);
        if (best.Area == default || best.Left > walking - 2 && !(best.Left == walking - 1 && player.Area.IsTown() && NearerTheWayOn(player.Area, area, best.Area)))
            return null;
        // Only a waypoint close enough for what it saves: the walk to this level's exit, and 60 subtiles for each level saved past this
        // one, the least it takes to cross one (a walk across a level to one, through its monsters, is no shortcut for one level). In
        // town, any.
        // (The exit's distance was not counted: out of mana, Osmund walked the Cold Plains and the whole Blood Moor home, a minute, past
        // the Cold Plains' waypoint they had come there for, run3894 07:42:57, 23 December 2026.)
        var toExit = act.FindRoute(player.Area, area) is { Count: > 0 } onFoot
            ? onFoot[0].Exits.Select(e => player.Position.DistanceTo(onFoot[0].From.ToWorld(e.Position))).DefaultIfEmpty(0).Min() : 0;
        // (No way on foot saves without end, as a double: 60 times that many levels ran over into less than none, and no waypoint was ever taken
        // where no walk leads on. From the Halls of Pain, walked to for its waypoint, by a portal home instead: run3976 01:52:44, 24 December 2026.)
        if (!player.Area.IsTown() && toWaypoint > toExit + 60.0 * (walking - best.Left - 1))
            return null;
        return new WaypointChoice(best.Area, best.Left, walking);
    }

    // The least a waypoint of the next level has to save of the walk through it to be taken from town (subtiles): the walk to the town's own waypoint and its menu.
    private const int WorthTheMenu = 60;

    // Whether the next level's own waypoint lies nearer to where the way goes on than the way in on foot does.
    // (Hell's Spider Forest, 925 steps from the docks to the Great Marsh and driven out of it time after time, its waypoint halfway: walked from the docks each time, as the
    // waypoint saved one level only; run4445 17:13:41, 29 December 2026.)
    private bool NearerTheWayOn(AreaId town, AreaId area, AreaId waypoint)
    {
        var act = _act.Act;
        if (act.FindRoute(town, area) is not { Count: >= 2 } onFoot || onFoot[0].To.Id != waypoint || onFoot[0].To.Waypoints is not [var spot, ..])
            return false;
        var way = act.FindRoute(waypoint, area) is [var next, ..] ? next.Exits.Select(e => e.Position).ToList() : [];
        var ways = onFoot[0].To.Exits.Where(e => e.Destination == town).Select(e => e.Position).ToList();
        return way.Count > 0 && ways.Count > 0
            && way.Min(e => e.DistanceTo(spot.Position)) + WorthTheMenu <= way.Min(e => ways.Min(e.DistanceTo));
    }

    // The waypoint the character has, other than that of <paramref name="from"/>, with the fewest levels left to walk to <paramref name="area"/>.
    private (AreaId Area, int Left) Nearest(MainPlayer player, AreaId from, AreaId area)
    {
        var act = _act.Act;
        return player.AvailableWaypoints.Concat(_registry.Known(player)).Distinct()
            .Where(w => w != from && act.Find(w) is not null && !_memory.FailedWaypoints.Contains(w))
            .Select(w => (Area: w, Way: act.FindRoute(w, area)))
            .Where(w => w.Way is not null)
            // (One whose way leads through a warp the character got stuck before, only where every other's does as well: with the Durance's second level's stairs down given up
            // once, among monsters, Travincal's was taken instead of its own, through the High Council and both levels to the same stairs; run4370 19:04:37, 28 December 2026.)
            .OrderBy(w => w.Way!.Any(step => _memory.StuckWarps.Contains((act.Seed, step.From.Id, step.To.Id))))
            .ThenBy(w => w.Way!.Count)
            .Select(w => (w.Area, Left: w.Way!.Count))
            .FirstOrDefault();
    }

    /// <summary>Whether the way to <paramref name="area"/> by the best waypoint the character has leads from <paramref name="here"/> into <paramref name="to"/> again; with no waypoint, it does.</summary>
    internal bool LeadsBackTo(AreaId here, AreaId to, AreaId area) =>
        Nearest(Player(), here, area) is var best && (best.Area == default || _act.Act.FindRoute(best.Area, area)?.Any(s => s.From.Id == here && s.To.Id == to) == true);

    /// <summary>
    /// The levels left to walk to <paramref name="area"/> by a town portal home and a waypoint from town, and those on foot from here,
    /// when the way by town leaves at least two fewer. Null when it does not, in town, or with a waypoint to take where the character
    /// is (<see cref="WaypointTowards"/>).
    /// </summary>
    /// <param name="area">Where the character is going.</param>
    // (From Khalim's Brain at the bottom of the Flayer Dungeon to the Sewers, Thornwyn set off on foot up three levels, past what was
    // left of an immune pack, with the Flayer Jungle's waypoint theirs and 10 scrolls, run3865 18:35:56, 22 December 2026.)
    public WaypointChoice? ByTown(AreaId area)
    {
        var player = Player();
        var act = _act.Act;
        if (player.Area.IsTown() || area.IsTown() || act.Find(area) is null || act.Find(player.Area) is null || WaypointTowards(area) is not null
            || act.FindRoute(player.Area, area)?.Count is not { } walking)
            return null;
        var best = Nearest(player, player.Area, area);
        return best.Area == default || best.Left > walking - 2 ? null : new WaypointChoice(best.Area, best.Left, walking);
    }

    /// <summary>
    /// The level to walk to first on the way to <paramref name="area"/>, for its waypoint: when walking to a level with a
    /// waypoint the character has, taking it to the one of theirs nearest <paramref name="area"/> and walking on from there leaves at
    /// least two levels fewer to walk than the whole way on foot. Null when walking straight there is as quick, or their own
    /// level has such a waypoint (<see cref="WaypointTowards"/> takes it).
    /// </summary>
    /// <param name="area">Where the character is going.</param>
    // (The user, 19 December 2026: "when there are no town portals, the fastest way home is not walking all the way back,
    // but just walking to the nearest waypoint and then taking it to town. Same the other way around. Use waypoints between
    // levels if it's faster.")
    public AreaId? WaypointLevelTowards(AreaId area)
    {
        var player = Player();
        var act = _act.Act;
        if (player.Area.IsTown() || act.Find(area) is null || act.Find(player.Area) is null)
            return null;
        var walking = act.FindRoute(player.Area, area)?.Count ?? int.MaxValue;
        var mine = player.AvailableWaypoints.Concat(_registry.Known(player)).Distinct()
            .Where(w => act.Find(w) is not null && !_memory.FailedWaypoints.Contains(w)).ToList();
        // From the waypoint, the fewest levels left to walk (the destination's own waypoint: none).
        int Left(AreaId from) => mine.Where(w => w != from).Select(w => w == area ? 0 : act.FindRoute(w, area)?.Count ?? int.MaxValue).DefaultIfEmpty(int.MaxValue).Min();
        var best = mine.Where(w => w != player.Area && act[w].Waypoints.Count > 0)
            .Select(w => (Level: w, To: act.FindRoute(player.Area, w)?.Count ?? int.MaxValue, Left: Left(w)))
            .Where(w => w.To != int.MaxValue && w.Left != int.MaxValue)
            .Select(w => (w.Level, Levels: w.To + w.Left))
            .OrderBy(w => w.Levels)
            .FirstOrDefault();
        if (best.Level == default || best.Levels > walking - 2 || WaypointTowards(area) is not null)
            return null;
        return best.Level;
    }

    /// <summary>How many levels are walked to <paramref name="area"/> from town, or from the waypoint of theirs nearest it (its own: none); null: no way in this act.</summary>
    /// <param name="area">Where the character is going.</param>
    public int? LevelsOnFoot(AreaId area)
    {
        var player = Player();
        var act = _act.Act;
        if (act.Find(area) is null)
            return null;
        var mine = player.AvailableWaypoints.Concat(_registry.Known(player)).Distinct().Where(w => act.Find(w) is not null && !_memory.FailedWaypoints.Contains(w));
        return act.Levels.Select(l => l.Id).Where(l => l.IsTown()).Concat(mine).Min(from => from == area ? 0 : act.FindRoute(from, area)?.Count);
    }

    /// <summary>
    /// Takes a waypoint towards <paramref name="area"/> when the player's level has one, the player has the waypoint
    /// that leaves the fewest levels to walk, and it saves at least two of them. True when it took one.
    /// </summary>
    public async Task<bool> TakeWaypointTowardsAsync(AreaId area, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => TakeWaypointTowardsCoreAsync(area, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<bool> TakeWaypointTowardsCoreAsync(AreaId area, CancellationToken cancellationToken)
    {
        if (WaypointTowards(area) is not { } best)
            return false;
        Log($"Taking the waypoint to {best.Area} ({best.Left} levels from {area}, {(best.Walking == int.MaxValue ? "which no walk from here leads to" : $"instead of {best.Walking} on foot")}).");
        return await UseWaypointAsync(best.Area, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Where a waypoint taken is a task of the panel's tree ("taking the waypoint to the Catacombs"); null: none.</summary>
    public IActivityReporter? Reporter { get; init; }

    /// <summary>The game's names of the areas, for the panel; null: the area's kind is shown.</summary>
    public Localization? Names { get; init; }

    // What a player calls an area, from the game's strings.
    private string Name(AreaId area) => Names?.NameOf(area) ?? area.ToString();

    /// <summary>
    /// Uses the level's waypoint to go to <paramref name="destination"/>, which the player must have: the task "taking the
    /// waypoint to …" of the panel's tree, a mark before the walk to it, its opening, the choice and the wait to arrive.
    /// True when the character got there.
    /// </summary>
    /// <param name="destination">Where to (the character must have its waypoint).</param>
    /// <param name="cancellationToken">The host's token.</param>
    public async Task<bool> UseWaypointAsync(AreaId destination, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        (await Steps.RunForAsync(ct => UseWaypointCoreAsync(destination, ct), cancellationToken: cancellationToken).ConfigureAwait(false)).Value!;

    private async Task<bool> UseWaypointCoreAsync(AreaId destination, CancellationToken cancellationToken)
    {
        using (Steps.Task($"taking the waypoint to {Name(destination)}"))
            return await UseWaypointCore(destination, cancellationToken).ConfigureAwait(false);
    }

    private async Task<bool> UseWaypointCore(AreaId destination, CancellationToken cancellationToken)
    {
        if (!WaypointPanel.HasWaypoint(destination))
            return false;

        var listed = Player().AvailableWaypoints.Contains(destination);
        var waypoint = _reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        if (waypoint is null)
        {
            if (PresetWaypoint() is { } spot)
            {
                using (Steps.Task("walking to the waypoint"))
                    await _bus.InvokeAsync(new Navigation.WalkTo(_grid.GridHere(), spot, ArriveWithin: 6, Fight: true), cancellationToken).ConfigureAwait(false);
            }

            waypoint = _reader.ReadObjects().FirstOrDefault(o => o.IsWaypoint)?.Class;
        }

        if (waypoint is not null && Ready is { } ready && Player().Area.IsTown() && !destination.IsTown())
            await ready(cancellationToken).ConfigureAwait(false);

        var open = false;
        if (waypoint is { } wp)
        {
            using (Steps.Task("opening the waypoint"))
                open = await _bus.InvokeAsync<bool>(new Interaction.UseObject(wp, Until: () => _reader.ReadMenus().Waypoint), cancellationToken).ConfigureAwait(false);
        }

        if (!open)
        {
            _proof.Failure("Could not open the waypoint.");
            return false;
        }

        // (The game reads a character's waypoints anew only as the panel opens; until then the ones of the character played before stand there.
        // Velmora, straight after Sereth, chose the Black Marsh they had never been to and waited 10 s for it, run4155 08:48:24, 26 December 2026.)
        if (listed && Player() is var now && !now.AvailableWaypoints.Contains(destination) && !_registry.Known(now).Contains(destination))
        {
            Log($"The {destination} waypoint is not theirs: it was the character's played before.");
            await CloseAsync(cancellationToken).ConfigureAwait(false);
            return false;
        }

        // (The open panel's own list tells whether it is theirs. The game refused two that were, with "I can't" and "Impossible" said: 10 s waited
        // at each, both forgotten, and seven levels walked instead; run4324 07:23:28 and 07:24:40, 28 December 2026.)
        var theirs = Player().AvailableWaypoints.Contains(destination);
        for (var attempt = 0; ; attempt++)
        {
            await Steps.MarkAsync($"choosing {Name(destination)} on the waypoint", cancellationToken).ConfigureAwait(false);
            await _menu.ChooseAsync(destination, cancellationToken).ConfigureAwait(false);
            await Steps.MarkAsync($"on the way to {Name(destination)}", cancellationToken).ConfigureAwait(false);
            if (await _transitions.WaitForAreaAsync(destination, theirs ? RefusedAfter : 10, cancellationToken).ConfigureAwait(false))
            {
                Remember(destination);
                return true;
            }

            Log($"The waypoint did not take the player to {destination}{(theirs ? $", though it is theirs: {RefusedToLeave.Of(_reader, Player())}" : "")}.");
            await CloseAsync(cancellationToken).ConfigureAwait(false);
            if (!theirs || attempt > 0 || waypoint is not { } again)
                break;
            using (Steps.Task("opening the waypoint"))
                open = await _bus.InvokeAsync<bool>(new Interaction.UseObject(again, Until: () => _reader.ReadMenus().Waypoint), cancellationToken).ConfigureAwait(false);
            if (!open)
                break;
        }

        _memory.FailedWaypoints.Add(destination); // not tried again in this game
        if (!theirs && _registry.Forget(destination))
            Log($"Forgetting the {destination} waypoint.");
        return false;
    }

    // The seconds a waypoint that is theirs is given to bring up the loading screen (which then keeps the wait going): it comes within half a
    // second of the click, and nothing tells of a refusal.
    private const int RefusedAfter = 3;

    private async Task CloseAsync(CancellationToken cancellationToken)
    {
        await Steps.MarkAsync("closing the waypoint", cancellationToken).ConfigureAwait(false);
        await _dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
        await _menu.CloseIfOpenAsync(cancellationToken).ConfigureAwait(false);
    }

    // The character has the waypoint: known from here on, whatever it did before.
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
