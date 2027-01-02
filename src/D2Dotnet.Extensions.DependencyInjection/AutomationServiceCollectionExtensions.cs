using D2Dotnet.Automation.Steps.Routines;
using System.Diagnostics.CodeAnalysis;
using D2Dotnet.Automation.Activities;
using D2Dotnet.Automation.Combat;
using D2Dotnet.Automation.Diagnostics;
using D2Dotnet.Automation.Farming;
using D2Dotnet.Automation.Goals;
using D2Dotnet.Automation.Interaction;
using D2Dotnet.Automation.Items;
using D2Dotnet.Automation.Movement;
using D2Dotnet.Automation.Navigation;
using D2Dotnet.Automation.Learned;
using D2Dotnet.Automation.Session;
using D2Dotnet.Automation.Steps;
using D2Dotnet.Automation.Steps.Panels;
using D2Dotnet.Automation.Survival;
using D2Dotnet.Automation.Town;
using D2Dotnet.Automation.World;
using D2Dotnet.Data;
using D2Dotnet.Game;
using D2Dotnet.Maps;
using D2Dotnet.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace D2Dotnet.Extensions.DependencyInjection;

/// <summary>
/// Registers D2Dotnet.Automation (.claude/rules/projects-and-layers.md). Everything is added with <c>TryAdd</c>, so what a
/// bot registered first (its own store, its own reporter) is kept. So far: the process singletons of stage 14 (the
/// time, the reporter, the input counts, the event bus), the game clock of stage 15 (and its options of stage 23), the game state's generation of
/// stage 16 and the persistent stores of
/// stage 13; the log, the logger provider, <see cref="Lazy{T}"/>, the act map, the grid, the key bindings and the panels' closer of
/// stage 69; and, from its step 3, the heartbeat (the game state, its guards in order, the beat at waits), the proof trail,
/// the quest log's picture and the naming of a spot. Since its step 21 every role of the library is registered here, as the
/// SampleBot's Bot built them by hand (the other files of this class: the character and the panels, the movement and the
/// navigation, the combat, the survival and the session, the items and the town, the goals): singletons of the game's
/// provider, one each as a bot had one each, over the game's reader, window and input, which the host registers.
/// </summary>
public static partial class AutomationServiceCollectionExtensions
{
    /// <summary>The process's exit code when its flow hung (<see cref="FlowHung"/>): no heartbeat for five minutes in play.</summary>
    public const int HungExitCode = 4;

    /// <summary>Adds the automation's services not registered yet.</summary>
    public static IServiceCollection AddD2Automation(this IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        // Diagnostics: one each for the process.
        services.TryAddSingleton(TimeProvider.System);
        services.TryAddSingleton<ActivityReporter>();
        services.TryAddSingleton<IActivityReporter>(sp => sp.GetRequiredService<ActivityReporter>());
        // The one step scope: whatever runs outside another run runs in it, so the panel's
        // step and the tree of tasks come from the checkpoints alone, whichever class began it (.claude/rules/flow-and-interrupts.md).
        services.TryAddSingleton(sp => new StepScope(sp.GetRequiredService<IActivityReporter>()));
        // Their actions as commands on the bus, with their middleware (.claude/rules/actions-as-commands.md): always there, started
        // on the first command sent.
        AddTheCommands(services);
        services.TryAddSingleton<InputStats>();
        services.TryAddSingleton<AutomationEventBus>();
        services.TryAddSingleton<IAutomationEvents>(sp => sp.GetRequiredService<AutomationEventBus>());

        // The log (stage 69): each line noted by the reporter, published on the events and written to the console as
        // "[HH:mm:ss] message"; the library's ILogger lines go to it (Information and up), as the bot's own lines do.
        services.TryAddSingleton(sp => new ActivityLog(sp.GetRequiredService<IActivityReporter>(), sp.GetRequiredService<IAutomationEvents>(),
            Console.Out));
        services.AddLogging();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<ILoggerProvider, ActivityLoggerProvider>(sp =>
            new ActivityLoggerProvider(sp.GetRequiredService<ActivityLog>())));

        // A construction cycle between two roles is closed with Lazy<T> (stage 69): the service resolved on first use.
        services.TryAddTransient(typeof(Lazy<>), typeof(LazyService<>));

