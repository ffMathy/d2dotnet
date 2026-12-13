using D2Dotnet;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Persistence;
using D2Dotnet.Automation.Quests;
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
// Stage 69 (step 13): ILegacyInteraction is retired. The pick-up's policy takes the GearEvaluator, the restock plan and the
// FieldMode; the pick-up the room made by the InventoryKeeper (Lazy); the NPCs the ProofTrail's Proof; the town trips the
// FieldMode, the town tasks' visit (ITownVisits, Lazy) and the RepairService (IRepairBudget, Lazy). They stay hand-built
// here: they take the walker and the town portal, still hand-built.
internal sealed partial class Bot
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
    public NpcInteractor Npcs => _npcs ??= new NpcInteractor(PlayerRead, PlayerGrid, ActMap, Clicks, Heart.Trail, Walker, Traveler, reader, input, Clock, BotDiagnostics.Reporter,
        new BotLogger<NpcInteractor>());

    /// <summary>The cinematics skipped (stage 69, step 12: the library's).</summary>
    public Cinematics Cinematics => _cinematics ??= _services.GetRequiredService<Cinematics>();

    /// <summary>The trips to town a find or her gear starts (to sell, for repairs).</summary>
    public TownTripCheck TownTrips => _townTrips ??= new TownTripCheck(PlayerRead, ActMap, WalkState, FieldMode,
        new Lazy<ITownVisits>(() => TownTasks), new Lazy<IRepairBudget>(() => Repairs), reader, TownPortal, Clock, new BotLogger<TownTripCheck>());

    /// <summary>The pick-up.</summary>
    public LootCollector Loot => _loot ??= new LootCollector(PlayerRead, Upkeep, PlayerGrid, MonsterQueries, ScreenAim, WalkState, Clicks, Heart.Trail,
        new Lazy<D2Dotnet.Automation.Items.IRoomMaker>(() => InventoryKeeper), Walker, reader, input, Clock, BotDiagnostics.Reporter,
        new DefaultPickupPolicy(Items, RestockPlan, FieldMode), TownTrips, new BotLogger<LootCollector>());

    /// <summary>The chests and shrines near her.</summary>
    public ShrineUser Shrines => _shrines ??= new ShrineUser(PlayerRead, MonsterQueries, WalkState, ActMap, Objects, Loot, reader, Clock, new BotLogger<ShrineUser>());

    // ---- The quests ----

    // Stage 69 (step 15): ILegacyQuestSteps and ILegacyEquipment are retired: the QuestServices hold the library's roles the
    // seam forwarded to (the reader, her read, the Traveler with its GoToAsync, the Walker, the grid, the LevelExplorer, the
    // AreaClearer, the BossFighter, the ObjectInteractor, the act's map for the presets, the LootCollector, the
    // InventoryKeeper, the NpcInteractor, the AreaTransitionWaiter, the WaypointTraveler, the HoradricCube and the trail), the
    // EquipmentService her read and the library's QuestWeapons. Step 16: so is ILegacyActQuests (Bot.Quests.cs went with it):
    // the ActQuestRoles hold the roles the acts' quests asked the bot for. They stay hand-built here: the walk, the fights,
    // the objects, the NPCs, the pick-up, the cube, the session, the town portal and the panels are the bot's hand-built
    // roles still.

    /// <summary>What the library's quests take their steps with: the library's roles, the clock, the quest weapons worn for a moment.</summary>
    public QuestServices QuestServices => field ??= new QuestServices(reader, PlayerRead, Traveler, Walker, PlayerGrid, Explorer, Clearer,
        Bosses, Objects, ActMap, Loot, InventoryKeeper, Npcs, Transitions, WaypointTravel, Cube, Heart.Trail, Clock,
        new ActQuestRoles(Data, ActMap, () => Profile, MonsterQueries, Grid, Waypoints, Session, Cinematics, Shops, Npcs, Input, BotDiagnostics.Inputs,
            QuestLog, QuestWeapons, Fights, TownPortal, new QuestPanels(InventoryUi, Ui, PanelCloser, ImbueUi), InventoryKeeper, Upkeep),
        new EquipmentService(PlayerRead, QuestWeapons, new WieldFileStore(BotStores.Folder), new BotLogger<EquipmentService>()), new BotLogger<QuestActivity>());

    /// <summary>
    /// The quests' equipment clicks: an item onto a reward giver's anvil, a quest weapon worn for a moment and the one it
    /// replaced worn again (stage 69, step 15: the SampleBot's QuestEquipment, moved to the library).
    /// </summary>
    public QuestWeapons QuestWeapons => field ??= new QuestWeapons(PlayerRead, reader, Clock, Items, InventoryKeeper, InventoryKeeper, PanelCloser,
        InventoryUi, Ui, new Lazy<ShopService>(() => Shops), Heart.Trail, new Lazy<LootCollector>(() => Loot), new BotLogger<QuestWeapons>());

    // (Stage 69, step 13: the ILegacyInteraction seam's implementation is deleted; its members were forwarders to the
    // library's: the GearEvaluator (IsWorthPickingUp, SlotOf), KeepPolicy.IsLooseScroll, the restock plan's BeltLayout, the
    // FieldMode, the InventoryKeeper's MakeRoomForAsync, the MonsterQueries' IsImmune, the town tasks' selling visit, the
    // RepairService's RepairsAffordable and the ProofTrail's Proof.)
}
