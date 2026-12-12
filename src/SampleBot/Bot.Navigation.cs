using D2Dotnet;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using Microsoft.Extensions.DependencyInjection;

// Stage 31 of docs/architecture.md: the doors, the way out of a stall, the warps, the seams between levels, the
// exploring of a level and the waits between areas are the library's (Navigation.DoorService, the StuckChain's handlers,
// WarpTraveler and its IWarpObstacleHandlers, SeamCrosser, LevelExplorer and AreaTransitionWaiter), moved verbatim. The
// bot's members forward to them (deleted at stage 69); what they still borrow from the bot is the seam
// ILegacyNavigation, implemented below.
// Stage 32: the travel is the library's Traveler, each branch of Travel's loop an ITravelLeg built below in the same
// precedence; the waypoints the WaypointTraveler, what the character has of them the World's WaypointRegistry over
// BotStores.Waypoints, the waypoints, warps and seams that failed her the NavigationMemory.
// Stage 69 (step 12): the ILegacyNavigation seam, which Bot implemented here, is retired. The roles take what it forwarded
// to: the act's map is the ActMapCache (as IActMap), the retreat the WalkState's, the object click the ObjectInteractor
// (as IObjectUse, through Lazy), the click on a unit the IUnitClicks, the potion and fight before a warp the AroundClearer
// (Bot.Travel.cs's ClearAroundAsync, moved), the dialog closed the NpcInteractor (as INpcDialogOpener, through Lazy), the
// failure the ProofTrail, the mercenary's kind the MercenaryService (as IMercenaryKindCheck, through Lazy) and the repairs
// trip the TownTripCheck (through Lazy). The NavigationMemory, the AreaTransitionWaiter and the WaypointRegistry are
// AddD2Automation's (resolved here); the travel with its eleven legs, the warps with their four obstacles, the seams, the
// waypoints taken, the doors and the explorer stay hand-built here, in the same order: they take the walker, still
// hand-built.
internal sealed partial class Bot
{
    private DoorService? _doors;
    private WarpTraveler? _warps;
    private SeamCrosser? _seams;
    private LevelExplorer? _explorer;
    private WaypointTraveler? _waypointTravel;
    private Traveler? _traveler;

    /// <summary>The ways that failed her (seams, warps, waypoints), not taken again (stage 69: the library's).</summary>
    public NavigationMemory NavigationMemory => field ??= _services.GetRequiredService<NavigationMemory>();

    /// <summary>The waypoints the character has (memory's list and the bot's record, per difficulty; stage 69: the library's).</summary>
    public WaypointRegistry Waypoints => field ??= _services.GetRequiredService<WaypointRegistry>();

    // The object click as the doors, warps, waypoints and portals take it: late, as it walks (stage 69, step 12).
    private Lazy<IObjectUse> ObjectUse => new(() => Objects);

    /// <summary>The waypoints: activated on the way, taken towards where she goes.</summary>
    public WaypointTraveler WaypointTravel => _waypointTravel ??= new WaypointTraveler(PlayerRead, PlayerGrid, PanelCloser, ActMap, WalkState, ObjectUse,
        new Lazy<D2Dotnet.Automation.Steps.Panels.INpcDialogOpener>(() => Npcs), Heart.Trail, Walker, reader, Clock, WaypointUi,
        Transitions, Waypoints, NavigationMemory, new BotLogger<WaypointTraveler>());

    /// <summary>The journeys from level to level and act to act, by the first leg of a hop that takes her on.</summary>
    public Traveler Traveler => _traveler ??= new Traveler(PlayerRead, ActMap, [
        new CrossActLeg(data, ActMap, WaypointTravel, Transitions, new BotLogger<CrossActLeg>()),
        new ArcaneSanctuaryLeg(PlayerRead, PlayerGrid, ActMap, ObjectUse, Walker, Transitions),
        new ActivatePassingWaypointLeg(WaypointTravel),
        new TownPortalHomeLeg(ActMap, WalkState, TownPortal, new BotLogger<TownPortalHomeLeg>()),
        new PortalBackLeg(TownPortal),
        new WaypointShortcutLeg(WaypointTravel),
        new RouteLeg(ActMap, Seams, Warps, NavigationMemory, TownPortal, new BotLogger<RouteLeg>()),
        new RedPortalLeg(PlayerRead, ObjectUse, reader, Transitions, new BotLogger<RedPortalLeg>()),
        new NoRoutePortalHomeLeg(TownPortal, new BotLogger<NoRoutePortalHomeLeg>()),
        new WaypointHomeLeg(WaypointTravel),
        new NewGameLeg(_newGameBudget, Session, new BotLogger<NewGameLeg>()),
    ], new Lazy<IWalker>(() => Walker), PlayerGrid); // (Stage 69, step 15: the walk and the grid of GoToAsync, which was Bot.Walk's.)

