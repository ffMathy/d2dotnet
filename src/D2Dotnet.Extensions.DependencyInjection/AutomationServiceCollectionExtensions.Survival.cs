using Wolverine;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Game;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 69 (step 21) of the architecture's migration: the potions, the upkeep, the retreat, the town portals, the death and the
// session, as the SampleBot's Bot.Survival.cs, Bot.SurvivalCheck.cs, Bot.Portals.cs and Bot.Session.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    private static IServiceCollection AddSurvivalAndSession(this IServiceCollection services)
    {
        // The potions drunk (belt or inventory), and when each kind was last; the belt refilled from the inventory, on the way
        // when no monster is near and in town.
        services.TryAddSingleton(sp => new PotionDrinker(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.ReadKeys(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(),
            sp.Get<GameUi>()));
        services.TryAddSingleton(sp => new BeltRefiller(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.ReadKeys(), sp.Get<IGameClock>(), sp.Get<InventoryPanel>(),
            sp.Get<GameUi>(), sp.Get<IRestockPlan>(), sp.ReadCharacter(), sp.Get<MonsterQueries>(), sp.Failed(), sp.Log<BeltRefiller>()) { Threats = sp.Get<IThreatAssessment>(), CloseShop = ct => sp.Get<INpcDialogOpener>().CloseDialogAsync(ct) });
        services.TryAddRole<IBeltRefill, BeltRefiller>();

        // The survival check: the policy's decision, acted on, over the context read at each check.
        services.TryAddSingleton(sp => new SurvivalContextReader(sp.Get<GameReader>(), sp.Get<RetreatOptions>(), sp.Get<CurrentGame>().ProfileOf, sp.Get<IActMap>(),
            sp.Get<Retreat>(), sp.Get<FieldMode>(), sp.Get<TownPortalService>(), sp.Get<MonsterQueries>(), sp.Get<IRestockPlan>())
            { Logger = sp.Log<SurvivalContextReader>(), Threats = sp.Get<IThreatAssessment>(), HeldUp = sp.Get<HeldUpWatch>(), SafeLanding = SafeLandingOf(sp), SkillMana = sp.Get<SkillMana>(), Weapons = sp.Get<WeaponSkills>(), Hurts = (player, skill, monster) => sp.Get<SkillTableAttack>().SkillHurts(player, skill, monster) });
        services.TryAddSingleton(sp => new SurvivalCheck(sp.Get<ISurvivalPolicy>(), sp.Get<PotionDrinker>(), sp.Get<VitalsHistory>(), sp.Get<SurvivalContextReader>(),
            sp.ReadCharacter(), sp.Get<MonsterQueries>(), sp.Get<SceneDescriber>(), sp.Get<ProofTrail>(), sp.Get<IGameClock>(), sp.Log<SurvivalCheck>()) { Threats = sp.Get<IThreatAssessment>(), Movement = new(() => sp.Get<IMovement>()), FightLostByLeaving = FightLostByLeavingOf(sp), DrivenOutOf = area => sp.Get<PortalTracker>().DrivenOutOf(area) });
        // Their life looked at on a thread of its own while the bot's flow is busy without a beat (a path searched): started with the
        // other watchers (.claude/rules/flow-and-interrupts.md).
        services.TryAddEnumerable(ServiceDescriptor.Singleton<GameWatcher, SurvivalWatch>(sp => new SurvivalWatch(new Lazy<SurvivalCheck>(sp.Get<SurvivalCheck>),
            sp.Get<Heartbeat>(), sp.Get<GameReader>(), new Lazy<InstrumentedGameInput?>(() => sp.GetService<IGameInput>() as InstrumentedGameInput), sp.Get<IGameClock>(),
            sp.Log<SurvivalWatch>())));

        // The upkeep at each step (the repairs, the mercenary kept alive with their belt's potions, the survival check) and the
        // mana top-up.
        services.TryAddSingleton(sp =>
        {
            var proof = sp.Get<ProofTrail>();
            return new MercenaryTender(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.ReadKeys(), sp.Get<IGameClock>(), sp.Get<MercenaryState>(), sp.Get<MonsterQueries>(),
                moment => proof.Proof(moment), sp.Get<IRestockPlan>(), sp.Log<MercenaryTender>());
        });
        services.TryAddSingleton(sp => new MercenarySaver(sp.Get<GameReader>(), sp.Get<MonsterQueries>(), sp.Get<IGameClock>().Time));
        services.TryAddSingleton(sp => new FieldUpkeep(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IActivityReporter>(), sp.Get<TownTripCheck>(), sp.Get<MercenaryTender>(),
            sp.Get<MonsterQueries>(), sp.Get<SurvivalCheck>(), sp.Get<PotionDrinker>(), sp.Get<IMessageBus>(), sp.ReadCharacter(), sp.Log<FieldUpkeep>())
        {
            Threats = sp.Get<IThreatAssessment>(),
            Hazards = sp.Get<HazardService>,
            Throws = () => sp.Get<GearWearer>() is var gear && gear.ThrowsLeft() is var left && left < WeaponSkills.AmmunitionLow ? (left, gear.SpareThrowsWorthTaking()) : (1, false),
        });
        services.TryAddRole<IFieldUpkeep, FieldUpkeep>();
        services.TryAddRole<IManaTopUp, FieldUpkeep>();
        services.TryAddSingleton<IHopRest>(sp => new HopRest(sp.Get<HeartbeatPlayer>().Player, sp.Get<MonsterQueries>(), sp.Get<SkillMana>(), sp.Get<GameReader>(),
            sp.Get<PotionDrinker>(), sp.Get<IFieldUpkeep>(), sp.Get<IActMap>(), sp.Get<FieldMode>(), sp.Get<IGameClock>(), sp.Log<HopRest>(), sp.Get<IBeltRefill>())
        {
            Threats = sp.Get<IThreatAssessment>(),
            BeforeHopInClearing = ct => sp.Get<TownPortalService>().BringPortalAlongAsync(ct),
        });

        // The retreat to town, and the areas it avoids (the portal home and the healing are commands, HealInTown's handler
        // taking what it needs).
        services.TryAddSingleton(sp => new Retreat(sp.Get<RetreatOptions>(), sp.Get<IGameClock>(), sp.ReadCharacter(), sp.Get<IMessageBus>(), sp.Late<ITraveler>(),
            sp.Log<Retreat>())
        {
            Steps = sp.Get<StepScope>(),
            BossLevel = () => sp.Get<PortalTracker>().BossLevel,
            WasDrivenOutOf = area => sp.Get<PortalTracker>().ComesAlong(area),
            // (A rare rune still on the ground: they come back for it once healed.)
            Leaving = area => sp.Get<D2Dotnet.Automation.Quests.OwedLoot>().OweRune(area, sp.Get<GameReader>().ReadInventory().Items),
        });

        // The trips to town a find or their gear starts (to sell, for repairs).
        services.TryAddSingleton(sp => new TownTripCheck(sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<IWalkState>(), sp.Get<FieldMode>(),
            sp.Late<IRepairBudget>(), sp.Get<GameReader>(), sp.Get<ITownPortalTrips>(), sp.Get<IMessageBus>(), sp.Get<IGameClock>(), sp.Log<TownTripCheck>())
        { Steps = sp.Get<StepScope>(),
            FightLostByLeaving = FightLostByLeavingOf(sp),
            BossLevels = sp.Get<RetreatOptions>().HitAndRunAreas.ToHashSet(),
            PortalBeside = () => sp.Get<TownPortalService>().OwnPortalHere(sp.Get<HeartbeatPlayer>().Player(), 12) is not null,
            ThrowsCarried = () => sp.Get<GearWearer>().ThrowsCarried(),
            PortalComesAlong = area => sp.Get<PortalTracker>().ComesAlong(area),
            OutOfThrows = () => sp.Get<GearWearer>() is var gear && gear.ThrowsLeft() <= 0 && gear.SpareThrows() is null,
            Selling = sp.Get<SellPolicy>(),
            Wishes = sp.Get<IWishList>(),
            CanPark = item => sp.Get<StashService>().CanPark(item),
            Hunted = rune => sp.Get<RunewordPlanner>().IsHunted(rune),
            Beset = () => sp.Get<TownPortalService>().BesetHere(),
            BossWaits = () => sp.Get<D2Dotnet.Automation.Goals.GameWorthKeeping>().BossWaits,
            BringBackMercenary = () => sp.Get<MercenaryService>().BringBackOnTheWay(),
            Profile = () => sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>().For(sp.Get<HeartbeatPlayer>().Player().Class),
        });

        // Town portals: home by one, one left standing for a boss, back through the one the character came home by.
        services.TryAddSingleton(sp => new TownPortalService(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IAreaTransitionWaiter>(), sp.Get<ISkillCaster>(),
            sp.Get<InventoryPanel>(), sp.Get<GameUi>(), sp.Get<IActivityReporter>(), sp.Get<PortalTracker>(), sp.Get<ArrivalOptions>(), sp.Get<Retreat>(), sp.Get<IMovement>(),
            new TownPortalRoles(sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<IUnitClicks>(), sp.Late<IFieldUpkeep>(), sp.Get<ICursorClearer>(),
                sp.Get<PanelCloser>(), sp.Get<MonsterQueries>(), sp.Get<IPlayerGrid>(), sp.Get<HazardService>(), sp.Late<TeleportMobility>(),
                sp.Get<IScreenAim>(), sp.Get<ProofTrail>()) { Bus = sp.Get<IMessageBus>(), Reaches = (from, to) => sp.Get<TeleportPlanner>().Reaches(from, to), Threats = sp.Get<IThreatAssessment>(),
                    ReachOf = m => sp.Get<IActMap>().KnownAct?.Difficulty is var known && sp.Get<D2Dotnet.Data.GameDatabase>() is var data
                        && sp.Get<D2Dotnet.Data.MonsterStrength>().Of(m.Class, known ?? Difficulty.Normal, data.Levels.Find(sp.Get<HeartbeatPlayer>().Player().Area)?.MonsterLevelIn(known ?? Difficulty.Normal) ?? 0, m.Type) is { } might ? might.Reach : 0,
                    FightsBesideBosses = () => sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>().For(sp.Get<HeartbeatPlayer>().Player().Class).AsPlayed(sp.Get<HeartbeatPlayer>().Player()).Style.Kind is D2Dotnet.Automation.Characters.CombatKind.Melee or D2Dotnet.Automation.Characters.CombatKind.Stationary,
                    OutOfSight = OutOfSightOf(sp),
                    HopWithStaff = HopWithStaff(sp),
                    TrapsFirst = new TrapsAtWork(sp.Get<GameReader>(), sp.Get<SkillMana>(), sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>()) { Grid = sp.Get<IPlayerGrid>() }.NoneYet,
                    Ready = ct => ReadyToLeaveTownAsync(sp, ct),
                    LandedClear = () => sp.Get<PotionDrinker>().LandedClear(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime),
                    StunCrowd = ct => sp.Get<D2Dotnet.Automation.Combat.StunTheCrowd>().HoldAsync(sp.Get<HeartbeatPlayer>().Player(), ct),
                    BlindCrowd = async ct => await sp.Get<D2Dotnet.Automation.Combat.BlindTheCrowd>().BlindAsync(sp.Get<HeartbeatPlayer>().Player(), goingOn: true, ct).ConfigureAwait(false),
                    HoldBoss = (player, boss, cancellationToken) => sp.Get<D2Dotnet.Automation.Combat.SummonAtTheBoss>().HoldAsync(player, boss, sp.Get<IPlayerGrid>().GridHere(), sp.Get<D2Dotnet.Data.GameDatabase>().Localization[boss.Class] ?? "the boss", cancellationToken),
                    LeftByWaypoint = area => sp.Get<D2Dotnet.Automation.Navigation.WaypointTraveler>().WaypointTowards(area)?.Left,
                    WaypointNear = area => sp.Get<IActMap>().Act is var act && sp.Get<IWaypointRegistry>() is var known
                        && known.WaypointsOf(act.Act).Any(w => known.Has(sp.Get<HeartbeatPlayer>().Player(), w) && (w == area || act.FindRoute(w, area)?.Count <= TownPortalRoles.WaypointNearBy)),
                    Rejuvenated = () => sp.Get<PotionDrinker>().RejuvenatedOfLate(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime),
                    NothingBetween = area => sp.Get<IActMap>().Act is var act && sp.Get<IWaypointRegistry>() is var known
                        && (act.Levels.Any(l => l.Id.IsTown() && act.FindRoute(l.Id, area)?.Count <= 1)
                            || known.WaypointsOf(act.Act).Any(w => w == area && known.Has(sp.Get<HeartbeatPlayer>().Player(), w))) },
            sp.Log<TownPortalService>()) { Steps = sp.Get<StepScope>() });
        services.TryAddRole<ITownPortalTrips, TownPortalService>();
        services.TryAddRole<ITownPortalHere, TownPortalService>();

        // Their corpse: where it lies, the gear remembered, the check after a pickup; the pickup itself; a death: back to
        // life, a new game for the corpse, the corpse picked up.
        services.TryAddSingleton(sp => new CorpseRecovery(sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Late<ICorpsePickup>(), sp.Get<ProofTrail>(),
            sp.Log<CorpseRecovery>()) { Deaths = sp.Get<DeathGuard>() });
        services.TryAddSingleton(sp => new CorpsePickup(sp.Get<GameReader>(), sp.Get<WorldGrid>(), sp.ReadCharacter(), sp.Get<ISkillSelection>(), sp.Get<IMessageBus>(), sp.Get<IStraightWalk>(),
            sp.Get<IGameClock>(), sp.Get<IUnitClicks>(), sp.Get<CorpseRecovery>(), sp.Failed(), sp.Log<CorpsePickup>()) { Caster = sp.Get<ISkillCaster>() });
        services.TryAddRole<ICorpsePickup, CorpsePickup>();
        services.TryAddSingleton(sp => new DeathRecovery(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<IAreaTransitionWaiter>(), sp.Get<DeathGuard>(),
            sp.Get<CorpseRecovery>(), sp.Get<INewGames>, sp.ReadCharacter(), sp.Late<ITraveler>(), sp.Get<IMessageBus>(), sp.Get<SceneDescriber>(), sp.Get<IScreenshots>(),
            sp.Get<ProofTrail>(), sp.Log<DeathRecovery>()) { Steps = sp.Get<StepScope>() });

        // Getting into a game (the title screen, the offline character, Play and the difficulty), and the one new-game path:
        // Save and Exit, Play, and around it the handlers below.
        services.TryAddSingleton(sp =>
        {
            var screenshots = sp.Get<IScreenshots>();
            return new GameEntry(sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IClientArea>(), sp.Get<IGameClock>(), sp.Get<ChosenDifficulties>(),
                reason => screenshots.Screenshot(reason), sp.Log<GameEntry>());
        });
        services.TryAddSingleton(LifecycleHandlers);
        services.TryAddSingleton(sp =>
        {
            var proof = sp.Get<ProofTrail>();
            return new GameSessionManager(sp.Get<GameEntry>(), sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<IAreaTransitionWaiter>(),
                sp.Get<DeathRecovery>(), sp.Late<INpcDialogOpener>(), sp.Get<IReadOnlyList<IGameLifecycleHandler>>(), sp.Get<PanelCloser>(), sp.Get<IMessageBus>(),
                moment => proof.Proof(moment), sp.Log<GameSessionManager>())
            {
                Steps = sp.Get<StepScope>(),
                StillLeavingForLife = () => sp.Get<GameReader>().ReadMainPlayer() is not { } character || sp.Get<SurvivalCheck>().StillLeaving(character),
            };
        });
        services.TryAddRole<INewGames, GameSessionManager>();
        return services;
    }

    // What is done around a new game, by their order: the new game's scope opened first (-100, the GameScopeOnEntry over the
    // CurrentGame); the portal of the old game forgotten (0: the PortalTracker), and everything kept by unit id with it (0: the
    // items refused, left lying, to be sold, the chests used, the monsters given up on), as a unit id of the old game is another
    // unit in the new one; the skill keys bound again
    // (100: the SkillKeyBinder), their corpse picked up (200).
    private static IReadOnlyList<IGameLifecycleHandler> LifecycleHandlers(IServiceProvider sp) =>
    [
        new GameScopeOnEntry(sp.Get<CurrentGame>()),
        sp.Get<PortalTracker>(),
        sp.Get<MercenaryService>(),
        sp.Get<RunewordPlanner>(),
        sp.Get<OutfitPlanner>(),
        sp.Get<SellPolicy>(),
        sp.Get<WishList>(),
        new OldGameForgotten(sp),
        sp.Get<SkillKeyBinder>(),
        new CorpsePickupHandler(sp.Get<CorpseRecovery>(), sp.Get<GameReader>(), sp.Late<ITraveler>(), sp.Log<CorpsePickupHandler>()),
    ];

    // Whether going to town now would undo the fight: the Ancients awake, and none left that the character cannot hurt.
    private static Func<bool> FightLostByLeavingOf(IServiceProvider sp) => () => sp.Get<HeartbeatPlayer>().Player() is var player
        && D2Dotnet.Automation.Quests.Act5.AncientsTactic.FightLostByLeaving(player, sp.Get<GameReader>().ReadMonsters(), m => sp.Get<MonsterQueries>().IsImmune(player, m));

    // Where a blink (of two at most) takes them clear of them all: for a class with one, their Teleport's cast reaching it, out of
    // the fire on the ground (the hop away of the survival policy).
    private static Func<MainPlayer, IReadOnlyList<Monster>, Point?> SafeLandingOf(IServiceProvider sp) => (character, enemies) =>
    {
        if (!sp.Get<IMovement>().Can(MobilityKind.Blink, new MoveContext(character, Fleeing: true)))
            return null;
        var (fire, casts) = (sp.Get<HazardService>().GroundFire(), sp.Get<TeleportPlanner>());
        return OutOfThePack.SafeLanding(sp.Get<IPlayerGrid>().GridHere(), character.Position, [.. enemies.Select(m => m.Position)],
            p => casts.Reaches(character.Position, p) && !HazardService.InFire(p, fire),
            [.. enemies.Where(m => sp.Get<Shooters>().Shoots(m, character.Area)).Select(m => m.Position)],
            p => sp.Get<WalkedGround>().Since(character.Area, p));
    };

    // Out of the line of several that shoot, by a hop, for one who fights from afar; one who fights at arm's length goes at them.
    private static Func<MainPlayer, Point?> OutOfSightOf(IServiceProvider sp) => character =>
    {
        if (!ForCombatKinds.RangedKinds.Contains(sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>().For(character).Style.Kind) || !sp.Get<IMovement>().Can(MobilityKind.Blink, new MoveContext(character)))
            return null;
        var (fire, casts) = (sp.Get<HazardService>().GroundFire(), sp.Get<TeleportPlanner>());
        return TakeCover.OutOfSight(character, sp.Get<IPlayerGrid>().GridHere(), sp.Get<MonsterQueries>(), m => sp.Get<Shooters>().Shoots(m, character.Area),
            p => casts.Reaches(character.Position, p) && !HazardService.InFire(p, fire));
    };
}
