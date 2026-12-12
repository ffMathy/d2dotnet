using D2Dotnet;
using D2Dotnet.Automation.World;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;
using D2Dotnet.Maps;

// Stage 27 of docs/architecture.md: the town portals are the library's TownPortalService (TownPortalHome,
// EnterTownPortal, OwnPortalHere, OpenPortalHere, ReturnThroughPortal, TakePortalBack, ClearOfPortalArrival and
// CastTownPortal moved verbatim), the area of the portal left standing its PortalTracker (was _portalArea), the ambush
// rule its ArrivalOptions. The members here forward (deleted at stage 69); what the service still borrows from the bot is
// the seam ILegacyTownPortal, implemented below.
internal sealed partial class Bot : ILegacyTownPortal
{
    private PortalTracker? _portals;
    private TownPortalService? _townPortals;

    /// <summary>The area of the town portal left standing in town (forgotten with every new game: a lifecycle handler).</summary>
    public PortalTracker Portals => _portals ??= new PortalTracker();

    /// <summary>Town portals: home by one, one left standing for a boss, back through the one she came home by.</summary>
    public TownPortalService TownPortal => _townPortals ??= new TownPortalService(reader, Clock, Transitions, Caster, InventoryUi, Ui,
        BotDiagnostics.Reporter, Portals, arrivalOptions ?? new ArrivalOptions { AmbushBosses = ActBosses }, Retreater, Movement, this,
        new BotLogger<TownPortalService>());

    /// <summary>Forgets the way back through the town portal (it leads somewhere too dangerous).</summary>
    public void ForgetPortal() => Portals.Forget();

    /// <summary>
    /// From town, goes back through the town portal the character came home by, when its area is the destination or
    /// on the way to it (fewer levels from there than from town). False when there is no such portal.
    /// </summary>
    private Task<bool> TakePortalBackAsync(AreaId destination, CancellationToken cancellationToken = default) => TownPortal.TakePortalBackAsync(destination, cancellationToken: cancellationToken);

    /// <summary>The keys carried (the stacks' quantities).</summary>
    // (Counted by D2Dotnet.Game.InventoryExtensions.KeyCount, stage 11.)
    public int KeysCarried() => reader.ReadInventory().KeyCount();

    /// <summary>The town portal scrolls carried: the Tome of Town Portal's charges and loose scrolls.</summary>
    // (Counted by D2Dotnet.Game.InventoryExtensions.TownPortalCharges, stage 11.)
    public int TownPortals() => reader.ReadInventory().TownPortalCharges();

    /// <summary>
    /// Opens a town portal (a right click on the Tome of Town Portal, else a scroll) and steps through it: false when
    /// there is no scroll, or the portal did not take the player to town.
    /// </summary>
    // (Stage 63: the TownPortalService's trips are asynchronous; stage 64: the bot's own callers await them.)
    public Task<bool> TownPortalHomeAsync(string why, CancellationToken cancellationToken = default) => TownPortal.TownPortalHomeAsync(why, cancellationToken: cancellationToken);

    // Her own town portal in this level within reach, if one stands.
    private GameObject? OwnPortalHere(MainPlayer player, int reach) => TownPortal.OwnPortalHere(player, reach);

    /// <summary>Opens a town portal where she stands and leaves it standing (not taken): a way out ready for a boss fight.</summary>
    public Task<bool> OpenPortalHereAsync(CancellationToken cancellationToken = default) => TownPortal.OpenPortalHereAsync(cancellationToken: cancellationToken);

    /// <summary>In town with her portal to <paramref name="area"/> standing: through it (true once there).</summary>
    public Task<bool> ReturnThroughPortalAsync(AreaId area, CancellationToken cancellationToken = default) => TownPortal.ReturnThroughPortalAsync(area, cancellationToken: cancellationToken);

    // ---- ILegacyTownPortal ----

    MainPlayer ILegacyTownPortal.Player() => Player();

    int? ILegacyTownPortal.RouteLength(AreaId from, AreaId to) => ActMap.RouteLength(from, to);

    // (Stage 63: the object click, the click through memory, the fight and the teleport awaited by the portals.)
    Task<bool> ILegacyTownPortal.UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken) =>
        Objects.UseObjectAsync(objectClass, until, cancellationToken: cancellationToken);

    Task ILegacyTownPortal.InteractAsync(UnitType type, UnitId id, Point position, CancellationToken cancellationToken) =>
        Clicks.InteractAsync(new UnitRef(type, id, position), cancellationToken: cancellationToken);

    Task ILegacyTownPortal.FightNearbyAsync(int range, CancellationToken cancellationToken) => Clearer.FightNearbyAsync(range, cancellationToken: cancellationToken);

    bool ILegacyTownPortal.InFire(Point point, IReadOnlyList<Point> fire) => InFire(point, fire);

    float ILegacyTownPortal.MissileHalfWidth => MissileHalfWidth;

    Task<bool> ILegacyTownPortal.TeleportToAsync(Point point, bool quick, CancellationToken cancellationToken) =>
        Teleporting.TeleportToAsync(point, quick, cancellationToken: cancellationToken);

    void ILegacyTownPortal.Aim(Point player, Point target, int aimHeight) => Aim(player, target, aimHeight);

    void ILegacyTownPortal.Proof(string moment) => Proof(moment);
}
