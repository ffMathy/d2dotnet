using D2Dotnet;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Maps;

// Stage 31 of docs/architecture.md: the doors, the way out of a stall, the warps, the seams between levels, the
// exploring of a level and the waits between areas are the library's (Navigation.DoorService, the StuckChain's handlers,
// WarpTraveler and its IWarpObstacleHandlers, SeamCrosser, LevelExplorer and AreaTransitionWaiter), moved verbatim. The
// bot's members forward to them (deleted at stage 69); what they still borrow from the bot is the seam
// ILegacyNavigation, implemented below.
// Stage 32: the travel is the library's Traveler, each branch of Travel's loop an ITravelLeg built below in the same
// precedence; the waypoints the WaypointTraveler, what the character has of them the World's WaypointRegistry over
// BotStores.Waypoints, the waypoints, warps and seams that failed her the NavigationMemory.
internal sealed partial class Bot : ILegacyNavigation
{
    private AreaTransitionWaiter? _transitions;
    private DoorService? _doors;
    private WarpTraveler? _warps;
    private SeamCrosser? _seams;
    private LevelExplorer? _explorer;
    private WaypointRegistry? _waypoints;
    private WaypointTraveler? _waypointTravel;
    private Traveler? _traveler;

    /// <summary>The ways that failed her (seams, warps, waypoints), not taken again.</summary>
    public NavigationMemory NavigationMemory { get; } = new();

    /// <summary>The waypoints the character has (memory's list and the bot's record, per difficulty).</summary>
    public WaypointRegistry Waypoints => _waypoints ??= new WaypointRegistry(reader, data, BotStores.Waypoints, Player);

    /// <summary>The waypoints: activated on the way, taken towards where she goes.</summary>
    public WaypointTraveler WaypointTravel => _waypointTravel ??= new WaypointTraveler(PlayerRead, PlayerGrid, PanelCloser, this, Walker, reader, Clock, WaypointUi,
        Transitions, Waypoints, NavigationMemory, new BotLogger<WaypointTraveler>());

    /// <summary>The journeys from level to level and act to act, by the first leg of a hop that takes her on.</summary>
    public Traveler Traveler => _traveler ??= new Traveler(PlayerRead, this, [
        new CrossActLeg(data, this, WaypointTravel, Transitions, new BotLogger<CrossActLeg>()),
        new ArcaneSanctuaryLeg(PlayerRead, PlayerGrid, this, Walker, Transitions),
        new ActivatePassingWaypointLeg(WaypointTravel),
        new TownPortalHomeLeg(this, TownPortal, new BotLogger<TownPortalHomeLeg>()),
        new PortalBackLeg(TownPortal),
        new WaypointShortcutLeg(WaypointTravel),
        new RouteLeg(this, Seams, Warps, NavigationMemory, TownPortal, new BotLogger<RouteLeg>()),
        new RedPortalLeg(PlayerRead, this, reader, Transitions, new BotLogger<RedPortalLeg>()),
        new NoRoutePortalHomeLeg(TownPortal, new BotLogger<NoRoutePortalHomeLeg>()),
        new WaypointHomeLeg(WaypointTravel),
        new NewGameLeg(_newGameBudget, Session, new BotLogger<NewGameLeg>()),
    ]);

    /// <summary>The waits between areas: out of one, into another, through the loading screen.</summary>
    public AreaTransitionWaiter Transitions => _transitions ??= new AreaTransitionWaiter(reader, Clock);

    /// <summary>The closed doors on her way.</summary>
    public DoorService Doors => _doors ??= new DoorService(PlayerRead, PlayerGrid, this, reader, Clock, new BotLogger<DoorService>());

    /// <summary>The ways out of a stall of a walk, in their order.</summary>
    private StuckChain StuckHandlers() => new([
        new DoorStuckHandler(Doors, PlayerRead, reader, new BotLogger<DoorStuckHandler>()),
        new HiddenWallStuckHandler(PlayerRead, Screenshots, Mobilities, new BotLogger<HiddenWallStuckHandler>()),
        new MercenaryInWayStuckHandler(PlayerRead, reader, Walking, Clock, new BotLogger<MercenaryInWayStuckHandler>()),
        new SidestepStuckHandler(PlayerRead, Walking, logger: new BotLogger<SidestepStuckHandler>()),
        new GiveUpStuckHandler(PlayerRead, Screenshots),
    ]);

    /// <summary>The level warps (stairs, ladders, cave mouths), past what is in the way of them.</summary>
    public WarpTraveler Warps => _warps ??= new WarpTraveler(PlayerRead, PlayerGrid, this, Walker, reader, data, Transitions, BotDiagnostics.Reporter, [
        new LeverWarpObstacle(this, reader, Clock, new BotLogger<LeverWarpObstacle>()),
        new CoverWarpObstacle(PlayerRead, this, reader, data, Transitions, Clock, new BotLogger<CoverWarpObstacle>()),
        new StandingOnWarpObstacle(PlayerRead, PlayerGrid, Walker, new BotLogger<StandingOnWarpObstacle>()),
        new PortalOverWarpObstacle(reader, new BotLogger<PortalOverWarpObstacle>()),
    ], new BotLogger<WarpTraveler>());

    /// <summary>The walks over the borders between levels that touch.</summary>
    public SeamCrosser Seams => _seams ??= new SeamCrosser(PlayerRead, this, Walker, Transitions, new BotLogger<SeamCrosser>());

    /// <summary>The exploring of a level, room by room.</summary>
    public LevelExplorer Explorer => _explorer ??= new LevelExplorer(PlayerRead, MonsterQueries, this, new Lazy<D2Dotnet.Automation.Combat.INearbyFight>(() => Clearer), Walker, Clock, new BotLogger<LevelExplorer>());

    // ---- ILegacyNavigation ----

    GeneratedAct ILegacyNavigation.Act => Act;

    bool ILegacyNavigation.Retreating => Retreating;

    // (Stage 33: the ObjectInteractor's; the walk opens doors with it and it walks, so the doors reach it late, here.)
    // (Stage 63: asynchronous, the ObjectInteractor's awaited.)
    Task<bool> ILegacyNavigation.UseObjectAsync(ObjectId objectClass, Func<bool>? until, UnitId? only, CancellationToken cancellationToken) =>
        Objects.UseObjectAsync(objectClass, until, only, cancellationToken);

    async Task<bool> ILegacyNavigation.ClickUnitAsync(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback, CancellationToken cancellationToken) =>
        await Clicks.ClickAsync(new UnitRef(type, id, position, key, dataPoint, fallback), cancellationToken: cancellationToken);

    Task ILegacyNavigation.InteractAsync(UnitType type, UnitId id, Point position, (int X, int Y) aim, CancellationToken cancellationToken) =>
        Clicks.InteractAsync(new UnitRef(type, id, position), aim: aim, cancellationToken: cancellationToken);

    async Task ILegacyNavigation.ClearAroundAsync(CancellationToken cancellationToken) => await ClearAroundAsync(cancellationToken: cancellationToken);

    // (Stage 33: the NpcInteractor's, which travels: the waypoints reach it late, here.)
    Task ILegacyNavigation.CloseDialogAsync(CancellationToken cancellationToken) => Npcs.CloseDialogAsync(cancellationToken);

    void ILegacyNavigation.Failure(string message) => Failure(message);

    void ILegacyNavigation.CheckMercenaryKind() => TownChores.CheckMercenaryKind(this);

    // (Stage 33: the TownTripCheck's, with _nextRepairTrip.)
    void ILegacyNavigation.RepairTripIfDue() => TownTrips.RepairTripIfDue();
}
