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
    public WaypointTraveler WaypointTravel => _waypointTravel ??= new WaypointTraveler(this, this, Walker, reader, Clock, WaypointUi,
        Transitions, Waypoints, NavigationMemory, new BotLogger<WaypointTraveler>());

    /// <summary>The journeys from level to level and act to act, by the first leg of a hop that takes her on.</summary>
    public Traveler Traveler => _traveler ??= new Traveler(this, this, [
        new CrossActLeg(data, this, WaypointTravel, Transitions, new BotLogger<CrossActLeg>()),
        new ArcaneSanctuaryLeg(this, this, Walker, Transitions),
        new ActivatePassingWaypointLeg(WaypointTravel),
        new TownPortalHomeLeg(this, TownPortal, new BotLogger<TownPortalHomeLeg>()),
        new PortalBackLeg(TownPortal),
        new WaypointShortcutLeg(WaypointTravel),
        new RouteLeg(this, Seams, Warps, NavigationMemory, TownPortal, new BotLogger<RouteLeg>()),
        new RedPortalLeg(this, this, reader, Transitions, new BotLogger<RedPortalLeg>()),
        new NoRoutePortalHomeLeg(TownPortal, new BotLogger<NoRoutePortalHomeLeg>()),
        new WaypointHomeLeg(WaypointTravel),
        new NewGameLeg(_newGameBudget, Session, new BotLogger<NewGameLeg>()),
    ]);

    /// <summary>The waits between areas: out of one, into another, through the loading screen.</summary>
    public AreaTransitionWaiter Transitions => _transitions ??= new AreaTransitionWaiter(reader, Clock);

    /// <summary>The closed doors on her way.</summary>
    public DoorService Doors => _doors ??= new DoorService(this, this, reader, Clock, new BotLogger<DoorService>());

    /// <summary>The ways out of a stall of a walk, in their order.</summary>
    private StuckChain StuckHandlers() => new([
        new DoorStuckHandler(Doors, this, reader, new BotLogger<DoorStuckHandler>()),
        new HiddenWallStuckHandler(this, this, Teleporting, new BotLogger<HiddenWallStuckHandler>()),
        new MercenaryInWayStuckHandler(this, reader, Walking, Clock, new BotLogger<MercenaryInWayStuckHandler>()),
        new SidestepStuckHandler(this, Walking, logger: new BotLogger<SidestepStuckHandler>()),
        new GiveUpStuckHandler(this, this),
    ]);

    /// <summary>The level warps (stairs, ladders, cave mouths), past what is in the way of them.</summary>
    public WarpTraveler Warps => _warps ??= new WarpTraveler(this, this, Walker, reader, data, Transitions, BotDiagnostics.Reporter, [
        new LeverWarpObstacle(this, reader, Clock, new BotLogger<LeverWarpObstacle>()),
        new CoverWarpObstacle(this, this, reader, data, Transitions, Clock, new BotLogger<CoverWarpObstacle>()),
        new StandingOnWarpObstacle(this, Walker, new BotLogger<StandingOnWarpObstacle>()),
        new PortalOverWarpObstacle(reader, new BotLogger<PortalOverWarpObstacle>()),
    ], new BotLogger<WarpTraveler>());

    /// <summary>The walks over the borders between levels that touch.</summary>
    public SeamCrosser Seams => _seams ??= new SeamCrosser(this, this, Walker, Transitions, new BotLogger<SeamCrosser>());

    /// <summary>The exploring of a level, room by room.</summary>
    public LevelExplorer Explorer => _explorer ??= new LevelExplorer(this, this, this, Walker, Clock, new BotLogger<LevelExplorer>());

    // ---- ILegacyNavigation ----

    GeneratedAct ILegacyNavigation.Act => Act;

    bool ILegacyNavigation.Retreating => Retreating;

    bool ILegacyNavigation.UseObject(ObjectId objectClass, Func<bool>? until, UnitId? only) => UseObject(objectClass, until, only);

    bool ILegacyNavigation.ClickUnit(string key, UnitType type, UnitId id, Point position, (int X, int Y)? dataPoint, (int X, int Y) fallback) =>
        Clicks.Click(key, type, id, position, dataPoint, fallback);

    void ILegacyNavigation.Interact(UnitType type, UnitId id, Point position, (int X, int Y) aim) => Clicks.Interact(type, id, position, aim: aim);

    void ILegacyNavigation.ClearAround() => ClearAround();

    void ILegacyNavigation.CloseDialog() => CloseDialog();

    void ILegacyNavigation.Failure(string message) => Failure(message);

    void ILegacyNavigation.CheckMercenaryKind() => TownChores.CheckMercenaryKind(this);

    void ILegacyNavigation.RepairTripIfDue()
    {
        // (Moved from ExploreLevel, verbatim: the repairs trip is the TownTripCheck's at stage 33.)
        // Broken gear: to town for repairs, when there is gold for them (else the trip is for nothing), once in a while.
        if (LowestDurability() < 0.15 && !Retreating && DateTime.UtcNow > _nextRepairTrip
            && reader.ReadInventory() is var purse && purse.Gold + purse.StashGold.Sum() >= 200 && RepairsAffordable())
        {
            _nextRepairTrip = DateTime.UtcNow.AddMinutes(10);
            throw new NeedTown($"Equipment is nearly broken ({LowestDurability():P0} durability left): to town for repairs.");
        }
    }
}
