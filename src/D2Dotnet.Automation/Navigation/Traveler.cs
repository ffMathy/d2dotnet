using D2Dotnet.Data;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Diagnostics;
using System.Runtime.CompilerServices;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;

namespace D2Dotnet.Automation.Navigation;

// Stage 32 of docs/architecture.md: the SampleBot's Bot.TravelTo and Travel (Bot.Travel.cs; Bot.cs:343-485 before the
// split), moved verbatim with their comments. The loop (40 hops at most, where she stands and where she came into the
// level read at each) is the Traveler's; each branch of its body is an ITravelLeg, tried in the same precedence: the
// other act (CrossAct), the Arcane Sanctuary's portal, the waypoint of a level passed (ActivatePassingWaypoint, which
// never ends the hop), a town portal home, the portal back, a waypoint on the way, the route over warps and seams, then
// the fallbacks when no route leads there (the red portal, a portal home, the waypoint home, one new game), and "No route"
// when none of them did. The travel flag (Bot._travelling: on the way, monsters too low to give good experience are run
// past) is the Traveler's: TravelTo and AsTraveller set it for their length. Departures: a leg acts as it decides and says
// whether it took her on (TryTravel, synchronous: stage 28's reason), not a TryPlan returning a step, because a leg may
// try and fail (a portal home that did not open) and fall through to the next as the code did; the plan's "special
// entrances" are only the Arcane Sanctuary's portal, the one the travel had (Tristram's red portal is the fallback's way
// back, the Canyon of the Magi is reached by waypoint or a portal home).
// Stage 61: the journey is asynchronous (TravelToAsync, each leg's TryTravelAsync awaited in turn, a token passed down);
// the travel flag and its scope stay synchronous; nothing else changed.
// Stage 69 (step 12): the ILegacyNavigation seam is retired: the act's map (its town, the way home) is the IActMap (the
// ActMapCache), and so are its legs'.

/// <summary>One hop of a journey: where to, where she stands, and where she came into the level.</summary>
public sealed class TravelState
{
    private readonly Traveler _traveler;

    // The journey's runner: a leg run on its own runs on it, so the panel hears its steps as when it is nested in the journey.
    internal RoutineRunner Runner => _traveler.Runner;

    /// <summary>A hop of <paramref name="traveler"/>'s journey to <paramref name="area"/>.</summary>
    /// <param name="traveler">The journey (its town, and the journey to another level first).</param>
    /// <param name="area">Where the journey goes.</param>
    /// <param name="fight">Whether to fight on the way.</param>
    /// <param name="here">The level she stands in.</param>
    /// <param name="entry">Where she came into the level (the way back is there).</param>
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

    /// <summary>The level she stands in at the hop's start.</summary>
    public AreaId Here { get; }

    /// <summary>Where she came into the level (the way back is there).</summary>
    public Point Entry { get; }

    /// <summary>The hop, from 1.</summary>
    public int Hop { get; }

    /// <summary>What a player calls <paramref name="area"/> (the game's name for it), for the panel.</summary>
    /// <param name="area">The area.</param>
    public string NameOf(AreaId area) => _traveler.NameOf(area);

    /// <summary>The town of the act she is in now.</summary>
    public AreaId Town => _traveler.Town;

    /// <summary>Goes to <paramref name="area"/> first (a journey inside this one, fighting as this one does).</summary>
    public Task TravelFirstToAsync(AreaId area, CancellationToken cancellationToken = default) =>
        _traveler.TravelAsync(area, Fight, cancellationToken);