        // The game state's generation (stage 16): moved on by every input sent and every clock wait.
        // The game's reader reads its monsters once per generation by it (GameReader.Generation).
        services.TryAddSingleton(sp =>
        {
            var generation = new GameStateGeneration();
            if (sp.GetService<GameReader>() is { Generation: null } reader)
                reader.Generation = () => generation.Current;
            return generation;
        });

        // The one wait (stage 15): on the registered TimeProvider, logging through ILogger<GameClock> when one is
        // registered, each wait moving the generation on; a safe point of the heartbeat when the options say so (stage 23,
        // off by default).
        services.TryAddSingleton(new ClockOptions());
        services.TryAddSingleton(sp => new HeldUpWatch(sp.GetRequiredService<TimeProvider>()));
        services.TryAddSingleton(sp => new GameClock(sp.GetRequiredService<TimeProvider>(), sp.GetService<ILogger<GameClock>>(),
            sp.GetRequiredService<GameStateGeneration>(), sp.GetRequiredService<ClockOptions>()) { HeldUp = sp.GetRequiredService<HeldUpWatch>() });
        services.TryAddSingleton<IGameClock>(sp => sp.GetRequiredService<GameClock>());

        // The folder of the screenshots and recordings (%LOCALAPPDATA%\D2Dotnet, or D2DOTNET_DATA).
        services.TryAddSingleton(_ => new DataFolder(DataFolder.DefaultPath()));

        // What the bot learns while it runs, in its own memory only; what the game can tell instead is read from it.
        services.TryAddSingleton(_ => new LearnedClicks());
        services.TryAddSingleton<KnownSockets>();
        services.TryAddSingleton(_ => new ChosenDifficulties());
        services.TryAddSingleton(sp => new QuestProgress(sp.GetRequiredService<GameReader>()));

        // Survival: the potion controllers' settings, and the decision that follows them (the registered game data tells
        // what the potions give and which bosses poison).
        services.TryAddSingleton(new SurvivalOptions());
        services.TryAddSingleton<ISurvivalPolicy>(sp => new DefaultSurvivalPolicy(sp.GetRequiredService<SurvivalOptions>(),
            sp.GetRequiredService<GameDatabase>()));

        // Session and death (stage 26): the retreat's rules (today's hit-and-run levels and avoidance window), and the one
        // new game a process may start for want of a route (once per process, as Bot._newGameForRoute was).
        services.TryAddSingleton(new RetreatOptions());
        services.TryAddSingleton<NewGameFallbackBudget>();

        // The field's mode (stage 69, step 5: was Bot.NoPotions, and the funds requests' farming flag the repairs read): one
        // a process, as the bot's were.
        services.TryAddSingleton<FieldMode>();

        // The purchases waiting for gold (stage 69, step 17: was hand-built by Bot), the farming flag kept on the field's mode.
        // The character carries 10,000 a level; each tab of the stash, theirs and the shared, holds 2,500,000 (Blizzard's forums, D2R).
        services.TryAddSingleton(sp => new FundsRequests(0, sp.GetService<ILogger<FundsRequests>>())
        {
            FieldMode = sp.GetRequiredService<FieldMode>(),
            OnceMore = () => sp.GetRequiredService<MercenaryState>() is { MercenaryDead: true, NeededAgainstImmunes: true },
            Hurries = () => sp.GetRequiredService<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>().HurtBossWaits(sp.GetRequiredService<IGameClock>().Time.GetUtcNow().UtcDateTime),
            Held = () => sp.GetRequiredService<GameReader>() is var reader && reader.ReadInventory() is var bag
                ? (bag.Gold + bag.StashGold.Sum(), (reader.ReadMainPlayer()?.MaxGold ?? 0) + (bag.StashGold.Count * 2_500_000L)) : default,
        });
        services.TryAddSingleton<IFundsRequests>(sp => sp.GetRequiredService<FundsRequests>());
        services.TryAddSingleton<IGoldRequests>(sp => sp.GetRequiredService<FundsRequests>());
        services.TryAddSingleton<IFundsGoal>(sp => sp.GetRequiredService<FundsRequests>());

