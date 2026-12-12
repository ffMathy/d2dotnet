using D2Dotnet;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Town;
using D2Dotnet.Game;
using Microsoft.Extensions.DependencyInjection;

// Stage 33 of docs/architecture.md: the objects, the NPCs, the cinematics, the pick-up, the chests and shrines and the
// town trips they start are the library's (Interaction.ObjectInteractor, NpcInteractor, Cinematics, LootCollector with
// its DefaultPickupPolicy, ShrineUser; Town.TownTripCheck), moved verbatim. The bot's members forward to them (deleted at
// stage 69); what they still borrow from the bot is the seam ILegacyInteraction, implemented below.
// Stage 69 (step 12): what they borrowed through ILegacyNavigation (retired) is the library's: the act's map (ActMap), the
// retreat (WalkState), the click on a unit (Clicks), the failure (the heartbeat's ProofTrail); the Cinematics is
// AddD2Automation's.
internal sealed partial class Bot : ILegacyInteraction
{
    private ObjectInteractor? _objects;
    private NpcInteractor? _npcs;
    private Cinematics? _cinematics;
    private TownTripCheck? _townTrips;
    private LootCollector? _loot;
    private ShrineUser? _shrines;

    /// <summary>The objects she uses: walked up to and clicked through the game's memory.</summary>
    public ObjectInteractor Objects => _objects ??= new ObjectInteractor(PlayerRead, Upkeep, PlayerGrid, ActMap, WalkState, Clicks, Heart.Trail, Walker, reader, data, Clock,
        new BotLogger<ObjectInteractor>());

    /// <summary>The town NPCs: their dialogs opened and closed.</summary>
    public NpcInteractor Npcs => _npcs ??= new NpcInteractor(PlayerRead, PlayerGrid, ActMap, Clicks, Heart.Trail, this, Walker, Traveler, reader, input, Clock, BotDiagnostics.Reporter,
        new BotLogger<NpcInteractor>());

    /// <summary>The cinematics skipped (stage 69, step 12: the library's).</summary>
    public Cinematics Cinematics => _cinematics ??= _services.GetRequiredService<Cinematics>();

    /// <summary>The trips to town a find or her gear starts (to sell, for repairs).</summary>
    public TownTripCheck TownTrips => _townTrips ??= new TownTripCheck(PlayerRead, ActMap, WalkState, this, reader, TownPortal, Clock, new BotLogger<TownTripCheck>());

    /// <summary>The pick-up.</summary>
    public LootCollector Loot => _loot ??= new LootCollector(PlayerRead, Upkeep, PlayerGrid, MonsterQueries, ScreenAim, WalkState, Clicks, Heart.Trail, this, Walker, reader, input, Clock, BotDiagnostics.Reporter,
        new DefaultPickupPolicy(this), TownTrips, new BotLogger<LootCollector>());

    /// <summary>The chests and shrines near her.</summary>
    public ShrineUser Shrines => _shrines ??= new ShrineUser(PlayerRead, MonsterQueries, WalkState, ActMap, Objects, Loot, reader, Clock, new BotLogger<ShrineUser>());

    // ---- ILegacyInteraction ----

    bool ILegacyInteraction.IsWorthPickingUp(Item item, MainPlayer player, IReadOnlyList<Item> equipped, int totalGold, Monster? mercenary,
        IReadOnlyList<Item> mercenaryWears) => Items.IsWorthPickingUp(item, player, equipped, totalGold, mercenary, mercenaryWears);

    bool ILegacyInteraction.IsWearable(Item item) => Items.SlotOf(item) != Slot.None;

    bool ILegacyInteraction.IsLooseScroll(Item item, IEnumerable<Item> carried) => D2Dotnet.Automation.Items.KeepPolicy.IsLooseScroll(item, carried, full: true);

    IReadOnlyList<PotionType> ILegacyInteraction.BeltLayout() => Shop.BeltLayout(this);

    bool ILegacyInteraction.NoPotions => NoPotions;

    async Task ILegacyInteraction.MakeRoomForAsync(int width, int height, bool dropKept, CancellationToken cancellationToken) => await MakeRoomForAsync(width, height, dropKept, cancellationToken: cancellationToken);

    bool ILegacyInteraction.IsImmune(MainPlayer player, Monster monster) => IsImmune(player, monster);

    async Task ILegacyInteraction.SellingVisitAsync(CancellationToken cancellationToken) => await VisitTownAsync(D2Dotnet.Automation.Activities.TownVisitProfile.Selling, NewUi(), cancellationToken: cancellationToken);

    bool ILegacyInteraction.RepairsAffordable() => Repairs.RepairsAffordable();

    void ILegacyInteraction.Proof(string moment) => Proof(moment);
}
