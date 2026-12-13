using D2Dotnet;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Game;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Town;
using Microsoft.Extensions.DependencyInjection;

// Stage 38 of docs/architecture.md: the town's services are the library's (Town.ShopService, RestockService with the
// ProfileRestockPlan, StashService, GoldService, RepairService, IdentifyService, HoradricCube and CubeUpgrades), built here
// over the bot's panels (Shop, StashPanel, RuneUpgrades, HoradricCube and TownChores' gold, repair and identify members,
// which forwarded to them, went at stage 69). What the services still borrowed from the bot was the seam ILegacyTownServices,
// implemented here until stage 69 (step 14). Stage 39: the items and the mercenary are the library's too (Items.GearEvaluator, SellPolicy,
// GearStashPolicy for the stash, RunewordPlanner, RunewordCrafter, BaseHunter; Town.MercenaryService), built here; what
// the mercenary and the base hunt still borrowed was the seam ILegacyMercenary (the seam ILegacyItems went: the stash asks
// the IStashPolicy). Stage 69 (step 14): both seams are retired; the services take the TownServiceRoles (over the
// library's roles), the Traveler, the WaypointRegistry, the act's map and the funds requests (Town.IGoldRequests), and
// TownChores' cursor stow, close and loot sale are the library's CursorStower and LootSale. They stay hand-built here: they
// take the bot's panels, the walk's roles and the inventory keeper, all still hand-built (convention (b)).
internal sealed partial class Bot
{
    private ShopService? _shops;
    private IRestockPlan? _restockPlan;
    private RestockService? _restock;
    private D2Dotnet.Automation.Town.HoradricCube? _cube;
    private StashService? _stash;
    private GoldService? _gold;
    private RepairService? _repairs;
    private IdentifyService? _identifier;
    private CubeUpgrades? _cubeUpgrades;
    private SellPolicy? _selling;
    private IStashPolicy? _stashPolicy;
    private MercenaryService? _mercenaries;
    private BaseHunter? _baseHunter;
    private RunewordCrafter? _runewordCrafter;

    /// <summary>What gear is sold, and what a good charm is (ItemRules.IsToSell, IsCharm, IsGoodCharm, moved).</summary>
    public SellPolicy Selling => _selling ??= new SellPolicy(data, Items)
    {
        // (Stage 47: a spare quiver for her bow, the wand waiting for her weapon swap.)
        Keeps = item =>
        {
            var items = reader.ReadInventory().Items;
            var player = Player();
            return D2Dotnet.Automation.Items.WeaponSkills.Keeps(data, items, item)
                   || D2Dotnet.Automation.Items.SwapCurses.Keeps(ProfileProvider.For(player), player, item);
        },
    };

    /// <summary>What the stash asks of the item rules (the seam ILegacyItems before).</summary>
    public IStashPolicy StashPolicy => _stashPolicy ??= new GearStashPolicy(Items, Selling);

    /// <summary>The mercenary: his kind, the hire, his gear (TownChores' mercenary, moved).</summary>
    public MercenaryService Mercenaries => _mercenaries ??= new MercenaryService(reader, Clock, input, () => Keys, Shops, Gold, InventoryUi, Items,
        TownVisitState, TownServiceRoles, new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(() => Traveler), Waypoints, Funds,
        new BotLogger<MercenaryService>(), ProfileProvider);

    /// <summary>The look over the shops and the hunt for runeword bases (TownChores.InspectShops and HuntBases, moved).</summary>
    public BaseHunter BaseHunter => _baseHunter ??= new BaseHunter(reader, Clock, data, Shops, Items, Runewords, Mercenaries, TownServiceRoles,
        new Lazy<D2Dotnet.Automation.Navigation.ITraveler>(() => Traveler), Waypoints, new BotLogger<BaseHunter>(), ProfileProvider);