        // The areas that drove them out while levelling (stage 69, step 17: was made by the QuestRunner).
        services.TryAddSingleton(sp => new AreaDifficultyMemory
        {
            DangerIsJudged = true,
            Who = () => WhoPlays(sp),
        });
        services.TryAddSingleton(sp => new StrikeShares(() => WhoPlays(sp),
            kind => sp.GetRequiredService<MonsterStrength>().Of(kind, Difficulty.Normal, 0, MonsterType.Normal)?.Reach == MonsterStrength.ShotReach));
        services.TryAddSingleton(sp => new PlayingCharacter(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<CachedGameState>()));
        services.TryAddSingleton(sp => new FoughtPlaces(() => WhoPlays(sp)));
        services.TryAddSingleton(sp => new FoughtKinds(() => WhoPlays(sp)));
        services.TryAddSingleton(sp => new WaitingRewards(sp.GetRequiredService<GameReader>()));
        services.TryAddSingleton(sp => new FarmRounds(() => WhoPlays(sp)));

        // The goal's next activity, the first not done with an open request for gold put first, and what every activity of a
        // run shares (stage 69, step 20: were made by the SampleBot's QuestRunner).
        services.TryAddSingleton(sp => new PriorityActivitySelector(sp.GetRequiredService<IFundsRequests>()));
        services.TryAddSingleton<IActivitySelector>(sp => sp.GetRequiredService<PriorityActivitySelector>());
        services.TryAddSingleton(sp => new ActivityContext(sp.GetRequiredService<IActivityReporter>()));

        // What the town visits and the field keep of the mercenary (stage 69, step 18: was the bot's TownRoutine's own): one a
        // process, shared by the visit, the mercenary's hire, the shops' menu and the mercenary's potions.
        services.TryAddSingleton<TownVisitState>();
        services.TryAddSingleton<MercenaryState>(sp => sp.GetRequiredService<TownVisitState>());

        // Their life seen at the last survival checks (stage 69, step 7: was Bot.Vitals): one a process, as the bot's was.
        services.TryAddSingleton<VitalsHistory>();
        // The chores (pick-ups, chests) broken off when their life falls fast or a danger comes near.
        services.TryAddSingleton(new PerilOptions());
        services.TryAddSingleton(sp => new PerilWatch(sp.Get<VitalsHistory>(), sp.Get<PerilOptions>()));

        // Town portals (stage 27): the arrival's rules (today's ambush rule on the way back, and the step clear of the
        // portal).
        services.TryAddSingleton(new ArrivalOptions());
        // The area of the town portal left standing in town (stage 69, step 13: was hand-built by Bot), forgotten with every
        // new game (the session's lifecycle handlers take it): one a process, as the bot's was.
        // (Asked late: the map and the movement are made after it.)
        services.TryAddSingleton(sp =>
        {
            var tracker = new PortalTracker
            {
                FromTheFirstVisit = () => sp.Get<IActMap>().Act.Difficulty == Difficulty.Hell && !sp.Get<IMovement>().Can(MobilityKind.Blink),
            };
            // (Back where a quest was left, by portal, waypoint or on foot: it waits no more.)
            sp.Get<IAutomationEvents>().Subscribe<AreaEntered>(e => tracker.Entered(e.Area));
            return tracker;
        });
        services.TryAddSingleton(sp => new D2Dotnet.Automation.Goals.GameWorthKeeping(sp.Get<PortalTracker>(), sp.Get<RetreatOptions>(),
            sp.Get<D2Dotnet.Automation.Quests.Act4.ChaosSanctuaryProgress>())
        {
            MephistoDead = () => sp.Get<TargetBlacklist>().WasKilled(AreaId.DuranceOfHateLevel3, MonsterId.Mephisto),
            HurtBossLeft = () => sp.Get<D2Dotnet.Automation.Quests.OwedLoot>().HurtBossWaits(sp.Get<IGameClock>().Time.GetUtcNow().UtcDateTime),
            // (Not without a potion to go back with, nor the gold for a column of healing potions: then gold comes first.)
            WavesUnderWay = () => sp.Get<D2Dotnet.Automation.Quests.QuestServices>().BaalWaves.BegunAt is not null && CanGoBack(sp),
            SomeOfThemFell = () => D2Dotnet.Automation.Quests.Act3.CouncilTactic.SomeFell(sp.Get<TargetBlacklist>(), sp.Get<MonsterSightings>())
                && sp.Get<GameReader>().ReadQuests().GetValueOrDefault(QuestId.Act3TheBlackenedTemple).IsGoalMet() is false && CanGoBack(sp),
            PandemoniumFortressReached = () => sp.Get<IWaypointRegistry>().HasBeenInAct(ActId.Act4, sp.Get<IActMap>().Act.Act),
        });

