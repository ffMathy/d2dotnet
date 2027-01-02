using Wolverine;
using D2Dotnet.Automation.Steps.Routines;
using D2Dotnet.Automation.Build;
using D2Dotnet.Automation.Characters;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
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
using D2Dotnet.Data;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace D2Dotnet.Extensions.DependencyInjection;

// Stage 69 (step 21) of the architecture's migration: the movement, the walk, the travel, the objects and the NPCs, as the
// SampleBot's Bot.Teleport.cs, Bot.Walker.cs, Bot.Navigation.cs and Bot.Interaction.cs built them.
public static partial class AutomationServiceCollectionExtensions
{
    // Every hop's landing kept off fire, poison and storms (the hazards asked when it goes: they move them with these hops).
    private static Func<Point, Point, Point> ClearOfFire(IServiceProvider sp) =>
        (from, to) => sp.Get<HazardService>().ClearLanding(to, p => sp.Get<TeleportPlanner>().Reaches(from, p));

    // Whether a wall stops Teleport in the level they are in (Duriel's Lair). (Eight in a row went at the passage behind the chamber's wall
    // after Duriel's death, 5.2 s for nothing; run4206 02:09:12-02:09:21, 27 December 2026.)
    private static bool WallsStopTeleport(IServiceProvider sp) =>
        sp.Get<CachedGameState>().PlayerOrNull is { } character && sp.Get<GameDatabase>().Levels.Find(character.Area)?.WallsStopTeleport == true;

    // Whether the character's traps do next to nothing to a monster, so that only an attack kept in reserve hurts it.
    private static Func<MainPlayer, Monster, bool> LittleHurt(IServiceProvider sp) => (me, m) =>
        TrapPlacement.SkillFrom(sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>().For(me).Skills.Attacks,
            s => me.Skills.TryGetValue(s, out var points) && points.Learned > 0) is { } trap && TrapPlacement.DoesNothingTo(sp.Get<MonsterQueries>(), me, m, trap);

    // A hop goes at the ground, whatever is under the cursor (no targeter registered: waited off).
    private static Func<IDisposable?> HoverNone(IServiceProvider sp) => () => sp.GetService<IUnitTargeter>()?.HoldNone();

    // And not at the unit an attack or a click it came in the middle of holds.
    private static Func<bool> UnitHeld(IServiceProvider sp) => () => sp.GetService<IUnitTargeter>()?.Holds == true;

