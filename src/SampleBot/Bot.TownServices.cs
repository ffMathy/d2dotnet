using D2Dotnet;
using D2Dotnet.Game;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Migration;
using D2Dotnet.Automation.Town;

// Stage 38 of docs/architecture.md: the town's services are the library's (Town.ShopService, RestockService with the
// ProfileRestockPlan, StashService, GoldService, RepairService, IdentifyService, HoradricCube and CubeUpgrades), built here
// over the bot's panels; Shop, StashPanel, RuneUpgrades, HoradricCube and TownChores' gold, repair and identify members
// forward to them until stage 69. What the services still borrow from the bot is the seam ILegacyTownServices,
// implemented here. Stage 39: the items and the mercenary are the library's too (Items.GearEvaluator, SellPolicy,
// GearStashPolicy for the stash, RunewordPlanner, RunewordCrafter, BaseHunter; Town.MercenaryService), built here; what
// the mercenary and the base hunt still borrow is the seam ILegacyMercenary (the seam ILegacyItems went: the stash asks
// the IStashPolicy).
internal sealed partial class Bot : ILegacyTownServices, ILegacyMercenary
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
        TownRoutine.State, this, this, new BotLogger<MercenaryService>(), ProfileProvider);

    /// <summary>The look over the shops and the hunt for runeword bases (TownChores.InspectShops and HuntBases, moved).</summary>
    public BaseHunter BaseHunter => _baseHunter ??= new BaseHunter(reader, Clock, data, Shops, Items, Runewords, Mercenaries, this, this,
        new BotLogger<BaseHunter>(), ProfileProvider);

    /// <summary>The runewords made in the bases carried (Runewords.MakeAll, moved).</summary>
    public RunewordCrafter RunewordCrafter => _runewordCrafter ??= new RunewordCrafter(reader, Clock, Runewords, Stash, InventoryUi, Ui, this,
        new BotLogger<RunewordCrafter>());

    /// <summary>The shops: the purse, the trade opened, the buys (Shop.cs, moved).</summary>
    public ShopService Shops => _shops ??= new ShopService(DialogUi, VendorUi, VendorOn, this);

    /// <summary>What to buy (Shop.cs's decisions, moved).</summary>
    public IRestockPlan RestockPlan => _restockPlan ??= new ProfileRestockPlan(reader, this, ProfileProvider);

    /// <summary>The town's purchases (Shop.BuyPotions, BuyKeysAtKeyVendor, CubeRejuvenations, moved).</summary>
    public RestockService Restock => _restock ??= new RestockService(reader, Clock, Shops, RestockPlan, Cube, this, new BotLogger<RestockService>());

    /// <summary>The Horadric Cube (QuestsAct3.cs's HoradricCube, moved).</summary>
    public D2Dotnet.Automation.Town.HoradricCube Cube =>
        _cube ??= new D2Dotnet.Automation.Town.HoradricCube(reader, data, CubeUi, InventoryUi, this, new BotLogger<D2Dotnet.Automation.Town.HoradricCube>());

    /// <summary>The stash: treasures, runes and gems in, upgrades out (StashPanel.cs, moved).</summary>
    public StashService Stash => _stash ??= new StashService(reader, Clock, StashUi, InventoryUi, Ui, this, StashPolicy, new BotLogger<StashService>());

    /// <summary>Gold at the stash (TownChores' StashGold, WithdrawGold, WithdrawForPotions, moved).</summary>
    public GoldService Gold => _gold ??= new GoldService(reader, Clock, GoldUi, StashUi, InventoryUi, RestockPlan, this, new BotLogger<GoldService>());

    /// <summary>The repairs at the smith, and what the last failed one left (TownChores.Repair, moved).</summary>
    public RepairService Repairs => _repairs ??= new RepairService(reader, Clock, Shops, Gold, this, FieldMode, new BotLogger<RepairService>());

    /// <summary>Identifying at Cain or with the tome (TownChores.Identify, moved).</summary>
    public IdentifyService Identifier => _identifier ??= new IdentifyService(reader, Clock, Shops, InventoryUi, this, new BotLogger<IdentifyService>());

    /// <summary>Runes and gems combined in the cube with the stash full (RuneUpgrades.Run, moved).</summary>
    public CubeUpgrades CubeUpgrades => _cubeUpgrades ??= new CubeUpgrades(reader, Cube, Stash, this, new BotLogger<CubeUpgrades>());

    // The town chores of the visit under way when it clicks through this ui, else a new one over it (for a close or a
    // sale asked outside a visit, as the old callers each made their own).
    private TownChores ChoresOn(GameUi ui) =>
        _townTasks?.CurrentOrNull is { } visit && ReferenceEquals(visit.Ui, ui) ? visit.Chores : new TownChores(this, ui, Items);

    MainPlayer ILegacyTownServices.Player() => Player();

    AreaId ILegacyTownServices.Town => Town;

    bool ILegacyTownServices.NoPotions => NoPotions;

    bool ILegacyTownServices.HasItem(ItemId item) => HasItem(item);

    int ILegacyTownServices.KeysCarried() => InventoryKeeper.KeysCarried();

    int ILegacyTownServices.TownPortals() => InventoryKeeper.TownPortals();

    // (Stage 63: the dialog's close, the object click and the pick-up awaited by the town's services.)
    Task ILegacyTownServices.CloseDialogAsync(CancellationToken cancellationToken) => Npcs.CloseDialogAsync(cancellationToken);

    void ILegacyTownServices.ClosePanels() => ClosePanels();

    // TownChores' ClosePanels: the cursor's item stowed first.
    Task ILegacyTownServices.StowCursorAndClosePanelsAsync(GameUi ui, CancellationToken cancellationToken) => ChoresOn(ui).CloseStowingCursorAsync(cancellationToken);

    async Task ILegacyTownServices.ClearCursorAsync(CancellationToken cancellationToken) => await ClearCursorAsync(cancellationToken: cancellationToken);

    Task<bool> ILegacyTownServices.UseObjectAsync(ObjectId objectClass, Func<bool> until, CancellationToken cancellationToken) =>
        Objects.UseObjectAsync(objectClass, until, cancellationToken: cancellationToken);

    async Task ILegacyTownServices.MakeRoomForAsync(int width, int height, bool dropKept, CancellationToken cancellationToken) => await MakeRoomForAsync(width, height, dropKept, cancellationToken: cancellationToken);

    Task ILegacyTownServices.PickUpNearbyAsync(int range, CancellationToken cancellationToken) => Loot.PickUpNearbyAsync(range, cancellationToken);

    void ILegacyTownServices.IgnoreItem(UnitId id) => Loot.Ignore(id);

    double ILegacyTownServices.LowestDurability() => LowestDurability();

    // Whether her mercenary is dead, for a hireling's menu: alive when one is read now, else what the bot last knew of
    // him (his death seen, a resurrection failed or done, one seen alive: the town visit's HireMercenary looks for him for
    // up to 5 s before any shop). Not known at all (a new process that has seen none yet): dead when he wears gear (a
    // mercenary there is), else none hired. (Shop.MercenaryDead, moved here at stage 38.)
    bool ILegacyTownServices.MercenaryDead() =>
        !reader.ReadMonsters().Any(m => m.IsMercenary && m.GetStat(StatId.Life) > 0)
        && (TownRoutine.State.MercenaryDead ?? reader.ReadInventory().Items.Any(i => i.Location == ItemLocation.Mercenary));

    // TownChores.SellLootHere, for the repair short of gold.
    Task<int> ILegacyTownServices.SellLootToSmithAsync(GameUi ui, CancellationToken cancellationToken) => ChoresOn(ui).SellLootHereAsync(cancellationToken);

    void ILegacyTownServices.Failure(string message) => Failure(message);

    void ILegacyTownServices.Proof(string moment) => Proof(moment);

    // (Stage 63: the travel awaited by the mercenary's hire and the base hunt.)
    Task ILegacyMercenary.TravelToAsync(AreaId area, CancellationToken cancellationToken) => Traveler.TravelToAsync(area, cancellationToken: cancellationToken);

    bool ILegacyMercenary.HasBeenInAct(ActId act) => HasBeenInAct(act);

    Difficulty ILegacyMercenary.Difficulty => Act.Difficulty;

    uint ILegacyMercenary.GameSeed => Act.Seed;

    void ILegacyMercenary.RequestGold(string why, int until) => Funds.Request(until, why);

    // TownChores.StowCursorItem of the visit clicking through this ui.
    Task<bool> ILegacyMercenary.StowCursorItemAsync(GameUi ui, CancellationToken cancellationToken) => ChoresOn(ui).StowCursorItemAsync(cancellationToken);
}