    /// <summary>The runewords made in the bases carried (Runewords.MakeAll, moved).</summary>
    public RunewordCrafter RunewordCrafter => _runewordCrafter ??= new RunewordCrafter(reader, Clock, Runewords, Stash, InventoryUi, Ui, TownServiceRoles,
        new BotLogger<RunewordCrafter>());

    /// <summary>The shops: the purse, the trade opened, the buys (Shop.cs, moved).</summary>
    public ShopService Shops => _shops ??= new ShopService(DialogUi, VendorUi, VendorOn, reader, TownVisitState);

    /// <summary>What to buy (Shop.cs's decisions, moved).</summary>
    public IRestockPlan RestockPlan => _restockPlan ??= new ProfileRestockPlan(reader, PlayerRead, ActMap, FieldMode, InventoryKeeper, ProfileProvider);

    /// <summary>The town's purchases (Shop.BuyPotions, BuyKeysAtKeyVendor, CubeRejuvenations, moved).</summary>
    public RestockService Restock => _restock ??= new RestockService(reader, Clock, Shops, RestockPlan, Cube, TownServiceRoles, new BotLogger<RestockService>());

    /// <summary>The Horadric Cube (QuestsAct3.cs's HoradricCube, moved).</summary>
    public D2Dotnet.Automation.Town.HoradricCube Cube =>
        _cube ??= new D2Dotnet.Automation.Town.HoradricCube(reader, data, CubeUi, InventoryUi, TownServiceRoles, new BotLogger<D2Dotnet.Automation.Town.HoradricCube>());

    /// <summary>The stash: treasures, runes and gems in, upgrades out (StashPanel.cs, moved).</summary>
    public StashService Stash => _stash ??= new StashService(reader, Clock, StashUi, InventoryUi, Ui, TownServiceRoles, StashPolicy, new BotLogger<StashService>());

    /// <summary>Gold at the stash (TownChores' StashGold, WithdrawGold, WithdrawForPotions, moved).</summary>
    public GoldService Gold => _gold ??= new GoldService(reader, Clock, GoldUi, StashUi, InventoryUi, RestockPlan, TownServiceRoles, new BotLogger<GoldService>());

    /// <summary>The repairs at the smith, and what the last failed one left (TownChores.Repair, moved).</summary>
    public RepairService Repairs => _repairs ??= new RepairService(reader, Clock, Shops, Gold, TownServiceRoles, LootSale, FieldMode, new BotLogger<RepairService>());

    /// <summary>Identifying at Cain or with the tome (TownChores.Identify, moved).</summary>
    public IdentifyService Identifier => _identifier ??= new IdentifyService(reader, Clock, Shops, InventoryUi, TownServiceRoles, new BotLogger<IdentifyService>());

    /// <summary>Runes and gems combined in the cube with the stash full (RuneUpgrades.Run, moved).</summary>
    public CubeUpgrades CubeUpgrades => _cubeUpgrades ??= new CubeUpgrades(reader, Cube, Stash, TownServiceRoles, new BotLogger<CubeUpgrades>());

    /// <summary>
    /// The roles the town's services ask (stage 69, step 14: were the ILegacyTownServices seam, implemented here): her, the
    /// act's town, the field's mode, what she carries, the cursor, the panels, the clicks and the pictures.
    /// </summary>
    public TownServiceRoles TownServiceRoles => field ??= new TownServiceRoles(PlayerRead, ActMap, FieldMode, InventoryKeeper, InventoryKeeper,
        InventoryKeeper, PanelCloser, CursorStower, new Lazy<D2Dotnet.Automation.Interaction.IObjectUse>(() => Objects),
        new Lazy<D2Dotnet.Automation.Steps.Panels.INpcDialogOpener>(() => Npcs), new Lazy<D2Dotnet.Automation.Interaction.LootCollector>(() => Loot),
        Heart.Trail);