        // Movement (stage 28): how far one Teleport reaches, and how long a cast's animation lasts (550 ms, the
        // Sorceress's at 0% faster cast rate, until the profile's breakpoints).
        services.TryAddSingleton(new TeleportOptions());
        services.TryAddSingleton(new CastTiming());

        // The world's maps (stage 69): the act's generated map, generated again on a new act, seed or difficulty, and the
        // walkable grid of their level with the game's live collision laid over it. They need the game's reader, data and
        // generator, which the host registers once the game is attached.
        services.TryAddSingleton(sp => new ActMapCache(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<GameDatabase>(),
            sp.GetRequiredService<MapGenerator>()).WhenGenerated(sp));
        services.TryAddSingleton(sp => new WorldGrid(sp.GetRequiredService<IActMap>(), sp.GetRequiredService<GameReader>(),
            sp.GetRequiredService<TimeProvider>(), sp.GetService<ILogger<WorldGrid>>()));
        // The act's map as the monster reads and the fight ask it (stage 69, step 9: was ILegacyCombat.Act and KnownAct), and
        // the presets and the walkable ground as the quests ask them.
        services.TryAddSingleton<IActMap>(sp => sp.GetRequiredService<ActMapCache>());
        services.TryAddRole<ILevelPresets, ActMapCache>();
        services.TryAddRole<IWalkableGround, WorldGrid>();

        // The game's key bindings, read once and again after skills are bound (stage 69).
        services.TryAddSingleton(sp => new KeyBindingsCache(sp.GetRequiredService<GameReader>()));

        // The panels closed with Escape (stage 69, step 2: was Bot.ClosePanels), over the game's reader and input.
        services.TryAddSingleton(sp => new PanelCloser(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IGameInput>(),
            sp.GetRequiredService<IGameClock>()));

        // The heartbeat (stage 69, step 3: was the SampleBot's BotHeartbeat, one per bot, as these are one per provider):
        // the game as read, cached for a generation; the guards in Bot.Player()'s order, End, the death, the arrival in an
        // area, the stuck watchdog (five minutes in one spot: Bot.StuckLimit), as one ordered list; the beat at the clock's
        // waits. The stop key (End) is the Windows input's (AddWindowsGameInput), the pictures too (IScreenshots).
        services.TryAddSingleton(sp => new CachedGameState(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<GameStateGeneration>()));
        services.TryAddSingleton<IGameState>(sp => sp.GetRequiredService<CachedGameState>());
        services.TryAddSingleton(new StuckWatchdogOptions { Limit = TimeSpan.FromMinutes(5) });
        services.TryAddSingleton(sp => new DeathGuard(sp.GetRequiredService<IAutomationEvents>()));
        services.TryAddSingleton(sp => new AreaArrivalGuard(sp.GetRequiredService<IAutomationEvents>(), sp.GetService<ILogger<AreaArrivalGuard>>()));
        services.TryAddSingleton(sp => new StuckWatchdog(sp.GetRequiredService<IAutomationEvents>(), sp.GetRequiredService<IActivityReporter>(),
            sp.GetRequiredService<StuckWatchdogOptions>()));
        services.TryAddSingleton(sp => new StopKeyGuard(sp.GetRequiredService<IStopKey>()));
        services.TryAddSingleton<WalkedGround>();
        services.TryAddSingleton<HeldGround>();
        services.TryAddSingleton(NewHeartbeat);
        services.TryAddSingleton<IHeartbeat>(sp => sp.GetRequiredService<Heartbeat>());
        services.TryAddSingleton(sp => new WaitHeartbeat(sp.GetRequiredService<Heartbeat>(), sp.GetRequiredService<CachedGameState>(),
            sp.GetRequiredService<DeathGuard>(), sp.GetRequiredService<StopKeyGuard>()));
        // Their read afresh at a safe point, as Bot.Player() read them (stage 69, step 8): the state invalidated, a beat, the
        // beat's player.
        services.TryAddSingleton(sp => new HeartbeatPlayer(sp.GetRequiredService<IGameState>(), sp.GetRequiredService<Heartbeat>()));
        // The grid of the level the character stands in (stage 69, step 8: was ILegacyMovement.GridHere and StallFlags, the bot's
        // WorldGrid.GridHere(Player().Area)).
        services.TryAddSingleton<IPlayerGrid>(sp => new PlayerGrid(sp.GetRequiredService<WorldGrid>(), sp.GetRequiredService<HeartbeatPlayer>())
        {
            Costs = character => sp.GetRequiredService<HazardService>().Costs(character),
        });

