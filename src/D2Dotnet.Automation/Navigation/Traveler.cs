using D2Dotnet.Data;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

// Stage 32 of the architecture's migration: the SampleBot's Bot.TravelTo and Travel (Bot.Travel.cs; Bot.cs:343-485 before the
// split), moved verbatim with their comments. The loop (40 hops at most, where the character stands and where the character came into the
// level read at each) is the Traveler's; each branch of its body is an ITravelLeg, tried in the same precedence: the
// other act (CrossAct), the Arcane Sanctuary's portal, the waypoint of a level passed (ActivatePassingWaypoint, which
// never ends the hop), a town portal home, the portal back, a waypoint on the way, the route over warps and seams, then
// the fallbacks when no route leads there (the red portal, a portal home, the waypoint home, one new game), and "No route"
// when none of them did. The travel flag (Bot._travelling: on the way, monsters too low to give good experience are run
// past) is the Traveler's: TravelTo and AsTraveller set it for their length. Departures: a leg acts as it decides and says
// whether it took them on (TryTravel, synchronous: stage 28's reason), not a TryPlan returning a step, because a leg may
// try and fail (a portal home that did not open) and fall through to the next as the code did; the plan's "special
// entrances" are only the Arcane Sanctuary's portal, the one the travel had (Tristram's red portal is the fallback's way
// back, the Canyon of the Magi is reached by waypoint or a portal home).
// Stage 61: the journey is asynchronous (TravelToAsync, each leg's TryTravelAsync awaited in turn, a token passed down);
// the travel flag and its scope stay synchronous; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map (its town, the way home) is the IActMap (the
// ActMapCache), and so are its legs'.

/// <summary>One hop of a journey: where to, where the character stands, and where the character came into the level.</summary>
public sealed class TravelState
{
    private readonly Traveler _traveler;

    // The journey's step scope: a leg's checkpoints and tasks are told in it, as the journey's.
    internal StepScope Steps => _traveler.Steps;

    /// <summary>A hop of <paramref name="traveler"/>'s journey to <paramref name="area"/>.</summary>
    /// <param name="traveler">The journey (its town, and the journey to another level first).</param>
    /// <param name="area">Where the journey goes.</param>
    /// <param name="fight">Whether to fight on the way.</param>
    /// <param name="here">The level the character stands in.</param>
    /// <param name="entry">Where the character came into the level (the way back is there).</param>
    /// <param name="hop">The hop, from 1.</param>
    public TravelState(Traveler traveler, AreaId area, bool fight, AreaId here, Point entry, int hop)
    {
        ArgumentNullException.ThrowIfNull(traveler);
        (_traveler, Area, Fight, Here, Entry, Hop) = (traveler, area, fight, here, entry, hop);
    }

    /// <summary>Where the journey goes.</summary>
    public AreaId Area { get; }

    /// <summary>Whether to fight on the way.</summary>
    public bool Fight { get; }

    /// <summary>The level the character stands in at the hop's start.</summary>
    public AreaId Here { get; }

    /// <summary>Where the character came into the level (the way back is there).</summary>
    public Point Entry { get; }

    /// <summary>The hop, from 1.</summary>
    public int Hop { get; }

    /// <summary>What a player calls <paramref name="area"/> (the game's name for it), for the panel.</summary>
    /// <param name="area">The area.</param>
    public string NameOf(AreaId area) => _traveler.NameOf(area);

    /// <summary>The town of the act the character is in now.</summary>
    public AreaId Town => _traveler.Town;

    /// <summary>Goes to <paramref name="area"/> first (a journey inside this one, fighting as this one does).</summary>
    public Task TravelFirstToAsync(AreaId area, CancellationToken cancellationToken = default) =>
        _traveler.TravelAsync(area, Fight, cancellationToken);

}

/// <summary>
/// One kind of leg between areas, tried in Travel's precedence (Bot.cs:343-485): CrossAct, ArcaneSanctuary,
/// ActivatePassingWaypoint, TownPortalHome, PortalBack, WaypointShortcut, Route (warps and seams), then the fallbacks
/// (red portal, portal home, waypoint home, new game once).
/// </summary>
/// <remarks>
/// The <see cref="Traveler"/>'s defaults are the legs above, a fixed list: to add one, register a
/// <see cref="Traveler"/> with it.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="ITravelLeg"/></example>
public interface ITravelLeg
{
    /// <summary>When it is tried in a hop: lower first.</summary>
    int Order { get; }

