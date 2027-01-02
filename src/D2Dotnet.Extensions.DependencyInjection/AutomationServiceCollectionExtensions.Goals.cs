using Wolverine;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Quests;
using D2Dotnet.Automation.Quests.Act4;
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

// Stage 69 (step 21) of the architecture's migration: the quests' services and catalogue, the levelling, the goal and what runs it,
// and the GameAgent, as the SampleBot's Bot.Interaction.cs and Bot.Goals.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    private static IServiceCollection AddGoalRun(this IServiceCollection services)
    {
        // The quests' equipment clicks: an item onto a reward giver's anvil, a quest weapon worn for a moment and the one it
        // replaced worn again.
        services.TryAddSingleton(sp => new QuestWeapons(sp.Get<HeartbeatPlayer>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IItemEvaluator>(), sp.Get<IMessageBus>(),
            sp.Get<ICursorClearer>(), sp.Get<PanelCloser>(), sp.Get<InventoryPanel>(), sp.Get<GameUi>(), sp.Late<ShopService>(), sp.Get<ProofTrail>(), sp.Late<LootCollector>(),
            sp.Log<QuestWeapons>()));
        services.TryAddRole<IWeaponSwap, QuestWeapons>();
        services.TryAddRole<IRewardAnvil, QuestWeapons>();
        services.TryAddSingleton(sp => new EquipmentService(sp.Get<HeartbeatPlayer>(), sp.Get<IWeaponSwap>(), sp.Log<EquipmentService>()));

        // The inventory and Charsi's imbue panel, as the quests click them.
        services.TryAddSingleton<IQuestPanels>(sp => new QuestPanels(sp.Get<InventoryPanel>(), sp.Get<GameUi>(), sp.Get<PanelCloser>(), sp.Get<ImbuePanel>()));

        services.TryAddSingleton(sp => new ChaosSanctuaryProgress
        {
            HarrogathReached = () => sp.Get<IWaypointRegistry>().HasBeenInAct(ActId.Act5, sp.Get<IActMap>().Act.Act),
        });
        services.TryAddSingleton<OwedLoot>();

        // Baal's waves fought where the character levels in the Throne of Destruction.
        services.TryAddSingleton<IWaveLevelling>(sp => new D2Dotnet.Automation.Quests.Act5.BaalWavesTactic(sp.Get<QuestServices>()));
        // What the library's quests take their steps with: the library's roles, the clock, the quest weapons worn for a moment.
        services.TryAddSingleton(sp =>
        {
            var game = sp.Get<CurrentGame>();
            return new QuestServices(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<ITraveler>(), sp.Get<IWalker>(), sp.Get<IPlayerGrid>(), sp.Get<ILevelExplorer>(),
                sp.Get<INearbyFight>(), sp.Get<IBossFight>(), sp.Get<IObjectUse>(), sp.Get<ILevelPresets>(), sp.Get<IQuestLoot>(), sp.Get<ICarriedItems>(), sp.Get<INpcTalk>(),
                sp.Get<IAreaTransitionWaiter>(), sp.Get<IWaypointActivation>(), sp.Get<ITransmuter>(), sp.Get<ProofTrail>(), sp.Get<IGameClock>(),
                new ActQuestRoles(sp.Get<GameDatabase>(), sp.Get<IActMap>(), () => game.Profile, sp.Get<MonsterQueries>(), sp.Get<IWalkableGround>(), sp.Get<IWaypointRegistry>(),
                    sp.Get<INewGames>(), sp.Get<ICinematics>(), sp.Get<INpcMenu>(), sp.Get<INpcDialogOpener>(), sp.Get<IGameInput>(), sp.Get<InputStats>(),
                    sp.Get<IQuestLogProof>(), sp.Get<IRewardAnvil>(), sp.Get<IMonsterFight>(), sp.Get<ITownPortalHere>(),
                    sp.Get<IQuestPanels>(), sp.Get<ICursorClearer>(), sp.Get<IManaTopUp>()) { SocketBases = sp.Get<ISocketBases>(), ImbueBases = sp.Get<IImbueBases>(), Field = sp.Get<FieldMode>(), Costs = sp.Get<SkillMana>(), Sanctuary = sp.Get<ChaosSanctuaryProgress>(), Mercenary = sp.Get<D2Dotnet.Automation.Town.MercenaryState>(), BringBackMercenary = () => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().BringBackBeforeBoss(), SavingMercenary = () => sp.Get<D2Dotnet.Automation.Survival.MercenarySaver>().During(), BringBackMercenaryNow = () => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().BringBackForTheWay(), BossNext = where => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().BossNext(where), KilledHere = sp.Get<TargetBlacklist>().WasKilled, SuperUniqueKilled = sp.Get<TargetBlacklist>().WasKilled, ByMercenary = sp.Get<MercenaryBossFight>(), ByTheDead = sp.Get<BlastBossFight>(),
                        SizeOf = item => sp.Get<GameDatabase>().Items.Find(item) is { InventoryWidth: > 0 and var width, InventoryHeight: > 0 and var height } ? (width, height) : null,
                        CannotKillIn = area => sp.Get<GameReader>().ReadMainPlayer() is { } character ? sp.Get<IThreatAssessment>().CannotKillIn(character, area) : [],
                        CannotKillBoss = (area, name) => sp.Get<GameReader>().ReadMainPlayer() is { } character && sp.Get<IThreatAssessment>().CannotKillBoss(character, area, name),
                        SecondsToKill = sp.Get<IThreatAssessment>() is ThreatAssessment threat ? threat.SecondsToKill : null,
                        PortalAtOnce = sp.Get<ITownPortalHere>() is TownPortalService portals ? portals.OpenPortalAtOnceAsync : null,
                        ReadyToFight = ct => sp.Get<IBuffStrategy>().KeepUpAsync(BuffMoment.Lapsed, ct),
                        TownHasMana = () => sp.Get<RestockService>().HasRoomForMana(),
                        Past = sp.Get<D2Dotnet.Automation.Navigation.RunPast>(), LeadOff = sp.Get<LeadOff>(), Engagement = sp.Get<Engagement>(), Owed = sp.Get<OwedLoot>(), Bus = sp.Get<IMessageBus>(), HealsItBack = (me, m) => sp.Get<SkillOnTarget>().HealsItBack(me, m, sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>().For(me).Skills.Attacks), ExpectedToTake = sp.Get<FoughtKinds>().Expected, Precast = sp.Get<AreaPrecast>(), Belt = sp.Get<IBeltRefill>(), Held = sp.Get<HeldGround>(), CorpsesReady = sp.Get<CorpseExplosionFollowUp>().Ready, BlastReady = sp.Get<CorpseExplosionFollowUp>().HasOne, Reporter = sp.GetService<IActivityReporter>(),
                        Rewards = sp.Get<WaitingRewards>(), PortalTo = () => sp.Get<PortalTracker>().Area, BehindABoss = sp.Get<PortalTracker>().BehindABoss, Drink = sp.Get<PotionDrinker>().DrinkAsync,
                    },
                sp.Get<EquipmentService>(), sp.Log<QuestActivity>()) { Steps = sp.Get<StepScope>(), Names = sp.Get<GameDatabase>().Localization, Sightings = sp.Get<MonsterSightings>() };
        });
        // The catalogue of the quests (shared by the run and the agent).
        services.TryAddSingleton(sp => QuestCatalog.Build(sp.Get<QuestServices>(), sp.Get<QuestProgress>(), sp.Get<IItemEvaluator>(), sp.Get<IMovement>(),
            sp.Get<IReadOnlyList<IMobility>>()));

        // What the farm runs (GoldFarmRun, BossRun) ask: the activities themselves, with their options, are the host's choice,
        // each registered as a PlacedActivity (in the order they are to be placed).
        services.TryAddSingleton(sp => new FarmRoles(sp.Get<GameReader>(), sp.Get<IActMap>(), sp.Get<ITraveler>(), sp.Get<ILevelExplorer>(), sp.Get<IQuestLoot>(),
            sp.Get<INewGames>()) { Steps = sp.Get<StepScope>(), Bus = sp.Get<IMessageBus>() });
        services.TryAddSingleton(sp => new FarmingMode(sp.Get<FieldMode>(), sp.Get<IObjectReach>(), sp.Get<IPickupReach>()));

        // Where the character levels (the guide's areas for their level, the best of the act's), the levelling below the level an activity
        // wants, and that level.
        services.TryAddSingleton<ILevellingPlan>(GuideLevellingPlan.Instance);
        services.TryAddSingleton<ILevellingQuests>(sp => new LevellingQuests(sp.Get<QuestCatalog>(), sp.Get<ActivityContext>()));
        services.TryAddSingleton(sp => new LevellingAreaSelector(sp.Get<IActMap>(), sp.Get<ITraveler>(), sp.Get<HeartbeatPlayer>(), sp.Get<IWaypointRegistry>(),
            sp.Get<ILevellingQuests>(), sp.Get<GameDatabase>(), sp.Get<ILevellingPlan>(), sp.Get<AreaDifficultyMemory>())
        {
            Safe = area => sp.Get<GameReader>().ReadMainPlayer() is not { } character || sp.Get<IPlaceDanger>().TooDangerous(character, area, sp.Get<IActMap>().Act.Difficulty) is null,
            Experience = sp.Get<MonsterExperience>(),
            KindsOf = (area, difficulty) => sp.Get<MonsterStrength>().MonstersOf(area, difficulty),
            QuestStates = () => sp.Get<GameReader>().ReadQuests(),
        });
        services.TryAddRole<ILevellingAreaSelector, LevellingAreaSelector>();
        services.TryAddSingleton(sp => new LevellingActivity(new LevellingRoles(sp.Get<GameReader>(), sp.Get<HeartbeatPlayer>(), sp.Get<ITraveler>(), sp.Get<ILevelExplorer>(),
            sp.Get<ILevellingQuests>(), sp.Get<Retreat>(), sp.Get<PortalTracker>(), sp.Get<INewGames>(), sp.Get<IPointSpender>()) 
            {
                Bus = sp.Get<IMessageBus>(), Field = sp.Get<FieldMode>(), Engagement = sp.Get<Engagement>(), Reporter = sp.Get<IActivityReporter>(), Waves = sp.Get<IWaveLevelling>(),
                LairBosses = [BossRuns.CountessForRunewordRunes], Bosses = sp.Get<IBossFight>(), Loot = sp.Get<IQuestLoot>(), Cleared = sp.Get<NavigationMemory>(),
                EmptyTheBag = cancellationToken => sp.Get<TownTripCheck>().EmptyTheBagAsync(cancellationToken),
                TooLow = (area, level) => sp.Get<LevellingAreaSelector>().TooLowIn(area, level),
                LevelSpan = level => sp.Get<GameDatabase>().ExperienceOfLevel(level),
                MostLeaderPacks = area => sp.Get<GameDatabase>().Levels.Find(area)?.MostLeaderPacksIn(sp.Get<IActMap>().Act.Difficulty) ?? 0,
            }, sp.Get<ILevellingAreaSelector>(),
            sp.Get<AreaDifficultyMemory>(), sp.Log<LevellingActivity>(), sp.Get<IGameClock>().Time)
        {
            Steps = sp.Get<StepScope>(),
            Errands = () => sp.Get<QuestCatalog>().Rewards, Reporter = sp.Get<IActivityReporter>(),
            ErrandDone = () => sp.Get<IAutomationEvents>().Publish(new RewardsWaiting([.. sp.Get<QuestServices>().Rewards.Waiting().Select(QuestRewards.NameOf)])),
        });
        services.TryAddRole<ILevellingProgress, LevellingActivity>();
        // What a quest's place is foreseen to be to them before the character goes there: said, never a reason to hold it back.
        services.TryAddSingleton<IPlaceDanger>(sp => new PlaceDanger(sp.Get<IThreatAssessment>()) { Fought = sp.Get<FoughtPlaces>().Known });
        services.TryAddSingleton<IRequiredLevelPolicy>(sp =>
        {
            var tries = new EscalatingLevelPolicy(sp.Get<IActMap>(), sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<ILevellingPlan>(),
                sp.Get<ILevellingProgress>(), sp.Get<AreaDifficultyMemory>(), logger: sp.Log<EscalatingLevelPolicy>())
            {
                Mercenary = sp.Get<MercenaryState>(),
                Waypoints = sp.Get<IWaypointRegistry>(),
            };
            return new SafePlacePolicy(tries, sp.Get<IPlaceDanger>(), () => sp.Get<IActMap>().Act.Difficulty, () => sp.Get<GameReader>().ReadMainPlayer(), sp.Log<SafePlacePolicy>());
        });

        // What comes before each try, its proofs and the ways out of it.
        services.TryAddSingleton(sp =>
        {
            var game = sp.Get<CurrentGame>();
            return new ActivityPreparation(new ActivityPreparationRoles
            {
                Reader = sp.Get<GameReader>(),
                Player = sp.Get<HeartbeatPlayer>(),
                Act = sp.Get<IActMap>(),
                Grid = sp.Get<IPlayerGrid>(),
                Clock = sp.Get<IGameClock>(),
                Aim = sp.Get<IAimCalibration>(),
                Dialogs = sp.Get<INpcDialogOpener>(),
                Traveler = sp.Get<ITraveler>(),
                Bus = sp.Get<IMessageBus>(),
                Corpse = sp.Get<ICorpsePickup>(),
                Waypoints = sp.Get<IWaypointRegistry>(),
                Points = sp.Get<IPointSpender>(),
                Hotkeys = sp.Get<ISkillHotkeys>(),
                Profile = () => game.Profile,
                Movement = sp.Get<IMovement>(),
                Loot = sp.Get<IQuestLoot>(),
                Inventory = sp.Get<InventoryPanel>(),
                Ui = sp.Get<RunPanels>().Ui,
                Equipment = sp.Get<EquipmentService>(),
                BossLoot = sp.Get<QuestServices>().BossLoot,
                Rewards = sp.Get<QuestServices>().Rewards,
                FieldMode = sp.Get<FieldMode>(),
                Hook = sp.GetService<IInputHook>(),
                Retreat = sp.Get<Retreat>(),
                Session = sp.Get<GameSessionManager>(),
                Death = sp.Get<DeathRecovery>(),
                Levelling = sp.Get<LevellingActivity>(),
                Proof = sp.Get<ProofTrail>(),
                QuestLog = sp.Get<IQuestLogProof>(),
                Screenshots = sp.Get<IScreenshots>(),
                Events = sp.Get<IAutomationEvents>(),
            }, RunActivities(sp), sp.Log<ActivityPreparation>()) { Steps = sp.Get<StepScope>() };
        });
        services.TryAddRole<IActivityPreparation, ActivityPreparation>();
        services.TryAddRole<ILifeExit, ActivityPreparation>();

        // The goal: every quest of each difficulty in turn, with the host's placed activities in their places, unless the host
        // registered another; the goal runner, with its interrupt handlers (the run's and the agent's), and the run.
        services.TryAddSingleton(sp => new DrainersInTheWay(sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IThreatAssessment>(), sp.Get<IActMap>())
        {
            BossWaits = () => sp.Get<GameWorthKeeping>().BossWaits || sp.Get<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().KeepsGame,
            RanPast = area => sp.Get<PortalTracker>().WasRunPast(area),
            InVain = () => sp.Get<D2Dotnet.Automation.Combat.StandInVain>().Why,
            FightUnderWay = () => sp.Get<GameWorthKeeping>().FightUnderWay || sp.Get<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().KeepsGame,
            KilledHere = (area, kind) => sp.Get<TargetBlacklist>().WasKilled(area, kind),
            NoWayBackAmong = () => sp.Get<D2Dotnet.Automation.Town.TownPortalService>().NoWayBackAmong(),
            MercenaryDead = () => sp.Get<D2Dotnet.Automation.Town.MercenaryState>().MercenaryDead == true,
        });
        services.TryAddSingleton(sp => Goals.CompleteEachDifficulty(QuestScope.AllQuests, sp.Get<QuestCatalog>(), sp.GetServices<PlacedActivity>()));
        services.TryAddSingleton(sp =>
        {
            var (preparation, levels) = (sp.Get<IActivityPreparation>(), sp.Get<IRequiredLevelPolicy>());
            return new GoalRunner(sp.Get<IActivitySelector>(),
                GoalRunner.DefaultHandlers(preparation, levels, sp.Log<NeedTownInterruptHandler>(), sp.Log<StuckInterruptHandler>(), sp.Get<PortalTracker>(), sp.Get<DrainersInTheWay>()),
                new UnexpectedErrorHandler(preparation, logger: sp.Log<UnexpectedErrorHandler>()),
                levels, sp.Get<IActivityReporter>(), preparation, sp.Log<GoalRunner>()) { Steps = sp.Get<StepScope>() };
        });
        services.TryAddSingleton(sp => new QuestRunner(sp.Get<GoalRunner>(), sp.Get<IGoal>(), sp.Get<QuestCatalog>(), RunActivities(sp), sp.Get<IActivityPreparation>(),
            sp.Get<ActivityContext>(), sp.Log<QuestRunner>()));

        // The library's easy methods (stage 59) over the catalogue, run by the same runner, so a script's activity gets the
        // town chores before it and the same interrupt handlers.
        services.TryAddSingleton(sp => new GameAgent(sp.Get<QuestServices>(), sp.Get<QuestCatalog>(), sp.Get<GoalRunner>(), sp.Get<ActivityContext>(),
            sp.Get<IMessageBus>(), sp.Get<Retreat>(), sp.Get<RunewordPlanner>(), sp.Get<PortalTracker>()) { Levelling = sp.Get<LevellingActivity>() });
        return services;
    }

    // The run's activities: the catalogue's, the host's placed among them.
    private static IReadOnlyList<IActivity> RunActivities(IServiceProvider sp) => PlacedActivity.Place(sp.Get<QuestCatalog>().All, sp.GetServices<PlacedActivity>());
}
