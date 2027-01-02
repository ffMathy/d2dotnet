using D2Dotnet.Automation.Learned;
using Wolverine;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 69 (step 21) of the architecture's migration: the items and the town's services, the visits over them, as the SampleBot's
// Bot.TownServices.cs and Bot.Loot.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    private static IServiceCollection AddItemsAndTown(this IServiceCollection services)
    {
        // What the character wore before and keeps until what replaced it has proven itself.
        services.TryAddSingleton(sp => new FormerGear(sp.Get<GearEvaluator>(), sp.ReadCharacter(), sp.Log<FormerGear>()));
        // What the character wants now and why: asked wherever an item is picked up, kept, stashed, sold or dropped; and the last step
        // before one is gone, which refuses what is wanted. (The plan's supplies are asked on first use: it reads what the character
        // carries through the keeper, which asks the wish list.)
        services.TryAddSingleton(sp =>
        {
            var (stash, panel) = (sp.Late<StashService>(), sp.Late<StashPanel>());
            return new WishList(new WishSources(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(), sp.Get<RunewordPlanner>(), sp.Get<IImbueBases>(),
                sp.Get<FormerGear>(), sp.Get<ICharacterProfileProvider>(), sp.Late<IRestockPlan>(), sp.Get<FieldMode>(), sp.ReadCharacter()) { Crafts = sp.Get<CraftPlanner>() }, sp.Get<IGameClock>().Time, sp.Log<WishList>())
            {
                GemsStack = () => panel.Value.Stash.Slots.Count > 0,
                Outfits = sp.Get<IOutfits>(),
                GivenUp = item => stash.Value.ToSell.Contains(item.Id),
            };
        });
        services.TryAddRole<IWishList, WishList>();
        services.TryAddSingleton(sp => new WantedGuard(sp.Get<IWishList>(), sp.Get<IScreenAim>(), sp.Get<IGameInput>(), sp.Log<WantedGuard>()));
        // What gear is sold, and what a good charm is.
        services.TryAddSingleton(sp => new SellPolicy(sp.Get<GameDatabase>(), sp.Get<GearEvaluator>())
        {
            Wishes = sp.Get<IWishList>(),
            Items = () => sp.Get<GameReader>().ReadInventory().Items,
        });
        services.TryAddSingleton<IStashPolicy>(sp => new GearStashPolicy(sp.Get<GearEvaluator>(), sp.Get<SellPolicy>()));

        // What the character carries and the room for more.
        services.TryAddSingleton(sp => new InventoryKeeper(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(),
            sp.Get<GameUi>(), sp.ReadCharacter(), sp.Late<LootCollector>(), sp.Get<SellPolicy>(), sp.Get<WantedGuard>(), sp.Log<InventoryKeeper>())
        {
            Steps = sp.Get<StepScope>(),
            Reporter = sp.Get<IActivityReporter>(),
            Mover = sp.Late<ItemMover>(),
        });
        services.TryAddRole<ICarriedItems, InventoryKeeper>();
        services.TryAddRole<ICursorClearer, InventoryKeeper>();
        // The item on the cursor put into the inventory, and the town's close after it.
        services.TryAddSingleton(sp => new CursorStower(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(), sp.Get<ICursorClearer>(),
            sp.Get<PanelCloser>(), sp.Get<ProofTrail>(), sp.Log<CursorStower>()));
        // The roles the town's services ask: them, the act's town, the field's mode, what the character carries, the cursor, the panels,
        // the clicks and the pictures.
        services.TryAddSingleton(sp => new TownServiceRoles(sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<FieldMode>(), sp.Get<ICarriedItems>(), sp.Get<ICursorClearer>(),
            sp.Get<InventoryKeeper>(), sp.Get<PanelCloser>(), sp.Get<CursorStower>(), sp.Late<IObjectUse>(), sp.Late<INpcDialogOpener>(), sp.Late<LootCollector>(),
            sp.Get<ProofTrail>(), sp.Get<IMessageBus>()));

        // The shops (the purse, the trade opened, the buys), what to buy and the town's purchases.
        // (What their repairs cost, as the smith charged them: what the shops keep back.)
        services.TryAddSingleton(sp => new RepairCosts(sp.Get<HeartbeatPlayer>()));
        services.TryAddSingleton(sp => new ShopService(sp.Get<NpcDialog>(), sp.Get<VendorPanel>(), sp.Get<Func<GameUi, VendorPanel>>(), sp.Get<GameReader>(),
            sp.Get<MercenaryState>()) { Costs = sp.Get<RepairCosts>() });
        services.TryAddRole<INpcMenu, ShopService>();
        services.TryAddSingleton<IRestockPlan>(sp => new ProfileRestockPlan(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<FieldMode>(),
            sp.Get<ICarriedItems>(), sp.Get<ICharacterProfileProvider>())
        {
            SocketBases = sp.Get<ISocketBases>(),
            DrunkLately = () => sp.Get<PotionDrinker>().RejuvenationsDrunkLately(DateTime.UtcNow),
            ManaDrunkLately = () => sp.Get<PotionDrinker>().ManaDrunkLately(DateTime.UtcNow),
            RanDryLately = kind => sp.Get<PotionDrinker>().RanDryLately(kind, DateTime.UtcNow),
            AttacksForFree = player => sp.Get<D2Dotnet.Automation.Combat.SkillMana>().AttacksForFree(player),
            HasFreeAttack = player => sp.Get<D2Dotnet.Automation.Combat.SkillMana>().HasFreeAttack(player),
            CastsOfAFullPool = player => sp.Get<D2Dotnet.Automation.Combat.SkillMana>().CastsOfAFullPool(player),
            Drinker = sp.Get<PotionDrinker>(),
        });
        services.TryAddSingleton(sp => new RestockService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<ShopService>(), sp.Get<IRestockPlan>(), sp.Get<ITransmuter>(), sp.Get<IMessageBus>(),
            sp.Get<TownServiceRoles>(), sp.Log<RestockService>()) { SocketBases = sp.Get<ISocketBases>(), OnFoot = () => !sp.Get<D2Dotnet.Automation.Movement.IMovement>().Can(D2Dotnet.Automation.Movement.MobilityKind.Blink), BackToTheFight = () => sp.Get<PortalTracker>().Area is not null, PortalAlong = () => sp.Get<PortalTracker>().BroughtAlong,
                // (No gold is farmed with a boss waiting: nothing is kept back then.)
                GoldKept = () => sp.Get<D2Dotnet.Automation.Goals.GameWorthKeeping>().BossWaits ? 0 : sp.Get<Upkeep>().Gold() });
        // The Horadric Cube; the stash (treasures, runes and gems in, upgrades out), and gold at it; runes and gems combined
        // in the cube with the stash full.
        services.TryAddSingleton(sp => new HoradricCube(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<CubePanel>(), sp.Get<InventoryPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<HoradricCube>())
            {
                Wishes = sp.Get<IWishList>(), LayOutBag = (width, height, token) => sp.Get<ItemMover>().RoomInBagAsync(sp.Get<GameUi>(), width, height, token),
            });
        services.TryAddRole<ITransmuter, HoradricCube>();
        services.TryAddRole<IItemTransmuter, HoradricCube>();
        services.TryAddSingleton(sp => new ItemMover(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(), sp.Get<StashPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<ItemMover>()));
        services.TryAddSingleton(sp => new StashService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<StashPanel>(), sp.Get<InventoryPanel>(), sp.Get<GameUi>(),
            sp.Get<TownServiceRoles>(), sp.Get<IStashPolicy>(), sp.Log<StashService>()) { CharmsToCarry = (player, items) => sp.Get<SellPolicy>().CharmsToCarry(player, items), CharmsHoldingUp = (player, items) => sp.Get<OutfitPlanner>().CharmsHoldingUp(player, items), HuntsGold = () => sp.Get<IFundsRequests>().Farming, SocketBases = sp.Get<ISocketBases>(), Former = sp.Get<FormerGear>(), Wishes = sp.Get<IWishList>(),
                EmptyCube = token => sp.Get<HoradricCube>().EmptyCubeAsync(token),
                Outfits = sp.Get<IOutfits>(), Mover = sp.Get<ItemMover>(), GearWeighed = () => sp.Get<GearEvaluator>().ResistWorthKnown?.Invoke(sp.ReadCharacter()()) != false,
                StaysCarried = i => sp.Get<RunewordPlanner>().BestFor(i)?.Route == SocketRoute.Larzuk });
        services.TryAddSingleton(sp => new GoldService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GoldDialog>(), sp.Get<StashPanel>(), sp.Get<InventoryPanel>(),
            sp.Get<IRestockPlan>(), sp.Get<TownServiceRoles>(), sp.Log<GoldService>()) { Costs = sp.Get<RepairCosts>() });
        services.TryAddSingleton(sp => new CubeUpgrades(sp.Get<GameReader>(), sp.Get<ITransmuter>(), sp.Get<IMessageBus>(), sp.Get<TownServiceRoles>(), sp.Log<CubeUpgrades>()) { Runewords = sp.Get<RunewordPlanner>(), SocketBases = sp.Get<ISocketBases>(), Crafts = sp.Get<CraftPlanner>(), Wishes = sp.Get<IWishList>() });
        // The loot sold in the open shop, the repairs at the smith (and what the last failed one left), identifying at Cain or
        // with the tome.
        services.TryAddSingleton(sp => new LootSale(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<HeartbeatPlayer>(), sp.Get<SellPolicy>(), sp.Get<GearEvaluator>(),
            sp.Get<ShopService>(), sp.Get<InventoryPanel>(), sp.Get<ICursorClearer>(), sp.Get<ProofTrail>(), sp.Get<WantedGuard>(), sp.Log<LootSale>()) { Pace = sp.Get<PurchasePace>() });
        services.TryAddSingleton(sp => new RepairService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<ShopService>(), sp.Get<GoldService>(), sp.Get<TownServiceRoles>(),
            sp.Get<LootSale>(), sp.Get<FieldMode>(), sp.Get<GearEvaluator>(), sp.Get<InventoryPanel>(), sp.Get<IGameInput>(), sp.Log<RepairService>()));
        services.TryAddRole<IRepairBudget, RepairService>();
        services.TryAddSingleton(sp => new IdentifyService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<INpcMenu>(), sp.Get<InventoryPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<IdentifyService>()));

        // The mercenary: their kind, the hire, their gear; the look over the shops and the hunt for runeword bases; the runewords
        // made in the bases carried.
        // What a town visit needs of their gold (repairs and a belt of potions): kept back from their mercenary, farmed for below it.
        services.TryAddSingleton(sp => new Upkeep(sp.Get<IRestockPlan>(), sp.Get<GameReader>(), sp.Get<IActMap>(), sp.Get<RepairCosts>()));
        services.TryAddSingleton(sp => new MercenaryService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IGameInput>(), sp.ReadKeys(), sp.Get<ShopService>(),
            sp.Get<GoldService>(), sp.Get<InventoryPanel>(), sp.Get<GearEvaluator>(), sp.Get<MercenaryState>(), sp.Get<TownServiceRoles>(), sp.Late<ITraveler>(),
            sp.Get<IWaypointRegistry>(), sp.Get<IGoldRequests>(), sp.Log<MercenaryService>(), sp.Get<ICharacterProfileProvider>())
            { Deaths = new MercenaryDeathRecord(), GoldKept = () => sp.Get<BaseHunter>().GoldKept(), Upkeep = () => sp.Get<Upkeep>().Gold(),
                PortalIn = () => sp.Get<PortalTracker>().Area, StoodRoundPortal = () => sp.Get<PortalTracker>().StoodRound, FightLostByLeaving = FightLostByLeavingOf(sp), RunewordWaits = () => sp.Get<RunewordPlanner>().RunewordWaitsForMercenary(),
                Outfits = sp.Get<OutfitPlanner>(), Steps = sp.Get<StepScope>(), Mover = sp.Get<ItemMover>() });
        services.TryAddRole<IMercenaryKindCheck, MercenaryService>();
        services.TryAddSingleton(sp => new BaseHunter(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GameDatabase>(), sp.Get<ShopService>(), sp.Get<GearEvaluator>(),
            sp.Get<RunewordPlanner>(), sp.Get<MercenaryService>(), sp.Get<TownServiceRoles>(), sp.Late<ITraveler>(), sp.Get<IWaypointRegistry>(), sp.Log<BaseHunter>(),
            sp.Get<ICharacterProfileProvider>()) { NewGame = ct => sp.Get<INewGames>().NewGameAsync(cancellationToken: ct), KeepsGame = () => sp.Get<D2Dotnet.Automation.Goals.GameWorthKeeping>().Now,
            PortalStands = () => sp.Get<PortalTracker>().Area is not null, Steps = sp.Get<StepScope>(), Mover = sp.Get<ItemMover>(), ImbueBases = sp.Get<IImbueBases>(), Crafts = sp.Get<CraftPlanner>(), Funds = sp.Get<IGoldRequests>(), Wishes = sp.Get<IWishList>(), Outfits = sp.Get<OutfitPlanner>() });
        services.TryAddSingleton(sp => new LowerDifficultyWeapons(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GameDatabase>(), sp.Get<GearEvaluator>(),
            sp.Get<ShopService>(), sp.Get<TownServiceRoles>(), sp.Get<INewGames>(), sp.Log<LowerDifficultyWeapons>())
            { KeepsGame = () => sp.Get<D2Dotnet.Automation.Goals.GameWorthKeeping>().Now, Steps = sp.Get<StepScope>() });
        services.TryAddSingleton(sp => new LowerDifficultyBases(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GameDatabase>(), sp.Get<ShopService>(),
            sp.Get<RunewordPlanner>(), sp.Get<BaseHunter>(), sp.Get<TownServiceRoles>(), sp.Get<ITraveler>(), sp.Get<IWaypointRegistry>(),
            sp.Get<INewGames>(), sp.Get<IRewardAnvil>(), sp.Get<Func<GameUi>>(), sp.Log<LowerDifficultyBases>()) { KeepsGame = () => sp.Get<D2Dotnet.Automation.Goals.GameWorthKeeping>().Now, Rewards = sp.Get<WaitingRewards>(), Steps = sp.Get<D2Dotnet.Automation.Steps.Routines.StepScope>() });
        services.TryAddSingleton(sp => new RunewordCrafter(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<RunewordPlanner>(), sp.Get<IMessageBus>(), sp.Get<InventoryPanel>(),
            sp.Get<GameUi>(), sp.Get<TownServiceRoles>(), sp.Log<RunewordCrafter>()) { Cube = sp.Get<ITransmuter>() });
        services.TryAddSingleton(sp => new ItemCrafter(sp.Get<CraftPlanner>(), sp.Get<IWishList>(), sp.Get<IItemTransmuter>(), sp.Get<IMessageBus>(), sp.Get<GameReader>(),
            sp.Get<TownServiceRoles>(), sp.Log<ItemCrafter>()));

        // The chores' own work (stage 69, step 19): carried upgrades worn, a set's items, the wand on the weapon swap; an empty
        // slot filled from the smith's goods, their bow's arrows; the inventory in order (packed, the keys merged, a block kept
        // free); the belt's potions in town; the visit's sale, the leftovers identified and sold; what a visit begins and ends
        // with.
        services.TryAddSingleton(sp => new GearWearer(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<KeyBindingsCache>(),
            sp.Get<GearEvaluator>(), sp.Get<InventoryPanel>(), sp.Get<IMessageBus>(), sp.Get<WeaponSkills>(), sp.Get<ICharacterProfileProvider>(), sp.Get<TownServiceRoles>(),
            sp.Log<GearWearer>())
            {
                Former = sp.Get<FormerGear>(),
                Mover = sp.Get<ItemMover>(),
                Outfits = sp.Get<OutfitPlanner>(),
                Reporter = sp.Get<IActivityReporter>(),
                OwnHands = (skill, token) => sp.Get<D2Dotnet.Automation.Combat.WeaponSwapCast>().OwnHandsAsync(skill, token),
            });
        services.TryAddSingleton(sp => new GearShopper(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameClock>(), sp.Get<IItemEvaluator>(), sp.Get<ShopService>(),
            sp.Get<GoldService>(), sp.Get<GearWearer>(), sp.Get<WeaponSkills>(), sp.Get<TownServiceRoles>(), sp.Log<GearShopper>()) { Loot = sp.Get<LootSale>() });
        services.TryAddSingleton(sp => new InventoryPacker(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<InventoryPacker>()) { Mover = sp.Get<ItemMover>() });
        services.TryAddSingleton(sp => new BeltStocker(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<KeyBindingsCache>(), sp.Get<IRestockPlan>(),
            sp.Get<IMessageBus>(), sp.Get<BeltRefiller>(), sp.Log<BeltStocker>()) { HuntsGold = () => sp.Get<FieldMode>().NoPotions });
        services.TryAddSingleton(sp => new TownSeller(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GearEvaluator>(), sp.Get<SellPolicy>(), sp.Get<IWishList>(),
            sp.Get<StashService>(), sp.Get<ShopService>(), sp.Get<LootSale>(), sp.Get<IdentifyService>(), sp.Get<TownServiceRoles>(),
            sp.Log<TownSeller>()) { Upkeep = () => sp.Get<Upkeep>().Gold() });
        services.TryAddSingleton(sp => new TownVisitEnds(sp.Get<GameReader>(), sp.Get<CorpseRecovery>(), sp.Get<TownServiceRoles>(), sp.Log<TownVisitEnds>()) { Wishes = sp.Get<IWishList>(), Guard = sp.Get<WantedGuard>() });

        // The town visits: the tasks and the routine that runs them (stage 69, step 18), a visit asked without clicks of its
        // caller's through new ones.
        services.TryAddSingleton(new GamblingOptions());
        services.TryAddSingleton(sp => new GambleService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IItemEvaluator>(), sp.Get<ShopService>(), sp.Get<NpcDialog>(),
            sp.Get<MercenaryService>(), sp.Get<TownServiceRoles>(), sp.Get<GamblingOptions>(), sp.Log<GambleService>(), sp.Get<IStashPolicy>()));
        services.TryAddSingleton(sp => new TownTasks(
            new TownTaskRoles(sp.Get<RepairService>(), sp.Get<MercenaryService>(), sp.Get<BaseHunter>(), sp.Get<IdentifyService>(), sp.Get<IMessageBus>(), sp.Get<CubeUpgrades>(),
                sp.Get<RunewordCrafter>(), sp.Get<RestockService>(), sp.Get<GoldService>(), sp.Get<CorpseRecovery>(), sp.Get<RunewordPlanner>(), sp.Get<LootCollector>(),
                sp.Get<BeltRefiller>(), sp.Get<INpcDialogOpener>(), sp.Get<QuestServices>(), sp.Get<GearWearer>(), sp.Get<GearShopper>(),
                sp.Get<InventoryPacker>(), sp.Get<BeltStocker>(), sp.Get<TownSeller>(), sp.Get<TownVisitEnds>()) { Crafter = sp.Get<ItemCrafter>(), Gambler = sp.Get<GambleService>() },
            sp.Get<IActivityReporter>(), sp.Get<TownVisitState>()));
        services.TryAddSingleton(sp => sp.Get<TownTasks>().Routine);
        return services;
    }
}