    /// <summary>Takes this leg when it applies: true when the hop is done (the next one starts), false to try the next leg.</summary>
    Task<bool> TryTravelAsync(TravelState state, CancellationToken cancellationToken = default);
}

/// <summary>Goes from level to level, act to act, by the first leg of a hop that takes them on.</summary>
public sealed class Traveler : ITraveler
{
    private StepScope? _steps;

    /// <summary>
    /// The step scope its checkpoints and tasks are told in: the one from dependency injection, which tells the panel
    /// what the character does (.claude/rules/flow-and-interrupts.md). Left unset, one of its own.
    /// </summary>
    public StepScope Steps { get => _steps ??= new StepScope(Reporter); init => _steps = value; }

    /// <summary>The hops a journey may take before it is given up.</summary>
    public const int MaxHops = 40;

    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly IReadOnlyList<ITravelLeg> _legs;
    private readonly Lazy<IWalker>? _walker;
    private readonly IPlayerGrid? _grid;

    /// <summary>A traveller trying <paramref name="legs"/> by their order at each hop.</summary>
    /// <param name="player">Them, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
    /// <param name="act">The act's map (its town).</param>
    /// <param name="legs">The kinds of leg.</param>
    /// <param name="walker">The walk <see cref="GoToNamedAsync(Point, int, string, Func{bool}?, CancellationToken)"/> takes (late: the walk asks the travel's flag); none when it is not asked.</param>
    /// <param name="grid">The level's grid round them, for <see cref="GoToNamedAsync(Point, int, string, Func{bool}?, CancellationToken)"/>.</param>
    public Traveler(HeartbeatPlayer player, IActMap act, IEnumerable<ITravelLeg> legs, Lazy<IWalker>? walker = null, IPlayerGrid? grid = null)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(act);
        ArgumentNullException.ThrowIfNull(legs);
        (_player, _act, _walker, _grid) = (player, act, walker, grid);
        // (A stable sort: legs of the same order are tried as registered.)
        _legs = [.. legs.OrderBy(l => l.Order)];
    }

    /// <summary>The legs in the order they are tried.</summary>
    public IReadOnlyList<ITravelLeg> Legs => _legs;

    /// <summary>Where a journey is a task of the panel's tree ("going to the Catacombs"); null: no task shown.</summary>
    public IActivityReporter? Reporter { get; init; }

    /// <summary>The game's names of the areas, for the panel; null: the area's kind is shown.</summary>
    public Localization? Names { get; init; }

    /// <summary>Activates a waypoint near where the character comes into the level they were going to; null: only one of a level passed is.</summary>
    public IWaypointActivation? Waypoints { get; init; }

    // Near enough to go to at once: some eight seconds there. One farther off is left for the way out.
    private const int NearTheWayIn = 100;

    // What a player calls an area ("the Catacombs Level 2"), from the game's strings.
    internal string NameOf(AreaId area) => Name(area);

    private string Name(AreaId area) => Names?.NameOf(area) ?? area.ToString();

    // On the way somewhere (not clearing a level): monsters too low to give good experience are run past.
    /// <summary>True while the character travels (only monsters worth their experience are fought on the way).</summary>
    public bool Travelling { get; private set; }

    /// <summary>The act's town.</summary>
    public AreaId Town => _act.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <summary>True when the act's map has a way on foot from <paramref name="from"/> to the town.</summary>
    // (Stage 69, step 7: ILegacyRetreat.HasRouteToTown's body, ActMapCache.HasRouteToTown(from, Town), over the act the
    // traveller reads: the IActMap's.)
    public bool HasRouteToTown(AreaId from) => _act.Act.FindRoute(from, Town) is not null;

    /// <summary>Marks them a traveller until the scope is disposed (then as the character was before).</summary>
    public IDisposable AsTraveller()
    {
        var outer = Travelling;
        Travelling = true;
        return new Restore(this, outer);
    }

    /// <summary>
    /// Goes to the spot as a traveller (by teleport where the character can, past the packs; fighting only what hems them in), for
    /// a boss whose place the level gives.
    /// </summary>
    /// <exception cref="InvalidOperationException">The traveller was made without a walk or a grid.</exception>
    // (Stage 69, step 15: the SampleBot's Bot.GoToAsync, moved verbatim: the walk with the fight on the way, in the grid of
    // their level (the bot's GridHere, the IPlayerGrid's), under the travel flag.)
    public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        GoToNamedAsync(target, arriveWithin, "", until, cancellationToken);

    /// <summary><see cref="GoToAsync(Point, int, Func{bool}?, CancellationToken)"/>, the spot named by <paramref name="what"/> on the panel.</summary>
    /// <param name="target">Where to.</param>
    /// <param name="arriveWithin">How near counts as there.</param>
    /// <param name="what">What is there, by name; empty: what stands at the spot.</param>
    /// <param name="until">Ends the walk early when it holds.</param>
    /// <param name="cancellationToken">The host's token.</param>
    /// <exception cref="InvalidOperationException">The traveller was made without a walk or a grid.</exception>
    public async Task GoToNamedAsync(Point target, int arriveWithin, string what, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => GoToNamedCoreAsync(target, arriveWithin, what, until, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task GoToNamedCoreAsync(Point target, int arriveWithin, string what, Func<bool>? until, CancellationToken cancellationToken)
    {
        var walker = _walker?.Value ?? throw new InvalidOperationException("GoTo needs the traveller's walk.");
        var grid = _grid ?? throw new InvalidOperationException("GoTo needs the traveller's grid.");
        // (Stage 32: the travel flag is the Traveler's.)
        using (AsTraveller())
        {
            await walker.WalkToAsync(grid.GridHere(), target, arriveWithin, fight: true, until, what is { Length: > 0 } ? what : null, cancellationToken).ConfigureAwait(false);
        }
    }

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    public async Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) =>
        // (A run of its own: the step shown before it comes back after it.)
        await Steps.RunAsync(ct => TravelToCoreAsync(area, fight, ct), cancellationToken: cancellationToken).ConfigureAwait(false);

    private async Task TravelToCoreAsync(AreaId area, bool fight, CancellationToken cancellationToken)
    {
        using (AsTraveller())
            await TravelAsync(area, fight, cancellationToken).ConfigureAwait(false);
    }

    // The journey itself (the flag already set), the task "going to …" of the panel's tree: a mark at each hop, the legs'
    // own steps under it. A leg's journey to another level first comes back here, as a task under the outer one.
    internal async Task TravelAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default)
    {
        using (Steps.Task($"going to {Name(area)}"))
            await TravelCore(area, fight, cancellationToken).ConfigureAwait(false);
    }

    private async Task TravelCore(AreaId area, bool fight, CancellationToken cancellationToken)
    {
        var hops = 0;
        while (_player.Player().Area != area)
        {
            if (++hops > MaxHops)
                throw new AutomationStoppedException($"Travelling to {area} takes too many steps.");
            // (A hop is a safe point: the journey can be ended between two.)
            await Steps.MarkAsync("", cancellationToken).ConfigureAwait(false);
            var here = _player.Player().Area;
            var entry = _player.Player().Position; // where the player came into the level (the way back is there)
            var state = new TravelState(this, area, fight, here, entry, hops);
            // (Stage 61: each leg awaited in turn, the first that takes them on ending the hop, as Any did.)
            var took = false;
            foreach (var leg in _legs)
            {
                // (Its marks are the journey's, so it can be ended between two.)
                took = await leg.TryTravelAsync(state, cancellationToken).ConfigureAwait(false);
                // (Or it left them over a border without meaning to: the legs after it would go on from a level the character is not in. A
                // chest on Upper Kurast's edge had its gold picked up a step back in the Kurast Bazaar, on the way to the waypoint, and the
                // way on was sought from Upper Kurast: "Walked to ... but the game does not say", a portal home, 15 s; run3993 10:49:36,
                // 24 December 2026.)
                if (took |= _player.Player().Area is var now && now != here && now != AreaId.None)
                    break;
            }

            if (!took)
                throw new AutomationStoppedException($"No route from {here} to {area}.");
        }

        // The waypoint of the level come to, near the way in: activated now, not on the way out from its far end.
        // (The Frigid Highlands' stands by its way in. It was passed at 04:42 and gone back to from the third cage through the whole level, four minutes, only to
        // be activated before the portal home: run4403 04:51:20-04:55:17, 29 December 2026.)
        if (hops > 0 && fight && Waypoints is { } waypoints && _player.Player() is var arrived && arrived.Area == area && !area.IsTown()
            && _act.Act.Find(area) is { Waypoints: [var waypoint, ..] } level && arrived.Position.DistanceTo(level.ToWorld(waypoint.Position)) <= NearTheWayIn)
            await waypoints.ActivateWaypointHereAsync(cancellationToken).ConfigureAwait(false);
    }

    private sealed class Restore(Traveler traveler, bool outer) : IDisposable
    {
        public void Dispose() => traveler.Travelling = outer;
    }
}