        // The curses the character cast lately and the monsters given up on (stage 69, step 9: were hand-built by Bot), over the
        // clock.
        services.TryAddSingleton(sp => new CurseMarks(sp.GetRequiredService<IGameClock>().Time));
        services.TryAddSingleton(sp => new Runaways(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IGameClock>().Time));
        services.TryAddSingleton(sp => new TargetBlacklist(sp.GetRequiredService<IGameClock>()) { ShutOff = id => sp.Late<DoorService>().Value.IsShutOff(id), RanOff = id => sp.Late<Runaways>().Value.Away(id), Beside = id => sp.Late<Runaways>().Value.Beside(id), GoneAfter = id => sp.Late<Runaways>().Value.GoneAfter(id), Hidden = id => sp.Late<ShotsInFlight>().Value.FliesThrough(id) });

        // When the character last flinched, where the monsters were seen lately (the attack's and its Meteor's one tracker) and which
        // skills the weapon the character wears casts (stage 69, step 10: were hand-built by Bot), over the clock and the reader's
        // equipped items.
        services.TryAddSingleton(sp => new FlinchWatch(sp.GetRequiredService<IGameClock>().Time));
        services.TryAddSingleton(sp => new MonsterMotionTracker(sp.GetRequiredService<IGameClock>().Time));
        services.TryAddSingleton(sp =>
        {
            var reader = sp.GetRequiredService<GameReader>();
            return new WeaponSkills(sp.GetRequiredService<GameDatabase>(),
                () => reader.ReadInventory().Items.Where(i => i.Location == ItemLocation.Equipped).ToList(), sp.GetRequiredService<IGameClock>().Time);
        });

        // The run's screenshot trail (--trail), its key moments and failures pictured (stage 69, step 3: was the SampleBot's
        // ProofTrail and Bot.Proof and Failure), and the quest log pictured (Bot.ProofQuestLog), over the registered pictures.
        services.TryAddSingleton(sp => new ProofTrail(sp.GetRequiredService<IScreenshots>(), sp.GetRequiredService<IAutomationEvents>(),
            sp.GetRequiredService<AreaArrivalGuard>(), sp.GetService<ILogger<ProofTrail>>()));
        services.TryAddSingleton(sp => new QuestLogProof(sp.GetRequiredService<PanelCloser>(), sp.GetRequiredService<IGameInput>(),
            sp.GetRequiredService<KeyBindingsCache>(), sp.GetRequiredService<IGameClock>(), sp.GetRequiredService<IScreenshots>(),
            sp.GetRequiredService<ProofTrail>()));
        services.TryAddRole<IQuestLogProof, QuestLogProof>();

        // A spot named as a player would (stage 69, step 3: was Bot.Describe), the panel's "walking to Akara".
        services.TryAddSingleton(sp => new SpotDescriber(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IActMap>()));

        // The navigation's memory and waits, the waypoints the character has and the cinematics skipped (stage 69, step 12: were
        // hand-built by Bot): the ways that failed them (one a process, as the bot's was), the waits between areas over the
        // reader and the clock, the waypoints over the save and them as Bot.Player() read them, the cinematics over
        // the reader, the input and the clock.
        services.TryAddSingleton<NavigationMemory>();
        services.TryAddSingleton(sp => new AreaTransitionWaiter(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IGameClock>(), sp.GetService<ILogger<AreaTransitionWaiter>>()) { Monsters = sp.Late<MonsterQueries>() });
        services.TryAddSingleton(sp =>
        {
            var player = sp.GetRequiredService<HeartbeatPlayer>();
            return new WaypointRegistry(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<GameDatabase>(),
                player.Player);
        });
        services.TryAddSingleton(sp => new Cinematics(sp.GetRequiredService<GameReader>(), sp.GetRequiredService<IGameInput>(),
            sp.GetRequiredService<IGameClock>()) { Steps = sp.Get<StepScope>(), Logger = sp.Log<Cinematics>() ?? (Microsoft.Extensions.Logging.ILogger)Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance });

        // The teleport path to a target, landing by landing (stage 69, step 8: was hand-built by Bot), measured on the
        // game's window (the IClientArea AddWindowsGameInput registers), their read as Bot.Player() read them.
        services.TryAddSingleton(sp => new TeleportPlanner(sp.GetRequiredService<HeartbeatPlayer>(), sp.GetRequiredService<IClientArea>(),
            sp.GetRequiredService<IGameClock>(), sp.GetRequiredService<TeleportOptions>(), sp.GetService<ILogger<TeleportPlanner>>())
        {
            // (Blade Warp's blade is stopped by a wall, and Teleport in Duriel's Lair; elsewhere a character with Teleport, or neither, is asked nothing.)
            // (Them as last read: a fresh read here would make every answer kept for this read of the game stale.)
            WayOpen = new BlinkWay(
                () => sp.Get<CachedGameState>().PlayerOrNull is { } character
                    && (sp.Get<TeleportMobility>().Has(character) ? WallsStopTeleport(sp) : sp.Get<BladeWarpMobility>().Has(character)),
                (from, to) => sp.Get<BladeWarpMobility>().WayOpen?.Invoke(from, to) != false, sp.Get<GameStateGeneration>()).Open,
            // (The enemies within two screens of them, each with how far it comes in one cast of theirs (its pace from the tables,
            // their faster cast rate's frames): each landing weighed by those that can be near it as the character lands; one that stuns counts for two.)
            Enemies = () =>
            {
                var character = sp.GetRequiredService<HeartbeatPlayer>().Player();
                var monsters = sp.GetRequiredService<MonsterQueries>();
                return [.. monsters.Enemies(character.Position, 80)
                    .SelectMany(m => Enumerable.Repeat((m.Position, monsters.Comes(m, character.CastingFrames / 25.0)), monsters.Stuns(m) ? 2 : 1))];
            },
        });