    /// <summary>
    /// <see cref="TravelFirstToAsync"/> as a routine: the journey to <paramref name="area"/>, a task under this one in the
    /// panel's tree ("going to the Rogue Encampment"), its hops' marks coming through.
    /// </summary>
    /// <param name="area">Where to go first.</param>
    public Routine TravelFirstTo(AreaId area) => _traveler.Travel(area, Fight);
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

/// <summary>
/// A leg of a journey as a routine (<see cref="Routine"/>): a mark before each of its steps, so the journey can be ended
/// between two and the panel's tree shows what the leg is doing under "going to …".
/// </summary>
/// <remarks>
/// <see cref="ITravelLeg"/> shipped, so a leg made of steps implements this beside it; <see cref="ITravelLeg.TryTravelAsync"/>
/// then runs <see cref="Take"/> to its end (<see cref="TravelLegSteps.RunAsync"/>). The <see cref="Traveler"/> takes a leg's
/// routine when it has one, so its marks are the journey's.
/// </remarks>
/// <example><code source="../../../docs/samples/Roles/MovementRoles.cs" region="ITravelLegSteps"/></example>
public interface ITravelLegSteps : ITravelLeg
{
    /// <summary>The leg as a routine: <paramref name="took"/> is set when it took her on (the hop is done).</summary>
    /// <param name="state">The hop.</param>
    /// <param name="took">Set to true when the leg took her on; left false to try the next leg.</param>
    Routine Take(TravelState state, StrongBox<bool> took);
}

/// <summary>Runs a leg's routine for its <see cref="ITravelLeg.TryTravelAsync"/>.</summary>
public static class TravelLegSteps
{
    /// <summary>Runs <paramref name="leg"/>'s routine to its end: true when it took her on.</summary>
    /// <param name="leg">The leg.</param>
    /// <param name="state">The hop.</param>
    /// <param name="cancellationToken">The host's token.</param>
    public static async Task<bool> RunAsync(ITravelLegSteps leg, TravelState state, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(leg);
        ArgumentNullException.ThrowIfNull(state);
        var took = new StrongBox<bool>();
        await state.Runner.RunAsync(leg.Take(state, took), cancellationToken: cancellationToken).ConfigureAwait(false);
        return took.Value;
    }
}

/// <summary>Goes from level to level, act to act, by the first leg of a hop that takes her on.</summary>
public sealed class Traveler : ITravelerSteps
{
    private RoutineRunner? _runner;

    /// <summary>
    /// Runs this one's routines when they are not nested in another's: the one runner from dependency injection, which
    /// tells the panel what she does from the routines' marks (docs/architecture/supervisor.md 7.4). Left unset, one of
    /// its own with the reporter.
    /// </summary>
    public RoutineRunner Runner { get => _runner ??= new RoutineRunner(Reporter); init => _runner = value; }

    /// <summary>The hops a journey may take before it is given up.</summary>
    public const int MaxHops = 40;

    private readonly HeartbeatPlayer _player;
    private readonly IActMap _act;
    private readonly IReadOnlyList<ITravelLeg> _legs;
    private readonly Lazy<IWalker>? _walker;
    private readonly IPlayerGrid? _grid;

    /// <summary>A traveller trying <paramref name="legs"/> by their order at each hop.</summary>
    /// <param name="player">Her, read afresh at a safe point (stage 69, step 8: was the ILegacyMovement seam's).</param>
    /// <param name="act">The act's map (its town).</param>
    /// <param name="legs">The kinds of leg.</param>
    /// <param name="walker">The walk <see cref="GoToAsync"/> takes (late: the walk asks the travel's flag); none when it is not asked.</param>
    /// <param name="grid">The level's grid round her, for <see cref="GoToAsync"/>.</param>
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

    // What a player calls an area ("the Catacombs Level 2"), from the game's strings.
    internal string NameOf(AreaId area) => Name(area);

    private string Name(AreaId area) => Names?.NameOf(area) ?? area.ToString();

    // On the way somewhere (not clearing a level): monsters too low to give good experience are run past.
    /// <summary>True while she travels (only monsters worth their experience are fought on the way).</summary>
    public bool Travelling { get; private set; }

    /// <summary>The act's town.</summary>
    public AreaId Town => _act.Act.Levels.First(l => l.Id.IsTown()).Id;

    /// <summary>True when the act's map has a way on foot from <paramref name="from"/> to the town.</summary>
    // (Stage 69, step 7: ILegacyRetreat.HasRouteToTown's body, ActMapCache.HasRouteToTown(from, Town), over the act the
    // traveller reads: the IActMap's.)
    public bool HasRouteToTown(AreaId from) => _act.Act.FindRoute(from, Town) is not null;

    /// <summary>Marks her a traveller until the scope is disposed (then as she was before).</summary>
    public IDisposable AsTraveller()
    {
        var outer = Travelling;
        Travelling = true;
        return new Restore(this, outer);
    }

