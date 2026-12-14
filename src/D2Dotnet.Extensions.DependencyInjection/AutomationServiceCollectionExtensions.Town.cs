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

// Stage 69 (step 21) of docs/architecture.md: the items and the town's services, the visits over them, as the SampleBot's
// Bot.TownServices.cs and Bot.Loot.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    private static IServiceCollection AddItemsAndTown(this IServiceCollection services)
    {
        // What she wore before and keeps until what replaced it has proven itself.
        services.TryAddSingleton(sp => new FormerGear(sp.Get<GearEvaluator>(), sp.ReadHer(), sp.Get<D2Dotnet.Automation.Persistence.DataFolder>(), sp.Log<FormerGear>()));
        // What gear is sold, and what a good charm is.
        services.TryAddSingleton(sp =>
        {
            var (data, reader, player, profiles) = (sp.Get<GameDatabase>(), sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<ICharacterProfileProvider>());
            var former = sp.Get<FormerGear>();
            return new SellPolicy(data, sp.Get<GearEvaluator>())
            {
                // (Stage 47: a spare quiver for her bow, the wand waiting for her weapon swap.)
                Keeps = item =>
                {
                    var items = reader.ReadInventory().Items;
                    var her = player.Player();
                    return WeaponSkills.Keeps(data, items, item)
                           || SwapCurses.Keeps(profiles.For(her), her, item)
                           || former.Holds(item)
                           || sp.GetRequiredService<IImbueBases>().ForCharsi()?.Id == item.Id;
                },
            };
        });
        services.TryAddSingleton<IStashPolicy>(sp => new GearStashPolicy(sp.Get<GearEvaluator>(), sp.Get<SellPolicy>()));

        // What she carries and the room for more.
        services.TryAddSingleton(sp => new InventoryKeeper(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(),
            sp.Get<GameUi>(), sp.ReadHer(), sp.Get<IScreenAim>(), sp.Late<LootCollector>(), sp.Get<SellPolicy>(), sp.Log<InventoryKeeper>()));
        services.TryAddRole<ICarriedItems, InventoryKeeper>();
        services.TryAddRole<ICursorClearer, InventoryKeeper>();
        services.TryAddRole<IRoomMaker, InventoryKeeper>();
        // The item on the cursor put into the inventory, and the town's close after it.
        services.TryAddSingleton(sp => new CursorStower(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(), sp.Get<HeartbeatPlayer>(),
            sp.Get<IScreenAim>(), sp.Get<PanelCloser>(), sp.Get<ProofTrail>(), sp.Log<CursorStower>()));
        // The roles the town's services ask: her, the act's town, the field's mode, what she carries, the cursor, the panels,
        // the clicks and the pictures.
        services.TryAddSingleton(sp => new TownServiceRoles(sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<FieldMode>(), sp.Get<ICarriedItems>(), sp.Get<ICursorClearer>(),
            sp.Get<IRoomMaker>(), sp.Get<PanelCloser>(), sp.Get<CursorStower>(), sp.Late<IObjectUse>(), sp.Late<INpcDialogOpener>(), sp.Late<LootCollector>(),
            sp.Get<ProofTrail>()));

        // The shops (the purse, the trade opened, the buys), what to buy and the town's purchases.
        services.TryAddSingleton(sp => new ShopService(sp.Get<NpcDialog>(), sp.Get<VendorPanel>(), sp.Get<Func<GameUi, VendorPanel>>(), sp.Get<GameReader>(),
            sp.Get<MercenaryState>()));
        services.TryAddRole<INpcMenu, ShopService>();
        services.TryAddSingleton<IRestockPlan>(sp => new ProfileRestockPlan(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<FieldMode>(),
            sp.Get<ICarriedItems>(), sp.Get<ICharacterProfileProvider>()) { SocketBases = sp.Get<ISocketBases>() });
        services.TryAddSingleton(sp => new RestockService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<ShopService>(), sp.Get<IRestockPlan>(), sp.Get<ITransmuter>(),
            sp.Get<TownServiceRoles>(), sp.Log<RestockService>()) { SocketBases = sp.Get<ISocketBases>(), Stash = sp.Late<StashService>() });
        // The Horadric Cube; the stash (treasures, runes and gems in, upgrades out), and gold at it; runes and gems combined
        // in the cube with the stash full.
        services.TryAddSingleton(sp => new HoradricCube(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<CubePanel>(), sp.Get<InventoryPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<HoradricCube>()));
        services.TryAddRole<ITransmuter, HoradricCube>();
        services.TryAddSingleton(sp => new StashService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<StashPanel>(), sp.Get<InventoryPanel>(), sp.Get<GameUi>(),
            sp.Get<TownServiceRoles>(), sp.Get<IStashPolicy>(), sp.Log<StashService>()) { SocketBases = sp.Get<ISocketBases>(), Former = sp.Get<FormerGear>() });
        services.TryAddSingleton(sp => new GoldService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GoldDialog>(), sp.Get<StashPanel>(), sp.Get<InventoryPanel>(),
            sp.Get<IRestockPlan>(), sp.Get<TownServiceRoles>(), sp.Log<GoldService>()));
        services.TryAddSingleton(sp => new CubeUpgrades(sp.Get<GameReader>(), sp.Get<ITransmuter>(), sp.Get<StashService>(), sp.Get<TownServiceRoles>(), sp.Log<CubeUpgrades>()) { SocketBases = sp.Get<ISocketBases>() });
        // The loot sold in the open shop, the repairs at the smith (and what the last failed one left), identifying at Cain or
        // with the tome.
        services.TryAddSingleton(sp => new LootSale(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<HeartbeatPlayer>(), sp.Get<SellPolicy>(), sp.Get<GearEvaluator>(),
            sp.Get<ShopService>(), sp.Get<InventoryPanel>(), sp.Get<ICursorClearer>(), sp.Get<ProofTrail>(), sp.Log<LootSale>()));
        services.TryAddSingleton(sp => new RepairService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<ShopService>(), sp.Get<GoldService>(), sp.Get<TownServiceRoles>(),
            sp.Get<LootSale>(), sp.Get<FieldMode>(), sp.Get<GearEvaluator>(), sp.Get<InventoryPanel>(), sp.Get<IGameInput>(), sp.Log<RepairService>()));
        services.TryAddRole<IRepairBudget, RepairService>();
        services.TryAddSingleton(sp => new IdentifyService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<INpcMenu>(), sp.Get<InventoryPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<IdentifyService>()));

        // The mercenary: his kind, the hire, his gear; the look over the shops and the hunt for runeword bases; the runewords
        // made in the bases carried.
        services.TryAddSingleton(sp => new MercenaryService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IGameInput>(), sp.ReadKeys(), sp.Get<ShopService>(),
            sp.Get<GoldService>(), sp.Get<InventoryPanel>(), sp.Get<GearEvaluator>(), sp.Get<MercenaryState>(), sp.Get<TownServiceRoles>(), sp.Late<ITraveler>(),
            sp.Get<IWaypointRegistry>(), sp.Get<IGoldRequests>(), sp.Log<MercenaryService>(), sp.Get<ICharacterProfileProvider>())
            { Deaths = new MercenaryDeathRecord(sp.Get<D2Dotnet.Automation.Persistence.DataFolder>()), GoldKept = () => sp.Get<BaseHunter>().GoldKept() });
        services.TryAddRole<IMercenaryKindCheck, MercenaryService>();
        services.TryAddSingleton(sp => new BaseHunter(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GameDatabase>(), sp.Get<ShopService>(), sp.Get<GearEvaluator>(),
            sp.Get<RunewordPlanner>(), sp.Get<MercenaryService>(), sp.Get<TownServiceRoles>(), sp.Late<ITraveler>(), sp.Get<IWaypointRegistry>(), sp.Log<BaseHunter>(),
            sp.Get<ICharacterProfileProvider>(), sp.Get<D2Dotnet.Automation.Persistence.DataFolder>()) { ImbueBases = sp.Get<IImbueBases>(), Funds = sp.Get<IGoldRequests>() });
        services.TryAddSingleton(sp => new LowerDifficultyBases(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GameDatabase>(), sp.Get<ShopService>(),
            sp.Get<RunewordPlanner>(), sp.Get<BaseHunter>(), sp.Get<TownServiceRoles>(), sp.Get<ITraveler>(), sp.Get<IWaypointRegistry>(),
            sp.Get<INewGames>(), sp.Get<IRewardAnvil>(), sp.Get<Func<GameUi>>(), sp.Get<D2Dotnet.Automation.Persistence.DataFolder>(), sp.Log<LowerDifficultyBases>()));
        services.TryAddSingleton(sp => new RunewordCrafter(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<RunewordPlanner>(), sp.Get<StashService>(), sp.Get<InventoryPanel>(),
            sp.Get<GameUi>(), sp.Get<TownServiceRoles>(), sp.Log<RunewordCrafter>()) { Cube = sp.Get<ITransmuter>() });

        // The chores' own work (stage 69, step 19): carried upgrades worn, a set's items, the wand on the weapon swap; an empty
        // slot filled from the smith's goods, her bow's arrows; the inventory in order (packed, the keys merged, a block kept
        // free); the belt's potions in town; the visit's sale, the leftovers identified and sold; what a visit begins and ends
        // with.
        services.TryAddSingleton(sp => new GearWearer(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<KeyBindingsCache>(),
            sp.Get<GearEvaluator>(), sp.Get<InventoryPanel>(), sp.Get<StashService>(), sp.Get<WeaponSkills>(), sp.Get<ICharacterProfileProvider>(), sp.Get<TownServiceRoles>(),
            sp.Log<GearWearer>())
            {
                Former = sp.Get<FormerGear>(),
                SellLoot = async (ui, cancellationToken) =>
                {
                    await sp.Get<TownSeller>().SellAsync(ui, cancellationToken).ConfigureAwait(false);
                    await sp.Get<TownServiceRoles>().Dialogs.Value.CloseDialogAsync(cancellationToken: cancellationToken).ConfigureAwait(false);
                },
            });
        services.TryAddSingleton(sp => new GearShopper(sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameClock>(), sp.Get<IItemEvaluator>(), sp.Get<ShopService>(),
            sp.Get<GoldService>(), sp.Get<GearWearer>(), sp.Get<WeaponSkills>(), sp.Get<TownServiceRoles>(), sp.Log<GearShopper>()));
        services.TryAddSingleton(sp => new InventoryPacker(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(), sp.Get<TownServiceRoles>(),
            sp.Log<InventoryPacker>()));
        services.TryAddSingleton(sp => new BeltStocker(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<KeyBindingsCache>(), sp.Get<IRestockPlan>(),
            sp.Get<RestockService>(), sp.Get<BeltRefiller>(), sp.Log<BeltStocker>()));
        services.TryAddSingleton(sp => new TownSeller(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<GearEvaluator>(), sp.Get<SellPolicy>(), sp.Get<RunewordPlanner>(),
            sp.Get<IRestockPlan>(), sp.Get<StashService>(), sp.Get<StashPanel>(), sp.Get<ShopService>(), sp.Get<LootSale>(), sp.Get<IdentifyService>(), sp.Get<TownServiceRoles>(),
            sp.Log<TownSeller>()));
        services.TryAddSingleton(sp => new TownVisitEnds(sp.Get<GameReader>(), sp.Get<CorpseRecovery>(), sp.Get<TownServiceRoles>(), sp.Log<TownVisitEnds>()));

        // The town visits: the tasks and the routine that runs them (stage 69, step 18), a visit asked without clicks of its
        // caller's through new ones.
        services.TryAddSingleton(sp => new TownTasks(
            new TownTaskRoles(sp.Get<RepairService>(), sp.Get<MercenaryService>(), sp.Get<BaseHunter>(), sp.Get<IdentifyService>(), sp.Get<StashService>(), sp.Get<CubeUpgrades>(),
                sp.Get<RunewordCrafter>(), sp.Get<RestockService>(), sp.Get<GoldService>(), sp.Get<CorpseRecovery>(), sp.Get<RunewordPlanner>(), sp.Get<LootCollector>(),
                sp.Get<BeltRefiller>(), sp.Get<INpcDialogOpener>(), sp.Get<QuestServices>(), sp.Get<GearWearer>(), sp.Get<GearShopper>(),
                sp.Get<InventoryPacker>(), sp.Get<BeltStocker>(), sp.Get<TownSeller>(), sp.Get<TownVisitEnds>()),
            sp.Get<Func<GameUi>>(), sp.Get<IActivityReporter>(), sp.Get<TownVisitState>()));
        services.TryAddRole<ITownVisits, TownTasks>();
        services.TryAddSingleton(sp => sp.Get<TownTasks>().Routine);
        return services;
    }
}