    /// <summary>
    /// The item on the cursor put into the inventory, and the town chores' close after it (stage 69, step 14: TownChores'
    /// StowCursorItemAsync and ClosePanelsAsync, moved).
    /// </summary>
    public CursorStower CursorStower => field ??= new CursorStower(reader, input, Clock, InventoryUi, PlayerRead, ScreenAim, PanelCloser, Heart.Trail,
        new BotLogger<CursorStower>());

    /// <summary>The loot sold in the open shop (stage 69, step 14: TownChores' SellLootHereAsync and SellInOpenShopAsync, moved).</summary>
    public LootSale LootSale => field ??= new LootSale(reader, Clock, PlayerRead, Selling, Items, Shops, InventoryUi, InventoryKeeper, Heart.Trail,
        new BotLogger<LootSale>());

    /// <summary>Carried upgrades worn, a set's items, the wand on the weapon swap (stage 69, step 19: TownChores' wearing, moved).</summary>
    public GearWearer GearWearer => field ??= new GearWearer(reader, data, input, Clock, KeyCache, Items, InventoryUi, Stash, WeaponSkills, ProfileProvider,
        TownServiceRoles, new BotLogger<GearWearer>());

    /// <summary>An empty slot filled from the smith's goods, her bow's arrows (stage 69, step 19: TownChores' BuyMissingGearAsync and SeeToAmmunitionAsync, moved).</summary>
    public GearShopper GearShopper => field ??= new GearShopper(reader, data, Clock, Items, Shops, Gold, GearWearer, WeaponSkills, TownServiceRoles,
        new BotLogger<GearShopper>());

    /// <summary>The inventory in order: packed, the keys merged, a block kept free (stage 69, step 19: TownChores', moved).</summary>
    public InventoryPacker InventoryPacker => field ??= new InventoryPacker(reader, Clock, InventoryUi, TownServiceRoles, new BotLogger<InventoryPacker>());

    /// <summary>The belt's potions in town (stage 69, step 19: TownChores' BeltRunsShort, TopUpPotionsAsync and FreeBeltForHealing, moved).</summary>
    public BeltStocker BeltStocker => field ??= new BeltStocker(reader, input, Clock, KeyCache, RestockPlan, Restock, BeltRefiller, new BotLogger<BeltStocker>());

    /// <summary>The visit's sale, the leftovers identified and sold (stage 69, step 19: TownChores' SellAsync and IdentifyLeftoversAsync, moved).</summary>
    public TownSeller TownSeller => field ??= new TownSeller(reader, Clock, Items, Selling, Runewords, RestockPlan, Stash, StashUi, Shops, LootSale, Identifier,
        TownServiceRoles, new BotLogger<TownSeller>());

    /// <summary>What a town visit begins and ends with (stage 69, step 19: TownChores' ends and the ILegacyTown seam's, moved).</summary>
    public TownVisitEnds TownVisitEnds => field ??= new TownVisitEnds(reader, Corpses, TownServiceRoles, new BotLogger<TownVisitEnds>());

    /// <summary>
    /// The town visits: the tasks and the routine that runs them (stage 69, step 18: the library's; step 19: no chore left
    /// here, a visit asked of it directly, Bot.VisitTownAsync gone).
    /// </summary>
    public TownTasks TownTasks => field ??= new TownTasks(
        new TownTaskRoles(Repairs, Mercenaries, BaseHunter, Identifier, Stash, CubeUpgrades, RunewordCrafter, Restock, Gold, Corpses, Runewords, Loot,
            QuestWeapons, BeltRefiller, Npcs, QuestServices, GearWearer, GearShopper, InventoryPacker, BeltStocker, TownSeller, TownVisitEnds),
        NewUi, BotDiagnostics.Reporter, TownVisitState);

    /// <summary>What the town visits keep between them: the mercenary's kind, whether he is dead (stage 69, step 18: the provider's).</summary>
    public TownVisitState TownVisitState => field ??= _services.GetRequiredService<TownVisitState>();
}