    /// <summary>
    /// Goes to the spot as a traveller (by teleport where she can, past the packs; fighting only what hems her in), for
    /// a boss whose place the level gives.
    /// </summary>
    /// <exception cref="InvalidOperationException">The traveller was made without a walk or a grid.</exception>
    // (Stage 69, step 15: the SampleBot's Bot.GoToAsync, moved verbatim: the walk with the fight on the way, in the grid of
    // her level (the bot's GridHere, the IPlayerGrid's), under the travel flag.)
    public Task GoToAsync(Point target, int arriveWithin, Func<bool>? until = null, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(GoTo(target, arriveWithin, "", until), cancellationToken: cancellationToken);

    /// <inheritdoc/>
    public Routine GoTo(Point target, int arriveWithin, string what, Func<bool>? until = null)
    {
        var walker = _walker?.Value ?? throw new InvalidOperationException("GoTo needs the traveller's walk.");
        var grid = _grid ?? throw new InvalidOperationException("GoTo needs the traveller's grid.");
        return cancellationToken => GoToCore(walker, grid, target, arriveWithin, what, until, cancellationToken);
    }

    private async IAsyncEnumerable<RoutineMark> GoToCore(IWalker walker, IPlayerGrid grid, Point target, int arriveWithin, string what, Func<bool>? until,
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        // (Stage 32: the travel flag is the Traveler's.)
        using (AsTraveller())
        {
            await foreach (var mark in Walks.To(walker, grid.GridHere(), target, arriveWithin, fight: true, until, what is { Length: > 0 } ? what : null)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    /// <summary>Goes to <paramref name="area"/> through the act's exits, fighting what comes near on the way when asked.</summary>
    public async Task TravelToAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default)
    {
        using (AsTraveller())
            await TravelAsync(area, fight, cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    public Routine TravelTo(AreaId area, bool fight = true) => cancellationToken => TravelToCore(area, fight, cancellationToken);

    private async IAsyncEnumerable<RoutineMark> TravelToCore(AreaId area, bool fight, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using (AsTraveller())
        {
            await foreach (var mark in Travel(area, fight)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                yield return mark;
        }
    }

    // The journey itself (the flag already set): a leg's journey to another level first comes back here, as a task under
    // the outer one.
    internal Task TravelAsync(AreaId area, bool fight = true, CancellationToken cancellationToken = default) =>
        Runner.RunAsync(Travel(area, fight), cancellationToken: cancellationToken);

    /// <summary>
    /// The journey to <paramref name="area"/> as a routine, the task "going to …" of the panel's tree: a mark at each hop,
    /// the legs' own steps under it. (Without the travel flag: <see cref="TravelToAsync"/> sets it.)
    /// </summary>
    /// <param name="area">Where to.</param>
    /// <param name="fight">Whether what comes near on the way is fought.</param>
    public Routine Travel(AreaId area, bool fight = true) =>
        Routines.Under($"going to {Name(area)}", cancellationToken => TravelCore(area, fight, cancellationToken));

    private async IAsyncEnumerable<RoutineMark> TravelCore(AreaId area, bool fight, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        var hops = 0;
        while (_player.Player().Area != area)
        {
            if (++hops > MaxHops)
                throw new AutomationStoppedException($"Travelling to {area} takes too many steps.");
            // (A hop is a safe point: the journey can be ended between two.)
            yield return new RoutineMark("");
            var here = _player.Player().Area;
            var entry = _player.Player().Position; // where the player came into the level (the way back is there)
            var state = new TravelState(this, area, fight, here, entry, hops);
            // (Stage 61: each leg awaited in turn, the first that takes her on ending the hop, as Any did.)
            var took = false;
            foreach (var leg in _legs)
            {
                // (A leg made of steps: its marks are the journey's, so it can be ended between two.)
                if (leg is ITravelLegSteps steps)
                {
                    var taken = new StrongBox<bool>();
                    await foreach (var mark in steps.Take(state, taken)(cancellationToken).WithCancellation(cancellationToken).ConfigureAwait(false))
                        yield return mark;
                    took = taken.Value;
                }
                else
                    took = await leg.TryTravelAsync(state, cancellationToken).ConfigureAwait(false);
                if (took)
                    break;
            }

            if (!took)
                throw new AutomationStoppedException($"No route from {here} to {area}.");
        }
    }

    private sealed class Restore(Traveler traveler, bool outer) : IDisposable
    {
        public void Dispose() => traveler.Travelling = outer;
    }
}