        // Every role above these (stage 69, step 21: were built by hand by the SampleBot's Bot), one each, resolved on first
        // use; what Bot passed as a Lazy is a Lazy still, so the graph is built in the same order as Bot built it.
        return services
            .AddCharacterAndPanels()
            .AddMovementAndNavigation()
            .AddCombat()
            .AddSurvivalAndSession()
            .AddItemsAndTown()
            .AddGoalRun();
    }

    /// <summary>
    /// What is done when an act's map is generated (was Bot.ActGenerated, and the Act getter's before it): the gear
    /// evaluator's difficulty and its runeword bases.
    /// </summary>
    // (Null while no character is in a game.)
    private static (string Character, Difficulty Difficulty)? WhoPlays(IServiceProvider services) =>
        services.GetRequiredService<PlayingCharacter>().Now();

    private static ActMapCache WhenGenerated(this ActMapCache acts, IServiceProvider services)
    {
        acts.Generated += act =>
        {
            var items = services.GetRequiredService<GearEvaluator>();
            items.Difficulty = act.Difficulty;
            items.ResetOn = WhoPlays(services) is { } who
                ? Enum.GetValues<Difficulty>().Where(d => services.GetRequiredService<QuestProgress>().RespecUsed(who.Character, d)).Select(d => (Difficulty?)d).LastOrDefault()
                : null;
            items.IsRunewordBase ??= item => services.GetRequiredService<WishList>().IsWantedBase(item);
            items.IsImbueBase ??= item => services.GetRequiredService<IImbueBases>().Best([item]) is not null;
        };
        return acts;
    }

    // ---- What the registrations are written with ----

    // The role asked under an interface it has: the same instance (one GameUi, one InventoryKeeper, as the bot had one).
    private static void TryAddRole<TRole, T>(this IServiceCollection services)
        where TRole : class
        where T : class, TRole =>
        services.TryAddSingleton<TRole>(sp => sp.GetRequiredService<T>());

    // Whether the character has what a boss's fight is gone back to with: half a belt of potions, or the gold for them.
    private static bool CanGoBack(IServiceProvider sp) =>
        sp.Get<GameReader>().ReadInventory() is var held && (held.Belt.Items.Count >= held.Belt.Rows * 2 || held.Gold + held.StashGold.Sum() >= 2_000);

    private static T Get<T>(this IServiceProvider services)
        where T : notnull => services.GetRequiredService<T>();

    private static ILogger<T>? Log<T>(this IServiceProvider services) => services.GetService<ILogger<T>>();

    // A role resolved on first use: a construction cycle closed (convention (c) of stage 69).
    private static Lazy<T> Late<[DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicParameterlessConstructor)] T>(this IServiceProvider services)
        where T : notnull => services.GetRequiredService<Lazy<T>>();

    // Their read anew at a safe point (was Bot.Player).
    private static Func<MainPlayer> ReadCharacter(this IServiceProvider services) => services.GetRequiredService<HeartbeatPlayer>().Player;

    // The game's key bindings, as they are at each ask (was Bot.Keys).
    private static Func<KeyBindings> ReadKeys(this IServiceProvider services)
    {
        var keys = services.GetRequiredService<KeyBindingsCache>();
        return () => keys.Keys;
    }

    // A failure logged with a picture of it (was Bot.Failure).
    private static Action<string> Failed(this IServiceProvider services) => services.GetRequiredService<ProofTrail>().Failure;

    // The heartbeat as BotHeartbeat made it: its guards in order (End, the death, the arrival, the stuck watchdog); then the
    // trail, which takes its pictures on the guards' events, and the stuck watchdog's stop logged with a picture (in the
    // trail when one runs) before it stops (Bot.cs's WatchForStuck). Without pictures registered (no Windows input), neither.
    private static Heartbeat NewHeartbeat(IServiceProvider services)
    {
        var state = services.GetRequiredService<CachedGameState>();
        var death = services.GetRequiredService<DeathGuard>();
        var arrival = services.GetRequiredService<AreaArrivalGuard>();
        var stuck = services.GetRequiredService<StuckWatchdog>();
        var stop = services.GetRequiredService<StopKeyGuard>();
        var input = new Lazy<InstrumentedGameInput?>(() => services.GetService<IGameInput>() as InstrumentedGameInput);
        // (Their potions and their flight, and their mercenary's potions, at every wait: the survival check needs the game's tables, which a host that only reads the
        // game does not register.)
        IHeartbeatGuard[] survival = services.GetService<GameDatabase>() is null ? [] : [new SurvivalGuard(services.Late<SurvivalCheck>(), () => input.Value?.UnderWay == true, () => input.Value?.Release()),
            new MercenaryGuard(services.Late<MercenaryTender>(), services.GetRequiredService<IGameClock>().Time, () => input.Value?.UnderWay == true) { Saver = services.Late<MercenarySaver>() }, new PackLedger(services.Late<IThreatAssessment>(), services.GetRequiredService<ILogger<PackLedger>>())
            { Dead = () => services.GetRequiredService<GameReader>().ReadCorpses(), SuperUniqueFell = row => services.GetRequiredService<TargetBlacklist>().NoteKilled(row), Doing = () => (services.GetService<IActivityReporter>()?.Step ?? "") + ((services.GetService<IGameClock>() as GameClock)?.FlowWaits is { Begun: { } begun } waits ? $", between the waits {waits.EndedBefore ?? "none"} and {begun}" : ""), Fought = services.GetRequiredService<FoughtPlaces>().Note, FoughtKind = services.GetRequiredService<FoughtKinds>().Note, Struck = services.GetRequiredService<StrikeShares>().Note, HitHard = kind => services.GetRequiredService<MonsterQueries>().HitHard(kind), Bursting = (() => services.GetRequiredService<GameReader>().ReadMissiles(), m => services.GetRequiredService<GameDatabase>().Monsters.Find(m.Class)?.ExplodesOnDeath == true) }];
        var heartbeat = new Heartbeat([stop, death, arrival, stuck, services.GetRequiredService<WalkedGround>(), .. survival], state);
        if (services.GetService<IScreenshots>() is not null)
        {
            var trail = services.GetRequiredService<ProofTrail>();
            services.GetRequiredService<IAutomationEvents>().Subscribe<CharacterStuck>(e => trail.Failure(e.Message));
            services.GetRequiredService<IAutomationEvents>().Subscribe<FlowHung>(e => trail.Failure(e.Message));
        }

        // A flow that hangs cannot be stopped from inside (its guards run at its beats, and it gives none): the process ends,
        // with exit code HungExitCode, so a supervisor starts the bot again rather than leave them standing for hours.
        services.GetRequiredService<IAutomationEvents>().Subscribe<FlowHung>(_ => Environment.Exit(HungExitCode));

        return heartbeat;
    }


    // (The bus generates its handlers' code at run time; the library's users run it as a program, not trimmed or ahead of time.)
    [UnconditionalSuppressMessage("Trimming", "IL2026", Justification = "The bot runs untrimmed; the handlers' code is made at run time.")]
    [UnconditionalSuppressMessage("AOT", "IL3050", Justification = "The bot runs as a JIT program; the handlers' code is made at run time.")]
    private static void AddTheCommands(IServiceCollection services) => services.AddCommands();
}