    /// <summary>The waits between areas: out of one, into another, through the loading screen (stage 69: the library's).</summary>
    public AreaTransitionWaiter Transitions => field ??= _services.GetRequiredService<AreaTransitionWaiter>();

    /// <summary>The closed doors on her way.</summary>
    public DoorService Doors => _doors ??= new DoorService(PlayerRead, PlayerGrid, ObjectUse, reader, Clock, new BotLogger<DoorService>());

    /// <summary>The ways out of a stall of a walk, in their order.</summary>
    private StuckChain StuckHandlers() => new([
        new DoorStuckHandler(Doors, PlayerRead, reader, new BotLogger<DoorStuckHandler>()),
        new HiddenWallStuckHandler(PlayerRead, Screenshots, Mobilities, new BotLogger<HiddenWallStuckHandler>()),
        new MercenaryInWayStuckHandler(PlayerRead, reader, Walking, Clock, new BotLogger<MercenaryInWayStuckHandler>()),
        new SidestepStuckHandler(PlayerRead, Walking, logger: new BotLogger<SidestepStuckHandler>()),
        new GiveUpStuckHandler(PlayerRead, Screenshots),
    ]);

    /// <summary>Before each attempt at a warp: a potion when needed, and the monsters close by fought (stage 69, step 12: was ClearAroundAsync).</summary>
    public AroundClearer AroundClearer => field ??= new AroundClearer(WalkState, PlayerRead, new Lazy<D2Dotnet.Automation.Survival.IFieldUpkeep>(() => Upkeep),
        MonsterQueries, new Lazy<D2Dotnet.Automation.Combat.INearbyFight>(() => Clearer));

    /// <summary>The level warps (stairs, ladders, cave mouths), past what is in the way of them.</summary>
    public WarpTraveler Warps => _warps ??= new WarpTraveler(PlayerRead, PlayerGrid, AroundClearer, Clicks, Heart.Trail, Walker, reader, data, Transitions, BotDiagnostics.Reporter, [
        new LeverWarpObstacle(ObjectUse, reader, Clock, new BotLogger<LeverWarpObstacle>()),
        new CoverWarpObstacle(PlayerRead, ObjectUse, Clicks, reader, data, Transitions, Clock, new BotLogger<CoverWarpObstacle>()),
        new StandingOnWarpObstacle(PlayerRead, PlayerGrid, Walker, new BotLogger<StandingOnWarpObstacle>()),
        new PortalOverWarpObstacle(reader, new BotLogger<PortalOverWarpObstacle>()),
    ], new BotLogger<WarpTraveler>());

    /// <summary>The walks over the borders between levels that touch.</summary>
    public SeamCrosser Seams => _seams ??= new SeamCrosser(PlayerRead, ActMap, Walker, Transitions, new BotLogger<SeamCrosser>());

    /// <summary>The exploring of a level, room by room.</summary>
    public LevelExplorer Explorer => _explorer ??= new LevelExplorer(PlayerRead, MonsterQueries, ActMap,
        new Lazy<D2Dotnet.Automation.Town.IMercenaryKindCheck>(() => Mercenaries), new Lazy<D2Dotnet.Automation.Town.TownTripCheck>(() => TownTrips),
        new Lazy<D2Dotnet.Automation.Combat.INearbyFight>(() => Clearer), Walker, Clock, new BotLogger<LevelExplorer>());

    // (Stage 69, step 12: the ILegacyNavigation seam's implementation is deleted; its members were forwarders to the roles
    // above and the bot's: ActMap, WalkState, Objects, Clicks, AroundClearer, Npcs, Heart.Trail, Mercenaries, TownTrips.)
}