    private static IServiceCollection AddMovementAndNavigation(this IServiceCollection services)
    {
        // Whether the character has the mana for a skill, and what it costs.
        services.TryAddSingleton(sp => new SkillMana(sp.Get<GameDatabase>(), sp.Get<IReadOnlyList<IMobility>>, sp.Get<CurrentGame>().ProfileOf));

        // Where their last blink set them down, for what follows a landing up.
        services.TryAddSingleton(sp => new BlinkLandings(sp.Get<IGameClock>().Time));
        // Teleport: the cast, each hop of a trip timed.
        services.TryAddSingleton(sp => new TeleportMobility(sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(), sp.Get<SkillKeyBinder>(), sp.Get<IScreenAim>(),
            sp.Get<AreaArrivalGuard>(), sp.Get<ISkillCaster>(), sp.Get<IGameInput>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<CastTiming>(),
            sp.Log<TeleportMobility>()) { WayOpen = (from, to) => !WallsStopTeleport(sp) || (sp.Get<IPlayerGrid>().KnownGrid ?? sp.Get<IPlayerGrid>().GridHere()).IsLineClear(from, to), HoverNone = HoverNone(sp), UnitHeld = UnitHeld(sp), Cooldowns = sp.Get<SkillCooldowns>().CooldownOf, Casts = sp.Get<SkillCooldowns>(), ClearLanding = ClearOfFire(sp), Landings = sp.Get<BlinkLandings>(), BeforeHop = BlastAhead(sp) });
        // On foot: along a path, or straight at a spot.
        services.TryAddSingleton(sp => new WalkMobility(sp.Get<HeartbeatPlayer>(), sp.Get<IScreenAim>(), sp.Get<IPlayerGrid>(), sp.Get<MonsterQueries>(),
            sp.Late<Walker>(), sp.Late<IFieldUpkeep>(), sp.Get<AreaArrivalGuard>(), sp.Get<IStallWatch>(), sp.Get<PanelCloser>(), sp.Get<IGameInput>(), sp.ReadKeys(),
            sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IActivityReporter>(), sp.Log<WalkMobility>())
            { Steps = sp.Get<StepScope>(), ClearTheWay = (way, cleared, cancellationToken) => sp.Get<WayClearer>().TryClearAsync(way, cleared, cancellationToken),
              ThrowBack = (who, ct) => sp.Get<D2Dotnet.Automation.Combat.PushAside>().TryAsync(sp.Get<HeartbeatPlayer>().Player(), who, ct) });
        // What gives way when used (a barrel, an urn), got out of a walk's way.
        services.TryAddSingleton(sp => new WayClearer(sp.Get<HeartbeatPlayer>(), sp.Get<GameReader>(), sp.Get<IMessageBus>(),
            id => sp.Get<GameDatabase>().Objects.Find(id)?.GivesWayWhenUsed == true, sp.Log<WayClearer>()));
        services.TryAddRole<IStraightWalk, WalkMobility>();
        // Leap (stage 46): a Barbarian's jump, out of a danger and when a walk did not get them there; unused by a class
        // without the skill.
        services.TryAddSingleton(sp => new LeapMobility(sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(), sp.Get<SkillKeyBinder>(), sp.Get<IScreenAim>(),
            sp.Get<AreaArrivalGuard>(), sp.Get<IPlayerGrid>(), sp.Get<ISkillCaster>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Log<LeapMobility>())
        {
            Hovered = sp.Get<GameReader>().ReadHover,
            HoverNone = HoverNone(sp), UnitHeld = UnitHeld(sp),
            Landings = sp.Get<BlinkLandings>(),
            BeforeHop = BlastAhead(sp),
            ClearLanding = (from, to) => sp.Get<HazardService>().ClearLanding(to, p => p.DistanceTo(from) <= to.DistanceTo(from) && sp.Get<IPlayerGrid>().GridHere().IsWalkClear(from, p)),
        });
        // Blade Warp (stage 50): a Warlock's blink from 18, with a melee weapon in their hand; unused by a class without the
        // skill.
        services.TryAddSingleton(sp => new BladeWarpMobility(sp.Get<HeartbeatPlayer>(), sp.Get<SkillMana>(), sp.Get<SkillKeyBinder>(), sp.Get<IScreenAim>(),
            sp.Get<AreaArrivalGuard>(), sp.Get<ISkillCaster>(), sp.Get<IGameInput>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<CastTiming>(),
            sp.Get<WeaponSkills>().CanCast, sp.Log<BladeWarpMobility>()) { WayOpen = (from, to) => (sp.Get<IPlayerGrid>().KnownGrid ?? sp.Get<IPlayerGrid>().GridHere()).IsLineClear(from, to), HoverNone = HoverNone(sp), UnitHeld = UnitHeld(sp), Cooldowns = sp.Get<SkillCooldowns>().CooldownOf, Casts = sp.Get<SkillCooldowns>(), ClearLanding = ClearOfFire(sp), Landings = sp.Get<BlinkLandings>(), BeforeHop = BlastAhead(sp),
                FlightTime = (skill, distance) => sp.Get<CastReach>().FlightTime(skill, distance) });
        // Their ways of moving (stage 41: the one list the movement, the hidden wall's handler and the keys bound read):
        // Teleport and the walk; since stage 46 Leap too (a Barbarian's: none can use it without the skill, and a skill the character
        // does not have is skipped when the keys are bound); since stage 50 Blade Warp (a Warlock's, the same).
        services.TryAddSingleton<IReadOnlyList<IMobility>>(sp => [sp.Get<TeleportMobility>(), sp.Get<BladeWarpMobility>(), sp.Get<LeapMobility>(), sp.Get<WalkMobility>()]);
        // Moves with the best usable mobility: a teleport, else a walk.
        services.TryAddSingleton(sp => new DefaultMovement(sp.Get<HeartbeatPlayer>(), sp.Get<IReadOnlyList<IMobility>>())
        {
            Steps = sp.Get<StepScope>(),
            // (Only the survival policy's own hop was noted: out of a pack at 88 % to 59 %, 14 from the nearest, and to town in the same second for
            // the 162 a second lost before it; run4030 22:06:31, 24 December 2026.)
            Fled = () =>
            {
                if (!sp.Get<MonsterQueries>().Enemies(sp.Get<HeartbeatPlayer>().Player().Position, OutOfThePack.Close).Any())
                    sp.Get<PotionDrinker>().HoppedAway(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime);
            },
        });
        services.TryAddRole<IMovement, DefaultMovement>();

        // What the character is doing on their feet, for the threats on the way and the clear (step 9).
        services.TryAddSingleton<IWalkState>(sp => new WalkState(sp.Late<Traveler>(), sp.Late<Retreat>(), sp.Late<Walker>()));
        services.TryAddRole<ISpotDescriber, SpotDescriber>();

        // The walk along the level's paths, with its chores at each step: the interjections in their order (the oncoming
        // threat, the buffs, healing up after a blast, a potion on the way, the pick-up, the chests and shrines, the belt, a new level's points, a mercenary who died, healing potions running out), and the blinks it hops with, the first the character can
        // use (Teleport, then Blade Warp).
        services.TryAddSingleton(sp => new Walker(sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<PanelCloser>(), sp.Get<GameReader>(),
            sp.Get<IGameClock>(), sp.Get<IActivityReporter>(), sp.Get<TeleportPlanner>(), sp.Get<TeleportMobility>(), sp.Get<WalkMobility>(),
            new InterjectionRunner([
                new PortalAlongInterjection(area => sp.Get<PortalTracker>().ComesAlong(area), async ct =>
                    {
                        await sp.Get<TownPortalService>().BringPortalAlongAsync(ct).ConfigureAwait(false);
                        await sp.Get<TownPortalService>().MeetAtPortalAsync(ct).ConfigureAwait(false);
                    }, sp.Get<HeartbeatPlayer>(), sp.Get<IWalkState>()),
                new TrapsAheadInterjection(sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<SkillMana>(), sp.Get<SkillCast>(), sp.Get<ICharacterProfileProvider>(),
                    sp.Get<IPlayerGrid>(), sp.Get<IGameClock>(), sp.Get<PortalTracker>().ComesAlong, sp.Log<TrapsAheadInterjection>())
                    { Steps = sp.Get<StepScope>(), Reach = trap => TrapPlacement.Reach(sp.Get<GameDatabase>(), trap),
                        WayOut = ct => sp.Get<TownPortalService>().BringPortalIntoFightAsync(ct) },
                new OncomingThreatInterjection(sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<ThreatTracker>(), sp.Get<TargetBlacklist>(),
                    sp.Get<IWalkState>(), sp.Get<IMessageBus>(), sp.Get<IGameClock>(), sp.Log<OncomingThreatInterjection>(), sp.Get<FightLeave>()) { Steps = sp.Get<StepScope>(), Engagement = sp.Get<Engagement>(), Doors = sp.Get<DoorService>() },
                new BuffInterjection(sp.Get<IBuffStrategy>(), sp.Get<ISummonStrategy>(), sp.Get<HeartbeatPlayer>(), sp.Get<IGameClock>(), sp.Log<BuffInterjection>()) { Steps = sp.Get<StepScope>() },
                new BlastRestInterjection(() => sp.Get<SurvivalContextReader>().LastBlast, player => DrinkToSpare(sp, player), sp.Get<HeartbeatPlayer>(),
                    sp.Get<MonsterQueries>(), sp.Get<IWalkState>(), sp.Get<IGameClock>(), sp.Log<BlastRestInterjection>()) { Steps = sp.Get<StepScope>(), BodiesAbout = player => sp.Get<HazardService>().BodiesToBlowUp(player) },
                DrinkingAlong(sp, kept: 4, DrinkAlongInterjection.Below),
                new LootInterjection(sp.Late<INearbyLoot>(), sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), sp.Log<LootInterjection>()) { Steps = sp.Get<StepScope>(), Doors = sp.Get<DoorService>() },
                new ShrineAndChestInterjection(sp.Late<INearbyObjects>(), sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), sp.Log<ShrineAndChestInterjection>()) { Steps = sp.Get<StepScope>(), Doors = sp.Get<DoorService>() },
                new BeltRefillInterjection(sp.Get<IBeltRefill>(), sp.Get<IActivityReporter>(), sp.Get<IGameClock>(), sp.Log<BeltRefillInterjection>()) { Steps = sp.Get<StepScope>() },
                new PointSpendInterjection(sp.Late<IPointSpender>(), sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IGameClock>(), sp.Log<PointSpendInterjection>()) { Steps = sp.Get<StepScope>() },
                new TownErrandInterjection(() => sp.Get<PortalTracker>().Area is null && !sp.Get<RetreatOptions>().HitAndRunAreas.Contains(sp.Get<HeartbeatPlayer>().Player().Area)
                        && sp.Get<ITownPortalTrips>().ScrollsCarried() > 0 && sp.Get<MercenaryService>().WorthATripOnTheWay(),
                    ct => sp.Get<TownTripCheck>().MercenaryTripAsync(ct), sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IWalkState>()) { Steps = sp.Get<StepScope>() },
                new TownErrandInterjection(() => sp.Get<PortalTracker>().Area is null && sp.Get<TownTripCheck>().WantsPotionTrip(),
                    ct => sp.Get<TownTripCheck>().PotionTripAsync(ct), sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IWalkState>()) { Steps = sp.Get<StepScope>(), For = "healing potions", QuietNow = sp.Get<TownTripCheck>().QuietForPotions },
                new TownErrandInterjection(() => sp.Get<PortalTracker>().Area is null && sp.Get<TownTripCheck>().WantsCurseTrip(),
                    ct => sp.Get<TownTripCheck>().CurseTripAsync(ct), sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IWalkState>()) { Steps = sp.Get<StepScope>(), For = "the healer to lift a curse" },
                new TownErrandInterjection(() => sp.Get<PortalTracker>().Area is null && sp.Get<TownTripCheck>().WantsThrowsTrip(),
                    ct => sp.Get<TownTripCheck>().ThrowsTripAsync(ct), sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IWalkState>()) { Steps = sp.Get<StepScope>(), For = "more to throw" },
                new TownErrandInterjection(() => sp.Get<PortalTracker>().Area is null && sp.Get<TownTripCheck>().WantsScrollsTrip(),
                    ct => sp.Get<TownTripCheck>().ScrollsTripAsync(ct), sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IWalkState>()) { Steps = sp.Get<StepScope>(), For = "town portal scrolls" },
            ]),
            sp.Get<DoorService>(), NewStuckChain(sp),
            new WalkerRoles(sp.Get<ISpotDescriber>(), sp.Get<ICursorClearer>(), sp.Late<LevelExplorer>(), sp.Get<IWalkState>(), sp.Late<IMovement>(),
                sp.Get<TargetBlacklist>(), sp.Get<ThreatTracker>(), sp.Get<IMessageBus>(), sp.Late<IPackOpener>(), sp.Get<FieldMode>(), sp.Late<IHopRest>()),
            sp.Log<Walker>(), [sp.Get<TeleportMobility>(), sp.Get<BladeWarpMobility>()])
        {
            Steps = sp.Get<StepScope>(),
            Costs = character => sp.Get<HazardService>().Costs(character),
            Memory = sp.Get<NavigationMemory>(),
            LeadOff = sp.Late<LeadOff>(),
            Engagement = sp.Get<Engagement>(),
            HopIsDear = (character, hop) => sp.Get<SkillMana>().IsDearHop(character, hop),
            Leap = sp.Get<LeapMobility>(),
            BringBack = () => sp.Get<D2Dotnet.Automation.Town.MercenaryService>().BringBackForTheWay(),
        });
        services.TryAddRole<IWalker, Walker>();

        // The closed doors on their way.
        services.TryAddSingleton(sp => new DoorService(sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<IMessageBus>(), sp.Get<GameReader>(),
            sp.Get<IGameClock>(), sp.Log<DoorService>()) { Steps = sp.Get<StepScope>(), Data = sp.Get<GameDatabase>() });

        // The waits between areas, the waypoints the character has and the cinematics skipped, under the roles that ask them.
        services.TryAddRole<IAreaTransitionWaiter, AreaTransitionWaiter>();
        services.TryAddRole<IWaypointRegistry, WaypointRegistry>();
        services.TryAddRole<ICinematics, Cinematics>();
        // The levels behind a boss, and those the character was driven out of, run through. (One who hops passes what stands in them as it is.)
        services.TryAddSingleton(sp => new RunPast(sp.Get<HeartbeatPlayer>(), sp.Get<IMessageBus>(),
            player => sp.Get<PortalTracker>().IsRunThrough(player.Area) && !sp.Get<IMovement>().Can(MobilityKind.Blink),
            ct => sp.Get<TownPortalService>().BringPortalAlongAsync(ct), sp.Log<RunPast>())
            { ForGood = player => sp.Get<PortalTracker>() is var past && past.ComesAlong(player.Area) && !past.IsFoughtThrough(player.Area) && !sp.Get<IMovement>().Can(MobilityKind.Blink),
                Monsters = sp.Get<MonsterQueries>(), BlowsUp = sp.Get<MonsterQueries>().ExplodesOnDeath, Threats = sp.Get<IThreatAssessment>(), Way = () => sp.Get<WalkMobility>().Route,
                Hops = () => sp.Get<IMovement>().Can(MobilityKind.Blink), Protect = ct => ProtectAsync(sp, ct), HoldAura = ct => sp.Get<IBuffStrategy>().KeepUpAsync(RunMoment(sp), ct), DrinkAlong = DrinkingAlong(sp, kept: 1, DrinkAlongInterjection.BelowOnARun).DrinkIfDue, ToTownFor = ct => sp.Get<TownTripCheck>().ScrollsTripAsync(ct),
                ReadyToFight = ct => sp.Get<IBuffStrategy>().KeepUpAsync(BuffMoment.Lapsed, ct),
                ArmourDue = me => sp.Get<FightBuffs>().IsArmourDue(me), RenewArmour = ct => sp.Get<FightBuffs>().RenewArmourAsync(sp.Get<HeartbeatPlayer>().Player(), ct),
                LittleHurt = LittleHurt(sp), GivenUp = m => sp.Get<TargetBlacklist>().GivenUp(m.Id) || sp.Get<TargetBlacklist>().WasInVain(m.Id), Leave = sp.Get<D2Dotnet.Automation.Combat.FightLeave>(),
                SeesNothing = (me, m) => sp.Get<D2Dotnet.Automation.Characters.ICharacterProfileProvider>().For(me).CrowdBlind is { } blind && m.States.Contains(blind.State),
                PortalAmongThem = ct => sp.Get<TownPortalService>().BringPortalIntoFightAsync(ct), PortalWaits = () => sp.Get<TownPortalService>().WaitsForRoom(),
                Begun = area => sp.Get<PortalTracker>().RunsPast(area), Hop = HopWithStaff(sp),
                // (One who blinks hops on from where they land.)
                RunOn = to =>
                {
                    if (!sp.Get<IMovement>().Can(MobilityKind.Blink))
                        sp.Get<WalkMobility>().RunOn(to);
                },
                HopToSpare = () => sp.Get<D2Dotnet.Automation.Combat.WeaponSwapCast>().HasToSpare(SkillId.Teleport),
                ThrowBack = (who, ct) => sp.Get<D2Dotnet.Automation.Combat.PushAside>().TryAsync(sp.Get<HeartbeatPlayer>().Player(), who, ct),
                Refresh = async ct => RunPast.IsTiring(sp.Get<HeartbeatPlayer>().Player())
                    && await sp.Get<PotionDrinker>().DrinkAsync(PotionType.Stamina, ct).ConfigureAwait(false),
                BlindedSoon = (me, pack) => sp.Get<D2Dotnet.Automation.Combat.BlindTheCrowd>().IsWantedSoon(me, pack),
                SeenByACrowd = () => sp.Get<D2Dotnet.Automation.Combat.BlindTheCrowd>().IsWanted(sp.Get<HeartbeatPlayer>().Player(), goingOn: true),
                Blind = async ct => await sp.Get<D2Dotnet.Automation.Combat.BlindTheCrowd>().BlindAsync(sp.Get<HeartbeatPlayer>().Player(), goingOn: true, ct).ConfigureAwait(false),
                MercenaryLives = () => sp.Get<GameReader>().ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0) });
        // The waypoints: activated on the way, taken towards where the character goes.
        services.TryAddSingleton(sp => new WaypointTraveler(sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<PanelCloser>(), sp.Get<IActMap>(), sp.Get<IWalkState>(),
            sp.Get<IMessageBus>(), sp.Late<INpcDialogOpener>(), sp.Get<ProofTrail>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Get<IWaypointMenu>(),
            sp.Get<IAreaTransitionWaiter>(), sp.Get<IWaypointRegistry>(), sp.Get<NavigationMemory>(), sp.Log<WaypointTraveler>())
            {
                Past = sp.Get<RunPast>(),
                Ready = ct => ReadyToLeaveTownAsync(sp, ct),
                Steps = sp.Get<StepScope>(), Reporter = sp.Get<IActivityReporter>(), Names = sp.Get<GameDatabase>().Localization,
            });
        services.TryAddRole<IWaypointActivation, WaypointTraveler>();

        // The journeys from level to level and act to act, by the first leg of a hop that takes them on.
        services.TryAddSingleton(sp => new Traveler(sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), [
            new HeldUpLeg(sp.Get<HeldUpWatch>(), sp.Get<IGameClock>(), sp.Get<IActivityReporter>(), sp.Log<HeldUpLeg>()),
            new CrossActLeg(sp.Get<GameDatabase>(), sp.Get<IActMap>(), sp.Get<WaypointTraveler>(), sp.Get<IAreaTransitionWaiter>(), sp.Log<CrossActLeg>()),
            new ArcaneSanctuaryLeg(sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<IActMap>(), sp.Get<IMessageBus>(), sp.Get<IAreaTransitionWaiter>()) { Waypoints = sp.Get<WaypointTraveler>() },
            new ActivatePassingWaypointLeg(sp.Get<IWaypointActivation>()),
            new TownPortalHomeLeg(sp.Get<IActMap>(), sp.Get<IWalkState>(), sp.Get<ITownPortalTrips>(), sp.Get<IMessageBus>(), sp.Log<TownPortalHomeLeg>()) { Waypoints = sp.Get<WaypointTraveler>() },
            new PortalBackLeg(sp.Get<IMessageBus>()),
            new WaypointShortcutLeg(sp.Get<WaypointTraveler>()),
            new RouteLeg(sp.Get<IActMap>(), sp.Get<SeamCrosser>(), sp.Get<WarpTraveler>(), sp.Get<NavigationMemory>(), sp.Get<ITownPortalTrips>(), sp.Get<IMessageBus>(), sp.Log<RouteLeg>())
            { Waypoints = sp.Get<WaypointTraveler>(), Ready = ct => ReadyToLeaveTownAsync(sp, ct) },
            new RedPortalLeg(sp.Get<HeartbeatPlayer>(), sp.Get<IMessageBus>(), sp.Get<GameReader>(), sp.Get<IAreaTransitionWaiter>(), sp.Log<RedPortalLeg>()),
            new NoRoutePortalHomeLeg(sp.Get<ITownPortalTrips>(), sp.Get<IMessageBus>(), sp.Log<NoRoutePortalHomeLeg>()),
            new WaypointHomeLeg(sp.Get<WaypointTraveler>()),
            new NewGameLeg(sp.Get<NewGameFallbackBudget>(), sp.Get<INewGames>(), sp.Log<NewGameLeg>()),
        ], sp.Late<IWalker>(), sp.Get<IPlayerGrid>()) { Steps = sp.Get<StepScope>(), Reporter = sp.Get<IActivityReporter>(), Names = sp.Get<GameDatabase>().Localization, Waypoints = sp.Get<IWaypointActivation>() });
        services.TryAddRole<ITraveler, Traveler>();

        // Before each attempt at a warp: a potion when needed, and the monsters close by fought.
        services.TryAddSingleton(sp => new AroundClearer(sp.Get<IWalkState>(), sp.Get<HeartbeatPlayer>(), sp.Late<IFieldUpkeep>(), sp.Get<MonsterQueries>(),
            sp.Get<IMessageBus>()) { Steps = sp.Get<StepScope>(), Engagement = sp.Get<Engagement>(), LeadOff = sp.Late<LeadOff>() });
        // The level warps (stairs, ladders, cave mouths), past what is in the way of them.
        services.TryAddSingleton(sp => new WarpTraveler(sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<AroundClearer>(), sp.Get<IUnitClicks>(), sp.Get<ProofTrail>(),
            sp.Get<IMessageBus>(), sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IAreaTransitionWaiter>(), sp.Get<IActivityReporter>(), [
                new LeverWarpObstacle(sp.Get<IMessageBus>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Log<LeverWarpObstacle>()),
                new CoverWarpObstacle(sp.Get<HeartbeatPlayer>(), sp.Get<IMessageBus>(), sp.Get<IUnitClicks>(), sp.Get<GameReader>(), sp.Get<GameDatabase>(),
                    sp.Get<IAreaTransitionWaiter>(), sp.Get<IPlayerGrid>(), sp.Get<IGameClock>(), sp.Log<CoverWarpObstacle>()),
                new StandingOnWarpObstacle(sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<IMessageBus>(), sp.Log<StandingOnWarpObstacle>()),
                new PortalOverWarpObstacle(sp.Get<GameReader>(), sp.Log<PortalOverWarpObstacle>()),
            ], sp.Log<WarpTraveler>()) { Steps = sp.Get<StepScope>(), Past = sp.Get<RunPast>() });
        // The walks over the borders between levels that touch.
        services.TryAddSingleton(sp => new SeamCrosser(sp.Get<HeartbeatPlayer>(), sp.Get<IActMap>(), sp.Get<IMessageBus>(), sp.Get<IAreaTransitionWaiter>(), sp.Log<SeamCrosser>()) { Steps = sp.Get<StepScope>(), Past = sp.Get<RunPast>() });
        // The exploring of a level, room by room.
        services.TryAddSingleton(sp => new LevelExplorer(sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IActMap>(), sp.Late<IMercenaryKindCheck>(),
            sp.Late<TownTripCheck>(), sp.Get<IMessageBus>(), sp.Get<IGameClock>(), sp.Log<LevelExplorer>())
        {
            Steps = sp.Get<StepScope>(),
            Field = sp.Get<FieldMode>(), Engagement = sp.Get<Engagement>(), Hunt = sp.Get<GoldHunt>(), LeftAlone = sp.Get<TargetBlacklist>().GivenUp, TakeUpAgain = sp.Get<TargetBlacklist>().TakeUpAgain,
            Reporter = sp.Get<IActivityReporter>(), Names = sp.Get<GameDatabase>().Localization, Memory = sp.Get<NavigationMemory>(),
        });
        services.TryAddRole<ILevelExplorer, LevelExplorer>();

        // The objects the character uses: walked up to and clicked through the game's memory.
        services.TryAddSingleton(sp => new ObjectInteractor(sp.Get<HeartbeatPlayer>(), sp.Get<IFieldUpkeep>(), sp.Get<IPlayerGrid>(), sp.Get<IActMap>(), sp.Get<IWalkState>(),
            sp.Get<IUnitClicks>(), sp.Get<ProofTrail>(), sp.Get<IMessageBus>(), sp.Get<GameReader>(), sp.Get<GameDatabase>(), sp.Get<IGameClock>(), sp.Log<ObjectInteractor>())
        { Steps = sp.Get<StepScope>(), Ready = ct => ReadyToLeaveTownAsync(sp, ct), Transitions = sp.Get<IAreaTransitionWaiter>(), Held = sp.Get<IGameInput>() as IButtonHold });
        services.TryAddRole<IObjectUse, ObjectInteractor>();
        // The town NPCs: their dialogs opened and closed.
        services.TryAddSingleton(sp => new NpcInteractor(sp.Get<HeartbeatPlayer>(), sp.Get<IPlayerGrid>(), sp.Get<IActMap>(), sp.Get<IUnitClicks>(), sp.Get<ProofTrail>(),
            sp.Get<IMessageBus>(), sp.Get<ITraveler>(), sp.Get<GameReader>(), sp.Get<IGameInput>(), sp.Get<IGameClock>(), sp.Get<IActivityReporter>(), sp.Log<NpcInteractor>()) { Steps = sp.Get<StepScope>(), Panels = sp.Get<PanelCloser>() });
        services.TryAddRole<INpcDialogOpener, NpcInteractor>();
        services.TryAddRole<INpcTalk, NpcInteractor>();
        // The pick-up, and what it picks up.
        services.TryAddSingleton<IPickupPolicy>(sp => new DefaultPickupPolicy(sp.Get<IItemEvaluator>(), sp.Get<IRestockPlan>(), sp.Get<FieldMode>())
        {
            Wishes = sp.Get<IWishList>(),
            Potions = new PotionEffects(sp.Get<GameDatabase>()),
            Hunt = sp.Get<GoldHunt>(),
            Logger = sp.Log<DefaultPickupPolicy>(),
            VisitNeeds = () => sp.Get<Upkeep>().Gold(),
            GoldWanted = () => sp.Get<IFundsRequests>() is FundsRequests funds ? (int)Math.Min(int.MaxValue, funds.TimesMissing * funds.Target) : sp.Get<IFundsRequests>().Target,
        });
        services.TryAddSingleton(sp => new LootCollector(sp.Get<HeartbeatPlayer>(), sp.Get<IFieldUpkeep>(), sp.Get<IPlayerGrid>(), sp.Get<MonsterQueries>(), sp.Get<IScreenAim>(),
            sp.Get<IWalkState>(), sp.Get<IUnitClicks>(), sp.Get<ProofTrail>(), sp.Get<IMessageBus>(), sp.Get<GameReader>(), sp.Get<IGameInput>(),
            sp.Get<IGameClock>(), sp.Get<IActivityReporter>(), sp.Get<IPickupPolicy>(), sp.Get<TownTripCheck>(), sp.Log<LootCollector>()) { WaitsAt = p => sp.Get<D2Dotnet.Automation.Combat.HazardService>().LeadsAmongCorpses(p), Steps = sp.Get<StepScope>(), Engagement = sp.Get<Engagement>(), Hunt = sp.Get<GoldHunt>(), Peril = sp.Get<PerilWatch>() });
        services.TryAddRole<INearbyLoot, LootCollector>();
        services.TryAddRole<IQuestLoot, LootCollector>();
        services.TryAddRole<IPickupReach, LootCollector>();
        // The chests and shrines near them.
        services.TryAddSingleton(sp => new ShrineUser(sp.Get<HeartbeatPlayer>(), sp.Get<MonsterQueries>(), sp.Get<IWalkState>(), sp.Get<IActMap>(), sp.Get<IObjectUse>(),
            sp.Get<INearbyLoot>(), sp.Get<GameReader>(), sp.Get<IGameClock>(), sp.Log<ShrineUser>()) { Steps = sp.Get<StepScope>(), Engagement = sp.Get<Engagement>(), Hunt = sp.Get<GoldHunt>(), Field = sp.Get<FieldMode>(), Peril = sp.Get<PerilWatch>() });
        services.TryAddRole<INearbyObjects, ShrineUser>();
        services.TryAddRole<IObjectReach, ShrineUser>();
        return services;
    }

    // The ways out of a stall of a walk, in their order.
    // A healing potion from the belt between the fights; the last ones stay for the next.
    private static bool DrinkToSpare(IServiceProvider sp, MainPlayer player, int kept = 2)
    {
        var belt = sp.Get<GameReader>().ReadInventory().Belt;
        if (belt.Items.Count(i => i.IsHealingPotion) <= kept || belt.FindPotion(PotionType.Healing) is not { } potion)
            return false;
        var drinker = sp.Get<PotionDrinker>();
        drinker.HealingAsked(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime, player.LifePercent ?? 0);
        drinker.DrinkFromBelt(potion);
        return true;
    }

    private static DrinkAlongInterjection DrinkingAlong(IServiceProvider sp, int kept, int under) =>
        new(() => sp.Get<PotionDrinker>().LastHealing, player => DrinkToSpare(sp, player, kept), sp.Get<HeartbeatPlayer>(), sp.Get<IWalkState>(), sp.Get<IGameClock>(), sp.Log<DrinkAlongInterjection>()) { Under = under };

    private static BuffMoment RunMoment(IServiceProvider sp) =>
        sp.Get<PortalTracker>().WasDrivenFromARunIn(sp.Get<HeartbeatPlayer>().Player().Area) ? BuffMoment.RunningOnGuard : BuffMoment.Running;

    // What the character's buffs and summons lack put back, as BuffInterjection does it on a walk that fights; of the buffs, those for a run.
    private static async Task ProtectAsync(IServiceProvider sp, CancellationToken cancellationToken)
    {
        var player = sp.Get<HeartbeatPlayer>();
        await sp.Get<IBuffStrategy>().KeepUpAsync(RunMoment(sp), cancellationToken).ConfigureAwait(false);
        if (sp.Get<ISummonStrategy>() is var summons && summons.Wants(player.Player(), BuffMoment.Lapsed))
            await summons.MaintainAsync(BuffMoment.Lapsed, cancellationToken).ConfigureAwait(false);
    }

    // What the game lets them cast in town put on and called there, before they step out among whatever stands at the other end.
    private static async Task ReadyToLeaveTownAsync(IServiceProvider sp, CancellationToken cancellationToken)
    {
        await sp.Get<IBuffStrategy>().KeepUpAsync(BuffMoment.LeavingTown, cancellationToken).ConfigureAwait(false);
        await sp.Get<ISummonStrategy>().MaintainAsync(BuffMoment.LeavingTown, cancellationToken).ConfigureAwait(false);
    }

    private static StuckChain NewStuckChain(IServiceProvider sp) => new([
        new BreakableStuckHandler(sp.Get<WayClearer>()),
        new DoorStuckHandler(sp.Get<DoorService>(), sp.Get<HeartbeatPlayer>(), sp.Get<GameReader>(), sp.Log<DoorStuckHandler>()),
        new HiddenWallStuckHandler(sp.Get<HeartbeatPlayer>(), sp.Get<IScreenshots>(), sp.Get<IReadOnlyList<IMobility>>(), sp.Log<HiddenWallStuckHandler>()),
        new MercenaryInWayStuckHandler(sp.Get<HeartbeatPlayer>(), sp.Get<GameReader>(), sp.Get<IStraightWalk>(), sp.Get<IGameClock>(), sp.Log<MercenaryInWayStuckHandler>()),
        new NoRoomStuckHandler(sp.Get<HeartbeatPlayer>(), sp.Log<NoRoomStuckHandler>()),
        new SidestepStuckHandler(sp.Get<HeartbeatPlayer>(), sp.Get<IStraightWalk>(), logger: sp.Log<SidestepStuckHandler>())
        {
            Push = (who, ct) => sp.Get<D2Dotnet.Automation.Combat.PushAside>().TryAsync(sp.Get<HeartbeatPlayer>().Player(), who, ct),
            MercenaryLives = () => sp.Get<GameReader>().ReadMonsters().Any(m => m.IsMercenary && m.LifePercent > 0),
            HopReady = () => sp.Get<D2Dotnet.Automation.Combat.WeaponSwapCast>().OnSwap(SkillId.Teleport),
            Hop = HopWithStaff(sp),
            LeftAlone = (me, m) => sp.Get<MonsterQueries>().IsImmune(me, m) || sp.Get<TargetBlacklist>().Hopeless(me, m) || sp.Get<TargetBlacklist>().GivenUp(m.Id),
            Monsters = sp.Get<MonsterQueries>(), Bus = sp.Get<IMessageBus>(), Clock = sp.Get<IGameClock>() },
        new GiveUpStuckHandler(sp.Get<HeartbeatPlayer>(), sp.Get<IScreenshots>()),
    ]);

    // A hop with the charges of a staff on the weapon swap; false without one.
    private static Func<Point, CancellationToken, Task<bool>> HopWithStaff(IServiceProvider sp) => async (to, cancellationToken) =>
    {
        var swap = sp.Get<D2Dotnet.Automation.Combat.WeaponSwapCast>();
        if (!swap.OnSwap(SkillId.Teleport)
            || !await swap.WithAsync(SkillId.Teleport, token => sp.Get<TeleportMobility>().TeleportToAsync(to, quick: true, fleeing: true, cancellationToken: token), cancellationToken).ConfigureAwait(false))
            return false;
        sp.Get<D2Dotnet.Automation.Combat.StandInVain>().GotPast();
        return true;
    };

    // Before a blink: a blast at its landing first when those chasing them will be there as it comes down (the CrowdBlast's).
    private static Func<Point, CancellationToken, Task> BlastAhead(IServiceProvider sp) =>
        (to, cancellationToken) => sp.Get<CrowdBlast>().BeforeHopAsync(sp.Get<HeartbeatPlayer>().Player(), to, cancellationToken);
}
